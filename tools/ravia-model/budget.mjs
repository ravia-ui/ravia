// What Ravia's reader allows one model to use while it loads (src/Ravia.Three/Loaders, src/Ravia.Three.Addons/Loaders,
// native/ravia_three/src/loaders). The sums follow the charges in those files.
import { COMPONENTS } from './geometry.mjs';
import { decodingBytes, imageSize } from './images.mjs';
import { BASISU, align, list, rangeKey } from './gltf.mjs';
import { isKtx2, readKtx2 } from './ktx2.mjs';
import { knownSlots } from './textures.mjs';

const MIB = 1024 * 1024;

/**
 * `load` and `texture` are the grant of the reader minus 1 MiB of room, and `kept` is the partition of what stays after
 * reading, minus a little room. `decode` is the partition for PNG and JPEG images, `pixels` the part of it for finished
 * pixels, and `json` the largest JSON text. Every decoded image takes whole pages of `page` bytes: 16 KiB on phones, and
 * on desktops the 64 KiB of Windows, which are the largest.
 */
const LIMITS = {
  phone: { file: 8 * MIB, json: 4 * MIB, images: 8 * MIB, load: 15 * MIB, kept: 30 * MIB, texture: 15 * MIB, decode: 32 * MIB, pixels: 32 * MIB, side: 2048, page: 16384 },
  desktop: { file: 32 * MIB, json: 16 * MIB, images: 32 * MIB, load: 63 * MIB, kept: 124 * MIB, texture: 63 * MIB, decode: 128 * MIB, pixels: 64 * MIB, side: 4096, page: 65536 },
};

/** Objects that all scenes together may create, and nodes that a model may have (validate.rs, `hierarchy`). */
const MAX_OBJECTS = 16384;
/** Nodes below each other (validate.rs), values inside each other (document.rs), and elements of all accessors (validate.rs, `work`). */
const MAX_NODE_DEPTH = 128;
const MAX_JSON_DEPTH = 64;
const MAX_ELEMENTS = 16 * MIB;

const total = (items, size) => items.reduce((sum, item) => sum + size(item), 0);
const most = (items, size) => items.reduce((max, item) => Math.max(max, size(item)), 0);

/** Whether the reader has a number of 64 bits for a BigInt. It keeps a larger one as text (document.rs, `numeric`). */
const isInt64 = value => typeof value === 'bigint' && (BigInt.asIntN(64, value) === value || BigInt.asUintN(64, value) === value);

/** The JSON as the reader sees it: how many values, their table (sections.rs) and their objects (GltfMetadata.cs). */
function values(node) {
  const sum = { count: 0, table: 0, objects: 0, depth: 0 };
  const text = bytes => {
    sum.table += 5 + bytes;
    sum.objects += 32 + 2 * bytes;
  };
  const visit = (value, depth) => {
    sum.count++;
    sum.depth = Math.max(sum.depth, depth);
    if (typeof value === 'string') text(Buffer.byteLength(value));
    else if (typeof value === 'number' || isInt64(value)) sum.table += 9;
    else if (typeof value === 'bigint') text(String(value).length);
    else if (value && typeof value === 'object') {
      const entries = Object.entries(value);
      sum.table += 5;
      sum.objects += 64 + 96 * entries.length;
      for (const [key, child] of entries) {
        if (!Array.isArray(value)) text(Buffer.byteLength(key));
        visit(child, depth + 1);
      }
    } else sum.table += 1;
  };
  visit(node, 0);
  return sum;
}

/** How many nodes the longest chain has, also outside of scenes. `readModel` has made sure that the nodes are trees. */
function nodeDepth(nodes) {
  const children = new Set(nodes.flatMap(node => list(node.children)));
  let level = nodes.filter((_, i) => !children.has(i));
  let depth = 0;
  for (; level.length; depth++) level = level.flatMap(node => list(node.children)).map(i => nodes[i]);
  return depth;
}

