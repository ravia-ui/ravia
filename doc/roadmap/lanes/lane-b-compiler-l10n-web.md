# Lane B — `.ravia` Compiler, LSP, Compile-Time `l10n` & Phase-2 Web

| | |
|---|---|
| **Status** | ⬜ Ready for Wave 1 (after `0.1.0-alpha.3` baseline commit) |
| **Owned Paths (Read/Write)** | `src/Ravia.Compiler/`, `src/Ravia.LanguageServer/`, `src/Ravia/Localization/`, `src/Ravia.App/buildTransitive/Ravia.App.targets` (for `InvariantGlobalization` default), new `src/Ravia.Web*/` (Wave 3), `tests/Ravia.Compiler.Tests/`, `tests/Ravia.LanguageServer.Tests/`, `tests/Ravia.Tests/LaneB*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneB*Snippets.cs`, and this file |
| **Off-Limits (Read-Only)** | `native/ravia_native/`, `src/Ravia.Controls/`, `src/Ravia.RichText/`, `src/Ravia.Host*/`, `src/Ravia.Bridge*/`, `src/Ravia.Cli/`, `doc/roadmap/progress.md` |
| **Master Roadmap** | [`../flutter-parity-parallel-roadmap.md`](../flutter-parity-parallel-roadmap.md) |

---

## 1. Wave Queue & Checklist

- [ ] **Wave 1 (`B1` — `M7b.1`): Compile-Time `.arb` / `.l10n.json` CLDR Plural Source Generator & ICU Globalization Fix**
  - Build a zero-reflection Roslyn Incremental Source Generator (inside `Ravia.Compiler` or `Ravia.Localization.Generators`) compiling `.arb` / `.ravia.l10n.json` catalogs (`AdditionalFiles` / `<RaviaLocalization>`) into strongly-typed C# lookup & formatting methods.
  - Support typed placeholders (`{count}`, `{name}`, `{date:d}`), **CLDR cardinal/ordinal plural rules** (`zero`/`one`/`two`/`few`/`many`/`other` across major language families including English, Polish/Slavic, Arabic, Romance, CJK), and `select`/gender branches—emitting UTF-8 directly into `FrameArena` via `ArenaInterpolatedStringHandler` (`0 B` steady-state GC) while hooking `RaviaComponent.Localization` epoch invalidation.
  - Change `src/Ravia.App/buildTransitive/Ravia.App.targets` desktop Release default so `<InvariantGlobalization>` is no longer forced to `true` behind app authors' backs (preserving `CultureInfo` date/number/currency formatting unless explicitly opted in).
