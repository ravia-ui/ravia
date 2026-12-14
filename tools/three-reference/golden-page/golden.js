// Dev-only: builds a scene described by scenes.json with three.js r186 and returns its pixels.
// WebGPU scenes use WebGPURenderer (antialias, dpr 1) and fail loudly without real WebGPU.
// Scenes with "renderer": "webgl" (only MeshDepthMaterial, plan delta Q3) use WebGLRenderer.
import * as THREE from 'three/webgpu';
import * as THREEGL from 'three-webgl';

function geometryOf(T, g) {
  const geometry = baseGeometryOf(T, g);
  if (g.vertexColors === 'normal') {
    // Deterministic colour attribute shared with the C# builder: colour = normal * 0.5 + 0.5.
    const n = geometry.getAttribute('normal');
    const c = new Float32Array(n.count * 3);
    for (let i = 0; i < n.count; i++) {
      c[i * 3] = n.getX(i) * 0.5 + 0.5;
      c[i * 3 + 1] = n.getY(i) * 0.5 + 0.5;
      c[i * 3 + 2] = n.getZ(i) * 0.5 + 0.5;
    }
    geometry.setAttribute('color', new T.BufferAttribute(c, 3));
  }
  return geometry;
}

function baseGeometryOf(T, g) {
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
    case 'MeshLambert': return new T.MeshLambertMaterial(props);
    case 'MeshPhong': return new T.MeshPhongMaterial(props);
    case 'MeshStandard': return new T.MeshStandardMaterial(props);
    case 'MeshPhysical': return new T.MeshPhysicalMaterial(props);
    case 'MeshToon': return new T.MeshToonMaterial(props);
    case 'MeshMatcap': return new T.MeshMatcapMaterial(props);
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

function lightOf(T, l) {
  let light;
  switch (l.type) {
    case 'Ambient': light = new T.AmbientLight(l.color ?? 0xffffff, l.intensity ?? 1); break;
    case 'Hemisphere': light = new T.HemisphereLight(l.color ?? 0xffffff, l.groundColor ?? 0xffffff, l.intensity ?? 1); break;
    case 'Directional': light = new T.DirectionalLight(l.color ?? 0xffffff, l.intensity ?? 1); break;
    case 'Point': light = new T.PointLight(l.color ?? 0xffffff, l.intensity ?? 1, l.distance ?? 0, l.decay ?? 2); break;
    case 'Spot': light = new T.SpotLight(l.color ?? 0xffffff, l.intensity ?? 1, l.distance ?? 0, l.angle ?? Math.PI / 3, l.penumbra ?? 0, l.decay ?? 2); break;
    default: throw new Error(`unknown light ${l.type}`);
  }
  if (l.position) light.position.fromArray(l.position);
  return light;
}

function buildScene(T, desc) {
  const scene = new T.Scene();
  if (desc.background != null) scene.background = new T.Color(desc.background);
  if (desc.fog) {
    scene.fog = desc.fog.type === 'exp2'
      ? new T.FogExp2(desc.fog.color, desc.fog.density)
      : new T.Fog(desc.fog.color, desc.fog.near, desc.fog.far);
  }
  for (const l of desc.lights ?? []) {
    const light = lightOf(T, l);
    scene.add(light);
    if (l.target) {
      // Targets join the scene so their matrixWorld follows the position (the C# builder does the same).
      light.target.position.fromArray(l.target);
      scene.add(light.target);
    }
  }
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
  if (desc.toneMapping != null) renderer.toneMapping = desc.toneMapping;
  if (desc.exposure != null) renderer.toneMappingExposure = desc.exposure;
  const scene = buildScene(T, desc);
  const camera = cameraOf(T, desc.camera, w / h);
  renderer.render(scene, camera);           // synchronous submit; read back in the same task
  const pixels = readPixels(renderer.domElement, w, h);
  renderer.dispose();
  renderer.domElement.remove();
  return { width: w, height: h, pixels, adapterInfo };
};
window.goldenReady = true;
