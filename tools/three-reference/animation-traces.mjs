// Offline r186 traces of AnimationMixer for tests/Ravia.Three.Tests/Animation. No DOM or renderer.
// Usage: node tools/three-reference/animation-traces.mjs
import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { mkdirSync, writeFileSync } from 'node:fs';

if (THREE.REVISION !== '186') throw new Error('Expected three r186');
const { VectorKeyframeTrack: V, QuaternionKeyframeTrack: Q, NumberKeyframeTrack: N, ColorKeyframeTrack: C } = THREE;
const { BooleanKeyframeTrack: B, StringKeyframeTrack: S, AnimationClip: Clip, AnimationMixer: Mixer } = THREE;
const DELTAS = [1 / 60, 1 / 60, 0.031, 0.008, 0.05];
const quat = (x, y, z) => new THREE.Quaternion().setFromEuler(new THREE.Euler(x, y, z)).toArray();
const flat = (...parts) => parts.flat();

// The same scene and clips as AnimationScene in the C# tests.
function scene() {
  const root = new THREE.Group();
  const arm = new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshStandardMaterial());
  arm.name = 'Arm';
  arm.position.set(0.5, -1, 2);
  arm.quaternion.fromArray(quat(0.25, 0.5, -0.125));
  arm.material.opacity = 0.5;
  root.add(arm);
  return { root, arm };
}
const walk = () => new Clip('Walk', -1, [
  new V('Arm.position', [0, 0.4, 1.2], [0, 0, 0, 1, 2, 3, 0, 0, 0]),
  new Q('Arm.quaternion', [0, 0.6, 1.2], flat(quat(0, 0, 0), quat(0, 1.5, 0), quat(0, 0, 0))),
]);
const run = () => new Clip('Run', -1, [
  new V('Arm.position', [0, 0.3, 0.8], [5, 0, 0, 6, -2, 1, 5, 0, 0]),
  new Q('Arm.quaternion', [0, 0.5, 0.8], flat(quat(0.5, 0, 0), quat(0, 0, 2), quat(0.5, 0, 0))),
]);
const nod = () => new Clip('Nod', -1, [
  new V('Arm.position', [0, 0.5, 1], [0, 1, 0, 0, 3, 0, 0, 1, 0]),
  new Q('Arm.quaternion', [0, 0.5, 1], flat(quat(0, 0, 0.25), quat(0, 0, 0.75), quat(0, 0, 0.25))),
]);
const curve = () => new Clip('Curve', -1, [
  new V('Arm.position', [0, 0.25, 0.5, 1], [0, 0, 0, 1, 2, 0, 0, 3, 1, 4, 0, 0], THREE.InterpolateSmooth),
]);
const states = () => new Clip('States', -1, [
  new B('.visible', [0, 0.3, 0.6], [true, false, true]),
  new S('Arm.name', [0, 0.4, 0.8], ['Arm', 'one', 'two']),
  new C('Arm.material.color', [0, 0.5, 1], [1, 0, 0, 0, 1, 0, 0, 0, 1]),
  new N('Arm.material.opacity', [0, 1], [0, 1], THREE.InterpolateDiscrete),
  new N('Arm.scale[y]', [0, 1], [1, 3]),
]);

function trace(steps, start, during = () => {}) {
  const { root, arm } = scene();
  const mixer = new Mixer(root);
  const events = [];
  let step = 0;
  mixer.addEventListener('loop', (e) => events.push([step, 0, e.loopDelta]));
  mixer.addEventListener('finished', (e) => events.push([step, 1, e.direction]));
  const actions = start(mixer, arm);
  const values = [];
  for (; step < steps; step++) {
    during(step, actions, mixer, arm);
    mixer.update(DELTAS[step % DELTAS.length]);
    const m = arm.material;
    values.push([...arm.position.toArray(), ...arm.quaternion.toArray(), arm.scale.y, ...m.color.toArray(), m.opacity,
      root.visible ? 1 : 0, ['Arm', 'one', 'two'].indexOf(arm.name)].map((v) => Number(v.toPrecision(9))));
  }
  return { values, events };
}

