// The limits in budget.mjs, each with the smallest kind of model that exceeds it.
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { measure } from '../budget.mjs';
import { parseJson, writeGlb } from '../gltf.mjs';
import { build, everything, png, textured } from './models.mjs';
import { convert } from './run.mjs';

const MIB = 1024 * 1024;

/** Bytes that do not compress. */
function noise(length) {
  const bytes = Buffer.alloc(length);
  let seed = 1;
  for (let i = 0; i + 4 <= length; i += 4) bytes.writeUInt32LE((seed = Math.imul(seed ^ (seed >>> 15), 0x2c1b3c6d) + 0x9e3779b9 | 0) >>> 0, i);
  return bytes;
}

/** Puts every mesh into a scene. What no scene shows is never built, so it costs almost nothing. */
function shown(model) {
  const nodes = model.json.meshes.map((_, mesh) => ({ mesh }));
  return { ...model, json: { ...model.json, nodes, scenes: [{ nodes: nodes.map((_, i) => i) }] } };
}

test('a model over the limits of the reader is a warning with the numbers that matter', async () => {
  const random = noise(34 * MIB);
  // `sizes` in MiB, one vertex attribute each. Noise does not compress.
  const attributes = (...sizes) => {
    const parts = sizes.map(size => random.subarray(0, size * MIB & ~3));
    return shown(build({ meshes: [{ primitives: [{ attributes: Object.fromEntries(parts.map((_, i) => [`_D${i}`, i])) }] }], accessors: parts.map((bytes, i) => ({ bufferView: i, componentType: 5125, type: 'SCALAR', count: bytes.length / 4 })) }, parts.map(bytes => ({ bytes }))));
  };
  const triangles = Buffer.alloc(2_400_000 * 2);
  for (let i = 0; i < 2_400_000; i++) triangles.writeUInt16LE(i % 3 + (i / 3 >> 3) % 100, i * 2);
  const indices = shown(build({ meshes: [{ primitives: [{ attributes: { POSITION: 0 }, indices: 1 }] }], accessors: [{ bufferView: 0, componentType: 5126, type: 'VEC3', count: 200 }, { bufferView: 1, componentType: 5123, type: 'SCALAR', count: 2_400_000 }] }, [{ bytes: Buffer.alloc(2400) }, { bytes: triangles }]));
  const nodes = { json: { asset: { version: '2.0' }, nodes: Array.from({ length: 3000 }, (_, i) => ({ name: `n${i}`, translation: [i, 0, 1], rotation: [0, 0, 0, 1] })) }, bin: Buffer.alloc(0) };
  const slot = { emissiveTexture: { index: 0 } };
  const plain = (width, height) => textured([png(width, height, () => [0, 0, 0])], slot);
  // `n` triangles over 60,000 shared vertices, a grid that compresses well.
  const mesh = (n, normals) => {
    const index = Buffer.alloc(n * 6);
    for (let i = 0; i < n * 3; i++) index.writeUInt16LE((Math.floor(i / 3) + (i % 3) * 7) % 60_000, i * 2);
    const points = { bufferView: 0, componentType: 5126, type: 'VEC3', count: 60_000 };
    return shown(build({ meshes: [{ primitives: [{ attributes: { POSITION: 0, ...(normals ? { NORMAL: 0 } : {}) }, indices: 1 }] }], accessors: [points, { bufferView: 1, componentType: 5123, type: 'SCALAR', count: n * 3 }] }, [{ bytes: Buffer.alloc(720_000) }, { bytes: index }]));
  };
  const six = textured(Array.from({ length: 6 }, (_, i) => png(2048, 2048, () => [i, 0, 0])), {}, undefined);
  six.json.materials = Array.from({ length: 6 }, (_, index) => ({ emissiveTexture: { index } }));
  // Only the header is read when textures stay as they are. `luma` is the sampling of the first component.
  const jpeg = (side, luma, parts = 3) => {
    const model = textured([Buffer.from([0xff, 0xd8, 0xff, 0xc0, 0, 8 + parts * 3, 8, side >> 8, side & 255, side >> 8, side & 255, parts, ...Array.from({ length: parts }, (_, i) => [i + 1, i ? 0x11 : luma, 0]).flat(), 0xff, 0xd9])], slot);
    model.json.images[0].mimeType = 'image/jpeg';
    return model;
  };
  const points = mode => shown(build({ meshes: [{ primitives: [{ mode, attributes: { POSITION: 0 } }] }], accessors: [{ bufferView: 0, componentType: 5126, type: 'VEC3', count: 300_000 }] }, [{ bytes: Buffer.alloc(3_600_000) }]));
  const cases = [
    [everything(), [], null, null],
    [attributes(4, 4.5), [], phone, /^file 8\.5 MiB \(limit 8\.0 MiB\)$/],
    [indices, [], phone, /^memory while loading 1\d\.\d MiB \(limit 15\.0 MiB\), memory kept \d+\.\d MiB/],
    [nodes, [], phone, /^memory while loading \d\d\.\d MiB/],
    [plain(4096, 2048), ['--max-texture-size', '4096'], phone, /^one texture while loading 2\d\.\d MiB/],
    [plain(2048, 2048), ['--max-texture-size', '2048'], null, null],
    [plain(4096, 4), ['--no-textures'], phone, /^uncompressed image 4096 pixels wide or high \(limit 2048\)$/],
    [textured([png(2048, 2048, () => [0, 0, 0]), png(2048, 2048, () => [9, 0, 0])], slot), ['--no-textures'], phone, /^decoding uncompressed images 4\d\.\d MiB \(limit 32\.0 MiB\)$/],
    [mesh(230_000, false), [], phone, /^memory kept 3\d\.\d MiB \(limit 30\.0 MiB\)$/],
    [mesh(200_000, true), [], null, null],
    [mesh(1_000_000, false), [], both, /memory kept 1\d\d\.\d MiB \(limit 124\.0 MiB\)/],
    [six, ['--max-texture-size', '2048'], phone, /^memory kept 3\d\.\d MiB/],
    [plain(4096, 4096), [], phone, /^decoding uncompressed images 11\d\.\d MiB .*, uncompressed image 4096/],
    [plain(2048, 2048), ['--no-textures'], null, null],
    [jpeg(1400, 0x22), ['--no-textures'], null, null],
    [jpeg(1700, 0x22), ['--no-textures'], phone, /^decoding uncompressed images 32\.2 MiB/],
    [jpeg(1400, 0x11), ['--no-textures'], phone, /^decoding uncompressed images 35\.\d MiB/],
    [jpeg(1800, 0x11, 1), ['--no-textures'], null, null],
    [jpeg(4096, 0x22), ['--no-textures'], both, /^decoding uncompressed images 184\.3 MiB \(limit 128\.0 MiB\)$/],
    [points(0), [], null, null],
    [points(1), [], null, null],
    [plain(6000, 8), [], both, /uncompressed image 6000 pixels wide or high \(limit 4096\)/],
    [attributes(11, 11, 11), [], both, /^file 33\.0 MiB \(limit 32\.0 MiB\)/],
  ];
  await check(cases);
});

