# Third-party notices — Ravia.Three

`Ravia.Three` contains C# ports of parts of [three.js](https://github.com/mrdoob/three.js) **r186**
(npm `three@0.186.0`), used under the MIT License reproduced below. Ported files carry a header naming
their three.js source file.

Ported areas:

- `src/constants.js` → `Constants.cs` (enums with the three.js numeric values)
- `src/math/` (MathUtils, Vector2/3/4, Matrix3/4, Quaternion, Euler, Color, ColorManagement, Box3, Sphere, Ray,
  Plane, Frustum, Triangle, Spherical) → `Math/`
- `src/core/` (Object3D, Layers, BufferAttribute, InterleavedBuffer, InterleavedBufferAttribute, BufferGeometry,
  Clock, Timer) → `Core/`
- `src/objects/Group.js`, `Mesh.js` → `Objects/`; `src/scenes/Scene.js` → `Scenes/`
- `src/cameras/` (Camera, PerspectiveCamera, OrthographicCamera) → `Cameras/`
- `src/geometries/` (Box, Plane, Sphere, Cylinder, Cone, Circle, Ring, Torus, TorusKnot, Capsule, Polyhedron,
  Icosahedron, Octahedron, Tetrahedron, Dodecahedron) → `Geometries/`
- `src/materials/` (Material, MeshBasicMaterial, MeshNormalMaterial, MeshDepthMaterial) → `Materials/`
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
