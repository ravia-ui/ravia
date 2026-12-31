# Ravia UI — Multi-Agent Parallel Swimlanes Playbook (Single-Mac Workflow)

This directory coordinates **2–3 concurrent AI agents working simultaneously on one Apple Silicon Mac** toward Flutter-equivalent cross-platform production parity ([`../flutter-parity-parallel-roadmap.md`](../flutter-parity-parallel-roadmap.md)).

---

## 1. Before Launching Any Parallel Wave

1. **Ensure `main` is clean and committed** (verify the recorded predecessor and that `.worktrees/` is ignored), and ensure GitHub HTTPS credential helper is active (`gh auth setup-git`).
2. **Pre-Wave Sync Check (5–15 min on `main` only when needed):**
   - If a wave needs a new `ElementNode` / `Style` C-ABI field or a brand-new `src/Ravia.<Package>/Ravia.<Package>.csproj` project entry in `RaviaUi.slnx`, land that empty header/project stub on `main` *before* branching worktrees so parallel branches never conflict on `RaviaUi.slnx` or C-ABI struct layouts.
3. **Pick 2–3 Lanes (`Lanes A–E`) for Concurrent Execution:**
   - **Recommended hardware cap on 1 Mac:** **2 to 3 simultaneous coding agents across `Lanes A–E`** (e.g., `Lane C` + `Lane D` + `Lane E` for `Wave 1` `M6d` stabilization, followed by `Lane A` + `Lane B` for `Wave 1` `M7` start). Running 4–5 full Roslyn + Cargo build trees simultaneously contends for RAM and SSD I/O.
   - **Separate Tracks (`Lane F`, `Lane G`, `Lane H`):** `Lane F` (`M10` `Ravia.Three`) is isolated inside `Ravia.Three*` / `native/ravia_three/` on an independent model track; **`Lane G` (`M9a` Windows)** runs on a dedicated Windows machine; **`Lane H` (`M9b` Linux)** runs on a dedicated Linux machine—**exclude all three when planning single-Mac `Lanes A–E` waves.**

---

## M9 integration windows

