# Third-party notices — Ravia.Three

`Ravia.Three` and its native renderer (`ravia_three`, packed in `Ravia.Native.Three.<rid>`) contain ports of parts of [three.js](https://github.com/mrdoob/three.js) **r186**
(npm `three@0.186.0`), used under the MIT License reproduced below. Ported files carry a header naming
their three.js source file.

The r186 ports also include environment lighting and dynamic texture APIs from
`src/textures/`, `src/loaders/CubeTextureLoader.js`, `examples/jsm/loaders/HDRLoader.js` and
`examples/jsm/environments/RoomEnvironment.js`. The native lighting shaders and six-view capture
adapt `src/renderers/common/extras/PMREMGenerator.js`, `src/nodes/pmrem/`,
`src/nodes/lighting/EnvironmentNode.js` and the r186 physical and basic lighting models.
The reference HDR panorama and cube faces are deterministic project-generated fixtures.

The development-only camera traces in `Fixtures/Interaction/controls.json` are generated
with three.js r186 `OrbitControls` and `MapControls` under the same MIT license.
The sample uses project-generated cube geometry.

Ported areas:

- `src/constants.js` → `Constants.cs` (enums with the three.js numeric values)
- `src/math/` (MathUtils, Vector2/3/4, Matrix3/4, Quaternion, Euler, Color, ColorManagement, Box3, Sphere, Ray,
  Plane, Frustum, Triangle, Spherical) → `Math/`
- `src/core/` (Object3D, Layers, BufferAttribute, InterleavedBuffer, InterleavedBufferAttribute, BufferGeometry,
  Clock, Timer) → `Core/`
- `src/objects/Group.js`, `Mesh.js` → `Objects/`; `src/scenes/` (Scene, Fog, FogExp2) → `Scenes/`
- `src/lights/` (Light, AmbientLight, HemisphereLight, DirectionalLight, PointLight, SpotLight) → `Lights/`, and their
  record packing (`src/renderers/common/Lighting.js`, `src/nodes/lighting/*LightNode.js`) →
  `Renderers/WebGPURenderer.Projection.cs` and `native/ravia_three/src/lights.rs`
- `src/cameras/` (Camera, PerspectiveCamera, OrthographicCamera) → `Cameras/`
- `src/geometries/` (Box, Plane, Sphere, Cylinder, Cone, Circle, Ring, Torus, TorusKnot, Capsule, Polyhedron,
  Icosahedron, Octahedron, Tetrahedron, Dodecahedron) → `Geometries/`
- `src/materials/` (Material, MeshBasicMaterial, MeshNormalMaterial, MeshDepthMaterial, MeshLambertMaterial,
  MeshPhongMaterial, MeshStandardMaterial, MeshPhysicalMaterial, MeshToonMaterial, MeshMatcapMaterial) → `Materials/`,
  and their parameters → `Renderers/MaterialRecordBuilder.cs`
- `src/renderers/common/` (Renderer, Info, RenderList painter sorts, Geometries wireframe index, Background, CanvasTarget
  sizing) → `Renderers/` (C#) and `native/ravia_three/src/{renderer,scene,resources}.rs` (Rust, shipped in
  `Ravia.Native.Three.<rid>`)
- `src/renderers/webgpu/utils/WebGPUPipelineUtils.js` (blend, cull mode, front face) → `native/ravia_three/src/pipelines.rs`
- `src/nodes/display/` (RenderOutputNode, ColorSpaceFunctions, ToneMappingFunctions) and `src/materials/nodes/`
  (MeshBasicNodeMaterial, MeshNormalNodeMaterial, NodeMaterial), `src/nodes/accessors/Normal.js`,
  `src/nodes/utils/Packing.js`, and `src/renderers/shaders/ShaderLib/depth.glsl.js` (WebGL `MeshDepthMaterial` output,
  `DepthPacking.Basic`) → WGSL in `native/ravia_three/src/shaders/` (shipped in `Ravia.Native.Three.<rid>`)
- `src/nodes/functions/` (BSDF/*, PhongLightingModel, PhysicalLightingModel, ToonLightingModel), `src/nodes/lighting/`
  (LightUtils, HemisphereLightNode, SpotLightNode), `src/nodes/fog/Fog.js`, `src/materials/nodes/` (MeshLambert/Phong/
  Standard/Physical/Toon/Matcap NodeMaterial) and all of `src/nodes/display/ToneMappingFunctions.js` → `lights.wgsl`,
  `phong.wgsl`, `physical.wgsl`, `common.wgsl` (fog) and `output.wgsl` in `native/ravia_three/src/shaders/`
- `src/nodes/functions/BSDF/DFGLUT.js` (the 16 × 16 DFG lookup table data) → `native/ravia_three/src/dfg_lut.rs`
- Golden page and reference scripts (`tools/three-reference/`, repository only)
- Unit tests from `test/unit/src/{math,core,geometries}/` and `test/unit/utils/` → `tests/Ravia.Three.Tests/`
  (repository only, not packed)

F2b (textures) — C# CPU API:

- `src/textures/Texture.js`, `src/textures/TextureSource.js` (r186's renamed `Source.js`), `src/textures/DataTexture.js`
  → `Textures/Texture.cs`, `Texture.Transform.cs`, `Source.cs`, `DataTexture.cs`
- `src/constants.js` (mapping, wrapping, filter, type, format, normal-map-type constants) → `ThreeConstants` and
  `NormalMapType` in `Constants.cs`
- The map properties and map scalars of `src/materials/` (MeshBasic/Lambert/Phong/Toon/Matcap/Standard/Physical/
  Depth/Normal Material: declarations, defaults and `copy`) → `Materials/`

F2b (textures) — native renderer (shipped in `Ravia.Native.Three.<rid>`):

- `src/renderers/webgpu/utils/WebGPUTextureUtils.js` (sampler mapping, anisotropy rule),
  `src/renderers/common/Textures.js` (mip level count) and `src/renderers/webgpu/utils/WebGPUTexturePassUtils.js`
  (mipmap blit) → `native/ravia_three/src/{textures,mipmaps}.rs`
- `src/materials/nodes/NodeMaterial.js` (displacement), `src/nodes/core/MaterialNode.js` (map channels),
  `src/nodes/accessors/{TextureNode,TangentUtils,AccessorsUtils,Tangent,Bitangent,Normal}.js`,
  `src/nodes/display/{NormalMapNode,BumpMapNode,FrontFacingNode}.js`, `src/nodes/utils/MatcapUV.js`,
  `src/nodes/lighting/{BasicLightMapNode,AONode,IrradianceNode}.js`, `src/nodes/functions/{BasicLightingModel,PhongLightingModel,
  PhysicalLightingModel,ToonLightingModel}.js` and `src/materials/nodes/MeshMatcapNodeMaterial.js` → `maps.wgsl`,
  `basic.wgsl`, `lights.wgsl`, `phong.wgsl`, `physical.wgsl` and the generated map functions of
  `native/ravia_three/src/map_shader.rs`

F2b (textures) — C# renderer flow and loaders:

- `src/loaders/{Loader,TextureLoader,ImageLoader}.js` → `Loaders/Loader.cs`, `Loaders/TextureLoader.cs`
- `src/renderers/common/Textures.js` (`updateTexture`, `needsMipmaps`, `getMipLevels`) and
  `src/renderers/common/Sampler.js` → `Renderers/ResourceTracker.Textures.cs`, `Renderers/TextureBudget.cs`
- `src/nodes/accessors/MaterialProperties.js` / `src/materials/nodes/NodeMaterial.js` (which maps a material samples)
  and `src/nodes/accessors/TextureNode.js` (`updateMatrix` → the UV matrix) → `Renderers/MaterialMapsBuilder.cs`

F2c (shadows and projector textures):

- `src/lights/{LightShadow,DirectionalLightShadow,SpotLightShadow,PointLightShadow}.js` and
  `src/nodes/lighting/PointShadowNode.js` → `Lights/LightShadow.cs` and `Renderers/WebGPURenderer.Shadows.cs`
- `src/nodes/lighting/{ShadowBaseNode,ShadowNode,PointShadowNode,SpotLightNode}.js`,
  `src/nodes/lighting/ShadowFilterNode.js`, `src/nodes/utils/PostProcessingUtils.js`,
  `src/materials/nodes/NodeMaterial.js` and `src/renderers/common/Renderer.js` →
  `native/ravia_three/src/shadow_pass.rs` and `shaders/{shadows,caster,variance}.wgsl`
- `examples/webgl_shadowmap.html` and `examples/webgl_lights_spotlight.html` →
  `samples/Ravia.Samples.M10.Shared/ShadowScene.cs` and the generated-geometry reference scenes

---

The MIT License

Copyright © 2010-2026 three.js authors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.

---

## React Three Fiber

`samples/Ravia.Samples.M10.Shared/R3fBasic.ravia(.cs)` and `SpinningBox.ravia` (repository only, not packed) port the
"basic" example of [React Three Fiber](https://github.com/pmndrs/react-three-fiber). The declarative element names in
`Ravia.Three.Components` follow R3F's naming of three.js classes; no R3F source code is included in the package.

The MIT License

Copyright (c) Poimandres

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.


## glTF document validation

The opt-in Three native library uses [serde and serde_core 1.0.229](https://github.com/serde-rs/serde), [serde_json 1.0.157](https://github.com/serde-rs/json) and [itoa 1.0.19](https://github.com/dtolnay/itoa) under Apache-2.0 (also offered under MIT). The following MIT notices cover [memchr 2.8.3](https://github.com/BurntSushi/memchr) and [zmij 1.0.23](https://github.com/dtolnay/zmij).

### memchr-2.8.3

```text
The MIT License (MIT)

Copyright (c) 2015 Andrew Gallant

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.
```

### zmij-1.0.23

```text
Permission is hereby granted, free of charge, to any
person obtaining a copy of this software and associated
documentation files (the "Software"), to deal in the
Software without restriction, including without
limitation the rights to use, copy, modify, merge,
publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software
is furnished to do so, subject to the following
conditions:

The above copyright notice and this permission notice
shall be included in all copies or substantial portions
of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF
ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED
TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A
PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT
SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY
CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION
OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR
IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER
DEALINGS IN THE SOFTWARE.
```
