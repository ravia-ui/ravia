# Lane B — `.ravia` Compiler, LSP, Compile-Time `l10n` & Phase-2 Web

| | |
|---|---|
| **Status** | ⬜ M15 queued · ✅ Complete through `M13`/`M14` (`B1`–`B7a`; `M14` needed no compiler changes) — all slices shipped on `main` (Visual Studio extension moved to [Lane G](lane-g-windows-host.md) `G5`) |
| **Next after alpha.5** | ⬜ [M15](../milestones/m15.md) · B8a → B8b → serial B8c |
| **Owned Paths (Read/Write)** | `src/Ravia.Compiler/`, `src/Ravia.LanguageServer/`, `src/Ravia/Localization/`, `src/Ravia.Web/Rendering/`, `src/Ravia.Web/RaviaWebHost.cs`, `src/Ravia.Web/wwwroot/ravia-web.{js,css}`, `src/Ravia.Web/buildTransitive/Ravia.Web.props`, `samples/Ravia.Samples.M7d.Web/Showcases/WebCssSpaLinksShowcase.ravia` (+ `.ravia.cs`), `tests/Ravia.Compiler.Tests/`, `tests/Ravia.LanguageServer.Tests/`, `tests/Ravia.Web.Tests/LaneB*.cs`, `tests/Ravia.Tests/LaneB*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneB*Snippets.cs`, and this file |
| **Off-Limits (Read-Only)** | `native/ravia_native/`, `src/Ravia.WebGpu/` *(owned by Lane A in `M12`)*, `src/Ravia.Web/Bridges/` & `ravia-bridges.js` *(owned by Lane D in `M12`)*, `src/Ravia.Controls/`, `src/Ravia.RichText/`, `src/Ravia.Host*/`, `src/Ravia.Bridge*/`, `src/Ravia.Cli/`, `doc/roadmap/progress.md` |
| **Master Roadmap** | [`../flutter-parity-parallel-roadmap.md`](../flutter-parity-parallel-roadmap.md) |

---

## 1. Wave Queue & Checklist

- [x] **Wave 1 (`B1` — `M7b.1`): Compile-Time `.arb` / `.l10n.json` CLDR Plural Source Generator & ICU Globalization Fix**
  - Build a zero-reflection Roslyn Incremental Source Generator compiling `.arb` / `.ravia.l10n.json` catalogs (`AdditionalFiles` / `<RaviaLocalization>`) into strongly-typed C# lookup & formatting methods.
  - Support typed placeholders (`{count}`, `{name}`, `{date:d}`), **CLDR cardinal/ordinal plural rules** (`zero`/`one`/`two`/`few`/`many`/`other` across major language families including English, Polish/Slavic, Arabic, Romance, CJK), and `select`/gender branches—emitting UTF-8 directly into `FrameArena` via `ArenaInterpolatedStringHandler` (`0 B` steady-state GC) while hooking `RaviaComponent.Localization` epoch invalidation.
  - Update `src/Ravia.App/buildTransitive/Ravia.App.targets` so desktop Release no longer silently forces `<InvariantGlobalization>true</InvariantGlobalization>` behind app authors' backs.
