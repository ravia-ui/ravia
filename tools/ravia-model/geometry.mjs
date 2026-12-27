// EXT_meshopt_compression for whole buffer views. Nothing is quantized, merged or reordered: the decoded bytes are the
// input bytes.
import { MESHOPT, ModelError, align, list, rangeKey } from './gltf.mjs';

const COMPONENT_BYTES = { 5120: 1, 5121: 1, 5122: 2, 5123: 2, 5125: 4, 5126: 4 };
export const COMPONENTS = { SCALAR: 1, VEC2: 2, VEC3: 3, VEC4: 4, MAT2: 4, MAT3: 9, MAT4: 16 };

/** Bytes of one element, with the column padding that glTF asks for in small matrices. */
export function elementBytes(accessor) {
  const component = COMPONENT_BYTES[accessor.componentType];
  const count = COMPONENTS[accessor.type];
  if (!component || !count) throw new ModelError(`has an accessor of unknown type (${accessor.componentType}, ${accessor.type})`);
  const rows = { MAT2: 2, MAT3: 3, MAT4: 4 }[accessor.type];
  return rows ? align(rows * component) * rows : component * count;
}

/** How every buffer view can be packed: `{ mode, stride, count }`, or null to store it as it is. */
export function plan(json) {
  const accessors = list(json.accessors);
  const views = list(json.bufferViews);
  const indices = new Set();
  const others = new Set();
  const use = (set, accessor) => { if (accessor !== undefined) set.add(accessor); };
  for (const mesh of list(json.meshes)) {
    for (const primitive of list(mesh.primitives)) {
      use(indices, primitive.indices);
      for (const group of [primitive.attributes, ...list(primitive.targets)]) Object.values(group ?? {}).forEach(a => use(others, a));
    }
  }
  for (const animation of list(json.animations)) {
    for (const sampler of list(animation.samplers)) {
      use(others, sampler.input);
      use(others, sampler.output);
    }
  }
  for (const skin of list(json.skins)) use(others, skin.inverseBindMatrices);

  const excluded = new Set(list(json.images).map(image => image.bufferView));
  const users = views.map(() => []);
  accessors.forEach((accessor, i) => {
    if (accessor.sparse) {
      [accessor.bufferView, accessor.sparse.indices?.bufferView, accessor.sparse.values?.bufferView].forEach(v => excluded.add(v));
    } else if (accessor.bufferView !== undefined) {
      if (!users[accessor.bufferView]) throw new ModelError(`accessor ${i} names a buffer view that does not exist`);
      users[accessor.bufferView].push(i);
    }
  });

  return views.map((view, v) => {
    const used = users[v];
    if (!used.length || excluded.has(v)) return null;
    const index = used.some(a => indices.has(a));
    if (index && used.some(a => others.has(a))) return null;
    const strides = new Set(used.map(a => view.byteStride ?? elementBytes(accessors[a])));
    const [stride] = strides;
    if (strides.size !== 1 || view.byteLength % stride !== 0) return null;
    if (index ? stride !== 2 && stride !== 4 : stride % 4 !== 0 || stride > 252) return null;
    return { mode: index ? 'INDICES' : 'ATTRIBUTES', stride, count: view.byteLength / stride };
  });
}

/** Packs the views of `plans`. A view that would not get smaller stays as it is (null). */
export async function pack(views, plans) {
  if (!plans.some(Boolean)) return plans.map(() => null);
  const { MeshoptEncoder } = await import('meshoptimizer/encoder');
  await MeshoptEncoder.ready;
  const done = new Map(); // views of the same bytes share the packed bytes too
  return plans.map((p, i) => {
    if (!p) return null;
    const key = `${rangeKey(views[i])} ${p.mode} ${p.stride}`;
    // The encoder reads the indices as 16- or 32-bit numbers in place, so the copy must be aligned.
    if (!done.has(key)) done.set(key, Buffer.from(MeshoptEncoder.encodeGltfBuffer(new Uint8Array(views[i]), p.count, p.stride, p.mode, 0)));
    return done.get(key).length < views[i].length ? { ...p, bytes: done.get(key) } : null;
  });
}

/** Rewrites one packed view: the data is in the binary chunk, the view itself points into the empty fallback buffer. */
export function packedView(view, packed, offset, fallbackBuffer, fallbackOffset) {
  const { byteOffset: _, ...rest } = view;
  return {
    ...rest,
    buffer: fallbackBuffer,
    byteOffset: fallbackOffset,
    extensions: {
      ...view.extensions,
      [MESHOPT]: { buffer: 0, byteOffset: offset, byteLength: packed.bytes.length, byteStride: packed.stride, mode: packed.mode, count: packed.count },
    },
  };
}

/** Decodes a packed view again, for the check of the finished file. */
export async function unpack(view, bin) {
  const { MeshoptDecoder } = await import('meshoptimizer/decoder');
  await MeshoptDecoder.ready;
  const ext = view.extensions[MESHOPT];
  const out = new Uint8Array(ext.count * ext.byteStride);
  MeshoptDecoder.decodeGltfBuffer(out, ext.count, ext.byteStride, bin.subarray(ext.byteOffset ?? 0, (ext.byteOffset ?? 0) + ext.byteLength), ext.mode, 'NONE');
  return Buffer.from(out);
}
