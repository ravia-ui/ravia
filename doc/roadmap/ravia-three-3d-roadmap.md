# Ravia UI — `Ravia.Three` (three.js-Compatible 3D): Architecture & Roadmap (`M10`)

| | |
|---|---|
| **Status** | 🧭 **Direction accepted (2026-12-12), tracked as `M10` in [`roadmap.md`](roadmap.md).** Forks `T1`–`T12` (§5) are recommended defaults until they are locked in [`milestones/m10.md`](milestones/m10.md) §0 during `M10.0`. No product code written yet. |
| **Trackers** | Milestone: [`milestones/m10.md`](milestones/m10.md) · Lane & worktree playbook + copy-paste prompts: [`lanes/lane-f-3d-three.md`](lanes/lane-f-3d-three.md) |
| **Date** | 2026-12-12 |
| **Goal** | Let Ravia apps build **3D scenes with an API that matches three.js closely enough that a developer or AI agent who knows three.js (or React Three Fiber) can write Ravia 3D code from memory**, rendered natively on Ravia's `wgpu` GPU stack with Ravia's invariants (`0 B` steady-state GC, `0.0%` idle CPU, NativeAOT, bounded VRAM). |
| **API reference point** | three.js **r186** (current release as of Dec 2026; `WebGPURenderer` + TSL node materials), React Three Fiber (R3F) v9 + `drei` for the declarative layer. |
| **Packages** | Opt-in `src/Ravia.Three` + `src/Ravia.Three.Addons` (+ native `ravia_three` crate, §12), trimmed to `0 B` when unused (registered through `RaviaAppBuilder` / `IRaviaPlugin`, like `Ravia.MapLibre`). |
| **Based on** | [`AGENTS.md`](../../AGENTS.md), [Architecture §7 `<GpuViewport>`](../02-architecture-and-rendering.md), [`m3a-gpu-viewport.plan.md`](../plans/m3a-gpu-viewport.plan.md), [`m5c2-ravia-maplibre.plan.md`](../plans/m5c2-ravia-maplibre.plan.md), [`flutter-parity-parallel-roadmap.md`](flutter-parity-parallel-roadmap.md), [`lanes/README.md`](lanes/README.md) |

---

## 0. Summary (recommendations)

1. **The groundwork has shipped.** `<GpuViewport>` already gives a layout-sized offscreen `wgpu` target with an optional `Depth24Plus` depth buffer, custom WGSL pipelines, vertex/index buffers, instanced draws, a VRAM budget, device-lost recovery, and a demand-driven `WantsAnimationTick` / `RequestRedraw()` frame loop. Rust also has an internal `ViewportProducer` trait that hands a native renderer the device, queue, encoder, and color/depth views, though only a test implements it today. Ravia also has gestures, offscreen export, image decoding, `ASTC`/`BC7` textures, and external-texture import. No core milestone has to land before 3D work starts. One small pre-wave ABI sync is enough.
2. **Two API layers, both copied from what the three.js community already uses:**
   - **Imperative layer = three.js.** It uses the same class names, constructor argument order, defaults, units, and coordinate system (`Scene`, `PerspectiveCamera(fov, aspect, near, far)`, `Mesh(geometry, material)`, `BoxGeometry`, `MeshStandardMaterial`, `scene.Add(...)`, `mesh.Position.Z = 5`, `renderer.SetAnimationLoop(...)`, `renderer.Render(scene, camera)`). The only differences are C# casing and a short, documented list of zero-GC deviations (§3.3).
   - **Declarative `.ravia` layer = React Three Fiber + `drei`:** `<ThreeCanvas>`, `<Mesh>`, `<BoxGeometry Args>`, `<MeshStandardMaterial Color>`, `OnFrame` (≈ `useFrame`), `FrameLoop="Demand"`, `<OrbitControls />`, `<Gltf Src>`, `<Html>`. R3F is how most people (and models) write declarative three.js today, and it maps naturally onto Razor components.
3. **Write a native renderer in Rust on Ravia's own `wgpu` device. Do not wrap Filament, Bevy, or a second engine.** Port three.js's shading math (PBR, lights, shadows, PMREM, tone mapping) to WGSL so the output looks like three.js. three.js is MIT-licensed, so porting is fine with attribution. Rendering on the same device lets the viewport composite with no copy into Ravia's main pass and keeps memory on budget. `wgpu` also targets wasm + browser WebGPU, so the renderer can later reach the web (`M10h`).
4. **Keep three.js semantics wherever they don't cost allocations.** For example, `matrixAutoUpdate`: three.js recomputes world matrices every render, and Ravia does the same in Rust with SIMD. `Raycaster.IntersectObjects(objects, recursive, target)` already takes an optional result list in three.js, which is exactly the zero-GC shape. `dispose()` maps to `IDisposable`.
5. **Deliver it as a new opt-in milestone, `M10` (8 slices `M10a`–`M10h`), run as a new Lane F** that owns its own folders. It can start as soon as Wave 3B finishes, alongside or before hardware-gated `M9`. Phase-2 Web stays last (`M10h`), per invariant #7.
6. **Use measurable fidelity checks, not opinions.** Port the canonical three.js examples and compare against golden PNGs rendered once by real three.js r186. Port three.js's own math unit tests. Keep a class-by-class **API coverage matrix** with tiers, so scope can't grow without anyone noticing.

---

## 1. What Ravia already has (as-built inventory)

