# Ravia.Three — three.js API Coverage Matrix

| | |
|---|---|
| **Baseline** | three.js **r186** (`tools/three-reference`, `three@0.186.0`) |
| **Updated** | 2026-12-13 (`F1b-2`, branch `lane/f-m10a-b2`) |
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
| `MeshBasicMaterial`, `MeshNormalMaterial` | same | Partial | Rendered natively since `F1b-1` (colour/opacity, vertex colours, sides, transparency, wireframe, flat shading; r186 goldens). Maps are Planned (`M10b`) |
| `MeshDepthMaterial` | same | Partial | `DepthPacking.Basic` renders and matches r186 **`WebGLRenderer`** (`vec4(vec3(1 − fragCoordZ), opacity)`, unencoded; golden `materials_depth` rendered by `WebGLRenderer`, plan Q3). Golden thresholds ΔE100 2 / 0.4 % failing pixels (measured noise). Other packings (`RGBA`/`RGB`/`RG`) are skipped with one debug log; `map`/`alphaMap`/displacement Planned |
| Lambert / Phong / Standard / Physical / Toon / Matcap | — | Planned `M10b` | Tier 1 (Physical subset) |
| Node materials / TSL | — | Planned `M10f` | |

## Renderer and components

| three.js / R3F | Ravia | Status | Note |
|---|---|---|---|
| `WebGPURenderer.render(scene, camera)` | `Render(Object3D, Camera)` | Implemented | `F1b-1`: r186 order (scene/camera `updateMatrixWorld`, camera switched to `WebGPU` coordinates), `_projectObject` rules (visible prunes, layers gate the object, `Group` render order), one packed flush to native `ravia_three`, which culls (bounding sphere), sorts (`painterSortStable`/`reversePainterSortStable` on clip-space z), draws into `Rgba16Float` (4× MSAA with `antialias`) and runs the r186 output pass (sRGB, `None`/`Linear` tone mapping). 25 r186 `WebGPURenderer` goldens match (ΔE ≤ 2, 0 failing pixels), plus `materials_depth` from r186 `WebGLRenderer` (ΔE ≤ 2, ≤ 0.4 % failing pixels, silhouettes only). Render twice in a frame: the last call wins. Only `Mesh` renders (`Line`/`Points`/`Sprite` later); a single material ignores geometry groups like r186 |
| Geometry uploads | — | Partial | Whole attributes re-sent when `BufferAttribute.Version` or the attribute changes (`position`, `normal`, `color`, index; interleaved/integer attributes converted). `updateRanges` partial uploads Planned `M10e`; `uv` uploaded with textures (`M10b`) |
| `WebGPURenderer` constructor parameters | `WebGPURendererParameters` | Partial | `Antialias`, `Alpha` (default `true`), `Samples` (any value > 0 → 4×), `Depth`, `MaxTargetBytes` (per-renderer scene-target cap in bytes, `null` = process budget only; `F1b-2`). Other options Planned |
| `setAnimationLoop` | `SetAnimationLoop(Action<double>?)`, `SetAnimationLoop<TState>(TState, Action<TState,double>?)` | Deviates | Runs from the mounted `<ThreeView>`'s demand-driven frame loop (ticks only while a loop is set and the view is mounted; 0 % idle), not an endless rAF. A throwing loop is cleared (`Info.Render.LoopFaulted`) |
| `setPixelRatio`/`getPixelRatio`, `setSize`/`getSize`/`getDrawingBufferSize` | same | Implemented | `<ThreeView AutoSize>` sets the layout size and `min(host dpi, Dpr ?? (iOS/Android ? 1.5 : 2))`. `updateStyle` is ignored (no DOM). The effective ratio can be lower than the requested one under the F3 budget (`Info.Render.PixelRatio`, row below) |
| Scene-target budget (F3) | `WebGPURenderer.MaxTargetBytes` (static), `WebGPURendererParameters.MaxTargetBytes`, `Info.Render.{SampleCount, PixelRatio, TargetBytes, Degraded, OverBudget}` | Deviates | Ravia addition (`F1b-2`, plan B11; no r186 equivalent). One process-wide budget (80 MiB on iOS/Android, 256 MiB elsewhere) shared first come, first served by every renderer, plus an optional per-renderer cap. Cost = `w×h×(samples×12 + (samples > 1 ? 8 : 0))` on the size bucketed up to 64 px. Each (re)allocation walks a ladder: 4× → 1× → pixel ratio × 0.75 steps down to half the requested ratio → that floor allocated anyway with `OverBudget` (the scene is never omitted); an allocation failure steps one rung down. Nobody is evicted; a renderer releases its reservation when its targets shrink, the device changes or it is disposed. A degraded or over-budget renderer re-runs its ladder at its next render once another reservation was released and a better rung fits (e.g. a route switch whose old view frees its targets a frame late), so quality recovers without a resize. Targets grow when the used size leaves the bucket and shrink only after 30 consecutive rendered frames in a smaller bucket; old targets are dropped before new ones are allocated (peak ≤ max(old, new)). API change against `F1b-1` (unreleased): the instance `WebGPURenderer.MaxTargetBytes` became the static process-wide property; the per-renderer cap is set only through `WebGPURendererParameters.MaxTargetBytes` (must be positive; `null` = no per-renderer cap). Native exports `ravia_three_set_target_budget` and `ravia_three_renderer_set_max_target_bytes`. Rust `tests_targets.rs`, C# `TargetBudgetTests` |
| `setClearColor`/`getClearColor`/`setClearAlpha`/`getClearAlpha`, `scene.background` (Color) | same | Implemented | r186 defaults (`(0,0,0)`, alpha 0 when `alpha`); a `Color` background forces alpha 1 and a clear. Texture/cube backgrounds Planned `M10b` |
| `toneMapping`, `toneMappingExposure`, `outputColorSpace`, `sortObjects`, `autoClear` | same | Partial | Tone mappings other than `None`/`Linear` render as `None` (counted once in `Info.Render.Errors`), Planned `M10b`. `autoClearColor/Depth/Stencil` not ported |
| `info` | `Info` (`RendererInfo`) | Partial | `Calls`, `Frame`, `AutoReset`, `Render.{Calls, FrameCalls, DrawCalls, Triangles, Lines}`, `Memory.{Geometries, Materials}`; Ravia additions `Render.{Culled, Errors, SampleCount, PixelRatio, TargetBytes, Degraded, OverBudget, LoopFaulted}`. Reset at the start of each `<ThreeView>` frame. No compute/points/timestamps/texture memory |
| `geometry.dispose()`, `material.dispose()` | same | Deviates | Queue a release applied at the next `Render` of every renderer that used them; rendering again re-uploads (r186). Ravia addition (`F1b-2`): a geometry/material collected **without** `Dispose()` is reclaimed too (r186 leaks it). The renderer holds it weakly and every `Render` checks a bounded round-robin share of its live slots (≥ 32, one full pass per 120 renders, allocation-free, no finalizers — chosen instead of the plan's finalizable token), so within ≤ 120 renders the native buffers are freed, `Info.Memory` drops and the id is recycled (`ResourceLifetimeTests`) |
| `renderer.dispose()`, `init()` | `Dispose()`, `Init()`/`InitAsync()` | Deviates | `Dispose()` releases the C# handle; a view showing it keeps its last frame until it unmounts. `Init` is a completed no-op |
| `WebGLRenderer` | `WebGLRenderer` (`[Obsolete]`) | Deviates | Subclass of `WebGPURenderer` kept for porting; output and parameter defaults follow r186 `WebGPURenderer` (`Alpha` defaults to `true`, unlike r186 `WebGLRenderer`'s `false`) |
| `renderer.domElement` | `<ThreeView Renderer Camera AutoAspect AutoSize FrameLoop Dpr Class>` | Deviates | C# component hosting a `<GpuViewport>` (1×, no depth, premultiplied) with the renderer as native producer. `FrameLoop.Demand` (default): ticks every frame only while an animation loop is set; otherwise it draws only after a `renderer.Render` call outside a loop, `Invalidate()`, a size/pixel-ratio change, a device change or a (re-)attach — the last three (and `Invalidate`) re-render the renderer's last `(scene, camera)` so the slot is never blank — and records no producer work otherwise (0 % idle). `Always` ticks every frame while mounted; `Never` never ticks or runs the loop. A remounted view retries attaching for up to 10 frames while the previous view still holds the renderer (`ThreeViewTests`, `ResourceLifetimeTests`) |
| Device loss / resync | — | Implemented | Ravia addition. Native GPU state is dropped on a device change; C# resets every uploaded version when `resync_epoch` changes, and `<ThreeView>` re-renders the last `(scene, camera)` so the frame comes back with the same pixels (`ResourceLifetimeTests`, `F1b-2`). Two native exports beyond the plan's ABI: `ravia_three_renderer_query_info` (resident counts, target state and resync epoch between submits) and `ravia_three_renderer_reset_gpu_state` (called on device loss; also the test hook) |
| three.js examples (stress) | M10 sample routes `CreatingAScene`, `StressThousandMeshes` | Implemented | `StressThousandMeshes` (`F1b-2`): 1,000 `MeshNormalMaterial` boxes sharing one geometry and material, with a live `Info` overlay (draw calls, culled, samples, pixel ratio, target MiB, ladder state); steady-state frames including overlay refreshes allocate 0 B (`StressThousandMeshesTests`). iOS/Android heads mount the route switcher |
| `compile`/`compileAsync`, render targets, `readRenderTargetPixels`, `setViewport`/`setScissor`, XR | — | Planned `M10f` and later | |
| `<Canvas>`, `<mesh>`, `useFrame` (R3F) | `<ThreeCanvas>`, elements, `UseFrame` | Planned `F1c` | |
| Loaders (`GLTFLoader`, `KTX2Loader`, `TextureLoader`) | same | Planned `M10b`/`M10c` | |