const phone = /RAVM010: too large for phones: (.*)\. It should still load on desktop/;
const both = /RAVM010: too large for phones and desktops: (.*?)\. (Try|Make)/;

/** Rows of model, options, who refuses it (null for nobody) and the numbers. */
async function check(cases) {
  await Promise.all(cases.map(async ([model, options, pattern, detail], i) => {
    const { code, stderr } = await convert(model, options);
    assert.equal(code, 0, stderr);
    const lines = stderr.split('\n').filter(line => line.includes('too large'));
    if (!pattern) assert.deepEqual(lines, [], `case ${i}`);
    else assert.match(lines[0]?.match(pattern)?.[1] ?? `no match: ${stderr}`, detail, `case ${i}`);
    if (/uncompressed image/.test(lines[0])) assert.match(lines[0], /Make the uncompressed images smaller/);
  }));

}

test('the reader counts pixels, packed data and each image of a file once', async () => {
  const slot = { emissiveTexture: { index: 0 } };
  const solid = (n, side = 2048) => textured(Array.from({ length: n }, (_, i) => png(side, side, () => [i, 0, 0])), slot);
  // 7 MiB of data that does not compress in an image of 2048 x 2048.
  const random = noise(2048 * 2048 * 3);
  const heavy = textured([png(2048, 2048, (x, y) => [random[(y * 2048 + x) * 3], random[(y * 2048 + x) * 3 + 1] & 7, 0])], slot);
  // The same view three times is decoded once.
  const shared = solid(1);
  shared.json.images = Array.from({ length: 3 }, () => ({ bufferView: 0, mimeType: 'image/png' }));
  shared.json.textures = [0, 1, 2].map(source => ({ source }));
  // Three fallbacks of a KTX2 image that this device can read are not decoded.
  const spare = textured([...Array.from({ length: 3 }, (_, i) => png(2048, 2048, () => [i, 0, 0])), ktx2(4, 4, 157)], slot, [0, 1, 2].map(source => ({ source, extensions: { KHR_texture_basisu: { source: 3 } } })));
  spare.json.images[3].mimeType = 'image/ktx2';
  spare.json.extensionsUsed = ['KHR_texture_basisu'];
  // The reader still looks at their size.
  const wide = textured([png(4096, 8, () => [1, 0, 0]), ktx2(4, 4, 157)], slot, [{ source: 0, extensions: { KHR_texture_basisu: { source: 1 } } }]);
  wide.json.images[1].mimeType = 'image/ktx2';
  wide.json.extensionsUsed = ['KHR_texture_basisu'];
  await check([
    [solid(4), ['--no-textures'], phone, /^decoding uncompressed images 76\.\d MiB \(limit 32\.0 MiB\), pixels of uncompressed images 64\.0 MiB \(limit 32\.0 MiB\)$/],
    [solid(5), ['--no-textures'], both, /^pixels of uncompressed images 80\.0 MiB \(limit 64\.0 MiB\)$/],
    [heavy, ['--no-textures'], phone, /^decoding uncompressed images 35\.\d MiB \(limit 32\.0 MiB\)$/],
    [shared, ['--no-textures'], null, null],
    [spare, [], null, null],
    [wide, [], phone, /^uncompressed image 4096 pixels wide or high \(limit 2048\)$/],
  ]);
});

