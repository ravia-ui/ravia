# Third-party notices — Ravia.Three

`Ravia.Three` and its native renderer (`ravia_three`, packed in `Ravia.Native.Three.<rid>`) contain ports of parts of [three.js](https://github.com/mrdoob/three.js) **r186**
(npm `three@0.186.0`), used under the MIT License reproduced below. Ported files carry a header naming
their three.js source file.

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
