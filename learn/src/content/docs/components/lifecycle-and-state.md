---
title: "Lifecycle, State & @key Memoization"
description: "Understand RaviaComponent lifecycle hooks, StateHasChanged, @key reconciliation, and ping-pong FrameArena subtree memoization."
---

[`ComponentHost`](/api/ravia/componenthost/) manages the full lifecycle of mounted [`RaviaComponent`](/api/ravia/raviacomponent/) instances with deterministic teardown and zero-GC subtree memoization.

## Lifecycle Hooks

| Method | When it runs | Common use |
|---|---|---|
| `OnInitialized()` | Once immediately after the component is first mounted. | Initialize collections, default state, or subscriptions. |
| `OnParametersSet()` | After `OnInitialized()` and whenever a parent supplies updated `[Parameter]` values. | Recompute derived view state from changed parameters. |
| `Render(scoped ref FrameBuilder b, ComponentId selfId)` | Generated from `.ravia` / `.razor` (or overridden manually); runs only when the component or a descendant is dirty. | Emit `ElementNode`s into `FrameArena`. |
| `DispatchEvent(int slotId, in UiEvent e)` | Synchronously on the UI thread when an interactive event targets this component. | Handle clicks, text input, focus, scroll, or image load/error. |
| `OnUnmount()` | Once when the component is pruned from the tree (followed automatically by `IDisposable.Dispose()` if implemented). | Release timers, external subscriptions, or unmanaged resources. |

## State Invalidation (`StateHasChanged`)

Call `StateHasChanged()` inside event handlers or state setters to mark **only the owning component** (and its ancestor dirty-descendant flags) dirty:

- Clean sibling subtrees are **not re-rendered**—`ComponentHost` copies their previous `ElementNode` slice from the inactive ping-pong `FrameArena` and rebases node, text, and control slot indices in `O(nodes)` with **0 B GC**.
- For cross-thread updates (background tasks), calling `StateHasChanged()` (or [`ComponentHost.MarkComponentDirty`](/api/ravia/componenthost/#markcomponentdirty-componentid)) from any thread enqueues a lock-free dirty update and triggers the registered [`ComponentHost.SetCrossThreadWakeup`](/api/ravia/componenthost/#setcrossthreadwakeup-action) callback to wake the OS event loop safely.

## `@key` Reconciliation

Use `@key` in two scenarios:

1. **Dynamic lists (`@foreach`, `<Virtualize>`):** Attach `@key="row.Id"` on the top-level element of each item so `<TextInput>` buffers, `<ScrollView>` positions, `<Image>` slots, and child component instances stay bound to the right item when rows are inserted, filtered, or reordered.
2. **Programmatic control access:** Give a `<TextInput>` a constant `@key="_searchKey"` so you can read or mutate its buffer via `GetInputText(_searchKey)`, `TryGetInputUtf8(_searchKey, out var utf8)`, or `TextInputStates.SetTextUtf8(...)`.

:::tip
`@key` accepts integer keys (`int`, `uint`, `long`), strings, or any value combined via `RaviaKeys.Combine`. Prefer `int`/`uint` keys in hot loops for fastest zero-allocation hashing.
:::

## Zero-GC Reactive State (`RaviaObservable`, `Observe`, `<CascadingValue>`)

- **`RaviaObservable` & `Observe`:** Inherit ViewModels and stores from [`RaviaObservable`](/api/ravia/raviaobservable/) and update fields with `SetField(ref _field, value)` (`Lock`-synchronized with deferred compaction so background threads can call `NotifyChanged()` safely at `0 B` GC). Components subscribe with `Observe(ref _observedVm, Vm)` (automatically unsubscribing the previous reference on swap and detaching in `OnUnmount`) or bridge existing `INotifyPropertyChanged` models via `ObservePropertyChanged(ref _slot, model)`.
- **`<CascadingValue>` & `[CascadingParameter]`:** Pass ambient state (theme settings, stores, or the host-provided [`ViewportInfo`](/api/ravia/viewportinfo/)) down the tree without prop drilling or value-type boxing. Components declare `[CascadingParameter]` (with optional `Name = "..."`), and `Ravia.Compiler` emits a zero-reflection `ApplyCascadingParameters` override with selective memoization invalidation.
- **Two-Way `@bind-*` & Captured-Key Lambdas:** Use `@bind-Value="_query"` (optional `@bind-Value:event="OnChange"`) on `<TextInput>`, `@bind-<Prop>="_val"` on custom components declaring `[Parameter] public RaviaCallback<T> <Prop>Changed { get; set; }`, and single-argument captured-key lambdas (`OnClick="() => Select(item.Id)"` or `OnClick="e => Vm.Pick(item.Id, e)"`) lowered to named `private static` thunks (`0 B` GC, zero closures, Hot Reload safe).
- **Container-Adaptive `<LayoutBox>`:** Wrap responsive regions in `<LayoutBox Context="bounds">` to branch on settled container bounds (`bounds.IsValid`, `bounds.Width`, `bounds.Height`) with a gated pre-present settle pass (`1×` layout on steady-state frames).

## Next Steps

- [Events, focus & keyboard navigation](/components/events-and-focus/)
- [Programmatic FrameBuilder & Fluent API](/components/fluent-builder/)
- [Zero-GC authoring guide](/fundamentals/zero-gc-guide/)