test('every small image takes whole pages of memory', async () => {
  const dot = png(1, 1, () => [1, 2, 3]);
  const dots = n => textured(Array(n).fill(dot), {});
  await check([
    [dots(1900), ['--no-textures'], null, null],
    [dots(2010), ['--no-textures'], phone, /^decoding uncompressed images 32\.1 MiB \(limit 32\.0 MiB\)$/],
    [dots(2100), ['--no-textures'], both, /^decoding uncompressed images 13\d\.\d MiB \(limit 128\.0 MiB\)$/],
  ]);
});

/** A KTX2 file with one level, as far as the budget reads it. `more` is `[level count, scheme, bytes of metadata]`. */
function ktx2(width, height, vkFormat, bytesPerBlock = 16, block = 4, more = []) {
  const [count = 1, scheme = 0, metadata = 0] = more;
  const level = Math.ceil(width / block) * Math.ceil(height / block) * bytesPerBlock;
  const from = 104 + 44 + metadata;
  const out = Buffer.alloc(from + level);
  Buffer.from([0xab, 0x4b, 0x54, 0x58, 0x20, 0x32, 0x30, 0xbb, 0x0d, 0x0a, 0x1a, 0x0a]).copy(out);
  [vkFormat, 1, width, height, 0, 0, 1, count, scheme, 104, 44, metadata ? 148 : 0, metadata].forEach((value, i) => out.writeUInt32LE(value, 12 + i * 4));
  [from, level, level].forEach((value, i) => out.writeBigUInt64LE(BigInt(value), 80 + i * 8));
  return out;
}