/** What the scenes create (GltfSceneBuilder.cs): one object per node and scene, and which meshes they reach. */
function instances(json) {
  const nodes = list(json.nodes);
  const meshes = new Set();
  const scenes = list(json.scenes);
  const joints = new Set(list(json.skins).flatMap(skin => list(skin.joints)));
  const uses = new Map(); // mesh -> nodes
  for (const { mesh } of nodes) uses.set(mesh, (uses.get(mesh) ?? 0) + 1);
  let objects = Math.max(1, scenes.length);
  let bytes = 512 + 8 * scenes.length + 2048 * list(json.cameras).length + 1024 * objects;
  for (const scene of scenes) {
    bytes += 256 + 8 * nodes.length;
    const open = [...list(scene.nodes)];
    const shown = new Set();
    const skinned = new Map(); // skin -> primitives
    // Ends at the limit: many scenes may show the same nodes.
    while (open.length && objects <= MAX_OBJECTS) {
      const index = open.pop();
      const node = nodes[index];
      shown.add(index);
      objects++;
      bytes += 1024;
      const primitives = list(json.meshes?.[node.mesh]?.primitives);
      if (primitives.length) meshes.add(node.mesh);
      objects += primitives.length;
      const light = node.extensions?.KHR_lights_punctual;
      // The parts of a shared mesh get a group, unless the node is that group (validate.rs, `hierarchy`).
      if (primitives.length > 1 && uses.get(node.mesh) > 1 && (node.camera !== undefined || light || joints.has(index))) {
        objects++;
        bytes += 1024;
      }
      const bones = list(json.skins?.[node.skin]?.joints).length;
      for (const { mode = 4, targets } of primitives) {
        if (mode < 4) bytes += 256; // a warning
        else bytes += 1280 + 4 * list(targets).length + (node.skin === undefined ? 0 : 128 + 8 * bones);
        if (mode >= 4 && node.skin !== undefined) skinned.set(node.skin, (skinned.get(node.skin) ?? 0) + 1);
      }
      if (node.camera !== undefined) {
        objects++;
        bytes += 2048;
      }
      if (light) {
        objects += 2;
        bytes += 8192;
      }
      for (const child of list(node.children)) open.push(child);
    }
    // A warning for every joint that is not in the scene.
    for (const [skin, count] of skinned) bytes += 256 * count * list(json.skins?.[skin]?.joints).filter(joint => !shown.has(joint)).length;
  }
  return { bytes, meshes, objects: Math.max(objects, nodes.length) };
}

/** The nodes that get a name (GltfNames.cs, `AddTree`): those below a scene or a target of a clip, and the joints of their skins. */
function namedNodes(json) {
  const nodes = list(json.nodes);
  const targets = list(json.animations).flatMap(({ channels }) => list(channels).map(({ target }) => target?.node));
  const open = [...list(json.scenes).flatMap(scene => list(scene.nodes)), ...targets];
  const complete = new Set();
  while (open.length) {
    const index = open.pop();
    if (!nodes[index] || complete.has(index)) continue;
    complete.add(index);
    for (const child of list(nodes[index].children)) open.push(child);
  }
  // What is below a joint gets none from the skin.
  const skins = new Set([...complete].map(index => nodes[index].skin));
  const joints = [...skins].flatMap(skin => list(json.skins?.[skin]?.joints)).filter(joint => nodes[joint]);
  return new Set([...complete, ...joints]);
}

/**
 * What the names that clips use take, and the clips beside their keys (GltfNames.cs, GltfClips.cs). A little too much: every name
 * counts as if another object had it too, so that it needs a number.
 */
