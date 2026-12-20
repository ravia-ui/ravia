import * as THREE from 'three';
import { loadFixture } from './fixtures.js';

export async function renderImported(base64) {
  const adapter = await navigator.gpu?.requestAdapter();
  if (!adapter || adapter.info?.isFallbackAdapter) throw new Error('Hardware WebGPU required');
  const model = await loadFixture(base64);
  const scene = new THREE.Scene();
  scene.add(model.scene);
  const camera = new THREE.PerspectiveCamera(50, 1, 0.1, 2000);
  camera.position.z = 5;
  const renderer = new THREE.WebGPURenderer({ antialias: true });
  const size = 512;
  renderer.setSize(size, size);
  renderer.setPixelRatio(1);
  renderer.setClearColor(0, 1);
  document.body.appendChild(renderer.domElement);
  try {
    await renderer.init();
    if (!renderer.backend.isWebGPUBackend) throw new Error('WebGPU backend required');
    renderer.render(scene, camera);
    const canvas = document.createElement('canvas');
    canvas.width = canvas.height = size;
    const ctx = canvas.getContext('2d', { colorSpace: 'srgb' });
    ctx.drawImage(renderer.domElement, 0, 0);
    const data = ctx.getImageData(0, 0, size, size).data;
    let raw = '';
    for (let i = 0; i < data.length; i += 32768) raw += String.fromCharCode(...data.subarray(i, i + 32768));
    return { pixels: btoa(raw), size, revision: THREE.REVISION, vendor: adapter.info?.vendor };
  } finally {
    scene.traverse(obj => { if (obj.isMesh) { obj.geometry.dispose(); obj.material.dispose(); } });
    renderer.dispose();
    renderer.domElement.remove();
  }
}
