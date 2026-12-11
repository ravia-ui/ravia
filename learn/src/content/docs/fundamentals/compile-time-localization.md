---
title: "Compile-Time CLDR Localization (.arb & .ravia.l10n.json)"
description: "Zero-GC, NativeAOT-compatible compile-time localization compiling Flutter .arb and .ravia.l10n.json catalogs into strongly-typed CLDR v46 plural/select C# methods."
---

Ravia UI compiles Flutter **`.arb`** and **`.ravia.l10n.json`** catalogs at build time via `Ravia.Compiler`'s incremental Roslyn source generator—producing strongly-typed C# properties and methods that emit UTF-8 straight into `FrameArena` with **0 B steady-state GC**, **zero reflection**, **zero boxing**, and **1-frame selective `CultureEpoch` invalidation**.

## Catalog Formats & Auto-Discovery

Any `**/*.arb` or `**/*.ravia.l10n.json` file in your project is automatically discovered via `<RaviaLocalization>` items by `Ravia.Compiler.props`.

### Flutter `.arb` Format (`l10n/app_en.arb`)

```json
{
  "@@locale": "en",
  "pageTitle": "Compile-Time CLDR Localization",
  "@pageTitle": {
    "description": "Header title for the localization view"
  },
  "itemsCount": "{count, plural, =0{No items selected} one{# item selected} other{# items selected}}",
  "@itemsCount": {
    "placeholders": {
      "count": { "type": "int", "format": "N0" }
    }
  },
  "placeRank": "Finished {rank, selectordinal, one{#st} two{#nd} few{#rd} other{#th}}",
  "@placeRank": {
    "placeholders": { "rank": { "type": "int" } }
  },
  "roleGreeting": "{role, select, admin{Admin {name}} editor{Editor {name}} other{Viewer {name}}}",
  "orderSummary": "Order on {date:d} — {total:N2} USD",
  "@orderSummary": {
    "placeholders": {
      "date": { "type": "DateOnly" },
      "total": { "type": "decimal" }
    }
  }
}
```

### Ravia JSON Format (`l10n/strings.ja.ravia.l10n.json`)

```json
{
  "locale": "ja",
  "messages": {
    "pageTitle": "コンパイル時 CLDR ローカライゼーション",
    "itemsCount": {
      "text": "{count, plural, =0{選択中のアイテムはありません} other{# 件のアイテムを選択中}}"
    }
  }
}
```

You can mix `.arb` and `.ravia.l10n.json` files inside the same catalog, or group multiple catalogs in one project via MSBuild properties or per-item metadata:

```xml
<PropertyGroup>
  <RaviaLocalizationDefaultLocale>en</RaviaLocalizationDefaultLocale>
  <RaviaLocalizationClassName>AppStrings</RaviaLocalizationClassName>
  <RaviaLocalizationNamespace>MyApp.Localization</RaviaLocalizationNamespace>
</PropertyGroup>
<ItemGroup>
  <RaviaLocalization Update="l10n/checkout_*.arb" ClassName="CheckoutStrings" />
</ItemGroup>
```

Set `<EnableDefaultRaviaLocalizationItems>false</EnableDefaultRaviaLocalizationItems>` if you want to include `<RaviaLocalization Include="..." />` files explicitly.

## Supported ICU MessageFormat Subset & CLDR v46 Plurals