[M9 checklist and evidence](../milestones/m9.md) · [Architecture reading assignments](../design/README.md#m9). Keep the numbered M15–M19 waves and Lane F unchanged. These are additional bookings for existing lanes, within the same three-agent Mac limit. Wave 9 still means M16.

| When | Mac work | Dedicated machines |
|---|---|---|
| During M15 | Read-only contract inventory when capacity permits. Protect D8a/E8a, B8c migration and E8b close. | Inventory both ARM64 machines. Keep x64 pending until each machine arrives. |
| Immediately after verified M15f.2 / E8b | Coordinator runs M9.0 alone and records the sync revision. | Prepare conformance runners. |
| After verified M9.0 | A/M9.1A ∥ D/M9.1D ∥ E/M9.1E. Integrate in A → D → E order and verify the combined base serially. | No G1 or H1 from a sibling branch. |
| After recorded M9.1 | Coordinator and D/E [reassess M9c](../milestones/m9.md#m9c-reassessment), then M16.0 → Wave 9A. | Start G-arm64 and H-arm64. Each x64 queue can join as soon as its machine is available. |
| After verified 9A | E/M9c.1 ∥ D/M9c.2. Merge in that order and verify both before 9B. | G and H continue independently. |
| After both plugin slices | 9B → 9C → 9D. | G and H continue independently. |
| After verified 9D | E/M9c.3 with D support → 9E → E9c → M17–M19. | Consume verified plugin tooling when available. |
| After G5 and H4 on both architectures plus M9c.3 | Coordinator schedules M9d at a serial integration boundary. | Verify the same integrated revision on each RID. |

Use the [M9 handoff record](../milestones/m9.md#3-order-and-next-step) to select the next base. The M9c windows remain in force unless the coordinator records an approved revision and updates all affected prompts. If a shared gate fails, repair it before launching its successors. Preserve the three-agent limit by running fewer siblings at once if needed. No Windows/Linux evidence is required for M9.1, M9c or M16–M19. F retains Three ownership.

Only the coordinator edits the root solution, shared Cargo manifests, global MSBuild wiring, aggregate pack scripts and roadmap status during integration. A owns shared ABI and GPU code, D owns host and bridge contracts, E owns resolver, build modules, CNG and templates. G/H request shared changes from these owners with a failing contract case. ARM64 leads each OS and owns shared implementation until a specific task is delegated. Use separate branches per concurrent checkout.

---

### Desktop machine queues

G and H are OS contracts. G1–G5 and H1–H4 remain feature steps. Use the machine-specific prompt below for each checkout. ARM64 machines are available now. During M15 and before M9.1, restrict them to preparation. Use x64 for the future 64-bit Intel/AMD machines.

| Queue | Availability | Work after M9.1 |
|---|---|---|
| [G-arm64](lane-g-arm64-windows.md) | Ready on `M9.1` (`26b2c00`) | Implement all [Windows steps](lane-g-windows-host.md), integrate shared changes and verify win-arm64. |
| [H-arm64](lane-h-arm64-linux.md) | Ready on `M9.1` (`26b2c00`) | Implement all [Linux steps](lane-h-linux-host.md), including Wayland and X11, and verify linux-arm64. |
| [G-x64](lane-g-x64-windows.md) | Awaiting hardware | Join Windows at the latest verified shared revision, take delegated tasks and verify win-x64. |
| [H-x64](lane-h-x64-linux.md) | Awaiting hardware | Join Linux at the latest verified shared revision, take delegated tasks and verify linux-x64. |

If x64 joins before the first OS merge, start with its toolchain and ABI checks from M9.1. Otherwise replay landed steps before claiming coverage. Each OS lead records base, file ownership and results in its parent page. A late machine never requires a second host implementation.

### Coordinator launch prompt

```text
Read AGENTS.md, doc/roadmap/milestones/m9.md §3 and the M9 guide assignments in doc/roadmap/design/README.md.
Check the last verified main revision, gate evidence and current worktrees. Select only the next released step.
After E8b run M9.0 alone. Freeze D1–D5, independent fixtures and write boundaries. Record the verified SHA.
After all three M9.1 slices integrate serially, record the combined proof and release G-arm64 and H-arm64. Add each x64 queue when its hardware arrives.
Before M16.0 review the four M9 risks in doc/roadmap/design/README.md with D/E. Record the M9c reassessment in M9 §5 even if unchanged. Keep the following defaults until any approved change is reflected in the schedule and prompts.
After 9A schedule M9c.1 and M9c.2 together. Verify their joint result before 9B. After 9D schedule M9c.3 before 9E.
Record pending device evidence per RID. Schedule M9d only when G5 and H4 have native evidence for all four RIDs and M9c.3 is verified.
Follow the planning, review and serial merge rules below. Never infer permission to merge or push from a schedule.
```

---

## 1.4 Live Parallel Wave Roadmap (`Lanes A–E`)

*(Track and execute waves in this order; independent `Lane F` is excluded.)*

| Wave | Status | Lane A (`ravia_native`/Images) | Lane B (`Compiler`/`LSP`/`Web`) | Lane C (`Controls`/`Navigation`) | Lane D (`Hosts`/`Bridges`/Plugins) | Lane E (`Cli`/`Diagnostics`/Templates) |
| :--- | :---: | :--- | :--- | :--- | :--- | :--- |
| **Wave 1 (`M6d` + `M7`)** | ✅ Done | **`A1`** OS Font Fallback (`716f3a7`) | **`B1`** CLDR `l10n` Codegen (`ddf6a41`) | **`C1`** Undo/Redo, UAX #29 & `<ErrorBoundary>` (`a2f7fcb`) | **`D1`** Mobile Multiline IME & Android Notifications (`a2f7fcb`) | **`E1`** `<RaviaIcon>`/Splash SVG & Golden Font (`a2f7fcb`) |
| **Wave 2 (`M7` + `M8`)** | ✅ Done | **`A2`** Unicode BiDi/RTL & Per-Side Borders (`0d57232`) | **`B2`** `@typeparam` Generics & RTL Tokens (`0d57232`) | **`C2`** Slivers, Tabs, Radio, RangeSlider & TimePicker (`f8df7ea`) | **`D2`** Core Bridges, `IBiometrics`, Multi-Window & A11y v2 (`f8df7ea`) | **`E2`** `ravia doctor` & `ravia package macos` (`f8df7ea`) |
| **Wave 3A (`M7d` + `M8b`)** | ✅ Done | **`A3a`+`A3b`** Vector `<Canvas>`, Animated Images & `Ravia.Lottie` (`7a4ac5b`) | **`B3a`+`B3b`** `Ravia.Web` HTML & `Ravia.WebGpu` (`7a4ac5b`) | — | — | — |
| **Wave 3B.1 (`M8a`/`M8d`)** | ✅ Done | — | — | **`C3a`** Generic Pickers, Trees, Chips, Accordion & Menus (`a7289eb`) | — | **`E3a`** `ravia run --watch` Unified Hot-Reload CLI (`a7289eb`) |
| **Wave 3B.2 (`M8a`/`M8c`)** | ✅ Done | — | — | **`C3b`** Interactive Lists, `<InteractiveViewer>` & `<DataGrid>` v2 (`a7f9c4b`) | **`D3a`** `Ravia.Audio`, `Ravia.Camera` Capture & `Ravia.WebView` (`a7f9c4b`) | — |
| **Wave 3B.3 (`M8` Billing/Push/Profilers + `M11a.1`)** | ✅ Done | — | **`B4` (`M11a.1`)** `@page` Typed Router, `Routes.*` & `RAV061` (`fbe8df2`) ✅ | — | **`D3b`** `Ravia.Billing` + `Push` + Android `.aar` Auto-Build (`fbe8df2`) ✅ | **`E3b`** IDE Profilers, On-Device `#if DEBUG` Dev Menu / `0 B GC` Perf Pill, `learn/llms.txt`, `analyze-size` & OS Dialog E2E (`fbe8df2`) ✅ |
| **Wave 4A (`M8` Close `D3c` + `M11` Expo DX — Part 1)** | ✅ Done | **`A4` (`M11d`)** Zero-GC `<Image ThumbHash BlurHash TransitionMs>` (`e4d1340`) ✅ | — | — | **`D3c`** `IRestorationState`, `IBackgroundTasks`, `RaviaView`, Android `MediaSession`, Sentry hook (`e4d1340`, closes `M8`) ✅ | **`E4a` (`M11b`)** Zero-`Platforms/` CNG & `<RaviaPermission>` / `<RaviaDeepLink>` (`RAV060`) (`e4d1340`) ✅ |
| **Wave 4B (`M11` Expo DX — Part 2)** | ✅ Done | — | **`B5` (`M11e.1`)** `[RaviaNativeModule]` Swift/Kotlin Marshal & Stub Codegen (`23cd3cb`) ✅ | **`C4` (`M11a.2`)** `<Link>`/`<NavLink>` & `UseUniversalLinks()` (`23cd3cb`) ✅ | **`D4a` (`M11c`)** `Ravia.WebView` v1.1 (`ravia-asset://`, 1-shot occlusion snapshot & `JsonTypeInfo<T>` RPC, `23cd3cb`) ✅ | — |
| **Wave 4C (`M11` Expo DX — Part 3)** | ✅ Done | — | — | — | **`D4b` (`M11e.2`)** SwiftUI/Compose `NativeViewAdapter<TProps>` (`c38e345`) ✅ | **`E4b` (`M11f`)** `ravia add`, `ravia package ios\|android`, `.well-known`, `ravia plugin codegen` & LAN Wi-Fi QR Pairing (`c38e345`) ✅ |
| **Wave 4D (`M11` Close-Out)** | ✅ Done | — | — | — | **`D4c` (`M11g`)** Opt-in NativeAOT `Ravia.Sqlite` (`[RaviaSqlRow]` + `IRaviaObservable`) & `IAppDirectories.GetSharedContainerPath` (`c722866`, closes `M11`) ✅ | — |
| **Wave 5A (`M12` Production Web — Foundations)** | ✅ Done | **`A5a` (`M12a.1`)** `Ravia.WebGpu` Glyph/Emoji Atlas, Images, Layout/Shader Parity & `INavigator` Cascade (`src/Ravia.WebGpu/`) ✅ | **`B6a` (`M12b.1`)** Compile-Time Tree-Shaken Web CSS (`ravia-generated.css`), `@theme`/`<RaviaFont>`, `asset://`, Built-In `<Icon>`s, `<Image>` Crop, SPA `<Link>`/`<NavLink>` & Pure-.NET `Ravia.Web.DevHost` (`src/Ravia.Compiler/`, `src/Ravia.Web/`, `tools/Ravia.Web.DevHost/`) ✅ | — | **`D5a` (`M12d.1`)** Full `Ravia.Bridge` Browser Parity & Storage (`src/Ravia.Web/Bridges/`, `ravia-bridges.js`) ✅ | — |
| **Wave 5B (`M12` Production Web — Interaction & Controls)** | ✅ Done | **`A5b` (`M12a.2`)** `Ravia.WebGpu` Shared `InteractionController` (Scroll/Drag/Focus/Overlays), 2D `<Canvas>`, IME, Cursors & `device.lost` Recovery (`c10d1e7`) ✅ | **`B6b` (`M12b.2`)** `Ravia.Web` Full DOM Parity (`ViewportInfo`, `AccessibilityPreferences`, Top-Layer, `<RichText>`, `<Virtualize>`, Events, `c10d1e7`) ✅ | **`C5a` (`M12c.1`)** `Ravia.Controls` v1+v2 Semantic HTML/ARIA & `NavigationController` ↔ `BrowserHistoryBridge` Sync (`c10d1e7`) ✅ | — | — |
| **Wave 5C (`M12` Production Web — Rich Media & CLI)** | ✅ Done | — | — | **`C5b` (`M12c.2`)** `Ravia.RichText` & `Ravia.A2Ui` Web Parity + Unified 9-Tab Showcase (`6a49625`) ✅ | **`D5b` (`M12d.2`)** Opt-In Web `<Video>`, `Ravia.MapLibre` (`maplibre-gl`), `Ravia.Audio` & `Ravia.Camera` Adapters (`6a49625`) ✅ | **`E5a` (`M12e.1`)** `dotnet new ravia --web`, `ravia add web\|webgpu`, `ravia run -t web --watch` & `ravia package web` (`6a49625`) ✅ |
| **Wave 5D (`M12` Close-Out — On-Demand Parity, Browser E2E & NuGet)** | ✅ Done | **`P5a` (`M12p`)** On-Demand Side-by-Side Parity Suite (`make verify-web-parity [SCENARIO=<name>]`: headless `WebGpuFlexLayout` ↔ `taffy` + 6-group Chromium HTML ↔ WebGPU hardening pass, `faf830e`) ✅ | *(shared with `P5a`)* ✅ | — | — | **`E5b` (`M12e.2`)** Live Chromium/Playwright E2E (`make verify-web`), `Ravia.Web*` NuGet (`31 → 37`) & Web Learn Guides (`8e0ac7d`, closes `M12`) ✅ |
| **Wave 6A (`M13` GPU Visual FX, Liquid Glass & System Materials — Foundations, after `Pre-Wave-6 Sync` `7941f0e`)** | ✅ Done | **`A6a` (`M13a.1`)** Native WGSL Liquid/Fluted Glass Refraction, Mesh Gradients, Dither/Grain, Inner Shadows, Shimmer, Procedural FX, 2.5D SDF Light Pass, `<GpuViewport>` Compute & Apple EDR (`b136d45`) ✅ | **`B7a` (`M13b`)** Visual-FX Tailwind Tokens (`backdrop-glass*`, `shadow-inner*`, `animate-shimmer`, …), `<SystemMaterial>` Lowering, LSP & `Ravia.Web` CSS Fallbacks (`b136d45`) ✅ | — | **`D6a` (`M13d`)** macOS `<SystemMaterial>` Vibrancy (`NSGlassEffectView` / `NSVisualEffectView`), EDR Host & OS Low-Power Throttling (`b136d45`) ✅ | — |
| **Wave 6B (`M13` `Ravia.Fx`, `<LightScene>`, `WebGpu` FX Parity & Tooling Close-Out)** | ✅ Done | **`A6b` (`M13a.2`)** `Ravia.WebGpu` Liquid Glass, Procedural FX, `<LightScene>` & Compute WGSL Parity (`6295d39`) ✅ | — | **`C6a` (`M13c`)** Opt-In `Ravia.Fx` (`<FxFill>`, `<FxLayer>`, `<GlassCard>`, `<Shimmer>`, Scoped 2.5D `<LightScene>`) & `M4b` Gallery (`6295d39`) ✅ | — | **`E6a` (`M13e`)** `ravia add fx`, Frame-Strip Golden Harness (`RaviaTestHost`), Diagnostics FX Telemetry, `Ravia.Fx` NuGet & Learn Guide (`6295d39`, closes `M13`) ✅ |
| **Wave 7A (`M14` Prototype, after `M14.0` `45272dd`)** | ✅ Done | **`A7a` (`M14a.1`)** `tiny-skia` CPU renderer & software FFI (`76f4716`) ✅ | — | — | **`D7a` (`M14d.1`)** macOS detached `CALayer` bitmap presenter & startup selector (`76f4716`) ✅ | **`E7a` (`M14e.1`)** CPU capture, parity & `SW3` benchmark harness (`76f4716`) ✅ |
| **Wave 7B (`M14` Core UI & Live Startup)** | ✅ Done | **`A7b` (`M14a.2`)** 2D paint coverage, damage tracking, bounded caches & adapter retries (`a465da8`) ✅ | — | **`C7a` (`M14c`)** `<CapabilityView>`, WCAG AA controls & static `Ravia.Fx` substitutes (`a465da8`) ✅ | **`D7b` (`M14d.2`)** Live `RaviaApp.Run` startup selection, CPU window loop, `NSAlert` failure & service fallbacks (`a465da8`) ✅ | — |
| **Serial close-out (`M14`)** | ✅ Done | — | — | — | — | **`E7b` (`M14e.2`)** Packaged CPU-only verification, diagnostics/IDE profilers, CLI `--renderer`/`doctor`, `SW4` audits, `SW3` report & Learn guide (`e674db6`, closes `M14`) ✅ |
| **Pre-Wave 8** | ✅ Done ([M15.0](../milestones/m15.md)) | Sync shared core, slot and sample contracts (`ff28e74`) ✅ | — | — | — | — |
| **Wave 8A** | ✅ Done ([M15 foundation](../milestones/m15.md)) | **`A8a`** owners and fragments (`566789d`) ✅ | **`B8a`** slot and key parity (`566789d`) ✅ | **`C8a`** interaction and buttons (`566789d`) ✅ | — | — |
| **Wave 8B** | ✅ Done ([M15 integration](../milestones/m15.md)) | **`A8b`** scoped Canvas (`53423a6`) ✅ | **`B8b`** Web adapters (`53423a6`) ✅ | **`C8b`** control pilots (`53423a6`) ✅ | — | — |
| **Wave 8C** | ✅ Done ([M15 validation](../milestones/m15.md)) | — | — | — | **`D8a`** hosts and devices (`1a21497`) ✅ | **`E8a`** benchmarks and snippets (`1a21497`) ✅ |
| **Serial migration** | ✅ Done ([M15b.3](../milestones/m15.md)) | — | **`B8c`** compiler and repository-wide 1-arg `Render` cutover (`d0262a7`) ✅ | — | — | — |
| **Serial close-out** | ✅ Done ([M15f.2](../milestones/m15.md)) | — | — | — | — | **`E8b`** Learn, `0.1.0-alpha.6` clean-feed packaging, Web parity & final gates (`64e0c79`) ✅ |
| **M9.0** | ✅ Done ([M9](../milestones/m9.md), `ed7869f`) | Sync D1–D5 contracts, surface ABI, stubs & fixtures (`ed7869f`) ✅ | — | — | — | — |
| **M9.1 parallel** | ✅ Done ([M9](../milestones/m9.md), `26b2c00`) | **`M9.1A`** Rust platform split & surface ABI (`26b2c00`) ✅ | — | — | **`M9.1D`** `Ravia.Host.MacOS` extraction & shared desktop orchestration (`26b2c00`) ✅ | **`M9.1E`** isolated solutions, Cargo extraction & `ManagedOnly`/`Prebuilt`/`Source` modes (`26b2c00`) ✅ |
| **M9.1 integration** | ✅ Done ([M9](../milestones/m9.md), `26b2c00`) | Serial integration `A → D → E`, 4-round external review clear (`29/29`), `G-arm64` & `H-arm64` released (`26b2c00`) ✅ | — | — | — | — |
| **M9c reassessment** | ✅ Done ([Coordinator decision](../milestones/m9.md#m9c-reassessment), `584f571`) | — | — | — | D manual consumer verified (`584f571`) ✅ | E restore and capacity verified (`584f571`) ✅ |
| **Pre-Wave 9** | ✅ Done ([M16.0 serial](../milestones/m16.md), `584f571`) | Sync frozen styling contracts, non-color `@theme`, `RAV090`–`RAV099`, `Ravia.M16.FixtureLib`, `Ravia.Samples.M16` & `0 B` GC baselines (`584f571`) ✅ | — | — | — | — |
| **Wave 9A** | ✅ Done ([M16](../milestones/m16.md), `f218555`) | **`A9a`** Typed style runtime (`f218555`) ✅ | **`B9a`** Stylesheet parser & resolver (`f218555`) ✅ | **`C9a`** Control inventory (`f218555`) ✅ | — | — |
| **M9c first window** | ✅ Done ([M9](../milestones/m9.md), `9144cbe`) | — | — | — | **`M9c.2`** external fixtures & `Ravia.Video.Apple` (`9144cbe`) ✅ | **`M9c.1`** plugin resolver & pre-restore (`9144cbe`) ✅ |
| **Wave 9B** | ✅ Done ([M16](../milestones/m16.md), `52ce7d8`) | **`A9b`** Context and invalidation (`52ce7d8`) ✅ | **`B9b`** Generated providers & public classes (`52ce7d8`) ✅ | — | **`D9a`** Live appearance switching (`52ce7d8`) ✅ | — |
| **Wave 9C** | ✅ Done ([M16](../milestones/m16.md), `60dc35c`) | — | **`B9c`** Variants and scopes (`60dc35c`) ✅ | **`C9b`** Control adoption (`60dc35c`) ✅ | — | **`E9a`** Effective style inspector (`60dc35c`) ✅ |
| **Wave 9D** | ✅ Done ([M16](../milestones/m16.md), `d2e3e6f`) | **`A9c`** Style performance (`d2e3e6f`) ✅ | **`B9d`** Web cascade (`d2e3e6f`) ✅ | **`C9c`** Composite parts (`d2e3e6f`) ✅ | — | — |
| **M9c integration** | ✅ Done ([M9](../milestones/m9.md), `954060b5`) | — | — | — | Support E (`954060b5`) ✅ | **`M9c.3`** registration, audit, diagnostics & templates (`954060b5`) ✅ |
| **Wave 9E** | ✅ Done ([M16](../milestones/m16.md), `b03f037a`) | — | **`B9e`** Tooling and reload (`b03f037a`) ✅ | — | **`D9b`** Platform appearance (`b03f037a`) ✅ | **`E9b`** Token adoption and Learn (`b03f037a`) ✅ |
| **Serial close-out** | 🟡 [M16](../milestones/m16.md) (`8e20e28d`), final checks wait for the WebGPU layout work ([#17](https://github.com/ravia-ui/ravia/issues/17)) | — | — | — | — | **`E9c`** Package and certify styles, implemented (`8e20e28d`) |
| **Pre-Wave 10** | ⬜ [M17.0 serial](../milestones/m17.md) | — | — | — | — | — |
| **Wave 10A** | ⬜ [M17](../milestones/m17.md) | A10a Geometry kernel | — | C10a Manipulation lifecycle | — | E10a Bounded edit history |
| **Wave 10B** | ⬜ [M17](../milestones/m17.md) | A10b Geometry picking | — | C10b Viewport transforms | D10a Input adapters | — |
| **Wave 10C** | ⬜ [M17](../milestones/m17.md) | — | B10a Web input parity | C10c Selection and snapping | — | E10b Input replay fixtures |
| **Wave 10D** | ⬜ [M17](../milestones/m17.md) | A10c Spatial benchmarks | — | C10d Scrubbable NumericField | — | E10c Playground integration |
| **Serial close-out** | ⬜ [M17](../milestones/m17.md) | — | — | — | — | E10d Consumer verification |
| **Pre-Wave 11** | ⬜ [M18.0 serial](../milestones/m18.md) | — | — | — | — | — |
| **Wave 11A** | ⬜ [M18](../milestones/m18.md) | A11a Drawing document | B11a Inspector generator | C11a Visualization coordinates | — | — |
| **Wave 11B** | ⬜ [M18](../milestones/m18.md) | A11b Drawing surface and tools | B11b Typed property editors | C11b Charts and plots | — | — |
| **Wave 11C** | ⬜ [M18](../milestones/m18.md) | A11c Bézier editor | — | C11c Selection overlays | D11a Mobile editing | — |
| **Wave 11D** | ⬜ [M18](../milestones/m18.md) | A11d Geometry capacity and profiling | B11d Web and package parity | C11d Dense series | — | — |
| **Wave 11E** | ⬜ [M18](../milestones/m18.md) | — | — | — | D11b Device validation | E11a Studio integration |
| **Serial close-out** | ⬜ [M18](../milestones/m18.md) | — | — | — | — | E11b Package and certify Studio |
| **Pre-Wave 12** | ⬜ [M19.0 serial](../milestones/m19.md) | — | — | — | — | — |
| **Wave 12A** | ⬜ [M19](../milestones/m19.md) | — | — | C12a Docking model | D12a Window integration | E12a Command infrastructure |
| **Wave 12B** | ⬜ [M19](../milestones/m19.md) | — | B12a Browser workspace parity | C12b Dock interactions | — | E12b Profiler and replay |
| **Wave 12C** | ⬜ [M19](../milestones/m19.md) | — | — | C12c Workspace controls | D12b Restore workspace | E12c Editable component templates |
| **Serial close-out** | ⬜ [M19](../milestones/m19.md) | — | — | — | — | E12d Workspace validation |

### Wave 8 ownership

For Waves 8–12 use the [detailed design index and decision legend](../design/README.md). Each lane queue links its assigned sections. Copy the full prompt, including the reading assignment. Use the relevant worked cases in the slice tests and record any provisional decisions at integration.

[M15](../milestones/m15.md) starts after `v0.1.0-alpha.5`. The [implementation contract](../m15-component-authoring.plan.md) and M15 assignments extend the older path matrix only for named files. Sync lands shared state, event plumbing and sample registration before branching. Each lane owns its own tests, lane page and `samples/Ravia.Samples.M15/Lane<X>/` only alongside the paths in its M15 entry. Use separate worktrees from the same verified base. Run at most three lanes simultaneously. Integrate 8A and 8B in A/B/C order and 8C in D/E order. No sibling dependency before merge. B8c and E8b run alone in that order. Apply §§3–4 throughout.

### Waves 9–12 ownership

- The coordinator starts M16.0 after M9.1 integration and the M9c reassessment, then M17.0–M19.0 after the preceding numbered milestone closes. Own solution registration, package wiring, sample shell, shared contracts and frozen fixtures. The blank lane cells in those rows keep peers from launching early. Use the current merged base, never the original alpha tag for subsequent waves.
- Each lane uses its existing **Wave Queue & Checklist** and **Copy-Paste Agent Prompts**. For M16–M19 only the matching design row, lane-specific tests, lane page and sample route extend historical ownership. Prefix tests with Lane<X>M<N> in the relevant project. No peer can edit shared project or package files while parallel work is active. When a project file is explicitly assigned for isolated resources, reserve it for that lane alone.
- Use isolated worktrees from the same verified base. Run up to three active lanes. D has exclusive simulator/device access. Collect timing baselines in isolation. Use targeted tests and fixtures while siblings are active. Follow §§3–4 and integrate left to right with the named post-merge proof before advancing. The final E row in each milestone is serial and owns the shared verification report.
- Follow the [M15 compatibility gate](../milestones/m15.md#m16-compatibility-gate). [M16](../milestones/m16.md) → [M17](../milestones/m17.md) → [M18](../milestones/m18.md) → [M19](../milestones/m19.md). F, G and H stay independent. A has no scheduled Wave 12 edits.

**Coordinator prompt** (one pre-wave at a time)

```text
Read AGENTS.md, doc/roadmap/progress.md and the first unverified milestone in the active sequence.
Verify its predecessor closed, read the matching tracked design and review, and take only the serial .0 checklist.
Run planning and readiness review. Freeze callable interfaces and fixtures, project registration, ownership and isolated sample routes.
Record the verified integration commit and proof results before launching the first wave. Follow the operator merge gate.
```

### M15–M19 verification coverage

The serial integrator owns shared build files. During each milestone's sync, record the exact sample, package IDs, consumer projects and applicable Web scenario names in §5 of its milestone. Assign unfinished checks to the closing slice. A passing command counts only if it ran the intended workload.

- Register new projects in the solution and the applicable build and test lists. Include the milestone sample in `AOT_PROJECTS` in the [Makefile](../../../Makefile). Make its `--smoke-check` exercise the new behavior and fail on incorrect output. At close, capture the published executable's result from `make aot-check`. A successful shell startup alone is insufficient.
- For new packages extend the explicit package list and payload checks in [pack-nuget.sh](../../../tools/pack-nuget.sh). Verify each independent consumer with a clean package cache and the candidate artifacts, without project references or friend access. Inspect resolved dependencies for unwanted optional siblings. Publish AOT consumers for supported native targets.
- Register applicable parity cases in the [Web suite](../../../tools/verify-web-parity.sh) and check the named results for both backends. Record unsupported cases and the fallback tested. Missing or skipped cases remain outstanding. Include changed public APIs in Learn metadata and compile the snippets.
- Before close, demonstrate that removing a required registration or breaking a smoke assertion fails the relevant check. Record the results alongside the regular merge gates. `make ci` covers formatting, lint and coverage. It does not run AOT, packaging, Web parity or Learn.

### Separate-Machine & Independent Tracks (Outside Single-Mac `Lanes A–E`)

| Track | Status | Execution Machine | Scope & Step Queue |
| :--- | :---: | :--- | :--- |
| **[Lane F](lane-f-3d-three.md) (`M10` `Ravia.Three`)** | 🟡 Independent | Separate model track | Opt-in three.js-compatible 3D (`native/ravia_three/`, `src/Ravia.Three*/`); non-blocking, off-limits to other lanes |
| **[Lane G](lane-g-windows-host.md) (`M9a` Windows Host)** | ⬜ Dedicated Machine (`G-arm64` released on `26b2c00`) | Windows (`win-arm64` first, `win-x64` later) | Steps **`G1`–`G5`**: DirectWrite/D3D12/WARP (`G1`), Win32 `HWND`/TSF/Mica/CPU presenter (`G2`), Win32 Bridges/UIA/MediaFoundation/`WebView2` (`G3`), CLI/`.msix`/Velopack/`win-*` NuGet RIDs (`G4`), VS 2022/2026 extension (`G5`) |
| **[Lane H](lane-h-linux-host.md) (`M9b` Linux Host)** | ⬜ Dedicated Machine (`H-arm64` released on `26b2c00`) | Linux (`linux-arm64` first, `linux-x64` later) | Steps **`H1`–`H4`**: Fontconfig/Vulkan/Lavapipe (`H1`), Wayland/X11/IBus-Fcitx/Compositor Blur/`wl_shm`+`XImage` CPU presenter (`H2`), XDG Portals/AT-SPI/`VA-API`/`WebKitGTK` (`H3`), CLI/`AppImage`/Flatpak/`linux-*`+x64 NuGet RIDs (`H4`) |

**[M14 dependencies](../milestones/m14.md)** — Pre-Wave-6 defines legible substitutes for unavailable effects. After M13, the coordinator lands M14.0 types, fixtures and sample routes. Launch 7A against those interfaces. Merge and benchmark a real CPU form before launching 7B. Run E7b once all 7B branches land. Reserve one showcase subdirectory per lane under `samples/Ravia.Samples.M14/`. Lane B needs no compiler changes. Lane F and M9 stay separate.

---

## 2. Worktree Lifecycle Commands (Run from Repo Root `/Users/pawelr/work/RaviaUi`)

Create isolated worktrees inside `.worktrees/` (gitignored, sharing `.git` with `0 B` repo duplication and keeping all files inside this workspace):

```bash
# Wave 8A only after M15.0 has merged and passed its gates on main.
make worktree-add LANE=a BRANCH=codex/a-m15-8a
make worktree-add LANE=b BRANCH=codex/b-m15-8a
make worktree-add LANE=c BRANCH=codex/c-m15-8a
# Remove each finished worktree before reusing its lane for a later wave.

# After verified M9.0, use its recorded base for these three sibling worktrees.
make worktree-add LANE=a BRANCH=codex/a-m9-1a
make worktree-add LANE=d BRANCH=codex/d-m9-1d
make worktree-add LANE=e BRANCH=codex/e-m9-1e

# On each dedicated clone after M9.1 use only the matching line.
# Select the verified main revision first, including landed OS work for late joiners.
git worktree add -b codex/g-arm64-m9 .worktrees/lane-g-arm64 HEAD
git worktree add -b codex/h-arm64-m9 .worktrees/lane-h-arm64 HEAD
# Later, on native x64 hardware:
git worktree add -b codex/g-x64-m9 .worktrees/lane-g-x64 HEAD
git worktree add -b codex/h-x64-m9 .worktrees/lane-h-x64 HEAD
```

Open a separate Antigravity session in each `.worktrees/lane-<x>` folder (or run `/teamwork` assigning one worker per lane) and paste the corresponding **Wave Prompt** from that lane's markdown file:

- [`lane-a-engine-typography-graphics.md`](lane-a-engine-typography-graphics.md) — `native/ravia_native/`, `Ravia.Gpu`, `Canvas`, `<Image>` `ThumbHash` (`A4`), `src/Ravia.WebGpu/` (`A5a`–`A5b` for `M12`), Liquid/Fluted Glass + Procedural WGSL + 2.5D Light + Compute/EDR (`A6a`–`A6b` for `M13`) · CPU renderer and adapter selection (`A7a`, `A7b`)
- [`lane-b-compiler-l10n-web.md`](lane-b-compiler-l10n-web.md) — `Ravia.Compiler`, `Ravia.LanguageServer`, `l10n`, `Ravia.Web` DOM/CSS (`B6a`–`B6b` for `M12`), `@page` Typed Router (`B4`), `[RaviaNativeModule]` codegen (`B5`), Visual-FX tokens & Web CSS fallbacks (`B7a` for `M13`)
- [`lane-c-controls-richtext-scroll.md`](lane-c-controls-richtext-scroll.md) — `Ravia.Controls`, `Ravia.RichText`, `Ravia.Navigation`, `Ravia.A2Ui` (Web parity `C5a`–`C5b` for `M12`), `<Link>`/`<NavLink>` (`C4`), opt-in `Ravia.Fx` & `<LightScene>` (`C6a` for `M13`) · accessible controls and FX substitutes (`C7a`)
- [`lane-d-hosts-bridges-plugins.md`](lane-d-hosts-bridges-plugins.md) — `Ravia.Host*`, `Ravia.Bridge*`, `Ravia.Web/Bridges/` & Web media/map adapters (`D5a`–`D5b` for `M12`), `Audio`, `Camera`, `Billing`/`Push`, `WebView`, `NativeViewAdapter`, `Ravia.Sqlite`, `<SystemMaterial>` `NSGlassEffectView`/`NSVisualEffectView` vibrancy & EDR host (`D6a` for `M13`) · macOS bitmap presentation and startup recovery (`D7a`, `D7b`)
- [`lane-e-cli-packaging-devtools.md`](lane-e-cli-packaging-devtools.md) — `Ravia.Cli`, `Ravia.Diagnostics`, `Ravia.Testing`, `Ravia.App`, `templates/`, `--web` templates / `ravia package web` / Playwright browser E2E (`E5a`–`E5b` for `M12`), `ravia add fx` / frame-strip goldens / `Ravia.Fx` packaging (`E6a` for `M13`) · CPU screenshot tests, diagnostics and release verification (`E7a`, `E7b`)
- [`lane-f-3d-three.md`](lane-f-3d-three.md) — `M10` `Ravia.Three` 3D *(independent track driven by a separate model; treat as a non-blocker and exclude when planning `Lanes A–E` parallel waves)*: `native/ravia_three/`, `src/Ravia.Three*/`, `tests/Ravia.Three.Tests/`, `samples/Ravia.Samples.M10*/` (the step agent creates, names, and removes its own worktree: `.worktrees/lane-f` / `lane/f-<slice>`, plus `lane-f2` for the parallel `F3b`; slices land on `main` uncommitted for operator testing before commit)
- [`lane-g-windows-host.md`](lane-g-windows-host.md) — `M9a` **Windows Desktop Host** *(separate dedicated Windows-machine track, steps `G1`–`G5`)*: DirectWrite/D3D12/WARP, thin Win32 `HWND`/TSF/Mica/CPU presenter, Win32 Bridges/UIA/MediaFoundation/`WebView2`, `.msix`/Velopack & `win-*` NuGet RIDs, and Visual Studio 2022/2026 extension
- [`lane-h-linux-host.md`](lane-h-linux-host.md) — `M9b` **Linux Desktop Host** *(separate dedicated Linux-machine track, steps `H1`–`H4`)*: Fontconfig/Vulkan/Lavapipe, thin Wayland/X11/IBus-Fcitx/Compositor Blur/`wl_shm`+`XImage` CPU presenter, XDG Desktop Portals/AT-SPI/`VA-API`/`WebKitGTK`, and `.desktop`/`AppImage`/Flatpak & `linux-*`/x64 NuGet RIDs

---

## 3. Rules Every Lane Agent Must Obey While Parallel Peers Are Active

1. **Stay strictly inside your lane's Owned Directories.** Treat all other `src/` and `native/` folders, `RaviaUi.slnx`, `tools/pack-nuget.sh`, and `doc/roadmap/progress.md` as **read-only**.
2. **Track progress in your own lane file** (`doc/roadmap/lanes/lane-<x>-*.md`), stage your locked `.plan.md` + `.review.md` under `doc/plans/`, and put Learn compile-checked snippets in a dedicated file `learn/snippets/Ravia.Learn.Snippets/Lane<X>W<N>Snippets.cs`.
3. **Mandatory Runnable `samples/` Showcase (Definition of Done):**
   - Every feature slice across Lanes A–E MUST include an interactive, runnable showcase page/route (plus `[RaviaPreview]` where applicable) in an isolated `samples/` project assigned to that slice (e.g., `Ravia.Samples.M4b`, `Ravia.Samples.M2c*`, `Ravia.Samples.M3a`) so the user can launch and visually review every implemented feature immediately after merge.
4. **Mandatory Fresh-Context Planning & Dual-Lens Review (`plan-critique-loop` + `fresh-context-review-loop`):**
   - **Before writing product code:** Run `.agents/skills/plan-critique-loop/SKILL.md`, spawning the fresh-context read-only `plan-critic` on `gemini-4-neon-high` (unless overridden), lock `Closed decisions` with the user, and pass `.agents/skills/implementation-readiness-check/SKILL.md` (**GO**).
   - **After implementing:** Run `.agents/skills/fresh-context-review-loop/SKILL.md` spawning **parallel dual-lens fresh-context reviewers** (`gemini-4-neon-high` Lens A runtime/0 B GC/0% idle CPU/ABI + `gemini-4-neon-high` Lens B compiler/Hot Reload/NativeAOT/`<= 1,000` LOC modularity) plus `spec-auditor` (`gemini-4-neon-high`) conformance verification! *(Note: in Coordinator-led single-window sessions, the top-level Coordinator owns `swarm` reviewers pinned to `gemini-4-neon-high` against `.worktrees/lane-<x>`.)*
5. **Run fast lane-scoped checks (`-nr:false`) while coding & reviewing—NOT full `make ci` or `make aot-check` concurrently:**
   - **Delayed activation notice:** Current mandatory full gates (`make ci` + applicable extras) remain active until DX2 W7 V3 confirms activation and seeds `refs/ravia/verified-integration`. Once activated, lanes use focused per-edit feedback (`make quick BASE=<task-base>`, `make test-lane`, `make test-native-layer`) and affected task checks (`make affected BASE=<task-base>`, which record explicit outstanding integration obligations and never replace serial integration on `main`; private `src/Ravia/**` edits remain non-replacing under Condition 2 Option A and require full `make ci`).
   - Rust (`Lane A`): `make test-native-layer CRATE=<crate> [FILTER=...]` (or `make quick BASE=<task-base>`) and `cargo clippy --manifest-path native/Cargo.toml --all-targets -- -D warnings`
   - C# (`Lanes B–E`): `make test-lane PROJECT=tests/<SpecificProject>.csproj FILTER=<Filter>` (passes `-nr:false` and `ManagedOnly` for isolated suites; uses headless `RaviaTestHost` for UI & `0 B` GC verification)
   - Never drive the shared iOS Simulator or Android Emulator concurrently from two lanes at the exact same moment.

---

## 4. Serial Merge Gate (Run One Completed Lane at a Time on `main`)

> **Mandatory Operator Gate Before Touching `main`:** When parallel lane worktrees finish implementation and dual-model fresh-context review, **STOP and ask the user whether it is safe to land/merge onto `main`** before merging, cherry-picking, or copying any changes into the root `main` working tree (an independent worker such as Lane F / `M10` may be actively landing onto `main` at the same time).
>
> **Integration Baseline Ownership (`refs/ravia/verified-integration`):** Current mandatory full gates remain active until DX2 W7 V3 confirms activation and seeds `refs/ravia/verified-integration`. After activation, the Integration Coordinator computes the combined delta against `refs/ravia/verified-integration` (including merge conflict resolutions), runs full gates serially on `main` (never deriving a full pass from a sum of branch passes), and alone advances `refs/ravia/verified-integration` via atomic CAS (`python3 -B tools/validation/changes.py advance-verified ...`) only after clean-SHA verification of `make ci` plus all applicable extras. Reject any concurrent baseline drift and replan; on any missed-edge or routing failure, freeze baseline advancement and restore full checks until repaired.

When a lane finishes its slice, commits on its `lane/<x>-w<N>` branch, **and the user confirms it is safe to land onto `main`**:

```bash
# 1. From root /Users/pawelr/work/RaviaUi (main branch, with no other heavy builds running):
git merge --no-ff lane/c-w1

# 2. Preview combined delta from refs/ravia/verified-integration (once seeded at W7 V3) and run full uncontended gates serially:
make affected-plan
make ci
make aot-check
make docs
dotnet build-server shutdown

# 3. After explicit user approval, advance refs/ravia/verified-integration (Coordinator only, atomic CAS) and sync roadmap docs:
# python3 -B tools/validation/changes.py advance-verified --candidate "$(git rev-parse HEAD)" --expected-previous "$(git rev-parse refs/ravia/verified-integration)"
# Sync doc/roadmap/{progress.md,roadmap.md,lanes/README.md,milestones/m<N>.md} via session-handoff, push only if requested, and remove finished worktrees:
git worktree remove .worktrees/lane-c
git branch -d lane/c-w1
```
*(Rebase any still-running sibling worktrees onto the updated `main` before merging them next.)*
