# Ravia.Three — three.js API Coverage Matrix

| | |
|---|---|
| **Baseline** | three.js **r186** (`tools/three-reference`, `three@0.186.0`) |
| **Updated** | 2026-12-13 (`F1c`, branch `lane/f-m10a-c`) |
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
| `Scene` | same | Partial | `Background` is `Color?`. `Fog` (`Fog`, `FogExp2`; `F2a`) implemented. Texture backgrounds, `environment` and `overrideMaterial` are Planned (`M10b`) |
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
| `MeshLambertMaterial`, `MeshPhongMaterial`, `MeshStandardMaterial`, `MeshPhysicalMaterial`, `MeshToonMaterial`, `MeshMatcapMaterial` | same | Partial | Rendered natively since `F2a` with the r186 lighting models (Lambert/Blinn-Phong/Physical incl. DFG multi-scattering, clearcoat, sheen, specular, ior; Toon without gradient map; Matcap without texture), emissive, flat shading, vertex colours, fog flag (r186 goldens, p99 ΔE ≤ 0.03). Parameters ride in the per-draw uniform (`MaterialRecord.params`, no new pipelines per value). Maps Planned `F2b`, `envMap`/environment `F2d`; `transmission`, `thickness`, `attenuation*`, `iridescence*`, `anisotropy*`, `dispersion` are stored only. `Material.ToneMapped = false` is not honoured yet (every material is tone-mapped with the whole image, A8) |
| `Fog`, `FogExp2` | same | Implemented | `F2a`: linear and exp2 in every fogged material (`material.fog`, default `true` as in r186; `MeshDepthMaterial` never fogged); fog colour is tone-mapped with the image |
| Node materials / TSL | — | Planned `M10f` | |

## Lights (`F2a`)