- **Placeholders:** `{name}`, inline .NET format `{date:d}` / `{total:N2}`, and ICU `{amount, number, currency}` / `{when, date, short}` / `{at, time, short}`.
- **Cardinal & Ordinal Plurals:** `{count, plural, [offset:N] =0{...} zero{...} one{...} two{...} few{...} many{...} other{...}}` and `{rank, selectordinal, ...}` with `#` count substitution (bound to the innermost enclosing plural/selectordinal, even across nested `select` blocks) and exact `=N` matching before subtracting `offset:N`.
- **Select Branches:** `{role, select, admin{...} editor{...} other{...}}` with arbitrary nesting up to depth 16.
- **Apostrophe Escaping:** `''` produces literal `'`; `'` before `{`, `}`, or `#` (inside plural) opens a quoted literal span; lone apostrophes like `"Don't"` stay literal.
- **Compiled CLDR v46 Families:** Germanic (`en`, `de`, `nl`, `sv`, `da`, `nb`/`nn`/`no`, `fi`, `et`, `el`, `hu`, `tr`, `bg`), Polish (`pl`), East Slavic (`ru`, `uk`, `be`), Czech/Slovak (`cs`, `sk`), 6-form Arabic (`ar`), Romance (`fr`, `es`, `pt`, `it`, `ca`), Lithuanian (`lt`), Romanian (`ro`), Welsh (`cy`), CJK/other-only (`ja`, `zh`, `ko`, `th`, `vi`, `id`, `ms`), and fallback `other`, plus English/French/Italian/Swedish/Ukrainian ordinals.

## Zero-GC Usage in `.ravia` Components

Generated catalogs extend `RaviaCompiledLocalizationBase` and implement `ILocalization` directly:

- **0-argument properties** return an 8-byte `LocalizedText<AppStrings>` struct backed by PE `.rodata` UTF-8 (`"..."u8`) and interned string literals (`ToString()` allocates **0 B GC**).
- **Parameterized methods** return stack-only `readonly struct` values implementing `IUtf8SpanFormattable`, `ISpanFormattable`, and `WriteTo(IBufferWriter<byte>)`—streaming UTF-8 directly into `FrameArena` via `<Text>@L.ItemsCount(_count)</Text>` with **0 B GC** and **zero boxing**.
- **`@inject AppStrings L`** automatically emits `Observe(L)` so calling `L.SetCulture("pl")` selectively invalidates observing components on the next frame while leaving static siblings memoized.
- **Zero-DI views:** Call `AppStrings.For(Localization)` to obtain a stack-only `AppStrings.View` struct sharing the catalog's pre-warmed `CultureInfo` cache (`0 B` GC).
- **Incremental migration:** Construct `new AppStrings(existingILocalization)` to share `CurrentCulture`, `CultureEpoch`, and observers with an existing `RaviaLocalization` instance.

[!code-csharp[LaneBW1Snippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneBW1Snippets.cs)]

## Compile-Time Diagnostics (`RAV040`–`RAV045`)

- **`RAV040`** *(Error)* — Malformed JSON, orphan `@key` metadata, missing/invalid BCP-47 locale tag, or invalid message key identifier.
- **`RAV041`** *(Warning)* — Key present in template locale is missing in a translated locale (falls back to parent/template locale; downgrade in `.editorconfig` during incremental translation).
- **`RAV042`** *(Error)* — Translated locale references an unknown placeholder or incompatible selector/type relative to the template locale.
- **`RAV043`** *(Error)* — Invalid ICU MessageFormat syntax (unclosed braces/quotes, missing `other`, `#` outside plural, invalid `offset`, nesting depth > 16).
- **`RAV044`** *(Error)* — Duplicate JSON key, duplicate locale/catalog, or normalized C# member / base-member collision.
- **`RAV045`** *(Error)* — Unsupported placeholder `type` or invalid `format` / ICU style specifier.

See the [Compiler Diagnostics Reference](/reference/compiler-diagnostics/) for details.

## ICU Globalization & Minimal Linux Containers

`Ravia.App` defaults `<InvariantGlobalization>false</InvariantGlobalization>` on desktop apps so `CultureInfo` date and number formatting work out of the box in both Debug and Release NativeAOT.

- **Size-constrained apps or minimal Alpine/distroless Linux containers without `libicu`:** Either install `icu-libs` in your container image or explicitly opt into `<InvariantGlobalization>true</InvariantGlobalization>` in your `.csproj`. Compiled CLDR plural and select rules have **zero ICU dependency** and continue working identically while numeric/date formatters safely fall back to `CultureInfo.InvariantCulture`.