- [x] **Wave 2 (`B2` — `M7b.2`): `@typeparam T` Generic `.ravia` Components, `@ref`/`@inherits` & Logical RTL / Per-Side Border Tokens *(after Pre-Wave-2 ABI Sync)***
  - Add `@typeparam T` (multiple type parameters, `where` constraints, and C# generic type inference from `[Parameter]` expressions) in `RazorParser`, `RazorCodeEmitter`, and `Ravia.LanguageServer` (`VirtualCSharpProjector`).
  - Add `@inherits BaseClass`, `@ref="_field"` component capture, `@bind:after` / `@bind:event`, and 2–3 value tuple overloads in `KeyedEventTable` (lifting the single-arg `RAV028` limit).
  - Add logical RTL Tailwind token parsing (`ps-*`/`pe-*`, `ms-*`/`me-*`, `start-*`/`end-*`, `text-start`/`text-end`, `rounded-s-*`/`e-*`) and per-side border token parsing (`border-t-*`, `border-r-*`, `border-b-*`, `border-l-*`) targeting the locked Pre-Wave-2 ABI fields.
- [x] **Wave 3a (`B3a` — `M7d.1`): Phase-2 `Ravia.Web` (Semantic HTML + Tailwind CSS + `MapLibre GL JS`) *(depends on `B2`)***
  - Target-neutral `.ravia` compiler mode emitting **`Ravia.Web`** (`net11.0-browser` Blazor WASM + `[JSImport]`, zero `IJSRuntime` in app code, semantic HTML + Tailwind CSS, HTML5 `<video>`, `MapLibre GL JS`, CSS Anchor Positioning popovers/tooltips).
- [x] **Wave 3b (`B3b` — `M7d.2`): `Ravia.WebGpu` (`wasm32` `<canvas>`) & Browser Bridges *(depends on `B3a`)***
  - Ship **`Ravia.WebGpu`** (`ravia_native` compiled to WASM + WebGPU `<canvas>` for studio/editor apps) and browser bridges (`PushManager` VAPID Web Push, `beforeunload` ↔ `ICanDeactivate`, `history.replaceState` URL scrubbing, `BroadcastChannel` cross-tab sync, browser file download, `window.print()`).
- [x] **Wave 4 (`B4` — `M11a`): Compile-Time `@page` Typed Router, `Routes.*` Builders & `RAV061` Route Validation *(runnable immediately alongside `M8` Wave 3B.3)***
  - Add `@page "/pattern/{Param:type}"` directive parsing + `[SupplyParameterFromQuery]` + `[RouteOptions(ParentPath, BranchId)]` discovery in `Ravia.Compiler`, emitting a zero-reflection `IRouteModule` targeting existing `Ravia.Navigation.RouteRegistry` (Constructor/`[Inject]` DI resolution via `IServiceProvider` + zero-boxing `ISpanParsable<T>` / `Enum.TryParse` parameter binding).
  - Emit strongly-typed static `Routes.*` navigation builder methods (`Routes.NoteInspectorPage(int noteId, string? tag = null)`), compile-time `RAV061` route-literal & duplicate-pattern diagnostics, and `Ravia.LanguageServer` completion/hover.
- [x] **Wave 5 (`B5` — `M11e` Compiler Half): `[RaviaNativeModule]` Roslyn C#↔Swift/Kotlin Marshal & Stub Source Generator**
  - Emit NativeAOT-safe `[LibraryImport]` P/Invokes, UTF-8 span marshaling, pooled zero-GC `ManualResetValueTaskSourceCore<T>` `[UnmanagedCallersOnly]` async callback slots, Apple `@rpath` `NativeLibrary.SetDllImportResolver` boilerplate, and cached Android JNI method-ID bindings from safe `[RaviaNativeModule]` partial C# declarations, plus Swift `protocol`/`@_cdecl` & Kotlin `@JvmStatic` stub emitters consumed by `ravia plugin codegen`.
- [x] **Wave 5A (`B6a` — `M12b.1`): `Ravia.Compiler` Compile-Time Tree-Shaken Web CSS Emitter, `@theme`/`<RaviaFont>` & SPA `<Link>`/`<NavLink>`**
  - Emit deterministic, zero-Node tree-shaken `ravia-generated.css` from `Ravia.Compiler` when `Ravia.Web` is referenced—covering every used Tailwind token (`sm:`–`xl:` `@media`, custom `@theme` variables from `ravia.theme.json`, `/opacity`, `bg-[#...]`, RTL logical `ps-*`/`pe-*`/`ms-*`/`me-*`, per-side borders, `grid-cols-*`, gradients, `rotate-*`, `blur-*`, `animate-*`, and `<RaviaFont>` `@font-face`).
  - Resolve `asset://{PackageId}/...` static web asset URLs zero-reflection and emit `<a href>` SPA interception for `<Link>`/`<NavLink>` wired to `IBrowserHistory` without full page reloads.
- [x] **Wave 5B (`B6b` — `M12b.2`): `Ravia.Web` Full DOM Parity (`ViewportInfo`, `AccessibilityPreferences`, Top-Layer, `<RichText>` & `<Virtualize>`)**
  - Wire `ResizeObserver` → cascaded `ViewportInfo` / `BreakpointEpoch`, `matchMedia` (`prefers-color-scheme`/`reduced-motion`/`reduced-transparency`/`contrast`) → `AccessibilityPreferences` (`O(1)` theme updates), native Top-Layer / CSS Anchor Positioning for `<Popover>`/`<Tooltip>`/`<Dialog>`/`<BottomSheet>`, `<RichText>`/`<SelectionArea>`, DOM `<Virtualize>` scroll windowing, and wheel/contextmenu/pointer/focus/drag-and-drop event delegation.
- [x] **Wave 6A (`B7a` — `M13b`): `.ravia` Visual-FX Tailwind Tokens, `<SystemMaterial>` Lowering, LSP & `Ravia.Web` CSS Fallbacks *(after `M12` + `Pre-Wave-6 Sync`)***
  - Parse and compile visual-FX Tailwind utilities (`backdrop-glass*`, `backdrop-fluted`, `shadow-inner*`, `bg-dither`, `bg-grain`, `animate-shimmer`, `ring-glow`) into `NodeEffectExt` / `StyleOverride` / `GpuFxDescriptor` slots with compile-time `RAV069` validation and `Ravia.LanguageServer` hover/completion docs.
  - Lower `<SystemMaterial Material="...">` across native/WebGPU (`FrameBuilder` hole-punch + theme tint fallback) and emit zero-Node progressive-enhancement CSS rules in `ravia-generated.css` on `Ravia.Web` (`backdrop-filter`, `inset` box-shadows, `@keyframes ravia-shimmer`, `@media (prefers-reduced-motion)` / `(prefers-reduced-transparency)`), showcased in `WebVisualFxShowcase.ravia`.

### [M15 component-aware rendering and RaviaComponent](../milestones/m15.md)

[Rendering design](../m15-component-authoring.plan.md) · [milestone steps](../milestones/m15.md) · [integration rules](README.md#wave-8-ownership). Only the following M15 exceptions extend historical ownership. Use src/Ravia.Compiler/Emission/ in 8A and src/Ravia.Web/ in 8B. B8c alone owns the audited repository-wide signature migration. Own `LaneBM15*Tests.cs` in the relevant test projects, `samples/Ravia.Samples.M15/LaneB/` and this tracker. Shared shell and signatures stay with the serial integrator.

- [ ] **Wave 8A (`B8a` — `M15b.1`)** Compiler event slots and key parity. Start after M15.0 has merged and passed verification.
  - Protect the simple event route in all compiler slot allocators. Prove generic markup, keyed loops, scope and Hot Reload parity with an explicit fixture. T2, T3.
- [ ] **Wave 8B (`B8b` — `M15b.2`)** Web rendering adapters. Start after all of Wave 8A has merged and passed verification.
  - Exercise scratch-builder fallback under generated Web parents, including translated repeated fragments. Preserve RenderWeb. T2, T5, T6.
- [ ] **Serial after 8C (`B8c` — `M15b.3`)** Repository-wide Render migration. Start after all of Wave 8C has merged and passed verification.
  - Freeze peers. Refresh the inventory, migrate the interface, base, generated code and consumers together. Rebuild clean and run T1–T8. Hand off a compiling commit to E8b.

---

## 2. Copy-Paste Agent Prompts

### Wave 1 Prompt (`B1` — Compile-Time `.arb` / `.l10n.json` CLDR Plural Source Generator)

```text
You are working as the **Lane B (Compiler, LSP & Localization)** agent in an isolated git worktree of Ravia UI (`.worktrees/lane-b`). Other agents are working concurrently in sibling worktrees on this same Mac.

Start by reading, in order:
1. AGENTS.md (and load `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, and `implement-review-fix`)
2. doc/roadmap/flutter-parity-parallel-roadmap.md
3. doc/roadmap/lanes/README.md
4. doc/roadmap/lanes/lane-b-compiler-l10n-web.md
5. src/Ravia/Localization/ILocalization.cs, src/Ravia.Compiler/, src/Ravia.App/buildTransitive/Ravia.App.targets

Strict Multi-Agent Lane Boundaries:
- Edit ONLY `src/Ravia.Compiler/`, `src/Ravia.LanguageServer/`, `src/Ravia/Localization/`, `src/Ravia.App/buildTransitive/Ravia.App.targets` (strictly for the `InvariantGlobalization` default), `tests/Ravia.Compiler.Tests/`, `tests/Ravia.LanguageServer.Tests/`, `tests/Ravia.Tests/LaneBW1LocalizationTests.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneBW1Snippets.cs`, a dedicated Learn doc page, and `doc/roadmap/lanes/lane-b-compiler-l10n-web.md`.
- Do NOT edit `native/ravia_native/`, `src/Ravia.Controls/`, `src/Ravia.Host*/`, `src/Ravia.Bridge*/`, `src/Ravia.Cli/`, `RaviaUi.slnx`, or `doc/roadmap/progress.md`.
- Run fast lane-scoped tests ONLY (`make test-lane PROJECT=tests/Ravia.Compiler.Tests/Ravia.Compiler.Tests.csproj`, `make test-lane PROJECT=tests/Ravia.LanguageServer.Tests/Ravia.LanguageServer.Tests.csproj`, `make test-lane PROJECT=tests/Ravia.Tests/Ravia.Tests.csproj FILTER=LaneBW1`). Do NOT run full `make ci` or `make aot-check` concurrently.

Mandatory Multi-Model Workflow (Wave 1 — Slice B1: Compile-Time CLDR Plural `l10n` Source Generator & ICU Fix):
1. Run `plan-critique-loop` to draft `doc/plans/lane-b-w1-cldr-l10n-codegen.plan.md`. Spawn the fresh-context read-only `plan-critic` on a **different model** than your session (e.g. `gemini-4-neon-high` vs `gemini-4-carbon-high`) -> `.review.md`, covering `.arb`/`.l10n.json` schema, missing-key/placeholder diagnostics, compiled CLDR plural/select switches (`en`, `pl`/Slavic, `ar`, `de`/`fr`/`es`, CJK), zero-GC UTF-8 `ArenaInterpolatedStringHandler` emission, LSP hover/completion, and `InvariantGlobalization`. Pass `implementation-readiness-check` (**GO**) and STOP until I say implement.
2. After GO: implement `B1` (`0 B` steady-state GC, `IsAotCompatible=true`, zero warnings, `<= 1,000` LOC per non-test file), verify `0 B` GC pluralized rendering in `RaviaTestHost`, and include an interactive `l10n` plural showcase route/preview in `samples/Ravia.Samples.M4b/` as part of Definition of Done.
3. Converge `fresh-context-review-loop` (`gemini-4-neon-high` Lens A + `gemini-4-carbon-high` Lens B parallel read-only reviewers) + `spec-auditor`, tick `B1` in `lane-b-compiler-l10n-web.md`, and stop for serial merge.
```

### Wave 2 Prompt (`B2` — `@typeparam T` Generic `.ravia` Components & Directives)

```text
You are working as the **Lane B (Compiler & LSP)** agent in `.worktrees/lane-b` (`B1` and the Pre-Wave-2 RTL/border ABI header sync are merged on `main`).

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/flutter-parity-parallel-roadmap.md`, and `doc/roadmap/lanes/lane-b-compiler-l10n-web.md`. Respect Lane B's directory boundaries and lane-scoped test rules.

Mandatory Multi-Model Workflow (Wave 2 — Slice B2: `@typeparam T` Generics, `@ref`/`@inherits` & Logical RTL / Per-Side Border Tokens):
1. Run `plan-critique-loop` (`doc/plans/lane-b-w2-generics-and-directives.plan.md`) with a contrasting model for `plan-critic`, covering `@typeparam T` (`where` constraints, parameter type inference, zero-boxing `ComponentHost` parameter diffing, Hot Reload safety, `VirtualCSharpProjector` LSP projection), `@inherits`, `@ref`, `@bind:after`/`@bind:event`, multi-arg zero-GC `KeyedEventTable`, logical RTL Tailwind tokens (`ps-*`/`pe-*`, `ms-*`/`me-*`), and per-side border tokens (`border-t/r/b/l-*`). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` GC, `<= 1,000` LOC), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `B2`, and stop for serial merge.
```

### Wave 3a Prompt (`B3a` — Phase-2 `Ravia.Web` Semantic HTML Backend)

```text
You are working as the **Lane B (Compiler & Web Backend)** agent in `.worktrees/lane-b` (`B2` and pre-wave `Ravia.Web.csproj` stub are merged on `main`).

