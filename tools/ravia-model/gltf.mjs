// Reads a .gltf or .glb with everything it references, and writes one .glb. The JSON is edited in place: whatever this
// tool does not know keeps its place and its value.
import { lstatSync, readFileSync, realpathSync } from 'node:fs';
import path from 'node:path';

export const MESHOPT = 'EXT_meshopt_compression';
export const BASISU = 'KHR_texture_basisu';

const JSON_CHUNK = 0x4e4f534a;
const BIN_CHUNK = 0x004e4942;

/** A problem with the model or its options. The message is shown to the developer as a build error. */
export class ModelError extends Error {}

export const align = (n, to = 4) => Math.ceil(n / to) * to;
export const list = value => value ?? [];

/** The most that a model may hold, in its files or spread out in the result. Ravia loads a sixteenth of it at most. */
const MAX_BYTES = 512 * 1024 * 1024;

const buffersSeen = new WeakMap();
let nextBuffer = 0;

/** The same text for the same bytes in memory, so that shared data is packed and stored once. */
export function rangeKey(bytes) {
  if (!buffersSeen.has(bytes.buffer)) buffersSeen.set(bytes.buffer, nextBuffer++);
  return `${buffersSeen.get(bytes.buffer)}:${bytes.byteOffset}:${bytes.length}`;
}

/**
 * JSON.parse that keeps every digit: a whole number that a double cannot hold exactly becomes a BigInt. A number with a
 * point or an exponent stays a double. Minus zero becomes 0, as JSON.stringify writes it. Refuses what JSON.parse allows
 * and Ravia's reader does not: one name twice in an object, and half of a surrogate pair (document.rs, strings.rs).
 */
export function parseJson(text) {
  JSON.parse(text); // Checks the grammar and names the place of an error. What follows can rely on it.
  let at = 0;
  const number = /[-+.\deE]+/y;
  const next = () => {
    while (' \t\r\n,:'.includes(text[at])) at++;
    return text[at];
  };
  const string = () => {
    const from = at++;
    let escaped = false;
    for (; text[at] !== '"'; at++) {
      if (text[at] !== '\\') continue;
      escaped = true;
      at++;
    }
    at++;
    if (!escaped) return text.slice(from + 1, at - 1);
    const result = JSON.parse(text.slice(from, at));
    if (!result.isWellFormed()) throw new ModelError(`has a text with half of a character: ${text.slice(from, at).slice(0, 60)}`);
    return result;
  };
  const value = () => {
    const first = next();
    if (first === '"') return string();
    if (first === '{') {
      const entries = [];
      for (at++; next() !== '}';) entries.push([string(), value()]);
      at++;
      const object = Object.fromEntries(entries); // unlike an assignment also right for the name __proto__
      if (Object.keys(object).length !== entries.length) {
        const seen = new Set();
        const [name] = entries.find(([name]) => seen.size === seen.add(name).size);
        throw new ModelError(`has the name ${JSON.stringify(name).slice(0, 60)} twice in one JSON object`);
      }
      return object;
    }
    if (first === '[') {
      const items = [];
      for (at++; next() !== ']';) items.push(value());
      at++;
      return items;
    }
    for (const [word, constant] of [['true', true], ['false', false], ['null', null]]) {
      if (first !== word[0]) continue;
      at += word.length;
      return constant;
    }
    number.lastIndex = at;
    const [token] = number.exec(text);
    at += token.length;
    const double = Number(token);
    if (/^-?\d+$/.test(token) && !Number.isSafeInteger(double)) return BigInt(token);
    if (!Number.isFinite(double)) throw new ModelError('has a number that is too large for a double');
    return double === 0 ? 0 : double;
  };
  return value();
}

