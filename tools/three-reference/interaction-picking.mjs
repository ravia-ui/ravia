// Dev-only three.js r186 (MIT). Numeric reference data, no model downloads.
import * as T from 'three';
import { mkdirSync, writeFileSync } from 'node:fs';

if (T.REVISION !== '186') throw new Error('Expected three.js r186');
const output = new URL('../../tests/Ravia.Three.Tests/Fixtures/Interaction/', import.meta.url);
mkdirSync(output, { recursive: true });
const root = new T.Group();
root.position.set(0, 0, -1);
root.scale.set(-2, 1, 0.5);
const mesh = new T.Mesh(new T.BoxGeometry(), new T.MeshBasicMaterial());
mesh.rotation.y = 0.3;
root.add(mesh);
root.updateMatrixWorld();
const picker = new T.Raycaster();
const results = [];
for (const camera of [new T.PerspectiveCamera(50, 1, .1, 100), new T.OrthographicCamera(-1, 1, 1, -1, .1, 100)]) {
  camera.position.z = 5;
  camera.updateMatrixWorld();
  picker.setFromCamera(new T.Vector2(.11, -.08), camera);
  const hits = picker.intersectObject(root);
  if (hits.length !== 1) throw new Error('Expected one unique face');
  const [hit] = hits;
  results.push([hit.distance, hit.faceIndex, ...hit.point.toArray(), ...hit.uv.toArray(), ...hit.normal.toArray()]);
}
writeFileSync(new URL('picking.json', output), JSON.stringify(results, null, 2) + '\n');
