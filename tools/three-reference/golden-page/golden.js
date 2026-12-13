// Dev-only: builds a scene described by scenes.json with three.js r186 and returns its pixels.
// WebGPU scenes use WebGPURenderer (antialias, dpr 1) and fail loudly without real WebGPU.
// Scenes with "renderer": "webgl" (only MeshDepthMaterial, plan delta Q3) use WebGLRenderer.
import * as THREE from 'three/webgpu';
import * as THREEGL from 'three-webgl';

function geometryOf(T, g) {
  const p = g.params ?? [];
  switch (g.type) {
    case 'Box': return new T.BoxGeometry(...p);
    case 'Plane': return new T.PlaneGeometry(...p);
    case 'Sphere': return new T.SphereGeometry(...p);
    case 'Cylinder': return new T.CylinderGeometry(...p);
    case 'Cone': return new T.ConeGeometry(...p);
    case 'Circle': return new T.CircleGeometry(...p);
    case 'Ring': return new T.RingGeometry(...p);
    case 'Torus': return new T.TorusGeometry(...p);
    case 'TorusKnot': return new T.TorusKnotGeometry(...p);
    case 'Capsule': return new T.CapsuleGeometry(...p);
    case 'Icosahedron': return new T.IcosahedronGeometry(...p);
    case 'Octahedron': return new T.OctahedronGeometry(...p);
    case 'Tetrahedron': return new T.TetrahedronGeometry(...p);
    case 'Dodecahedron': return new T.DodecahedronGeometry(...p);
    case 'Polyhedron': return new T.PolyhedronGeometry(...p);
    default: throw new Error(`unknown geometry ${g.type}`);
  }
}

const SIDES = { front: 0, back: 1, double: 2 };

function materialOf(T, m) {
  const props = {};
  for (const [k, v] of Object.entries(m)) {
    if (k === 'type') continue;
    props[k] = k === 'side' ? SIDES[v] : v;
  }
  switch (m.type) {
    case 'MeshBasic': return new T.MeshBasicMaterial(props);
    case 'MeshNormal': return new T.MeshNormalMaterial(props);
    case 'MeshDepth': return new T.MeshDepthMaterial(props);
    default: throw new Error(`unknown material ${m.type}`);
  }
}

function cameraOf(T, c, aspect) {
  const cam = c.type === 'Orthographic'
    ? new T.OrthographicCamera(...(c.params ?? []))
    : new T.PerspectiveCamera(c.params?.[0] ?? 50, aspect, c.params?.[2] ?? 0.1, c.params?.[3] ?? 2000);
  if (c.position) cam.position.fromArray(c.position);
  if (c.lookAt) cam.lookAt(...c.lookAt);
  cam.updateProjectionMatrix();
  return cam;
}

function buildScene(T, desc) {
  const scene = new T.Scene();
  if (desc.background != null) scene.background = new T.Color(desc.background);
  const byName = new Map();
  for (const o of desc.objects ?? []) {
    let obj;
    if (o.kind === 'Group') obj = new T.Group();
    else obj = new T.Mesh(geometryOf(T, o.geometry), materialOf(T, o.material));
    if (o.name) byName.set(o.name, obj);
    if (o.position) obj.position.fromArray(o.position);
    if (o.rotation) obj.rotation.fromArray(o.rotation);
    if (o.scale) obj.scale.fromArray(o.scale);
    if (o.renderOrder != null) obj.renderOrder = o.renderOrder;
    (o.parent ? byName.get(o.parent) : scene).add(obj);
  }
  return scene;
}

function readPixels(canvas, w, h) {
  const c2 = document.createElement('canvas');
  c2.width = w; c2.height = h;
  const ctx = c2.getContext('2d', { colorSpace: 'srgb', willReadFrequently: true });
  ctx.drawImage(canvas, 0, 0);
  const data = ctx.getImageData(0, 0, w, h, { colorSpace: 'srgb' }).data;
  let s = '';
  for (let i = 0; i < data.length; i += 0x8000) s += String.fromCharCode(...data.subarray(i, i + 0x8000));
  return btoa(s);
}

window.renderScene = async (desc) => {
  const [w, h] = desc.size ?? [512, 512];
  const webgl = desc.renderer === 'webgl';
  const T = webgl ? THREEGL : THREE;
  let adapterInfo = null;
  if (!webgl) {
    if (!navigator.gpu) throw new Error('navigator.gpu missing: WebGPU unavailable (no fallback allowed)');
    const adapter = await navigator.gpu.requestAdapter();
    if (!adapter) throw new Error('no WebGPU adapter (no fallback allowed)');
    if (adapter.info?.isFallbackAdapter) throw new Error('fallback (software) WebGPU adapter refused');
    adapterInfo = { vendor: adapter.info?.vendor, architecture: adapter.info?.architecture, description: adapter.info?.description };
  }
  const renderer = webgl
    ? new THREEGL.WebGLRenderer({ antialias: true, alpha: true, preserveDrawingBuffer: true })
    : new THREE.WebGPURenderer({ antialias: true });
  renderer.setPixelRatio(1);
  renderer.setSize(w, h);
  document.body.appendChild(renderer.domElement);
  if (!webgl) {
    await renderer.init();
    if (!renderer.backend.isWebGPUBackend) throw new Error('WebGPURenderer fell back to WebGL2 (no fallback allowed)');
  }
  if (desc.clear) renderer.setClearColor(new T.Color(desc.clear.color), desc.clear.alpha);
  const scene = buildScene(T, desc);
  const camera = cameraOf(T, desc.camera, w / h);
  renderer.render(scene, camera);           // synchronous submit; read back in the same task
  const pixels = readPixels(renderer.domElement, w, h);
  renderer.dispose();
  renderer.domElement.remove();
  return { width: w, height: h, pixels, adapterInfo };
};
window.goldenReady = true;
