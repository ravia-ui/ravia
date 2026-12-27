// Small models and images made in code, so that the tests need no files.
import { deflateSync } from 'node:zlib';

const CRC = Array.from({ length: 256 }, (_, n) => {
  let c = n;
  for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
  return c >>> 0;
});

export function crc32(bytes) {
  let crc = 0xffffffff;
  for (const byte of bytes) crc = CRC[(crc ^ byte) & 255] ^ (crc >>> 8);
  return (crc ^ 0xffffffff) >>> 0;
}

function chunk(type, data) {
  const out = Buffer.alloc(12 + data.length);
  out.writeUInt32BE(data.length, 0);
  out.write(type, 4, 'latin1');
  data.copy(out, 8);
  out.writeUInt32BE(crc32(out.subarray(4, 8 + data.length)), 8 + data.length);
  return out;
}

/** An 8-bit RGB PNG; `pixel(x, y)` returns three bytes. */
export function png(width, height, pixel) {
  const raw = Buffer.alloc((width * 3 + 1) * height);
  for (let y = 0; y < height; y++) for (let x = 0; x < width; x++) raw.set(pixel(x, y), y * (width * 3 + 1) + 1 + x * 3);
  const header = Buffer.alloc(13);
  header.writeUInt32BE(width, 0);
  header.writeUInt32BE(height, 4);
  header.set([8, 2], 8);
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', header), chunk('IDAT', deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]);
}

/** Black and white columns of one pixel: a filter in linear light and one in sRGB give different greys. */
export const stripes = (size = 16) => png(size, size, x => (x % 2 ? [255, 255, 255] : [0, 0, 0]));

/** Columns of two normals that lean left and right: their average is too short unless it is renormalized. */
export const leaning = (size = 16) => png(size, size, x => (x % 2 ? [218, 128, 218] : [38, 128, 218]));

/** A GLB or .gltf in memory. `views` are `{ bytes, ...fields }`; everything else is copied into the JSON. */
export function build(json, views = []) {
  const parts = [];
  let length = 0;
  const bufferViews = views.map(({ bytes, ...rest }) => {
    const pad = -length & 3;
    parts.push(Buffer.alloc(pad), bytes);
    const view = { buffer: 0, byteOffset: length + pad, byteLength: bytes.length, ...rest };
    length += pad + bytes.length;
    return view;
  });
  const bin = Buffer.concat(parts);
  return { json: { asset: { version: '2.0' }, ...json, ...(views.length ? { buffers: [{ byteLength: bin.length }], bufferViews } : {}) }, bin };
}

export function glb({ json, bin }) {
  const text = Buffer.from(JSON.stringify(json));
  const textPad = -text.length & 3;
  const binPad = -bin.length & 3;
  const head = Buffer.alloc(20);
  head.write('glTF', 0, 'latin1');
  head.writeUInt32LE(2, 4);
  head.writeUInt32LE(20 + text.length + textPad + (bin.length ? 8 + bin.length + binPad : 0), 8);
  head.writeUInt32LE(text.length + textPad, 12);
  head.writeUInt32LE(0x4e4f534a, 16);
  const binHead = Buffer.alloc(bin.length ? 8 : 0);
  if (bin.length) {
    binHead.writeUInt32LE(bin.length + binPad, 0);
    binHead.writeUInt32LE(0x004e4942, 4);
  }
  return Buffer.concat([head, text, Buffer.alloc(textPad, 32), binHead, bin, Buffer.alloc(binPad)]);
}

const floats = values => Buffer.from(new Float32Array(values).buffer);

/** A waved grid of `n` x `n` quads with interleaved positions, normals and UVs. */
export function grid(n = 24) {
  const vertices = [];
  const indices = [];
  for (let y = 0; y <= n; y++) for (let x = 0; x <= n; x++) vertices.push(x / n - 0.5, y / n - 0.5, Math.sin(x / 3) / 20, 0, 0, 1, x / n, y / n);
  for (let y = 0; y < n; y++) {
    for (let x = 0; x < n; x++) {
      const a = y * (n + 1) + x;
      indices.push(a, a + 1, a + n + 1, a + 1, a + n + 2, a + n + 1);
    }
  }
  return { count: (n + 1) ** 2, vertices: floats(vertices), indices };
}

/**
 * One model with everything that must survive: names, extras, unknown extensions, a skin, a clip, a morph target,
 * 16-bit, 32-bit and byte indices, sparse data and a view that nothing uses.
 */
