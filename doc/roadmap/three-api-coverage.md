# Ravia.Three — three.js API Coverage Matrix

| | |
|---|---|
| **Baseline** | three.js **r186** (`tools/three-reference`, `three@0.186.0`) |
| **Updated** | 2026-12-13 (`F1a`, branch `lane/f-m10a`) |
| **Parents** | [architecture](ravia-three-3d-roadmap.md) §3 (API contract), §6 (milestones) · [`m10.md`](milestones/m10.md) |

Every public symbol keeps its three.js name in PascalCase, with the same argument order and defaults. Tiers come from architecture §3: **Tier 1** must ship in `M10`, **Tier 2** follows within `M10`, **Tier 3** is opportunistic.

**Status values:** **Implemented** (full r186 behaviour, ported tests pass) · **Partial** (named members missing, listed in the note) · **Deviates** (implemented with a documented C# difference) · **Planned `Mxx`/`F1x`** · **Not planned**.

## Rules that apply to every row

These deviations hold everywhere and are not repeated per row:

- **Value types:** math types are mutable `struct`s. In-place methods return `ref this` for chaining. three.js "target" parameters are `ref T`. `clone()` is a copy, and `equals()` is `IEquatable<T>`. `new T()` matches the three.js default (identity matrix, unit quaternion, white colour, empty box); `default(T)` is all zeros.
- **No JS plumbing:** `isX` flags (use `is T`), `toJSON`/`fromJSON`, `EventDispatcher` events, `setValues` (use object initializers) and the Euler/Quaternion `onChange` callbacks are not ported.
- **Results that may be missing:** methods that return "target or `null`" return `bool`, for example `Ray.IntersectBox(in Box3, ref Vector3)`.
- **Precision:** `float` (`MathF`) throughout. Reference fixtures match at 1e-5 to 1e-6, with one documented far-plane tolerance (`CameraFixtureTests`).
- **Enums:** three.js numeric constants keep their values. String constants (`EulerOrder`, `ColorSpace`) become enums.

## Math (Tier 1)

| three.js | Ravia | Status | Note |
|---|---|---|---|
| `Vector2` / `Vector3` / `Vector4` | same | Implemented | `Vector3.setFromCylindrical` is Planned (`Cylindrical` type not yet ported; `SetFromCylindricalCoords` exists). Implicit tuple conversions and explicit `System.Numerics` conversions |
| `Matrix3` / `Matrix4` | same | Deviates | `identity()` → `MakeIdentity()` (the static `Identity` property holds the name). Column-major `Elements` (`[InlineArray]`); `Set` takes row-major arguments. `makePerspective`/`makeOrthographic` take `CoordinateSystem` and `reversedDepth` |
| `Quaternion` | same | Deviates | `identity()` → `MakeIdentity()`. `SlerpFlat`/`MultiplyQuaternionsFlat` operate on spans |
| `Euler` | same | Implemented | Order is `EulerOrder` (XYZ = 0 … XZY = 5); `ToArray` stores it as a number |
| `Color` | same | Deviates | Accepts every r186 style string and all 148 CSS names, allocation-free (`Color c = "hotpink"`). `GetHexString(Span<char>)` allocates nothing; the `string` overload is setup-time. Working-colour-space defaults are overloads |
| `ColorManagement` | same | Partial | Two spaces only (sRGB, linear sRGB). No `define()` registry |
| `MathUtils` | same | Implemented | `GenerateUUID` returns a lowercase v4 UUID. `SeededRandom` is Mulberry32 like three.js |
| `Box3`, `Sphere`, `Ray`, `Plane`, `Frustum`, `Triangle`, `Spherical` | same | Implemented | Missing: `Plane.intersectLine` (`Line3`, Tier 2) and `Frustum.intersectsSprite` (`Sprite`, `M10b`+) |
| `Box2`, `Line3`, `Cylindrical`, `Matrix2`, `SphericalHarmonics3` | — | Planned `M10b`+ | Tier 2 |

## Core (Tier 1)

| three.js | Ravia | Status | Note |
|---|---|---|---|
| `Object3D` | same | Deviates | Managed class. `Position`/`Rotation`/`Quaternion`/`Scale` are `ref` properties: `obj.Position = (0, 0, 5)` works. Rotation and quaternion stay in sync on access, and the last write wins (`RotationSyncTests`). `Traverse<TState>` with a static lambda allocates nothing. `SetTag<T>`/`TryGetTag<T>` sit alongside `UserData`. Missing: `GetObjectByProperty`, `onBeforeRender`/`onAfterRender` (`F1b`), `raycast` (`M10d`), `animations` (`M10e`) |
| `Layers` | same | Implemented | `struct` with `uint Mask` |
| `BufferAttribute` (+ `Float32`/`Uint16`/`Uint32`) | same | Deviates | Typed attributes **wrap** the caller's array instead of copying it. `Int8`/`Uint8`/`Int16`/`Int32`/`Float16` attributes are Planned |
| `InterleavedBuffer` / `InterleavedBufferAttribute` | same | Partial | `float` data only |
| `BufferGeometry` | same | Partial | Morph attributes and indirect draws are Planned (`M10e`). `Dispose()` sets `IsDisposed`; GPU release comes in `F1b`. `ComputeVertexNormals` skips a trailing incomplete triangle (three.js writes NaN there) |
| `Clock` / `Timer` | same | Deviates | Seconds as `double`, on the `Stopwatch` timeline. `Timer` has no page-visibility handling |
| `Raycaster` | — | Planned `M10d` | |
| `EventDispatcher` | — | Not planned | C# events/callbacks replace it where needed |

## Scenes, objects and cameras (Tier 1)

| three.js | Ravia | Status | Note |
|---|---|---|---|
| `Scene` | same | Partial | `Background` is `Color?`. Texture backgrounds, `environment`, `fog` and `overrideMaterial` are Planned (`M10b`) |
| `Group` | same | Implemented | |
| `Mesh` | same | Partial | Single material. Material arrays, morph targets (`M10b`/`M10e`) and `raycast` (`M10d`) are Planned |
| `Camera`, `PerspectiveCamera`, `OrthographicCamera` | same | Implemented | Matches r186 in both `WebGL` and `WebGPU` coordinate systems (`CameraFixtureTests`). `ReversedDepth` is set by the renderer |
| `Line`, `Points`, `Sprite`, `InstancedMesh`, `SkinnedMesh`, `LOD` | — | Planned `M10b`–`M10e` | |
| `ArrayCamera`, `CubeCamera`, `StereoCamera` | — | Planned `M10f`+ | Tier 2/3 |

## Geometries (Tier 1)

| three.js | Ravia | Status | Note |
|---|---|---|---|
| `BoxGeometry`, `PlaneGeometry`, `SphereGeometry`, `CylinderGeometry`, `ConeGeometry`, `CircleGeometry`, `RingGeometry`, `TorusGeometry`, `TorusKnotGeometry`, `CapsuleGeometry` (r186 algorithm), `PolyhedronGeometry`, `IcosahedronGeometry`, `OctahedronGeometry`, `TetrahedronGeometry`, `DodecahedronGeometry` | same | Implemented | Index, groups, positions, normals and UVs match r186 for default and custom arguments (`GeometryFixtureTests`). `Parameters` is a `readonly record struct` |
| `LatheGeometry`, `ExtrudeGeometry`, `ShapeGeometry`, `TubeGeometry`, `EdgesGeometry`, `WireframeGeometry` | — | Planned `M10b`+ | Tier 2 |

## Materials

| three.js | Ravia | Status | Note |
|---|---|---|---|
| `Material` (base) | same | Deviates | Changing a property that affects the pipeline bumps `Version` automatically, so there is no manual `needsUpdate` |
| `MeshBasicMaterial`, `MeshNormalMaterial`, `MeshDepthMaterial` | same | Partial | CPU properties only; rendering comes in `F1b`. Maps are Planned (`M10b`) |
| Lambert / Phong / Standard / Physical / Toon / Matcap | — | Planned `M10b` | Tier 1 (Physical subset) |
| Node materials / TSL | — | Planned `M10f` | |

## Renderer and components

| three.js / R3F | Ravia | Status | Note |
|---|---|---|---|
| `WebGPURenderer` (HDR + MSAA + sRGB, culling, sorting, `info`) | `WebGPURenderer` | Planned `F1b` | Native `ravia_three` |
| `<Canvas>`, `<mesh>`, `useFrame` (R3F) | `<ThreeCanvas>`, elements, `UseFrame` | Planned `F1c` | |
| Loaders (`GLTFLoader`, `KTX2Loader`, `TextureLoader`) | same | Planned `M10b`/`M10c` | |