function clips(json) {
  const text = length => 96 + 2 * length;
  // Each name once, because many nodes may share a part with a long one. `length` is without the characters that a path uses,
  // and with a number; `own` is for cleaning it, and once more with the number.
  const names = (parts, fallback = 0) => parts.map(({ name }) => {
    const clean = name ? name.replace(/[[\].:/]/g, '').length : fallback;
    const length = clean && clean + 12;
    return { length, own: (name || fallback ? text(name?.length || fallback) : 0) + text(length) };
  });
  const [scenes, nodes, meshes] = [list(json.scenes), list(json.nodes), list(json.meshes)];
  const kinds = [names(meshes, 12), names(list(json.cameras)), names(list(json.extensions?.KHR_lights_punctual?.lights), 12)];
  const nodeNames = names(nodes);
  let bytes = 256 * (1 + scenes.length + nodes.length + total(kinds, kind => kind.length));
  bytes += total(names(scenes), scene => scene.own) + total(kinds[1], camera => camera.own);

  // All nodes decide whether a part is shared, but only those with a name use it.
  const uses = kinds.map(() => new Map());
  const parts = nodes.map(({ mesh, camera, extensions }) => [mesh, camera, extensions?.KHR_lights_punctual?.light]);
  parts.forEach(ids => ids.forEach((id, kind) => uses[kind].set(id, (uses[kind].get(id) ?? 0) + 1)));
  const named = [...namedNodes(json)];
  const [usedMeshes, , usedLights] = kinds.map((_, kind) => new Set(named.map(i => parts[i][kind])));
  for (const i of named) {
    // A node without a name gets one of up to 64 characters.
    bytes += nodeNames[i].own + (nodeNames[i].length ? 0 : text(64));
    parts[i].forEach((id, kind) => {
      const part = kinds[kind][id];
      if (!part || uses[kind].get(id) < 2) return;
      // A name for each node that shares the part. The group around several primitives has none itself.
      bytes += text((kind === 0 && list(meshes[id].primitives).length > 1 ? 0 : part.length) + 24);
    });
  }
  kinds[2].forEach((light, i) => { if (usedLights.has(i)) bytes += light.own; });
  // Every primitive has a name.
  kinds[0].forEach((mesh, i) => {
    if (usedMeshes.has(i)) bytes += 64 + mesh.own + list(meshes[i].primitives).length * (8 + text(mesh.length));
  });

  const paths = new Set();
  for (const { channels } of list(json.animations)) {
    bytes += 256 + 192 * list(channels).length;
    for (const { target } of list(channels)) {
      const key = `${target?.node} ${target?.path}`;
      if (!nodes[target?.node] || paths.has(key)) continue;
      paths.add(key);
      bytes += text((nodeNames[target.node].length || 64) + 12);
    }
  }
  return bytes;
}

/** The maps of a material in the order in which GltfMaterials.cs checks them, and as it names them. */
const MAPS = [
  ['pbrMetallicRoughness.baseColorTexture', 'baseColorTexture'],
  ['normalTexture', 'normalTexture', true],
  ['pbrMetallicRoughness.metallicRoughnessTexture', 'metallicRoughnessTexture roughness'],
  ['pbrMetallicRoughness.metallicRoughnessTexture', 'metallicRoughnessTexture metalness'],
  ['occlusionTexture', 'occlusionTexture'],
  ['emissiveTexture', 'emissiveTexture'],
  ['extensions.KHR_materials_clearcoat.clearcoatTexture', 'clearcoatTexture'],
  ['extensions.KHR_materials_clearcoat.clearcoatRoughnessTexture', 'clearcoatRoughnessTexture'],
  ['extensions.KHR_materials_clearcoat.clearcoatNormalTexture', 'clearcoatNormalTexture', true],
  ['extensions.KHR_materials_specular.specularTexture', 'specularTexture'],
  ['extensions.KHR_materials_specular.specularColorTexture', 'specularColorTexture'],
  ['extensions.KHR_materials_sheen.sheenColorTexture', 'sheenColorTexture'],
  ['extensions.KHR_materials_sheen.sheenRoughnessTexture', 'sheenRoughnessTexture'],
].map(([names, title, derivative = false]) => ({ names: names.split('.'), title, derivative }));

