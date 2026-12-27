// Writes the models that Ravia's own reader loads in OptimizedModelTests: `node test/fixtures.mjs` after a change of
// the tool that changes its output. tool.test.mjs fails when they are out of date.
import { mkdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { readModel } from '../gltf.mjs';
import { optimize } from '../optimize.mjs';
import { everything, glb, stripes } from './models.mjs';

export const FIXTURES = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../../tests/Ravia.Three.Tests/Loaders/Fixtures');

/** Source, output and options of each fixture, relative to the fixture folder. */
export const PAIRS = [
  ['Fox.glb', 'optimized/Fox.glb', { maxTextureSize: 256, textures: true }],
  ['optimized/everything.source.glb', 'optimized/everything.glb', { maxTextureSize: 8, textures: true }],
];

export async function make([source, , options]) {
  const file = path.join(FIXTURES, source);
  return (await optimize(readModel(file, [path.dirname(file)]), options)).glb;
}

/** Every feature of the test model, and one image that is both a colour and a normal map. */
export function sourceModel() {
  const uri = `data:image/png;base64,${stripes(16).toString('base64')}`;
  const model = everything({
    images: [{ name: 'stripes', uri }],
    textures: [{ source: 0 }],
    materials: [{ name: 'Paint', pbrMetallicRoughness: { baseColorTexture: { index: 0 }, metallicFactor: 0 }, normalTexture: { index: 0 } }],
  });
  model.json.meshes[0].primitives[0].material = 0;
  return glb(model);
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  mkdirSync(path.join(FIXTURES, 'optimized'), { recursive: true });
  writeFileSync(path.join(FIXTURES, 'optimized/everything.source.glb'), sourceModel());
  for (const pair of PAIRS) writeFileSync(path.join(FIXTURES, pair[1]), await make(pair));
}
