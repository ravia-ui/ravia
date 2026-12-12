# Lane F — `Ravia.Three` 3D Scene Graph (`M10`)

| | |
|---|---|
| **Status** | ⬜ Ready for `F0` (`M10.0` Pre-Wave sync & fork lock) |
| **Owned Paths (Read/Write)** | `native/ravia_three/`, `src/Ravia.Three/`, `src/Ravia.Three.Addons/`, `src/Ravia.Three.Analyzers/`, `src/Ravia.Three.Web/` (`F7`), `src/Ravia.Native.Three.*/`, `tests/Ravia.Three.Tests/`, `samples/Ravia.Samples.M10*/`, `tools/three-reference/`, `learn/src/content/docs/three/`, `learn/snippets/Ravia.Learn.Snippets/LaneF*Snippets.cs`, `.agents/skills/ravia-three/`, `doc/plans/m10*.plan.md` / `.review.md` (**gitignored, local-only: always written to the main checkout**, see §2.2), `doc/roadmap/three-api-coverage.md`, `doc/roadmap/milestones/m10.md`, and this file |
| **Shared Files (`F0` only, or integrator at merge)** | `RaviaUi.slnx`, `native/Cargo.toml`, `native/Cargo.lock`, `native/ravia_native/` (`Cargo.toml`, `ffi_three.rs`, `gpu/three_producer.rs`, viewport ABI files), `src/Ravia/Viewports/`, `src/Ravia.Gpu/` (viewport interop), `src/Ravia.Compiler/` (`<GpuViewport>` emitter), `tools/pack-nuget.sh`, `Makefile`, `learn/astro.config.mjs`, docfx config, `doc/roadmap/roadmap.md`, `doc/roadmap/progress.md` — see [architecture §12.2](../ravia-three-3d-roadmap.md#122-shared-files-outside-lane-f-touched-only-in-f0-or-by-the-integrator-at-merge-time) |
| **Off-Limits (Read-Only)** | Everything else, notably other lanes' owned paths (`src/Ravia.Controls/`, `src/Ravia.Host*/`, `src/Ravia.Bridge*/`, `src/Ravia.Cli/`, `src/Ravia.Web*/` outside `F7`) |
| **Master Docs** | [Architecture & rationale](../ravia-three-3d-roadmap.md) · [Milestone tracker `m10.md`](../milestones/m10.md) · [Roadmap §M10](../roadmap.md#m10--raviathree-threejs-compatible-3d-scene-graph--l) · [Lanes playbook](README.md) |

---

## 1. Step Queue & Checklist

One step = one worktree + one branch + one local merge into `main`. Steps run in this order: `F0` → `F1` → `F2` → (`F3a` ∥ `F3b`) → `F4` → `F5` → `F6` → `F7`.

- [ ] **`F0` — `M10.0` Pre-Wave sync & fork lock** (`lane/f-m10-0`, worktree `.worktrees/lane-f`)
  - Lock forks `T1`–`T13` with the user in `m10.md` §0. Settle `T13` (zero-layout-node 3D child components).
  - Empty projects + `native/ravia_three` crate + `three` Cargo feature and adapter; viewport ABI MSAA + native producer registration; `<GpuViewport>` gesture-registration emitter fix; `pack-nuget.sh` + `Makefile` `--features three`.
  - **Requires** no active Lane A or Lane B worktree (it touches their files).
- [ ] **`F1` — `M10a` Core scene graph, math & first pixels** (`lane/f-m10a`)
- [ ] **`F2` — `M10b` Lights, PBR, textures, shadows & environment** (`lane/f-m10b`)
- [ ] **`F3a` — `M10c` glTF & asset pipeline** (`lane/f-m10c`, worktree `.worktrees/lane-f`) — can run in parallel with `F3b`
- [ ] **`F3b` — `M10d` Raycasting, controls, pointer events, `<Html>`, 3D a11y** (`lane/f-m10d`, worktree `.worktrees/lane-f2`) — can run in parallel with `F3a`
- [ ] **`F4` — `M10e` Animation, skinning & instancing at scale** (`lane/f-m10e`)
- [ ] **`F5` — `M10f` Node materials/TSL, render targets & post-processing** (`lane/f-m10f`)
- [ ] **`F6` — `M10g` DX, docs & agent close-out** (`lane/f-m10g`)
- [ ] **`F7` — `M10h` Phase-2 Web (real-three.js adapter)** (`lane/f-m10h`)

Slice scope and "done when" live in [architecture §6](../ravia-three-3d-roadmap.md#6-milestones--slices). Per-step state and commits live in [`m10.md`](../milestones/m10.md).

---

## 2. Worktree Workflow Per Step

All commands run from the repo root `/Users/pawelr/work/RaviaUi` unless noted. The **main checkout is the integration desk**: nobody develops in it. It only receives serial merges, gate runs, and the user's push.

### 2.1 Start a step

```bash
git -C /Users/pawelr/work/RaviaUi status --short        # must print nothing (no one mid-merge)
git -C /Users/pawelr/work/RaviaUi worktree list          # check how many lanes are active (cap: 3 agents)
make worktree-add LANE=f BRANCH=lane/f-m10a              # creates .worktrees/lane-f from current main
```

For the parallel pair, use `LANE=f` for `F3a` and `LANE=f2` for `F3b` (`.worktrees/lane-f2`).

Then open a new agent session in `.worktrees/lane-f` and paste the step's prompt from §4.

### 2.2 While developing (inside the worktree)

- Edit only Lane F owned paths (`F0` may also edit the shared files listed above).
- Run **lane-scoped** checks only. No full `make ci` / `make aot-check` while other lanes are active:
  - `cargo fmt --manifest-path native/Cargo.toml --all -- --check`
  - `cargo clippy --manifest-path native/Cargo.toml -p ravia_three --all-targets -- -D warnings` (plus `-p ravia_native --features three` when the adapter changes)
  - `cargo test --manifest-path native/Cargo.toml -p ravia_three`
  - `make check-rust-mobile` (when native code changes)
  - `make test-lane PROJECT=tests/Ravia.Three.Tests/Ravia.Three.Tests.csproj FILTER=<Slice>`
- **Plans live outside git.** `doc/plans/` is gitignored, so a plan written inside the worktree would be deleted with it. Always write and read plans by absolute path in the main checkout: `/Users/pawelr/work/RaviaUi/doc/plans/m10*.plan.md` and `.review.md`. Lock decisions that must be versioned in `m10.md` §5 (tracked).
- Commit early on the branch (WIP commits are fine). Never use bare `git stash` (the stash stack is shared by all worktrees).
- Never drive the shared iOS Simulator or Android Emulator at the same moment as another lane. For Android, reuse a running emulator (`adb devices`) or start one with `make android-emu` (Vulkan `-gpu host`).

### 2.3 Finish a step (inside the worktree)

```bash
git rebase main                             # main is shared by all worktrees; picks up other lanes' merges
# re-run the lane-scoped checks above, then:
git status --short                          # clean; everything committed on lane/f-<slice>
```

Tick the step in §1 and update `m10.md` §2 on the branch.

### 2.4 Serial merge gate (main checkout, one merge at a time)

```bash
cd /Users/pawelr/work/RaviaUi
git status --short                          # must be clean
git merge --no-ff lane/f-m10a -m "feat(m10a): ..."
make ci
make aot-check
make docs
dotnet build-server shutdown
```

- **Gates green:** the user pushes (`git push origin main`), then clean up:
  ```bash
  make worktree-remove LANE=f
  git branch -d lane/f-m10a
  ```
- **Gates red:** fix in the worktree, commit, and merge again. If the broken merge must leave `main` first and nothing else has merged since, undo it with `git revert -m 1 HEAD` (safe for anyone else's work). Never `reset --hard` a shared `main`.
- **Another lane merged first:** rebase the Lane F branch onto `main` again (§2.3) before merging.
- **Parallel pair:** merge `F3a` or `F3b` (whichever finishes first), then rebase the other onto `main`, re-run its lane checks, and merge it.

### 2.5 Why this works with other agents on the same Mac

- Each step has its own working tree and branch, so agents never overwrite each other's files. They share only `.git` (and its stash stack).
- `main` changes only through the serial merge gate, so full gates always run uncontended against the true integration result.
- Lane F code lives in its own folders. The only cross-lane collision points are the shared files above, and only `F0` touches those by design.
- Conflicts that do happen are in append-style files (`RaviaUi.slnx`, `Cargo.lock`, `pack-nuget.sh`, `roadmap.md`). They're resolved at merge time by rebasing the later branch.

---

## 3. Rules While Other Lanes Are Active

1. **Cap:** at most 3 coding agents on one Mac in total (Lane F counts as one, or two during `F3a` ∥ `F3b`).
2. **`F0` timing:** start only when no Lane A or Lane B worktree is active, because `F0` edits `native/ravia_native` viewport ABI files and the `Ravia.Compiler` viewport emitter. Announce the shared-file list in the merge commit message.
3. **ABI discipline:** after `F0`, Lane F never changes `ElementNode`, `Style`, `FramePacket`, or viewport ABI structs. If a later step needs an ABI change, it becomes a mini Pre-Wave sync on `main` first.
4. **Native build isolation:** each worktree has its own `native/target/` (large on disk; remove worktrees promptly after merge).
5. **Progress files:** track work in this file and `m10.md` on the branch. `progress.md` and `roadmap.md` status lines are updated only at the merge gate (or by `session-handoff` on `main`).
6. **Samples:** every step ships runnable routes in `samples/Ravia.Samples.M10*` (+ `[RaviaPreview]`), named after the three.js example they port.
7. **Learn snippets:** put compile-checked snippets in `learn/snippets/Ravia.Learn.Snippets/LaneF<Step>Snippets.cs`.

---

## 4. Copy-Paste Agent Prompts

### `F0` Prompt (`M10.0` — Pre-Wave Sync & Fork Lock)

```text
You are working as the **Lane F (Ravia.Three 3D)** agent in an isolated git worktree of Ravia UI (`.worktrees/lane-f`, branch `lane/f-m10-0`). Other agents may be working concurrently in sibling worktrees on this same Mac.

Start by reading, in order:
1. AGENTS.md (and load `ravia-csharp`, `ravia-rust`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `implement-review-fix`)
2. doc/roadmap/ravia-three-3d-roadmap.md (whole file; §1 as-built, §5 forks, §6 M10.0, §12 layout)
3. doc/roadmap/milestones/m10.md and doc/roadmap/lanes/lane-f-3d-three.md
4. doc/plans/m3a-gpu-viewport.plan.md, src/Ravia/Viewports/IGpuViewport.cs, native/ravia_native/src/gpu/viewport.rs (ViewportProducer), native/ravia_native/src/abi_viewport.rs, src/Ravia.Compiler/**/RazorCodeEmitter.Viewport.cs

Plans: `doc/plans/` is gitignored. Write every plan/review file to `/Users/pawelr/work/RaviaUi/doc/plans/` (main checkout, absolute path) so it survives worktree removal; later prompts' `doc/plans/...` paths mean that folder too.

Lane boundaries for F0:
- F0 is the only Lane F step allowed to edit the shared files in lane-f-3d-three.md (slnx, native/Cargo.toml, ravia_native adapter + viewport ABI, src/Ravia/Viewports, src/Ravia.Gpu viewport interop, the GpuViewport compiler emitter, pack-nuget.sh, Makefile). Touch nothing else outside Lane F paths.
- Run lane-scoped checks only (see lane-f-3d-three.md §2.2). Do NOT run full `make ci` / `make aot-check` while sibling worktrees are active.

Workflow:
1. Present forks T1–T13 from m10.md §0 to me with the recommended option, and record my answers in m10.md §0/§5. For T13, investigate whether components can render zero ElementNodes and bind to a [CascadingParameter] parent; report findings.
2. Run `plan-critique-loop` to draft `doc/plans/m10-0-three-prewave-sync.plan.md` with a `plan-critic` on a **different model** than your session -> `.review.md`. Scope: empty projects/crate per §12, `three` Cargo feature + adapter skeleton, viewport MSAA (sample_count 4 + resolve), native producer registration (incl. headless + device-lost), GpuViewport gesture-registration emitter fix, pack-nuget.sh + Makefile `--features three`, T13 core change if needed. Lock closed decisions with me, pass `implementation-readiness-check` (GO), and STOP until I say implement.
3. After GO: implement with tests (0 B GC, <= 1,000 LOC per non-test file, zero warnings), run `fresh-context-review-loop` (dual-model) + `spec-auditor`, rebase onto main, tick F0 in lane-f-3d-three.md and m10.md, and report ready for the serial merge gate (lane-f-3d-three.md §2.4). Do not merge into main yourself unless I ask.
```

### `F1` Prompt (`M10a` — Core Scene Graph, Math & First Pixels)

```text
You are the **Lane F (Ravia.Three 3D)** agent in `.worktrees/lane-f` (branch `lane/f-m10a`; F0 is merged on main).

Read AGENTS.md, the skills listed in the F0 prompt, doc/roadmap/ravia-three-3d-roadmap.md (§3 API contract, §6 M10a, §9 verification, §12 layout), doc/roadmap/milestones/m10.md (locked forks), and doc/roadmap/lanes/lane-f-3d-three.md. Stay inside Lane F owned paths; lane-scoped checks only.

1. Run `plan-critique-loop` -> `doc/plans/m10a-three-core-scene-graph.plan.md` (contrasting-model plan-critic). Cover: math types (ported three.js test/unit math vectors), Object3D/Group/Scene/Mesh, Perspective/Orthographic cameras, BufferGeometry + Tier-1 primitive geometries, Basic/Normal/Depth materials, native SoA scene store + 1 flush/frame, WebGPURenderer (linear HDR + 4x MSAA + sRGB output, frustum culling, opaque/transparent sorting, Info), <ThreeView>/<ThreeCanvas> + Mesh/geometry/material elements, FrameLoop Demand/Always/Never, Dispose, the golden harness (tools/three-reference + perceptual diff), and `doc/roadmap/three-api-coverage.md`. Pass `implementation-readiness-check` (GO) and STOP for approval.
2. Implement; ship `samples/Ravia.Samples.M10` routes porting three.js "Creating a scene" and an R3F basic scene, runnable on macOS, iOS Simulator, and Android Emulator. Prove 0 B GC on a 1,000-mesh scene and 0.0% idle CPU in Demand mode, and measure the native binary size delta (T2).
3. Run `fresh-context-review-loop` + `spec-auditor`, rebase onto main, tick F1, and report ready for the serial merge gate.
```

### `F2` Prompt (`M10b` — Lights, PBR, Textures, Shadows & Environment)

```text
You are the **Lane F** agent in `.worktrees/lane-f` (branch `lane/f-m10b`; F1 merged). Read AGENTS.md, the Lane F docs (architecture §6 M10b, m10.md, lane-f-3d-three.md), and the F1 plan.

1. `plan-critique-loop` -> `doc/plans/m10b-three-lights-pbr-shadows.plan.md`: Lambert/Phong/Standard/Physical (Tier 1)/Toon/Matcap materials with all Tier-1 maps, Ambient/Hemisphere/Directional/Point/Spot lights (forward+ light lists for mobile), shadow maps (Basic/PCF/PCFSoft/VSM), Texture/TextureLoader (reuse Ravia decoders + caches)/CubeTextureLoader/DataTexture/CanvasTexture/VideoTexture, PMREMGenerator + HDRLoader + RoomEnvironment, Fog/FogExp2, all tone-mapping operators, WGSL ported from three.js shader chunks with MIT attribution. GO, then STOP.
2. Implement with ported `webgl_materials_*`, `webgl_shadowmap`, `webgl_lights_spotlight`, `webgl_materials_envmaps_hdr` samples + goldens; bounded, background-purged texture cache; 60 fps target with 4 shadowed lights on a mid-range Android device.
3. Review loop + spec-auditor, rebase, tick F2, report ready for merge.
```

### `F3a` Prompt (`M10c` — glTF & Asset Pipeline) — parallel with `F3b`

```text
You are the **Lane F (assets)** agent in `.worktrees/lane-f` (branch `lane/f-m10c`; F2 merged). A sibling Lane F agent works on M10d in `.worktrees/lane-f2`: edit ONLY `native/ravia_three/src/loaders/`, `src/Ravia.Three.Addons/Loaders/`, `src/Ravia.Three.Addons/Components/Gltf*`, loader tests (`tests/Ravia.Three.Tests/Loaders/`), sample routes prefixed `Loader`, and `LaneFW3aSnippets.cs`. Shared Lane F files (m10.md, this lane file, coverage matrix) are edited only to tick your own rows.

1. `plan-critique-loop` -> `doc/plans/m10c-three-gltf-assets.plan.md`: GLTFLoader (glTF 2.0 + GLB, background parsing, KHR_lights_punctual, KHR_materials_* Tier 1, KHR_texture_transform, KHR_mesh_quantization, EXT_meshopt_compression), KTX2Loader (ASTC/BC7/ETC2 via the existing compressed-texture path), asset:// + HttpClient sources, LoadingManager, <Gltf>/UseGltf with fallback content, ref-counted Dispose, <RaviaModel> build-time optimization. GO, then STOP.
2. Implement with Khronos DamagedHelmet/FlightHelmet/Sponza/Fox samples within the memory budget, no UI-thread blocking, and VRAM released on unmount.
3. Review loop + spec-auditor, rebase onto main (the sibling may have merged), tick F3a, report ready for merge.
```

### `F3b` Prompt (`M10d` — Interaction) — parallel with `F3a`

```text
You are the **Lane F (interaction)** agent in `.worktrees/lane-f2` (branch `lane/f-m10d`; F2 merged). A sibling Lane F agent works on M10c in `.worktrees/lane-f`: edit ONLY `native/ravia_three/src/bvh/`, `src/Ravia.Three/Core/Raycaster*`, `src/Ravia.Three/Components/` pointer-event plumbing, `src/Ravia.Three.Addons/Controls/`, `src/Ravia.Three.Addons/Components/{Html,Text,*Controls}*`, interaction tests (`tests/Ravia.Three.Tests/Interaction/`), sample routes prefixed `Interactive`, and `LaneFW3bSnippets.cs`.

1. `plan-critique-loop` -> `doc/plans/m10d-three-interaction.plan.md`: Raycaster (SetFromCamera, IntersectObject(s) with the target overload, Layers, thresholds) + native BVH, R3F-style pointer events on meshes via ComponentId static handlers, Orbit/Map/Trackball/Transform/Drag/PointerLock controls over Ravia gestures (pinch, pan, secondary-pan, wheel, keys), drei-style <Html> (projected .ravia overlays with optional occlusion) and SDF <Text> on Ravia's glyph atlas, 3D accessibility nodes. GO, then STOP.
2. Implement with `webgl_interactive_cubes`, an orbit model viewer with hover labels, and a TransformControls editor sample; 0 B GC during continuous pointer moves.
3. Review loop + spec-auditor, rebase onto main (the sibling may have merged), tick F3b, report ready for merge.
```

### `F4`–`F7` Prompts (short form)

```text
You are the **Lane F** agent in `.worktrees/lane-f` (branch `lane/f-<slice>`; all previous Lane F steps merged). Read AGENTS.md, the Lane F docs (architecture §6 for your slice, m10.md, lane-f-3d-three.md), and the previous Lane F plans.
1. Run `plan-critique-loop` -> `doc/plans/<plan from m10.md §1>` with a contrasting-model plan-critic, covering every bullet of your slice in architecture §6 and its "done when" examples. Pass `implementation-readiness-check` (GO) and STOP for approval.
2. Implement (0 B GC, <= 1,000 LOC, goldens vs three.js r186, runnable samples/Ravia.Samples.M10* routes).
3. Run `fresh-context-review-loop` + `spec-auditor`, rebase onto main, tick the step here and in m10.md, and report ready for the serial merge gate.
Slices: F4 = M10e (animation, skinning, instancing), F5 = M10f (NodeMaterial/TSL, render targets, post-processing), F6 = M10g (Learn guides, gallery, agent skill, Diagnostics inspector + MCP, Hot Reload, template), F7 = M10h (web viewport mount hooks + Ravia.Three.Web real-three.js adapter; F7 may also edit `src/Ravia.Web*/` mount-hook files listed in its plan).
```