/** The counterpart of `parseJson`: large doubles get an exponent, so that they are not read as whole numbers. */
export function stringifyJson(json) {
  const parts = [];
  const write = value => {
    if (typeof value === 'bigint') parts.push(String(value));
    else if (Number.isInteger(value) && !Number.isSafeInteger(value)) parts.push(value.toExponential());
    else if (value === null || typeof value !== 'object') parts.push(JSON.stringify(value));
    else {
      const array = Array.isArray(value);
      parts.push(array ? '[' : '{');
      let separator = '';
      for (const [key, child] of array ? value.entries() : Object.entries(value)) {
        if (child === undefined) continue;
        parts.push(separator, ...(array ? [] : [JSON.stringify(key), ':']));
        separator = ',';
        write(child);
      }
      parts.push(array ? ']' : '}');
    }
  };
  write(json);
  return parts.join('');
}

function utf8(bytes) {
  try {
    return new TextDecoder('utf-8', { fatal: true, ignoreBOM: true }).decode(bytes);
  } catch {
    throw new ModelError('has JSON that is not valid UTF-8');
  }
}

/**
 * Splits a GLB into its JSON text and its binary chunk; a .gltf has no binary chunk. Accepts what Ravia's reader
 * accepts: JSON first, BIN second, then only chunks of other kinds. `others` counts those.
 */
export function split(bytes) {
  if (bytes.length < 4 || bytes.toString('latin1', 0, 4) !== 'glTF') return { text: utf8(bytes), bin: null, others: 0 };
  if (bytes.length < 20 || bytes.readUInt32LE(4) !== 2 || bytes.readUInt32LE(8) !== bytes.length) throw new ModelError('is not a valid glTF 2.0 binary file');
  let text = null;
  let bin = null;
  let others = 0;
  for (let at = 12, index = 0; at < bytes.length; index++) {
    if (at + 8 > bytes.length) throw new ModelError('has a truncated chunk');
    const length = bytes.readUInt32LE(at);
    const kind = bytes.readUInt32LE(at + 4);
    const end = at + 8 + length;
    if (end > bytes.length) throw new ModelError('has a truncated chunk');
    if (length % 4 !== 0) throw new ModelError('has a chunk whose length is not a multiple of 4');
    if (index === 0 && kind === JSON_CHUNK) text = utf8(bytes.subarray(at + 8, end));
    else if (index === 1 && kind === BIN_CHUNK) bin = bytes.subarray(at + 8, end);
    else if (index === 0) throw new ModelError('does not start with a JSON chunk');
    else if (kind === JSON_CHUNK || kind === BIN_CHUNK) throw new ModelError('has a second JSON chunk, or a binary chunk that is not the second chunk');
    else others++;
    at = end;
  }
  if (text === null) throw new ModelError('is not a valid glTF 2.0 binary file');
  return { text, bin, others };
}

/** True if `file` is `folder` or lies in it. */
export function inside(folder, file) {
  const relative = path.relative(folder, file);
  return relative === '' || (relative !== '..' && !relative.startsWith(`..${path.sep}`) && !path.isAbsolute(relative));
}

/** The same, after following linked folders. A file that does not exist is reported where it is read. */
export function reallyInside(folder, file) {
  try {
    return inside(realpathSync(folder), realpathSync(file));
  } catch {
    return inside(folder, file);
  }
}

/** Reads a file that must be a regular file: a link would let the build use a file that the project does not name. */
function readRegular(file, label, room) {
  let info;
  try {
    info = lstatSync(file);
  } catch {
    throw new ModelError(`${label} does not exist`);
  }
  if (info.isSymbolicLink()) throw new ModelError(`${label} is a symbolic link; use the file itself`);
  if (!info.isFile()) throw new ModelError(`${label} is not a file`);
  if (info.size > room) throw new ModelError(`${label} is too large: the files of a model may hold ${MAX_BYTES / 1024 / 1024} MiB together`);
  return readFileSync(file);
}

