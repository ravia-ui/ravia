// Dev-only: builds a scene described by scenes.json with three.js r186 and returns its pixels.
// WebGPU scenes use WebGPURenderer (antialias, dpr 1) and fail loudly without real WebGPU.
// Scenes with "renderer": "webgl" (only MeshDepthMaterial, plan delta Q3) use WebGLRenderer.
// Schema 2 (plan m10b F2b): the file-level "textures" dictionary (image files relative to the goldens folder, served
// at /goldens/, or inline DataTexture data; render-goldens.mjs passes it with every scene) that material map
// properties reference by name; geometry "uv1": true adds a uv1 attribute equal to uv.
import * as THREE from 'three/webgpu';
import { environmentsOf, assignEnvironment } from './environments.js';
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
  if (g.uv1) geometry.setAttribute('uv1', geometry.getAttribute('uv').clone());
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

const isMapKey = (k) => k === 'map' || k === 'matcap' || k.endsWith('Map');
const VECTOR2_KEYS = new Set(['normalScale', 'clearcoatNormalScale']);

function materialOf(T, m, textures) {
  const props = {};
  for (const [k, v] of Object.entries(m)) {
    if (k === 'type') continue;
    if (k === 'side') props[k] = SIDES[v];
    else if (k === 'envMapRotation') props[k] = new T.Euler(...v);
    else if (isMapKey(k)) {
      if (!textures.has(v)) throw new Error(`unknown texture ${v}`);
      props[k] = textures.get(v);
    } else if (VECTOR2_KEYS.has(k)) props[k] = new T.Vector2(v[0], v[1]);
    else props[k] = v;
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

// Texture properties a scene may set (r186 names and numeric constants; colorSpace '', 'srgb' or 'srgb-linear').
const TEXTURE_SCALARS = ['colorSpace', 'wrapS', 'wrapT', 'magFilter', 'minFilter', 'generateMipmaps', 'flipY',
  'premultiplyAlpha', 'rotation', 'channel', 'anisotropy'];
const TEXTURE_VECTORS = ['repeat', 'offset', 'center'];

async function texturesOf(T, desc, renderer) {
  const out = new Map();
  const loader = new T.TextureLoader();
  const used = new Set();
  for (const l of desc.lights ?? []) if (l.map) used.add(l.map);
  for (const o of desc.objects ?? []) {
    for (const [k, v] of Object.entries(o.material ?? {})) if (isMapKey(k)) used.add(v);
  }
  const dispose = desc.environmentSetup ? await environmentsOf(renderer, desc.environmentSetup, used, out) : null;
  for (const name of used) {
    if (out.has(name)) continue;
    const t = desc.textures?.[name];
    if (!t) throw new Error(`unknown texture ${name}`);
    let texture;
    if (t.data) {
      const type = t.type ?? T.UnsignedByteType;
      const Arr = type === T.FloatType ? Float32Array : type === T.HalfFloatType ? Uint16Array : Uint8Array;
      texture = new T.DataTexture(new Arr(t.data), t.width, t.height, t.format ?? T.RGBAFormat, type);
    } else {
      texture = await loader.loadAsync(`/goldens/${t.src}`);
    }
    for (const k of TEXTURE_SCALARS) if (t[k] !== undefined) texture[k] = t[k];
    for (const k of TEXTURE_VECTORS) if (t[k] !== undefined) texture[k].fromArray(t[k]);
    texture.needsUpdate = true;
    out.set(name, texture);
  }
  return { textures: out, dispose };
}

function buildScene(T, desc, textures) {
  const scene = new T.Scene();
  if (desc.background != null) scene.background = new T.Color(desc.background);
  if (desc.environmentSetup) assignEnvironment(scene, desc.environmentSetup, textures);
  if (desc.fog) {
    scene.fog = desc.fog.type === 'exp2'
      ? new T.FogExp2(desc.fog.color, desc.fog.density)
      : new T.Fog(desc.fog.color, desc.fog.near, desc.fog.far);
  }
  for (const l of desc.lights ?? []) {
    const light = lightOf(T, l);
    light.castShadow = l.castShadow ?? false;
    if (l.map) light.map = textures.get(l.map);
    if (l.shadow) {
      const { mapSize, camera, ...settings } = l.shadow;
      Object.assign(light.shadow, settings);
      if (mapSize) light.shadow.mapSize.fromArray(mapSize);
      Object.assign(light.shadow.camera, camera);
      light.shadow.camera.updateProjectionMatrix();
    }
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
    else obj = new T.Mesh(geometryOf(T, o.geometry), materialOf(T, o.material, textures));
    obj.castShadow = o.castShadow ?? false;
    obj.receiveShadow = o.receiveShadow ?? false;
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
  if (desc.shadowMap) Object.assign(renderer.shadowMap, desc.shadowMap);
  if (desc.clear) renderer.setClearColor(new T.Color(desc.clear.color), desc.clear.alpha);
  if (desc.toneMapping != null) renderer.toneMapping = desc.toneMapping;
  if (desc.exposure != null) renderer.toneMappingExposure = desc.exposure;
  const { textures, dispose } = await texturesOf(T, desc, renderer);
  const scene = buildScene(T, desc, textures);
  const camera = cameraOf(T, desc.camera, w / h);
  renderer.render(scene, camera);           // synchronous submit; read back in the same task
  const pixels = readPixels(renderer.domElement, w, h);
  dispose?.();
  for (const t of textures.values()) t.dispose();
  renderer.dispose();
  renderer.domElement.remove();
  return { width: w, height: h, pixels, adapterInfo };
};
window.goldenReady = true;
