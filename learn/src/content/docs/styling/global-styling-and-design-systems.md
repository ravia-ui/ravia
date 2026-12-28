---
title: "Global Styling & Design Systems"
description: "Author compile-time .ravia.css design systems, typed @theme non-color tokens, composite @part selectors, <StyleScope>, and zero-GC runtime appearance switching across Native and Web."
---

Ravia UI's global styling system compiles project-root `ravia.theme.css` tokens and `Styles/*.ravia.css` design systems into static, NativeAOT-safe, **0 B** steady-state GC style providers (`RaviaStyleProviders`), typed token values (`RaviaThemeTokens`, `RaviaStyleTokens`), typed selectors (`DesignSystems`, `RaviaStyleClasses`, `RaviaStyleTargets`, `RaviaStyleParts`, `RaviaStyleVariants`, `RaviaStyleScopes`), and parity Web CSS (`RaviaWebDesignSystemCss`) with zero runtime reflection and zero new NuGet packages.

Apps that have no `Styles/*.ravia.css`, no `ravia.theme.css`, and no local `[RaviaStyleTarget]` / `[RaviaStylePart]` controls pay **no styling cost**: `Ravia.Compiler` emits no styling provider or selector files, `.ravia.g.cs` keeps its zero-style fast path, and steady frames still allocate `0 B`. The same release also fixes text defaults in the HTML renderer and layout on WebGPU, which can change how an existing web app looks. See [What changes in existing apps](/overview/whats-new/#milestone-m16--global-styling-and-runtime-appearance). (Projects that annotate local `[RaviaStyleTarget]` / `[RaviaStylePart]` controls without `Styles/*.ravia.css` still emit `RaviaStyleSelectors` so component libraries can publish styleable contracts without shipping stylesheets.)

## Quick Start

Create a standalone styled starter app with three complete switchable design systems (`Default`, `Glass`, `Compact`) and unit tests:

```bash
# Standalone multi-TFM styled starter (Desktop + iOS + Android, zero Platforms/)
dotnet new raviastyled -n MyDesignApp

# Desktop-only starter
dotnet new raviastyled -n MyDesignApp --desktop-only
dotnet test MyDesignApp/MyDesignApp.Tests/MyDesignApp.Tests.csproj
```

Or adopt global styling inside an existing Ravia app without installing any extra NuGet packages:

```bash
# Preview changes without writing files
ravia styles init --project ./MyExistingApp --dry-run --json

# Scaffold ravia.theme.css + Styles/{Default,Glass,Compact}.ravia.css and wire App.cs
ravia styles init --project ./MyExistingApp

# Inspect the compiler-canonical property schema and project design systems
ravia schema --section tokens --format json
ravia schema --section project --project ./MyExistingApp --format json
```

## `@theme` Tokens & Generated Token Access

Declare both color (`--color-*`) and non-color (`--spacing-*`, `--radius-*`, `--font-size-*`) design tokens in `ravia.theme.css`, including same-kind `var(--...)` aliases such as `--spacing-toolbar: var(--spacing-control);`:

[!code-css[ravia.theme.css](../../../../snippets/Ravia.Learn.Snippets/ravia.theme.css)]

Individual design-system stylesheets under `Styles/*.ravia.css` can override non-color `@theme` tokens per system; aliases like `--spacing-toolbar` automatically re-resolve against the active system's overrides:

| Token (`@theme`) | Generated Member (`RaviaStyleTokens.<Sys>.*`) | `Default` | `Glass` | `Compact` |
|---|---|---:|---:|---:|
| `--spacing-control` | `Spacing.Control` | `8px` | `10px` | `4px` |
| `--spacing-card` | `Spacing.Card` | `16px` | `16px` | `10px` |
| `--spacing-toolbar` (`var(--spacing-control)`) | `Spacing.Toolbar` | `8px` | `10px` | `4px` |
| `--radius-control` | `Radius.Control` | `8px` | `12px` | `4px` |
| `--radius-card` | `Radius.Card` | `12px` | `14px` | `6px` |
| `--font-size-body` | `FontSize.Body` | `14px` | `14px` | `13px` |
| `--font-size-title` | `FontSize.Title` | `18px` | `18px` | `16px` |

Consume generated tokens directly in C# with **0 B** GC allocation (read them as runtime `float` expressions so `Debug` Hot Reload / Edit-and-Continue can swap values cleanly):

[!code-csharp[M16Snippets.cs](../../../../snippets/Ravia.Learn.Snippets/M16Snippets.cs#M16TokenAdoption)]

## Three Complete Example Design Systems

Place one `.ravia.css` file per switchable design system directly inside project-root `Styles/`:

### `Styles/Default.ravia.css`

[!code-css[Styles/Default.ravia.css](../../../../snippets/Ravia.Learn.Snippets/Styles/Default.ravia.css)]

### `Styles/Glass.ravia.css`

[!code-css[Styles/Glass.ravia.css](../../../../snippets/Ravia.Learn.Snippets/Styles/Glass.ravia.css)]

### `Styles/Compact.ravia.css`

[!code-css[Styles/Compact.ravia.css](../../../../snippets/Ravia.Learn.Snippets/Styles/Compact.ravia.css)]

## Stylesheet Grammar & Supported Property Families

Each `.ravia.css` file supports a deterministic, statically validated subset designed for `0 B` GC native resolution and exact Web CSS parity:

- **Selectors:** Built-in primitives (`Button`, `Text`, `Box`, `Row`, `Col`, `TextInput`, `ScrollView`, ...), local or referenced `[RaviaStyleTarget]` components (`Panel`, `Toolbar`, `Slider`, `Chip`, or library-qualified `Acme/Meter`), named variants (`Button.primary`, `Chip.pill`), helper/public classes (`.surface`, private `.glass`), composite `@part <name> { ... }`, and placement scopes `@scope <name> { ... }`.
- **7 Property Families** (also machine-exported by `ravia schema --section tokens`):
  1. **Dimensions:** `width`, `height`, `min-width`, `max-width`, `min-height`, `max-height` (`px`, `%`, `auto`)
  2. **Spacing:** `padding`, `padding-*`, `padding-inline*`, `padding-block`, `margin`, `margin-*`, `margin-inline*`, `margin-block`, `gap`, `row-gap`, `column-gap`
  3. **Flex:** `flex-direction`, `align-items`, `justify-content`
  4. **Text:** `font-size`, `font-weight`, `line-height`
  5. **Paint:** `background` (`background-color`), `text-color` (`color`), `border-color`
  6. **Outline:** `border-width`, `border-{top,right,bottom,left}-width`, `border-radius`, per-corner `border-*-radius`
  7. **Effects:** Validated `@apply` utility groups (`backdrop-glass-*`, `shadow-inner`, `shadow-*`, plus state prefixes `hover:`, `focus:`, `active:`, and `disabled:` on non-primitive controls)

Invalid syntax, unsupported properties, unknown semantic tokens, bad non-color `@theme` units/cycles, unknown targets/parts, incomplete cross-system public symbols, or cyclic `@apply` chains fail fast at compile time with **`RAV090`–`RAV099`** (see [Compiler Diagnostics](/reference/compiler-diagnostics/)).

## Using Design Systems in `.ravia` Markup

[!code-razor[M16StyledExample.ravia](../../../../snippets/Ravia.Learn.Snippets/M16StyledExample.ravia)]

### Property-Level Cascade Order

Resolution merges properties independently (never whole-object overwrite) in deterministic order:

1. **Control visual defaults** (skipped when `Unstyled="true"`)
2. **Global base rules** (`Button { ... }`)
3. **`@scope` rules** (outermost to innermost `<StyleScope Name="editor">`)
4. **Variant rules** (`Button.primary`, `Chip.pill`)
5. **Public stylesheet classes** (`Class="surface"`)
6. **Local Tailwind utilities** (`Class="px-5 rounded-xl"`) — win strictly on the properties they touch, so `px-5` keeps horizontal padding at `20px` while adopting scoped vertical padding (`6 / 4 / 2px`) and `Compact`'s `width: 120px`!
7. **State & responsive buckets** (`hover:`, `focus:`, `active:`, `sm:`–`xl:`) — the same origin order (`default < global < @scope < variant < public class < local`) repeats inside each active state or responsive bucket, so a global `hover:` rule beats a local base background while a local `hover:` utility beats a global `hover:` rule.

Key authoring rules:
- **Effect clears:** Local `backdrop-glass-none border-0` strips glass and borders while keeping `shadow-inner`; adding `shadow-inner-none` clears inner shadow as well.
- **Logical RTL edges:** `padding-inline-start` / `padding-inline-end` and `margin-inline-start` / `margin-inline-end` resolve to physical edges automatically for LTR and RTL directions.
- **`Variant` vs `StyleVariant`:** Built-in primitives accept `Variant="primary"`. Controls that already expose a domain `Variant` enum (such as `<Chip Variant="ChipVariant.Filled" StyleVariant="pill" />`) use `StyleVariant` for stylesheet rules so domain APIs stay intact.
- **`Unstyled="true"`:** Skips control visual defaults and design-system target rules (base, `@scope`, variant, and `@part`) while preserving structural layout, keyboard focus, accessibility semantics, and explicitly supplied `Class="..."` overrides.

## Authoring Styleable Custom Controls & `@part`s

Annotate handwritten `RaviaComponent` classes with `[RaviaStyleTarget("...")]` and optional `[RaviaStylePart("...")]` attributes, then resolve root and part overrides via `b.GetComponentStyle(...)` with **0 B** GC:

[!code-csharp[M16Snippets.cs](../../../../snippets/Ravia.Learn.Snippets/M16Snippets.cs#M16HandwrittenTargetsAndParts)]

### Styling Controls from a NuGet Package

Apps can style your controls without their source code. In the library:

1. Reference the `Ravia` and `Ravia.Compiler` packages. Give `Ravia.Compiler` `PrivateAssets="all"`, so it is not passed on to apps, which reference it themselves.
2. Add `[RaviaStyleTarget]` and `[RaviaStylePart]` to the controls, as above. The compiler then writes the list of targets into your assembly.
3. Choose a short name for the library. Without it, the name is the assembly name.

```csharp
[assembly: RaviaStyleLibraryAlias("Acme")]
```

The app references the package and uses that name in its stylesheets. The name is required when a control is called the same as a built-in one, because a plain `Button` always means the built-in button, or when two libraries publish the same control name. Otherwise it is optional: `Meter` alone works too. Writing it always is clearer, and keeps working when another library is added.

```css
Acme/Button {
    padding: 8px 16px;
}

Acme/Meter {
    width: 180px;
    @part fill { background: var(--color-brand); }
}
```

A misspelled control, such as `Acme/Buton`, stops the build with [`RAV094`](/reference/compiler-diagnostics/). Classes in the app's markup still win: `Class="px-5"` on `Acme/Button` changes only the left and right padding.

## Wiring `RaviaAppBuilder` & Live Runtime Appearance

Register custom theme palettes and generated providers in `App.cs` using zero-allocation `params ReadOnlySpan<IStyleProvider>`:

[!code-csharp[M16Snippets.cs](../../../../snippets/Ravia.Learn.Snippets/M16Snippets.cs#M16AppBuilderWiring)]

Switch design systems and color schemes independently at runtime via the cascaded `IAppearanceService` without remounting components or losing keyboard focus, selection, or scroll position:

[!code-csharp[M16Snippets.cs](../../../../snippets/Ravia.Learn.Snippets/M16Snippets.cs#M16RuntimeAppearance)]

- **Independent `O(1)` color-scheme swaps:** Toggling `ColorScheme.Light ↔ ColorScheme.Dark` (or following `ColorScheme.System`) updates the GPU palette uniform buffer and replays cached draw commands (`0` layout solves) independently of the active design system. The Built-In CPU renderer keeps no draw commands, so it renders one complete frame instead.
- **Multi-window inheritance:** Secondary windows inherit application defaults until explicitly overridden via their per-window `IAppearanceService`, and return to inheritance via `ClearDesignSystemOverride()` / `ClearColorSchemeOverride()`.
- **Capability, CPU & Web fallbacks:** On reduced-transparency accessibility settings or the Built-In CPU renderer (`RenderCapabilities.None`), and with high contrast, `backdrop-glass-*` becomes a nearly solid fill (at least 94% opaque) and the layout stays the same. The fill uses the style's own background color, so tint glass with a theme color such as `bg-surface/40`. A fixed tint such as `#FFFFFF20` turns almost white, which hides light text in the dark scheme. When targeting `Ravia.Web`, `Ravia.Compiler` emits `RaviaWebDesignSystemCss.g.cs` with matching cascade precedence.

## Effective Style Inspector (`#if DEBUG || RAVIA_DIAGNOSTICS`)

Inspect winning declarations, discarded layers, source file/line locations, and safety adjustments in `Debug` or when `EnableRaviaDiagnostics=true` — compiled out to **0 B** in standard Release NativeAOT builds:

[!code-csharp[M16Snippets.cs](../../../../snippets/Ravia.Learn.Snippets/M16Snippets.cs#M16EffectiveStyleInspector)]

## Testing & `0 B` Steady-State GC Verification

Use `RaviaTestHost.Create(builder, ...)` to test all registered systems, custom theme slot swaps, and `0 B` steady-state GC allocation gates:

[!code-csharp[M16Snippets.cs](../../../../snippets/Ravia.Learn.Snippets/M16Snippets.cs#M16TestingAndZeroGc)]

## Next Steps

- [Theming & O(1) Palette Swaps](/styling/theming/)
- [Custom `@theme`, Constructor DI & `ILocalization`](/fundamentals/theming-di-localization/)
- [Templates, `[RaviaPreview]` & `ravia` CLI](/fundamentals/templates-preview-cli/)
- [Compiler Diagnostics (`RAV001`–`RAV099`)](/reference/compiler-diagnostics/)