Read `AGENTS.md`, `doc/03-cross-platform-and-mobile.md` (§5 Phase-2 Web Strategy & Guardrails), `plan-critique-loop`, `fresh-context-review-loop`, `doc/roadmap/flutter-parity-parallel-roadmap.md`, and `doc/roadmap/lanes/lane-b-compiler-l10n-web.md`.

Mandatory Multi-Model Workflow (Wave 3a — Slice B3a: Target-Neutral `.ravia` Compiler & `Ravia.Web` Semantic HTML):
1. Run `plan-critique-loop` (`doc/plans/lane-b-w3a-ravia-web-html.plan.md`) with a contrasting model for `plan-critic`, locking target-neutral `.ravia` emission onto `net11.0-browser` `[JSImport]` (zero `IJSRuntime` in app code, semantic HTML + Tailwind CSS, HTML5 `<video>`, `MapLibre GL JS`, CSS Anchor Positioning popovers). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`<= 1,000` LOC, zero trim/AOT warnings), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `B3a`, and stop for serial merge.
```

### Wave 3b Prompt (`B3b` — `Ravia.WebGpu` Canvas & Browser Bridges)

```text
You are working as the **Lane B (WebGPU & Browser Bridges)** agent in `.worktrees/lane-b` (`B3a` is merged on `main`).

