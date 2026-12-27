// Turns PNG and JPEG images into Basis Universal KTX2 files. The material slot decides how an image is encoded.
import { closeSync, openSync } from 'node:fs';
import { availableParallelism } from 'node:os';
import { Worker } from 'node:worker_threads';
import { FILES, VENDOR } from './fetch.mjs';
import { BASISU, ModelError, list, rangeKey } from './gltf.mjs';
import { imageSize } from './images.mjs';
import { checkKtx2, dropLevels, isKtx2, levelsToDrop } from './ktx2.mjs';

/**
 * Every texture slot of glTF and of its extensions that this tool knows, by the full path in a material: an extension
 * of someone else may use the same words for something else.
 */
const SLOTS = {
  'pbrMetallicRoughness.baseColorTexture': 'srgb',
  'pbrMetallicRoughness.metallicRoughnessTexture': 'linear',
  normalTexture: 'normal',
  emissiveTexture: 'srgb',
  occlusionTexture: 'linear',
  'extensions.KHR_materials_clearcoat.clearcoatTexture': 'linear',
  'extensions.KHR_materials_clearcoat.clearcoatRoughnessTexture': 'linear',
  'extensions.KHR_materials_clearcoat.clearcoatNormalTexture': 'normal',
  'extensions.KHR_materials_sheen.sheenColorTexture': 'srgb',
  'extensions.KHR_materials_sheen.sheenRoughnessTexture': 'linear',
  'extensions.KHR_materials_specular.specularTexture': 'linear',
  'extensions.KHR_materials_specular.specularColorTexture': 'srgb',
  'extensions.KHR_materials_transmission.transmissionTexture': 'linear',
  'extensions.KHR_materials_volume.thicknessTexture': 'linear',
  'extensions.KHR_materials_iridescence.iridescenceTexture': 'linear',
  'extensions.KHR_materials_iridescence.iridescenceThicknessTexture': 'linear',
  'extensions.KHR_materials_anisotropy.anisotropyTexture': 'linear',
  'extensions.KHR_materials_diffuse_transmission.diffuseTransmissionTexture': 'linear',
  'extensions.KHR_materials_diffuse_transmission.diffuseTransmissionColorTexture': 'srgb',
};
const PATHS = Object.entries(SLOTS).map(([name, role]) => [name.split('.'), role]);

/** The known texture references of one material: `{ info, role }`. */
export function knownSlots(material) {
  return PATHS.map(([names, role]) => ({ info: names.reduce((node, name) => node?.[name], material), role })).filter(({ info }) => Number.isInteger(info?.index));
}

/** `3`, `{ index: 3 }` or lists of them. */
const numbersIn = value => (Array.isArray(value) ? value.flatMap(numbersIn) : [value?.index ?? value].filter(Number.isInteger));

/**
 * Textures and images that something unknown seems to use, judged by its words. They keep their entries and bytes. A
 * number may just as well mean something of the extension's own, so one without a texture or image is no error.
 */
export function unknownUses(json) {
  const known = new Set(list(json.materials).flatMap(material => knownSlots(material).map(({ info }) => info)));
  const textures = new Set();
  const images = new Set();
  const visit = (node, foreign) => {
    if (!node || typeof node !== 'object') return;
    for (const [key, value] of Object.entries(node)) {
      if (key === 'extras') continue;
      const inner = foreign || key === 'extensions';
      if (/textures?$/i.test(key) && !known.has(value)) {
        if (Number.isInteger(value?.index)) textures.add(value.index);
        if (inner) numbersIn(value).forEach(index => textures.add(index));
      } else if (inner && /images?$/i.test(key)) numbersIn(value).forEach(index => images.add(index));
      visit(value, inner);
    }
  };
  visit(json, false);
  // EXT_texture_webp and its like name another image of the same texture.
  for (const texture of list(json.textures)) {
    for (const [name, value] of Object.entries(texture.extensions ?? {})) if (name !== BASISU && Number.isInteger(value?.source)) images.add(value.source);
  }
  // Only what is there: another number means something else, and may be that of an image which this tool adds.
  const present = (set, items) => new Set([...set].filter(index => index in list(items)));
  return { textures: present(textures, json.textures), images: present(images, json.images) };
}

/** BASISU_ENCODER_MAX_SOURCE_IMAGE_PIXELS of the pinned encoder, which cannot shrink an image before it encodes it. */
const MAX_PIXELS = 12582912;

const powerOfTwo = n => n > 0 && (n & (n - 1)) === 0;

/** Why an image has to stay as it is, or null. */
function obstacle(size) {
  if (!size) return 'is neither PNG nor JPEG';
  if (!powerOfTwo(size.width) || !powerOfTwo(size.height) || size.width < 4 || size.height < 4) return `is ${size.width}x${size.height}, and only sides that are a power of two and at least 4 can be compressed`;
  if (size.width * size.height > MAX_PIXELS) return `is ${size.width}x${size.height}, and the encoder takes at most 12.5 million pixels; make it smaller first`;
  return null;
}

export const label = (image, i) => `image ${i}${typeof image.name === 'string' && image.name ? ` "${image.name}"` : ''}`;

/**
 * Plans the conversion and rewrites `json.textures`, `json.images` and the material slots.
 * `images` gets one entry per image of the new model: `{ bytes, source, job? }`.
 */
