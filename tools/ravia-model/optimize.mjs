// One model: read, pack geometry and textures, write, and compare the finished file with the input.
import { isDeepStrictEqual } from 'node:util';
import { BASISU, BinWriter, MESHOPT, ModelError, align, list, parseJson, rangeKey, requireExtension, split, writeGlb } from './gltf.mjs';
import { pack, packedView, plan, unpack } from './geometry.mjs';
import { measure, warning } from './budget.mjs';
import { checkImage, mimeType } from './images.mjs';
import { encodeAll, knownSlots, label, planTextures, unknownUses } from './textures.mjs';

/** Packs a model that `readModel` returned. Returns the GLB and the numbers for the report. */
export async function optimize(model, options) {
  const warnings = [];
  const warn = text => warnings.push(text);
  if (model.others) warn('chunks that glTF does not define are not kept');
  const json = structuredClone(model.json);

  const packed = await pack(model.views, plan(json));
  const images = planTextures(json, model.images, options, warn);
  images.forEach((image, i) => { if (!image.job) checkImage(image.bytes, json.images[i].mimeType, label(json.images[i], i)); });
  await encodeAll(images);

  const bin = new BinWriter();
  const views = list(json.bufferViews);
  const out = views.slice();
  const fallback = packed.some(Boolean) ? { byteLength: 0, extensions: { [MESHOPT]: { fallback: true } } } : null;

  // The first encoded image takes the view of its original, unless something still reads the original.
  const used = new Set(list(json.accessors).flatMap(a => [a.bufferView, a.sparse?.indices?.bufferView, a.sparse?.values?.bufferView]));
  images.forEach((image, i) => { if (!image.job) used.add(json.images[i].bufferView); });
  const own = new Map();
  images.forEach((image, i) => {
    const view = json.images[i].bufferView;
    if (image.job && view !== undefined && !used.has(view) && !own.has(view)) own.set(view, i);
  });

  for (let v = 0; v < views.length; v++) {
    if (packed[v]) {
      out[v] = packedView(views[v], packed[v], bin.add(packed[v].bytes), 1, fallback.byteLength);
      fallback.byteLength = align(fallback.byteLength + views[v].byteLength);
    } else {
      const bytes = own.has(v) ? images[own.get(v)].bytes : model.views[v];
      out[v] = { ...views[v], buffer: 0, byteOffset: bin.add(bytes), byteLength: bytes.length };
    }
  }

  images.forEach((image, i) => {
    const entry = json.images[i];
    if (image.job ? own.get(entry.bufferView) !== i : entry.uri !== undefined) {
      entry.bufferView = out.push({ buffer: 0, byteOffset: bin.add(image.bytes), byteLength: image.bytes.length }) - 1;
    }
    delete entry.uri;
    entry.mimeType = mimeType(image.bytes);
  });

  if (out.length) json.bufferViews = out;
  const [first] = list(json.buffers);
  if (bin.length) {
    const { uri: _, ...rest } = first ?? {};
    json.buffers = [{ ...rest, byteLength: bin.length }];
    if (fallback) json.buffers.push(fallback);
  } else {
    delete json.buffers; // no view and no image reads them
  }
  list(model.json.buffers).slice(1).forEach((buffer, i) => {
    if ('name' in buffer || 'extras' in buffer || 'extensions' in buffer) warn(`the name, extras or extensions of buffer ${i + 1} are lost: the result has one buffer`);
  });
  if (fallback) requireExtension(json, MESHOPT);
  if (images.some(image => image.job)) requireExtension(json, BASISU);

  const glb = writeGlb(json, bin.toBuffer());
  await verify(model, glb, images);

  const large = warning(measure(json, model.json, glb, bin, packed, images));
  if (large) warn(large);

  return {
    glb,
    warnings,
    report: {
      input: model.files.reduce((sum, file) => sum + file.bytes.length, 0),
      output: glb.length,
      packedViews: packed.filter(Boolean).length,
      images: images.filter(image => image.job).map(({ job, source, bytes }) => ({ name: job.name, role: job.role, from: [job.width, job.height, model.images[source].length], to: [job.width >> job.drop, job.height >> job.drop, bytes.length] })),
    },
  };
}

const without = (object, ...keys) => Object.fromEntries(Object.entries(object ?? {}).filter(([key]) => !keys.includes(key)));

function same(actual, expected, what) {
  if (!isDeepStrictEqual(actual, expected)) throw new ModelError(`internal error: ${what} changed; please report this and set Optimize="false"`);
}