const traces = {
  crossfade: trace(200, (m) => [m.clipAction(walk()).play(), m.clipAction(run())], (i, [a, b]) => {
    if (i === 30) b.play().crossFadeFrom(a, 0.35, true);
    if (i === 110) a.reset().play().crossFadeFrom(b, 0.5, false);
  }),
  pingPong: trace(120, (m) => {
    const a = m.clipAction(walk()).setLoop(THREE.LoopPingPong, 3);
    a.clampWhenFinished = true;
    return [a.play()];
  }),
  backwards: trace(120, (m) => [m.clipAction(run()).setLoop(THREE.LoopRepeat, 3).setEffectiveTimeScale(-0.75).play()]),
  once: trace(90, (m) => [m.clipAction(walk()).setLoop(THREE.LoopOnce, 1).startAt(0.4).fadeIn(0.3).play()], (i, [a], m) => {
    if (i === 60) m.timeScale = 2;
  }),
  halt: trace(90, (m) => [m.clipAction(run()).play().setEffectiveWeight(0.6)], (i, [a]) => {
    if (i === 20) a.halt(0.5);
    if (i === 60) a.fadeOut(0.25);
  }),
  smooth: trace(120, (m) => {
    const a = m.clipAction(curve()).setLoop(THREE.LoopRepeat, 2);
    a.zeroSlopeAtEnd = false;
    return [a.play()];
  }),
  additive: trace(120, (m) => [m.clipAction(walk()).play(),
    m.clipAction(THREE.AnimationUtils.makeClipAdditive(nod(), 9)).play().setEffectiveWeight(0.7)], (i, [, b]) => {
    if (i === 70) b.setEffectiveWeight(0.2);
  }),
  // Three actions turn the same bone. After a stop, r186 mixes them in another order.
  order: trace(120, (m) => [walk, run, nod].map((clip) => m.clipAction(clip()).play().setEffectiveWeight(0.5)), (i, [a, b]) => {
    if (i === 20) a.stop();
    if (i === 40) a.play().setEffectiveWeight(0.4);
    if (i === 80) b.stop();
  }),
  states: trace(120, (m) => [m.clipAction(states()).play(), m.clipAction(walk()).play().setEffectiveWeight(0.3)], (i, [a]) => {
    if (i === 60) a.setEffectiveWeight(0.75);
    if (i === 90) a.stop();
  }),
  // Ten minutes in, the single precision of fades and warps shows.
  late: trace(40, (m) => [m.update(600).clipAction(walk()).play().fadeIn(0.1).warp(0.5, 1.5, 0.3)], (i, [a]) => {
    if (i === 20) a.fadeOut(0.15);
  }),
  subclip: trace(60, (m) => [m.clipAction(THREE.AnimationUtils.subclip(curve(), 'Part', 7, 31, 30)).play()]),
};

function pack(json, floats) {
  const text = Buffer.from(JSON.stringify(json));
  const head = Buffer.concat([text, Buffer.alloc((4 - (text.length % 4)) % 4, ' ')]);
  const body = Buffer.from(new Float32Array(floats).buffer);
  const u32 = (...v) => Buffer.from(new Uint32Array(v).buffer);
  return Buffer.concat([u32(0x46546c67, 2, 28 + head.length + body.length, head.length, 0x4e4f534a), head, u32(body.length, 0x004e4942), body]);
}

