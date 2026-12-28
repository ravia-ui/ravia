// What the tool reads: exact numbers, damaged files, image formats and shared data.
import assert from 'node:assert/strict';
import { readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { test } from 'node:test';
import { MeshoptDecoder } from 'meshoptimizer/decoder';
import { ModelError, parseJson, readModel, split, stringifyJson } from '../gltf.mjs';
import { optimize } from '../optimize.mjs';
import { build, crc32, everything, glb, png, stripes, textured } from './models.mjs';
import { convert, folder, run, view } from './run.mjs';

const uri = bytes => `data:application/octet-stream;base64,${bytes.toString('base64')}`;

test('whole numbers keep every digit', async () => {
  const numbers = ['9007199254740993', '-9007199254740993', '9007199254740992', '18446744073709551615', '1000000000000000000001', '1000000000000000000002', '340282346638528859811704183484516925440', `1${'0'.repeat(400)}7`];
  const text = `{"asset":{"version":"2.0"},"extensionsUsed":["ACME_id"],"extensions":{"ACME_id":{"id":${numbers[0]},"all":[${numbers.join(',')}]}},
    "nodes":[{"name":"\\u0072avia-integer:5 \\"${numbers[0]}\\" \\\\","extras":{"id":${numbers[1]},"text":"ravia-integer:7","small":[0.1,1e21,-3,12]}}]}`;
  const out = await convert(Buffer.from(text));
  assert.deepEqual([out.code, out.stderr], [0, '']);
  const written = split(out.bytes).text;
  assert.ok(written.includes(`"all":[${numbers.join(',')}]`), written);
  assert.ok(written.includes(`{"id":${numbers[1]},"text":"ravia-integer:7","small":[0.1,1e+21,-3,12]}`), written);
  assert.equal(out.json.nodes[0].name, `ravia-integer:5 "${numbers[0]}" \\`);
  assert.match((await convert(Buffer.from('{"asset":{"version":"2.0"},"nodes":[{"extras":1e999}]}'))).stderr, /RAVM001: has a number that is too large/);
  assert.match((await convert(Buffer.from('{"asset":{"version":"2.0"},"nodes":[{"extras":012345678901234567890}]}'))).stderr, /RAVM001: has invalid JSON/);
});

test('large numbers with a point or an exponent stay doubles', async () => {
  const doubles = '[1e16,9007199254740992.0,-123456789012345678.5,1.5e300,1e21,1E+2,-0.0,2e-7]';
  const text = `{"asset":{"version":"2.0"},"nodes":[{"translation":[1e16,-9007199254740994.0,0],"extras":{"doubles":${doubles},"whole":[10000000000000000,9007199254740993],"__proto__":{"a":1},"b":3}}]}`;
  const out = await convert(Buffer.from(text));
  assert.deepEqual([out.code, out.stderr], [0, '']);
  const written = split(out.bytes).text;
  assert.ok(written.includes('"whole":[10000000000000000,9007199254740993],"__proto__":{"a":1},"b":3}'), written);
  assert.deepEqual(out.json.nodes[0].extras.doubles, JSON.parse(doubles).map(x => x || 0));
  assert.deepEqual(out.json.nodes[0].translation, [1e16, -9007199254740994, 0]);
  // Every kind of value, and what is written is read as the same again.
  const all = parseJson(` { "a" : [ ] , "b":{ } ,\n"c\\"\\u00e9" : [true,false , null,"\\\\", "\\"",-1.5e-3, 12345678901234567890] }\t`);
  assert.deepEqual(all, { a: [], b: {}, 'c"\u00e9': [true, false, null, '\\', '"', -0.0015, 12345678901234567890n] });
  assert.deepEqual(parseJson(stringifyJson(all)), all);
});

test('text next to many wide numbers costs nothing, and a number is no name', async () => {
  const wide = Array.from({ length: 20_000 }, (_, i) => `9007199254740993${i}`).join();
  const note = `ravia-integer:${':'.repeat(300_000)}`;
  const text = `{"asset":{"version":"2.0","extras":{"note":"${note}","wide":[${wide}]}}}`;
  const start = performance.now();
  assert.equal(stringifyJson(parseJson(text)), text);
  assert.ok(performance.now() - start < 5000);
  assert.match((await convert(Buffer.from('{"asset":{"version":"2.0"},"extras":{12345678901234567890:1}}'))).stderr, /RAVM001: has invalid JSON/);
});

test('JSON that Ravia does not read is an error', async () => {
  const start = extras => convert(Buffer.from(`{"asset":{"version":"2.0"},"extras":${extras}}`));
  for (const [extras, pattern] of [
    ['{"b":2,"b":3}', /RAVM001: has the name "b" twice in one JSON object/],
    ['[{"a\\u0062":2,"x":0,"ab":2}]', /RAVM001: has the name "ab" twice/],
    ['{"__proto__":1,"__proto__":2}', /RAVM001: has the name "__proto__" twice/],
    ['["\\ud800"]', /RAVM001: has a text with half of a character/],
    ['["a\\udc00b"]', /half of a character/],
    ['["\\udc00\\ud800"]', /half of a character/],
    ['{"\\uD83D":1}', /half of a character/],
  ]) {
    const { code, stderr } = await start(extras);
    assert.equal(code, 1, extras);
    assert.match(stderr, pattern);
  }
  const good = await start('{"\\ud83d\\ude00":"\\uD83D\\uDE00 \\u0062","b":{"b":{"__proto__":{"a":1}}}}');
  assert.deepEqual([good.code, good.stderr], [0, '']);
  assert.ok(split(good.bytes).text.includes('{"\u{1f600}":"\u{1f600} b","b":{"b":{"__proto__":{"a":1}}}}'));
});

test('a list that is empty or no list is an error, and one that is left out is none', async () => {
  const file = path.join(folder(), 'm.gltf');
  // In this process: one more for each of so many cases could be too much for a small machine.
  const read = more => {
    writeFileSync(file, JSON.stringify({ asset: { version: '2.0' }, ...more }));
    return readModel(file, [path.dirname(file)]);
  };
  const long = { length: 5 }; // looks like a list to a careless reader
  const mesh = more => ({ meshes: [{ primitives: [{ attributes: {} }], ...more }] });
  const lights = lights => ({ extensions: { KHR_lights_punctual: { lights } } });
  for (const [more, message] of [
    ...['scenes', 'nodes', 'meshes', 'materials', 'buffers', 'bufferViews', 'accessors', 'images', 'textures', 'samplers', 'cameras', 'animations', 'skins'].flatMap(key => [[], null, long].map(value => [{ [key]: value }, `${key} must be a list with at least one entry, or be left out`])),
    [{ nodes: [{}, null] }, 'nodes has something other than an object at 1'],
    [{ nodes: [{ children: [] }] }, 'children of node 0 must be a list with at least one entry, or be left out'],
    [{ nodes: [{ children: long }] }, 'children of node 0 must be a list'],
    [{ scenes: [{}, { nodes: [] }] }, 'nodes of scene 1 must be a list'],
    [{ scenes: [{ nodes: null }] }, 'nodes of scene 0 must be a list'],
    [mesh({ primitives: [] }), 'primitives of mesh 0 must be a list with at least one entry'],
    [mesh({ primitives: undefined }), 'primitives of mesh 0 must be a list'],
    [mesh({ primitives: [{ targets: [] }] }), 'targets of primitive 0 of mesh 0 must be a list'],
    [mesh({ weights: [] }), 'weights of mesh 0 must be a list'],
    [{ animations: [{ samplers: [{}] }] }, 'channels of animation 0 must be a list'],
    [{ skins: [{}] }, 'joints of skin 0 must be a list'],
    [lights([]), 'lights of KHR_lights_punctual must be a list'],
    [{ extensionsUsed: [] }, 'extensionsUsed must be a list'],
    [{ extensionsUsed: ['A', 'A'] }, 'extensionsUsed has a name twice'],
    [{ extensionsRequired: [''] }, 'extensionsRequired has something other than a name at 0'],
    [{ scenes: [{}], scene: 1 }, 'the default scene (1) does not exist'],
    [{ scenes: [{}], scene: -1 }, 'the default scene (-1) does not exist'],
    [{ scenes: [{}], scene: null }, 'the default scene (null) does not exist'],
    [{ scene: 0 }, 'the default scene (0) does not exist'],
    [{ scenes: [{}], scene: { toString: 0 } }, 'the default scene (an object) does not exist'],
    [{ scenes: [{}], scene: 'x'.repeat(1000) }, `the default scene ("${'x'.repeat(60)}") does not exist`],
    [{ scenes: [{}], scene: [0] }, 'the default scene (a list) does not exist'],
    [{ nodes: [{ children: [{ toString: 0 }] }] }, 'node 0 has a child that does not exist (an object)'],
    // Names, also of parts that nothing uses.
    ...['scene', 'node', 'material', 'texture', 'camera', 'animation', 'skin'].map(what => {
      const more = { samplers: [{}], channels: [{}], joints: [0] };
      return [{ [`${what}s`]: [{ name: '', ...more }, { name: 7, ...more }] }, `the name of ${what} 1 must be text, not 7`];
    }),
    [mesh({ name: false }), 'the name of mesh 0 must be text, not false'],
    [lights([{ name: null }]), 'the name of light 0 must be text, not null'],
    [{ nodes: [{ name: ['a'] }] }, 'the name of node 0 must be text, not a list'],
  ]) assert.throws(() => read(more), error => error instanceof ModelError && error.message.startsWith(message), message);
  for (const more of [{ nodes: [{ name: '' }] }, { samplers: [{ name: 7 }] }, {}, { scenes: [{}] }, { nodes: [{}], scenes: [{}, { nodes: [0] }], scene: 1 }]) read(more);
  writeFileSync(file, '{"asset":{"version":"2.0"},"scenes":[]}');
  assert.match((await run([file, file.replace('m.gltf', 'out.glb')])).stderr, /m\.gltf : error RAVM001: scenes must be a list with at least one entry, or be left out\n/);
});

test('nodes that are no trees are an error, however often they repeat', async () => {
  const start = (nodes, scenes) => convert(Buffer.from(JSON.stringify({ asset: { version: '2.0' }, nodes, scenes })));
  const many = 50_000;
  for (const [nodes, scenes, pattern] of [
    // Walking this one would visit 2,500,000,000 nodes.
    [[{ children: Array(many).fill(1) }, { children: Array(many).fill(2) }, {}], undefined, /RAVM001: node 1 is a child twice, of node 0 and node 0/],
    [[{ children: [2] }, { children: [2] }, {}], undefined, /node 2 is a child twice, of node 0 and node 1/],
    [[{}, { children: [2] }, { children: [1] }], [{ nodes: [0] }], /has nodes that are their own children/],
    [[{ children: [0] }], undefined, /has nodes that are their own children/],
    [[{ children: [1] }], undefined, /node 0 has a child that does not exist \(1\)/],
    [[{ children: ['length'] }], undefined, /node 0 has a child that does not exist \("length"\)/],
    [[{ children: [1] }, {}], [{ nodes: [0] }, { nodes: [1] }], /scene 1 names a node that does not exist, has a parent, or is named twice/],
    [[{}], [{ nodes: [0, 0] }], /scene 0 names a node/],
    [[{}], [{ nodes: [1] }], /scene 0 names a node/],
  ]) {
    const { code, stderr } = await start(nodes, scenes);
    assert.equal(code, 1, String(pattern));
    assert.match(stderr, pattern);
  }
  const wide = await start([{ children: Array.from({ length: 16_000 }, (_, i) => i + 1) }, ...Array(16_000).fill({})], [{ nodes: [0] }, {}]);
  assert.equal(wide.code, 0, wide.stderr);
});

/** A GLB of `[kind, bytes]` chunks. */
function chunks(...parts) {
  const body = Buffer.concat(parts.flatMap(([kind, bytes]) => {
    const head = Buffer.alloc(8);
    head.writeUInt32LE(bytes.length, 0);
    head.writeUInt32LE(kind, 4);
    return [head, bytes];
  }));
  const head = Buffer.from('glTF\x02\0\0\0\0\0\0\0', 'latin1');
  head.writeUInt32LE(12 + body.length, 8);
  return Buffer.concat([head, body]);
}

test('a damaged GLB is an error, and the output of before stays', async () => {
  const [JSON_, BIN, OTHER] = [0x4e4f534a, 0x004e4942, 0x41434d45];
  const json = (byteLength = 8, more = '') => {
    const text = `{"asset":{"version":"2.0"${more}},"buffers":[{"byteLength":${byteLength}}],"bufferViews":[{"buffer":0,"byteLength":4}]}`;
    return Buffer.from(text.padEnd(Math.ceil(text.length / 4) * 4));
  };
  const data = Buffer.from([1, 2, 3, 4, 5, 6, 7, 8]);
  const dir = folder();
  const [source, output] = [path.join(dir, 'in.glb'), path.join(dir, 'out.glb')];
  const start = bytes => {
    writeFileSync(source, bytes);
    return run([source, output]);
  };
  const good = await start(chunks([JSON_, json()], [BIN, data], [OTHER, data]));
  assert.equal(good.code, 0, good.stderr);
  assert.match(good.stderr, /RAVM010: chunks that glTF does not define are not kept/);
  const before = readFileSync(output);
  const bad = json();
  bad[bad.indexOf('2.0') + 1] = 0xff;
  const cases = [
    [chunks([BIN, data], [JSON_, json()]), /does not start with a JSON chunk/],
    [chunks([JSON_, json()], [BIN, data], [BIN, data]), /second JSON chunk, or a binary chunk that is not the second/],
    [chunks([JSON_, json()], [BIN, data], [JSON_, json()]), /second JSON chunk/],
    [chunks([JSON_, json()], [OTHER, data], [BIN, data]), /binary chunk that is not the second/],
    [chunks([JSON_, json()], [BIN, data.subarray(0, 7)]), /length is not a multiple of 4/],
    [chunks([JSON_, json(4)], [BIN, data]), /more data than the byteLength/],
    [chunks([JSON_, json(7)], [BIN, data]), /more data than the byteLength/], // one byte of padding that is not zero
    [chunks([JSON_, Buffer.from('{"asset":{"version":"2.0"}} ')], [BIN, data]), /binary chunk that no buffer uses/],
    [chunks([JSON_, bad], [BIN, data]), /not valid UTF-8/],
    [chunks(), /not a valid glTF 2\.0 binary file/],
  ];
  for (const [bytes, pattern] of cases) {
    const { code, stderr } = await start(bytes);
    assert.equal(code, 1, String(pattern));
    assert.match(stderr, pattern);
    assert.deepEqual(readFileSync(output), before);
  }
});

test('an image that Ravia cannot read is an error with its number', async () => {
  const webp = Buffer.concat([Buffer.from('RIFF\x10\0\0\0WEBPVP8L', 'latin1'), Buffer.alloc(8)]);
  const jpeg = (marker, parts) => Buffer.from([0xff, 0xd8, 0xff, marker, 0, 8 + parts.length * 3, 8, 0, 16, 0, 16, parts.length, ...parts.flatMap((s, i) => [i + 1, s, 0]), 0xff, 0xd9]);
  const start = (image, mimeType, more = {}) => convert(Buffer.from(JSON.stringify({ asset: { version: '2.0' }, images: [{ uri: uri(stripes()) }, { uri: uri(image), mimeType }], textures: [{ source: 1 }], materials: [{ emissiveTexture: { index: 0 } }], ...more })));
  const alone = { textures: undefined, materials: undefined };
  // Right sizes and sampling, but a header that is 3 bytes short, a marker that cannot come first, a header that goes on
  // past the end, and more headers than the reader takes.
  const good1 = jpeg(0xc0, [0x11]);
  const before = (...bytes) => Buffer.concat([good1.subarray(0, 2), Buffer.from(bytes), good1.subarray(2)]);
  const short = Buffer.from(good1);
  short[5] = 8;
  const broken = [short, before(0xff, 0xd0), before(0xff, 0x01), before(0xff, 0xda, 0, 2), before(0xff, 0xe0, 0xff, 0xff), before(...Array(4096).fill([0xff, 0xe0, 0, 2]).flat())];
  const three = jpeg(0xc0, [0x11, 0x11, 0x11]);
  const changed = (image, at, value) => {
    const copy = Buffer.from(image);
    copy[at] = value;
    return copy;
  };
  broken.push(changed(three, 15, 1), changed(good1, 14, 4)); // one component twice, and a table above 3
  // The first chunk of a PNG: its checksum alone, or a wrong value with the right checksum.
  const header = (at, value) => {
    const copy = changed(stripes(), at, value);
    copy.writeUInt32BE(crc32(copy.subarray(12, 29)), 29);
    return copy;
  };
  const pngs = [changed(stripes(), 32, stripes()[32] ^ 1), header(24, 4), header(25, 1), header(26, 1), header(27, 1), header(28, 2), header(16 + 3, 0)];
  assert.equal((await start(header(25, 2), 'image/png', alone)).code, 0);
  assert.equal((await start(before(0xff, 0xff, 0xff, 0xe0, 0, 4, 1, 2), 'image/jpeg', alone)).code, 0);
  const cases = [
    [webp, undefined, {}, /image 1 is a WebP image; Ravia reads PNG, JPEG and KTX2/],
    [webp, 'image/webp', { textures: [{ source: 0, extensions: { EXT_texture_webp: { source: 1 } } }] }, /image 1 is a WebP image/],
    [Buffer.from('DDS some data'), 'image/vnd-ms.dds', {}, /image 1 is a DDS image/],
    [Buffer.from('something else, but called a PNG'), 'image/png', alone, /image 1 is no image that this tool knows/],
    [png(10, 6, () => [1, 2, 3]), 'image/jpeg', {}, /image 1 says that it is image\/jpeg, but it is image\/png/],
    [jpeg(0xc3, [0x11]), 'image/jpeg', alone, /image 1 is a kind of JPEG that Ravia does not read/],
    [jpeg(0xc0, [0x11, 0x22, 0x11]), 'image/jpeg', alone, /image 1 is a kind of JPEG/],
    [jpeg(0xc0, [0x22]), 'image/jpeg', alone, /image 1 is a kind of JPEG/],
    [Buffer.from([0xff, 0xd8, 0xff, 0xd9]), 'image/jpeg', alone, /image 1 is damaged: its header is not valid/],
    ...pngs.map(image => [image, 'image/png', alone, /image 1 is damaged: its header is not valid/]),
    ...broken.map(image => [image, 'image/jpeg', alone, /image 1 is damaged: its header is not valid/]),
  ];
  await Promise.all(cases.map(async ([image, mimeType, more, pattern]) => {
    const { code, stderr } = await start(image, mimeType, more);
    assert.equal(code, 1, String(pattern));
    assert.match(stderr, pattern);
  }));
  const good = await start(jpeg(0xc2, [0x21, 0x11, 0x11]), undefined, alone);
  assert.deepEqual([good.code, good.json?.images.map(image => image.mimeType)], [0, ['image/png', 'image/jpeg']], good.stderr);
  // A wrong type does not matter when the image is encoded anyway.
  assert.equal((await start(stripes(), 'image/jpeg')).code, 0);
});

test('data that is used several times is read, packed, encoded and stored once', async () => {
  const dir = folder();
  const picture = stripes(64);
  const single = everything();
  writeFileSync(path.join(dir, 'a.png'), picture);
  writeFileSync(path.join(dir, 'a.bin'), single.bin);
  const model = times => {
    const { json } = structuredClone(single);
    json.buffers = Array.from({ length: times }, () => ({ uri: 'a.bin', byteLength: single.bin.length }));
    json.images = Array.from({ length: times }, () => ({ uri: 'a.png' }));
    json.textures = json.images.map((_, source) => ({ source }));
    json.materials = json.textures.map((_, index) => ({ emissiveTexture: { index } }));
    // Every buffer gets the views of the first one again.
    json.bufferViews = json.buffers.flatMap((_, buffer) => single.json.bufferViews.map(v => ({ ...v, buffer })));
    json.accessors = json.buffers.flatMap((_, buffer) => single.json.accessors.filter(a => !a.sparse).map(a => ({ ...a, bufferView: a.bufferView + buffer * single.json.bufferViews.length })));
    json.meshes = [{ primitives: json.accessors.map((_, i) => ({ attributes: { POSITION: i } })) }];
    delete json.skins;
    delete json.animations;
    json.nodes = [{ mesh: 0 }];
    json.scenes = [{ nodes: [0] }];
    return json;
  };
  const sizes = [];
  for (const times of [1, 20]) {
    writeFileSync(path.join(dir, 'm.gltf'), JSON.stringify(model(times)));
    const { code, stdout, stderr } = await run([path.join(dir, 'm.gltf'), path.join(dir, 'm.glb')]);
    assert.equal(code, 0, stderr);
    const { text, bin } = split(readFileSync(path.join(dir, 'm.glb')));
    sizes.push(bin.length);
    // The size of the source counts each file once too.
    const files = Buffer.byteLength(JSON.stringify(model(times))) + picture.length + single.bin.length;
    assert.ok(stdout.startsWith(`m.glb: ${(files / 1024).toFixed(1)} KiB ->`), stdout);
    assert.equal(JSON.parse(text).images.length, times);
  }
  assert.equal(sizes[0], sizes[1]);
});

test('shared data is decoded and compared once', async () => {
  const single = everything();
  const dir = folder();
  const packed = async times => {
    const model = structuredClone(single);
    const { json } = model;
    const base = json.bufferViews.length;
    // Many more descriptors of the first view, each with an accessor and a user, so that each one is packed.
    for (let i = 0; i < times; i++) {
      json.bufferViews.push({ ...json.bufferViews[0] });
      json.accessors.push({ ...json.accessors[0], bufferView: base + i });
      json.meshes.push({ primitives: [{ attributes: { POSITION: json.accessors.length - 1 } }] });
    }
    writeFileSync(path.join(dir, 'm.glb'), glb({ json, bin: Buffer.from(model.bin) }));
    let calls = 0;
    const real = MeshoptDecoder.decodeGltfBuffer;
    MeshoptDecoder.decodeGltfBuffer = (...args) => { calls++; return real(...args); };
    try {
      const { report } = await optimize(readModel(path.join(dir, 'm.glb'), [dir]), { maxTextureSize: 1024, textures: true });
      return [calls, report.packedViews];
    } finally {
      MeshoptDecoder.decodeGltfBuffer = real;
    }
  };
  const [[calls, views], [callsOfMany, viewsOfMany]] = [await packed(0), await packed(500)];
  assert.ok(calls > 0);
  assert.deepEqual([callsOfMany, viewsOfMany], [calls, views + 500]);
});

test('views that overlap cannot make the result endless', async () => {
  const bin = Buffer.alloc(1024 * 1024);
  const model = build({}, [{ bytes: bin }]);
  model.json.bufferViews = Array.from({ length: 600 }, (_, i) => ({ buffer: 0, byteOffset: i * 4, byteLength: bin.length - i * 4 }));
  const { code, stderr } = await convert(glb(model));
  assert.equal(code, 1);
  assert.match(stderr, /RAVM001: has overlapping buffer views that add up to more than 512 MiB/);
  model.json.bufferViews.length = 3;
  const few = await convert(glb(model));
  assert.equal(few.code, 0, few.stderr);
  assert.deepEqual(view(few, 2), bin.subarray(8));
});
