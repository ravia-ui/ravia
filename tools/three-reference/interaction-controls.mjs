// Offline r186 camera traces for the hand-built viewer. No DOM or renderer.
import { PerspectiveCamera, REVISION } from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { MapControls } from 'three/addons/controls/MapControls.js';
import { mkdirSync, writeFileSync } from 'node:fs';

if (REVISION !== '186') throw new Error('Expected three r186');
const traces = {};
for (const Controls of [OrbitControls, MapControls]) {
  const camera = new PerspectiveCamera(50, 1, 0.1, 2000);
  camera.position.z = 5;
  const control = new Controls(camera);
  control.domElement = { clientHeight: 300, clientWidth: 300 };
  if (Controls === MapControls) control.pan(30, 10);
  else control.rotateLeft(2 * Math.PI * 30 / 300);
  control.update();
  traces[Controls.name] = camera.position.toArray();
}
const dir = new URL('../../tests/Ravia.Three.Tests/Fixtures/Interaction/', import.meta.url);
mkdirSync(dir, { recursive: true });
writeFileSync(new URL('controls.json', dir), JSON.stringify(traces, null, 2) + '\n');
