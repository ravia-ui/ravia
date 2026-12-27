# Lane B — `.ravia` Compiler, LSP, Compile-Time `l10n` & Phase-2 Web

| | |
|---|---|
| **Status** | ⬜ M15 queued · ✅ Complete through `M13`/`M14` (`B1`–`B7a`; `M14` needed no compiler changes) — all slices shipped on `main` (Visual Studio extension moved to [Lane G](lane-g-windows-host.md) `G5`) |
| **Next after alpha.5** | ⬜ [M15](../milestones/m15.md) · B8a → B8b → serial B8c |
| **After M15** | ⬜ [M9.0 → verified M9.1](../milestones/m9.md#3-order-and-next-step) → [M9c decision](../milestones/m9.md#m9c-reassessment) → [M16](../milestones/m16.md) → [M17](../milestones/m17.md) → [M18](../milestones/m18.md) → [M19](../milestones/m19.md) |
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

- [x] **Wave 8A (`B8a` — `M15b.1`)** Compiler event slots and key parity. Start after M15.0 has merged and passed verification.
  - Design · [Razor and fragments — Lowering model](../design/m15/razor-and-fragments.md#lowering-model) · Locked plan: [`doc/plans/m15-b8a.plan.md`](../../plans/m15-b8a.plan.md)
  - Protect the simple event route in all compiler slot allocators. Prove generic markup, keyed loops, scope and Hot Reload parity with an explicit fixture. T2, T3.
  - [M16 compatibility](../milestones/m15.md#m16-compatibility-gate) · Preserve type metadata across assemblies and verify remount identity.
  - **Converged (`lane/b-w8a`, ready for serial integration):** Extracted `src/Ravia.Compiler/Emission/RazorCodeEmitter.Dispatch.cs` (`93` LOC; `MaxGeneratedEventSlot = 65534`, unified `TryAllocateEventSlot`, `SimpleEventSlot` forwarding first; `RazorCodeEmitter.cs` reduced `987 → 930` LOC); cross-assembly `ComponentMetadataTable` (`AssemblyName`, `CurrentAssemblyName`, `IsExternAliasOnly`, `IsSymbolAccessibleWithin` foreign-internal filtering, `AllCandidates` multi-arity collapse, `isCrossAssemblyAmbiguous` non-fallthrough; max non-test file `980` LOC); `ImageCompilerTests.cs:44` split fix; public-only `LaneBShowcasePage.ravia{,.cs}` (`SimpleButtonKey = 0x5349_4D50u`); `LaneBM15CompilerSlotsAndParityTests.cs` (`B8a-MF1`–`B8a-MF7`). Verification: `dotnet build samples/Ravia.Samples.M15/Ravia.Samples.M15.csproj -nr:false -p:TreatWarningsAsErrors=true` (`0` warnings/errors); `make test-lane PROJECT=tests/Ravia.Compiler.Tests/Ravia.Compiler.Tests.csproj` (`353/353` PASS, warmed `0 B` GC in `B8a-MF3` & `B8a-MF4`); `make test-lane PROJECT=tests/Ravia.LanguageServer.Tests/Ravia.LanguageServer.Tests.csproj` (`66/66` PASS); `dotnet format --no-restore --verify-no-changes` PASS. Review: 2-round dual-lens (`neon-b-a-r2: clear`, `neon-b-b-r2: clear`, `0` C/H/M remaining) + `spec-auditor: met`. Full `make ci` / `make aot-check` / `make docs` deferred to serial integration.
- [x] **Wave 8B (`B8b` — `M15b.2`)** Web rendering adapters. Start after all of Wave 8A has merged and passed verification.
  - Design · [Razor and fragments — Walk a forwarded template](../design/m15/razor-and-fragments.md#walk-a-forwarded-template) · Locked plan: [`doc/plans/m15-b8b.plan.md`](../../plans/m15-b8b.plan.md) · Review: [`doc/plans/m15-b8b.review.md`](../../plans/m15-b8b.review.md)
  - Exercise scratch-builder fallback under generated Web parents, including translated repeated fragments. Preserve RenderWeb. T2, T5, T6.
  - [M16 compatibility](../milestones/m15.md#m16-compatibility-gate) · Repeat the placement-marker and owner test in Web fallback.
  - **Converged (`lane/b-w8b`, ready for serial integration):** Eliminated the split by-value `FrameBuilder` copy in `RaviaWebHost.cs` (`969` LOC `<= 975`); added `internal RenderRootFallback` and guarded `internal CloseScratchRoot()` on `WebTreeBuilder.Components.cs` (`625` LOC `<= 650`); routed Tier-3 child scratch fallback through `_scratchFrameBuilder.RenderOwned(child, childId)` (`0` direct `.Render(` calls remaining in `src/Ravia.Web/`); added upfront `ValidateFragmentOwnerMounted` check in both `WebTreeBuilder.InvokeFragment` overloads before `_fragments.TryGet` and `MarkFrameReadRawViewportSize()`; updated `LaneBShowcasePage.ravia{,.cs}` with stable `(uint)item.Id` `KeySelector` on `LaneBTaggedList` and compact `LaneBPlacementCard` (cascading `LaneBPlacementMarker`, `b.Button`, forwarded slot, scoped `b.Canvas`); added compiled `.ravia` (`RaviaEmitWeb=true`) `LaneBM15WebParentFixture.ravia{,.cs}` and `LaneBM15WebAdaptersTests.cs` (`B8b-MF1`–`B8b-MF8` in `[Collection("WebZeroGc")]`, `0 B` steady-state GC); qualified `Ravia.Samples.M7d.Web.RaviaWebGeneratedCss.Stylesheet` in Lane B-owned `LaneBW6aWebCssAndAssetTests.cs` & `LaneBW7aWebVisualFxTests.cs` to avoid shadowing by the test assembly's generated CSS class. Verification: `dotnet build samples/Ravia.Samples.M15/Ravia.Samples.M15.csproj -nr:false -p:TreatWarningsAsErrors=true` (`0` warnings/errors); `Ravia.Web.Tests` (`186/186` PASS); `Ravia.Compiler.Tests` `B8a_MF7` (`1/1` PASS); `dotnet format whitespace --no-restore --verify-no-changes` PASS. **Review Verdict:** R1 dual-lens (`Lens A R1: clear`, `Lens B R1: clear`, `0` C/H/M) + `spec-auditor: met`. Full `make ci`, `make aot-check`, `make docs`, and post-merge Web scoped-Canvas integration test run at serial integration.
- [x] **Serial after 8C (`B8c` — `M15b.3`)** Repository-wide Render migration. Start after all of Wave 8C has merged and passed verification.
  - Design · [Component authoring — Author contract](../design/m15/component-authoring.md#author-contract) · [Razor and fragments — Migration and acceptance](../design/m15/razor-and-fragments.md#migration-and-acceptance) · Locked plan: [`doc/plans/m15-b8c.plan.md`](../../plans/m15-b8c.plan.md) · Review: [`doc/plans/m15-b8c.review.md`](../../plans/m15-b8c.review.md)
  - Freeze peers. Refresh the inventory, migrate the interface, base, generated code and consumers together. Rebuild clean and run T1–T8. Hand off a compiling commit to E8b.
  - [M16 compatibility](../milestones/m15.md#m16-compatibility-gate) · Check the cache and identity seams survive the signature migration.
  - **Shipped (`d0262a7` on `main`):** Migrated `IRaviaComponent.Render` & `RaviaComponent.Render` (`src/Ravia/Components/RaviaComponent.cs`, `977` LOC, with XML docs pointing to `FrameBuilder.OwnerId` & `FrameBuilder.RenderChild`) to single-arg `Render(scoped ref FrameBuilder b)` with zero 2-arg shim; updated `FrameBuilder.Ownership.cs` (`component.Render(ref this);`), `WebCameraAdapterRegistry.cs` (`rec.View.Render(ref fb);`, `0` new `InternalsVisibleTo`), and `RazorCodeEmitter.cs` (`932` LOC) to emit `global::Ravia.ComponentId selfId = b.OwnerId;` unconditionally (`RazorCodeEmitter.Dispatch.cs` `93` LOC; zero warnings under `// <auto-generated/>` + `TreatWarningsAsErrors=true`, restores `CS0136` against user `selfId` shadowing while keeping explicit `selfId` on fragment thunks & generic child helpers); atomically migrated all `376` consumer files (`916` signatures, incl. `12` `Ravia.Three*`/`Samples.M10.Shared` files, `2` `.ravia` `@code` files, `30` Learn snippets incl. `FluentCard.cs`/`M15Components.cs`, `2` template tests, and out-of-solution `RecoveryRoot.cs`), all `22` direct component `.Render` call sites, `LaneCShowcasePage.cs` (removed dead pre-A8a fallback; test asserts ownerless rejection), `Alpha3CompilerTests.cs:223` stub, `doc/02` & `doc/05` design docs, and `4` Learn docs (`fluent-builder`, `index`, `lifecycle-and-state`, `animations`); added `LaneBM15RenderCutoverTests.cs` (`B8c-MF1`–`MF4`, incl. `CS0136` shadowing regression & `doc/0*.md` audit) and `LaneBM15RenderCutoverAndCacheTests.cs` (`B8c-MF2b`, `MF5`–`MF6`, `MF8`). **Mandatory migration notice:** all external/independent consumers (`M10` Lane F, `M6c.2b` `pt_app`, and downstream libraries) must rebase, clean `obj/`, rebuild against the matching 1-arg `Ravia` + `Ravia.Compiler`, and perform a full Debug restart across the signature cutover (no binary-compatibility shim or Hot Reload across the abstract signature break); `E8b` must bump version past `0.1.0-alpha.5` before `make pack` / external NuGet validation. **Verification:** `dotnet format --verify-no-changes` (`0` diffs); strict `RaviaUi.slnx --no-incremental -p:TreatWarningsAsErrors=true` (`0` C# warnings, `0` errors) + `Ravia.Verification.Timeout.Mac.csproj` (`0` warnings/errors) + Roslyn compile of migrated template tests PASS; `0` Rust/ABI changes (`ravia_native` clippy `0` warnings; `cargo llvm-cov` blocked only by macOS Xcode 27 `librustversion` proc-macro alignment outside `B8c` scope); full C# suite **`3,842/3,842`** verified passing (`Ravia.Tests` `1,510/1,510` [pre-existing async `MF8_MapView` Coverlet-load flake passed standalone `1/1`], `Ravia.Compiler.Tests` `362/362`, `Ravia.LanguageServer.Tests` `67/67`, `Ravia.Web.Tests` `194/194`, `Ravia.Three.Tests` `1,709/1,709`), merged C# line coverage **`90.30%`** (`271,054/300,158`); Release `RAVIA_ENFORCE_BENCH_CEILINGS=1` `9/9` PASS @ `0 B` GC (`Frag1000` `p95=0.3267 ms`, `-7.8%` vs `sync-baseline`); Release NativeAOT `14/14` `AOT_PROJECTS` PASS incl. `M14` GPU+CPU and `M15` `--smoke-check` (`13.63 ms` swapchain, `20.32 ms` first frame, `36.61/39.50 MiB`, `mean=1.280 ms`/`p95=1.343 ms`, `0` idle, `0 B` GC) + `--tab=b..e` + `--renderer=software --tab=d` PASS; `make docs` PASS (`0` DocFX warnings, `2,029` Starlight pages, Release `Ravia.Learn.Snippets` `0` warnings). **Review:** 2-round dual-lens (`Lens A R2: clear`, `Lens B R2: 0 C/0 H`) + `spec-auditor: met` + external code review (`6/7` applied, `#3` version bump deferred to `E8b` pre-pack).

### [M16 Global styling and runtime appearance](../milestones/m16.md)

[Design](../m16-global-styling.plan.md) · [review](../m16-global-styling.review.md) · [Wave 9 rules](README.md#waves-912-ownership). Use only the listed M16 paths plus this tracker, LaneBM16* tests and the LaneB sample route.

- [x] **Wave 9A (`B9a` — `M16b`)** Stylesheet parser. Start after M16.0 has merged and passed verification.
  - Design · [Stylesheet language — Grammar and property inventory](../design/m16/stylesheet-language.md#grammar-and-property-inventory) · [Style resolution — Merge algorithm](../design/m16/style-resolution.md#merge-algorithm)
  - Collect AdditionalFiles incrementally. Parse target names, classes, @apply, direct properties and tokens with source spans. Reject cycles, unknowns, invalid units and conflicting aliases deterministically. Verify T1, T3.
  - Scope: `src/Ravia.Compiler/Styling/, src/Ravia.Compiler/buildTransitive/`.
  - **Converged (`lane/b-m16-9a`, base `e790b90` / `M16.0` `584f571`, ready for serial `A → B → C` merge + `F1` proof):** Added target-timed non-recursive project-root `Styles\*.ravia.css` discovery (`_RaviaPrepareStylesheets` + `_IsDefaultRaviaStylesheet` in `Ravia.Compiler.props` `200` LOC, never `**/Styles/*.ravia.css`), standalone `RaviaStylesheetGenerator` (`187` LOC; `.WithTrackingName(...)`, cross-platform `\`→`/` `IsProjectRootStylesheetFile`, read-only `ravia.theme.{css,json}` context suppressing duplicate theme diagnostics, zero emitted `.g.cs` in `B9a`), `CustomThemeModel.cs` (`447` LOC) + `CustomThemeParser.NonColorTokens.cs` (`521` LOC) + `CustomThemeParser.cs` (`871` LOC, surgical diff) exposing `HasExplicitLight`/`HasExplicitDark` & raw non-color token overlay, `ComponentStyleModel.cs` (`712` LOC; `-0f→+0f` canonicalized multi-channel IR), `ComponentStyleParser.cs` (`611` LOC) + `ComponentStyleParser.Values.cs` (`824` LOC), `ComponentStyleResolver.cs` (`484` LOC) + `ComponentStyleResolver.Apply.cs` (`913` LOC; helper source-order barriers, ascending utility rank `r0→r3`, `disabled:` + `TailwindParser` prefix validation, mutually exclusive `EffectFlags` & clear-then-tint reconciliation, RTL peer edges, iterative 3-color `@apply` cycles `RAV097`, injectable `RAV099` hash collision hook), `LaneBShowcasePage.cs` (`194` LOC), and `B9a-MF1`–`B9a-MF8` in `LaneBM16StylesheetParserTests.cs` & `LaneBM16ShowcaseTests.cs`. Gates: `Ravia.Samples.M16` build (`0` warnings), `Ravia.Compiler.Tests` (`24/24` PASS), `Ravia.Tests` (`5/5` PASS, `0 B` steady-state GC), `dotnet format whitespace --verify-no-changes` (`0` diffs). Review: 2-round dual-lens (`Lens A R1: 3H/1M` fixed → `Lens A R2: 0C/0H/2M` fixed & re-verified; `Lens B R1: 2H/1M/1L` fixed → `Lens B R2: clear`, `0C/0H/0M/1L` fixed), `spec-auditor: met` (`Gemini Neon (High)`). Full `make ci`, `make aot-check`, `make docs`, and `F1` proof deferred to serial merge on `main`.
- [x] **Wave 9B (`B9b` — `M16c`)** Generated providers. Start after Wave 9A and the [verified M9c.1 and M9c.2 handoff](../milestones/m9.md#3-order-and-next-step).
  - Design · [Stylesheet language — Build and rejection tests](../design/m16/stylesheet-language.md#build-and-rejection-tests) · [Style resolution — Merge algorithm](../design/m16/style-resolution.md#merge-algorithm) · Locked plan: [`doc/plans/m16-b9b.plan.md`](../../plans/m16-b9b.plan.md) · Review: [`doc/plans/m16-b9b.review.md`](../../plans/m16-b9b.review.md)
  - Bind direct Razor class references across providers. Test a missing class and removal of stale effects after switching.
  - Compile named styles, base component rules, tokens and library manifests to typed tables. Include controls emitted inside prebuilt libraries. Verify a collision diagnostic and two independently built consumers. Verify T1, T3.
  - Scope: `src/Ravia.Compiler/`.
  - **Converged (`lane/b-m16-9b`, base `1d0b856` / `M9c` `9144cbe`, ready for serial merge + `F2` proof):** Added incremental symbol-free/span-free `StyleManifestTable.cs` (`812` LOC; `ForAttributeWithMetadataName` for classes/records + `ReferencedAssemblySymbols` metadata-only import with zero reflection/`InternalsVisibleTo`, 20 `ravia/*` primitives with `Column→ravia/Col`, dotted aliases, forbidden `"ravia"` alias, handwritten manifest dedup & mismatch `RAV095`, cross-namespace duplicate `RAV094`, order-independent `RAV099`), `ComponentStyleEmitter.cs` (`854` LOC) + `ComponentStyleEmitter.Patches.cs` (`572` LOC) emitting T3 error-gated `RaviaStyleManifest.g.cs` and `RaviaStyleProviders.g.cs` (`DesignSystems` incl. zero-GC cached `AllIds` + `CreateAllIds()`, `RaviaStyleClasses`, `RaviaStyleTokens` incl. implicit `Default`, `RaviaStyleProviders` with delegate-free `Volatile`/`Interlocked` caching, `ResetCache()`, `Create*`/`CreateAll`/`TryCreate`/`TryGet`, `#if DEBUG` metadata stripping, single-ctor `private static StyleOverride` factories with RTL peers and zero `static readonly` style fields), non-color `RaviaThemeTokens.{Spacing,Radius,FontSize}` in `CustomThemeModel.cs` (`470` LOC), read-only `StylesheetPublicClassCatalog.cs` (`284` LOC; tracked `RaviaRazor.StylesheetPublicClasses`) + `TailwindParser.PublicClasses.cs` (`103` LOC; case-sensitive lookup, `RAV096` missing systems incl. implicit `Default`, `RAV098` prefixed/duplicate `PublicClass`), `RazorCodeEmitter.PublicClasses.cs` (`702` LOC) + `RazorCodeEmitter.PublicClasses.Components.cs` (`380` LOC) + `ComponentMetadataTable.Styles.cs` (`120` LOC) lowering direct Razor `Class="..."` public classes on primitives, `<RichText>` (`RAV036` on `<Span>`), and custom/pure-data-generic components (loop-safe `[InlineArray]` buffers, `ILocalStyleBuckets`, `CursorStyle` in `NodeExtPatch`, single-pass `__BuildPublicClassStyle`, container typography inheritance, `RaviaEmitWeb=true` safety, zero-style fast path preserved), upgraded interactive `LaneBShowcasePage.cs` (`305` LOC), and added `LaneBM16GeneratedProvidersTests.cs` + `LaneBM16GeneratedProvidersTests.Regressions.cs` (`B9b-MF1`–`B9b-MF8` + matrix/regression suites). Every modified/added non-test `.cs` file is `<= 989` LOC (`max: RazorCodeEmitter.M5a.cs` `989` LOC). **Gates:** `dotnet build samples/Ravia.Samples.M16/Ravia.Samples.M16.csproj --no-restore -nr:false -p:TreatWarningsAsErrors=true` (`0` warnings/errors); `make test-lane PROJECT=tests/Ravia.Compiler.Tests/Ravia.Compiler.Tests.csproj` (`401/401` PASS, `0 B` steady-state GC); `make test-lane PROJECT=tests/Ravia.Tests/Ravia.Tests.csproj FILTER="LaneBM16|Wave9AM16|PreWave9M16"` (`5/5` PASS, `0 B` steady-state GC, `49/49` files `<= 1,000` LOC); `dotnet format whitespace --no-restore --verify-no-changes` (`0` diffs). **Review:** 2-round fresh-context dual-lens (`Gemini Neon (High)`: R1 `Lens A 4H/4M/2L`, `Lens B 2H/2M/3L`, `spec-auditor 4 blocking` → all fixed with regression tests → R2 `Lens A 0C/0H/2M/1L` fixed & verified, `Lens B clear` (`0C/0H/0M/1L` fixed & verified), `spec-auditor: met`). Full `make ci`, `make aot-check`, `make docs`, and `F2` cross-lane integration deferred to serial merge on `main`.
- [x] **Wave 9C (`B9c` — `M16e.1`)** Variants and scopes. Start after all of Wave 9B has merged and passed verification.
  - Design · [Stylesheet language — Grammar and property inventory](../design/m16/stylesheet-language.md#grammar-and-property-inventory) · [Style resolution — Parts and opt-out](../design/m16/style-resolution.md#parts-and-opt-out) · Locked plan: [`doc/plans/m16-b9c.plan.md`](../../plans/m16-b9c.plan.md) · Review: [`doc/plans/m16-b9c.review.md`](../../plans/m16-b9c.review.md)
  - Lower variants, StyleScope, Unstyled and declared parts through the sync contract. Generate typed selectors for handwritten controls. Show nested scope restoration and a variant spelling error. Verify T2, T3.
  - Scope: `src/Ravia.Compiler/`.
  - **Converged (`lane/b-m16-9c`, base `059e777` / Wave 9B `52ce7d8`, ready for serial merge + `F3` proof):** Added `StylesheetPublicClassCatalog.Selectors.cs` (`478` LOC; cross-system public variant/scope catalogs with per-target completeness, `TargetStyleHints` splitting base vs. per-variant `Hover`/`Active`/`Focus` flags, Levenshtein did-you-mean via `TailwindSuggestions.ComputeDistance`), `RaviaRazorGenerator.Styles.cs` (`82` LOC; incremental `RaviaRazor.StylesheetPublicClasses` + `RaviaStylesheet.EmissionInput`), `ComponentStyleEmitter.Selectors.cs` (`341` LOC; `RaviaStyleSelectors.g.cs` with `RaviaStyleTargets`/`Parts`/`Variants`/`Scopes`, 3-pass deterministic naming, `Object`/class-name collision seeding, `"Ravia.Generated"` fallback, and empty-file suppression), `RazorCodeEmitter.StyleSelectors.cs` (`577` LOC) + `RazorCodeEmitter.M5a.NodeExt.cs` (`299` LOC) lowering `Variant`/`Unstyled` on all 20 primitives (preserving `Golden/B9b_MF7_ZeroStyleHome.expected.txt` zero-style fast path, `__HasActiveStyleFocus` probing all 4 `ApplyOriginLayers` shapes, non-`Unstyled` `InteractionFlags` propagation), lexical `<StyleScope>` / `<Ravia.StyleScope>` (`try/finally` `PushStyleScope`/`Dispose`, `<ChildContent>` unwrapping, `@key` native/Web parity, `HasDirectTooltipChild` traversal, zero visual wrapper nodes, null/whitespace-safe `__ToStyleScopeId`/`__ToStyleVariantId`), custom component `Variant` / `StyleVariant` / `Unstyled` forwarding (`Chip.Variant` preserved + `RAV098` conflict/missing-param diagnostics), `@part` validation + emission (`RAV095` unknown part with available parts, `RAV099` `DeclaredScopes` collision checks), updated `LaneBShowcasePage.cs` (`400` LOC; nested scope restoration + exception rollback + variant spelling diagnostic), and added `LaneBM16VariantsScopesAndPartsTests{,.Regressions}.cs` + `LaneBM16F3View.ravia` + `LaneBM16ShowcaseTests.cs` (`B9c-MF1`–`B9c-MF8`). Every modified/added non-test `.cs` file is `<= 975` LOC (`max: RazorCodeEmitter.Generics.cs` `975` LOC). **Gates:** `dotnet build samples/Ravia.Samples.M16/Ravia.Samples.M16.csproj -c Debug --no-restore -nr:false -p:TreatWarningsAsErrors=true` (`0` warnings/errors); `make test-lane PROJECT=tests/Ravia.Compiler.Tests/Ravia.Compiler.Tests.csproj` (`418/418` PASS, incl. `40/40` `LaneBM16*`, `0 B` steady-state GC); `make test-lane PROJECT=tests/Ravia.Tests/Ravia.Tests.csproj FILTER="LaneBM16|Wave9AM16|Wave9BM16|PreWave9M16"` (`8/8` PASS, `0 B` steady-state GC, real `Chip` + cross-assembly `Acme/Button` F3 check); `dotnet format whitespace --no-restore --verify-no-changes` (`0` diffs). **Review:** 2-round fresh-context dual-lens (`Lens A R2: clear`, `Lens B R2: clear`, `spec-auditor delta R2: met`). Full `make ci`, `make aot-check`, `make docs`, and `F3` cross-lane integration deferred to serial merge on `main`.
- [x] **Wave 9D (`B9d` — `M16g.1`)** Web cascade. Start after all of Wave 9C has merged and passed verification.
  - Design · [Style resolution — Merge algorithm](../design/m16/style-resolution.md#merge-algorithm) · [Runtime appearance — Invalidation protocol](../design/m16/runtime-appearance.md#invalidation-protocol) · Locked plan: [`doc/plans/m16-b9d.plan.md`](../../plans/m16-b9d.plan.md) · Review: [`doc/plans/m16-b9d.review.md`](../../plans/m16-b9d.review.md)
  - Generate reachable rules for all registered systems and library targets. Switch root attributes atomically. Compare computed style and bounds with the managed fixture including active state and RTL. Verify T1, T6.
  - Scope: `src/Ravia.Compiler/WebCss/, src/Ravia.Web/Rendering/`.
  - **Converged (`lane/b-m16-9d`, base `6d4a3b0`, ready for serial merge + `F4` proof):** Unified both M16 and legacy `WebCssStylesheetEmitter` to Native's locked **state-outer, breakpoint-inner** `@layer` cascade (`Base[None..Xl] → Hover..Disabled[None..Xl]`, origin sub-layers `default < global < scope < variant < local`, utility ranks `r0..r3`, `ravia-a11y` strictly last, structural primitive defaults in `ravia-orig-default`, self-contained `@layer ravia-reset` composition variable resets, unconditional `--ravia-bg-current`/`--ravia-bg-solid` via `IsGuaranteedOpaqueColor`); added `WebCssDesignSystemEmitter{,.Declarations}.cs` (`932`/`744` LOC) emitting reachable multi-system, library-target, `@scope` (`d0..d7`), `.variant`, `@part`, strict public `.class`, non-color `@theme`, `:where(:dir(ltr|rtl))` RTL, reduced-transparency/high-contrast, and `*ResetPrior`/glass-clear rules; wired Web M16 metadata hooks (`RazorCodeEmitter.Web.M16Styles.cs`, Option A `HasActiveStyleContext`, Case 2 `ActiveStyleProvider` invalidation, `WebTreeBuilder.M16Styles.cs`, `WebTreeDiffer.M16Styles.cs`, `WebFrameArenaStyleEmitter` custom slots/per-side borders, `RaviaWebHost.Appearance.cs`, `ravia-web{,-parity}.js`, `ravia-web.css`) for atomic root-attribute switching (`data-ravia-system`/`theme`/`reduced-transparency`/`high-contrast`) preserving DOM identity, focus/selection, and scroll at `0 B` steady-state GC; upgraded `LaneBShowcasePage.cs` (`443` LOC) and added real compiler-emitted CSS vs `StyleResolver` oracle parity + live `RaviaWebHost` tests (`LaneBM16WebCascade{Emitter,OracleParity}Tests.cs`, `LaneBM16WebCascade{Evaluator,Tests}.cs`). Every modified/added non-test file is `<= 982` LOC (`max: ravia-web.js` `982` LOC). **Gates:** `Ravia.Samples.M16` build (`0` warnings/errors); `Ravia.Compiler.Tests` `476/476` PASS; `Ravia.Web.Tests` (`LaneBM16|LaneBW6a|LaneBW7a`) `16/16` PASS (`0 B` steady-state GC); `Ravia.Tests` (`LaneBM16|PreWave9M16|Wave9AM16|Wave9BM16|Wave9CM16`) `11/11` PASS; `dotnet format whitespace --no-restore --verify-no-changes` (`0` diffs). **Review:** Round 2 Lens A/B (9/10 files `clear`) + Round 3 Delta Reviewer (`WebCssDesignSystemEmitter.Declarations.cs`: **`verdict: clear`**) + `spec-auditor` R3 (**`spec_verdict: met`**). Full `make ci`, `make aot-check`, `make docs`, and `F4` cross-lane proof deferred to serial merge on `main`.
- [x] **Wave 9E (`B9e` — `M16g.2`)** Tooling and reload. Start after Wave 9D and the [verified M9c.3 handoff](../milestones/m9.md#3-order-and-next-step).
  - Design · [Stylesheet language — Build and rejection tests](../design/m16/stylesheet-language.md#build-and-rejection-tests) · [Style resolution — Merge algorithm](../design/m16/style-resolution.md#merge-algorithm) · [Runtime appearance — Invalidation protocol](../design/m16/runtime-appearance.md#invalidation-protocol) · Locked plan: [`doc/plans/m16-b9e.plan.md`](../../plans/m16-b9e.plan.md) · Review: [`doc/plans/m16-b9e.review.md`](../../plans/m16-b9e.review.md)
  - Complete property, token, class, variant and part completions, diagnostics, definition navigation and rename. Test valid and failed reload, rebuild-only manifest changes and stale generated files. Verify T3, T8.
  - Scope: `src/Ravia.LanguageServer/, src/Ravia.Compiler/`.
  - **Converged (`lane/b-m16-9e`, ready for serial merge + `F5` proof):** Added `RaviaStyleReloadRegistry` (`RaviaHotReloadHandler.Styles.cs` `406` LOC; lock-free `Volatile.Read` snapshots, `TryValidateProviderSet`, `RecordClearCacheCommit`/`Failure`, `RecordCommittedReload`/`RaiseProvidersReloaded`, `0 B` steady-state `ApplyLatestProviderOnUiThread`) and tracked-provider filtering in `RaviaHotReloadHandler.cs` (`263` LOC); added `ComponentStyleEmitter.Reload.cs` (`466` LOC; `#if DEBUG` `MetadataUpdateHandler` `ClearCache` → `UpdateApplication` ordering, 7-surface `ManifestShapeHash`, hash-keyed `Patch_<Sys>_{R,C}_<hex16>`, `#if DEBUG` static float `RaviaStyleTokens`, lock-guarded `ResetCache()`) and `_RaviaComputeStyleInputsCache` + `_RaviaCleanStaleStyleGeneratedFiles` in `Ravia.Compiler.targets` (`95` LOC); added full M16 `.ravia.css`/`ravia.theme.css`/`.ravia` LSP support (`OpenDocumentKind`, `StylesheetProjectHelper{,.Index}.cs`, `StylesheetCursorScanner.cs`, `StylesheetCompletionHelper.cs`, `StylesheetNavigationHelper.cs`, `StylesheetRenameHandler{,.Scanning}.cs`, `VirtualCSharpProjector.M4e.cs` `<StyleScope>`/`StyleVariant`/`Variant`/`Unstyled`, live `ravia.theme.css` overlay, quote-preserving quick fixes, `-32602` `LspRequestException`, and peer diagnostic refresh) leaving `ProjectDiscovery.cs` untouched; upgraded `LaneBShowcasePage.cs` (`611` LOC) and added `B9e-MF1`–`B9e-MF8` + Round 1/2 regression suites. Every modified/added non-test file is strictly `<= 958` LOC (`max: ComponentStyleEmitter.cs` `958` LOC). **Gates:** `Ravia.Samples.M16` build (`0` warnings/errors); `Ravia.LanguageServer.Tests` **`89/89`** PASS; `Ravia.Compiler.Tests` **`518/518`** PASS; `Ravia.Tests` (`LaneBM16|Wave9`) **`43/43`** PASS (`0 B` steady-state GC + LOC gate); `dotnet format whitespace --verify-no-changes` (`0` diffs). **Review:** `Lens A: clear`, `Lens B: clear`, `spec-auditor: met` (`0` findings, `0` gaps). Full `make ci`, `make aot-check`, `make docs`, and `F5` cross-lane integration deferred to serial merge on `main`.

### [M17 Geometry and editing foundations](../milestones/m17.md)

[Design](../m17-geometry-editing.plan.md) · [review](../m17-geometry-editing.review.md) · [Wave 10 rules](README.md#waves-912-ownership). Use only the listed M17 paths plus this tracker, LaneBM17* tests and the LaneB sample route.

- [ ] **Wave 10C (`B10a` — `M17b.2`)** Web input parity. Start after all of Wave 10B has merged and passed verification.
  - Design · [Viewport and interaction — Capture state machine](../design/m17/viewport-and-interaction.md#capture-state-machine)
  - Compare browser and WebGPU viewport, wheel, capture, device-scale, focus and cancellation behavior against 10B traces. Defer snapping integration until merged. Verify T2, T3.
  - Scope: `src/Ravia.Web/, tests/Ravia.Web.Tests/`.

### [M18 Drawing, visualization and property inspection](../milestones/m18.md)

[Design](../m18-drawing-visualization.plan.md) · [review](../m18-drawing-visualization.review.md) · [Wave 11 rules](README.md#waves-912-ownership). Use only the listed M18 paths plus this tracker, LaneBM18* tests and the LaneB sample route.

- [ ] **Wave 11A (`B11a` — `M18e.1`)** Inspector generator. Start after M18.0 has merged and passed verification.
  - Design · [Property inspector — Generated access and validation](../design/m18/property-inspector.md#generated-access-and-validation)
  - Emit typed descriptors, static getters/setters and editor selection for marked partial models. Verify source diagnostics, generated code and trimming against the frozen runtime contract. Verify T5, T7.
  - Scope: `src/Ravia.Inspector.Generators/`.
- [ ] **Wave 11B (`B11b` — `M18e.2`)** Typed property editors. Start after all of Wave 11A has merged and passed verification.
  - Design · [Property inspector — Third-party editor and transaction](../design/m18/property-inspector.md#third-party-editor-and-transaction) · [Inspector](../design/m18/property-inspector.md#inspector-reference)
  - Bind generated editors, groups, custom factories and validation through Controls. Test read-only properties, nested edits, collection virtualization and one optional typed undo transaction. Verify T5, T6.
  - Scope: `src/Ravia.Inspector/`.
- [ ] **Wave 11D (`B11d` — `M18g`)** Web and package parity. Start after all of Wave 11C has merged and passed verification.
  - Design · [Drawing — Interchange and acceptance](../design/m18/drawing.md#interchange-and-acceptance) · [Visualization — Dense data and third-party series](../design/m18/visualization.md#dense-data-and-third-party-series) · [Property inspector — Third-party editor and transaction](../design/m18/property-inspector.md#third-party-editor-and-transaction)
  - Exercise existing public Canvas translation, generated inspector and accessibility fallbacks in browser and WebGPU, including style changes. Repair only general rendering discrepancies. Verify T5, T6.
  - Scope: `tests/Ravia.Web.Tests/, src/Ravia.Web/Rendering/`.

### [M19 Professional workspaces and developer tools](../milestones/m19.md)

[Design](../m19-professional-workspaces.plan.md) · [review](../m19-professional-workspaces.review.md) · [Wave 12 rules](README.md#waves-912-ownership). Use only the listed M19 paths plus this tracker, LaneBM19* tests and the LaneB sample route.

- [ ] **Wave 12B (`B12a` — `M19a.3`)** Browser workspace parity. Start after all of Wave 12A has merged and passed verification.
  - Design · [Docking — Compose a workspace](../design/m19/docking.md#compose-a-workspace) · [Commands and diagnostics — Routing](../design/m19/commands-and-diagnostics.md#routing)
  - Exercise 12A split model with a fixed keyboard and pointer fixture. Validate model round-trip and fallback only, accessibility and HTML/WebGPU behavior without relying on concurrent docking UI. Verify T1, T3.
  - Scope: `tests/Ravia.Web.Tests/, src/Ravia.Web/Rendering/`.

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
Read doc/roadmap/design/m15/razor-and-fragments.md#lowering-model. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
M15 compatibility check: Preserve type metadata across assemblies and verify remount identity.
Read AGENTS.md, doc/roadmap/m15-component-authoring.plan.md and its review, doc/roadmap/milestones/m15.md and the M15 checklist in doc/roadmap/lanes/lane-b-compiler-l10n-web.md.
Follow the lane playbook for planning, readiness and fresh-context review. Stay within the assigned paths.
Protect the simple event route in all compiler slot allocators. Prove generic markup, keyed loops, scope and Hot Reload parity with an explicit fixture. T2, T3.
Verify the LaneB showcase in samples/Ravia.Samples.M15. Keep the existing Render signature. Use filtered make test-lane checks and leave full gates to serial integration.
Record evidence, review verdict and outstanding checks in this lane.
```

### Wave 8B prompt (`B8b` — Web rendering adapters)

```text
Take Lane B, B8b (M15b.2) only. Confirm all of Wave 8A has merged and passed verification before starting.
Read doc/roadmap/design/m15/razor-and-fragments.md#walk-a-forwarded-template. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
M15 compatibility check: Repeat the placement-marker and owner test in Web fallback.
Read AGENTS.md, doc/roadmap/m15-component-authoring.plan.md and its review, doc/roadmap/milestones/m15.md and the M15 checklist in doc/roadmap/lanes/lane-b-compiler-l10n-web.md.
Follow the lane playbook for planning, readiness and fresh-context review. Stay within the assigned paths.
Exercise scratch-builder fallback under generated Web parents, including translated repeated fragments. Preserve RenderWeb. T2, T5, T6.
Verify the LaneB showcase in samples/Ravia.Samples.M15. Keep the existing Render signature. Use filtered make test-lane checks and leave full gates to serial integration.
Record evidence, review verdict and outstanding checks in this lane.
```

### Serial after 8C prompt (`B8c` — Repository-wide Render migration)

```text
Take Lane B, B8c (M15b.3) only. Confirm all of Wave 8C has merged and passed verification before starting.
Read doc/roadmap/design/m15/component-authoring.md#author-contract and doc/roadmap/design/m15/razor-and-fragments.md#migration-and-acceptance. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
M15 compatibility check: Check the cache and identity seams survive the signature migration.
Read AGENTS.md, doc/roadmap/m15-component-authoring.plan.md and its review, doc/roadmap/milestones/m15.md and the M15 checklist in doc/roadmap/lanes/lane-b-compiler-l10n-web.md.
Follow the lane playbook for planning, readiness and fresh-context review. Stay within the assigned paths.
Freeze peers. Refresh the inventory, migrate the interface, base, generated code and consumers together. Rebuild clean and run T1–T8. Hand off a compiling commit to E8b.
Verify the LaneB showcase in samples/Ravia.Samples.M15. Run the serial integration gates in milestones/m15.md.
Record evidence, review verdict and outstanding checks in this lane.
```

### Wave 9A prompt (`B9a` — Stylesheet parser)

```text
Take Lane B, B9a (M16b) only after M16.0 is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m16/stylesheet-language.md#grammar-and-property-inventory and doc/roadmap/design/m16/style-resolution.md#merge-algorithm. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m16.md, doc/roadmap/m16-global-styling.plan.md, its review, and the M16 queue in doc/roadmap/lanes/lane-b-compiler-l10n-web.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Compiler/Styling/, src/Ravia.Compiler/buildTransitive/ plus assigned tests, showcase and tracker.
Collect AdditionalFiles incrementally. Parse target names, classes, @apply, direct properties and tokens with source spans. Reject cycles, unknowns, invalid units and conflicting aliases deterministically.
Verify T1, T3 and samples/Ravia.Samples.M16/LaneB/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 9B prompt (`B9b` — Generated providers)

```text
Take Lane B, B9b (M16c) only after Wave 9A and M9c.1 and M9c.2 are merged and verified. Confirm the post-plugin base in doc/roadmap/milestones/m9.md §3.
Read doc/roadmap/design/m16/stylesheet-language.md#build-and-rejection-tests and doc/roadmap/design/m16/style-resolution.md#merge-algorithm. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Bind direct Razor class references across providers. Test a missing class and removal of stale effects after switching.
Read AGENTS.md, doc/roadmap/milestones/m16.md, doc/roadmap/m16-global-styling.plan.md, its review, and the M16 queue in doc/roadmap/lanes/lane-b-compiler-l10n-web.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Compiler/ plus assigned tests, showcase and tracker.
Compile named styles, base component rules, tokens and library manifests to typed tables. Include controls emitted inside prebuilt libraries. Verify a collision diagnostic and two independently built consumers.
Verify T1, T3 and samples/Ravia.Samples.M16/LaneB/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 9C prompt (`B9c` — Variants and scopes)

```text
Take Lane B, B9c (M16e.1) only after all of Wave 9B is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m16/stylesheet-language.md#grammar-and-property-inventory and doc/roadmap/design/m16/style-resolution.md#parts-and-opt-out. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m16.md, doc/roadmap/m16-global-styling.plan.md, its review, and the M16 queue in doc/roadmap/lanes/lane-b-compiler-l10n-web.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Compiler/ plus assigned tests, showcase and tracker.
Lower variants, StyleScope, Unstyled and declared parts through the sync contract. Generate typed selectors for handwritten controls. Show nested scope restoration and a variant spelling error.
Verify T2, T3 and samples/Ravia.Samples.M16/LaneB/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 9D prompt (`B9d` — Web cascade)

```text
Take Lane B, B9d (M16g.1) only after all of Wave 9C is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m16/style-resolution.md#merge-algorithm and doc/roadmap/design/m16/runtime-appearance.md#invalidation-protocol. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m16.md, doc/roadmap/m16-global-styling.plan.md, its review, and the M16 queue in doc/roadmap/lanes/lane-b-compiler-l10n-web.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Compiler/WebCss/, src/Ravia.Web/Rendering/ plus assigned tests, showcase and tracker.
Generate reachable rules for all registered systems and library targets. Switch root attributes atomically. Compare computed style and bounds with the managed fixture including active state and RTL.
Verify T1, T6 and samples/Ravia.Samples.M16/LaneB/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 9E prompt (`B9e` — Tooling and reload)

```text
Take Lane B, B9e (M16g.2) only after Wave 9D and M9c.3 are merged and verified. Confirm the post-plugin base in doc/roadmap/milestones/m9.md §3.
Read doc/roadmap/design/m16/stylesheet-language.md#build-and-rejection-tests and doc/roadmap/design/m16/style-resolution.md#merge-algorithm and doc/roadmap/design/m16/runtime-appearance.md#invalidation-protocol. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m16.md, doc/roadmap/m16-global-styling.plan.md, its review, and the M16 queue in doc/roadmap/lanes/lane-b-compiler-l10n-web.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.LanguageServer/, src/Ravia.Compiler/ plus assigned tests, showcase and tracker.
Complete property, token, class, variant and part completions, diagnostics, definition navigation and rename. Test valid and failed reload, rebuild-only manifest changes and stale generated files.
Verify T3, T8 and samples/Ravia.Samples.M16/LaneB/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 10C prompt (`B10a` — Web input parity)

```text
Take Lane B, B10a (M17b.2) only after all of Wave 10B is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m17/viewport-and-interaction.md#capture-state-machine. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m17.md, doc/roadmap/m17-geometry-editing.plan.md, its review, and the M17 queue in doc/roadmap/lanes/lane-b-compiler-l10n-web.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Web/, tests/Ravia.Web.Tests/ plus assigned tests, showcase and tracker.
Compare browser and WebGPU viewport, wheel, capture, device-scale, focus and cancellation behavior against 10B traces. Defer snapping integration until merged.
Verify T2, T3 and samples/Ravia.Samples.M17/LaneB/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 11A prompt (`B11a` — Inspector generator)

```text
Take Lane B, B11a (M18e.1) only after M18.0 is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m18/property-inspector.md#generated-access-and-validation. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m18.md, doc/roadmap/m18-drawing-visualization.plan.md, its review, and the M18 queue in doc/roadmap/lanes/lane-b-compiler-l10n-web.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Inspector.Generators/ plus assigned tests, showcase and tracker.
Emit typed descriptors, static getters/setters and editor selection for marked partial models. Verify source diagnostics, generated code and trimming against the frozen runtime contract.
Verify T5, T7 and samples/Ravia.Samples.M18/LaneB/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 11B prompt (`B11b` — Typed property editors)

```text
Take Lane B, B11b (M18e.2) only after all of Wave 11A is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m18/property-inspector.md#third-party-editor-and-transaction and doc/roadmap/design/m18/property-inspector.md#inspector-reference. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m18.md, doc/roadmap/m18-drawing-visualization.plan.md, its review, and the M18 queue in doc/roadmap/lanes/lane-b-compiler-l10n-web.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Inspector/ plus assigned tests, showcase and tracker.
Bind generated editors, groups, custom factories and validation through Controls. Test read-only properties, nested edits, collection virtualization and one optional typed undo transaction.
Verify T5, T6 and samples/Ravia.Samples.M18/LaneB/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 11D prompt (`B11d` — Web and package parity)

```text
Take Lane B, B11d (M18g) only after all of Wave 11C is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m18/drawing.md#interchange-and-acceptance and doc/roadmap/design/m18/visualization.md#dense-data-and-third-party-series and doc/roadmap/design/m18/property-inspector.md#third-party-editor-and-transaction. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m18.md, doc/roadmap/m18-drawing-visualization.plan.md, its review, and the M18 queue in doc/roadmap/lanes/lane-b-compiler-l10n-web.md.
Follow the lane planning, readiness and fresh review rules. Work within tests/Ravia.Web.Tests/, src/Ravia.Web/Rendering/ plus assigned tests, showcase and tracker.
Exercise existing public Canvas translation, generated inspector and accessibility fallbacks in browser and WebGPU, including style changes. Repair only general rendering discrepancies.
Verify T5, T6 and samples/Ravia.Samples.M18/LaneB/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 12B prompt (`B12a` — Browser workspace parity)

```text
Take Lane B, B12a (M19a.3) only after all of Wave 12A is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m19/docking.md#compose-a-workspace and doc/roadmap/design/m19/commands-and-diagnostics.md#routing. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m19.md, doc/roadmap/m19-professional-workspaces.plan.md, its review, and the M19 queue in doc/roadmap/lanes/lane-b-compiler-l10n-web.md.
Follow the lane planning, readiness and fresh review rules. Work within tests/Ravia.Web.Tests/, src/Ravia.Web/Rendering/ plus assigned tests, showcase and tracker.
Exercise 12A split model with a fixed keyboard and pointer fixture. Validate model round-trip and fallback only, accessibility and HTML/WebGPU behavior without relying on concurrent docking UI.
Verify T1, T3 and samples/Ravia.Samples.M19/LaneB/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```