/**
 * What the materials of the drawn primitives need beside those of the file (GltfMaterials.cs, `Resolve`): a copy for each
 * different use, and the text of the warnings, which every primitive repeats.
 */
function variants(json, meshes) {
  const copies = new Set();
  let bytes = 0;
  const warn = text => { bytes += 256 + 2 * text.length; };
  for (const id of meshes) {
    for (const { attributes = {}, material, mode = 4 } of json.meshes[id].primitives) {
      if (mode < 4) continue;
      const source = list(json.materials)[material] ?? {};
      const { KHR_materials_unlit: unlit, KHR_materials_transmission: transmission, KHR_materials_volume: volume } = source.extensions ?? {};
      const skipped = [];
      let used = 0;
      for (const { names, title, derivative } of unlit ? MAPS.slice(0, 1) : MAPS) {
        const info = names.reduce((node, name) => node?.[name], source);
        if (!info) continue;
        const channel = info.extensions?.KHR_texture_transform?.texCoord ?? info.texCoord ?? 0;
        if (channel > 1 || attributes[`TEXCOORD_${channel}`] === undefined) {
          skipped.push(title);
          warn(`${title} skipped because TEXCOORD_${channel} is absent or unsupported`);
        } else if (++used > 11) {
          skipped.push(title);
          warn(`${title} skipped at the 11-map fragment limit`);
        } else if (derivative) warn(`${title} uses derivative tangents`);
      }
      if (!unlit && (transmission?.transmissionFactor > 0 || transmission?.transmissionTexture)) warn('transmission and transmissionTexture are preserved as material data');
      if (!unlit && (volume?.thicknessFactor > 0 || volume?.thicknessTexture)) warn('volume and thicknessTexture are preserved as material data');
      const colored = attributes.COLOR_0 !== undefined;
      if (colored || skipped.length) copies.add([material ?? -1, colored, ...skipped].join());
    }
  }
  return bytes + 2048 * copies.size;
}

const RENDERED = ['POSITION', 'NORMAL', 'TANGENT', 'TEXCOORD_0', 'TEXCOORD_1', 'COLOR_0', 'JOINTS_0', 'WEIGHTS_0'];

/** What the loader keeps for the numbers of a model (GltfAccessors.cs, GltfSceneBuilder.cs, GltfAnimations.cs). */
function numbers(json, meshes) {
  const accessors = list(json.accessors);
  const lanes = index => COMPONENTS[accessors[index]?.type] ?? 0;
  const read = new Set(); // each accessor once, as floats
  let sum = 0;
  for (const id of meshes) {
    for (const { attributes = {}, indices, targets, mode = 4 } of json.meshes[id].primitives) {
      if (mode < 4) continue; // the loader skips points and lines
      const n = accessors[indices ?? attributes.POSITION]?.count ?? 0;
      const corners = mode === 4 ? n : Math.max(0, 3 * (n - 2));
      const flat = attributes.NORMAL === undefined; // every triangle gets corners of its own
      if (indices !== undefined) read.add(indices);
      sum += 2048 + 8 * corners + (flat ? 512 + 12 * corners : 0) + 128 + 128 * list(targets).length;
      for (const [group, drawn] of [[attributes, true], ...list(targets).map(target => [target, false])]) {
        sum += 96 + 8 * Object.keys(group).length;
        for (const [name, index] of Object.entries(group)) {
          read.add(index);
          if (/^TEXCOORD_(?![01]$)/.test(name)) sum += 256 + 2 * name.length; // a warning
          const bytes = 4 * lanes(index) * (flat ? corners : accessors[index]?.count ?? 0);
          // What is drawn gets one more copy.
          sum += 512 + (flat ? 32 + bytes : 0) + (drawn && RENDERED.includes(name) ? 32 + bytes : 0);
        }
      }
    }
  }
  const [skins, clips] = [list(json.skins), list(json.animations)];
  sum += 128 + 256 * (skins.length + clips.length);
  for (const skin of skins) {
    if (skin.inverseBindMatrices !== undefined) read.add(skin.inverseBindMatrices);
    sum += 128 + 68 * list(skin.joints).length;
  }
  for (const clip of clips) {
    list(clip.samplers).forEach(({ input, output }) => read.add(input).add(output));
    sum += 128 + 160 * list(clip.samplers).length + 48 * list(clip.channels).length;
  }
  for (const index of read) sum += 192 + 4 * (accessors[index]?.count ?? 0) * lanes(index);
  return sum;
}