- [ ] **Wave 2 (`B2` — `M7b.2`): `@typeparam T` Generic `.ravia` Components, `@ref`/`@inherits` & Logical RTL / Per-Side Border Tokens**
  - Add `@typeparam T` (including multiple type parameters, `where` constraints, and C# generic type inference from `[Parameter]` expressions) in `RazorParser`, `RazorCodeEmitter`, and `Ravia.LanguageServer` (`VirtualCSharpProjector`).
  - Add `@inherits BaseClass`, `@ref="_field"` component capture, `@bind:after` / `@bind:event`, and 2–3 value tuple overloads in `KeyedEventTable` (lifting the single-arg `RAV028` limit).
  - Add logical RTL Tailwind tokens (`ps-*`/`pe-*`, `ms-*`/`me-*`, `start-*`/`end-*`, `text-start`/`text-end`, `rounded-s-*`/`e-*`) and per-side border tokens (`border-t-*`, `border-r-*`, `border-b-*`, `border-l-*`).
- [ ] **Wave 3 (`B3` — `M7d`): Phase-2 Web (`Ravia.Web` Semantic HTML + `Ravia.WebGpu` Canvas) *(depends on `B2`)***
  - Target-neutral `.ravia` compiler mode emitting **`Ravia.Web`** (`net11.0-browser` Blazor WASM + `[JSImport]`, zero `IJSRuntime` in app code, semantic HTML + Tailwind CSS, HTML5 `<video>`, `MapLibre GL JS`) and **`Ravia.WebGpu`** (`ravia_native` WASM + WebGPU `<canvas>`), plus Web browser bridges (`PushManager` VAPID, `beforeunload` ↔ `ICanDeactivate`, `history.replaceState`, `BroadcastChannel`, file download, `window.print()`).

---

## 2. Copy-Paste Agent Prompts

### Wave 1 Prompt (`B1` — Compile-Time `.arb` / `.l10n.json` CLDR Plural Source Generator)

```text
You are working as the **Lane B (Compiler, LSP & Localization)** agent in an isolated git worktree of Ravia UI. Other agents are working concurrently in other worktrees on this same Mac.

Start by reading, in order:
1. AGENTS.md (and load the `ravia-csharp` skill)
2. doc/roadmap/flutter-parity-parallel-roadmap.md
3. doc/roadmap/lanes/README.md
4. doc/roadmap/lanes/lane-b-compiler-l10n-web.md
5. src/Ravia/Localization/ILocalization.cs, src/Ravia.Compiler/, src/Ravia.App/buildTransitive/Ravia.App.targets

Strict Multi-Agent Lane Boundaries:
- You may ONLY edit files under `src/Ravia.Compiler/`, `src/Ravia.LanguageServer/`, `src/Ravia/Localization/`, `src/Ravia.App/buildTransitive/Ravia.App.targets` (strictly for the `InvariantGlobalization` default), `tests/Ravia.Compiler.Tests/`, `tests/Ravia.LanguageServer.Tests/`, new `tests/Ravia.Tests/LaneBW1LocalizationTests.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneBW1Snippets.cs`, a dedicated Learn doc page, and `doc/roadmap/lanes/lane-b-compiler-l10n-web.md`.
- Do NOT edit `native/ravia_native/`, `src/Ravia.Controls/`, `src/Ravia.Host*/`, `src/Ravia.Bridge*/`, `src/Ravia.Cli/`, `RaviaUi.slnx`, or `doc/roadmap/progress.md`.
- Run fast scoped tests ONLY (`dotnet test tests/Ravia.Compiler.Tests/Ravia.Compiler.Tests.csproj`, `dotnet test tests/Ravia.LanguageServer.Tests/Ravia.LanguageServer.Tests.csproj`, `dotnet test tests/Ravia.Tests/Ravia.Tests.csproj --filter LaneBW1`). Do NOT run full `make ci` or `make aot-check` concurrently.

Your Task (Wave 1 — Slice B1: Compile-Time CLDR Plural `l10n` Source Generator & ICU Fix):
1. Run `plan-critique-loop` to write and lock `doc/plans/lane-b-w1-cldr-l10n-codegen.plan.md` covering `.arb` / `.l10n.json` schema, compile-time diagnostics for missing keys/mismatched placeholders across locales, compiled CLDR plural/select switches (`en`, `pl`/Slavic, `ar`, `de`/`fr`/`es`, CJK), zero-GC UTF-8 `ArenaInterpolatedStringHandler` emission (`0 B` steady-state GC), LSP completion/hover integration, and removing the forced `InvariantGlobalization=true` desktop footgun.
2. Implement `B1` (`IsAotCompatible=true`, zero warnings, `<= 1,000` LOC per non-test file), verify `0 B` GC localized plural rendering in `RaviaTestHost`, run `implement-review-fix` (scoped to Lane B tests), tick `B1` in `lane-b-compiler-l10n-web.md`, and stop for coordinator serial merge.
```

### Wave 2 Prompt (`B2` — `@typeparam T` Generic `.ravia` Components & Directives)

```text
You are working as the **Lane B (Compiler & LSP)** agent in an isolated git worktree of Ravia UI (`B1` is merged on `main`).

Read `AGENTS.md` (`ravia-csharp`), `doc/roadmap/flutter-parity-parallel-roadmap.md`, `doc/roadmap/lanes/README.md`, and `doc/roadmap/lanes/lane-b-compiler-l10n-web.md`. Respect Lane B's directory boundaries and scoped-test rules.

Your Task (Wave 2 — Slice B2: `@typeparam T` Generic `.ravia` Components, `@ref`/`@inherits` & Logical RTL Tokens):
1. Run `plan-critique-loop` for `doc/plans/lane-b-w2-generics-and-directives.plan.md` covering `@typeparam T` (constraints + parameter type inference + `ComponentHost` zero-boxing parameter diffing + Hot Reload safety + `VirtualCSharpProjector` LSP projection), `@inherits`, `@ref`, `@bind:after`/`@bind:event`, multi-arg zero-GC `KeyedEventTable`, and logical RTL Tailwind tokens (`ps-*`/`pe-*`, `ms-*`/`me-*`, `text-start`/`end`).
2. Implement, verify with compiler + LSP + `0 B` GC `RaviaTestHost` generic component tests, update `lane-b-compiler-l10n-web.md`, and stop for coordinator serial merge.
```

### Wave 3 Prompt (`B3` — Phase-2 `Ravia.Web` Semantic HTML & `Ravia.WebGpu`)

```text
You are working as the **Lane B (Compiler & Web Backend)** agent in an isolated git worktree of Ravia UI (`B2` is merged on `main`).

Read `AGENTS.md`, `doc/03-cross-platform-and-mobile.md` (§5 Phase-2 Web Strategy & Guardrails), `doc/roadmap/flutter-parity-parallel-roadmap.md`, `doc/roadmap/lanes/README.md`, and `doc/roadmap/lanes/lane-b-compiler-l10n-web.md`.

Your Task (Wave 3 — Slice B3: Target-Neutral `.ravia` Compiler & `Ravia.Web` / `Ravia.WebGpu`):
1. Run `plan-critique-loop` for `doc/plans/lane-b-w3-phase2-web.plan.md` locking the target-neutral `.ravia` boundary (`Ravia.Web` `net11.0-browser` `[JSImport]` with zero `IJSRuntime` in app code, semantic HTML + Tailwind CSS + `MapLibre GL JS` + CSS Anchor Positioning popovers, alongside `Ravia.WebGpu` canvas and browser bridges).
2. Implement, verify portable `.ravia` views compile cleanly to both `Ravia.Gpu` and `Ravia.Web`, update `lane-b-compiler-l10n-web.md`, and stop for coordinator serial merge.
```
