import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { createHash } from 'node:crypto';
import { copyFileSync, cpSync, existsSync, linkSync, mkdirSync, readFileSync, readdirSync, rmSync, statSync, symlinkSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { test } from 'node:test';
import { basis } from '../encoder.mjs';
import { split } from '../gltf.mjs';
import { unpack } from '../geometry.mjs';
import { levelsToDrop, readKtx2 } from '../ktx2.mjs';
import { imageSize } from '../images.mjs';
import { FIXTURES, PAIRS, make, sourceModel } from './fixtures.mjs';
import { build, everything, glb, grid, leaning, png, stripes, textured } from './models.mjs';
import { TOOL, buildList, convert, decoded, folder, ktx2Of, run, view } from './run.mjs';

/** Makes a symbolic link. False on Windows without the right to do so. */
function link(target, file) {
  try {
    symlinkSync(target, file);
    return true;
  } catch (error) {
    if (error.code !== 'EPERM') throw error;
    return false;
  }
}

/** The RGBA bytes of one level of a KTX2 file. */
async function pixels(bytes, level) {
  const module = await basis();
  const file = new module.KTX2File(new Uint8Array(bytes));
  try {
    assert.ok(file.isValid());
    assert.ok(file.startTranscoding());
    const rgba = module.transcoder_texture_format.cTFRGBA32.value;
    const out = new Uint8Array(file.getImageTranscodedSizeInBytes(level, 0, 0, rgba));
    assert.ok(file.transcodeImage(out, level, 0, 0, rgba, 0, -1, -1));
    return out;
  } finally {
    file.close();
    file.delete();
  }
}

test('geometry decodes to the same bytes, with the headers and the layout that the reader accepts', async () => {
  const model = everything();
  const out = await convert(model);
  assert.equal(out.code, 0, out.stderr);
  assert.ok(out.bytes.length < glb(model).length * 0.6);
  const packed = out.json.bufferViews.map(v => v.extensions?.EXT_meshopt_compression);
  assert.deepEqual(packed.map(p => p?.mode ?? null), ['ATTRIBUTES', 'INDICES', 'INDICES', null, 'ATTRIBUTES', 'ATTRIBUTES', 'ATTRIBUTES', 'ATTRIBUTES', 'ATTRIBUTES', null, null, null, null, null]);

  let end = 0;
  for (const [i, before_] of model.json.bufferViews.entries()) {
    const now = out.json.bufferViews[i];
    const expected = model.bin.subarray(before_.byteOffset, before_.byteOffset + before_.byteLength);
    if (!packed[i]) {
      assert.equal(now.buffer, 0);
      assert.deepEqual(view(out, i), expected);
      continue;
    }
    assert.equal(out.bin[packed[i].byteOffset], packed[i].mode === 'INDICES' ? 0xd1 : 0xa0);
    assert.deepEqual(await unpack(now, out.bin), expected);
    assert.deepEqual([packed[i].buffer, now.buffer, packed[i].count * packed[i].byteStride], [0, 1, now.byteLength]);
    assert.ok(now.byteOffset >= end);
    end = now.byteOffset + now.byteLength;
  }
  assert.equal(out.json.buffers.length, 2);
  assert.deepEqual(out.json.buffers[1].extensions, { EXT_meshopt_compression: { fallback: true } });
  assert.ok(out.json.buffers[1].byteLength >= end && out.json.buffers[1].uri === undefined);
  assert.deepEqual(out.json.extensionsRequired, ['EXT_meshopt_compression']);
  assert.deepEqual(out.json.extensionsUsed, ['ACME_note', 'EXT_meshopt_compression']);
});

test('names, extras, skins, clips and unknown extensions are kept', async () => {
  const model = everything();
  const { json } = await convert(model);
  for (const key of ['asset', 'extensions', 'scene', 'scenes', 'nodes', 'meshes', 'accessors', 'skins', 'animations']) assert.deepEqual(json[key], model.json[key], key);
  assert.deepEqual(Object.keys(json).slice(0, 5), Object.keys(model.json).slice(0, 5));
  assert.equal(json.bufferViews[0].name, 'interleaved');
  assert.deepEqual(json.bufferViews[0].extras, { keep: 1 });
  assert.deepEqual(json.bufferViews[13].extensions, { ACME_note: { text: 'hello' } });
});

test('a model that gets no smaller is written without the extension', async () => {
  const model = build({ meshes: [{ primitives: [{ attributes: { POSITION: 0 } }] }], accessors: [{ bufferView: 0, componentType: 5126, type: 'VEC3', count: 3 }] }, [{ bytes: Buffer.alloc(36, 7) }]);
  const { json } = await convert(model);
  assert.equal(json.extensionsUsed, undefined);
  assert.equal(json.extensionsRequired, undefined);
  assert.equal(json.buffers.length, 1);
});

test('two runs write identical bytes', async () => {
  const images = [stripes(64), leaning(64), stripes(32)];
  const model = textured(images, { pbrMetallicRoughness: { baseColorTexture: { index: 0 }, metallicRoughnessTexture: { index: 2 } }, normalTexture: { index: 1 } });
  const [a, b] = await Promise.all([convert(model), convert(model)]);
  assert.equal(a.code, 0, a.stderr);
  assert.ok(a.bytes.equals(b.bytes));
  const [c, d] = await Promise.all([convert(everything()), convert(everything())]);
  assert.ok(c.bytes.equals(d.bytes));
});

test('colour levels are filtered in linear light, data levels are not, and normals are renormalized', async () => {
  const model = textured([stripes(), stripes(), leaning()], { pbrMetallicRoughness: { baseColorTexture: { index: 0 }, metallicRoughnessTexture: { index: 1 } }, normalTexture: { index: 2 } });
  const out = await convert(model);
  assert.equal(out.code, 0, out.stderr);
  const middle = async texture => (await pixels(ktx2Of(out, texture), 1)).subarray((4 * 8 + 4) * 4);
  const colour = await middle(0);
  assert.ok(Math.abs(colour[0] - 188) <= 6, `sRGB grey ${colour[0]}`);
  const data = await middle(1);
  assert.ok(Math.abs(data[0] - 128) <= 6, `linear grey ${data[0]}`);
  const normal = await middle(2);
  const length = Math.hypot(...[0, 1, 2].map(i => normal[i] / 127.5 - 1));
  assert.ok(Math.abs(length - 1) < 0.05, `length ${length}`);
  assert.deepEqual([0, 1, 2].map(t => readKtx2(ktx2Of(out, t)).srgb), [true, false, false]);
  // Level 0 keeps the picture: black and white columns.
  const top = await pixels(ktx2Of(out, 0), 0);
  assert.ok(top[0] < 12 && top[4] > 243);
});

test('MaxTextureSize drops the largest levels and leaves a complete chain', async () => {
  const model = textured([stripes(64)], { pbrMetallicRoughness: { baseColorTexture: { index: 0 } } });
  const [full, small] = await Promise.all([convert(model), convert(model, ['--max-texture-size', '16'])]);
  const a = readKtx2(ktx2Of(full, 0));
  const b = readKtx2(ktx2Of(small, 0));
  assert.deepEqual([a.width, a.height, a.levels.length], [64, 64, 7]);
  assert.deepEqual([b.width, b.height, b.levels.length], [16, 16, 5]);
  b.levels.forEach((level, i) => assert.deepEqual(level.bytes, a.levels[i + 2].bytes));
  assert.deepEqual(Buffer.from(await pixels(ktx2Of(small, 0), 1)), Buffer.from(await pixels(ktx2Of(full, 0), 3)));
  assert.equal(levelsToDrop(2048, 4, 512), 0); // a side below one block cannot be compressed
  assert.equal(levelsToDrop(2048, 1024, 512), 2);
});

test('an image with two roles is encoded twice, and unknown slots keep the original', async () => {
  const model = textured([stripes(), leaning()], {
    pbrMetallicRoughness: { baseColorTexture: { index: 0, texCoord: 1 }, metallicRoughnessTexture: { index: 0 } },
    normalTexture: { index: 1, scale: 0.5 },
    extensions: { ACME_look: { magicTexture: { index: 1 } } },
  }, [{ source: 0, name: 'shared', sampler: 0 }, { source: 1 }]);
  model.json.samplers = [{ wrapS: 33071 }];
  model.json.extensionsUsed = ['ACME_look'];
  const out = await convert(model);
  assert.equal(out.code, 0, out.stderr);
  const [material] = out.json.materials;
  const { baseColorTexture, metallicRoughnessTexture } = material.pbrMetallicRoughness;
  assert.deepEqual(baseColorTexture, { index: 0, texCoord: 1 });
  assert.notEqual(metallicRoughnessTexture.index, 0);
  assert.equal(readKtx2(ktx2Of(out, 0)).srgb, true);
  assert.equal(readKtx2(ktx2Of(out, metallicRoughnessTexture.index)).srgb, false);
  assert.equal(out.json.textures[metallicRoughnessTexture.index].sampler, 0);
  // The unknown slot still reads the PNG; the normal map got a copy.
  assert.deepEqual(material.extensions.ACME_look, { magicTexture: { index: 1 } });
  assert.deepEqual(out.json.textures[1], { source: 1 });
  assert.equal(out.json.images[1].mimeType, 'image/png');
  assert.notEqual(material.normalTexture.index, 1);
  assert.equal(material.normalTexture.scale, 0.5);
  assert.ok(out.json.extensionsRequired.includes('KHR_texture_basisu'));
  assert.equal(out.json.textures[0].source, undefined);
});

test('images that cannot be compressed stay as they are, with a warning', async () => {
  const odd = png(10, 6, () => [1, 2, 3]);
  const out = await convert(textured([odd, stripes()], { pbrMetallicRoughness: { baseColorTexture: { index: 0 } } }));
  assert.match(out.stderr, /warning RAVM010: image 0 "image-0" stays uncompressed: it is 10x6/);
  assert.match(out.stderr, /warning RAVM010: image 1 "image-1" stays uncompressed: no material slot/);
  assert.deepEqual(view(out, 0), odd);
  assert.equal(out.json.extensionsRequired, undefined);
  const none = await convert(textured([stripes()], { pbrMetallicRoughness: { baseColorTexture: { index: 0 } } }), ['--no-textures']);
  assert.deepEqual([none.stderr, none.json.images[0].mimeType], ['', 'image/png']);
});

test('files beside a .gltf are read, and only from the project or the folder of the model', async t => {
  const dir = folder();
  mkdirSync(path.join(dir, 'models/textures'), { recursive: true });
  mkdirSync(path.join(dir, 'project'));
  const { vertices, count } = grid(8);
  writeFileSync(path.join(dir, 'models/my data.bin'), vertices);
  writeFileSync(path.join(dir, 'models/textures/a.png'), stripes());
  const json = {
    asset: { version: '2.0' },
    buffers: [{ uri: 'my%20data.bin', byteLength: vertices.length, name: 'geometry' }],
    bufferViews: [{ buffer: 0, byteLength: vertices.length, byteStride: 32 }],
    accessors: [{ bufferView: 0, componentType: 5126, type: 'VEC3', count }],
    meshes: [{ primitives: [{ attributes: { POSITION: 0 } }] }],
    images: [{ uri: 'textures/a.png' }, { uri: `data:image/png;base64,${leaning().toString('base64')}` }],
    textures: [{ source: 0 }, { source: 1 }],
    materials: [{ emissiveTexture: { index: 0 }, normalTexture: { index: 1 } }],
  };
  const source = path.join(dir, 'models/m.gltf');
  writeFileSync(source, JSON.stringify(json));
  const output = path.join(dir, 'm.glb');
  const good = await run([source, output]);
  assert.equal(good.code, 0, good.stderr);
  const out = split(readFileSync(output));
  const now = JSON.parse(out.text);
  assert.ok(now.images.every(image => image.uri === undefined && image.mimeType === 'image/ktx2'));
  assert.equal(now.buffers[0].name, 'geometry');
  assert.equal(now.buffers[0].uri, undefined);

  const refuse = async (change, pattern) => {
    writeFileSync(source, JSON.stringify({ ...json, ...change }));
    const { code, stderr } = await run([source, output]);
    assert.equal(code, 1);
    assert.match(stderr, pattern);
    assert.ok(stderr.startsWith(`${source} : error RAVM001: `), stderr);
  };
  await refuse({ images: [{ uri: '../outside.png' }] }, /outside the project/);
  await refuse({ images: [{ uri: 'https://example.com/a.png' }] }, /loaded from the network/);
  await refuse({ images: [{ uri: 'textures/none.png' }] }, /does not exist/);
  if (!link(path.join(dir, 'models/textures/a.png'), path.join(dir, 'models/link.png'))) return t.diagnostic('without symbolic links');
  await refuse({ images: [{ uri: 'link.png' }] }, /symbolic link/);
});

test('unreadable and already compressed models are build errors', async () => {
  const cases = [
    [Buffer.from('nonsense'), /invalid JSON/],
    [Buffer.from('{"asset":{"version":"1.0"}}'), /not a glTF 2\.0 model/],
    [glb(everything()).subarray(0, 2000), /not a valid glTF 2\.0 binary/],
    [Buffer.from(JSON.stringify({ asset: { version: '2.0' }, extensionsUsed: ['KHR_draco_mesh_compression'] })), /compressed already/],
    [Buffer.from(JSON.stringify({ asset: { version: '2.0' }, buffers: [{ byteLength: 4 }] })), /buffer 0 has no data/],
    [glb(textured([Buffer.concat([stripes().subarray(0, 40), Buffer.alloc(60)])], { emissiveTexture: { index: 0 } })), /image 0 "image-0": the encoder cannot/],
  ];
  await Promise.all(cases.map(async ([bytes, pattern]) => {
    const { code, stderr } = await convert(bytes);
    assert.equal(code, 1);
    assert.match(stderr, pattern);
  }));
});

test('a minus zero in the JSON is not a change', async () => {
  const { code, stderr } = await convert(Buffer.from('{"asset":{"version":"2.0"},"nodes":[{"rotation":[-0.0,0,-0,1],"extras":{"a":-0}}],"materials":[{"emissiveFactor":[-0.0,1,1]}]}'));
  assert.deepEqual([code, stderr], [0, '']);
});

test('data URIs may be percent-encoded, and damaged base64 is an error', async () => {
  const bytes = Buffer.from(new Float32Array([251 / 255, 1e30, -7.5, 0, 1, 2, 3, 4, 5]).buffer);
  bytes.fill(0xfb, 0, 3);
  const model = uri => ({ asset: { version: '2.0' }, buffers: [{ uri, byteLength: 36 }], bufferViews: [{ buffer: 0, byteLength: 36 }], accessors: [{ bufferView: 0, componentType: 5126, type: 'VEC3', count: 3 }], meshes: [{ primitives: [{ attributes: { POSITION: 0 } }] }] });
  const base64 = bytes.toString('base64');
  assert.match(base64, /[+/]/);
  for (const uri of [`data:application/octet-stream;base64,${base64}`, `data:application/octet-stream;base64,${encodeURIComponent(base64)}`, `data:application/octet-stream,${[...bytes].map(b => `%${b.toString(16).padStart(2, '0')}`).join('')}`]) {
    const out = await convert(Buffer.from(JSON.stringify(model(uri))));
    assert.equal(out.code, 0, out.stderr);
    assert.deepEqual(await decoded(out, 0), bytes);
  }
  const bad = await convert(Buffer.from(JSON.stringify(model(`data:application/octet-stream;base64,*${base64}`))));
  assert.match(bad.stderr, /RAVM001: has a data URI with damaged base64/);
});

test('an image that the encoder cannot take or shrink enough stays or says so', async () => {
  const slot = { emissiveTexture: { index: 0 } };
  const [huge, narrow] = await Promise.all([convert(textured([png(4096, 4096, () => [9, 9, 9])], slot)), convert(textured([png(256, 4, () => [9, 9, 9])], slot), ['--max-texture-size', '64'])]);
  assert.equal(huge.code, 0, huge.stderr);
  assert.match(huge.stderr, /RAVM010: image 0 "image-0" stays uncompressed: it is 4096x4096, and the encoder takes at most 12\.5 million pixels; make it smaller first/);
  assert.match(narrow.stderr, /RAVM010: image 0 "image-0" stays 256x4: its short side cannot be less than 4/);
});

test('several damaged images still give an error with the model', async () => {
  const broken = () => Buffer.concat([stripes().subarray(0, 40), Buffer.alloc(60)]);
  const model = textured([broken(), broken(), stripes(64)], { emissiveTexture: { index: 0 }, normalTexture: { index: 1 }, occlusionTexture: { index: 2 } });
  for (const { code, stderr } of await Promise.all(Array.from({ length: 8 }, () => convert(model)))) {
    assert.equal(code, 1);
    assert.match(stderr, /error RAVM001: image \d "image-\d": the encoder cannot/);
  }
});

test('missing libraries are RAVM002 and say what to run', async () => {
  const here = path.dirname(TOOL);
  // A copy of the tool with one of its two libraries, and a model that needs only the other one.
  const without = async (library, model, args = []) => {
    const dir = folder();
    for (const name of readdirSync(here).filter(n => n.endsWith('.mjs') || n.startsWith('package'))) copyFileSync(path.join(here, name), path.join(dir, name));
    for (const name of ['node_modules', 'vendor']) if (name !== library) cpSync(path.join(here, name), path.join(dir, name), { recursive: true });
    writeFileSync(path.join(dir, 'm.glb'), glb(model));
    return new Promise(resolve => execFile(process.execPath, [path.join(dir, 'convert.mjs'), path.join(dir, 'm.glb'), path.join(dir, 'out.glb'), ...args], (error, _, stderr) => resolve(stderr)));
  };
  const picture = textured([stripes()], { emissiveTexture: { index: 0 } });
  const missing = /m\.glb : error RAVM002: .*npm ci.*npm run fetch/;
  assert.match(await without('node_modules', everything(), ['--no-textures']), missing);
  assert.match(await without('vendor', picture), missing);
  assert.equal(await without('node_modules', picture), ''); // the other library alone is enough here
  assert.equal(await without('vendor', everything()), '');
});

test('an embedded image with two roles leaves no copy of the original', async () => {
  const image = stripes(64);
  const out = await convert(textured([image], { emissiveTexture: { index: 0 }, occlusionTexture: { index: 0 } }));
  assert.equal(out.code, 0, out.stderr);
  assert.equal(out.bytes.indexOf(image), -1);
  assert.deepEqual([0, 1].map(i => readKtx2(ktx2Of(out, i)).srgb), [true, false]);
});

test('buffers without use and fields of further buffers', async () => {
  const unused = await convert({ json: { asset: { version: '2.0' }, buffers: [{ byteLength: 8 }] }, bin: Buffer.alloc(8, 1) });
  assert.deepEqual([unused.code, unused.json.buffers], [0, undefined]);
  const uri = bytes => `data:application/octet-stream;base64,${bytes.toString('base64')}`;
  const two = { asset: { version: '2.0' }, buffers: [{ uri: uri(Buffer.alloc(36, 1)), byteLength: 36 }, { uri: uri(Buffer.alloc(36, 2)), byteLength: 36, name: 'second' }], bufferViews: [0, 1].map(buffer => ({ buffer, byteLength: 36 })) };
  const joined = await convert(Buffer.from(JSON.stringify(two)));
  assert.match(joined.stderr, /RAVM010: the name, extras or extensions of buffer 1 are lost: the result has one buffer/);
  assert.deepEqual(view(joined, 1), Buffer.alloc(36, 2));
});

test('the list mode works only when something changed, and repeats its warnings', async () => {
  const dir = folder();
  const source = path.join(dir, 'a.glb');
  writeFileSync(source, glb(textured([png(10, 6, () => [1, 2, 3])], { emissiveTexture: { index: 0 } })));
  const job = { source: 'a.glb', logicalName: 'models/a.glb' };
  const output = path.join(dir, 'obj/files/models/a.glb');
  const first = await buildList(dir, [job]);
  assert.equal(first.code, 0, first.stderr);
  assert.equal((await buildList(dir, [{ source: 'a.glb', logicalName: 'a\tb\tc\td\te\tf' }])).code, 1);
  await buildList(dir, [job]);
  assert.match(first.stdout, /models\/a\.glb: /);
  const { mtimeMs } = statSync(output);

  const second = await buildList(dir, [job]);
  assert.equal(second.stdout, '');
  assert.equal(second.stderr, first.stderr);
  assert.match(second.stderr, /RAVM010/);
  assert.equal(statSync(output).mtimeMs, mtimeMs);

  const hash = () => createHash('sha256').update(readFileSync(output)).digest('hex');
  const good = hash();
  writeFileSync(output, 'damaged');
  assert.match((await buildList(dir, [job])).stdout, /a\.glb/);
  assert.equal(hash(), good);
  assert.match((await buildList(dir, [{ ...job, maxTextureSize: '256' }])).stdout, /a\.glb/);
  writeFileSync(source, glb(everything()));
  assert.match((await buildList(dir, [{ ...job, maxTextureSize: '256' }])).stdout, /a\.glb/);
  assert.notEqual(hash(), good);
});

test('a change in a referenced file is noticed', async () => {
  const dir = folder();
  writeFileSync(path.join(dir, 'a.png'), png(10, 6, () => [1, 2, 3]));
  writeFileSync(path.join(dir, 'a.gltf'), JSON.stringify({ asset: { version: '2.0' }, images: [{ uri: 'a.png' }] }));
  const job = { source: 'a.gltf', logicalName: 'a.gltf' };
  await buildList(dir, [job]);
  assert.equal((await buildList(dir, [job])).stdout, '');
  writeFileSync(path.join(dir, 'a.png'), png(10, 6, () => [3, 2, 1]));
  assert.match((await buildList(dir, [job])).stdout, /a\.gltf/);
});

test('outputs of removed models are deleted, other files are not', async () => {
  const dir = folder();
  for (const name of ['a', 'b']) writeFileSync(path.join(dir, `${name}.glb`), glb(everything()));
  const jobs = ['a', 'b'].map(name => ({ source: `${name}.glb`, logicalName: `m/${name}.glb` }));
  await buildList(dir, jobs);
  writeFileSync(path.join(dir, 'obj/files/m/mine.txt'), 'keep');
  const [record] = readdirSync(path.join(dir, 'obj/records'));
  const half = `${record}.123.tmp`; // of a build that was stopped
  for (const name of ['.DS_Store', 'notes.txt', 'own.json', half]) writeFileSync(path.join(dir, 'obj/records', name), 'keep');
  mkdirSync(path.join(dir, 'obj/records/own'));
  const { code, stderr } = await buildList(dir, [jobs[1]]);
  assert.equal(code, 0, stderr);
  const left = readdirSync(path.join(dir, 'obj/records'));
  assert.deepEqual(left.filter(name => !/^[0-9a-f]{64}\.json$/.test(name)).sort(), ['.DS_Store', 'notes.txt', 'own', 'own.json']);
  assert.ok(!existsSync(path.join(dir, 'obj/files/m/a.glb')) && left.length === 5);
  assert.ok(existsSync(path.join(dir, 'obj/files/m/b.glb')) && existsSync(path.join(dir, 'obj/files/m/mine.txt')));
});

test('any name works: those of the tool\'s own files, and one that was a folder before', async () => {
  const dir = folder();
  const [a, b] = [glb(everything()), glb(textured([stripes()], { emissiveTexture: { index: 0 } }))];
  writeFileSync(path.join(dir, 'a.glb'), a);
  writeFileSync(path.join(dir, 'b.glb'), b);
  const files = () => readdirSync(path.join(dir, 'obj/files'), { recursive: true }).map(name => name.replaceAll('\\', '/')).sort();
  const made = async names => {
    const { code, stderr } = await buildList(dir, names.map((logicalName, i) => ({ source: ['a.glb', 'b.glb'][i], logicalName })));
    assert.equal(code, 0, stderr);
    return names.map(name => JSON.parse(split(readFileSync(path.join(dir, 'obj/files', name))).text));
  };
  const names = ['x.glb', 'x.glb.ravia-model.json'];
  for (let i = 0; i < 2; i++) {
    const [first, second] = await made(names);
    assert.deepEqual([first.nodes?.length, second.materials?.length], [3, 1]);
    assert.deepEqual(files(), names);
  }
  await made(['models.list', 'records/x.json']);
  assert.deepEqual(files(), ['models.list', 'records', 'records/x.json']);

  // A folder becomes a file, and a file a folder.
  await made(['x.glb/deep/y.glb']);
  await made(['x.glb']);
  assert.deepEqual(files(), ['x.glb']);
  await made(['x.glb/y.glb']);
  assert.deepEqual(files(), ['x.glb', 'x.glb/y.glb']);
  for (const both of [['X.glb', 'x.glb/y.glb'], ['x.glb/y.glb', 'X.glb']]) {
    const { code, stderr } = await buildList(dir, both.map((logicalName, i) => ({ source: ['a.glb', 'b.glb'][i], logicalName })));
    assert.equal(code, 1);
    assert.match(stderr, /b\.glb : error RAVM001: has the name .*, which is also a folder in the name of another model/);
  }
});

test('names that differ only in case are one name', async () => {
  const dir = folder();
  mkdirSync(path.join(dir, 'other'));
  writeFileSync(path.join(dir, 'Pump.glb'), glb(everything()));
  writeFileSync(path.join(dir, 'other/x.glb'), glb(everything()));
  const both = await buildList(dir, [{ source: 'Pump.glb', logicalName: 'm/Pump.glb' }, { source: 'other/x.glb', logicalName: 'm/pump.glb' }]);
  assert.equal(both.code, 1);
  assert.match(both.stderr, /x\.glb : error RAVM001: has the same name \(m\/pump\.glb\)/);
  // Renamed only in case: the output of the new name stays.
  assert.equal((await buildList(dir, [{ source: 'other/x.glb', logicalName: 'm/pump.glb' }])).code, 0);
  assert.deepEqual(readdirSync(path.join(dir, 'obj/files/m')), ['pump.glb']); // and the old one is gone, also where both could exist
  // An accented letter may be one character or two; macOS takes both for the same file.
  for (const form of ['NFC', 'NFD']) {
    const logicalName = 'm/caf\u00e9.glb'.normalize(form);
    assert.equal((await buildList(dir, [{ source: 'other/x.glb', logicalName }])).code, 0);
    assert.ok(existsSync(path.join(dir, 'obj/files', logicalName)), form);
    assert.equal(readdirSync(path.join(dir, 'obj/files/m')).length, 1);
    assert.equal(readdirSync(path.join(dir, 'obj/records')).length, 1);
  }
});

test('the source is never overwritten', async () => {
  const dir = folder();
  const source = path.join(dir, 'Pump.glb');
  const bytes = glb(everything());
  writeFileSync(source, bytes);
  linkSync(source, path.join(dir, 'same.glb')); // the same file under another name, as "pump.glb" is on a Mac
  for (const output of ['Pump.glb', 'same.glb']) assert.match((await run([source, path.join(dir, output)])).stderr, /RAVM001: would be overwritten/);
  assert.deepEqual(readFileSync(source), bytes);
});

test('a linked folder does not lead out of the project', async t => {
  const outer = folder();
  const dir = path.join(outer, 'project');
  mkdirSync(path.join(outer, 'shared'));
  mkdirSync(dir);
  writeFileSync(path.join(outer, 'shared/a.png'), stripes());
  writeFileSync(path.join(outer, 'shared/b.glb'), glb(everything()));
  if (!link(path.join(outer, 'shared'), path.join(dir, 'tex'))) return t.skip('this account may not make symbolic links');
  writeFileSync(path.join(dir, 'm.gltf'), JSON.stringify({ asset: { version: '2.0' }, images: [{ uri: 'tex/a.png' }] }));
  const { stderr } = await buildList(dir, [{ source: 'm.gltf', logicalName: 'm.gltf' }, { source: 'tex/b.glb', logicalName: 'tex/b.glb' }]);
  assert.match(stderr, /m\.gltf : error RAVM001: image 0 \(tex\/a\.png\) is outside the project/);
  assert.match(stderr, /b\.glb : error RAVM001: is outside the project/);
});

test('bad items are reported with their file, and the other models are still made', async () => {
  const outer = folder();
  const dir = path.join(outer, 'project');
  mkdirSync(dir);
  for (const file of [path.join(outer, 'out.glb'), path.join(dir, 'a.glb'), path.join(dir, 'b.glb'), path.join(dir, 'c.glb')]) writeFileSync(file, glb(everything()));
  const linked = link(path.join(dir, 'a.glb'), path.join(dir, 'link.glb'));
  const result = await buildList(dir, [
    { source: '../out.glb', logicalName: '../out.glb' },
    { source: '../out.glb', logicalName: 'linked/out.glb', link: 'linked/out.glb' },
    { source: 'a.glb', logicalName: 'a.glb' },
    { source: 'b.glb', logicalName: 'a.glb' },
    { source: 'c.glb', logicalName: '../../c.glb', link: 'x' },
    { source: 'c.glb', logicalName: 'c.glb', maxTextureSize: '300' },
    { source: 'c.glb', logicalName: 'd.glb', maxTextureSize: '4294967297' }, // 1 in 32 bits
    { source: 'c.glb', logicalName: 'e.glb', maxTextureSize: '2' },
    ...(linked ? [{ source: 'link.glb', logicalName: 'link.glb' }] : []),
    { source: 'none.glb', logicalName: 'none.glb' },
  ]);
  assert.equal(result.code, 1);
  const lines = result.stderr.trim().split('\n');
  const expected = [/out\.glb : error RAVM001: is outside the project; add Link/, /b\.glb : error RAVM001: has the same name \(a\.glb\)/, /c\.glb : error RAVM001: has the name/, ...Array(3).fill(/c\.glb : error RAVM001: MaxTextureSize must be a power of two from 4 to 16384/), ...(linked ? [/link\.glb : error RAVM001: the model is a symbolic link/] : []), /none\.glb : error RAVM001: the model does not exist/];
  assert.equal(lines.length, expected.length, result.stderr);
  expected.forEach((pattern, i) => assert.match(lines[i], pattern));
  assert.ok(existsSync(path.join(dir, 'obj/files/linked/out.glb')) && existsSync(path.join(dir, 'obj/files/a.glb')));
});

test('the size of a JPEG is read from its frame header', () => {
  const jpeg = Buffer.from([0xff, 0xd8, 0xff, 0xe0, 0, 4, 1, 2, 0xff, 0xff, 0xc2, 0, 17, 8, 0, 32, 0, 64, 3, ...Array(9).fill(0)]);
  assert.deepEqual(imageSize(jpeg), { width: 64, height: 32, jpeg: true });
  assert.equal(imageSize(Buffer.from('RIFFxxxxWEBP')), null);
});

test('the models that Ravia loads in its own tests are the output of this tool', async () => {
  assert.ok(sourceModel().equals(readFileSync(path.join(FIXTURES, 'optimized/everything.source.glb'))), 'everything.source.glb is out of date: run node test/fixtures.mjs');
  for (const pair of PAIRS) assert.ok((await make(pair)).equals(readFileSync(path.join(FIXTURES, pair[1]))), `${pair[1]} is out of date: run node test/fixtures.mjs`);
});

test('wrong arguments print the usage', async () => {
  const { code, stderr } = await run(['one.glb']);
  assert.equal(code, 2);
  assert.match(stderr, /^usage:/);
});
