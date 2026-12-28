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

`Ravia.Three.Addons` ports handle layouts and motion formulas from `examples/jsm/controls/TransformControls.js`,
`DragControls.js`, `TrackballControls.js` and `PointerLockControls.js` (r186) under the same MIT license.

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

M10e (animation):

- `src/animation/` (AnimationAction, AnimationClip, AnimationMixer, AnimationObjectGroup, AnimationUtils, KeyframeTrack,
  PropertyBinding, PropertyMixer, `tracks/`) → `Animation/`, and the blending of `PropertyMixer.js` →
  `native/ravia_three/src/animation/blend.rs`
- `src/math/Interpolant.js` and `src/math/interpolants/` (Discrete, Linear, Cubic, QuaternionLinear), and the cubic spline
  interpolants of `examples/jsm/loaders/GLTFLoader.js` → `native/ravia_three/src/animation/interpolate.rs`
- The animation part of `examples/jsm/loaders/GLTFLoader.js` → `Loaders/GltfClips.cs` and `Loaders/GltfNames.cs` in `Ravia.Three.Addons`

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

## glTF scene decoding

The optional Three backend uses the following MIT-licensed components. For
packages offering multiple licenses, these notices use the MIT option.

### meshopt 0.7.0

[Rust bindings](https://github.com/gwihlidal/meshopt-rs/tree/67c589e166a41be6f7e1e41360ecd7cb02f0b9c9)
for the native meshoptimizer decoder and filters.

```text
MIT License

Copyright (c) 2018 Graham Wihlidal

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
```

### [meshoptimizer 1.3](https://github.com/zeux/meshoptimizer/tree/9e1f07b159d3cb777f1c67ed31fc11fd117986f4) bundled with meshopt

```text
Copyright (c) 2016-2026 Arseny Kapoulkine

Permission is hereby granted, free of charge, to any person
obtaining a copy of this software and associated documentation
files (the "Software"), to deal in the Software without
restriction, including without limitation the rights to use,
copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the
Software is furnished to do so, subject to the following
conditions:

The above copyright notice and this permission notice shall be
included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES
OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT
HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY,
WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR
OTHER DEALINGS IN THE SOFTWARE.
```

### float-cmp 0.10.0

```text
Copyright (c) 2014-2020 Optimal Computing (NZ) Ltd

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies
of the Software, and to permit persons to whom the Software is furnished to do
so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS
IN THE SOFTWARE.
```

### miniz_oxide 0.8.9 for PNG inflation

```text
MIT License

Copyright 2013-2014 RAD Game Tools and Valve Software
Copyright 2010-2014 Rich Geldreich and Tenacious Software LLC
Copyright (c) 2017 Frommi
Copyright (c) 2017-2024 oyvindln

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
```

### bitflags 2.13.2 and num-traits 0.2.19

```text
Copyright (c) 2014 The Rust Project Developers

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

### adler2 2.0.1, thiserror 2.0.21 and thiserror-impl 2.0.21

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

### simd-adler32 0.3.10

```text
MIT License

Copyright (c) [2021] [Marvin Countryman]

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
```

### Build tools cc 1.2.63 and find-msvc-tools 0.1.9

```text
Copyright (c) 2014 Alex Crichton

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

### Build tool shlex 2.0.1

```text
The MIT License (MIT)

Copyright (c) 2015 Nicholas Allegra (comex).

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

## Fox model

[Fox.glb](https://github.com/KhronosGroup/glTF-Sample-Assets/blob/5bad5aaa0bbb5d0f9cdc934e626f27d0df1e79b8/Models/Fox/glTF-Binary/Fox.glb) is distributed under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). The tests use the unmodified file. The M10 sample apps contain a changed copy, described below.

Model by [PixelMannen](https://opengameart.org/content/fox-and-shiba) and [@tomkranis](https://sketchfab.com/3d-models/low-poly-fox-by-pixelmannen-animated-371dea88d7e04a76af5763f2a36866bc) and [@AsoboStudio with @scurest](https://github.com/KhronosGroup/glTF-Sample-Models/pull/150#issuecomment-406300118).

The verified file is 162852 bytes with SHA-256 `d97044e701822bac5a62696459b27d7b375aada5de8574ed4362edbba94771f7` and Git blob `1ef5c0d05658caea339680fe581aa2c8302b3365`.

PixelMannen released the original model (2014) under [CC0](https://creativecommons.org/publicdomain/zero/1.0/).
The rig and animations by tomkranis (2014) and glTF conversion by AsoboStudio
and scurest (2017) use CC BY 4.0. The Fox entries in the test fixture
`expected.json` contain measurements and animation samples extracted using
three.js r186 from that model, with the same attribution and CC BY 4.0 license.

The M10 sample apps embed `samples/Ravia.Samples.M10.Shared/Models/fox.glb` (115,768 bytes, SHA-256 `f7f75800ba9e94c601c95555ed25c9ca0cf7dee595a817f6127c81354dd8b3e1`), made from the verified file. Changed: the geometry is compressed with `EXT_meshopt_compression`; the texture, skin and animations are unchanged. It has the same credits and licences. The app names them on the page that shows the model, and `fox.md` beside the file records how it was made. No NuGet package contains either file.

## SciFi Helmet sample model

`samples/Ravia.Samples.M10.Shared/Assets/SciFiHelmet-astc.glb` (9,240,988 bytes, SHA-256 `004342d7411b712a1c9a651c3be78619a6eb4bdd99646618ad69ef28f623baeb`) is derived from [SciFi Helmet](https://github.com/KhronosGroup/glTF-Sample-Assets/tree/6927e3f720516e33929f0361d564a2c075f4b3d2/Models/SciFiHelmet) in Khronos glTF-Sample-Assets, commit `6927e3f720516e33929f0361d564a2c075f4b3d2`. The model is dedicated to the public domain under [CC0 1.0 Universal](https://creativecommons.org/publicdomain/zero/1.0/legalcode). Its four textures were reduced to 1024² and re-encoded as ASTC 4×4 KTX2; the geometry is unchanged. The source hashes and the generator are in `SciFiHelmet-astc.md` next to it. The tests and the M10 sample apps use it. No NuGet package contains it.

## Flight Helmet sample model

`samples/Ravia.Samples.M10.Shared/Models/flight-helmet.glb` (6,252,732 bytes, SHA-256 `96616b615168a010376f8687435bd5542265aa188382d7fee9ca01ddef009bf0`) is derived from [Flight Helmet](https://github.com/KhronosGroup/glTF-Sample-Assets/tree/6927e3f720516e33929f0361d564a2c075f4b3d2/Models/FlightHelmet) in Khronos glTF-Sample-Assets, commit `6927e3f720516e33929f0361d564a2c075f4b3d2`. The model is dedicated to the public domain under [CC0 1.0 Universal](https://creativecommons.org/publicdomain/zero/1.0/legalcode). Its fifteen textures were reduced to 512² and re-encoded as Basis Universal UASTC KTX2, and its geometry is compressed with `EXT_meshopt_compression`. The source hashes and the generator command are in `flight-helmet.md` next to it. The tests and the M10 sample apps use it. No NuGet package contains it.

## Basis Universal transcoder and Zstandard decoder

The Three native library (`ravia_three`, feature `basisu`, on by default) links the unmodified Basis Universal transcoder of [BinomialLLC/basis_universal](https://github.com/BinomialLLC/basis_universal) tag `v2_50` (commit `9bebe16726b3a61c8c213eeee3b7cffb462ef34e`) under the Apache License 2.0, and the decode-only Zstandard amalgamation (`zstd/zstddeclib.c`) bundled with it under the BSD-3-Clause licence (Zstandard is dual BSD/GPL-2.0; the BSD licence is taken). The files are vendored in `native/ravia_three/third_party/basisu/` with their sizes and SHA-256 in `MANIFEST.md`; the Apache License 2.0 text is in `LICENSES/Apache-2.0.txt` there. The own wrapper (`ravia_basisu.cpp`, `ravia_zstd.c`, `ravia_basisu_alloc.h`) only sets configuration macros and routes the allocator. The tests (only; no sample, app or package embeds it) also use `helmet-etc1s.ktx2` (63,162 bytes), an ETC1S encoding made with the encoder of the same commit from the CC0-1.0 SciFiHelmet normal map; `MANIFEST.md` records its source and encoding.

The Basis Universal NOTICE file, reproduced as Apache-2.0 §4(d) requires:

```text
NOTICE

Basis Universal™ Supercompressed GPU Texture Compression Library

Copyright © 2016–2026 Binomial LLC. 
All rights reserved except as granted under the [Apache 2.0 license](https://github.com/BinomialLLC/basis_universal/blob/master/LICENSE).
"Basis Universal" is a trademark of Binomial LLC.

The documents in the Basis Universal wiki, and the Basis Universal library, example, and tool source code, fall under the Apache 2.0 license, unless otherwise explicitly indicated. 

Redistributions or derivative works must include a readable copy of the attribution notices from this NOTICE file (see Apache License 2.0 §4(d)).

If you modify the Basis Universal source code, specifications, or wiki documents and redistribute the files, you must cause any modified files to carry prominent notices stating that you changed the files (see Apache 2.0 §4(b)).

**This software, documentation and specifications are provided "as is", without warranty of any kind (see Apache 2.0 §§7–8).**
```

The Zstandard licence:

```text
BSD License

For Zstandard software

Copyright (c) 2016-present, Facebook, Inc. All rights reserved.

Redistribution and use in source and binary forms, with or without modification,
are permitted provided that the following conditions are met:

 * Redistributions of source code must retain the above copyright notice, this
   list of conditions and the following disclaimer.

 * Redistributions in binary form must reproduce the above copyright notice,
   this list of conditions and the following disclaimer in the documentation
   and/or other materials provided with the distribution.

 * Neither the name Facebook nor the names of its contributors may be used to
   endorse or promote products derived from this software without specific
   prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND
ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR
ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
(INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON
ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```
