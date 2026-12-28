# Lane F — `Ravia.Three` 3D Scene Graph (`M10`)

| | |
|---|---|
| **Status** | 🟡 F3b-2 landed on local `main` as `2ca7b82` on 2026-12-16 with both approvals. F3a-2 landed as `40a6dc6` on 2026-12-20, F3a-3 as `8c7af3d` on 2026-12-22 and F3b-4 as `924bd1c` on 2026-12-24. See the [verification report](../../benchmarks/m10-lane-f-verification.md) for remaining qualification. |
| **Owned Paths (Read/Write)** | `native/ravia_three/`, `src/Ravia.Three/`, `src/Ravia.Three.Addons/`, `src/Ravia.Three.Analyzers/`, `src/Ravia.Three.Web/` (`F7`), `src/Ravia.Native.Three.*/`, `tests/Ravia.Three.Tests/`, `samples/Ravia.Samples.M10*/`, `tools/three-reference/`, `learn/src/content/docs/three/`, `learn/snippets/Ravia.Learn.Snippets/LaneF*` (widened from `LaneF*Snippets.cs` by the operator 2026-12-13), `.agents/skills/ravia-three/`, `doc/plans/m10*.plan.md` / `.review.md` (**gitignored, local-only: always written to the main checkout**, see §2.2), `doc/roadmap/three-api-coverage.md`, `doc/roadmap/milestones/m10.md`, and this file |
| **Shared Files (`F0` only, or integrator while landing on `main`)** | `RaviaUi.slnx`, `native/Cargo.toml`, `native/Cargo.lock`, `native/ravia_native/` (`Cargo.toml`, `ffi_three.rs`, `gpu/three_producer.rs`, viewport ABI files), `src/Ravia/Viewports/`, `src/Ravia.Gpu/` (viewport interop), `src/Ravia.Compiler/` (`<GpuViewport>` emitter), `tools/pack-nuget.sh`, `Makefile`, `learn/astro.config.mjs`, docfx config, `doc/roadmap/roadmap.md`, `doc/roadmap/progress.md` — see [architecture §12.2](../ravia-three-3d-roadmap.md#122-shared-files-outside-lane-f-touched-only-in-f0-or-by-the-integrator-at-merge-time) |
| **Off-Limits (Read-Only)** | Everything else, notably other lanes' owned paths (`src/Ravia.Controls/`, `src/Ravia.Host*/`, `src/Ravia.Bridge*/`, `src/Ravia.Cli/`, `src/Ravia.Web*/` outside `F7`) |
| **Master Docs** | [Architecture & rationale](../ravia-three-3d-roadmap.md) · [Milestone tracker `m10.md`](../milestones/m10.md) · [Roadmap §M10](../roadmap.md#m10--raviathree-threejs-compatible-3d-scene-graph--l) · [Lanes playbook](README.md) |

---

## 1. Step Queue & Checklist

One step = one worktree + one branch + two operator approvals (worktree result, then manual test on `main`) + one squashed commit on `main` (§2). Steps run in this order: `F0a` → `F0b` → `F1a` → `F1b-1` → `F1b-2` → `F1c` → `F2` → (`F3a` ∥ `F3b`) → `F4` → `F5` → `F6` → `F7`.

- [x] **`F0a` — `M10.0a` Pre-Wave sync: ABI & seams** (`lane/f-m10-0`, worktree `.worktrees/lane-f`) — committed on `main` as `48e150d` 2026-12-12 (dual-lens review + `spec-auditor` clear; both approvals)
  - Forks `T1`–`T13` locked 2026-12-12 (`m10.md` §0); `T13` needs no core change.
  - Viewport MSAA + native producer registration; `ravia_three` crate + `three` feature/adapter; `<GpuViewport>` gesture-registration fix + `OnSecondaryPan*`; empty projects + macOS M10 sample; `Makefile` three-feature gates.
  - **Requires** no active Lane A or Lane B worktree (it touches their files).
- [x] **`F0b` — `M10.0b` Pre-Wave sync: three flavour packaging** (`lane/f-m10-0b`, worktree `.worktrees/lane-f`) — implemented and reviewed 2026-12-12 (dual-lens review + `spec-auditor`, fixes in plan §16–§17); awaiting Approval 1
  - `native/target-three` flavour (`Directory.Build.targets`, Host.iOS/Android csprojs), `Ravia.Native.Three.<rid>`, `pack-nuget.sh --include-three`, M10 iOS/Android heads.
- [x] **`F1` — `M10a` Core scene graph, math & first pixels** — split into three steps 2026-12-13 (`m10.md` §5, L1); plan `m10a-three-core-scene-graph.plan.md`
  - [x] **`F1a`** — math, `Object3D`/`Scene`/`Mesh`, cameras, `BufferGeometry` + 15 primitives, Basic/Normal/Depth materials, ported three.js r186 tests + reference fixtures, `ProjectedWireframes` CPU sample, API coverage matrix (`lane/f-m10a`) — committed on `main` as `75f028d` 2026-12-13
  - [x] **`F1b`** — split (Q4, `m10a-three-core-scene-graph-delta-f1b.plan.md`):
    - [x] **`F1b-1`** — packed draw list + `submit`, HDR/MSAA targets + output pass, Basic/Normal materials, cull/sort, `WebGPURenderer` + `Info`, minimal `<ThreeView>`, r186 goldens, `CreatingAScene` macOS (`lane/f-m10a-b`) — committed on `main` as `f1a96a5` 2026-12-13
    - [x] **`F1b-2`** — Demand frame loop, F3 ladder, lifetime, `MeshDepthMaterial`, stress sample, iOS/Android, T2 size, idle CPU, Learn snippets + docfx (`lane/f-m10a-b2`) — committed on `main` as `214323b` 2026-12-13
  - [x] **`F1c`** — declarative layer (`<ThreeCanvas>`, R3F basic), gallery, Learn snippets (`lane/f-m10a-c`) — committed on `main` as `5b31c9d` 2026-12-13
- [x] **`F2` — `M10b` Lights, PBR, textures, shadows & environment** — completed through `f528821` under `m10b-three-lights-pbr-shadows.plan.md`. The [physical Android gate](../milestones/m10.md#61-physical-android-shadow-test) remains mandatory before F6/M10g.
  - [x] **`F2a`** — lights, lit materials, fog, tone mapping, declarative elements, `LightsMaterials` route, Learn page (`lane/f-m10b`) — committed on `main` as `47f9919` 2026-12-14 (both approvals)
  - [x] **`F2b`** — textures, UVs, Tier-1 maps, loaders, bounded texture cache (`lane/f-m10b-b`) — committed on `main` as `b2be307` 2026-12-14 (both approvals)
  - [x] **`F2c`** — shadow maps and `SpotLight.Map` (`lane/f-m10b-c`) — planning **GO** 2026-12-14 after plan-critic and readiness (`m10b-three-lights-pbr-shadows-delta-f2c.plan.md`, C1–C8). Implemented and reviewed. Both routes and the four-light workload verified on macOS NativeAOT, iOS Simulator and Android Emulator. Committed on `main` as `7f0e547` on 2026-12-15 after both approvals. Mandatory physical verification follows under F6.
  - [x] **`F2d`** — PMREM/HDR environments, `CanvasTexture`, `VideoTexture` and remaining maps landed on `main` as `f528821` on 2026-12-15 with both approvals. All 74 reference scenes passed. See `m10b-three-lights-pbr-shadows-delta-f2d.plan.md` §§18–22 for Android recovery, reviews, retries and landing evidence.
- [ ] **`F3a` — `M10c` glTF & asset pipeline** (`lane/f-m10c`, worktree `.worktrees/lane-f`) — can run in parallel with `F3b`
  - [x] F3a-1 document parsing, validation, package resolution and progress landed on main as `5024f78` on 2026-12-16 with both approvals.
  - [x] F3a-2 scene construction, materials, metadata and shared leases landed on route 31 in `40a6dc6`.
  - [x] Cross-feature checks for imported clones with exact and BVH picking, capture cancellation, disposal and return to idle passed on 2026-12-20 (`lane/f-m10c-x`, no defects). See the [verification report](../../benchmarks/m10-lane-f-verification.md#imported-clones-with-interaction).
  - [x] F3a-3 compressed textures landed on main as `8c7af3d` on 2026-12-22 with the ≤110 MiB phone gate still open — step 3a (precompressed KTX2: ASTC/BC7/ETC2/RGBA8, caps, uploads, `KTX2Loader`, glTF `KHR_texture_basisu`, route 32 KTX2) and step 3b (Basis Universal ETC1S/UASTC + Zstd, K17 arena bound). The CC0 SciFiHelmet replaced the local-only DamagedHelmet as the acceptance model on 2026-12-21 and is committed with its generator. It passes the host §11 check (5.33 MiB GPU, 0 B texture bytes retained). The ≤110 MiB phone gate misses on both phones. On the iPhone 13 it **misses** in some runs after a fresh install: 6 of 10 A/B runs on 2026-12-21, lifetime peak up to 111.8 MiB, with and without the review fixes ([A/B](../../benchmarks/m10-lane-f-verification.md#iphone-13-ab-both-builds-miss-on-a-fresh-install-current)); the earlier runs at 105.8–105.9 MiB passed. It misses on the Samsung SM-S936B: at least 289.6–290.3 MiB TOTAL PSS, of which about 155 is there without any 3D. The operator kept the Android gate open on 2026-12-21. A measurement of the 2D base on that phone put about 84 of the 154 MiB at the creation of the GPU surface; fixes there belong to Lanes A and D.
  - [x] F3a-4 declarative loading, optimization and gallery
    - [x] Part 1, `<Gltf Src>` and `UseGltf`, landed on `main` as `7934a71` on 2026-12-26 with both approvals. Checked on the iOS Simulator, the Android Emulator, the iPhone 13 and the Samsung SM-S936B; there the app sometimes hung after returning from the background, on pages without glTF too; fixed on `main` as `267ab81` on 2026-12-27. See the [verification report](../../benchmarks/m10-lane-f-verification.md#declarative-gltf-f3a-4-part-1).
    - [x] Part 2, the build-time model optimizer (`<RaviaModel Optimize>`, `tools/ravia-model`), landed on `main` as `9b3d9ab` on 2026-12-27 with both approvals. Windows and Linux builds were not checked; part 3 checked an optimized model on both phones. See the [verification report](../../benchmarks/m10-lane-f-verification.md#model-optimizer-f3a-4-part-2).
    - [x] Part 3, the gallery (route 34: SciFiHelmet, FlightHelmet and Fox, compared with three.js r186; for SciFiHelmet without the tangents of the file, which Ravia does not draw), landed on `main` as `b6d01a8` on 2026-12-27 with both approvals. Checked on the iPhone 13, the Samsung SM-S936B, the iOS Simulator and the Android Emulator. It also corrects glTF normal maps, which were lit upside down since F3a-2. Follow-up outside this slice: `OrbitControls` turn the camera to the target only with the first input, so it can jump then ([#16](https://github.com/ravia-ui/ravia/issues/16)). See the [verification report](../../benchmarks/m10-lane-f-verification.md#model-gallery-f3a-4-part-3).
  - [ ] M10c still needs the ≤110 MiB SciFiHelmet + HDR check on physical iOS and Android. Both missed on 2026-12-21; see [known issues](../known-issues-later.md#m10c-phone-memory-and-footprint-limits-2026-12-22). Measured again on 2026-12-25, the Samsung peaks at 232–239 MiB. The operator set an interim limit of 250 MiB there, and on the iPhone 13 a peak of 115 MiB and 100 MiB after loading (the settled value, decided 2026-12-27); 110 MiB stays the target on both ([numbers](../../benchmarks/m10-lane-f-verification.md#samsung-sm-s936b-current-2026-12-25)). Transmission and volume rendering moved to `M10f` (operator, 2026-12-26).
- [ ] **`F3b` — `M10d` Raycasting, controls, pointer events, `<Html>`, 3D a11y** (`lane/f-m10d`, worktree `.worktrees/lane-f2`) — can run in parallel with `F3a`
  - [x] F3b-1 camera rays, exact mesh hits and native BVH landed on main as `3879bcd` on 2026-12-16 with both approvals. Verified on macOS, iOS Simulator and Android Emulator.
  - [x] F3b-2 mesh pointer events, OrbitControls and MapControls landed on local `main` as `2ca7b82` on 2026-12-16 with both approvals. Interactive cubes (302) joins button picking (301).
  - [x] F3b-4 labels and accessibility landed on `main` as `924bd1c` on 2026-12-24 with both approvals. Checked on a Samsung and an iPhone with the final code; touch on the iPhone, VoiceOver and TalkBack were not checked. The crash when switching between two pages with input is fixed (2 MiB phone limit). See the [verification report](../../benchmarks/m10-lane-f-verification.md#labels-and-accessible-meshes-f3b-4).
  - [x] F3b-3 TrackballControls, DragControls, TransformControls and PointerLockControls (Editor, 304) landed on `main` as `d12e887` on 2026-12-25 with both approvals. Mouse capture was checked by hand on macOS. See the [verification report](../../benchmarks/m10-lane-f-verification.md#editor-and-mouse-capture-f3b-3).
  - [x] F3b-5 3D text (route 305), with plain `<Text>` inside a canvas, landed on `main` as `c7f6948` on 2026-12-25 with both approvals. Touch on the iPhone was not checked. See the [verification report](../../benchmarks/m10-lane-f-verification.md#3d-text-f3b-5).
- [ ] **`F4` — `M10e` Animation, skinning & instancing at scale** (`lane/f-m10e`)
  - [x] F4-0 Orbit, Map and Trackball controls face their target from the first frame, as three.js and drei do (issue #16). Landed on `main` as `517c49f` on 2026-12-28 with both approvals. See the [verification report](../../benchmarks/m10-lane-f-verification.md#camera-controls-face-their-target-issue-16).
  - [x] F4-1 `AnimationMixer`, clips and tracks, glTF clips (`GltfAsset.Animations`), `ThreeState.AddMixer`, `Motion` on 3D elements, M10 route 35. Landed on `main` as `37db440` on 2026-12-28 with both approvals. No complete `make aot-check` run passed: M2b missed its memory limit twice, every sample passed in at least one run, and the operator accepted that. Not run on phones or emulators. See the [verification report](../../benchmarks/m10-lane-f-verification.md#animation-f4-1).
- [ ] **`F5` — `M10f` Node materials/TSL, render targets, post-processing, and transmission and volume rendering for glTF** (`lane/f-m10f`)
- [ ] **`F6` — `M10g` DX, docs & agent close-out** (`lane/f-m10g`)
  - [ ] **Mandatory before F6 sign-off** — [physical mid-range Android shadow test](../milestones/m10.md#61-physical-android-shadow-test). Run when hardware is available. Record all three 60 s runs at ≥60 fps with four shadowed lights. On a valid miss ship TiledLighting and pass the same test.
  - [ ] **Mandatory before F6 sign-off** — [physical Android transparent underlay recovery](../milestones/m10.md#62-physical-android-transparent-underlay-recovery). Verify both Android hosts on capable Vulkan hardware. Opaque emulator evidence covers only the fallback.
- [ ] **`F7` — `M10h` Phase-2 Web (real-three.js adapter)** (`lane/f-m10h`)

Slice scope and "done when" live in [architecture §6](../ravia-three-3d-roadmap.md#6-milestones--slices). Per-step state and commits live in [`m10.md`](../milestones/m10.md).

---

## 2. Worktree Workflow Per Step

The operator pastes a step prompt (§4) into a new agent session **opened in the main checkout** `/Users/pawelr/work/RaviaUi`. **The step agent owns its worktree lifecycle:** it creates and names the worktree (§2.1), works only inside it (§2.2), and removes it after landing (§2.5). The **main checkout is the integration desk**: nobody develops in it. It receives **one pending slice at a time as uncommitted changes** for gates and the operator's manual testing, then the approved commit and the push.

Every step passes **two operator approvals**:

| Gate | Where | Operator approves | Then |
|---|---|---|---|
| **Approval 1 — worktree result** | `.worktrees/lane-f` (branch `lane/f-<slice>`) | The finished, reviewed slice (plan done, review loop `verdict: clear`, lane-scoped tests green) | The slice is squashed onto `main` **without committing** (§2.4) |
| **Approval 2 — manual test on `main`** | Main checkout (uncommitted changes) | Full gates are green and the app works when tested by hand | One commit on `main`, push, cleanup (§2.5) |

Agents never squash onto `main`, commit on `main`, or push without the matching approval in the operator's own words.

### 2.1 Start a step (the agent creates its own worktree)

**Naming is fixed per step**, so any session can tell which worktree and branch belong to which step:

| Step | Worktree path | Branch |
|---|---|---|
| `F0a` / `F0b` | `.worktrees/lane-f` | `lane/f-m10-0` / `lane/f-m10-0b` |
| `F1a` / `F1b-1` / `F1b-2` / `F1c` | `.worktrees/lane-f` | `lane/f-m10a` / `lane/f-m10a-b` / `lane/f-m10a-b2` / `lane/f-m10a-c` |
| `F2a` / `F2b` / `F2c` / `F2d` | `.worktrees/lane-f` | `lane/f-m10b` / `lane/f-m10b-b` / `lane/f-m10b-c` / `lane/f-m10b-d` |
| `F3a` | `.worktrees/lane-f` | `lane/f-m10c` |
| `F3b` (parallel) | `.worktrees/lane-f2` | `lane/f-m10d` |
| `F4` / `F5` / `F6` / `F7` | `.worktrees/lane-f` | `lane/f-m10e` / `lane/f-m10f` / `lane/f-m10g` / `lane/f-m10h` |
| Docs-only Lane F changes | `.worktrees/lane-f` | `lane/f-m10-<short-topic>` |

The agent runs these pre-flight checks from the main checkout:

```bash
cd /Users/pawelr/work/RaviaUi
git status --short                         # must print nothing: no slice pending on main
git worktree list                          # count active lanes (cap: 3 agents) and look for its own path
git branch --list 'lane/f*'                # leftover Lane F branches
```

- **Its path or branch already exists:**
  - If it's this step's own worktree from an earlier session (same branch), **resume** in it.
  - If it's a leftover from an *earlier* Lane F step, remove it only when the worktree is clean (`git -C <path> status --short` is empty) **and** its content is already on `main` (`git diff --stat main <branch>` is empty, or `git merge-base --is-ancestor <branch> main`). Then `git worktree remove <path>` and `git branch -D <branch>`.
  - Otherwise **STOP and ask the operator**. Never remove or edit a worktree that isn't `lane-f*`, and never one with uncommitted work.
- **Create it:**
  ```bash
  make worktree-add LANE=f BRANCH=lane/f-m10a      # → .worktrees/lane-f from current main (LANE=f2 for F3b)
  cd /Users/pawelr/work/RaviaUi/.worktrees/lane-f
  ```
- **Tell the operator** the worktree path and branch in the first progress message, and repeat them in the Approval 1 report.

### 2.2 While developing (inside the worktree)

- **Every edit and command happens inside the worktree** (absolute paths under `/Users/pawelr/work/RaviaUi/.worktrees/lane-f*/`). The session started in the main checkout, but the agent never edits files there, except `doc/plans/` (below) and the landing steps in §2.4–§2.5 after approvals.
- Edit only Lane F owned paths (`F0` may also edit the shared files listed above).
- Run **lane-scoped** checks only. No full `make ci` / `make aot-check` while other lanes are active:
  - `cargo fmt --manifest-path native/Cargo.toml --all -- --check`
  - `cargo clippy --manifest-path native/Cargo.toml -p ravia_three --all-targets -- -D warnings` (plus `-p ravia_native --features three` when the adapter changes)
  - `cargo test --manifest-path native/Cargo.toml -p ravia_three`
  - `make check-rust-mobile` (when native code changes)
  - `make test-lane PROJECT=tests/Ravia.Three.Tests/Ravia.Three.Tests.csproj FILTER=<Slice>`
- **Plans live outside git.** `doc/plans/` is gitignored, so a plan written inside the worktree would be deleted with it. Always write and read plans by absolute path in the main checkout: `/Users/pawelr/work/RaviaUi/doc/plans/m10*.plan.md` and `.review.md`. Lock decisions that must be versioned in `m10.md` §5 (tracked).
- Commit on the branch as often as useful. These are **checkpoint commits only**: they're squashed into one commit on `main` at the end. Never use bare `git stash` (the stash stack is shared by all worktrees).
- Never drive the shared iOS Simulator or Android Emulator at the same moment as another lane. For Android, reuse a running emulator (`adb devices`) or start one with `make android-emu` (Vulkan `-gpu host`).

### 2.3 Finish a step (inside the worktree) → ask for Approval 1

```bash
git rebase main                             # main is shared by all worktrees; picks up other lanes' commits
# re-run the lane-scoped checks above, then:
git status --short                          # clean; everything committed on lane/f-<slice>
git diff --stat main...HEAD                 # the change set the operator is approving
```

Tick the step in §1 and update `m10.md` §2 on the branch. Then report to the operator: what the slice does, the diff stat, test results, and the sample routes to try. **Wait for Approval 1.**

### 2.4 After Approval 1: put the slice on `main`, uncommitted

```bash
cd /Users/pawelr/work/RaviaUi
git status --short                          # must be clean: only one slice may be pending on main
git merge --squash lane/f-m10a              # 3-way merge into the index + working tree, NO commit
git diff --cached --stat                    # what is now pending on main
make ci
make aot-check
make docs
dotnet build-server shutdown
```

Report the gate results and how to test by hand (sample project and routes, devices). Then the operator tests on `main`.

- **Small fixes found while testing** go directly into `main`'s working tree (still uncommitted). Bigger fixes go back to the worktree: fix, re-run lane checks, then unstage the slice (rejection steps below) and squash again.
- **Gates red:** same as a bigger fix. Nothing has been committed, so there's nothing to revert.
- **Operator rejects the slice:** remove exactly the pending changes, never `reset --hard` or `git stash`:
  ```bash
  git diff --cached --name-only -z | xargs -0 git restore --source=HEAD --staged --worktree --
  git status --short                        # if any paths remain (unstaged edits made during testing), restore them by name too
  ```
  Paths that the slice added are deleted by the restore, because they aren't in `HEAD`.
- **While a slice is pending, no other lane lands on `main`.** Other agents keep working in their worktrees. They can't see the pending slice until it's committed.

### 2.5 After Approval 2: commit, push, clean up (the agent removes its own worktree)

```bash
cd /Users/pawelr/work/RaviaUi
git status --short                          # must list only the slice (+ approved testing fixes)
git add -A
git commit -m "feat(m10a): <summary>" -m "<details>" -m "Co-Authored-By: ..."
git push origin main                        # only when the operator says to push

# cleanup: only the worktree/branch this agent created in §2.1, only after proving it is on main
git -C .worktrees/lane-f status --short     # must be empty
git diff --stat main lane/f-m10a            # must be empty (same content as the commit on main)
make worktree-remove LANE=f                 # LANE=f2 for F3b
git branch -D lane/f-m10a                   # -D: a squashed branch isn't an ancestor of main
git worktree prune
```

If either check isn't empty (for example, a testing fix made on `main` that the branch lacks), compare the difference with `git diff main lane/f-<slice>`. Remove the worktree only when everything on the branch is also on `main`; otherwise ask the operator.

Record the commit hash in `m10.md` §1/§2 (in the next step's branch, or by `session-handoff` on `main`).

- **Parallel pair:** land `F3a` or `F3b` (whichever is approved first) through §2.4–§2.5. Only after its commit, rebase the other branch onto `main`, re-run its lane checks, ask for its Approval 1, and land it the same way.

### 2.6 Why this works with other agents on the same Mac

- Each step has its own working tree and branch, so agents never overwrite each other's files. They share only `.git` (and its stash stack).
- `main` holds at most one pending slice, so the operator's manual test and the full gates see exactly that slice on top of committed `main`. Nothing reaches history before Approval 2.
- One squashed commit per slice keeps `main` history readable (one commit = one approved slice), while the worktree branch keeps the detailed checkpoints until cleanup.
- Lane F code lives in its own folders. The only cross-lane collision points are the shared files above, and only `F0` touches those by design. Conflicts there are resolved by rebasing the worktree branch onto `main` before Approval 1.

---

## 3. Rules While Other Lanes Are Active

1. **Cap:** at most 3 coding agents on one Mac in total (Lane F counts as one, or two during `F3a` ∥ `F3b`).
2. **`F0` timing:** start only when no Lane A or Lane B worktree is active, because `F0` edits `native/ravia_native` viewport ABI files and the `Ravia.Compiler` viewport emitter. List the shared files in the slice's commit message.
3. **ABI discipline:** after `F0`, Lane F never changes `ElementNode`, `Style`, `FramePacket`, or viewport ABI structs. If a later step needs an ABI change, it becomes a mini Pre-Wave sync on `main` first.
4. **Native build isolation:** each worktree has its own `native/target/` (large on disk; remove worktrees promptly after the slice's commit on `main`).
5. **Progress files:** track work in this file and `m10.md` on the branch. `progress.md` and `roadmap.md` status lines are updated only while the slice is pending on `main` (before Approval 2) or by `session-handoff` on `main`.
6. **Samples:** every step ships runnable routes in `samples/Ravia.Samples.M10*` (+ `[RaviaPreview]`), named after the three.js example they port.
7. **Learn snippets:** put compile-checked snippets in `learn/snippets/Ravia.Learn.Snippets/LaneF<Step>Snippets.cs`.

---

## 4. Copy-Paste Agent Prompts

### `F0` Prompt (`M10.0` — Pre-Wave Sync & Fork Lock)

```text
You are working as the **Lane F (Ravia.Three 3D)** agent of Ravia UI. Other agents may be working concurrently in sibling worktrees on this same Mac.

Worktree lifecycle: this session starts in the main checkout `/Users/pawelr/work/RaviaUi`. Create your own worktree per lane-f-3d-three.md §2.1 (pre-flight checks, then `make worktree-add LANE=f BRANCH=lane/f-m10-0`), work only inside `.worktrees/lane-f`, tell me the path and branch, and remove it yourself per §2.5 after my Approval 2.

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
3. After GO: implement with tests (0 B GC, <= 1,000 LOC per non-test file, zero warnings), run `fresh-context-review-loop` (dual-model) + `spec-auditor`, rebase onto main, tick F0 in lane-f-3d-three.md and m10.md, and report for Approval 1 (lane-f-3d-three.md §2.3). Never squash onto main, commit on main, or push yourself: landing follows §2.4–§2.5 and only after my explicit approvals.
```

### `F1` Prompt (`M10a` — Core Scene Graph, Math & First Pixels)

`F1` was split into `F1a`/`F1b`/`F1c` (L1). The prompt below started `F1a` and produced the shared plan; `F1b` and `F1c` each start with a `plan-delta` against that plan (Part II §12/§13), using the `F1b`/`F1c` prompts after it.

```text
You are the **Lane F (Ravia.Three 3D)** agent (F0 is committed on main). Worktree lifecycle: this session starts in the main checkout `/Users/pawelr/work/RaviaUi`. Create your own worktree per lane-f-3d-three.md §2.1 (pre-flight checks, then `make worktree-add LANE=f BRANCH=lane/f-m10a`), work only inside `.worktrees/lane-f`, tell me the path and branch, and remove it yourself per §2.5 after my Approval 2.

Read AGENTS.md, the skills listed in the F0 prompt, doc/roadmap/ravia-three-3d-roadmap.md (§3 API contract, §6 M10a, §9 verification, §12 layout), doc/roadmap/milestones/m10.md (locked forks), and doc/roadmap/lanes/lane-f-3d-three.md. Stay inside Lane F owned paths; lane-scoped checks only.

1. Run `plan-critique-loop` -> `doc/plans/m10a-three-core-scene-graph.plan.md` (contrasting-model plan-critic). Cover: math types (ported three.js test/unit math vectors), Object3D/Group/Scene/Mesh, Perspective/Orthographic cameras, BufferGeometry + Tier-1 primitive geometries, Basic/Normal/Depth materials, native SoA scene store + 1 flush/frame, WebGPURenderer (linear HDR + 4x MSAA + sRGB output, frustum culling, opaque/transparent sorting, Info), <ThreeView>/<ThreeCanvas> + Mesh/geometry/material elements, FrameLoop Demand/Always/Never, Dispose, the golden harness (tools/three-reference + perceptual diff), and `doc/roadmap/three-api-coverage.md`. Pass `implementation-readiness-check` (GO) and STOP for approval.
2. Implement; ship `samples/Ravia.Samples.M10` routes porting three.js "Creating a scene" and an R3F basic scene, runnable on macOS, iOS Simulator, and Android Emulator. Prove 0 B GC on a 1,000-mesh scene and 0.0% idle CPU in Demand mode, and measure the native binary size delta (T2).
3. Run `fresh-context-review-loop` + `spec-auditor`, rebase onto main, tick F1, and report for Approval 1 (lane-f-3d-three.md §2.3). Never land on main without my approvals.
```

### `F1b` Prompt (`M10a` part 2 — Native Renderer & First Pixels)

```text
You are the **Lane F (Ravia.Three 3D)** agent (F1a is committed on main). Create your own worktree per lane-f-3d-three.md §2.1 (`make worktree-add LANE=f BRANCH=lane/f-m10a-b`), work only inside `.worktrees/lane-f`, tell me the path and branch, and remove it yourself per §2.5 after my Approval 2. Read AGENTS.md, m10.md (§0 forks, §5 L1–L4), and doc/plans/m10a-three-core-scene-graph.plan.md (Part I as-built, Part II §12).

1. Run `plan-delta` for F1b against the F1 plan (native packed draw list + single flush per frame, WebGPU renderer with HDR + MSAA + sRGB, culling, sorting, Info, <ThreeView>, FrameLoop Demand/Always/Never, Dispose, F3 memory ladder per L4, golden harness via puppeteer-core in-page readback, Learn snippets + csproj grant request). Pass `implementation-readiness-check` (GO) and STOP for approval.
2. Implement; port three.js "Creating a scene" as an M10 route on macOS, iOS Simulator and Android Emulator. Prove 0 B GC on a 1,000-mesh scene, 0.0% idle CPU in Demand mode, and measure the native size delta (T2).
3. Run `fresh-context-review-loop` + `spec-auditor`, rebase onto main, tick F1b, and report for Approval 1. Never land on main without my approvals.
```

### `F1c` Prompt (`M10a` part 3 — Declarative Layer)

```text
You are the **Lane F** agent (F1b is committed on main). Worktree `make worktree-add LANE=f BRANCH=lane/f-m10a-c` per §2.1. Read the F1 plan Part II §13. Run `plan-delta` for F1c (compiler spike first, <ThreeCanvas> + mesh/geometry/material elements in Ravia.Three.Components, T13 cascade of Object3D, R3F basic scene route, gallery, Learn pages), pass readiness (GO), STOP for approval, implement, review, rebase, tick F1c and report for Approval 1.
```

### `F2` Prompt (`M10b` — Lights, PBR, Textures, Shadows & Environment)

```text
You are the **Lane F** agent (F1 committed on main). Worktree lifecycle: this session starts in the main checkout `/Users/pawelr/work/RaviaUi`. Create your own worktree per lane-f-3d-three.md §2.1 (pre-flight checks, then `make worktree-add LANE=f BRANCH=lane/f-m10b`), work only inside `.worktrees/lane-f`, tell me the path and branch, and remove it yourself per §2.5 after my Approval 2. Read AGENTS.md, the Lane F docs (architecture §6 M10b, m10.md, lane-f-3d-three.md), and the F1 plan.

1. `plan-critique-loop` -> `doc/plans/m10b-three-lights-pbr-shadows.plan.md`: Lambert/Phong/Standard/Physical (Tier 1)/Toon/Matcap materials with all Tier-1 maps, Ambient/Hemisphere/Directional/Point/Spot lights (forward+ light lists for mobile), shadow maps (Basic/PCF/PCFSoft/VSM), Texture/TextureLoader (reuse Ravia decoders + caches)/CubeTextureLoader/DataTexture/CanvasTexture/VideoTexture, PMREMGenerator + HDRLoader + RoomEnvironment, Fog/FogExp2, all tone-mapping operators, WGSL ported from three.js shader chunks with MIT attribution. GO, then STOP.
2. Implement with ported `webgl_materials_*`, `webgl_shadowmap`, `webgl_lights_spotlight`, `webgl_materials_envmaps_hdr` samples + goldens; bounded, background-purged texture cache; ship the four-light benchmark. Verify mobile function on iOS Simulator and Android Emulator. Carry physical L2/C5 as pending in m10.md §6 until measured, mandatory before F6 closes.
3. Review loop + spec-auditor, rebase, tick F2, report for Approval 1 (§2.3).
```

### `F3a` Prompt (`M10c` — glTF & Asset Pipeline) — parallel with `F3b`

```text
You are the **Lane F (assets)** agent (F2 committed on main). Worktree lifecycle: this session starts in the main checkout `/Users/pawelr/work/RaviaUi`. Create your own worktree per lane-f-3d-three.md §2.1 (pre-flight checks, then `make worktree-add LANE=f BRANCH=lane/f-m10c`), work only inside `.worktrees/lane-f`, tell me the path and branch, and remove it yourself per §2.5 after my Approval 2. A sibling Lane F agent works on M10d in `.worktrees/lane-f2` (never touch it): edit ONLY `native/ravia_three/src/loaders/`, `src/Ravia.Three.Addons/Loaders/`, `src/Ravia.Three.Addons/Components/Gltf*`, loader tests (`tests/Ravia.Three.Tests/Loaders/`), sample routes prefixed `Loader`, and `LaneFW3aSnippets.cs`. Shared Lane F files (m10.md, this lane file, coverage matrix) are edited only to tick your own rows.

1. `plan-critique-loop` -> `doc/plans/m10c-three-gltf-assets.plan.md`: GLTFLoader (glTF 2.0 + GLB, background parsing, KHR_lights_punctual, KHR_materials_* Tier 1, KHR_texture_transform, KHR_mesh_quantization, EXT_meshopt_compression), KTX2Loader (ASTC/BC7/ETC2 via the existing compressed-texture path), asset:// + HttpClient sources, LoadingManager, <Gltf>/UseGltf with fallback content, ref-counted Dispose, <RaviaModel> build-time optimization. GO, then STOP.
2. Implement with Khronos SciFiHelmet/FlightHelmet/Sponza/Fox samples within the memory budget, no UI-thread blocking, and VRAM released on unmount.
3. Review loop + spec-auditor, rebase onto main (the sibling may have landed), tick F3a, report for Approval 1 (§2.3). Only one of F3a/F3b may be pending on main at a time.
```

### `F3b` Prompt (`M10d` — Interaction) — parallel with `F3a`

```text
You are the **Lane F (interaction)** agent (F2 committed on main). Worktree lifecycle: this session starts in the main checkout `/Users/pawelr/work/RaviaUi`. Create your own worktree per lane-f-3d-three.md §2.1 (pre-flight checks, then `make worktree-add LANE=f2 BRANCH=lane/f-m10d`), work only inside `.worktrees/lane-f2`, tell me the path and branch, and remove it yourself per §2.5 after my Approval 2. A sibling Lane F agent works on M10c in `.worktrees/lane-f` (never touch it): edit ONLY `native/ravia_three/src/bvh/`, `src/Ravia.Three/Core/Raycaster*`, `src/Ravia.Three/Components/` pointer-event plumbing, `src/Ravia.Three.Addons/Controls/`, `src/Ravia.Three.Addons/Components/{Html,Text,*Controls}*`, interaction tests (`tests/Ravia.Three.Tests/Interaction/`), sample routes prefixed `Interactive`, and `LaneFW3bSnippets.cs`.

1. `plan-critique-loop` -> `doc/plans/m10d-three-interaction.plan.md`: Raycaster (SetFromCamera, IntersectObject(s) with the target overload, Layers, thresholds) + native BVH, R3F-style pointer events on meshes via ComponentId static handlers, Orbit/Map/Trackball/Transform/Drag/PointerLock controls over Ravia gestures (pinch, pan, secondary-pan, wheel, keys), drei-style <Html> (projected .ravia overlays with optional occlusion) and SDF <Text> on Ravia's glyph atlas, 3D accessibility nodes. GO, then STOP.
2. Implement with `webgl_interactive_cubes`, an orbit model viewer with hover labels, and a TransformControls editor sample; 0 B GC during continuous pointer moves.
3. Review loop + spec-auditor, rebase onto main (the sibling may have landed), tick F3b, report for Approval 1 (§2.3). Only one of F3a/F3b may be pending on main at a time.
```

### `F4`–`F7` Prompts (short form)

```text
You are the **Lane F** agent (all previous Lane F steps committed on main). Worktree lifecycle: this session starts in the main checkout `/Users/pawelr/work/RaviaUi`. Create your own worktree per lane-f-3d-three.md §2.1 (pre-flight checks, then `make worktree-add LANE=f BRANCH=lane/f-<slice> (names in lane-f-3d-three.md §2.1)`), work only inside `.worktrees/lane-f`, tell me the path and branch, and remove it yourself per §2.5 after my Approval 2. Read AGENTS.md, the Lane F docs (architecture §6 for your slice, m10.md, lane-f-3d-three.md), and the previous Lane F plans.
1. Run `plan-critique-loop` -> `doc/plans/<plan from m10.md §1>` with a contrasting-model plan-critic, covering every bullet of your slice in architecture §6 and its "done when" examples. Pass `implementation-readiness-check` (GO) and STOP for approval.
2. Implement (0 B GC, <= 1,000 LOC, goldens vs three.js r186, runnable samples/Ravia.Samples.M10* routes).
3. Run `fresh-context-review-loop` + `spec-auditor`, rebase onto main, tick the step here and in m10.md, and report for Approval 1 (§2.3). Never land on main without my approvals.
For F6 include both mandatory physical Android tests in m10.md §§6.1–6.2. Require measured evidence before sign-off.
Slices: F4 = M10e (animation, skinning, instancing), F5 = M10f (NodeMaterial/TSL, render targets, post-processing), F6 = M10g (Learn guides, gallery, agent skill, Diagnostics inspector + MCP, Hot Reload, template), F7 = M10h (web viewport mount hooks + Ravia.Three.Web real-three.js adapter; F7 may also edit `src/Ravia.Web*/` mount-hook files listed in its plan).
```
