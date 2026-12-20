# M16 — Global styling and runtime appearance

**Detailed designs** · [Stylesheet language and authoring reference](design/m16/stylesheet-language.md) · [Resolving component styles and named parts](design/m16/style-resolution.md) · [Live appearance, invalidation and future conditions](design/m16/runtime-appearance.md)

[Milestone checklist](milestones/m16.md) · [Independent critique](m16-global-styling.review.md) · [Wave 9](lanes/README.md)

**Scheduled design, 2026-12-20.** Switch Default, Glass and Compact without remounting. Light, dark and system preference remain independent. A local px-5 changes only horizontal padding, including on a packaged control. Examples describe the target API. No implementation or measurements are implied.

## Example usage

These are target APIs. In `Styles/Glass.ravia.css` use the existing utility vocabulary alongside direct declarations. The project root `ravia.theme.css` supplies semantic colors. Panel and Toolbar below are sample components with published style targets.

```css
.glass {
    @apply backdrop-glass-md shadow-inner;
    background: #FFFFFF20;
    border-width: 1px;
    border-color: #FFFFFF40;
}
Button {
    @apply glass px-4 py-2 rounded-xl;
    min-width: 96px;
    text-color: var(--color-content);
    @apply hover:bg-brand/80;
}
Button.primary { background: var(--color-brand); }
Text { font-size: 14px; }
Panel { @apply glass p-4; }
Toolbar { gap: 8px; }
Slider { @part thumb { @apply rounded-full bg-brand; } }
@scope editor { Button { padding: 4px 8px; } }
```

```razor
<StyleScope Name="editor">
    <Button Variant="primary" Class="px-5">Save</Button>
</StyleScope>
```

Save keeps scoped vertical padding, glass, radius and border. Horizontal padding comes from px-5. A plain Button outside the scope automatically gets the base rule. A local `backdrop-glass-none border-0` clears only glass and border width. Add `shadow-inner-none` to remove the inner shadow. No Class means no local patch.

```csharp
Appearance.SetDesignSystem(DesignSystems.Glass);
Appearance.SetColorScheme(ColorScheme.Dark);
Appearance.SetDesignSystem(DesignSystems.Compact); // still dark
```

### Companion test fixture

The application root supplies `@theme { --color-brand: #6366F1; --color-content: #18181B; }` and a dark block with readable contrast. In Compact use `Button { padding: 4px 8px; width: 120px; text-color: var(--color-content); }`. Include the primary variant and editor scope in every system used by this view. The build validates the public variant and scope names across all switchable providers. If a target has no rule it retains its framework defaults. Missing referenced variant or scope names produce a diagnostic naming the incomplete system. An app with no stylesheet keeps the old generated fast path.

Exercise width, explicit resets and class composition on both a raw button and an externally compiled component. Switch Glass → Compact with the button focused. Verify the width changes, focus stays put and local px-5 still wins. Switch Dark → Light independently and count layout solves. The fixture should use high-contrast-safe combinations and verify opaque fallback when glass is unavailable.

## Decisions and implementation contract

### Sources and grammar

- Each Styles/<Name>.ravia.css defines one independent system with a generated identifier. Supply built-in Default when omitted. Reject duplicate normalized names. Keep ravia.theme.json / ravia.theme.css for shared palettes and preserve current color slot bounds. Use existing AdditionalFiles and incremental inputs, never compiler file I/O. Include all switchable systems in trimming and Web reachability.
- Plain case-sensitive component names resolve through primitive metadata or a generated library manifest. Qualify ambiguities with a registered library alias and slash, e.g. Acme/Button. A dot suffix selects a variant. A leading dot defines a reusable class. @apply expands class references and validated utility groups. Reject cycles, token/class collisions, ambiguous imports and arbitrary CSS selectors. Preserve existing hover, active, focus, disabled and viewport utility syntax. No DOM traversal or general CSS parser.
- Define one authorable property table shared by compiler, completions, managed lowering and Web. Each entry declares spelling, aliases, value kind, legal targets, reset mask, renderer capability and impact (paint, metrics, layout). Include width/height and min/max, padding/margin edges, gap, flex direction/alignment, font size/weight/line height, background, text-color (alias color), border width/color/radius, supported shadows and glass. Map px to existing logical units, percent and auto only to supported dimensions. Reject incompatible units and non-finite numbers. Use the existing effect descriptors and opaque fallback. Do not promise arbitrary reflections.
- Resolve typed var references at build time for spacing, radius and typography. Preserve semantic color references for light/dark palette swaps. Require both schemes to resolve each used name. Report file, range, offending value and suggested correction, including token cycles and duplicate aliases in a single declaration list.

