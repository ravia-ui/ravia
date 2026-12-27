---
title: "Custom @theme, Constructor DI & ILocalization"
description: "Defining project-root custom GPU theme tokens with /0–/100 opacity modifiers, zero-reflection compile-time Constructor DI and [RaviaScoped] lifetimes, and zero-GC reactive ILocalization."
---

Ravia UI keeps custom theming, dependency injection, and runtime language switching strictly compile-time validated, NativeAOT-safe, and **0 B** steady-state GC.

## Project-Root Custom `@theme` & GPU `/opacity` Modifiers

Create `ravia.theme.json` (or `ravia.theme.css` with `@theme { --color-*: ...; }` / `@theme dark { ... }`) at the **application project root** to register up to 40 custom GPU palette slots (`24..63`) or override built-in semantic slots (`1..23`):

```json
{
  "colors": {
    "brand-teal": { "light": "#0D9488", "dark": "#2DD4BF" },
    "brand-coral": { "light": "#EA580C", "dark": "#FB923C" }
  }
}
```

`Ravia.Compiler` generates `RaviaThemeTokens` (`RaviaThemeTokens.Light`, `RaviaThemeTokens.Dark`, plus `ColorToken` constants) and enables Tailwind utility tokens (`bg-brand-teal`, `text-brand-coral`, `border-brand-teal/40`) across `.ravia` markup. Invalid theme definitions or exceeding 40 custom slots report **`RAV034`**.

In `ravia.theme.css`, `@theme` also supports compile-time non-color design tokens (`--spacing-*`, `--radius-*`, `--font-size-*`) and same-kind `var(--...)` aliases (validated with **`RAV092`**), generating `RaviaThemeTokens.{Spacing,Radius,FontSize}` and per-system `RaviaStyleTokens.<System>.*` when paired with `Styles/*.ravia.css`. See [Global Styling & Design Systems](/styling/global-styling-and-design-systems/) for three complete switchable systems (`Default`, `Glass`, `Compact`) and live `IAppearanceService` switching.

All built-in semantic colors, badge tokens, custom `@theme` tokens, and hex literals support `/0`–`/100` opacity modifiers (e.g., `bg-accent/15`, `border-brand-teal/40`, `bg-[#1E293B]/60`, `bg-[#1E293B80]`) with zero GPU ABI overhead and O(1) Light/Dark palette swaps.

## Zero-Reflection Compile-Time Constructor DI & `@inject`

Ravia UI depends strictly on the BCL `System.IServiceProvider` (zero external DI NuGet dependency in `Ravia` core; compatible with `Microsoft.Extensions.DependencyInjection` or any custom provider).

When a `.ravia` component renders a child component with constructor parameters (primary constructor, C# constructor, or `@code` constructor), `Ravia.Compiler` generates direct typed resolution calls:

- Non-nullable parameters → `b.GetRequiredService<T>(typeof(Child))`
- Nullable parameters (`ILogger?`) → `b.GetOptionalService<T>()`
- Defaulted parameters (`int retries = 3`) → `b.TryGetService<T>(out var v) ? v : defaultExpr`
- Ambiguous multiple constructors without `[RaviaActivator]` → **`RAV031`**; unsupported `ref`/`out`/`in`/`params` parameters → **`RAV032`**.
- Opt-in **`[RaviaScoped]`** creates a child `RaviaServiceScopeHandle` when mounting the component and disposes it deterministically on `OnUnmount()` (or if construction throws).
- **`@inject ServiceType PropName`** and **`[Inject]`** properties (including inherited `[Inject]` on base classes) are populated before `OnInitialized()` via a generated `InjectServices(IServiceProvider)` override; inaccessible setters emit **`RAV033`**.

## Reactive Zero-GC `ILocalization`

Attach a `RaviaLocalization` instance (using BCP-47 string culture tags safe under `InvariantGlobalization=true`) to `ComponentScene` or `RaviaTestHostOptions`:

[!code-csharp[M4eEcosystemSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/M4eEcosystemSnippets.cs)]

- Pre-encoded UTF-8 byte tables power `TryGetUtf8(key, out ReadOnlySpan<byte>)` and `b.Localize(key)` with **0 B** GC allocation per frame.
- `@inject ILocalization L` automatically subscribes via `Observe(L)`, and switching `loc.SetCulture("pl")` triggers selective culture-epoch invalidation on the next demand-driven frame with cross-thread wakeup support.