/**
 * The unpacked levels of a KTX2 image, and what is needed at once to unpack them. A Basis file (format 0) becomes a
 * format with 16 bytes per 4x4 block. That needs a device that is ready and reads one of them, as all current ones do:
 * for any other the loader makes RGBA8, which is four times as large.
 */
function chain(bytes) {
  const file = readKtx2(bytes);
  if (file.vkFormat !== 0) {
    const size = total(file.levels, level => level.bytes.length);
    return { size, work: size };
  }
  const plain = file.width % 4 || file.height % 4; // blocks do not fit
  const level = i => {
    const [w, h] = [Math.max(1, file.width >> i), Math.max(1, file.height >> i)];
    return plain ? w * h * 4 : Math.ceil(w / 4) * Math.ceil(h / 4) * 16;
  };
  const size = total(file.levels.map((_, i) => i), level);
  return { size, work: size + transcoding(file) };
}

/** What the transcoder may allocate (basis.rs, `bound`), with 4 KiB for its own object. */
function transcoding({ width, height, scheme, levels, dfd, kvd, endpoints, selectors }) {
  const across = Math.ceil(width / 4);
  const containers = 2 * (levels.length * 44 + dfd.length) + 8 * kvd.length + 64 * (endpoints + selectors) + 128 * (across + 1);
  const headers = 32 * (65 + Math.floor(kvd.length / 4));
  // ETC1S has large tables. Zstandard has a context, and the largest level twice.
  const codec = scheme === 1 ? MIB : scheme === 2 ? 0.25 * MIB + 2 * across * Math.ceil(height / 4) * 16 : 0;
  return 4096 + 0.25 * MIB + codec + containers + headers;
}

/** Which images the loader decodes: a PNG or JPEG that is only the fallback of a KTX2 image is not decoded. */
function drawn(json, images) {
  const used = new Set();
  const spare = new Set();
  for (const texture of list(json.textures)) {
    const other = images[texture.extensions?.[BASISU]?.source];
    if (texture.source !== undefined) (other && isKtx2(other.bytes) ? spare : used).add(texture.source);
  }
  return images.filter((image, i) => !isKtx2(image.bytes) && !(spare.has(i) && !used.has(i)));
}

const unique = images => [...new Map(images.map(image => [rangeKey(image.bytes), image.bytes])).values()];