test('KTX2 images that the model has already count with their own format', async () => {
  const own = (...files) => {
    const model = textured(files, { emissiveTexture: { index: 0 } }, files.map((_, source) => ({ extensions: { KHR_texture_basisu: { source } } })));
    model.json.images.forEach(image => { image.mimeType = 'image/ktx2'; });
    return { ...model, json: { ...model.json, extensionsUsed: ['KHR_texture_basisu'], extensionsRequired: ['KHR_texture_basisu'] } };
  };
  const [RGBA8, ASTC] = [37, 157];
  await check([
    [own(ktx2(1024, 1024, ASTC), ktx2(1024, 1024, ASTC)), [], null, null],
    // Below every limit but that of one texture: 16 MiB is more than the reader has at once.
    [own(ktx2(2048, 2048, RGBA8, 4, 1)), [], phone, /^file 16\.0 MiB .*one texture while loading 16\.0 MiB \(limit 15\.0 MiB\)$/],
    // A level count of 0 asks for smaller levels, and one is stored all the same.
    [own(ktx2(2048, 2048, RGBA8, 4, 1, [0])), [], phone, /^file 16\.0 MiB .*one texture while loading 16\.0 MiB/],
    // The transcoder needs 16 bytes for each byte of metadata.
    [own(ktx2(4, 4, 0, 16, 4, [1, 0, MIB / 2])), [], null, null],
    [own(ktx2(4, 4, 0, 16, 4, [1, 0, MIB])), [], phone, /^one texture while loading 16\.\d MiB \(limit 15\.0 MiB\)$/],
  ]);
});

test('the JSON counts in UTF-8, and has a limit of its own', async () => {
  const text = letters => ({ json: { asset: { version: '2.0', extras: { note: letters } } }, bin: Buffer.alloc(0) });
  await check([
    [text('\u754c'.repeat(1.5 * MIB)), [], phone, /^JSON text 4\.5 MiB \(limit 4\.0 MiB\), memory while loading 18\.\d MiB/],
    [text('a'.repeat(1.5 * MIB)), [], null, null],
    [text('a'.repeat(17 * MIB)), [], both, /^JSON text 17\.0 MiB \(limit 16\.0 MiB\), memory while loading/],
  ]);
});

test('objects count once per scene, and meshes that no scene shows not at all', async () => {
  // 300 lights below one node, which several scenes show.
  const lights = (scenes, count = 300) => ({
    json: {
      asset: { version: '2.0' },
      extensionsUsed: ['KHR_lights_punctual'],
      extensions: { KHR_lights_punctual: { lights: [{ type: 'point' }] } },
      nodes: [{ children: Array.from({ length: count }, (_, i) => i + 1) }, ...Array.from({ length: count }, () => ({ extensions: { KHR_lights_punctual: { light: 0 } } }))],
      scenes: Array.from({ length: scenes }, () => ({ nodes: [0] })),
    },
    bin: Buffer.alloc(0),
  });
  // As in the table above, but nothing shows the mesh.
  const count = 500_000;
  const hidden = build({ meshes: [{ primitives: [{ attributes: { POSITION: 0 } }] }], accessors: [{ bufferView: 0, componentType: 5126, type: 'VEC3', count }] }, [{ bytes: Buffer.alloc(count * 12) }]);
  await check([
    [lights(1), [], null, null],
    [lights(13), [], phone, /^memory kept 3\d\.\d MiB \(limit 30\.0 MiB\)$/],
    [lights(20), [], both, /^more than 16384 nodes, primitives, groups around the primitives of shared meshes, lights \(each counts twice\), cameras and scenes together$/],
    [hidden, [], null, null],
    [shown(hidden), [], phone, /^memory kept/],
  ]);
});

