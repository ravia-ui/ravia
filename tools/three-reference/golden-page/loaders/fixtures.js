import { PropertyBinding } from 'three';
// Independent r186 parser. Inputs are supplied by the dev-only local harness.
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { MeshoptDecoder } from 'three/addons/libs/meshopt_decoder.module.js';

export function loadFixture(base64) {
  const data = Uint8Array.from(atob(base64), c => c.charCodeAt(0));
  return new GLTFLoader().setMeshoptDecoder(MeshoptDecoder).parseAsync(data.buffer, '');
}

export async function inspectFixtures(inputs) {
  const result = {};
  for (const [file, bytes] of Object.entries(inputs)) {
    const model = await loadFixture(bytes);
    const meshes = [], nodes = [], seen = new Set();
    model.scene.updateMatrixWorld(true);
    model.scene.traverse(obj => {
      const ids = model.parser.associations.get(obj);
      if (ids?.nodes !== undefined) nodes.push({
        id: ids.nodes, parent: model.parser.associations.get(obj.parent)?.nodes ?? -1,
        local: obj.matrix.toArray()
      });
      if (!obj.isMesh) return;
      const g = obj.geometry, pos = g.getAttribute('position');
      const vertices = [], faces = [];
      if (file !== 'Fox.glb') {
        for (let i = 0; i < pos.count; i++) vertices.push([pos.getX(i), pos.getY(i), pos.getZ(i)]);
        for (let i = 0; i < (g.index?.count ?? pos.count); i++) faces.push(g.index?.getX(i) ?? i);
      }
      const uv = g.getAttribute('uv');
      const samples = [0, Math.floor(pos.count / 2), pos.count - 1].map(i => ({
        index: i, point: [pos.getX(i), pos.getY(i), pos.getZ(i)],
        uv: uv && [uv.getX(i), uv.getY(i)]
      }));
      meshes.push({ vertexCount: pos.count, indexCount: g.index?.count ?? 0, samples,
        materialIndex: model.parser.associations.get(obj.material)?.materials,
        offset: obj.material.map?.offset.toArray(), repeat: obj.material.map?.repeat.toArray(),
        rotation: obj.material.map?.rotation, mesh: ids?.meshes, primitive: ids?.primitives, vertices, faces,
        joints: obj.skeleton?.bones.map(b => model.parser.associations.get(b)?.nodes) ?? [],
        material: obj.material.type, side: obj.material.side, alphaTest: obj.material.alphaTest,
        map: obj.material.map?.colorSpace, channel: obj.material.map?.channel });
      seen.add(g);
      seen.add(obj.material);
      for (const v of Object.values(obj.material)) if (v?.isTexture) seen.add(v);
    });
    result[file] = { nodes, meshes, cameras: model.cameras.map(c => c.type),
      clips: model.animations.map(clip => ({ name: clip.name, channels: clip.tracks.length,
        tracks: clip.tracks.map(track => ({
          node: model.parser.associations.get(PropertyBinding.findNode(model.scene,
            PropertyBinding.parseTrackName(track.name).nodeName)).nodes,
          path: track.name.split('.').at(-1), keys: track.times.length,
          first: track.times[0], last: track.times.at(-1), value: track.values[0]
        })) })) };
    for (const resource of seen) resource.dispose();
  }
  return result;
}