| three.js | Ravia | Status | Notes |
|---|---|---|---|
| `AmbientLight`, `HemisphereLight`, `DirectionalLight`, `PointLight`, `SpotLight` | same | Partial | r186 physical units and defaults; `DirectionalLight`/`SpotLight.Target` read as-is (update its matrix or add it to the scene, as in r186). Up to 128 non-ambient lights per scene (one uniform array, dynamic loops: light counts never change the pipeline key); ambient lights are summed; overflow and invalid lights count one error each in `Info.Render.Errors`. Shadows Planned `F2c`; `RectAreaLight`, `LightProbe`, `IESSpotLight` not planned for `M10b` |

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
| `toneMapping`, `toneMappingExposure`, `outputColorSpace`, `sortObjects`, `autoClear` | same | Partial | Every r186 tone mapping (`Linear`, `Reinhard`, `Cineon`, `ACESFilmic`, `AgX`, `Neutral`; `F2a`), applied to the whole HDR target as in r186; `Custom` renders as `None` (counted once in `Info.Render.Errors`). `autoClearColor/Depth/Stencil` not ported |
| `info` | `Info` (`RendererInfo`) | Partial | `Calls`, `Frame`, `AutoReset`, `Render.{Calls, FrameCalls, DrawCalls, Triangles, Lines}`, `Memory.{Geometries, Materials}`; Ravia additions `Render.{Culled, Errors, SampleCount, PixelRatio, TargetBytes, Degraded, OverBudget, LoopFaulted}`. Reset at the start of each `<ThreeView>` frame. No compute/points/timestamps/texture memory |
| `geometry.dispose()`, `material.dispose()` | same | Deviates | Queue a release applied at the next `Render` of every renderer that used them; rendering again re-uploads (r186). Ravia addition (`F1b-2`): a geometry/material collected **without** `Dispose()` is reclaimed too (r186 leaks it). The renderer holds it weakly and every `Render` checks a bounded round-robin share of its live slots (≥ 32, one full pass per 120 renders, allocation-free, no finalizers — chosen instead of the plan's finalizable token), so within ≤ 120 renders the native buffers are freed, `Info.Memory` drops and the id is recycled (`ResourceLifetimeTests`) |
| `renderer.dispose()`, `init()` | `Dispose()`, `Init()`/`InitAsync()` | Deviates | `Dispose()` releases the C# handle; a view showing it keeps its last frame until it unmounts. `Init` is a completed no-op |
| `WebGLRenderer` | `WebGLRenderer` (`[Obsolete]`) | Deviates | Subclass of `WebGPURenderer` kept for porting; output and parameter defaults follow r186 `WebGPURenderer` (`Alpha` defaults to `true`, unlike r186 `WebGLRenderer`'s `false`) |
| `renderer.domElement` | `<ThreeView Renderer Camera AutoAspect AutoSize FrameLoop Dpr Class>` | Deviates | C# component hosting a `<GpuViewport>` (1×, no depth, premultiplied) with the renderer as native producer. `FrameLoop.Demand` (default): ticks every frame only while an animation loop is set; otherwise it draws only after a `renderer.Render` call outside a loop, `Invalidate()`, a size/pixel-ratio change, a device change or a (re-)attach — the last three (and `Invalidate`) re-render the renderer's last `(scene, camera)` so the slot is never blank — and records no producer work otherwise (0 % idle). `Always` ticks every frame while mounted; `Never` never ticks or runs the loop. A remounted view retries attaching for up to 10 frames while the previous view still holds the renderer (`ThreeViewTests`, `ResourceLifetimeTests`) |
| Device loss / resync | — | Implemented | Ravia addition. Native GPU state is dropped on a device change; C# resets every uploaded version when `resync_epoch` changes, and `<ThreeView>` re-renders the last `(scene, camera)` so the frame comes back with the same pixels (`ResourceLifetimeTests`, `F1b-2`). Two native exports beyond the plan's ABI: `ravia_three_renderer_query_info` (resident counts, target state and resync epoch between submits) and `ravia_three_renderer_reset_gpu_state` (called on device loss; also the test hook) |
| three.js / R3F examples | M10 sample routes `CreatingAScene`, `StressThousandMeshes`, `R3fBasic` | Implemented | `StressThousandMeshes` (`F1b-2`): 1,000 `MeshNormalMaterial` boxes sharing one geometry and material, with a live `Info` overlay (draw calls, culled, samples, pixel ratio, target MiB, ladder state); steady-state frames including overlay refreshes allocate 0 B (`StressThousandMeshesTests`). iOS/Android heads mount the route switcher. `R3fBasic` (`F1c`): R3F's *basic* example with `<ThreeCanvas>` and two `SpinningBox` components (`MeshBasicMaterial`; buttons stand in for pointer events until `M10d`), *Pause* switches to `Demand` (0.0 % idle on macOS, iOS Simulator, Android Emulator); unabridged in `F2a` (its ambient/spot/point lights and `MeshStandardMaterial`). `LightsMaterials` (`F2a`): 6 × 4 lit-sphere grid, orbiting point + sweeping spot + hemisphere light, tone-mapping/exposure/fog buttons; *Pause* → 0.0 % idle on all three platforms |
| `compile`/`compileAsync`, render targets, `readRenderTargetPixels`, `setViewport`/`setScissor`, XR | — | Planned `M10f` and later | |
| Loaders (`GLTFLoader`, `KTX2Loader`, `TextureLoader`) | same | Planned `M10b`/`M10c` | |

## React Three Fiber (declarative, `F1c`)

Namespace rule: elements live in `Ravia.Three.Components` with R3F's three.js class names; a declarative page imports `@using Ravia.Three.Components` and `@using THREE = Ravia.Three`. Importing `Ravia.Three` as well is error CS0104 (`Mesh`, `Group`, … exist in both); an analyzer with a clearer message is Planned `M10g`. Elements emit 0 layout nodes. Object, geometry, material and camera property parameters are nullable (`MakeDefault`, `Manual` and the canvas's `FrameLoop`/`Antialias`/`Alpha` are not): `null` (attribute left out) keeps the three.js value, and a parameter is written only when it changes, so an unchanged re-render writes nothing and allocates 0 B (100-element test). Removing an attribute later leaves the last written value (R3F resets to the default): documented deviation. A `null` string converts to white, so a conditional "no colour" needs `(Color?)null`. Element extension points (`ApplyElementParameters`, `OnStateChanging`) are `private protected`: third-party elements are not supported yet. Exceptions and warnings go to `Debug.WriteLine` (Debug builds only), as in `F1b`.

| R3F | Ravia | Status | Note |
|---|---|---|---|
| `<Canvas>` | `<ThreeCanvas>` | Deviates | Owns `WebGPURenderer`, `Scene`, default camera (R3F defaults: position (0,0,5), fov 75, near 0.1, far 1000) and an internal `<ThreeView AutoAspect=false>`. `Camera` (`CanvasCamera`, incl. `Orthographic`/`Zoom`), `Antialias`, `Alpha` (default `true`) are creation-time (later changes log once). `FrameLoop` defaults to **`Demand`** (R3F: `always`). `Dpr` (single cap, not a range), `Background` (`Color?`), `ToneMapping` (default **`ACESFilmic`**, R3F v9) and `Flat` (→ `None`; `F2a`), `OnCreated` (once, after children attached, before the first frame), `Class`/`TestId`/`AriaLabel`. Disposes the renderer when it unmounts, including a full host teardown |
| `frameloop` `always` / `demand` / `never`, `invalidate()`, `advance()` | `FrameLoop`, `ThreeState.Invalidate()`, `ThreeState.Advance(ms)` | Implemented | `Demand`: one frame per batch of changes (attribute, mount/unmount, `Invalidate`), then no host redraw request (0.0 % idle); a subscriber calling `Invalidate()` gets exactly one more frame. `Always` re-arms after a faulted loop. A `Demand`/`Never` view that exhausts its attach retries stops ticking until the next `Invalidate()` (an `Always` view keeps retrying, as in `F1b`). A resize or attach updates the camera aspect/frustum even when no frame runs. Resize/resync/attach re-render the last frame without `OnFrame` (documented deviation) |
| `useFrame((state, delta) => …)` | `OnFrame="Method"` → `void Method(FrameState f)` (`Object`, `Delta`, `Elapsed`, `State`) | Deviates | Attribute on object elements, not a hook. Method-group binding is a cached static thunk: 100 subscribers × 60 `Always` frames allocate 0 B. Mount order; a throwing subscriber is logged and removed, the frame still renders. No priority argument (render takeover) |
| `useThree()` | `ThreeState` via `OnCreated` / `FrameState.State` | Partial | `Renderer`, `Scene`, `Camera`, `Size`, `FrameLoop`, `Invalidate`, `Advance`. No `viewport`, `pointer`, `events`, `set`/`get` |
| `<mesh>`, `<group>` | `<Mesh>`, `<Group>` | Implemented | `Position`, `Rotation`, `Scale`, `Visible`, `RenderOrder`, `FrustumCulled`, `Name`, `OnFrame`. `<Mesh Geometry Material>` takes caller-owned objects; a child geometry/material element wins while mounted. `@ref` → element, `.Object` → three.js object |
| `<primitive object>` | `<Primitive Object>` | Implemented | Caller-owned, never disposed; swapping the object moves child elements to the new one; while `Object` is `null` the child elements are not mounted |
| `<boxGeometry args>` … (15 primitives) | `<BoxGeometry Args>` … | Implemented | `Args` is the `…GeometryParameters` record; tuples of any constructor-argument prefix convert (`Args="@(1, 1, 1)"`). Changing `Args` rebuilds and disposes the old geometry. `PolyhedronGeometryParameters` compares its arrays by content, so inline arrays don't rebuild every render |
| `<meshBasicMaterial>`, `<meshNormalMaterial>`, `<meshDepthMaterial>` | same names | Implemented | Base `Material` parameters (`Side`, `Transparent`, `Opacity`, `DepthTest`, `DepthWrite`, `Visible`, `AlphaTest`, `VertexColors`, `Name`) plus each material's own. Mutated in place, never recreated |
| `<perspectiveCamera makeDefault>`, `<orthographicCamera makeDefault>` | same names, `MakeDefault` | Implemented | Default cameras stack in mount order; unmounting restores the previous one. The canvas sets perspective aspect and the orthographic frustum (±w/2, ±h/2 logical px, unless `Manual`) each frame |
| Pointer events (`onClick`, `onPointerOver`, …) | — | Planned `M10d` | Needs raycasting |
| `attach`, dashed props (`position-x`), `extend`, `args` on objects | — | Not planned | C# typed parameters; set other properties on `.Object` or in `OnFrame` |
| `<ambientLight>`, `<hemisphereLight>`, `<directionalLight>`, `<pointLight>`, `<spotLight>` | same names | Implemented | `F2a`. `Color`, `Intensity` and each light's own parameters; `Target` takes a position and updates the target's matrix without adding it to the scene. Owned lights are disposed on unmount |
| `<meshLambertMaterial>`, `<meshPhongMaterial>`, `<meshStandardMaterial>`, `<meshPhysicalMaterial>`, `<meshToonMaterial>`, `<meshMatcapMaterial>` | same names | Implemented | `F2a`. All scalar/colour parameters of the CPU classes; mutated in place |
| `<fog attach="fog">`, `<fogExp2 attach="fog">` | `<Fog>`, `<FogExp2>` | Deviates | `F2a`. Placed directly in `<ThreeCanvas>` (no `attach`); unmount restores the previous `Scene.Fog`, also when one fog element replaces another |
| `useLoader`, `<Suspense>`, drei | — | Planned `M10b`+ / not ported | |
| `@for` inside canvas content | — | Deviates | Loop locals aren't visible inside a component's child content (static fragment thunks); put the loop in a child component |