test('a group around the parts of a shared mesh counts, but only beside something else', async () => {
  const model = (count, extra) => {
    const part = { attributes: { POSITION: 0 } };
    const built = build({
      cameras: [{ type: 'perspective', perspective: { yfov: 1, znear: 1 } }], meshes: [{ primitives: [part, part] }],
      accessors: [{ bufferView: 0, componentType: 5126, type: 'VEC3', count: 3 }],
    }, [{ bytes: Buffer.alloc(36) }]);
    return { ...built, json: { ...built.json, nodes: Array.from({ length: count }, () => ({ mesh: 0, ...extra })), scenes: [{ nodes: Array.from({ length: count }, (_, i) => i) }] } };
  };
  // Five objects for each node with a camera, and one for the scene.
  await check([
    [model(3300, { camera: 0 }), [], both, /more than 16384 nodes, primitives, groups around the primitives of shared meshes, /],
    [model(3276, { camera: 0 }), [], null, null],
    [model(3300, {}), [], null, null],
  ]);
});

test('long names count as often as the reader keeps them', async () => {
  const lens = { type: 'perspective', perspective: { yfov: 1, znear: 1 } };
  const scene = (nodes, more) => ({ json: { asset: { version: '2.0' }, nodes, scenes: [{ nodes: nodes.map((_, i) => i) }], ...more }, bin: Buffer.alloc(0) });
  // As in BindingTests.ANameWithoutUsableCharactersCountsOnce: nothing is left of the names, however many nodes use them.
  const dots = '.'.repeat(100_000);
  const light = { KHR_lights_punctual: { light: 0 } };
  const cleaned = scene(Array.from({ length: 1600 }, () => ({ camera: 0, extensions: light })), {
    cameras: [{ name: dots, ...lens }], extensionsUsed: ['KHR_lights_punctual'], extensions: { KHR_lights_punctual: { lights: [{ name: dots, type: 'point' }] } },
  });
  // 1600 cameras with a name of their own that is 20,000 long: 62 MiB.
  const shared = scene(Array.from({ length: 1600 }, () => ({ camera: 0 })), { cameras: [{ name: 'a'.repeat(20_000), ...lens }] });
  // Clips that move the same node share the path.
  const moved = count => {
    const model = scene([{ name: 'a'.repeat(100_000) }], {
      accessors: [{ bufferView: 0, componentType: 5126, type: 'SCALAR', count: 2, min: [0], max: [1] }, { bufferView: 1, componentType: 5126, type: 'VEC3', count: 2 }],
      bufferViews: [{ buffer: 0, byteLength: 8 }, { buffer: 0, byteOffset: 8, byteLength: 24 }], buffers: [{ byteLength: 32 }],
      animations: Array.from({ length: count }, () => ({ samplers: [{ input: 0, output: 1 }], channels: [{ sampler: 0, target: { node: 0, path: 'translation' } }] })),
    });
    const bin = Buffer.alloc(32);
    bin.writeFloatLE(1, 4);
    return { ...model, bin };
  };
  // The same where a scene shows only the first node, or where a clip or a skin asks for all of them.
  const hidden = { ...shared, json: { ...shared.json, scenes: [{ nodes: [0] }] } };
  const all = shared.json.nodes.map((_, i) => i);
  const boned = { ...hidden, json: { ...hidden.json, nodes: [{ camera: 0, skin: 0 }, ...shared.json.nodes.slice(1)], skins: [{ joints: all.slice(1) }] } };
  const aimed = moved(1600);
  aimed.json = { ...aimed.json, nodes: shared.json.nodes, cameras: shared.json.cameras, scenes: [{ nodes: [0] }], animations: aimed.json.animations.map((clip, node) => ({ ...clip, channels: [{ sampler: 0, target: { node, path: 'translation' } }] })) };
  await check([
    [cleaned, [], null, null],
    [shared, [], phone, /^memory kept 6\d\.\d MiB/],
    [hidden, [], null, null],
    [boned, [], phone, /^memory kept 6\d\.\d MiB/],
    [aimed, [], phone, /^memory kept 6\d\.\d MiB/],
    [moved(700), [], null, null],
  ]);
});

