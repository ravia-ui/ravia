---
title: "Generics, Component Directives & Logical RTL Tokens"
description: "Compile-time @typeparam generic .ravia components, @inherits, @ref, @bind:after / @bind:event, multi-arg KeyedEventTable lambdas, and logical RTL + per-side border Tailwind tokens with 0 B steady-state GC."
---

Ravia UI compiles **`@typeparam`**, **`@inherits`**, **`@ref`**, **`@bind:after` / `@bind:event`**, **1–3 argument `KeyedEventTable` lambdas**, and **logical RTL / per-side border Tailwind tokens** entirely at build time—maintaining **0 B steady-state GC**, **zero value-type boxing**, **zero reflection**, and full **NativeAOT** and **Hot Reload (`ENC0021`)** compatibility.

## Generic Components (`@typeparam`)

Declare one or more type parameters with optional standard C# `where` constraints at the top of any `.ravia` component:

```razor
@typeparam TItem where TItem : IEquatable<TItem>
@inherits SelectableListBase<TItem>

<Col Class="gap-1.5">
    @for (int i = 0; i < Items.Length; i++)
    {
        <Button @key="i"
                OnClick="() => PickRow(Items[i], i)"
                Class="ps-4 pe-3 py-2 rounded-s-lg border-s-4 border-brand-teal">
            @if (ItemTemplate.HasValue)
            {
                @ItemTemplate(Items[i])
            }
            else if (Items[i] is string s)
            {
                <Text>@s</Text>
            }
            else if (Items[i] is int n)
            {
                <Text>@n</Text>
            }
        </Button>
    }
</Col>

@code {
    [Parameter] public TItem[] Items { get; set; } = Array.Empty<TItem>();
    [Parameter] public RenderFragment<TItem> ItemTemplate { get; set; }
}
```

### Explicit vs. Inferred Type Arguments

You can pass type arguments explicitly or let `Ravia.Compiler` infer them via compile-time unification from `[Parameter]` expressions and `@ref`:

```razor
<!-- Explicit value-type instantiation (zero boxing + 0 B GC via <ItemTemplate> & ArenaInterpolatedStringHandler) -->
<M7b2GenericPicker TItem="int"
                   @ref="_intPicker"
                   Items="@_counts"
                   HasSelection="@_hasSelection"
                   @bind-Selected="_selectedCount"
                   @bind-Selected:after="OnAfterSelection">
    <ItemTemplate Context="n">
        <Text>@n</Text>
    </ItemTemplate>
</M7b2GenericPicker>

<!-- Inferred TItem=Product with strongly typed <ItemTemplate Context="p"> -->
<M7b2GenericPicker Items="@_products" @bind-Selected="_selectedProduct">
    <ItemTemplate Context="p">
        <Text>@p.Title</Text>
    </ItemTemplate>
</M7b2GenericPicker>
```

> [!TIP]
> To avoid Hot Reload `ENC0021` restrictions on generic classes, `Ravia.Compiler` never emits `static readonly` fields inside generic `.ravia` components—all compiled styles, `<Image>`, `<SvgImage>`, and `<Icon>` helpers are emitted as `private static` methods.

## Base Components (`@inherits`)

Use `@inherits BaseType` to share `[Parameter]`, `[CascadingParameter]`, `[Inject]` DI dependencies, and helper methods across `.ravia` components without needing a `.ravia.cs` code-behind file:

```razor
@typeparam TItem where TItem : IEquatable<TItem>
@inherits SelectableListBase<TItem>
```

The compiler validates that `@inherits` is not duplicated, does not form a cycle, and targets a non-`sealed`, non-`static` class deriving from `RaviaComponent` (`RAV048`). `@inherits` is forbidden in `_Imports.ravia` (`RAV003`).

## Component Instance Capture (`@ref`)

Capture a mounted custom component instance with `@ref="_field"`:

```razor
@if (_showPicker)
{
    <M7b2GenericPicker TItem="int" @ref="_intPicker" Items="@_counts" />
}
```

- When a `@ref` component sits inside a conditional branch (`@if` / `@else` / `switch`), Ravia emits a stack-local `bool __refVisited_N` guard and clears `_field = default!` on the exact frame the component unmounts.
- Capturing primitives (`<Box @ref="_x" />`) is rejected at compile time with `RAV049`.