// A file with every interpolation of glTF. The C# test loads the same bytes.
function glb() {
  const floats = [];
  const accessors = [];
  const add = (type, values) => {
    const size = { SCALAR: 1, VEC3: 3, VEC4: 4 }[type];
    const accessor = { bufferView: accessors.length, componentType: 5126, count: values.length / size, type };
    if (type === 'SCALAR') Object.assign(accessor, { min: [Math.min(...values)], max: [Math.max(...values)] });
    accessors.push({ accessor, view: { buffer: 0, byteOffset: floats.length * 4, byteLength: values.length * 4 } });
    floats.push(...values);
    return accessors.length - 1;
  };
  const times = add('SCALAR', [0, 0.5, 1.25]);
  const zero = [0, 0, 0, 0];
  const samplers = [
    { input: times, interpolation: 'CUBICSPLINE', output: add('VEC3', [0, 0, 0, 0, 0, 0, 1, 4, 0, -1, 0, 2, 2, 1, 0, 0, 0, 3, 1, 1, 1, 0, 0, 0, 0, 0, 0]) },
    { input: times, interpolation: 'CUBICSPLINE', output: add('VEC4', flat(zero, quat(0, 0, 0), [0, 1, 0, 0], [0, 0.5, 0, 0], quat(0, 1, 0), zero, zero, quat(1, 0, 0), zero)) },
    { input: times, interpolation: 'STEP', output: add('VEC3', [1, 1, 1, 1, 2, 1, 1, 3, 1]) },
    { input: times, output: add('VEC3', [0, 0, 0, 1, 1, 1, 2, 0, 2]) },
  ];
  const target = (sampler, node, path) => ({ sampler, target: { node, path } });
  const json = {
    asset: { version: '2.0' }, scene: 0, scenes: [{ nodes: [0] }],
    nodes: [{ name: 'Root', children: [1, 2] }, { name: 'Part' }, { name: 'Part' }],
    animations: [
      { name: 'All', samplers, channels: [target(0, 1, 'translation'), target(1, 1, 'rotation'), target(2, 1, 'scale'), target(3, 2, 'translation')] },
      { samplers: [samplers[3]], channels: [target(0, 1, 'translation')] },
    ],
    accessors: accessors.map((a) => a.accessor), bufferViews: accessors.map((a) => a.view), buffers: [{ byteLength: floats.length * 4 }],
  };
  return pack(json, floats);
}
const file = glb();
globalThis.self = globalThis;
const gltf = await new GLTFLoader().parseAsync(file.buffer.slice(file.byteOffset, file.byteOffset + file.length), '');
{
  const mixer = new Mixer(gltf.scene);
  mixer.clipAction(gltf.animations[0]).play();
  const [a, b] = gltf.scene.children[0].children;
  const values = [];
  for (let step = 0; step < 100; step++) {
    mixer.update(DELTAS[step % DELTAS.length]);
    values.push([...a.position.toArray(), ...a.quaternion.toArray(), a.scale.y, ...b.position.toArray()].map((v) => Number(v.toPrecision(9))));
  }
  traces.gltf = { values, events: [], names: gltf.animations.map((c) => [c.name, c.duration]) };
}

