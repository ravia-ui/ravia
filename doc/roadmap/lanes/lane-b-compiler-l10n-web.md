# Lane B — `.ravia` Compiler, LSP, Compile-Time `l10n` & Phase-2 Web

| | |
|---|---|
| **Status** | ✅ Waves 1–3 (`B1`–`B3b`) Complete — Ready for Wave 4 (`B4` / `M11a` `@page` Typed Router, runnable immediately as Slot 3 alongside `M8` Wave 3B.3) |
| **Owned Paths (Read/Write)** | `src/Ravia.Compiler/`, `src/Ravia.LanguageServer/`, `src/Ravia/Localization/`, `src/Ravia.App/buildTransitive/Ravia.App.targets` (for `InvariantGlobalization` default), new `src/Ravia.Web*/` (Wave 3), `tests/Ravia.Compiler.Tests/`, `tests/Ravia.LanguageServer.Tests/`, `tests/Ravia.Tests/LaneB*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneB*Snippets.cs`, and this file |
| **Off-Limits (Read-Only)** | `native/ravia_native/`, `src/Ravia.Controls/`, `src/Ravia.RichText/`, `src/Ravia.Host*/`, `src/Ravia.Bridge*/`, `src/Ravia.Cli/`, `doc/roadmap/progress.md` |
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
- [ ] **Wave 4 (`B4` — `M11a`): Compile-Time `@page` Typed Router, `Routes.*` Builders & `RAV061` Route Validation *(runnable immediately alongside `M8` Wave 3B.3)***
  - Add `@page "/pattern/{Param:type}"` directive parsing + `[SupplyParameterFromQuery]` + `[RouteOptions(ParentPath, BranchId)]` discovery in `Ravia.Compiler`, emitting a zero-reflection `IRouteModule` targeting existing `Ravia.Navigation.RouteRegistry` (Constructor/`[Inject]` DI resolution via `IServiceProvider` + zero-boxing `ISpanParsable<T>` / `Enum.TryParse` parameter binding).
  - Emit strongly-typed static `Routes.*` navigation builder methods (`Routes.NoteInspectorPage(int noteId, string? tag = null)`), compile-time `RAV061` route-literal & duplicate-pattern diagnostics, and `Ravia.LanguageServer` completion/hover.
- [ ] **Wave 5 (`B5` — `M11e` Compiler Half): `[RaviaNativeModule]` Roslyn C#↔Swift/Kotlin Marshal & Stub Source Generator**
  - Emit NativeAOT-safe `[LibraryImport]` P/Invokes, UTF-8 span marshaling, pooled zero-GC `ManualResetValueTaskSourceCore<T>` `[UnmanagedCallersOnly]` async callback slots, Apple `@rpath` `NativeLibrary.SetDllImportResolver` boilerplate, and cached Android JNI method-ID bindings from safe `[RaviaNativeModule]` partial C# declarations, plus Swift `protocol`/`@_cdecl` & Kotlin `@JvmStatic` stub emitters consumed by `ravia plugin codegen`.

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
