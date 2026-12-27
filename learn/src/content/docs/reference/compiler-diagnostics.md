---
title: "Compiler Diagnostics (RAV001–RAV099)"
description: "Complete reference for every build-time diagnostic emitted by Ravia.Compiler with causes and fixes."
---

`Ravia.Compiler` validates `.ravia` (and backward-compatible `.razor`) syntax, portable primitives, Tailwind tokens, and event bindings at compile time. All diagnostics default to **Error** so invalid markup or non-portable web APIs can never slip into a build.

| Code | Category | Summary | How to Fix |
|---|---|---|---|
| **`RAV001`** | `Ravia.Razor` | Raw HTML tag forbidden (`<div>`, `<span>`, `<p>`, `<input>`, `<img>`, `<table>`, etc.) | Replace with the suggested Ravia primitive (`<Box>`, `<Row>`, `<Col>`, `<Text>`, `<Button>`, `<TextInput>`, `<Image>`). |
| **`RAV002`** | `Ravia.Razor` | `IJSRuntime` / JS interop forbidden | Remove browser JS interop references—`Ravia.Gpu` has no embedded browser runtime. |
| **`RAV003`** | `Ravia.Razor` | Invalid `.ravia` / `.razor` syntax (unclosed tags, mismatched end tags, child elements inside leaf `<Image>` / `<TextInput>` / `<Br />`), exceeding `65,534` generated event slots (`ElementNode.MaxGeneratedEventSlot`), or cross-assembly ambiguous component names | Fix tag balancing, split oversized components within the `65,534` event-slot cap, or qualify/import the intended component namespace unambiguously. |
| **`RAV004`** | `Ravia.Razor` | Unsupported attribute, dynamic `@Class` expression, missing required attribute (`Src` on `<Image>`, `Viewport` on `<GpuViewport>`, `Items` on `<Virtualize>`, `Open` on `<Popover>`, `Value` on `<Text>` inside a `<ThreeCanvas>`), words between the tags of such a 3D `<Text>`, or invalid enum literal (e.g., `Fit="Stretch"`) | Use a compile-time literal `Class="..."`, supply required attributes, and use valid enum literals (`Fill`, `Cover`, `Contain`, `None`). For words in a 3D scene write `<Text Value="Pump" />`; UI text belongs [inside `<Html>` or in a component of its own](/three/interaction-text/). |
| **`RAV005`** | `Ravia.Razor` | Reserved future primitive (`<MapView>`, `<MapMarker>`) | Wait for Milestone `M3c` (these tags are reserved so apps don't collide with future core controls; `<GpuViewport>` shipped in `M3a`, and `<VideoSurface>` / `<NativeHost>` / `<Video>` shipped in `M3b`). |
| **`RAV010`** | `Ravia.Tailwind` | Unknown Tailwind utility token (includes *"Did you mean...?"* edit-distance suggestion) | Fix the typo or consult the [Tailwind Utility Reference](/styling/tailwind-tokens/). |
| **`RAV011`** | `Ravia.Tailwind` | Unsupported Tailwind variant prefix or invalid prefix order | Supported prefixes are `[sm\|md\|lg\|xl]?:[hover\|focus\|active]?:utility` (e.g., `md:p-4`, `lg:hover:bg-accent`). Use semantic color tokens (`bg-surface`, `text-primary`) instead of `dark:`. |
| **`RAV012`** | `Ravia.Tailwind` | Malformed arbitrary value/color, invalid `/opacity` outside `0..100`, variant-prefixed motion directive (`hover:transition-colors`, `sm:animate-spin`), double-negated translate (`--translate-x-4`, `-translate-x-[-12px]`), or out-of-range/invalid arbitrary motion value (`opacity-[1.5]`, `scale-[-1]`, `duration-[200s]`) | Use valid `[12px]`, `[50%]`, `[#RRGGBB]`, `[#RRGGBBAA]`, `/0`–`/100`, `[250ms]`, `[0.35]`, place motion directives in base `Class` or conditional ternaries, and use single negation (`-translate-x-[12px]` or `translate-x-[-12px]`). |
| **`RAV020`** | `Ravia.Events` | Invalid event handler binding (non-lambda invalid syntax) | Bind a named method (`OnClick="Increment"` or `OnInput="HandleInput(e)"`), a typed fragment `UiCommand` (`OnClick="@v.TogglePlay"`), or a single-argument captured-key lambda (`OnClick="() => Select(item.Id)"`). |
| **`RAV021`** | `Ravia.Assets` | Embedded image or icon asset (`asset://{PackageId}/...` or local `<RaviaAsset>`) not found (includes *"did you mean...?"* edit-distance suggestion) | Declare the file via `<RaviaAsset Include="assets/**" />` in the owning project/library, check the `PackageId`, fix the typo, or prefix `<Image Src>` with `file://` for an external filesystem path. |
| **`RAV024`** | `Ravia.Razor` | Invalid child content or fragment slot on a custom component (missing `ChildContent` / named `RenderFragment` parameter, duplicate slot, or mixing named slots with bare siblings) | Declare `[Parameter] public RenderFragment ChildContent { get; set; }` or a matching named `RenderFragment` / `RenderFragment<T>` property, and do not mix named slot tags with bare sibling markup. |
| **`RAV025`** | `Ravia.Tailwind` | Interactive state variant (`hover:`, `focus:`, `active:`) used inside `Class="..."` on a custom component | Remove interactive variant prefixes from custom component `Class="..."` overrides; style interactive states on primitives (`<Button>`, `<Box>`) inside the component or a custom fragment slot instead. |
| **`RAV026`** | `Ravia.Tailwind` | `Class="..."` specified on a custom component that does not declare `[Parameter] public StyleOverride Style { get; set; }` | Add `[Parameter] public StyleOverride Style { get; set; }` to the target component and apply it with `Style.ApplyTo(ref rootStyle)`, or remove the `Class` attribute. |
| **`RAV027`** | `Ravia.Razor` | Invalid `@bind-<Prop>` directive (missing matching `[Parameter] public RaviaCallback<T> <Prop>Changed` on a custom component, or binding to a loop/context local variable) | Declare `[Parameter] public RaviaCallback<T> <Prop>Changed { get; set; }` on the target component and bind to a writable component field/property (never a `@foreach` or `Context` local). |
| **`RAV028`** | `Ravia.Events` | Unsupported event lambda form (multi-argument call, inline mutation, block body, ambiguous overload, `Task`/`ValueTask` return, or chain deeper than `Member.Method`) | Rewrite as `() => Method(arg)`, `e => Method(arg, e)`, `() => Member.Method(arg)`, or `e => Member.Method(arg, e)` targeting an unambiguous synchronous method, or extract a named handler. |
| **`RAV029`** | `Ravia.Tailwind` | Motion directive (`transition*`, `duration-*`, `ease-*`, `animate-*`) used inside `Class="..."` on a custom component | Move motion directives onto primitive elements inside the component; pass `opacity-*`, `scale-*`, `translate-*`, or `origin-*` through `StyleOverride` instead. |
| **`RAV030`** | `Ravia.Razor` | Invalid `[RaviaPreview]` target, non-`static`/parameterized/non-`RaviaComponent` method, inaccessible type/constructor, or duplicate preview `Name` | Place `[RaviaPreview]` on a concrete, accessible parameterless `RaviaComponent` (or `@attribute [RaviaPreview]`), or on a `public`/`internal` `static` parameterless method returning `RaviaComponent`, with a unique `Name`. |
| **`RAV031`** | `Ravia.DI` | Ambiguous DI constructor on a child component (multiple accessible constructors without `[RaviaActivator]`, or multiple `[RaviaActivator]` constructors) | Mark exactly one constructor with `[RaviaActivator]` or keep a single accessible constructor. |
| **`RAV032`** | `Ravia.DI` | Unsupported constructor parameter modifier (`ref`, `out`, `in`, or `params`) on a DI-constructed component | Remove `ref`/`out`/`in`/`params` modifiers from injected constructor parameters. |
| **`RAV033`** | `Ravia.DI` | `[Inject]` property has no accessible setter (e.g., `private set` on a base class or get-only property) | Give the `[Inject]` property a `public`, `protected`, or `internal` setter (or use constructor injection). |
| **`RAV034`** | `Ravia.Theme` | Invalid `ravia.theme.json` / `ravia.theme.css` syntax, malformed hex color, duplicate token across JSON/CSS, or > 40 custom color slots (`24..63`) | Fix theme syntax/colors, deduplicate tokens, and keep custom colors within the 40-slot GPU palette budget (`24..63`). |
| **`RAV035`** | `Ravia.Assets` | Invalid, duplicate, unsupported-extension, or missing-`Family` `<RaviaFont>` MSBuild item | Provide `Family="FontName"` and a `.ttf`/`.otf`/`.ttc` file path on every `<RaviaFont>` item with no duplicate `(Family, Path)` pairs. |
| **`RAV036`** | `Ravia.Razor` | `<Span>` used outside `<RichText>`, non-`<Span>` child inside `<RichText>`, unsupported attribute on `<Span>`, or box-layout/variant utility on `<Span>` | Place `<Span>` only inside `<RichText>` and restrict `<Span Class="...">` to inline typography utilities (`font-*`, `text-*`, `tracking-*`, `italic`, `underline`, `line-through`, `tabular-nums`). |
| **`RAV037`** | `Ravia.Motion` | *(Warning)* `transition-layout` placed inside an unkeyed `@foreach`/`@for` loop with no explicit `@key` on the element or an enclosing loop-scoped ancestor | Add `@key="item.Id"` on the `transition-layout` element (or its enclosing loop item wrapper) so FLIP tracks each item's identity across reorders. |
| **`RAV040`** | `Ravia.Localization` | Malformed `.arb` / `.ravia.l10n.json` JSON syntax, orphan `@key` metadata, missing/invalid BCP-47 locale tag, or message key that cannot normalize to a valid C# identifier | Fix JSON syntax, remove orphan `@key` entries, declare a valid BCP-47 locale (`@@locale`, `locale`, or filename suffix), and ensure message keys normalize to valid C# identifiers. |
| **`RAV041`** | `Ravia.Localization` | *(Warning)* Localization key declared in the template locale is missing from a non-template locale (falls back to parent/template locale at compile time) | Add the missing translation key in the target locale file, or configure `dotnet_diagnostic.RAV041.severity` in `.editorconfig` during incremental translation. |
| **`RAV042`** | `Ravia.Localization` | Placeholder name in a translated locale is not declared in the template locale, or placeholder kind (`plural`/`select`/`number`/`date`/`time`) disagrees with the template type | Match placeholder names (`translatedPlaceholders ⊆ templatePlaceholders`) and compatible selector/format kinds with the template locale. |
| **`RAV043`** | `Ravia.Localization` | Invalid ICU MessageFormat syntax (unclosed `{` or quoted `'...`, missing mandatory `other{...}` branch, `#` outside `plural`/`selectordinal`, negative/invalid `offset`, or nesting depth > 16) | Balance braces and quoted literals, include an `other{...}` branch in every `plural`/`selectordinal`/`select`, quote literal `#` as `'#'`, and use non-negative integer offsets. |
| **`RAV044`** | `Ravia.Localization` | Duplicate JSON key, duplicate locale in the same catalog, duplicate `(Namespace, ClassName)` catalog, or normalized C# member collision with another key, `ClassName`, or `RaviaCompiledLocalizationBase` member | Deduplicate keys/locales/catalogs and rename keys that collide after PascalCase normalization (e.g., `item_count` vs `itemCount` or `set_culture` vs `SetCulture`). |
| **`RAV045`** | `Ravia.Localization` | Unsupported placeholder `type` in `@key.placeholders` or invalid/incompatible `format` / ICU style specifier (including `:fmt` on `string`/`bool`/`Guid`, `R` on non-floating types, or unsupported Flutter `intl`-only skeletons) | Use a supported placeholder type (`String`, `int`, `long`, `double`/`num`, `float`, `decimal`, `bool`, `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `Guid`) and a compatible .NET format or supported ICU style. |
| **`RAV070`** | `Ravia.NativeModule` | Invalid `[RaviaNativeModule]` type declaration (non-`partial`, `static`, `abstract`, generic, `record`, or nested type) | Apply `[RaviaNativeModule]` only to a top-level, non-generic, non-static `public` or `internal` `partial class`. |
| **`RAV071`** | `Ravia.NativeModule` | `[RaviaNativeModule]` declared in a project without `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>` | Enable `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>` in the owning `.csproj` so zero-GC unmanaged FFI and `[UnmanagedCallersOnly]` trampolines can compile. |
| **`RAV072`** | `Ravia.NativeModule` | Unsupported parameter, return, or event payload type (`Task`/`Task<T>`, custom `[StructLayout]` struct, reference class, `ref`/`out`/`in`/`params`, `nint`/`nuint` on Android-targeted modules, or non-final `CancellationToken`) | Use v1 supported types (primitives, primitive-backed `enum`s, `ReadOnlySpan<byte>`, `string`, `ValueTask`, `ValueTask<T>`, trailing `CancellationToken`), or use `Ravia.Rust` for complex struct FFI. |
| **`RAV073`** | `Ravia.NativeModule` | Duplicate Apple C-ABI entry point or Android JNI method/callback signature inside `[RaviaNativeModule]` | Rename the conflicting method/event or specify distinct `EntryPoint` / `JniMethod` overrides (paired `Action<...>` and `<TState>` overloads of the same event must share identical payload/leading types). |
| **`RAV074`** | `Ravia.NativeModule` | Invalid `[RaviaNativeModule]` configuration (`Name`, `AppleLibrary`, `AndroidClass`, `EntryPoint`, `JniMethod`, `AsyncPoolCapacity`/`EventPoolCapacity` outside `1..65536`, invalid `Target`, or malformed `[RaviaNativeEvent]` signature) | Supply valid identifiers, a slash-separated JVM class name (`dev/raviaui/plugin/MyFacade`), pool capacities in `1..65536`, and `[RaviaNativeEvent]` methods returning `EventSubscription` with trailing `Action<...>` / `(TState, Action<TState, ...>)`. |
| **`RAV075`** | `Ravia.NativeModule` | `[RaviaNativeMethod]` or `[RaviaNativeEvent]` placed on a `static`, non-`partial`, or generic `[RaviaNativeMethod]` member | Declare native bridge members as non-static `partial` methods (and remove generic type parameters from `[RaviaNativeMethod]`). |
| **`RAV076`** | `Ravia.NativeModule` | *(Warning)* Synchronous `[RaviaNativeMethod]` declares a `CancellationToken` parameter that cannot cancel an in-flight native call | Return `ValueTask` or `ValueTask<T>` for cooperative native cancellation, or remove the `CancellationToken` from synchronous methods. |
| **`RAV090`** | `Ravia.Styling` | Invalid `.ravia.css` stylesheet syntax or unsupported selector (e.g., combinators, pseudo-elements, nested unsupported at-rules, or unterminated blocks/comments) | Use Ravia's supported `.ravia.css` grammar: `@theme`, `.class`, `Target`, `Target.variant`, `@part <name>`, and `@scope <name>` (see [Global Styling & Design Systems](/styling/global-styling-and-design-systems/)). |
| **`RAV091`** | `Ravia.Styling` | Unknown style property, invalid value/unit in `.ravia.css`, or unknown semantic color `var(--color-*)` reference | Use a supported M16 style property with valid units (`px`, `%`, `auto`), valid enum keywords, or a declared built-in/custom `var(--color-*)` semantic color token. |
| **`RAV092`** | `Ravia.Styling` | Invalid non-color `@theme` token declaration (`--spacing-*`, `--radius-*`, `--font-size-*`), invalid unit, cross-kind `var(--...)` reference, or alias cycle | Declare non-color `@theme` tokens with valid `px` values or same-kind `var(--...)` aliases without cycles (e.g., `--spacing-toolbar: var(--spacing-control);`). |
| **`RAV093`** | `Ravia.Styling` | Duplicate normalized design system name (e.g., `Styles/Glass.ravia.css` vs `Styles/glass.ravia.css`) or stylesheet class colliding with a built-in Tailwind utility token | Keep normalized design system filenames unique under `Styles/*.ravia.css` and rename classes that collide with Tailwind utility names or prefixes. |
| **`RAV094`** | `Ravia.Styling` | Unknown or ambiguous stylesheet component target or library alias (including reserved `ravia` alias on `[assembly: RaviaStyleLibraryAlias]`) | Target a built-in primitive, annotate the component with `[RaviaStyleTarget("...")]`, or disambiguate cross-library targets with `Alias/ControlName`. |
| **`RAV095`** | `Ravia.Styling` | Unknown or unpublished component `@part` in stylesheet, or `[RaviaStylePart]` declared without `[RaviaStyleTarget]` on the same class | Reference only parts declared via `[RaviaStylePart("...")]` on the target control, and ensure every `[RaviaStylePart]` class also declares `[RaviaStyleTarget]`. |
| **`RAV096`** | `Ravia.Styling` | Public class, variant, or scope missing from a switchable design system (including implicit `Default` when `Styles/Default.ravia.css` is absent) | Declare every shared public class, variant, or scope consistently across all switchable `Styles/*.ravia.css` systems (including `Styles/Default.ravia.css`), or keep helper classes private. |
| **`RAV097`** | `Ravia.Styling` | Cyclic `@apply` helper class reference in `.ravia.css` (e.g., `.a { @apply b; }` and `.b { @apply a; }`) | Break the cycle so `@apply` helper classes form a directed acyclic graph. |
| **`RAV098`** | `Ravia.Styling` | Invalid `Unstyled`, `Variant`, or `StyleVariant` combination on component markup, or `disabled:` state prefix used on a built-in primitive | Remove conflicting `Variant`/`StyleVariant` attributes on the same element, avoid combining `Unstyled="true"` with disallowed style selectors, and restrict `disabled:` rules to non-primitive controls that expose disabled state. |
| **`RAV099`** | `Ravia.Styling` | Style identity hash collision across targets, parts, scopes, variants, or classes | Rename one of the colliding targets, parts, scopes, variants, or classes to produce a distinct 64-bit FNV-1a identity hash. |

## Examples

### `RAV001` — Raw HTML Tag
```razor
@* Bad (RAV001) *@
<div class="p-4"><span>Hello</span></div>

@* Good *@
<Col Class="p-4"><Text>Hello</Text></Col>
```

### `RAV020` — Anonymous Lambda Event Binding
```razor
@* Bad (RAV020) *@
<Button OnClick="() => _count++">+1</Button>

@* Good *@
<Button OnClick="Increment">+1</Button>
```

### `RAV021` — Missing Embedded Asset
```razor
@* Bad (RAV021 — typo or missing <RaviaAsset Include="assets/**" />) *@
<Image Src="assets/images/testimg.jpgg" Class="w-32 h-32" />

@* Good (validated at compile time against <RaviaAsset>) *@
<Image Src="assets/images/testimg.jpg" Class="w-32 h-32" />

@* Good (explicit external filesystem path) *@
<Image Src="file://photos/external.jpg" Class="w-32 h-32" />
```

### `RAV091` / `RAV092` — Invalid `.ravia.css` Property, Color Token, or `@theme` Alias Cycle
```css
/* Bad (RAV091 — unknown semantic color var(--color-*)) */
Button { background: var(--color-does-not-exist); }

/* Bad (RAV092 — cross-kind var() alias or cycle) */
@theme {
    --spacing-a: var(--radius-card);
    --spacing-b: var(--spacing-c);
    --spacing-c: var(--spacing-b);
}

/* Good */
@theme {
    --color-brand: #2563EB;
    --spacing-control: 8px;
    --spacing-toolbar: var(--spacing-control);
}
```

### `RAV096` — Missing Cross-System Public Symbol
```css
/* Styles/Glass.ravia.css declares .surface, while Styles/Compact.ravia.css omits it.
   A stylesheet-only helper class stays private and valid until .ravia markup references it as a public class. */
```

```razor
@* Bad (RAV096 — markup references .surface, which is missing from Styles/Compact.ravia.css) *@
<Box Class="surface" />

@* Fix: declare .surface in every switchable Styles/*.ravia.css (including Styles/Default.ravia.css) *@
```

### `RAV098` — Invalid Selector Usage & `disabled:` on Built-In Primitives
```razor
@* Bad (RAV098 — StyleVariant on built-in primitive; use Variant instead) *@
<Button StyleVariant="primary">Save</Button>

@* Bad (RAV098 — Unstyled="true" combined with Variant on primitive) *@
<Button Unstyled="true" Variant="primary">Save</Button>

@* Good — built-in primitive uses Variant; controls with domain Variant enum use StyleVariant *@
<Button Variant="primary">Save</Button>
<Chip Variant="ChipVariant.Filled" StyleVariant="pill" Label="Pill Badge" />
```

```css
/* Bad (RAV098 — disabled: is only allowed on non-primitive controls that expose Disabled state) */
Button { @apply disabled:opacity-50; }
```

## Next Steps

- [Global Styling & Design Systems](/styling/global-styling-and-design-systems/)
- [Components (`.ravia` & `.ravia.cs`)](/components/)
- [IDE Tooling (`.ravia`, Rider & VS Code)](/fundamentals/ide-tooling/)
- [Tailwind utility reference](/styling/tailwind-tokens/)
- [Live Hot Reload](/fundamentals/hot-reload/)