/** The numbers of one finished model. `packed` marks the compressed views, `images` are those of the new model. */
export function measure(json, before, glb, bin, packed, images) {
  const text = glb.readUInt32LE(12);
  const { count, table, objects: metadata, depth } = values(json);
  const views = list(json.bufferViews).length;
  const tables = 64 * (views + list(json.accessors).length) + 8192;
  let geometry = 0;
  let largest = 0;
  for (const view of packed) {
    if (!view) continue;
    geometry += align(view.count * view.stride, 16);
    // Vertices are unpacked beside their target, and indices of any width as 32-bit ones.
    largest = Math.max(largest, view.count * (view.mode === 'INDICES' ? 4 : view.stride));
  }

  const sized = items => unique(items).map(bytes => ({ bytes, ...imageSize(bytes) }));
  const plain = sized(drawn(json, images));
  const pixels = total(plain, ({ width, height }) => width * height * 4);
  const scratch = most(plain, image => decodingBytes(image.bytes, image));
  const named = new Set(list(json.textures).map(texture => texture.extensions?.[BASISU]?.source));
  const chains = images.filter((image, i) => named.has(i) && isKtx2(image.bytes)).map(image => chain(image.bytes));
  const scenes = instances(before);
  const materials = list(json.materials);
  return {
    file: glb.length,
    json: text,
    images: total(unique(images), bytes => bytes.length),
    // The text three times, 512 bytes for every value, the table, and the data packed and unpacked.
    load: 3 * text + 512 * count + table + tables + bin.length + geometry + largest,
    kept: table + metadata + tables + bin.length + geometry + scenes.bytes + numbers(before, scenes.meshes) + variants(before, scenes.meshes) + clips(before)
      + 2048 * (materials.length + 2) + 1024 * total(materials, material => knownSlots(material).length) + 256 * (images.length + chains.length) + 2048 * plain.length
      + total(chains, ({ size }) => size),
    texture: most(chains, ({ work }) => work),
    // All pixels in whole pages with their owners, the working memory of the image that needs most, and a fixed part
    // (GltfImageDecode.cs, `InspectBatch`).
    decode: page => (plain.length ? total(plain, ({ width, height }) => align(width * height * 4, page) + 256) + scratch + 0.25 * MIB : 0),
    pixels,
    // The reader checks the sides of every image, also of a fallback that it does not decode.
    side: most(sized(images.filter(image => !isKtx2(image.bytes))), ({ width, height }) => Math.max(width, height)),
    objects: scenes.objects,
    nodeDepth: nodeDepth(list(json.nodes)),
    jsonDepth: depth,
    elements: total(list(json.accessors), accessor => accessor.count),
  };
}

const mib = n => `${(n / MIB).toFixed(1)} MiB`;
const NAMES = { file: 'file', json: 'JSON text', images: 'images', load: 'memory while loading', kept: 'memory kept', texture: 'one texture while loading', decode: 'decoding uncompressed images', pixels: 'pixels of uncompressed images' };

/** The limits that `use` exceeds, as text. A file must stay below its limit, everything else may reach it. */
function exceeded(use, limits) {
  const amount = key => (key === 'decode' ? use.decode(limits.page) : use[key]);
  const parts = Object.keys(NAMES).filter(key => (key === 'file' ? use.file >= limits.file : amount(key) > limits[key])).map(key => `${NAMES[key]} ${mib(amount(key))} (limit ${mib(limits[key])})`);
  if (use.side > limits.side) parts.push(`uncompressed image ${use.side} pixels wide or high (limit ${limits.side})`);
  if (use.objects > MAX_OBJECTS) parts.push(`more than ${MAX_OBJECTS} nodes, primitives, groups around the primitives of shared meshes, lights (each counts twice), cameras and scenes together`);
  if (use.nodeDepth > MAX_NODE_DEPTH) parts.push(`more than ${MAX_NODE_DEPTH} nodes below each other`);
  if (use.jsonDepth > MAX_JSON_DEPTH) parts.push(`JSON values nested ${use.jsonDepth} deep (limit ${MAX_JSON_DEPTH})`);
  if (use.elements > MAX_ELEMENTS) parts.push(`${use.elements} elements in all accessors (limit ${MAX_ELEMENTS})`);
  return parts.join(', ');
}

/** The warning for a model that a phone, or also a desktop, refuses. Null if it fits. */
export function warning(use) {
  const desktop = exceeded(use, LIMITS.desktop);
  const phone = exceeded(use, LIMITS.phone);
  if (!phone && !desktop) return null;
  const advice = /uncompressed/.test(desktop || phone) ? 'Make the uncompressed images smaller' : 'Try a smaller MaxTextureSize or a simpler model';
  return desktop ? `too large for phones and desktops: ${desktop}. ${advice}` : `too large for phones: ${phone}. It should still load on desktop. ${advice}`;
}