- Distinguish stylesheet-local helpers from classes referenced by Razor. A helper used only by `@apply` can stay private to Glass. For a direct `<Box Class="surface rounded-xl" />` fixture, declare `.surface` in every selectable system, including an explicit Default. B9b binds one stable class ID to the active provider's patch. Diagnose a missing definition at build time as for variants. Test a Glass → Compact switch that clears a Glass-only effect while retaining the local radius. Keep the existing case-sensitive `Class` spelling.

### Resolution and ownership

- The compiler emits stable qualified target and part identities per assembly with collision checks. Application providers import referenced manifests at build time. Register generated typed tables directly, including internally created package controls. No runtime type discovery. Reserve Variant on primitives. For a custom component with a conflicting parameter, preserve its parameter and use StyleVariant for the style selector. Diagnose assigning both style selectors.
- Use one masked merge per applicable patch. At a given condition apply visual defaults → global base → scopes outer to inner → selected variant → local Class → explicit local Style. Preserve local per-edge and per-effect resets. Inside a rule apply declarations in source order. Within each @apply group preserve existing utility rank and conflict diagnostics. Spellings that map to one property share a mask. Resolve base first, then active state and breakpoint buckets in existing Web/managed order, repeating layer precedence inside each bucket. A local base color alone leaves a global hover rule active. Test simultaneous states and RTL. Accessibility, touch minima and capability fallbacks apply last.
- `Unstyled="true"` removes visual defaults and application rules, retains structural layout, semantics and local overrides. Reject pairing it with a named style variant. StyleScope adds no visual node. Save and restore scope across exceptions, nested fragments and overlays. Visual scope follows placement, callback ownership follows M15. Capture the originating visual scope for deferred overlays. Default target style does not leak to private implementation nodes. Expose declared parts opt-in.
- `b.GetComponentStyle()` looks up a registered component target. Handwritten controls apply its typed result before their explicit local override. Share the same resolver for generated paths and M15 Button. Verify an interaction updates only its intended target. Provide per-property origin metadata in Debug for diagnostics, stripped from production.

### Switching, cache and extension points

- Appearance is a host-bound service with application defaults and window overrides. Marshal a system or scheme change to the host, coalesce requests and publish one consistent snapshot before frame construction. Unknown IDs fail without mutation. Same-value requests do nothing. Preserve mounted state, focus, selection, scroll and capture. Keep system selection independent of scheme and OS changes.
- Stamp affected cached subtrees with provider version and visual scope identity, including descendant reads. For an actual system change invalidate stale style consumers, remeasure typography and relayout when necessary. Use conservative full invalidation if dependency information is incomplete. Never use palette-only redraw for geometry changes. Reuse the cached palette path only for pure palette substitutions. Distinguish O(1) provider selection from the cost of rebuilding a scene.
- Separate target, matched conditions, typed declarations and value sources in compiler IR. Current conditions use states and viewport thresholds. Future container conditions will read an explicitly contained ancestor's logical inline size with bounded settlement. A 200 px panel in a 1200 px window must eventually match the narrow container rule. Future scroll/view timelines are continuous value sources and should start with paint-only properties. Keep both out of M16 grammar and runtime. Reject unsupported syntax clearly. Add no dormant per-node fields, animation clocks or extra passes.

- **Default propagation (D9a, T4, T6).** Track inheritance separately for system and scheme. A window overriding only its scheme still follows the application system. Setting an explicit override equal to the current default changes inheritance without scheduling a frame. Clearing it adopts the latest default. Test two live windows, one opened after the switch and one closed before a queued notification. Apply only the final effective change per window. Never notify disposed hosts.

### Review resolution and merge proofs