export function planTextures(json, bytes, options, warn) {
  const images = bytes.map((b, i) => ({ bytes: b, source: i }));
  if (!options.textures || !images.length) return images;
  const textures = list(json.textures);
  // Converting an image makes KHR_texture_basisu required, and then the reader takes no fallback for any texture.
  if (!list(json.extensionsRequired).includes(BASISU) && textures.some(texture => texture.extensions?.[BASISU] && texture.source !== undefined)) {
    if (textures.some(texture => !texture.extensions?.[BASISU])) warn('PNG and JPEG images stay uncompressed: the model has KTX2 textures with a fallback, which would stop working');
    return images;
  }

  const slots = textures.map(() => new Map()); // texture -> role -> references
  for (const { info, role } of list(json.materials).flatMap(knownSlots)) {
    const roles = slots[info.index];
    if (!roles) throw new ModelError(`a material names texture ${info.index}, which does not exist`);
    if (!roles.has(role)) roles.set(role, []);
    roles.get(role).push(info);
  }
  const foreign = unknownUses(json);

  const sizes = bytes.map(imageSize);
  const converted = new Map(); // "image role" -> new image index
  const warned = new Set();
  const original = textures.length;
  // An image that something unknown still reads must keep its own entry.
  const keep = new Set(foreign.images);
  textures.forEach((texture, t) => {
    if (slots[t].size === 0 || foreign.textures.has(t) || texture.extensions?.[BASISU]) keep.add(texture.source);
  });

  const convert = (source, role) => {
    const key = `${source} ${role}`;
    if (converted.has(key)) return converted.get(key);
    let index = source;
    if (keep.has(source) || images[source].job) {
      index = images.length;
      json.images.push(structuredClone(json.images[source]));
      images.push({ bytes: images[source].bytes, source });
    }
    const size = sizes[source];
    const name = label(json.images[source], source);
    const drop = levelsToDrop(size.width, size.height, options.maxTextureSize);
    if (Math.max(size.width, size.height) >> drop > options.maxTextureSize && !warned.has(source)) {
      warn(`${name} stays ${size.width >> drop}x${size.height >> drop}: its short side cannot be less than 4`);
      warned.add(source);
    }
    images[index].job = { ...size, role, drop, name };
    converted.set(key, index);
    return index;
  };

  for (let t = 0; t < original; t++) {
    const texture = textures[t];
    const { source } = texture;
    if (source === undefined || texture.extensions?.[BASISU]) continue;
    if (!images[source]) throw new ModelError(`texture ${t} names an image that does not exist`);
    if (slots[t].size === 0) {
      if (!isKtx2(bytes[source]) && !warned.has(source)) warn(`${label(json.images[source], source)} stays uncompressed: no material slot that this tool knows uses it`);
      warned.add(source);
      continue;
    }
    const reason = obstacle(sizes[source]);
    if (reason) {
      if (!isKtx2(bytes[source]) && !warned.has(source)) warn(`${label(json.images[source], source)} stays uncompressed: it ${reason}`);
      warned.add(source);
      continue;
    }
    // The first role takes the texture itself unless an unknown slot needs the original; every other role gets a copy.
    let taken = foreign.textures.has(t);
    for (const [role, references] of slots[t]) {
      const { source: _, ...rest } = texture;
      const next = { ...rest, extensions: { ...texture.extensions, [BASISU]: { source: convert(source, role) } } };
      if (!taken) {
        textures[t] = next;
        taken = true;
      } else {
        const index = textures.push(structuredClone(next)) - 1;
        for (const info of references) info.index = index;
      }
    }
  }
  return images;
}

/** One question to a thread. Also fails when the thread ends without an answer, which would otherwise wait forever. */
function ask(worker, message) {
  return new Promise((resolve, reject) => {
    // Only these: terminate() waits for a listener of its own.
    const done = settle => value => {
      worker.off('message', answered).off('error', failed).off('exit', ended);
      settle(value);
    };
    const answered = done(resolve);
    const failed = done(reject);
    const ended = done(code => reject(new Error(`a thread of the encoder ended early (exit code ${code})`)));
    worker.on('message', answered).on('error', failed).on('exit', ended);
    worker.postMessage(message);
  });
}

/** Encodes every planned image. The threads only change the time, not the bytes: each image has an encoder of its own. */
export async function encodeAll(images) {
  // Images with the same bytes and role are encoded once.
  const groups = new Map();
  for (const image of images) {
    if (!image.job) continue;
    const key = `${rangeKey(image.bytes)} ${image.job.role}`;
    if (!groups.has(key)) groups.set(key, []);
    groups.get(key).push(image);
  }
  if (!groups.size) return;
  // Fails here with the name of a missing file. An error in a thread would look like a damaged image.
  for (const [, local] of FILES) closeSync(openSync(new URL(local, VENDOR), 'r'));
  // Largest first, so that one big image does not run alone at the end.
  const queue = [...groups.values()].sort(([a], [b]) => b.job.width * b.job.height - a.job.width * a.job.height);
  const workers = [];
  const work = async worker => {
    for (let group = queue.shift(); group; group = queue.shift()) {
      const { name, drop, width, height, jpeg, role } = group[0].job;
      const reply = await ask(worker, { bytes: new Uint8Array(group[0].bytes), jpeg, width, height, role });
      if (reply.error) throw new ModelError(`${name}: ${reply.error}`);
      const bytes = dropLevels(Buffer.from(reply.result), drop);
      checkKtx2(bytes, width >> drop, height >> drop, role === 'srgb');
      for (const image of group) image.bytes = bytes;
    }
  };
  try {
    // All threads start before the first one gets work: if one cannot start, the others are ended below.
    const count = Math.min(queue.length, 4, Math.max(1, availableParallelism() >> 1));
    while (workers.length < count) workers.push(new Worker(new URL('encoder.mjs', import.meta.url)));
    await Promise.all(workers.map(work));
  } finally {
    await Promise.all(workers.map(worker => worker.terminate()));
  }
}