## Two-Way Binding Modifiers (`@bind:after` & `@bind:event`)

Attach synchronous post-update hooks and custom event bindings to `<TextInput>`, `<TextArea>`, and custom components in any attribute order:

```razor
<!-- Commit on OnChange instead of OnInput, then run OnFilterCommitted() -->
<TextInput @bind-Value="_filter"
           @bind-Value:event="OnChange"
           @bind-Value:after="OnFilterCommitted" />

<!-- Bind custom component using a custom RaviaCallback<T> property name -->
<M7b2GenericPicker Items="@_items"
                   @bind-Selected="_selected"
                   @bind-Selected:event="OnPicked"
                   @bind-Selected:after="OnSelectionChanged" />
```

- Execution order is deterministic: assign target → `StateHasChanged()` → invoke `:after` method.
- `:after` must reference a synchronous `void` parameterless method (async `Task`/`ValueTask` methods emit `RAV027`; anonymous lambdas emit `RAV020`; orphan modifiers without `@bind-<Prop>` emit `RAV027`).

## Multi-Argument `KeyedEventTable` Lambdas (1–3 Captured Args)

Event lambdas on buttons and `<RichText><Span OnClick>` capture up to **3 value or reference arguments** plus an optional trailing `in UiEvent` parameter with **zero closure allocations** by packing them into a typed `ValueTuple`:

```razor
<Button @key="s * 4 + r * 2 + c"
        OnClick="e => OnMatrixClick(s, r, c, e)">
    Cell @s:@r:@c
</Button>
```

Lambdas capturing 4+ arguments or placing `e` before the trailing position are diagnosed with `RAV028`.

## Logical RTL & Per-Side Border Tailwind Tokens

Ravia maps logical CSS properties to physical `Left`/`Right` edges at compile time via dual `private static` LTR/`_Rtl` methods—emitted **only** on elements that actually contain logical tokens:

| Category | Logical Tokens | Physical Counterparts |
| :--- | :--- | :--- |
| **Padding** | `ps-*`, `pe-*`, `ps-safe`, `pe-safe` | `pl-*`, `pr-*`, `pl-safe`, `pr-safe` |
| **Margin** | `ms-*`, `me-*`, `-ms-*`, `-me-*`, `ms-auto`, `me-auto` | `ml-*`, `mr-*`, `m*-auto` |
| **Inset** | `start-*`, `end-*`, `-start-*`, `-end-*`, `start-auto`, `end-auto` | `left-*`, `right-*`, `*-auto` |
| **Border Radius** | `rounded-s-*`, `rounded-e-*`, `rounded-ss-*`, `rounded-se-*`, `rounded-es-*`, `rounded-ee-*` | `rounded-tl/tr/br/bl-*` |
| **Per-Side Borders** | `border-s[-0\|2\|4\|8\|[Npx]]`, `border-e[-...]` | `border-t/r/b/l/x/y[-0\|2\|4\|8\|[Npx]]`, `border-8` |
| **Text Alignment** | `text-start`, `text-end` (flips in RTL) | `text-left`, `text-right` (stays physical in RTL) |
| **Direction Scope** | `dir-ltr`, `dir-rtl`, `dir-auto` (responsive `md:dir-rtl` supported; `hover:dir-*` rejected with `RAV012`) | `<Directionality Direction="..." />` |

Mixed physical + logical cascades (`pl-1 ps-4` vs. `ps-4 pl-1`, `border-l-2 border-s-4` vs. `border-s-4 border-l-2`) preserve exact CSS source-order precedence in both LTR and RTL.

## Diagnostics Reference

| Code | Severity | Meaning |
| :--- | :---: | :--- |
| `RAV046` | Error | Invalid or duplicate `@typeparam` directive (including unsupported `allows ref struct` constraints) |
| `RAV047` | Error | Generic component type arguments could not be inferred; specify explicit `T*="..."` attributes |
| `RAV048` | Error | Invalid `@inherits` directive (duplicate, circular, `sealed`, `static`, `interface`, or non-`RaviaComponent` base) |
| `RAV049` | Error | `@ref` is only supported on custom components, not built-in layout/leaf primitives |