- Start non-color tokens in a shared root `ravia.theme.css` block, e.g. `@theme { --spacing-control: 16px; --radius-control: 8px; --font-size-body: 14px; }`. Allow per-system overrides of these names in the system file's top-level @theme. Values are nonnegative logical px (font size positive) or same-kind var aliases. Dark overrides stay color-only. Resolve references after system overlay with cycle detection. Extend [CustomThemeParser](../../src/Ravia.Compiler/Styling/CustomThemeParser.cs) without changing existing JSON, GPU slots or no-style output. B9b implements the full non-color table. E9b consumes it.
- B9d nests origin layers inside each condition bucket, with utility ranks inside each origin. Predeclare the same complete order across assemblies. Verify global pl-4 loses to local p-2, including matching hover and md buckets. Keep the final accessibility layer. Use generated static methods in Debug. Valid edits swap a complete provider with a new version. Failed edits retain the last good provider. Manifest shape changes require a clean rebuild.
- M16.0 freezes `InvalidateStyles(uint version, StyleImpact impact)` and its fake. A9b implements cache invalidation independently of D9a's host producer. Connect them only after merging 9B. Test cached fragments and two windows. A9a owns StyleOverride partials. Test `StyleVariant` alongside the existing [Chip](../../src/Ravia.Controls/Inputs/Chip.cs) Variant parameter.

## File tree and reuse map

- **M** [StyleOverride](../../src/Ravia/Primitives/StyleOverride.cs), [component cache](../../src/Ravia/Components/ComponentHost.Memoization.cs), [generator](../../src/Ravia.Compiler/RaviaRazorGenerator.cs), [style emitter](../../src/Ravia.Compiler/Emission/RazorCodeEmitter.Styles.cs) and [Web layers](../../src/Ravia.Compiler/WebCss/WebCssStylesheetEmitter.cs). Reuse masks, TailwindParser, CustomThemeParser, M13 FX and M14 degradation.
- **A** src/Ravia/Styling/{StyleProvider,StyleIdentity,Appearance}.cs, src/Ravia/Arena/FrameBuilder.Styles.cs, src/Ravia.Compiler/Styling/{ComponentStyleParser,StylePropertySchema}.cs, src/Ravia.Compiler/Emission/ComponentStyleEmitter.cs. **M** [frame loop](../../src/Ravia.Host/FrameLoopController.cs) and [app builder](../../src/Ravia/App/RaviaAppBuilder.cs). Reuse existing responsive invalidation tests and style diagnostics.
- **A** sample Styles/{Default,Glass,Compact}.ravia.css and prebuilt fixture library. No new runtime package.

**Out of scope** — Arbitrary runtime CSS, combinators, pseudo-selector interpreter, inheritance through private nodes, new shaders, container query execution and scroll timelines. The [future register](known-issues-later.md) holds the latter two.

### Closed decisions

| Decision | Choice | Status | Reason |
|---|---|---|---|
| Scope | Global styling and runtime appearance | Accepted | After M15, verified M9.1 and recorded M9c reassessment |
| New packages | none | Provisional | Verify isolated dependency graph at sync |
| API spellings and budgets | Examples and bounds above | Provisional | Compile fixtures and baseline before parallel work |
| Execution | A9a ∥ B9a ∥ C9a → M9c.1 ∥ M9c.2 → A9b ∥ B9b ∥ D9a → B9c ∥ C9b ∥ E9a → A9c ∥ B9d ∥ C9c → M9c.3 → B9e ∥ D9b ∥ E9b → E9c | Provisional | Use the verified base at each step, including both M9c windows |

## Phased steps and file ownership

