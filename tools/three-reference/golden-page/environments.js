// Dev-only F2d sources, loaded only when selected by a schema-3 scene.
import { EquirectangularReflectionMapping, PMREMGenerator } from 'three/webgpu';
import { HDRLoader } from 'three/addons/loaders/HDRLoader.js';
import { HDRCubeTextureLoader } from 'three/addons/loaders/HDRCubeTextureLoader.js';
import { RoomEnvironment } from 'three/addons/environments/RoomEnvironment.js';

export async function environmentsOf(renderer, settings, used, textures) {
  const disposable = [];
  if (settings.sky) used.add(settings.sky);
  if (settings.lighting) used.add(settings.lighting);
  const base = '/goldens/textures/';
  if (used.has('#studio')) {
    const panorama = await new HDRLoader().loadAsync(base + 'studio.hdr');
    panorama.mapping = EquirectangularReflectionMapping;
    textures.set('#studio', panorama);
  }
  if (used.has('#cube') || used.has('#filtered')) {
    const urls = ['px', 'nx', 'py', 'ny', 'pz', 'nz'].map(face => base + face + '.hdr');
    textures.set('#cube', await new HDRCubeTextureLoader().loadAsync(urls));
  }
  if (used.has('#filtered') || used.has('#room')) {
    const generator = new PMREMGenerator(renderer);
    disposable.push(generator);
    if (used.has('#filtered')) {
      const target = generator.fromCubemap(textures.get('#cube'));
      disposable.push(target);
      textures.set('#filtered', target.texture);
    }
    if (used.has('#room')) {
      const room = new RoomEnvironment();
      const target = generator.fromScene(room, settings.sigma);
      disposable.push(room, target);
      textures.set('#room', target.texture);
    }
  }
  return () => {
    textures.delete('#filtered');
    textures.delete('#room');
    for (const resource of disposable.reverse()) resource.dispose();
  };
}

export function assignEnvironment(scene, settings, textures) {
  if (settings.sky) scene.background = textures.get(settings.sky);
  if (settings.lighting) scene.environment = textures.get(settings.lighting);
  scene.backgroundIntensity = settings.backgroundIntensity ?? 1;
  scene.backgroundBlurriness = settings.backgroundBlurriness ?? 0;
  scene.environmentIntensity = settings.environmentIntensity ?? 1;
  if (settings.backgroundRotation) scene.backgroundRotation.fromArray(settings.backgroundRotation);
  if (settings.environmentRotation) scene.environmentRotation.fromArray(settings.environmentRotation);
}
