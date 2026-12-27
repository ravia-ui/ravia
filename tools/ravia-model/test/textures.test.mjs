// Which images are encoded, what extensions keep, and the threads of the encoder.
import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { writeFileSync } from 'node:fs';
import path from 'node:path';
import { test } from 'node:test';
import { isKtx2, readKtx2 } from '../ktx2.mjs';
import { glb, leaning, stripes, textured } from './models.mjs';
import { TOOL, convert, folder, ktx2Of, view } from './run.mjs';

test('words of an unknown extension are not taken for texture slots', async () => {
  const looks = { normalTexture: { index: 0 }, tableTexture: { index: 4711 }, layers: { baseColorTexture: { index: 1, note: [1] } } };
  const model = textured([stripes(), leaning(), stripes(32), stripes(64)], {
    pbrMetallicRoughness: { baseColorTexture: { index: 0 } },
    normalTexture: { index: 1 },
    occlusionTexture: { index: 2 },
    emissiveTexture: { index: 3 },
    extensions: { ACME_look: looks, KHR_materials_clearcoat: { clearcoatNormalTexture: { index: 1 }, baseColorTexture: { index: 2 } } },
  });
  model.json.extensions = { ACME_light: { cubeImages: [[3]], count: 2 } };
  model.json.extensionsUsed = ['ACME_look', 'ACME_light', 'KHR_materials_clearcoat'];
  const out = await convert(model);
  assert.deepEqual([out.code, out.stderr], [0, '']);
  const [material] = out.json.materials;
  assert.deepEqual(material.extensions.ACME_look, looks);
  assert.deepEqual(out.json.extensions, model.json.extensions);
  // Textures 0 to 2 are named by something unknown, so they keep their PNG, and the known slots use copies.
  assert.deepEqual(out.json.textures.slice(0, 3), [{ source: 0 }, { source: 1 }, { source: 2 }]);
  assert.deepEqual(out.json.images.slice(0, 4).map(image => image.mimeType), Array(4).fill('image/png'));
  const known = [material.pbrMetallicRoughness.baseColorTexture, material.normalTexture, material.occlusionTexture, material.emissiveTexture, material.extensions.KHR_materials_clearcoat.clearcoatNormalTexture];
  assert.deepEqual(known.map(({ index }) => readKtx2(ktx2Of(out, index)).srgb), [true, false, false, true, false]);
  assert.equal(known[1].index, known[4].index);
  assert.deepEqual(material.extensions.KHR_materials_clearcoat.baseColorTexture, { index: 2 });
});

test('a number that is no image of the model is not taken for one that the tool adds', async () => {
  // One image with two roles: the tool adds image 1 and texture 1, which the extension does not mean.
  const model = textured([stripes()], { emissiveTexture: { index: 0 }, normalTexture: { index: 0 } });
  model.json.extensions = { ACME_own: { image: 1, texture: 1 } };
  model.json.extensionsUsed = ['ACME_own'];
  const out = await convert(model);
  assert.deepEqual([out.code, out.stderr], [0, '']);
  assert.deepEqual([out.json.images.length, out.json.textures.length, out.json.extensions], [2, 2, model.json.extensions]);
});

test('an optional KTX2 texture keeps its fallback', async () => {
  const encoded = Buffer.from(ktx2Of(await convert(textured([stripes()], { emissiveTexture: { index: 0 } })), 0));
  const start = async (...lists) => {
    const model = textured([stripes(), encoded, leaning()], { emissiveTexture: { index: 0 }, normalTexture: { index: 1 } }, [{ source: 0, extensions: { KHR_texture_basisu: { source: 1 } } }, { source: 2 }]);
    model.json.images[1].mimeType = 'image/ktx2';
    for (const name of lists) model.json[name] = ['KHR_texture_basisu'];
    return convert(model);
  };
  const optional = await start('extensionsUsed');
  assert.equal(optional.code, 0);
  assert.match(optional.stderr, /RAVM010: PNG and JPEG images stay uncompressed: the model has KTX2 textures with a fallback/);
  assert.deepEqual([optional.json.extensionsRequired, isKtx2(view(optional, 2))], [undefined, false]);
  assert.deepEqual(optional.json.textures, [{ source: 0, extensions: { KHR_texture_basisu: { source: 1 } } }, { source: 2 }]);
  assert.deepEqual([view(optional, optional.json.images[0].bufferView), view(optional, optional.json.images[1].bufferView)], [stripes(), encoded]);
  // Where the fallback has no use already, the other image is converted.
  const required = await start('extensionsUsed', 'extensionsRequired');
  assert.deepEqual([required.stderr, readKtx2(ktx2Of(required, 1)).srgb], ['', false]);
});

/** Runs the tool with a changed Worker. A build that waits forever is stopped and has the exit code null. */
function withWorker(change) {
  const dir = folder();
  writeFileSync(path.join(dir, 'm.glb'), glb(textured([stripes(), leaning(), stripes(32)], { emissiveTexture: { index: 0 }, normalTexture: { index: 1 }, occlusionTexture: { index: 2 } })));
  writeFileSync(path.join(dir, 'change.cjs'), `
    const threads = require('node:worker_threads');
    const { syncBuiltinESMExports } = require('node:module');
    require('node:os').availableParallelism = () => 8;
    let started = 0;
    const Real = threads.Worker;
    if (threads.isMainThread) threads.Worker = class extends Real { constructor(file) { ${change} } };
    syncBuiltinESMExports();`);
  return new Promise(resolve => execFile(process.execPath, ['--require', path.join(dir, 'change.cjs'), TOOL, path.join(dir, 'm.glb'), path.join(dir, 'out.glb')], { timeout: 20_000 }, (error, _, stderr) => resolve({ code: error ? error.code : 0, stderr })));
}

test('a thread that does not start or ends early stops the build instead of hanging it', async () => {
  const [normal, partial, early, thrown] = await Promise.all([
    withWorker('super(file);'),
    withWorker(`if (++started === 2) throw new Error('no more threads'); super(file);`),
    withWorker(`super(++started === 1 ? 'process.exit(0)' : file, { eval: started === 1 });`),
    withWorker(`super(++started === 3 ? 'throw new Error("out of luck")' : file, { eval: started === 3 });`),
  ]);
  assert.deepEqual([normal.code, normal.stderr], [0, '']);
  assert.equal(partial.code, 1);
  assert.match(partial.stderr, /m\.glb : error RAVM001: could not be optimized: no more threads/);
  assert.equal(early.code, 1);
  assert.match(early.stderr, /m\.glb : error RAVM001: could not be optimized: a thread of the encoder ended early \(exit code 0\)/);
  assert.equal(thrown.code, 1);
  assert.match(thrown.stderr, /m\.glb : error RAVM001: could not be optimized: out of luck/);
});