test('names of parts that nothing shows cost nothing, and shared ones are cleaned once', () => {
  const measured = (nodes, more, shown = nodes.map((_, i) => i)) => {
    const json = { asset: { version: '2.0' }, nodes, scenes: [{ nodes: shown }], ...more };
    return measure(json, json, writeGlb(json, Buffer.alloc(0)), Buffer.alloc(0), [], []).kept;
  };
  const part = { attributes: {}, mode: 0 };
  const mesh = name => ({ meshes: [{ name, primitives: Array(100).fill(part) }] });
  const light = name => ({ extensions: { KHR_lights_punctual: { lights: [{ name, type: 'point' }] } } });
  const lit = { extensions: { KHR_lights_punctual: { light: 0 } } };
  const long = 'a'.repeat(1000);
  for (const [node, more, copies] of [[{ mesh: 0 }, mesh, 101], [lit, light, 2]]) {
    const extra = shown => measured([{}, node], more(long), shown) - measured([{}, node], more('a'), shown);
    // Only the JSON itself: its text in the table and in an object.
    assert.ok(extra([0]) <= 3 * 999, `${extra([0])}`);
    assert.ok(extra([0, 1]) >= 2 * 999 * copies, `${extra([0, 1])}`);
  }

  // What is below a joint has no name either, unless a scene or a clip reaches it.
  const bones = [{ skin: 0 }, { children: [2] }, { name: long }];
  const skins = { skins: [{ joints: [1] }] };
  assert.ok(measured(bones, skins, [0, 1]) - measured(bones, skins, [0]) >= 2 * 999);

  // Cleaning takes as long as the name, so it must not happen for each node.
  const { replace } = String.prototype;
  const cleanings = count => {
    let calls = 0;
    String.prototype.replace = function (...args) {
      if (this.length === 1000) calls++;
      return replace.apply(this, args);
    };
    try {
      measured(Array.from({ length: count }, () => ({ mesh: 0, camera: 0, ...lit })), { ...mesh(long), ...light(long), cameras: [{ name: long }] });
    } finally {
      String.prototype.replace = replace;
    }
    return calls;
  };
  assert.deepEqual([cleanings(1), cleanings(500)], [3, 3]);
});

test('vertices of 16 bits need no more room than others', async () => {
  // 5.2 MiB of texture coordinates without a stride: unpacked once beside the result, not twice.
  const count = Math.floor(5.2 * MIB / 4);
  await check([[shown(build({ meshes: [{ primitives: [{ attributes: { TEXCOORD_2: 0 }, mode: 0 }] }], accessors: [{ bufferView: 0, componentType: 5123, normalized: true, type: 'VEC2', count }] }, [{ bytes: Buffer.alloc(count * 4) }])), [], null, null]]);
});

test('each use of a material needs a copy, and each warning its text', async () => {
  const model = (n, materials, attributes) => {
    const at = { bufferView: 0, componentType: 5126, type: 'VEC3', count: 3 };
    const primitives = Array.from({ length: n }, (_, i) => ({ attributes, material: i % materials.length }));
    return shown(build({ materials, meshes: [{ primitives }], accessors: [at] }, [{ bytes: Buffer.alloc(36) }]));
  };
  const plain = { POSITION: 0, NORMAL: 0 };
  const colored = { ...plain, COLOR_0: 0 };
  const some = n => Array.from({ length: n }, () => ({}));
  const n = 3100;
  await check([
    [model(n, some(n), plain), [], null, null],
    [model(n, some(1), colored), [], null, null],
    [model(n, some(n), colored), [], phone, /^memory kept 3\d\.\d MiB \(limit 30\.0 MiB\)$/],
  ]);
});