// Names of files that use a name or a part more than once. Every node stands at its own X, so the C# test can tell which object
// a name finds: here [name, X] of all objects, and the paths of all tracks.
const triangle = { attributes: { POSITION: 0 } };
const rigged = { attributes: { POSITION: 0, JOINTS_0: 3, WEIGHTS_0: 4 } };
const moves = (...nodes) => ({ samplers: [{ input: 1, output: 2 }], channels: nodes.map((node) => ({ sampler: 0, target: { node, path: 'translation' } })) });
const light = (index) => ({ KHR_lights_punctual: { light: index } });
const lens = { type: 'perspective', perspective: { yfov: 1, znear: 1, zfar: 10 } };
const named = {
  shared: {
    scenes: [{ name: 'Lens', nodes: [0, 1, 2, 3, 4, 5, 6] }],
    nodes: [{ name: 'Left', mesh: 0, camera: 0 }, { name: 'Right', mesh: 0, camera: 0 }, { name: 'A', camera: 1, extensions: light(0) },
      { name: 'B', mesh: 1, extensions: light(0) }, { name: 'light_0' }, { name: 'mesh_1', mesh: 1, camera: 1 }, { name: 'C', camera: 2, extensions: light(1) }],
    cameras: [{ name: 'Lens', ...lens }, lens, { name: 'Lens', ...lens }],
    extensions: { KHR_lights_punctual: { lights: [{ type: 'point' }, { type: 'point' }] } },
    meshes: [{ name: 'Lens', primitives: [triangle] }, { primitives: [triangle, triangle] }],
  },
  rig: {
    scenes: [{ nodes: [0, 1, 2] }],
    nodes: [{ name: 'Body', mesh: 0, skin: 0, children: [4] }, { name: 'Hand' }, { name: 'Arm', children: [3, 5] }, { name: 'Hand' }, { name: 'Hand' }, { name: 'Hand' }],
    skins: [{ joints: [2, 5, 3] }],
    meshes: [{ name: 'Hand', primitives: [rigged] }],
    animations: [moves(1, 3, 4, 5)],
  },
  // Two nodes share a mesh of two parts and have a camera of their own; two others share one and have nothing else.
  groups: {
    scenes: [{ nodes: [0, 1, 2, 3] }],
    nodes: [{ name: 'Left', mesh: 0, camera: 0 }, { name: 'Right', mesh: 0, camera: 1 }, { name: 'Only', mesh: 1 }, { name: 'Also', mesh: 1 }],
    cameras: [{ name: 'Near', ...lens }, { name: 'Far', ...lens }],
    meshes: [{ name: 'Pair', primitives: [triangle, triangle] }, { name: 'Two', primitives: [triangle, triangle] }],
  },
  // A node that has nothing but one part is that part, except a joint.
  parts: {
    scenes: [{ nodes: [0, 1, 2, 3, 4, 5, 6] }],
    nodes: [{ name: 'Left', camera: 0 }, { name: 'Right', camera: 0 }, { name: 'Lens_instance_0' }, { name: 'Skin', mesh: 0, skin: 0 },
      { name: 'Hand', mesh: 1 }, { name: 'Shelf', mesh: 1 }, { name: 'Lamp', extensions: light(0) }],
    cameras: [{ name: 'Lens', ...lens }],
    extensions: { KHR_lights_punctual: { lights: [{ name: 'Bulb', type: 'point' }] } },
    skins: [{ joints: [4] }],
    meshes: [{ name: 'Body', primitives: [rigged] }, { name: 'Sword', primitives: [triangle] }],
    animations: [moves(2, 4)],
  },
  outside: {
    scenes: [{ nodes: [0] }],
    nodes: [{ name: 'Hand' }, { name: 'Hand' }, { name: 'Hand', children: [3] }, { name: 'Hand' }],
    animations: [moves(2, 0), moves(1, 3)],
  },
};
const names = {};
for (const [title, json] of Object.entries(named)) {
  json.nodes.forEach((node, i) => { node.translation = [i + 1, 0, 0]; });
  const floats = [0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 1, 0, 0, 0, 9, 9, 9, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0];
  const view = (byteOffset, byteLength) => ({ buffer: 0, byteOffset, byteLength });
  const bytes = pack({
    asset: { version: '2.0' }, extensionsUsed: json.extensions ? ['KHR_lights_punctual'] : undefined, ...json,
    buffers: [{ byteLength: floats.length * 4 }], bufferViews: [view(0, 36), view(36, 8), view(44, 24), view(68, 12), view(80, 48)],
    accessors: [{ bufferView: 0, componentType: 5126, count: 3, type: 'VEC3', min: [0, 0, 0], max: [1, 1, 0] },
      { bufferView: 1, componentType: 5126, count: 2, type: 'SCALAR', min: [0], max: [1] }, { bufferView: 2, componentType: 5126, count: 2, type: 'VEC3' },
      { bufferView: 3, componentType: 5121, count: 3, type: 'VEC4' }, { bufferView: 4, componentType: 5126, count: 3, type: 'VEC4' }],
  }, floats);
  const model = await new GLTFLoader().parseAsync(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length), '');
  const objects = [];
  model.scene.traverse((o) => { if (o.name) objects.push([o.name, o.matrixWorld.elements[12]]); });
  names[title] = { file: bytes.toString('base64'), objects, tracks: model.animations.map((clip) => clip.tracks.map((t) => t.name)) };
}

const dir = new URL('../../tests/Ravia.Three.Tests/Fixtures/Animation/', import.meta.url);
mkdirSync(dir, { recursive: true });
writeFileSync(new URL('mixer.json', dir), `${JSON.stringify(traces)}\n`);
writeFileSync(new URL('interpolations.glb', dir), file);
writeFileSync(new URL('names.json', dir), `${JSON.stringify(names)}\n`);