| Capability | As-built status | Where | What 3D gets from it |
|---|---|---|---|
| Offscreen GPU slot in the layout tree | ✅ `<GpuViewport Viewport="@_vp">` + `IGpuViewport.Render(ref GpuViewportRenderContext)`, HiDPI-snapped `Rgba8Unorm` (perceptual sRGB) texture composited under `.ravia` overlays | `src/Ravia/Viewports/IGpuViewport.cs`, `GpuViewportManager*.cs`, `native/ravia_native/src/gpu/viewport*.rs` | The `<ThreeCanvas>` host surface: layout, clipping, rounded corners, overlays, opacity |
| Depth buffer | ✅ `RaviaViewportOptions.depth_format = Depth24Plus`; per-pipeline `depth_mode`; `clear_depth`, `depth_load_op` | `abi_viewport.rs` | Opaque 3D rendering works from day one |
| Custom pipelines & buffers | ✅ `GpuViewportRenderContext` (`CreatePipeline`, `CreateBuffer<T>`, `SetUniform<T>`, `Draw`/`DrawIndexed`), WGSL pipelines (`GpuPipelineDescriptor.Mesh(...)`: topology, cull, blend, depth mode), one vertex buffer slot, instanced indexed draws, one uniform slab (`@group(0) @binding(0)`, ≤ 16 KiB), scissor. A depth-tested mesh is already covered by `tests/Ravia.Tests/Viewports/GpuViewportPipelineTests.cs` | `GpuViewportRenderContext.cs`, `GpuViewportTypes.cs`, `abi_viewport.rs`, `gpu/viewport_pass.rs` | Enough for an **M10a spike** written entirely in C#. Not enough for a real renderer (see gaps) |
| Native renderer seam | 🟡 Internal Rust `trait ViewportProducer { fn render(&mut self, device, queue, encoder, color_view, depth_view, w, h, dpi) }`. Only a test implements it | `gpu/viewport.rs:30`, `tests_viewport.rs` | **Exactly the hook a native 3D renderer needs**: shared device, no copy. `M10.0` makes it a supported seam |
| Imperative renderer inside a declarative component | ✅ `Ravia.Lottie`: `LottieView` uses `UseLoopPhase(...)` → `BeginCanvas` → evaluator → `CommitCanvasCommands` | `src/Ravia.Lottie/LottieView.cs` | Model for how `<ThreeCanvas>` drives an imperative engine with demand-driven playback |
| Demand-driven animation | ✅ `WantsAnimationTick` + `Tick(dt)` + `RequestRedraw(viewport)` (redraws without relayout); `0.0%` CPU when false | `IGpuViewport.cs` | Direct mapping for `setAnimationLoop` and R3F `frameloop="always" \| "demand" \| "never"` + `invalidate()` |
| Device-lost recovery & VRAM budget | ✅ `OnGpuDeviceLost()`, `SetViewportBudget`, `Purge`, `GetStats` | `IGpuViewport.cs`, `ffi_viewport.rs` | Android `SurfaceDestroyed` and mobile memory-purge handling for meshes and textures |
| External texture import | ✅ Apple `IOSurface`, Android `AHardwareBuffer`, RGBA8 upload fallback | `ffi_viewport_external.rs` | Fallback route if the renderer ever runs on its own device (the MapLibre route) |
| Image decoding & GPU textures | ✅ PNG/JPEG/WebP/GIF/APNG/AVIF/HEIC decode, `ASTC`/`BC7` compressed upload, bounded LRU image cache | `image_decode*.rs`, `image_compressed.rs`, `image_cache.rs` | `TextureLoader`, glTF textures, `KTX2Loader` reusing the compressed-texture path |
| Gestures & input | ✅ `UiEvent` pointer/wheel/pinch (scale + rotation)/pan/**secondary-pan (right-drag)**/long-press, `RegisterGestureTarget(...)`, `PointerCapture`, `HitTester.TryGlobalToLocal`. ⚠️ The `<GpuViewport>` compiler emitter parses `OnPinch*`/`OnPan*` but never registers gesture targets, so components register in C# (as `MapLibreView` does). The hit tester is 2D-affine only | `InteractionTypes.cs`, `RazorCodeEmitter.Viewport.cs`, `HitTester.M5b1.cs` | `OrbitControls` (right-drag pans, as in three.js), `MapControls`, `TransformControls`, raycast picking |
| Projected overlays | ✅ `<MapMarker>`: `.ravia` elements anchored to projected coordinates | `src/Ravia.Maps` | Pattern for drei `<Html>` (UI labels attached to 3D points) |
| Offscreen export & golden tests | ✅ `RaviaOffscreenRenderer`, `RaviaHeadlessRenderer`, `RaviaTestHost`, deterministic test font | `M5a.2`, `M4c`, `M6d` | Model thumbnails, `renderer.Render` → PNG, golden-image tests |
| Animation engine | ✅ `AnimationPool` springs/tweens, `0 B` GC | `M1b`, `M4a.2` | Driving mesh properties from Ravia transitions |
| Large-engine precedent | ✅ `Ravia.MapLibre` (opt-in, native engine over `<GpuViewport>`, controller + declarative component, events, headless mock, 3 parity tiers) | `src/Ravia.MapLibre`, `M5c.2`–`M5c.3c` | Template for packaging, the "Parity Tier 1/2/3" approach, and the headless mock |
| Web | 🟡 `Ravia.Web` renders DOM through `[JSImport]` and turns `<GpuViewport>` into an **empty `<canvas>`**. `Ravia.WebGpu` **re-implements the UI primitive renderer in JS** (`ravia-webgpu.js`, C#-side flex layout; it does not compile `ravia_native` to wasm) and draws viewports as plain image quads. **Neither web host calls `IGpuViewport.Render`**, and `RAV002` forbids JS interop in `.ravia` views | `src/Ravia.Web*`, `WebTreeBuilder.cs`, `WebGpuInstanceEmitter.cs` | 3D on the web needs new plumbing either way (`M10h`). The empty `<canvas>` placeholder on `Ravia.Web` is a natural mount point for a **real three.js** adapter inside the package (not in app views) |
| Bounded caches | ✅ Image atlas + LRU 48 MiB, compressed-texture atlas, 16 MiB vector-path cache, viewport budget 64 MiB by default | `gpu/image_atlas.rs`, `gpu/viewport.rs:24` | 3D gets its **own** mesh/texture budget. HDR + MSAA + depth targets count against the viewport budget, which may need a higher default when `Ravia.Three` is registered |

### 1.1 Gaps that block a real three.js-class renderer

- **No 3D math or scene graph anywhere** (no `Vector3`/`Quaternion`/`Matrix4` engine types, cameras, frustum, or glTF code).
- **Custom viewport pipelines have only one uniform binding.** There are no texture/sampler bindings, storage buffers, multiple bind groups, or multiple render targets, and there is no internal HDR target. PBR, shadows, and IBL need all of these.
- **No MSAA.** `sample_count > 1` is rejected and the viewport is fixed at 1 sample. three.js defaults to `antialias: true` in nearly every example.
- **No multi-pass rendering** (shadow-map passes, PMREM prefiltering, post-processing chains, render-to-texture).
- **The viewport output is `Rgba8Unorm` perceptual sRGB.** The 3D renderer needs a linear `Rgba16Float` internal target, then tone mapping and sRGB encoding into the viewport texture, matching three.js `ColorManagement` and `outputColorSpace = SRGBColorSpace`.
- **Per-draw FFI.** The generic viewport path submits draw lists from C#. That is fine for procedural shaders but too slow and too chatty for thousands of meshes with culling and sorting, which belong in native code.
- **No public device access and no 3D picking.** `wgpu::Device`/`MTLDevice`/`VkDevice` aren't exposed (deliberately), and the hit tester only understands 2D affine transforms, so raycasting has to be built.
- **No web execution path for viewports** (see the Web row above).
- **No Windows/Linux surface kinds yet** (`M9`). 3D inherits them for free through `wgpu` once they exist.

Conclusion: `<GpuViewport>` is the right **host**. The renderer itself should be a native module plugged into the existing `ViewportProducer` seam, rendering into the viewport's texture directly on the shared device, not another client of the generic C# pipeline ABI.

---

## 2. How three.js works (the parts that matter for the port)

| three.js concept | What it is | Notes for Ravia |
|---|---|---|
| `Object3D` scene graph | `position` (`Vector3`), `rotation` (`Euler`), `quaternion`, `scale`, `matrix`, `matrixWorld`, `children`, `parent`, `visible`, `layers`, `renderOrder`, `userData`, `name`, `add/remove/traverse/lookAt/getObjectByName` | Mutable value objects. World matrices are recomputed every frame when `matrixAutoUpdate = true` |
| `Scene`, `Group`, `Mesh`, `InstancedMesh`, `BatchedMesh`, `SkinnedMesh`, `Points`, `Line*`, `Sprite`, `LOD` | Renderable nodes | `Mesh = geometry + material` |
| Cameras | `PerspectiveCamera(fov=50, aspect=1, near=0.1, far=2000)`, `OrthographicCamera`, `CubeCamera`, `ArrayCamera`; `updateProjectionMatrix()` | Y-up, right-handed, −Z forward, radians for rotation, degrees for `fov` |
| `BufferGeometry` | Typed-array attributes (`position`, `normal`, `uv`, `index`), groups, bounding volumes, plus ~20 primitive geometries (`Box`, `Sphere`, `Plane`, `Cylinder`, `Torus`, `TorusKnot`, `Capsule`, `Extrude`, `Lathe`, `Tube`, …) | Fits Ravia's unmanaged buffers well |
| Materials | `MeshBasic`, `Lambert`, `Phong`, `Standard` (metal/rough PBR), `Physical` (clearcoat, transmission, sheen, iridescence), `Toon`, `Matcap`, `Normal`, `Depth`, `Line*`, `Points`, `Sprite`, `Shadow`, `ShaderMaterial`/`RawShaderMaterial`, `NodeMaterial` (TSL) | `MeshStandardMaterial` + glTF covers most real use |
| Lights & shadows | `Ambient`, `Hemisphere`, `Directional`, `Point`, `Spot`, `RectArea`, `LightProbe`; `castShadow`/`receiveShadow`, shadow map types | |
| Textures & color | `Texture`, `CubeTexture`, `DataTexture`, `CompressedTexture`, `VideoTexture`, `CanvasTexture`; `colorSpace`, `wrapS/T`, filters, `anisotropy`, mipmaps; `ColorManagement`, tone mapping (`ACESFilmic`, `AgX`, `Neutral`) | `VideoTexture` can come from `Ravia.Video`, and `CanvasTexture` from the 2D `<Canvas>` |
| Renderer | `WebGLRenderer` (legacy) and `WebGPURenderer` (WebGPU with WebGL2 fallback). `setSize`, `setPixelRatio`, `setAnimationLoop`, `render(scene, camera)`, `setRenderTarget`, `info`, `shadowMap`, `toneMapping` | `WebGPURenderer` is the right name and model to copy, because `wgpu` is WebGPU |
| Animation | `AnimationMixer` → `AnimationAction` ← `AnimationClip` (`KeyframeTrack`s), skinning, morph targets, `Clock`/`Timer` | |
| Math | `Vector2/3/4`, `Matrix3/4`, `Quaternion`, `Euler`, `Color`, `Box3`, `Sphere`, `Ray`, `Plane`, `Frustum`, `Spherical`, `MathUtils` | three.js ships thorough unit tests that can be ported |
| Interaction | `Raycaster.setFromCamera(pointer, camera)`, `intersectObjects(objects, recursive, optionalTarget)` | Already shaped for zero GC |
| Addons (`three/addons`) | `OrbitControls`, `TransformControls`, `GLTFLoader`, `DRACOLoader`, `KTX2Loader`, `RGBELoader`/`HDRLoader`, `EXRLoader`, post-processing, `CSS2DRenderer`, `Line2`, … | Real apps depend on these. Treat the most common ones as first-class |
| Declarative ecosystem | **R3F**: `<Canvas camera shadows frameloop>`, JSX elements named after classes in camelCase (`<mesh>`, `<boxGeometry args>`), `useFrame`, `useThree`, `useLoader`, pointer events on meshes, auto-dispose. **drei**: `<OrbitControls>`, `<Environment>`, `<Html>`, `<Text>`, `useGLTF`, `<Bounds>`, `<Stage>` | Closest existing model for `.ravia` |
| Lifecycle | Manual `geometry.dispose()`, `material.dispose()`, `texture.dispose()`; R3F disposes on unmount | `IDisposable` plus auto-dispose in the declarative layer |

**Why fidelity matters:** three.js and R3F are among the most common 3D APIs in public code and LLM training data. Any naming or argument-order difference we introduce costs every agent and developer a lookup. The rule is: **if three.js has a name, we use that name.**

---

## 3. API design contract

### 3.1 Fidelity rules

1. **Same nouns and verbs.** Every public type and member keeps the three.js name in C# PascalCase (`position` → `Position`, `updateProjectionMatrix()` → `UpdateProjectionMatrix()`, `castShadow` → `CastShadow`). Enum-like constants keep their names as members of C# enums (`THREE.SRGBColorSpace` → `ColorSpace.SRGB`, `THREE.DoubleSide` → `Side.Double`, `THREE.ACESFilmicToneMapping` → `ToneMapping.ACESFilmic`).
2. **Same constructor argument order and defaults** (`new BoxGeometry(width = 1, height = 1, depth = 1, widthSegments = 1, …)`, `new PerspectiveCamera(fov = 50, aspect = 1, near = 0.1f, far = 2000)`, `MeshStandardMaterial { Roughness = 1, Metalness = 0 }`).
3. **Same conventions:** Y-up, right-handed, radians, `0xRRGGBB` hex and CSS color names for `Color` (`Color = 0x00ff00`, `Color = "hotpink"`), and sRGB input colors with linear working space.
4. **Material parameter objects become C# object initializers.** `new MeshBasicMaterial({ color: 0x00ff00 })` becomes `new MeshBasicMaterial { Color = 0x00ff00 }`.
5. **Addons live in sub-namespaces that match the three.js folder layout:** `Ravia.Three.Addons.Controls.OrbitControls`, `Ravia.Three.Addons.Loaders.GLTFLoader`, `Ravia.Three.Addons.PostProcessing.*`.
6. **Every deviation is listed in one Learn page** (*three.js → Ravia.Three*), and the compiler or analyzers point to it (`RAV3xxx` diagnostics, e.g. "use `IntersectObjects(..., target)` in `OnFrame` to avoid allocation").

### 3.2 Side by side

**three.js (r186):**

```js
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(75, innerWidth / innerHeight, 0.1, 1000);
const renderer = new THREE.WebGPURenderer({ antialias: true });
renderer.setAnimationLoop(animate);
document.body.appendChild(renderer.domElement);

const cube = new THREE.Mesh(new THREE.BoxGeometry(1, 1, 1),
                            new THREE.MeshStandardMaterial({ color: 0x00ff00 }));
scene.add(cube, new THREE.AmbientLight(0xffffff, 0.5));
camera.position.z = 5;

function animate(time) {
  cube.rotation.x = time / 2000;
  cube.rotation.y = time / 1000;
  renderer.render(scene, camera);
}
```

**Ravia.Three, imperative (proposed):**

```csharp
@using Ravia.Three
<ThreeView Renderer="@_renderer" Class="flex-1 rounded-xl" />   @* ≈ appendChild(renderer.domElement) *@

@code {
    readonly Scene _scene = new();
    readonly PerspectiveCamera _camera = new(75, 1, 0.1f, 1000);   // aspect kept in sync by <ThreeView>
    readonly WebGPURenderer _renderer = new() { Antialias = true };
    Mesh _cube = null!;

    protected override void OnInitialized()
    {
        _cube = new Mesh(new BoxGeometry(1, 1, 1), new MeshStandardMaterial { Color = 0x00ff00 });
        _scene.Add(_cube, new AmbientLight(0xffffff, 0.5f));
        _camera.Position.Z = 5;                                     // ref-returning property, 0 B
        _renderer.SetAnimationLoop(this, static (self, time) =>     // static lambda + state, 0 B
        {
            self._cube.Rotation.X = time / 2000;
            self._cube.Rotation.Y = time / 1000;
            self._renderer.Render(self._scene, self._camera);
        });
    }
}
```

**React Three Fiber:**

```jsx
<Canvas camera={{ position: [0, 0, 5], fov: 75 }}>
  <ambientLight intensity={0.5} />
  <mesh ref={ref} onClick={() => setActive(!active)}>
    <boxGeometry args={[1, 1, 1]} />
    <meshStandardMaterial color={hovered ? 'hotpink' : 'orange'} />
  </mesh>
  <OrbitControls />
</Canvas>
// useFrame((state, delta) => (ref.current.rotation.x += delta))
```

**Ravia.Three, declarative `.ravia` (proposed):**

```razor
@using Ravia.Three
<ThreeCanvas Class="flex-1" Camera="new() { Position = (0, 0, 5), Fov = 75 }" FrameLoop="FrameLoop.Demand">
    <AmbientLight Intensity="0.5" />
    <Mesh OnFrame="static (ref FrameState s, Mesh m) => m.Rotation.X += s.Delta"
          OnClick="ToggleActive" OnPointerOver="() => _hovered = true" OnPointerOut="() => _hovered = false">
        <BoxGeometry Args="(1, 1, 1)" />
        <MeshStandardMaterial Color="@(_hovered ? "hotpink" : "orange")" />
    </Mesh>
    <OrbitControls />
</ThreeCanvas>
```

### 3.3 The only intended deviations (zero-GC and C# driven)

| three.js | Ravia.Three | Why |
|---|---|---|
| `mesh.position` is a mutable `Vector3` **object** | `ref Vector3 Position` returns a **ref to a struct** in the native scene store, so `mesh.Position.X = 1`, `mesh.Position.Set(1, 2, 3)`, and `mesh.Position.Add(v)` all work unchanged | No heap object per transform, and no CS1612 "cannot modify return value" error. Values flow to native without a copy |
| `v.clone()` returns a new object | `v.Clone()` returns a struct copy, so plain assignment also copies | Structs are copied by value; this is documented |
| Callbacks are closures (`setAnimationLoop(fn)`, `onBeforeRender`, `traverse(fn)`) | `static` lambdas with an explicit state argument (`SetAnimationLoop(state, static (s, t) => …)`, `Traverse(state, static (s, o) => …)`) | Ravia invariant: no per-frame closure allocation. An analyzer flags capturing lambdas |
| `loader.load(url, onLoad)` / `loadAsync(url)` | `await loader.LoadAsync("asset://…")` → `Task<GLTF>`. The callback overload is kept for familiarity | Natural C#. Allocations happen at load time, not per frame |
| `intersectObjects(objects)` returns a new array | Same overload exists. `IntersectObjects(objects, recursive, target)` reuses a pooled `List<Intersection>`, which is the three.js `optionalTarget` parameter | Zero GC in pointer-move handlers |
| `ShaderMaterial` with **GLSL** | `ShaderMaterial` with **WGSL** + `NodeMaterial`/TSL-style C# node builder. GLSL via the `naga` GLSL front-end is experimental at most | The native target is WebGPU/WGSL. three.js itself is moving to TSL |
| `renderer.domElement` | `<ThreeView Renderer="@r">` places the renderer's surface in the Flexbox layout | There is no DOM |
| `window.innerWidth`-driven `setSize` | Size comes from layout automatically. `SetSize` / `SetPixelRatio` stay for offscreen targets | Ravia owns the layout and DPI |
| `scene.userData` (any JS value) | `UserData` is an `object?` bag (setup time only), plus a typed `Tag<T>` slot | Avoids boxing in hot paths |

---

## 4. Architecture

```mermaid
flowchart TB
    subgraph Managed["C# NativeAOT (src/Ravia.Three*)"]
        D[".ravia declarative layer<br/>ThreeCanvas, Mesh, BoxGeometry, OrbitControls, Gltf, Html<br/>(R3F/drei naming)"]
        I["Imperative three.js API<br/>Scene, Object3D, cameras, geometries, materials,<br/>lights, loaders, Raycaster, AnimationMixer"]
        S["Handles: Object3D = (index, generation)<br/>ref-struct views into the shared SoA scene store"]
        D --> I --> S
    end
    subgraph Native["Rust (ravia_native, `three` module/feature)"]
        Store["Unmanaged SoA scene store<br/>TRS, matrices, flags, material/geometry ids"]
        R["Renderer: world-matrix update (SIMD), frustum cull,<br/>sort, shadow passes, PBR forward+, IBL/PMREM,<br/>skinning, tone map, MSAA resolve"]
        A["Asset workers: glTF/GLB parse, KTX2/ASTC/BC7,<br/>meshopt, BVH build (background threads)"]
        Store --> R
        A --> Store
    end
    S -- "1 FFI flush per frame (dirty ranges)" --> Store
    R -- "ViewportProducer: shared wgpu Device, renders into" --> VP["<GpuViewport> offscreen texture"]
    VP --> Main["Ravia main pass: composite + .ravia overlays (Html labels, HUD)"]
    I -. "[JSImport] adapter into the viewport <canvas> (M10h.1)" .-> Three["real three.js on Ravia.Web / Ravia.WebGpu"]
    Native -. "optional: three module as wasm32 + WebGPU (M10h.2)" .-> WebGpu["Ravia.WebGpu"]
```

**Frame flow (steady state, `0 B` GC):**

1. Input, `OnFrame`, and `SetAnimationLoop` callbacks change transforms and properties **in place** in the shared unmanaged store through ref views. Nothing is allocated and no FFI call happens per property.
2. `renderer.Render(scene, camera)` (or the `<ThreeCanvas>` auto-render) makes **one** FFI call carrying dirty-range bitmaps for materials and geometry. Transforms need no dirty tracking because world matrices are recomputed every frame, as in three.js with `matrixAutoUpdate`.
3. Native code culls, sorts (opaque front-to-back, transparent back-to-front, `renderOrder`), renders the shadow maps, then the main HDR pass, then tone mapping into the viewport texture.
4. Ravia's main pass composites the viewport with clipping, rounding, and opacity, then draws `.ravia` overlays on top.
5. When nothing is animating, `FrameLoop.Demand` returns the host to `0.0%` CPU. Changing a property through the API calls `Invalidate()` automatically, matching R3F `invalidate()`.

---

## 5. Architectural forks to lock before `plan-critique-loop` (`T1`–`T12`)

| # | Area | Recommended | Alternatives (and why not) |
|---|---|---|---|
| **T1** | **Where the renderer lives** | **Native Rust renderer in `ravia_native` behind a Cargo feature (`three`), implementing the existing internal `ViewportProducer` trait** so it shares the live `wgpu::Device` and renders directly into the `<GpuViewport>` texture. WGSL is ported from three.js shader chunks (MIT) so the output looks the same | **(a) C#-only renderer on the existing generic viewport ABI:** keeps everything managed, but needs per-draw FFI, culling and skinning in C#, and a large ABI expansion anyway (texture bindings, MRT, MSAA). Good only for the `M10a` spike. **(b) Embed Google Filament (Apache-2.0)** using the MapLibre external-texture route: excellent PBR, but a second GPU device (~15 MB+), a C++ toolchain, its own material system that doesn't match three.js, and no `wgpu`/WebGPU-wasm path. **(c) Bevy/rend3:** too heavy or unmaintained, with an ECS model that doesn't match three.js |
| **T2** | **Native packaging and the `0 B` trim promise** | Build the `three` feature into separate native package variants (`Ravia.Native.Three.<rid>`) that **replace** the base `Ravia.Native.<rid>` when `Ravia.Three` is referenced. Apps that don't use 3D ship today's binary unchanged | A separate `ravia_three` dylib on its own device importing textures through `IOSurface`/`AHardwareBuffer` (proven by MapLibre, but costs a second device and extra VRAM). Or a separate dylib wrapping the same raw `MTLDevice`/`VkDevice` through `wgpu-hal` interop (fragile across `wgpu` upgrades). Revisit if the binary-size delta exceeds ~3 MB |
| **T3** | **Naming** | Exact three.js names in C# PascalCase (§3.1). The renderer is called **`WebGPURenderer`**, which is accurate because `wgpu` implements WebGPU and it matches modern three.js. `WebGLRenderer` is an `[Obsolete]` alias pointing to it | Verbatim camelCase (would break C# conventions and analyzers). Ravia-specific names like `Renderer3D` (would lose familiarity) |
| **T4** | **Math types** | Mutable `struct`s (`Vector3`, `Quaternion`, `Euler`, `Matrix4`, `Color`) with the full three.js method set. They modify in place where three.js does (`v.Add(w)` changes `v` and returns `ref` for chaining), convert implicitly from tuples (`Position = (0, 0, 5)`), and convert explicitly to and from `System.Numerics` for SIMD | Classes (identical semantics but allocate, which violates invariant #1). `System.Numerics` alone (immutable-style API, different names, loses familiarity) |
| **T5** | **Scene storage and sync** | Shared **unmanaged SoA store** owned by native code. C# objects are thin handles (allocated once, at setup). One flush per frame. World matrices are recomputed every frame unless `MatrixAutoUpdate = false` (three.js semantics) | Per-mutation command stream (chatty, needs dirty hooks on every setter). Native-owned data with FFI getters/setters (one FFI call per property, slow) |
| **T6** | **Declarative layer** | Ship in the same package: R3F/`drei`-named `.ravia` components (`<ThreeCanvas>`, `<Mesh>`, `<Group>`, `<PerspectiveCamera MakeDefault>`, geometry/material child elements with `Args`, `OnFrame`, pointer events, auto-dispose on unmount) | Separate `Ravia.Three.Fiber` package (more packages for no gain). Imperative only (loses `.ravia` ergonomics and Hot Reload) |
| **T7** | **Component name for the 3D surface** | **`<ThreeCanvas>`** (R3F uses `<Canvas>`, but Ravia's `<Canvas>` is already the 2D draw-list) and `<ThreeView Renderer>` for imperative use | `<Canvas3D>`, `<Scene3D>` |
| **T8** | **Frame loop** | `FrameLoop.Demand` by default in `<ThreeCanvas>` (R3F semantics + automatic `Invalidate()`). `SetAnimationLoop(...)` / `FrameLoop.Always` sets `WantsAnimationTick` **only while registered and the viewport is visible**. `FrameLoop.Never` for manual `Render` | Always ticking (breaks invariant #4) |
| **T9** | **Custom shaders** | `M10f`: a `NodeMaterial` + TSL-style C# node builder (`Tsl.Uniform`, `Tsl.Texture`, `Tsl.Uv()`, `Tsl.Time`, `Fn(...)`) that generates WGSL **once at material creation**, with pipeline caching. A source generator for constant node graphs comes later. `ShaderMaterial` accepts WGSL | GLSL `ShaderMaterial` (would need three.js chunk includes and a `naga` GLSL front-end; experimental at most) |
| **T10** | **Color and HDR pipeline** | Internal linear `Rgba16Float` target + 4× MSAA, resolved and tone-mapped (`NoToneMapping`, `Linear`, `Reinhard`, `Cineon`, `ACESFilmic`, `AgX`, `Neutral`) into the viewport's `Rgba8Unorm` sRGB texture. `renderer.OutputColorSpace = ColorSpace.SRGB` by default, as in three.js. `Alpha = true` gives a transparent background over Ravia UI | Rendering straight into `Rgba8Unorm` (colors banded or washed out, so it can't match three.js) |
| **T11** | **Package and lane** | Package `Ravia.Three` (namespaces `Ravia.Three`, `Ravia.Three.Addons.*`). New **Lane F (3D)** owning the paths listed in §12 (`native/ravia_three/`, `src/Ravia.Three*/`, `src/Ravia.Native.Three.*/`, `tests/Ravia.Three.Tests/`, `samples/Ravia.Samples.M10*/`, `learn/src/content/docs/three/`). It needs one **Pre-Wave sync** on `main` (`M10.0`) for shared files and viewport ABI extensions (MSAA, native producer registration) | `Ravia.Scene3D` / `Ravia.Graphics3D` (less discoverable for anyone searching "three"). Fold into Lane A (Lane A is busy with core engine work). **Trademark note:** describe it as *"a three.js-style API"* without implying endorsement, and keep MIT attribution in `THIRD-PARTY-NOTICES` for ported shader and math code |
| **T12** | **Web strategy** (Phase 2, last) | **`M10h.1`:** a package-internal `[JSImport]` adapter (outside app views, so `RAV002` still holds) that mirrors each `Ravia.Three` object 1:1 into **real three.js r186** (`WebGPURenderer` with automatic WebGL2 fallback), mounted in the viewport `<canvas>` placeholder on both web hosts. **`M10h.2` (optional):** compile the Rust `three` module to wasm32 + WebGPU for bit-identical output, only if `M10h.1` turns out to differ visually in ways that matter | Compile the Rust renderer to wasm first (neither web host runs `ravia_native` today, so this means a new wasm build and runtime). Web-first or Web in the middle (violates invariant #7) |

---

## 6. Milestones & slices

Sizes follow [`roadmap.md`](roadmap.md) (**S** / **M** / **L**). Every slice follows the standard [definition of done](roadmap.md#2-definition-of-done-every-milestone): `plan-critique-loop` → `implementation-readiness-check` **GO** → implement → `fresh-context-review-loop` + `spec-auditor` → `make ci` / `make aot-check` / `make docs`, plus a runnable route in `samples/Ravia.Samples.M10`.

**API coverage tiers** (tracked in `doc/roadmap/three-api-coverage.md`, created in `M10a`):
**Tier 1** = what the three.js manual, the "Creating a scene" tutorial, and roughly 80% of the official examples use. **Tier 2** = common addons and production features. **Tier 3** = specialist features (opt-in, may never ship).

### `M10.0` — Pre-Wave sync on `main` · S

- **Lock forks `T1`–`T12`** with the user in [`milestones/m10.md`](milestones/m10.md) §0, and confirm (or add) core support for zero-layout-node child components bound to a cascaded parent (§12.3).
- Add the empty projects and crate from §12 (`src/Ravia.Three`, `src/Ravia.Three.Addons`, `src/Ravia.Native.Three.*`, `tests/Ravia.Three.Tests`, `samples/Ravia.Samples.M10*`, `native/ravia_three`) to `RaviaUi.slnx` / `native/Cargo.toml`, plus the `three` Cargo feature and thin adapter (`ffi_three.rs`, `gpu/three_producer.rs`) in `ravia_native`.
- Extend the viewport ABI: `sample_count ∈ {1, 4}` with a resolve target, and promote the internal Rust `ViewportProducer` trait to a supported **native producer registration** (a viewport handle bound to an in-process Rust renderer instead of a C# draw list), including device-lost and headless-renderer support.
- Fix the `<GpuViewport>` compiler emitter so `OnPan*`/`OnPinch*`/`OnSecondaryPan*` attributes register gesture targets (the as-built gap), add the new packages to `tools/pack-nuget.sh`, and run Rust CI/clippy/coverage/`check-rust-mobile` with `--features three` in the `Makefile`.
- **Done when:** stubs build, `make ci` passes, and parallel lanes can branch without touching `slnx` or ABI conflicts.

### `M10a` — Core scene graph, math & first pixels · M–L

- **Math (Tier 1):** `Vector2/3/4`, `Matrix3/4`, `Quaternion`, `Euler`, `Color` (hex, CSS names, HSL, sRGB↔linear), `Box3`, `Sphere`, `Ray`, `Plane`, `Frustum`, `Spherical`, `MathUtils`. **Port three.js `test/unit/src/math/*` vectors** as xUnit tests.
- **Scene graph:** `Object3D` (`Add`/`Remove`/`Attach`/`Clear`, `Traverse`, `GetObjectByName`, `LookAt`, `LocalToWorld`/`WorldToLocal`, `Layers`, `Visible`, `RenderOrder`, `MatrixAutoUpdate`), `Group`, `Scene` (`Background` color), `Mesh`.
- **Cameras:** `PerspectiveCamera`, `OrthographicCamera`, `UpdateProjectionMatrix()`, automatic aspect from layout.
- **Geometry:** `BufferGeometry`, `BufferAttribute`/`InterleavedBuffer`, `ComputeVertexNormals`, bounding volumes, primitives `Box`, `Plane`, `Sphere`, `Cylinder`, `Cone`, `Circle`, `Ring`, `Torus`, `TorusKnot`, `Capsule`, `Icosahedron`/`Octahedron`/`Tetrahedron`/`Dodecahedron`.
- **Materials:** `MeshBasicMaterial`, `MeshNormalMaterial`, `MeshDepthMaterial`. Shared `Material` base (`Side`, `Transparent`, `Opacity`, `DepthTest`, `DepthWrite`, `Wireframe`, `Visible`).
- **Renderer:** `WebGPURenderer` (`Antialias`, `Alpha`, `SetClearColor`, `SetAnimationLoop`, `Render`, `Info.Render.Calls/Triangles`, `Info.Memory`), linear HDR + MSAA + sRGB output (T10), frustum culling, opaque/transparent sorting.
- **Hosting:** `<ThreeView Renderer>`, minimal `<ThreeCanvas>` + `<Mesh>`/geometry/material elements, `Clock`/`Timer`, `FrameLoop` (T8), `Dispose()`.
- **Done when:** the three.js *"Creating a scene"* cube and an R3F *"basic"* port run on macOS, the iOS Simulator, and the Android Emulator (Vulkan) with **`0 B` GC per frame** (1,000-mesh stress scene), **`0.0%` CPU** when `FrameLoop.Demand` is idle, and golden PNGs within tolerance of three.js r186 references.

### `M10b` — Lights, PBR, textures, shadows & environment · L

- **Materials:** `MeshLambertMaterial`, `MeshPhongMaterial`, `MeshStandardMaterial` (all maps: `Map`, `NormalMap`, `RoughnessMap`, `MetalnessMap`, `AoMap`, `EmissiveMap`, `AlphaMap`, `EnvMap`), `MeshPhysicalMaterial` Tier 1 subset (`Clearcoat`, `Sheen`, `Specular*`, `IOR`; `Transmission` is Tier 2), `MeshToonMaterial`, `MeshMatcapMaterial`.
- **Lights:** `AmbientLight`, `HemisphereLight`, `DirectionalLight` (+ `Target`), `PointLight`, `SpotLight` (`Decay`, `Distance`, physical intensities), with clustered or forward+ light lists so many lights stay cheap on mobile. `RectAreaLight` is Tier 2.
- **Shadows:** `renderer.ShadowMap.Enabled/Type` (`Basic`, `PCF`, `PCFSoft`, `VSM`), `CastShadow`/`ReceiveShadow`, directional/spot/point shadow cameras, `Bias`/`NormalBias`.
- **Textures:** `Texture`, `TextureLoader` (reusing Ravia image decoders and caches), `CubeTextureLoader`, `DataTexture`, `ColorSpace`, wrapping, filtering, mipmaps, `Anisotropy`, `CanvasTexture` (from 2D `<Canvas>`), `VideoTexture` (from `Ravia.Video`, zero-copy YUV).
- **Environment:** `scene.Environment` / `scene.Background` (equirectangular and cube), `PMREMGenerator`, `HDRLoader`/`RGBELoader` (`.hdr`), `RoomEnvironment`, `Fog`/`FogExp2`, all tone-mapping operators.
- **Done when:** ports of `webgl_materials_*` (standard/physical/toon/matcap), `webgl_shadowmap`, `webgl_lights_spotlight`, and `webgl_materials_envmaps_hdr` match goldens within tolerance, a mid-range Android device holds 60 fps with 4 shadowed lights, and the texture cache is VRAM-bounded and purged on background.

### `M10c` — Asset pipeline: glTF, compressed textures & build-time optimization · M–L

- **`GLTFLoader`** (glTF 2.0 + GLB, background-thread parsing in Rust): scenes, nodes, meshes, PBR materials, cameras, lights (`KHR_lights_punctual`), animations/skins/morphs (data only; playback is `M10e`), `KHR_materials_*` (emissive_strength, clearcoat, transmission, sheen, specular, ior, volume, unlit), `KHR_texture_transform`, `KHR_mesh_quantization`, `EXT_meshopt_compression`, `KHR_texture_basisu` through **`KTX2Loader`** (transcoding to `ASTC`/`BC7`/`ETC2`). `DRACOLoader` is Tier 2.
- `asset://{PackageId}/...` sources, `HttpClient` sources with cancellation, `LoadingManager` progress, `Gltf.Scene.Clone()` with shared GPU resources, `Dispose` ref-counting.
- **`<RaviaModel>` MSBuild item** (like `<RaviaFont>`): optional build-time optimization (meshopt, KTX2 texture compression, mip generation) so mobile bundles ship GPU-ready assets.
- Declarative: `<Gltf Src="asset://..." />` and `UseGltf(...)` (≈ drei `useGLTF`) with `<Suspense>`-style fallback content.
- **Done when:** Khronos `DamagedHelmet`, `FlightHelmet`, `Sponza`, and `Fox` load and render correctly on iOS and Android within the memory budget (§7), loading never blocks the UI thread, and unmounting frees VRAM (verified through `Info.Memory` and viewport stats).

### `M10d` — Interaction: raycasting, controls, pointer events & UI overlays · M

- **`Raycaster`:** `SetFromCamera`, `IntersectObject(s)` (with the `target` overload), `Layers`, `Params.Line/Points.Threshold`, native **BVH** acceleration (≈ `three-mesh-bvh`) built on asset workers.
- **Declarative pointer events on 3D objects** (R3F semantics): `OnClick`, `OnDoubleClick`, `OnContextMenu`, `OnPointerDown/Up/Move/Over/Out/Enter/Leave`, `OnWheel`, `e.StopPropagation()`, `e.Point`/`e.Distance`/`e.Face`/`e.Uv`, pointer capture, all dispatched through `ComponentId` static handlers. Ravia gestures are routed into the viewport.
- **Controls (Tier 1):** `OrbitControls` (damping, touch: one finger rotates, two fingers pan and pinch-zoom), `MapControls`, `TrackballControls`, `TransformControls` (gizmo), `DragControls`, `PointerLockControls` (desktop only).
- **`<Html>` overlays (≈ drei `<Html>` / `CSS2DRenderer`):** `.ravia` content anchored to a 3D position, with optional occlusion and distance scaling. Reuses the `<MapMarker>` projection pattern.
- **3D text:** drei-style `<Text>` (SDF text in 3D space reusing Ravia's glyph atlas and fonts, including BiDi). `TextGeometry` is Tier 3.
- **Accessibility:** the viewport has an `AccessibilityLabel`. Objects with `OnClick` can opt into virtual a11y nodes (`AccessibilityLabel` on `<Mesh>`), focus traversal, and keyboard activation.
- **Done when:** `webgl_interactive_cubes`, an orbit-controls model viewer with hover labels, and a `TransformControls` editor sample work with mouse, trackpad, and touch, at `0 B` GC during continuous pointer moves.

### `M10e` — Animation, skinning & rendering at scale · M–L

- **Animation:** `AnimationMixer`, `AnimationAction` (`Play`, `Stop`, `FadeIn/Out`, `CrossFadeTo`, `SetLoop`, `TimeScale`, `Weight`, `ClampWhenFinished`), `AnimationClip`, `KeyframeTrack` types, `AnimationObjectGroup`, mixer events (`finished`, `loop`). Evaluation runs natively; C# exposes control only.
- **Skinning and morphs:** `SkinnedMesh`, `Skeleton`, `Bone`, `SkeletonHelper`, GPU skinning, `MorphTargetInfluences`.
- **Scale:** `InstancedMesh` (`SetMatrixAt`/`SetColorAt`, `InstanceMatrix.NeedsUpdate`, per-instance raycast), `BatchedMesh`, `LOD`, `Points`/`PointsMaterial`, `Line`/`LineSegments`/`LineLoop`/`LineBasicMaterial`/`LineDashedMaterial`, `Line2`/fat lines (addon), `Sprite`/`SpriteMaterial`, helpers (`AxesHelper`, `GridHelper`, `BoxHelper`, light and camera helpers).
- **Ravia motion integration:** drive `Position`/`Rotation`/`Scale`/material colors from Ravia springs and tweens (`AnimationPool`) without per-frame callbacks.
- **Done when:** `webgl_animation_skinning_blending` (crossfade), `webgl_instancing_performance` (10k+ instances at 120 Hz on Apple Silicon and 60 fps on mid-range Android), and `webgl_morphtargets` ports pass goldens and `0 B` GC.

### `M10f` — Custom shading, render targets & post-processing · L

- **`NodeMaterial` + TSL-style C# node builder** (T9): `MeshStandardNodeMaterial` with node slots (`ColorNode`, `PositionNode`, `NormalNode`, …), `Fn`, uniforms, textures, `Time`, `Uv()`, math nodes, WGSL generation at creation, and a pipeline cache keyed by graph hash. `ShaderMaterial` with WGSL.
- **Render targets:** `RenderTarget` (`renderer.SetRenderTarget`), `CubeCamera` reflections, and render-to-texture used as a material map **or as a Ravia `<Image>` source** (3D thumbnails inside UI).
- **Post-processing** (three.js `PostProcessing` / pass model): `RenderPass`/scene pass, `OutputPass`, `Bloom` (Unreal-style), `SSAO`/`GTAO`, `FXAA`/`SMAA`, `DOF`, `Outline`, `Vignette`, `FilmGrain`. Each effect is opt-in and allocation-free.
- **Done when:** `webgpu_tsl_*` showcase ports (procedural materials), `webgl_postprocessing_unreal_bloom`, outline selection in the editor sample, and offscreen `RenderTarget` → PNG export via `RaviaOffscreenRenderer` all work.

### `M10g` — Developer & agent experience · M (also runs continuously from `M10a`)

- **Learn:** a *three.js → Ravia.Three* translation guide and cheat sheet (every deviation from §3.3), *R3F → `.ravia`* guide, tutorials ("first scene", "load a glTF", "orbit viewer", "instancing"), and compile-checked `learn/snippets/` for every public sample.
- **Ported examples gallery** in `samples/Ravia.Samples.M10` with `[RaviaPreview]`, mirroring three.js example names so agents can find "the Ravia version of `webgl_loader_gltf`".
- **Agent assets:** a machine-readable `three-api-coverage.md` + `llms`-style API map (three.js symbol → Ravia symbol → status), plus a `.agents/skills/ravia-three/SKILL.md` covering the porting rules and zero-GC idioms.
- **DevTools:** `Ravia.Diagnostics` scene-graph inspector (tree, transforms, materials, `renderer.Info`, VRAM), MCP tools (`three.list_objects`, `three.set_property`, `three.screenshot`) for agent-driven debugging, frame-phase profiler integration.
- **Hot Reload:** editing `.ravia` 3D markup keeps GPU resources and loaded assets; only changed nodes are rebuilt.
- **Templates:** `dotnet new ravia --3d` (orbit-controls glTF viewer).
- **Testing:** `RaviaTestHost.Render3DAsync` golden helper with perceptual-diff tolerance, deterministic headless renderer for CI, `IRaviaDriver` support for raycast clicks on 3D objects.

### `M10h` — Phase-2 Web targets · M

- **Prerequisite plumbing:** neither web host runs `IGpuViewport` today. Add a viewport mount hook to `Ravia.Web` (the `<canvas>` placeholder id plus a package-level JS bridge service) and to `Ravia.WebGpu` (a sibling canvas layered with the JS primitive renderer).
- **`M10h.1` real three.js adapter:** a package-internal `[JSImport]` bridge that mirrors `Ravia.Three` objects and per-frame dirty transforms (one batched `MemoryView` per frame) into **real three.js r186** (`WebGPURenderer` with WebGL2 fallback), keeping `.ravia` sources identical. Same model as the MapLibre GL JS adapter. Because the API was copied from three.js, the mapping is mostly mechanical.
- **`M10h.2` (optional) Rust renderer on wasm:** compile the `three` module to wasm32 + browser WebGPU, only if `M10h.1` turns out to differ visually in ways that matter.
- **Done when:** the `M10a`–`M10e` samples run unchanged in Chrome, Safari, and Firefox on both web targets.

### Not committed (Tier 3 / future candidates)

`Ravia.Three.Physics` (Rust `rapier3d`, Apache-2.0, matching the `@react-three/rapier` API), Gaussian splats (added natively in three.js r186), `TextGeometry`/`ExtrudeGeometry` from fonts, CSG, path tracing, WebXR/OpenXR/visionOS immersive modes, `EXRLoader`, `FBXLoader`/`OBJLoader` (Tier 2 if users ask).

---

## 7. Budgets & acceptance metrics

| Metric | Target |
|---|---|
| Apps without `Ravia.Three` | **`0 B`** managed and native size change (T2 package variant) |
| Native binary delta with `three` | ≤ **3 MB** arm64 (measured in `M10a`; above that, reopen T2) |
| Resident memory, spinning-cube sample | ≤ **55 MiB** (Ravia baseline ~35–45 MiB + depth/MSAA/HDR targets) |
| Resident memory, `DamagedHelmet` + HDR environment | ≤ **110 MiB** on iOS/Android (KTX2/ASTC textures) |
| Managed GC per steady-state frame | **`0 B`** (render, `OnFrame`, pointer move, raycast with `target`, mixer playback) |
| Idle CPU (`FrameLoop.Demand`, nothing animating) | **`0.0%`** |
| Cold start | Unchanged (`< 100 ms`). The renderer starts lazily on first `<ThreeCanvas>` mount |
| Frame rate | 120 Hz on Apple Silicon and ProMotion iOS for Tier 1 samples; 60 fps on mid-range Android (Vulkan) |
| VRAM | Bounded mesh and texture caches under the viewport budget, purged on mobile background or memory warning |
| Visual fidelity | Golden PNG perceptual diff within tolerance of three.js r186 references for every ported example |

---

## 8. Sequencing & parallelization

```mermaid
flowchart LR
    P["M10.0 Pre-Wave ABI + stubs (main)"] --> A["M10a Core graph & first pixels"]
    A --> B["M10b Lights, PBR, shadows, env"]
    B --> C["M10c glTF & asset pipeline"]
    B --> D["M10d Raycast, controls, Html, a11y"]
    C --> E["M10e Animation, skinning, instancing"]
    D --> E
    E --> F["M10f Nodes/TSL, RTs, post-FX"]
    F --> H["M10h Web: real three.js adapter (Phase 2)"]
    A -.-> G["M10g DX, docs, agents, DevTools (continuous)"]
```

- **When to start:** right away as Lane F (`F0` = `M10.0`), as long as at most 2 other lane agents are active, and `M10.0` lands on `main` only while no other slice is pending there (see [`lanes/lane-f-3d-three.md`](lanes/lane-f-3d-three.md) §2–§3). `M10` doesn't depend on `M9` (Windows/Linux), and those hosts get 3D for free through `wgpu` D3D12/Vulkan once `M9` lands.
- **Parallelism:** `M10c` (loader module + `Addons/Loaders`) and `M10d` (BVH module + `Addons/Controls` + events) can run in **two worktrees** with disjoint owned subpaths after `M10b`. Everything else in Lane F runs serially. Lane F can run next to one other lane (for example `M9` or a Lane C/D wave), respecting the 2–3 agent cap on one Mac.
- **Lane F steps (one worktree each; landed on `main` uncommitted after Approval 1, committed and pushed after Approval 2):** `F0` = `M10.0`; `F1` = `M10a`; `F2` = `M10b`; `F3a` = `M10c` ∥ `F3b` = `M10d`; `F4` = `M10e`; `F5` = `M10f`; `F6` = `M10g` close-out; `F7` = `M10h`. `M10g` items also ship inside every step.

---

## 9. Verification strategy

1. **three.js reference goldens:** a small, pinned Node script (dev-only, not shipped) renders each ported example with real three.js r186 headlessly at fixed size, seed, and time. The PNGs are committed under `tests/Ravia.Three.Tests/Goldens/three-r186/`, and Ravia renders are compared with a perceptual diff (tolerance set per example).
2. **Ported math unit tests** from three.js's `test/unit` (MIT, attributed), so math matches bit-for-bit where feasible.
3. **`0 B` GC tests** for every slice's steady-state scenario (`GC.GetAllocatedBytesForCurrentThread()` delta == 0), plus `0.0%` idle tests for `FrameLoop.Demand`.
4. **API coverage matrix** (`three-api-coverage.md`): every three.js class and its key members, marked Tier / Implemented / Partial / Deviates (with a link) / Not planned. `spec-auditor` checks slices against it.
5. **Device matrix:** macOS (Metal), iOS Simulator + device (Metal), Android Emulator (`make android-emu`, Vulkan `-gpu host`) + one physical mid-range Android, and later Chrome, Safari, and Firefox (`M10h`).

---

## 10. Risks & mitigations

| Risk | Mitigation |
|---|---|
| **Scope creep:** three.js is huge (~400 public classes plus addons) | Tiered coverage matrix. Each slice's "done when" is a list of ported official examples. Tier 3 is explicitly not committed |
| **Fidelity vs zero GC:** struct math and static callbacks feel different from JS | Ref-returning properties keep `mesh.Position.X = 1` and `.Set()` working. Deviations live on one page, and analyzers explain each one |
| **Visual mismatch vs three.js** (PBR, shadows, tone mapping) | Port three.js shader-chunk math to WGSL (MIT) instead of inventing new shading. Golden tests against real three.js |
| **Native packaging and the `0 B` trim** | T2 package variant. Measure the binary delta in `M10a`, with the external-texture second-device route as a fallback |
| **Mobile GPU limits** (Android tile GPUs, iOS Simulator Metal quirks, MSAA cost) | Forward+ light lists, 4× MSAA with tile-memory resolve, configurable shadow resolution, `renderer.SetPixelRatio` caps, mid-range Android device in CI acceptance |
| **`wgpu` upgrades** (pinned at `24`) | The renderer shares Ravia's pinned `wgpu`. Upgrades happen in one monorepo PR across 2D and 3D |
| **Tracking three.js releases** | Pin API semantics to r186. Review the three.js migration guide each quarter and record adopted changes in the coverage matrix |
| **File-size rule (≤ 1,000 LOC)** | Module layout planned per slice (`three/scene_*.rs`, `three/pbr_*.rs`, `Ravia.Three/Materials/*.cs`, …) |
| **Naming and licensing** | "three.js-style API" wording, no logos, MIT notices for ported code, Apache-2.0 for everything else |

---

## 11. Decisions before planning `M10a`

The open decisions (forks `T1`–`T12`, plus the zero-layout-node component question in §12.3) are tracked and locked in [`milestones/m10.md`](milestones/m10.md) §0 as the first part of `M10.0`. Until then the recommended options in §5 apply.

---

## 12. Solution & project layout

### 12.1 New folders (all owned by Lane F)

```
native/
├── Cargo.toml                         # workspace members += "ravia_three"
├── ravia_native/                      # existing staticlib/cdylib (byte-identical for non-3D apps)
│   ├── Cargo.toml                     # [features] three = ["dep:ravia_three"]
│   └── src/ffi_three.rs, gpu/three_producer.rs   # thin #[cfg(feature = "three")] adapter (shared file, F0 only)
└── ravia_three/                       # NEW rlib: the 3D engine (knows only wgpu, not ravia_native)
    └── src/ store/ renderer/ shaders/ materials/ lights/ shadows/ pmrem/ loaders/ bvh/ animation/

src/
├── Ravia.Three/                       # core API; folders mirror three.js src/
│   ├── Animation/ Cameras/ Core/ Geometries/ Helpers/ Lights/ Materials/ Math/ Objects/
│   ├── Renderers/ Scenes/ Textures/ Constants.cs
│   ├── Components/                    # .ravia: ThreeCanvas, ThreeView, Mesh, Group, geometry/material/light elements
│   ├── Interop/                       # [LibraryImport("ravia_native")] ravia_three_*, scene-store ref views
│   ├── Testing/                       # headless hooks for RaviaTestHost goldens
│   ├── ThreePluginExtensions.cs       # builder.UseThree()
│   └── buildTransitive/Ravia.Three.targets   # selects the "three" native flavour
├── Ravia.Three.Addons/                # mirrors three.js examples/jsm ("three/addons")
│   ├── Controls/ Loaders/ Environments/ PostProcessing/ Lines/
│   └── Components/                    # drei-style: OrbitControls, Gltf, Environment, Html, Text
├── Ravia.Three.Analyzers/             # RAV3xxx zero-GC analyzers, packed inside Ravia.Three
├── Ravia.Three.Web/                   # M10h only: [JSImport] bridge to real three.js
└── Ravia.Native.Three.{osx-arm64,ios,android-arm64}/   # packaging-only, native lib built with --features three

tests/Ravia.Three.Tests/               # ported three.js math tests, 0 B GC, goldens (Goldens/three-r186/)
samples/Ravia.Samples.M10/             # gallery named after three.js examples + macOS head
samples/Ravia.Samples.M10.{iOS,Android}/
tools/three-reference/                 # dev-only Node script pinned to three@0.186 producing golden PNGs
learn/src/content/docs/three/          # three.js → Ravia, R3F → .ravia, tutorials
learn/snippets/Ravia.Learn.Snippets/LaneF*Snippets.cs
.agents/skills/ravia-three/SKILL.md
```

Dependencies: app → `Ravia.Three.Addons` → `Ravia.Three` → `Ravia` (+ `Ravia.Native.Three.<rid>`, which replaces `Ravia.Native.<rid>`). `Ravia.Three.Web` → `Ravia.Three` + `Ravia.Web` (browser heads only).

### 12.2 Shared files outside Lane F (touched only in `F0`, or by the integrator at merge time)

`RaviaUi.slnx`, `native/Cargo.toml`, `native/Cargo.lock`, `native/ravia_native/Cargo.toml` + `src/abi_viewport.rs`/`ffi_viewport*.rs`/`gpu/viewport*.rs` (MSAA, producer registration), `src/Ravia/Viewports/*` (matching C# ABI), `src/Ravia.Compiler/**/RazorCodeEmitter.Viewport.cs` (gesture registration fix), `tools/pack-nuget.sh`, `Makefile`, `learn/astro.config.mjs` (sidebar), docfx config, `doc/roadmap/roadmap.md`, `doc/roadmap/progress.md`. If a later step really needs one of them, it lists the file in its plan and the integrator resolves conflicts at merge.

### 12.3 Open core question (settled in `F0`)

Declarative 3D children (`<Mesh>`, `<BoxGeometry>`, lights) must **not** emit 2D `ElementNode`s: they would get Flexbox layout and use up the 4,096-node `FrameArena` budget. They must be components that render zero layout nodes and attach to a parent `Object3D` that `<ThreeCanvas>` passes down as a `[CascadingParameter]`. `F0` checks whether the component model supports that today. If it doesn't, the minimal core change is part of `F0`.