test('warnings that every primitive repeats take memory too', async () => {
  const model = (n, material, uv) => {
    const at = type => ({ bufferView: 0, componentType: 5126, type, count: 3 });
    const attributes = { POSITION: 0, NORMAL: 0, ...(uv ? { TEXCOORD_0: 1 } : {}) };
    const pixel = png(1, 1, () => [1, 2, 3]);
    const parts = build({}, [{ bytes: Buffer.alloc(36) }, { bytes: pixel }]);
    return shown({ ...parts, json: { ...parts.json, extensionsUsed: ['KHR_materials_transmission', 'KHR_materials_volume'], images: [{ bufferView: 1, mimeType: 'image/png' }], textures: [{ source: 0 }], materials: [material], meshes: [{ primitives: Array.from({ length: n }, () => ({ attributes, material: 0 })) }], accessors: [at('VEC3'), at('VEC2')] } });
  };
  const data = { KHR_materials_transmission: { transmissionFactor: 0.5 }, KHR_materials_volume: { thicknessFactor: 1 } };
  const normalTexture = { index: 0 };
  const n = 5000;
  // One material each, so that only the text makes the difference.
  await check([
    [model(n, {}, false), ['--no-textures'], null, null],
    [model(n, { extensions: data }, false), ['--no-textures'], phone, /^memory kept 3\d\.\d MiB \(limit 30\.0 MiB\)$/],
    [model(n, { normalTexture, occlusionTexture: { index: 0 }, emissiveTexture: { index: 0 } }, false), ['--no-textures'], phone, /^memory kept 3\d\.\d MiB/],
    [model(4500, {}, true), ['--no-textures'], null, null],
    [model(4500, { normalTexture, extensions: { KHR_materials_clearcoat: { clearcoatNormalTexture: { index: 0 } } } }, true), ['--no-textures'], phone, /^memory kept 3\d\.\d MiB/],
  ]);
});

test('whole numbers that fit in 64 bits need no text', async () => {
  const kept = number => {
    const json = parseJson(`{"asset":{"version":"2.0"},"extras":[${Array(20_000).fill(number).join()}]}`);
    return measure(json, json, writeGlb(json, Buffer.alloc(0)), Buffer.alloc(0), [], []).kept;
  };
  const plain = kept('7');
  for (const number of ['9007199254740993', '18446744073709551615', '-9223372036854775808']) assert.equal(kept(number), plain, number);
  for (const number of ['18446744073709551616', '-9223372036854775809']) assert.ok(kept(number) > plain + 20_000 * 60, number);
});

test('limits of the structure hold on every device, also for parts that nothing uses', async () => {
  const text = json => ({ json: { asset: { version: '2.0' }, ...json }, bin: Buffer.alloc(0) });
  const chain = n => text({ nodes: Array.from({ length: n }, (_, i) => (i + 1 < n ? { children: [i + 1] } : {})) });
  const numbers = (...counts) => text({ accessors: counts.map(count => ({ componentType: 5126, type: 'SCALAR', count })) });
  // The innermost of `n` lists is `n` values below the root.
  const lists = n => {
    let value = [];
    for (let i = 1; i < n; i++) value = [value];
    return text({ extras: value });
  };
  await check([
    [chain(128), [], null, null],
    [chain(129), [], both, /^more than 128 nodes below each other$/],
    [numbers(16 * MIB - 1, 1), [], null, null],
    [numbers(16 * MIB, 1), [], both, /^16777217 elements in all accessors \(limit 16777216\)$/],
    [lists(64), [], null, null],
    [lists(65), [], both, /^JSON values nested 65 deep \(limit 64\)$/],
  ]);
});
