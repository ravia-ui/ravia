import * as THREE from 'three';
// The gallery page (route 34) as three.js r186 draws it: the page's camera, lights, tone mapping, transparent background
// and place of each model, from views.json. GalleryTests draws the page's own scene. With `derivedTangents` in views.json (SciFiHelmet) the caller has hidden the tangents of the file.
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { KTX2Loader } from 'three/addons/loaders/KTX2Loader.js';
import { MeshoptDecoder } from 'three/addons/libs/meshopt_decoder.module.js';

export async function renderModel(base64, view, { size, ambient, sun, camera: lens, toneMapping }) {
  const adapter = await navigator.gpu?.requestAdapter();
  if (!adapter || adapter.info?.isFallbackAdapter) throw new Error('Hardware WebGPU required');
  const renderer = new THREE.WebGPURenderer({ antialias: true });
  renderer.setSize(size, size);
  renderer.setPixelRatio(1);
  renderer.setClearColor(0, 0);
  renderer.toneMapping = THREE[`${toneMapping}ToneMapping`];
  if (renderer.toneMapping === undefined) throw new Error(`Unknown tone mapping ${toneMapping}`);
  document.body.appendChild(renderer.domElement);
  const ktx2 = new KTX2Loader().setTranscoderPath('/node_modules/three/examples/jsm/libs/basis/');
  try {
    await renderer.init();
    if (!renderer.backend.isWebGPUBackend) throw new Error('WebGPU backend required');
    const data = Uint8Array.from(atob(base64), c => c.charCodeAt(0));
    const model = await new GLTFLoader().setMeshoptDecoder(MeshoptDecoder).setKTX2Loader(ktx2.detectSupport(renderer)).parseAsync(data.buffer, '');
    const formats = new Set();
    let triangles = 0;
    let opaque = 0;
    let tangents = false;
    model.scene.traverse(obj => {
      if (!obj.isMesh) return;
      triangles += (obj.geometry.index ?? obj.geometry.attributes.position).count / 3;
      tangents ||= obj.geometry.hasAttribute('tangent');
      for (const value of Object.values(obj.material)) if (value?.isTexture) formats.add(value.format);
      // Ravia does not draw transmission yet (M10f), so the reference leaves it out too.
      if (obj.material.transmission > 0) {
        obj.material.transmission = 0;
        opaque++;
      }
    });
    const scene = new THREE.Scene();
    const light = new THREE.DirectionalLight(0xffffff, sun.intensity);
    light.position.fromArray(sun.position);
    const place = new THREE.Group();
    place.position.fromArray(view.position);
    place.rotation.fromArray(view.rotation);
    place.scale.setScalar(view.scale);
    place.add(model.scene);
    scene.add(new THREE.AmbientLight(0xffffff, ambient), light, place);
    const { fov, near, far, position, target } = lens;
    const camera = new THREE.PerspectiveCamera(fov, 1, near, far);
    camera.position.fromArray(position);
    camera.lookAt(...target);
    renderer.render(scene, camera);
    const canvas = document.createElement('canvas');
    canvas.width = canvas.height = size;
    const ctx = canvas.getContext('2d', { colorSpace: 'srgb' });
    ctx.drawImage(renderer.domElement, 0, 0);
    const pixels = ctx.getImageData(0, 0, size, size).data;
    let raw = '';
    for (let i = 0; i < pixels.length; i += 32768) raw += String.fromCharCode(...pixels.subarray(i, i + 32768));
    return { pixels: btoa(raw), revision: THREE.REVISION, vendor: adapter.info?.vendor, triangles, formats: [...formats], transmissionOff: opaque, tangentsUsed: tangents };
  } finally {
    ktx2.dispose();
    renderer.dispose();
    renderer.domElement.remove();
  }
}