export function everything(images = {}) {
  const { count, vertices, indices } = grid();
  const joints = Buffer.alloc(count * 4);
  const weights = floats(Array.from({ length: count * 4 }, (_, i) => (i % 4 ? 0 : 1)));
  const times = floats(Array.from({ length: 64 }, (_, i) => i / 30));
  const turns = floats(Array.from({ length: 64 }, (_, i) => [0, 0, Math.sin(i / 40), Math.cos(i / 40)]).flat());
  const target = floats(Array.from({ length: count * 3 }, (_, i) => (i % 3 === 2 ? 0.01 : 0)));
  const matrices = floats([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]);
  const views = [
    { bytes: vertices, byteStride: 32, target: 34962, name: 'interleaved', extras: { keep: 1 } },
    { bytes: Buffer.from(new Uint16Array(indices).buffer), target: 34963 },
    { bytes: Buffer.from(new Uint32Array(indices).buffer), target: 34963 },
    { bytes: Buffer.from([0, 1, 2]) },
    { bytes: joints },
    { bytes: weights },
    { bytes: times },
    { bytes: turns },
    { bytes: target },
    { bytes: matrices },
    { bytes: floats(new Array(27).fill(0)) },
    { bytes: Buffer.from(new Uint16Array([1, 3]).buffer) },
    { bytes: floats([0, 0, 1, 0, 0, 2]) },
    { bytes: Buffer.from('unused data'), extensions: { ACME_note: { text: 'hello' } } },
  ];
  const at = (bufferView, componentType, type, n, rest = {}) => ({ bufferView, componentType, type, count: n, ...rest });
  const depth = Array.from({ length: count }, (_, i) => vertices.readFloatLE(i * 32 + 8));
  const range = { min: [-0.5, -0.5, Math.min(...depth)], max: [0.5, 0.5, Math.max(...depth)] };
  const json = {
    asset: { version: '2.0', generator: 'ravia-model test', extras: { by: 'test' } },
    extensionsUsed: ['ACME_note'],
    extensions: { ACME_note: { top: [1, 2, 3] } },
    scene: 0,
    scenes: [{ name: 'Main', nodes: [0, 1, 2], extras: { score: 0.1 } }],
    nodes: [
      { name: 'Body', mesh: 0, skin: 0, extras: { id: 7, note: null } },
      { name: 'Bone', rotation: [0, 0, 0, 1], extensions: { ACME_note: { on: 'node' } } },
      { name: 'Loose', mesh: 1 },
    ],
    meshes: [{
      name: 'Grid',
      extras: { targetNames: ['bump'] },
      primitives: [3, 4, 5].map(indices => ({ attributes: { POSITION: 0, NORMAL: 1, TEXCOORD_0: 2, JOINTS_0: 6, WEIGHTS_0: 7 }, indices, targets: [{ POSITION: 10 }] })),
    }, { name: 'Sparse', primitives: [{ attributes: { POSITION: 12 } }] }],
    accessors: [
      at(0, 5126, 'VEC3', count, range),
      at(0, 5126, 'VEC3', count, { byteOffset: 12 }),
      at(0, 5126, 'VEC2', count, { byteOffset: 24, name: 'uv' }),
      at(1, 5123, 'SCALAR', indices.length),
      at(2, 5125, 'SCALAR', indices.length),
      at(3, 5121, 'SCALAR', 3),
      at(4, 5121, 'VEC4', count),
      at(5, 5126, 'VEC4', count),
      at(6, 5126, 'SCALAR', 64, { min: [0], max: [Math.fround(63 / 30)] }),
      at(7, 5126, 'VEC4', 64),
      at(8, 5126, 'VEC3', count, { min: [0, 0, Math.fround(0.01)], max: [0, 0, Math.fround(0.01)] }),
      at(9, 5126, 'MAT4', 1),
      at(10, 5126, 'VEC3', 9, { min: [0, 0, 0], max: [0, 0, 2], sparse: { count: 2, indices: { bufferView: 11, componentType: 5123 }, values: { bufferView: 12 } } }),
    ],
    skins: [{ name: 'Rig', joints: [1], inverseBindMatrices: 11 }],
    animations: [{ name: 'Wave', samplers: [{ input: 8, output: 9 }], channels: [{ sampler: 0, target: { node: 1, path: 'rotation' } }] }],
  };
  return build({ ...json, ...images }, views);
}

/** A model that is only a material: `slots` maps image names to PNG bytes. */
export function textured(images, material, textures) {
  return build(
    {
      materials: [material],
      textures: textures ?? images.map((_, source) => ({ source })),
      images: images.map((_, i) => ({ bufferView: i, mimeType: 'image/png', name: `image-${i}` })),
    },
    images.map(bytes => ({ bytes })),
  );
}