**M16.0** starts on the verified [M9.1 base](milestones/m9.md#3-order-and-next-step), after the M15 migration and consumer tests are rechecked and the [M9c reassessment](milestones/m9.md#m9c-reassessment) is recorded. Freeze the style property schema, identity manifest, provider interface, invalidation flags and generated test data. Inventory existing Variant parameters and Web layers. Provide fake providers, sample controls Panel and Toolbar and a two-assembly fixture and a fake host invalidator before fan-out. Compile the token fixture and confirm Chip, ColorPicker and Tabs keep their existing Variant parameters.

**A** samples/Ravia.Samples.M16/{Program.cs,Lane*/}, tests/Ravia.Tests/Lane?M16*Tests.cs and corresponding Web/compiler fixtures, learn/snippets/Ravia.Learn.Snippets/M16Snippets.cs and doc/benchmarks/m16.md. **M** RaviaUi.slnx and relevant build, package and Learn indexes in serial integration. **D** none. Paths below narrow the work for each slice. Create cohesive partials and keep non-test files ≤1,000 lines.

| Wave | Owner | Implementation surface | Verification |
|---|---|---|---|
| 9A | A9a · Typed style runtime | `src/Ravia/Styling/, src/Ravia/Primitives/StyleOverride*.cs` | T1, T2 |
| 9A | B9a · Stylesheet parser | `src/Ravia.Compiler/Styling/, src/Ravia.Compiler/buildTransitive/` | T1, T3 |
| 9A | C9a · Control inventory | `src/Ravia.Controls/` | T2, T5 |
| 9B | A9b · Context and invalidation | `src/Ravia/Arena/, src/Ravia/Components/` | T2, T4 |
| 9B | B9b · Generated providers | `src/Ravia.Compiler/` | T1, T3 |
| 9B | D9a · Live appearance switching | `src/Ravia/App/, src/Ravia.Host/` | T4, T6 |
| 9C | B9c · Variants and scopes | `src/Ravia.Compiler/` | T2, T3 |
| 9C | C9b · Control adoption | `src/Ravia.Controls/` | T2, T5 |
| 9C | E9a · Effective style inspector | `src/Ravia.Diagnostics/Styling/, src/Ravia.Diagnostics/Protocol/` | T2, T7 |
| 9D | A9c · Style performance | `src/Ravia/Styling/, src/Ravia.WebGpu/` | T4, T7 |
| 9D | B9d · Web cascade | `src/Ravia.Compiler/WebCss/, src/Ravia.Web/Rendering/` | T1, T6 |
| 9D | C9c · Composite parts | `src/Ravia.Controls/` | T3, T5 |
| 9E | B9e · Tooling and reload | `src/Ravia.LanguageServer/, src/Ravia.Compiler/` | T3, T8 |
| 9E | D9b · Platform appearance | `src/Ravia.Host.iOS/, src/Ravia.Host.Android/, src/Ravia.Host/` | T4, T6 |
| 9E | E9b · Token adoption and Learn | `learn/, src/Ravia.Cli/` | T1, T8 |
| Close | E9c · Package and certify styles | `tools/pack-nuget.sh, learn/` | T1–T8 |

## Must-fail matrix

| ID | Block if |
|---|---|
| T1 | Mixed @apply and properties diverge from equivalent typed masks, including RTL, shorthand edges and clears |
| T2 | Local px-5 resets vertical padding, variant, hover or glass, a scope leaks across rollback, or private children inherit rules |
| T3 | Unknowns, ambiguous library IDs, cycles, wrong value kinds or invalid reloads silently produce new styles |
| T4 | A no-op schedules work, a real switch loses state, stale fragments survive or palette-only changes cause unnecessary layout |
| T5 | Controls lose focus, names, minimum targets, explicit resets or reduced-transparency fallback |
| T6 | Two windows interfere or native GPU, CPU, WebGPU and semantic Web disagree on winning values or documented substitutes |
| T7 | Steady-state style lookup, interaction or scope transitions allocate, box or continuously redraw |
| T8 | Matching packed compiler/runtime cannot style a precompiled custom control or a clean no-style app regresses |

## Edge cases and architecture risks

| Risk | Required evidence |
|---|---|
| Hidden allocations | Warm independently. Assert zero GC.GetAllocatedBytesForCurrentThread delta over representative repeated render, layout and input loops including failure boundaries within capacity. No boxing, capturing closures or per-frame strings. |
| AOT and reload | Use direct typed calls and generated static callbacks. Test Debug reload and clean Release NativeAOT. XML docs on public members. No reflection or warning suppressions. |
| Rendering and memory | Preserve arena lifetime, native ABI, HiDPI snapping, theme palette, bounded storage, thin hosts and demand-driven rendering. Check GPU, software and Web fallbacks explicitly. Compare RSS, cold start and frame time to the preceding milestone and 35–45 MB, <100 ms and 120 Hz targets. |

## Success criteria

Run the [Design System Playground checklist](milestones/m16.md) and all eight blockers. Each slice must pass its own planning and readiness review before coding. Run fresh-context-review-loop to clear, then serial make ci (format, lint, ≥90% lines), make aot-check, make docs and make verify-web-parity. Report device gaps explicitly. Extra visual themes and larger stress fixtures are nonblocking.