/** Reads the finished file and compares everything in it with the input, except for what this tool replaces. */
export async function verify(model, glb, images) {
  const { text, bin } = split(glb);
  const now = parseJson(text);
  const before = model.json;
  const replaced = ['buffers', 'bufferViews', 'images', 'textures', 'materials', 'extensionsUsed', 'extensionsRequired'];
  same(without(now, ...replaced), without(before, ...replaced), 'the scene');
  for (const key of ['extensionsUsed', 'extensionsRequired']) same(list(now[key]).filter(name => list(before[key]).includes(name)), list(before[key]), key);

  // Many views and images may share their data. The same two ranges, decoded in the same way, are compared once.
  const compared = new Set();
  const once = async (name, parts, compare) => {
    const key = parts.join(' ');
    if (compared.has(key)) return;
    if (!(await compare())) same(1, 0, `the data of ${name}`);
    compared.add(key);
  };

  // Buffer views: the same description and, once decoded, the same bytes.
  const imageViews = new Set(list(now.images).map(image => image.bufferView));
  const accessorViews = new Set(list(before.accessors).flatMap(a => [a.bufferView, a.sparse?.indices?.bufferView, a.sparse?.values?.bufferView]));
  for (const [i, view] of list(before.bufferViews).entries()) {
    const next = now.bufferViews[i];
    const moved = ['buffer', 'byteOffset', 'byteLength', 'extensions'];
    same(without(next, ...moved), without(view, ...moved), `buffer view ${i}`);
    same(without(next.extensions, MESHOPT), without(view.extensions), `buffer view ${i}`);
    if (imageViews.has(i) && !accessorViews.has(i)) continue;
    same(next.byteLength, view.byteLength, `buffer view ${i}`);
    const packed = next.extensions?.[MESHOPT];
    const from = packed ? [packed.byteOffset, packed.byteLength, packed.byteStride, packed.count, packed.mode] : [next.byteOffset, next.byteLength];
    await once(`buffer view ${i}`, [rangeKey(model.views[i]), ...from], async () => model.views[i].equals(packed ? await unpack(next, bin) : bin.subarray(next.byteOffset, next.byteOffset + next.byteLength)));
  }

  // Images: the same entries, and the same bytes unless the image was encoded.
  for (const [i, image] of list(now.images).entries()) {
    const source = before.images[images[i].source];
    same(without(image, 'uri', 'bufferView', 'mimeType'), without(source, 'uri', 'bufferView', 'mimeType'), `image ${i}`);
    const view = now.bufferViews[image.bufferView];
    const bytes = bin.subarray(view.byteOffset, view.byteOffset + view.byteLength);
    const expected = images[i].job ? images[i].bytes : model.images[i];
    await once(`image ${i}`, [rangeKey(expected), view.byteOffset, view.byteLength], () => bytes.equals(expected));
  }

  // Textures and materials: follow each reference to the image it started from.
  const origin = index => {
    const texture = now.textures?.[index];
    if (!texture) return index;
    const extension = texture.extensions?.[BASISU];
    const encoded = extension && images[extension.source]?.job;
    const extensions = encoded ? without(texture.extensions, BASISU) : texture.extensions;
    return { ...without(texture, 'source', 'extensions'), ...(extensions && Object.keys(extensions).length ? { extensions } : {}), source: encoded ? images[extension.source].source : texture.source };
  };
  const plain = texture => ({ ...without(texture, 'extensions'), ...(texture.extensions && Object.keys(texture.extensions).length ? { extensions: texture.extensions } : {}), source: texture.source });
  list(before.textures).forEach((texture, i) => same(origin(i), plain(texture), `texture ${i}`));
  // Only the known slots may point to another texture. Everything else in a material is compared as it is.
  const resolved = (materials, find) => list(materials).map(material => {
    const copy = structuredClone(material);
    for (const { info } of knownSlots(copy)) info.index = find(info.index);
    return copy;
  });
  same(resolved(now.materials, origin), resolved(before.materials, index => (before.textures?.[index] ? plain(before.textures[index]) : index)), 'a material');

  // What something unknown uses has not even moved.
  const foreign = unknownUses(before);
  for (const [t, texture] of list(before.textures).entries()) {
    if (!foreign.textures.has(t)) continue;
    same(now.textures[t], texture, `texture ${t}`);
    foreign.images.add(texture.source);
  }
  for (const i of foreign.images) if (images[i]?.job) same(1, 0, `image ${i}`);
}