function dataUri(uri) {
  const comma = uri.indexOf(',');
  if (comma < 0) throw new ModelError('has a data URI without data');
  const head = uri.slice(5, comma);
  // Percent signs stand for bytes, not for characters, and may also occur in base64.
  const body = Buffer.from(uri.slice(comma + 1).replace(/%([0-9a-f]{2})/gi, (_, hex) => String.fromCharCode(parseInt(hex, 16))), 'latin1');
  if (!/;base64$/i.test(head)) return body;
  const text = body.toString('latin1').replace(/\s/g, '');
  if (!/^[a-z0-9+/]*={0,2}$/i.test(text) || text.replace(/=/g, '').length % 4 === 1) throw new ModelError('has a data URI with damaged base64');
  return Buffer.from(text, 'base64');
}

/**
 * Reads a model. `roots` are the folders that referenced files may come from.
 * Returns the JSON, the bytes of every buffer and image, and every file that was read.
 */
export function readModel(file, roots) {
  const source = readRegular(file, 'the model', MAX_BYTES);
  const files = [{ path: file, bytes: source }];
  const { text, bin, others } = split(source);
  let json;
  try {
    json = parseJson(text.replace(/^\uFEFF/, ''));
  } catch (error) {
    if (error instanceof ModelError) throw error;
    throw new ModelError(`has invalid JSON: ${error.message}`);
  }
  if (json === null || typeof json !== 'object' || Array.isArray(json) || json.asset?.version !== '2.0') throw new ModelError('is not a glTF 2.0 model');

  checkLists(json);
  refusePacked(json);
  checkNodes(json);

  const loaded = new Map([[file, source]]); // each file and each data URI once
  let size = source.length;
  const load = (uri, what) => {
    if (/^data:/i.test(uri)) {
      if (!loaded.has(uri)) loaded.set(uri, dataUri(uri));
      return loaded.get(uri);
    }
    if (/^[a-z][a-z0-9+.-]*:|^\/\//i.test(uri)) throw new ModelError(`${what} is loaded from the network (${uri.slice(0, 60)}); download it next to the model`);
    let name;
    try {
      name = decodeURIComponent(uri);
    } catch {
      throw new ModelError(`${what} has an invalid file name (${uri})`);
    }
    const target = path.resolve(path.dirname(file), name);
    if (!roots.some(root => inside(root, target) && reallyInside(root, target))) throw new ModelError(`${what} (${uri}) is outside the project and the folder of the model`);
    if (!loaded.has(target)) {
      const bytes = readRegular(target, `${what} (${uri})`, MAX_BYTES - size);
      size += bytes.length;
      files.push({ path: target, bytes });
      loaded.set(target, bytes);
    }
    return loaded.get(target);
  };

  const [first] = list(json.buffers);
  if (bin && (!first || typeof first.uri === 'string')) throw new ModelError('has a binary chunk that no buffer uses');

  const buffers = list(json.buffers).map((buffer, i) => {
    let bytes;
    if (typeof buffer.uri === 'string') bytes = load(buffer.uri, `buffer ${i}`);
    else if (i === 0 && bin) bytes = bin;
    else throw new ModelError(`buffer ${i} has no data`);
    if (!Number.isInteger(buffer.byteLength) || buffer.byteLength < 1 || bytes.length < buffer.byteLength) throw new ModelError(`buffer ${i} is shorter than its byteLength`);
    if (bytes === bin && (bin.length - buffer.byteLength > 3 || bin.subarray(buffer.byteLength).some(Boolean))) throw new ModelError('has a binary chunk with more data than the byteLength of buffer 0');
    return bytes.subarray(0, buffer.byteLength);
  });
  const views = list(json.bufferViews).map((view, i) => {
    const offset = view.byteOffset ?? 0;
    const buffer = buffers[view.buffer];
    if (!buffer || !Number.isInteger(offset) || offset < 0 || !Number.isInteger(view.byteLength) || view.byteLength < 1 || offset + view.byteLength > buffer.length) throw new ModelError(`buffer view ${i} is outside its buffer`);
    return buffer.subarray(offset, offset + view.byteLength);
  });
  const images = list(json.images).map((image, i) => {
    if (typeof image.uri === 'string') return load(image.uri, `image ${i}`);
    if (!views[image.bufferView]) throw new ModelError(`image ${i} has no data`);
    return views[image.bufferView];
  });
  // Every view is stored on its own, so views that overlap make the result larger than the source.
  const parts = new Map([...views, ...images].map(bytes => [rangeKey(bytes), bytes.length]));
  if ([...parts.values()].reduce((sum, length) => sum + length, 0) > MAX_BYTES) throw new ModelError(`has overlapping buffer views that add up to more than ${MAX_BYTES / 1024 / 1024} MiB`);
  return { json, buffers, views, images, files, others };
}

/** A value of the model for a message: any kind, never long, and without writing out what is not shown. */
const show = value => (typeof value === 'string' ? JSON.stringify(value.slice(0, 60)) : Array.isArray(value) ? 'a list' : value && typeof value === 'object' ? 'an object' : String(value).slice(0, 60));
const isObject = value => value !== null && typeof value === 'object' && !Array.isArray(value);
const isText = value => typeof value === 'string' && value !== '';

/** The lists of objects at the top of a model (validate.rs, `header`). */
const TABLES = ['scenes', 'nodes', 'meshes', 'materials', 'buffers', 'bufferViews', 'accessors', 'images', 'textures', 'samplers', 'cameras', 'animations', 'skins'];
/** Those with names that the reader uses. */
const NAMED = { scenes: 'scene', nodes: 'node', meshes: 'mesh', materials: 'material', textures: 'texture', cameras: 'camera', animations: 'animation', skins: 'skin' };

/**
 * Checks every list that Ravia's reader takes as one (mod.rs, `array`): it may be left out, but not be empty or something
 * else. Runs before anything trusts the length of a list or a field of its entries.
 */
function checkLists(json) {
  const check = (owner, key, what, { every = () => true, of = '', required = false } = {}) => {
    const value = owner[key];
    if (value === undefined && !required) return [];
    if (!Array.isArray(value) || !value.length) throw new ModelError(`${what} must be a list with at least one entry${required ? '' : ', or be left out'}`);
    const wrong = value.findIndex(item => !every(item));
    if (wrong >= 0) throw new ModelError(`${what} has something other than ${of} at ${wrong}`);
    return value;
  };
  const objects = { every: isObject, of: 'an object' };
  for (const key of ['extensionsUsed', 'extensionsRequired']) {
    const names = check(json, key, key, { every: isText, of: 'a name' });
    if (new Set(names).size !== names.length) throw new ModelError(`${key} has a name twice`);
  }
  // The reader takes them as text (GltfMetadata.cs, `Text`). It never asks for those of the other lists.
  const checkNames = (items, what) => items.forEach(({ name }, i) => {
    if (name !== undefined && typeof name !== 'string') throw new ModelError(`the name of ${what} ${i} must be text, not ${show(name)}`);
  });
  for (const key of TABLES) {
    const items = check(json, key, key, objects);
    if (NAMED[key]) checkNames(items, NAMED[key]);
  }
  list(json.nodes).forEach((node, i) => check(node, 'children', `children of node ${i}`));
  list(json.scenes).forEach((scene, i) => check(scene, 'nodes', `nodes of scene ${i}`));
  list(json.meshes).forEach((mesh, i) => {
    check(mesh, 'weights', `weights of mesh ${i}`);
    check(mesh, 'primitives', `primitives of mesh ${i}`, { ...objects, required: true }).forEach((primitive, k) => check(primitive, 'targets', `targets of primitive ${k} of mesh ${i}`, objects));
  });
  list(json.animations).forEach((animation, i) => {
    for (const key of ['samplers', 'channels']) check(animation, key, `${key} of animation ${i}`, { ...objects, required: true });
  });
  list(json.skins).forEach((skin, i) => check(skin, 'joints', `joints of skin ${i}`, { required: true }));
  const lights = json.extensions?.KHR_lights_punctual;
  if (isObject(lights)) checkNames(check(lights, 'lights', 'lights of KHR_lights_punctual', objects), 'light');
  if (json.scene !== undefined && !(Number.isInteger(json.scene) && json.scene >= 0 && json.scene < list(json.scenes).length)) throw new ModelError(`the default scene (${show(json.scene)}) does not exist`);
}

/** Refuses nodes that are no trees, as Ravia's reader does (validate.rs, `hierarchy`): walking them might never end. */
function checkNodes(json) {
  const nodes = list(json.nodes);
  const exists = i => Number.isInteger(i) && i in nodes;
  const parents = new Array(nodes.length).fill(-1);
  nodes.forEach((node, i) => {
    for (const child of list(node.children)) {
      if (!exists(child)) throw new ModelError(`node ${i} has a child that does not exist (${show(child)})`);
      if (parents[child] !== -1) throw new ModelError(`node ${child} is a child twice, of node ${parents[child]} and node ${i}`);
      parents[child] = i;
    }
  });
  // Every node is reached from a node without a parent, or it is part of a loop.
  const open = [...parents.keys()].filter(i => parents[i] === -1);
  let reached = 0;
  for (; open.length; reached++) for (const child of list(nodes[open.pop()].children)) open.push(child);
  if (reached !== nodes.length) throw new ModelError('has nodes that are their own children');
  list(json.scenes).forEach((scene, i) => {
    const roots = list(scene.nodes);
    if (roots.some(node => !exists(node) || parents[node] !== -1) || new Set(roots).size !== roots.length) throw new ModelError(`scene ${i} names a node that does not exist, has a parent, or is named twice`);
  });
}

/** Refuses models whose geometry another tool has packed already: this one cannot see into them. */
function refusePacked(json) {
  for (const name of list(json.extensionsUsed)) {
    if (/meshopt_compression$|draco_mesh_compression$/.test(name)) throw new ModelError(`is compressed already (${name}); set Optimize="false"`);
  }
  list(json.bufferViews).forEach((view, i) => {
    for (const [name, value] of Object.entries(view.extensions ?? {})) {
      if (value && typeof value === 'object' && 'buffer' in value) throw new ModelError(`buffer view ${i} uses ${name}, which this tool does not know; set Optimize="false"`);
    }
  });
}

/** Adds an extension to `extensionsUsed` and `extensionsRequired`. */
export function requireExtension(json, name) {
  for (const key of ['extensionsUsed', 'extensionsRequired']) {
    json[key] ??= [];
    if (!json[key].includes(name)) json[key].push(name);
  }
}

/** Joins the stored bytes of a model, each part on a 4-byte boundary and the same part only once. */
export class BinWriter {
  #parts = [];
  #offsets = new Map();
  length = 0;

  /** Appends `bytes` and returns their offset. */
  add(bytes) {
    const key = rangeKey(bytes);
    if (this.#offsets.has(key)) return this.#offsets.get(key);
    const offset = align(this.length);
    this.#offsets.set(key, offset);
    if (offset > this.length) this.#parts.push(Buffer.alloc(offset - this.length));
    this.#parts.push(bytes);
    this.length = offset + bytes.length;
    return offset;
  }

  toBuffer() {
    return Buffer.concat(this.#parts);
  }
}

/** Writes JSON and binary data as one GLB. */
export function writeGlb(json, bin) {
  const text = Buffer.from(stringifyJson(json), 'utf8');
  const textLength = align(text.length);
  const binLength = align(bin.length);
  const total = 12 + 8 + textLength + (binLength ? 8 + binLength : 0);
  const out = Buffer.alloc(total);
  out.write('glTF', 0, 'latin1');
  out.writeUInt32LE(2, 4);
  out.writeUInt32LE(total, 8);
  out.writeUInt32LE(textLength, 12);
  out.writeUInt32LE(JSON_CHUNK, 16);
  out.fill(0x20, 20, 20 + textLength);
  text.copy(out, 20);
  if (binLength) {
    out.writeUInt32LE(binLength, 20 + textLength);
    out.writeUInt32LE(BIN_CHUNK, 24 + textLength);
    bin.copy(out, 28 + textLength);
  }
  return out;
}