Read `AGENTS.md`, `doc/03-cross-platform-and-mobile.md` (§5), `plan-critique-loop`, `fresh-context-review-loop`, `doc/roadmap/flutter-parity-parallel-roadmap.md`, and `doc/roadmap/lanes/lane-b-compiler-l10n-web.md`.

Mandatory Multi-Model Workflow (Wave 3b — Slice B3b: `Ravia.WebGpu` & Browser Bridges):
1. Run `plan-critique-loop` (`doc/plans/lane-b-w3b-webgpu-and-browser-bridges.plan.md`) with a contrasting model for `plan-critic`, covering `Ravia.WebGpu` `<canvas>` + Web bridges (`PushManager` VAPID, `beforeunload` ↔ `ICanDeactivate`, `history.replaceState`, `BroadcastChannel`, file download, `window.print()`). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement, converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `B3b`, and stop for serial merge.
```

### Wave 4 Prompt (`B4` — `M11a` Compile-Time `@page` Typed Router & `Routes.*`)

```text
You are working as the **Lane B (Compiler & LSP)** agent in `.worktrees/lane-b` (`B1`–`B3b` are merged on `main`). Other agents may be running `D3b`/`D3c` (`Lane D`) and `E3b` (`Lane E`) concurrently; independent `Lane F` is a non-blocker.

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m11.md` (`X1`), `src/Ravia.Navigation/RouteRegistry.cs` (read-only!), and `doc/roadmap/lanes/lane-b-compiler-l10n-web.md`. Edit ONLY Lane B's owned paths (`src/Ravia.Compiler/`, `src/Ravia.LanguageServer/`, `tests/Ravia.Compiler.Tests/`, `tests/Ravia.LanguageServer.Tests/`, `tests/Ravia.Tests/LaneBW4*.cs`, `samples/Ravia.Samples.M4b/` typed-routes showcase, Learn guide/snippets, and this file). Do NOT edit `src/Ravia.Navigation/`.

Mandatory Multi-Model Workflow (Wave 4 — Slice B4 / M11a: Compile-Time `@page` Typed Router, `Routes.*` & `RAV061`):
1. Run `plan-critique-loop` (`doc/plans/lane-b-w4-page-typed-router.plan.md`) with a contrasting model for `plan-critic`, covering `@page "/notes/{NoteId:int}"` & multi-`@page` directives, `[SupplyParameterFromQuery]` & `[RouteOptions(ParentPath, BranchId)]` attributes, zero-reflection `IRouteModule` codegen (`ISpanParsable<T>` / `Enum` / `Guid` / `string` zero-boxing binding + Constructor/`[Inject]` DI), strongly-typed `Routes.*` navigation helpers, `RAV061` malformed/duplicate/unmatched route-literal diagnostics, LSP `VirtualCSharpProjector` & route completion, and `/typed-routes` showcase in `samples/Ravia.Samples.M4b/`. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` steady-state GC, `IsAotCompatible=true`, `<= 1,000` LOC), verify with `make test-lane`, converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `B4`, and stop for two-approval landing on `main`.
```

### Wave 5 Prompt (`B5` — `M11e` `[RaviaNativeModule]` Swift/Kotlin Bridge Generator)

```text
You are working as the **Lane B (Compiler & Native Interop Codegen)** agent in `.worktrees/lane-b` (`B4` is merged on `main`).

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m11.md` (`X6`), `templates/Ravia.Templates/content/ravia-plugin/` (read-only reference), and `doc/roadmap/lanes/lane-b-compiler-l10n-web.md`.

Mandatory Multi-Model Workflow (Wave 5 — Slice B5 / M11e Compiler Half: `[RaviaNativeModule]` Swift/Kotlin Bridge Generator):
1. Run `plan-critique-loop` (`doc/plans/lane-b-w5-native-module-generator.plan.md`) with a contrasting model for `plan-critic`, covering `[RaviaNativeModule]` partial interface/class syntax, sync + async `ValueTask<T>` + streaming callback generation (pooled zero-GC `ManualResetValueTaskSourceCore<T>` + `[UnmanagedCallersOnly]`), UTF-8/blittable marshaling, Apple `@rpath` `SetDllImportResolver` synthesis, cached Android JNI bindings, and deterministic Swift `protocol`/`@_cdecl` & Kotlin `@JvmStatic` stub emitters. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` steady-state callback GC, zero trim/AOT warnings, `<= 1,000` LOC), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `B5`, and stop for two-approval landing on `main`.
```

### Wave 5A Prompt (`B6a` — `M12b.1` Compile-Time Tree-Shaken Web CSS Emitter, `@theme`/`<RaviaFont>` & SPA `<Link>`/`<NavLink>`)

```text
You are working as the **Lane B (Compiler & `Ravia.Web` Core)** agent in `.worktrees/lane-b` (`B1`–`B5` are merged on `main`). Sibling lanes `A5a` (`src/Ravia.WebGpu/`) and `D5a` (`src/Ravia.Web/Bridges/`, `ravia-bridges.js`) may run concurrently; independent `Lane F` (`M10`) and separate `M9` (Windows/Linux) are non-blockers.

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m12.md` (`W2`), `src/Ravia.Compiler/`, `src/Ravia.Web/Rendering/`, and `doc/roadmap/lanes/lane-b-compiler-l10n-web.md`.
Strict Boundaries: edit ONLY `src/Ravia.Compiler/`, `src/Ravia.Web/Rendering/`, `src/Ravia.Web/RaviaWebHost.cs`, `src/Ravia.Web/wwwroot/ravia-web.{js,css}`, `src/Ravia.Web/buildTransitive/Ravia.Web.props`, `samples/Ravia.Samples.M7d.Web/Showcases/WebCssSpaLinksShowcase.ravia` (+ `.ravia.cs`), `tests/Ravia.Compiler.Tests/`, `tests/Ravia.Web.Tests/LaneBW6a*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneBW6aSnippets.cs`, and this file. Do NOT edit `src/Ravia.WebGpu/`, `src/Ravia.Web/Bridges/`, `src/Ravia.Web/wwwroot/ravia-bridges.js`, `src/Ravia.Navigation/`, `src/Ravia.Controls/`, `RaviaUi.slnx`, or `doc/roadmap/progress.md`.

Mandatory Multi-Model Workflow (Wave 5A — Slice B6a / M12b.1: Compile-Time Tree-Shaken Web CSS, `@theme`/`<RaviaFont>` & SPA `<Link>`/`<NavLink>`):
1. Run `plan-critique-loop` (`doc/plans/lane-b-w6a-web-css-and-spa-links.plan.md`) with a contrasting model for `plan-critic`, locking fork `W2` (zero-Node compile-time tree-shaken `ravia-generated.css` covering every used Tailwind token, `sm:`–`xl:`, custom `@theme` tokens, `/opacity`, `bg-[#...]`, RTL logical utilities, per-side borders, `grid-cols-*`, gradients, transitions, `<RaviaFont>` `@font-face`), `asset://{PackageId}/...` static web asset resolution, and `<Link>`/`<NavLink>` `<a href>` SPA History interception. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` steady-state GC, `<= 1,000` LOC per non-test file), verify with `make test-lane PROJECT=tests/Ravia.Compiler.Tests/Ravia.Compiler.Tests.csproj` & `make test-lane PROJECT=tests/Ravia.Web.Tests/Ravia.Web.Tests.csproj FILTER=LaneBW6a`, converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `B6a`, and stop for serial landing on `main`.
```

### Wave 5B Prompt (`B6b` — `M12b.2` `Ravia.Web` Full DOM Parity)

```text
You are working as the **Lane B (`Ravia.Web` DOM Runtime)** agent in `.worktrees/lane-b` (`B6a` is merged on `main`). Sibling lanes `A5b` (`src/Ravia.WebGpu/`) and `C5a` (`src/Ravia.Controls/`, `src/Ravia.Navigation/`) may run concurrently.

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m12.md`, `src/Ravia.Web/Rendering/`, `src/Ravia.Web/wwwroot/ravia-web.js`, and `doc/roadmap/lanes/lane-b-compiler-l10n-web.md`.

Mandatory Multi-Model Workflow (Wave 5B — Slice B6b / M12b.2: `Ravia.Web` Full DOM, Responsive, Top-Layer & Virtualization Parity):
1. Run `plan-critique-loop` (`doc/plans/lane-b-w6b-web-dom-parity.plan.md`) with a contrasting model for `plan-critic`, covering `ResizeObserver` → `ViewportInfo`/`BreakpointEpoch`, `matchMedia` → `AccessibilityPreferences`/`SystemColorScheme`, Top-Layer & CSS Anchor Positioning for `<Popover>`/`<Tooltip>`/`<Dialog>`/`<BottomSheet>`, `<RichText>`/`<SelectionArea>`, DOM `<Virtualize>` scroll windowing, and wheel/contextmenu/pointer/focus/drag-drop delegation (`0 B` steady-state GC). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` steady-state GC, `<= 1,000` LOC), verify with `make test-lane PROJECT=tests/Ravia.Web.Tests/Ravia.Web.Tests.csproj FILTER=LaneBW6b`, converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `B6b`, and stop for serial landing on `main`.
```

### Wave 6A Prompt (`B7a` — `M13b` `.ravia` Visual-FX Tailwind Tokens, `<SystemMaterial>` Lowering, LSP & `Ravia.Web` CSS Fallbacks)

```text
You are working as the **Lane B (Compiler Visual-FX Tokens, LSP & `Ravia.Web` CSS)** agent in `.worktrees/lane-b` (`M12` Waves 5A–5D and the `Pre-Wave-6` ABI header sync are merged on `main`). Sibling lanes `A6a` (`native/ravia_native/`, `src/Ravia.Gpu/`) and `D6a` (`src/Ravia.Host*/`, `src/Ravia.Bridge*/`) may run concurrently; independent `Lane F` (`M10`) and separate `M9` (Windows/Linux) are non-blockers.

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m13.md` (`FX1`, `FX7`), `src/Ravia.Compiler/Styling/TailwindParser.cs`, `src/Ravia.Compiler/WebCss/`, and `doc/roadmap/lanes/lane-b-compiler-l10n-web.md`.
Strict Boundaries: edit ONLY `src/Ravia.Compiler/`, `src/Ravia.LanguageServer/`, `src/Ravia.Web/Rendering/`, `src/Ravia.Web/wwwroot/ravia-web.css`, `samples/Ravia.Samples.M7d.Web/Showcases/WebVisualFxShowcase.ravia` (+ `.ravia.cs`), `tests/Ravia.Compiler.Tests/LaneBW7a*.cs`, `tests/Ravia.LanguageServer.Tests/LaneBW7a*.cs`, `tests/Ravia.Web.Tests/LaneBW7a*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneBW7aSnippets.cs`, and this file.

Mandatory Multi-Model Workflow (Wave 6A — Slice B7a / M13b: `.ravia` Visual-FX Tailwind Tokens, `<SystemMaterial>` Lowering, LSP & `Ravia.Web` CSS Fallbacks):
1. Run `plan-critique-loop` (`doc/plans/lane-b-w7a-fx-tokens-and-web-css.plan.md`) using `gemini-4-neon-high` for `plan-critic`, locking fork `FX7` (compile-time Tailwind tokens `backdrop-glass*`, `backdrop-fluted`, `shadow-inner*`, `bg-dither`, `bg-grain`, `animate-shimmer`, `ring-glow` + `RAV069` validation + LSP completions/hover, `<SystemMaterial>` lowering, and zero-Node progressive CSS equivalents in `ravia-generated.css` on `Ravia.Web` respecting `prefers-reduced-motion` / `prefers-reduced-transparency`). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` steady-state GC, `<= 1,000` LOC), verify with `make test-lane PROJECT=tests/Ravia.Compiler.Tests/Ravia.Compiler.Tests.csproj` & `make test-lane PROJECT=tests/Ravia.Web.Tests/Ravia.Web.Tests.csproj FILTER=LaneBW7a`, converge `fresh-context-review-loop` (`gemini-4-neon-high` Lens A + `gemini-4-neon-high` Lens B) + `spec-auditor`, tick `B7a`, and stop for serial landing on `main`.
```

### Wave 8A prompt (`B8a` — Compiler event slots and key parity)

```text
Take Lane B, B8a (M15b.1) only. Confirm M15.0 has merged and passed verification before starting.
Read AGENTS.md, doc/roadmap/m15-component-authoring.plan.md and its review, doc/roadmap/milestones/m15.md and the M15 checklist in doc/roadmap/lanes/lane-b-compiler-l10n-web.md.
Follow the lane playbook for planning, readiness and fresh-context review. Stay within the assigned paths.
Protect the simple event route in all compiler slot allocators. Prove generic markup, keyed loops, scope and Hot Reload parity with an explicit fixture. T2, T3.
Verify the LaneB showcase in samples/Ravia.Samples.M15. Keep the existing Render signature. Use filtered make test-lane checks and leave full gates to serial integration.
Record evidence, review verdict and outstanding checks in this lane.
```

### Wave 8B prompt (`B8b` — Web rendering adapters)

```text
Take Lane B, B8b (M15b.2) only. Confirm all of Wave 8A has merged and passed verification before starting.
Read AGENTS.md, doc/roadmap/m15-component-authoring.plan.md and its review, doc/roadmap/milestones/m15.md and the M15 checklist in doc/roadmap/lanes/lane-b-compiler-l10n-web.md.
Follow the lane playbook for planning, readiness and fresh-context review. Stay within the assigned paths.
Exercise scratch-builder fallback under generated Web parents, including translated repeated fragments. Preserve RenderWeb. T2, T5, T6.
Verify the LaneB showcase in samples/Ravia.Samples.M15. Keep the existing Render signature. Use filtered make test-lane checks and leave full gates to serial integration.
Record evidence, review verdict and outstanding checks in this lane.
```

### Serial after 8C prompt (`B8c` — Repository-wide Render migration)

```text
Take Lane B, B8c (M15b.3) only. Confirm all of Wave 8C has merged and passed verification before starting.
Read AGENTS.md, doc/roadmap/m15-component-authoring.plan.md and its review, doc/roadmap/milestones/m15.md and the M15 checklist in doc/roadmap/lanes/lane-b-compiler-l10n-web.md.
Follow the lane playbook for planning, readiness and fresh-context review. Stay within the assigned paths.
Freeze peers. Refresh the inventory, migrate the interface, base, generated code and consumers together. Rebuild clean and run T1–T8. Hand off a compiling commit to E8b.
Verify the LaneB showcase in samples/Ravia.Samples.M15. Run the serial integration gates in milestones/m15.md.
Record evidence, review verdict and outstanding checks in this lane.
```
