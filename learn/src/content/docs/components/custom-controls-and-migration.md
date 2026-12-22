---
title: "Custom Controls & 1-Arg Render Migration"
description: "Author zero-GC handwritten RaviaComponent controls with FrameBuilder.OwnerId, b.Button, GetInteraction, OnEvent, CanvasScope, CanvasBudget, and RenderFragment<T>, plus migrating from 0.1.0-alpha.5 to 0.1.0-alpha.6."
---

Handwritten C# controls and `.ravia`-generated components share **one base class** ([`RaviaComponent`](/api/ravia/raviacomponent/)) and **one render signature**:

```csharp
public override void Render(scoped ref FrameBuilder b)
```

[`FrameBuilder`](/api/ravia/framebuilder/) carries the currently authoring component's generational [`ComponentId`](/api/ravia/componentid/) (`b.OwnerId`) and enclosing [`RenderFragment`](/api/ravia/renderfragment/) key scope on the stack with **0 B steady-state GC** and zero thread-local state.

## 1. Minimal Interactive Control (`b.Button` + `OnEvent`)

A single interactive control needs no `selfId`, no explicit key (defaults to `1u`), and no event-slot declaration. [`FrameBuilder.Button`](/api/ravia/framebuilder/) formats interpolated labels straight into `FrameArena` as UTF-8 and routes activation to [`RaviaComponent.OnEvent(in UiEvent)`](/api/ravia/raviacomponent/) via `ElementNode.SimpleEventSlot` (`65535`):

[!code-csharp[M15Components.cs](../../../../snippets/Ravia.Learn.Snippets/M15Components.cs#M15Counter)]

## 2. Multiple Targets & Sibling Instances (`key:`)

When one component emits multiple interactive or independently measured targets, give each sibling a non-zero component-local constant key (`1u`, `2u`, …). Two separate `Stepper` instances can reuse the exact same local keys (`Down = 1u`, `Up = 2u`) because every target is keyed by `(ComponentId, StableKey)`:

[!code-csharp[M15Components.cs](../../../../snippets/Ravia.Learn.Snippets/M15Components.cs#M15Stepper)]

:::tip[Avoid duplicate keys in the same owner]
Never emit two interactive targets or two measured `<Canvas>` nodes with the same effective key under the same owner (including two unkeyed `b.Button(...)` calls, which both default to `1u`). Use `b.TryFindDuplicateTarget(out DuplicateTargetDiagnostic diag)` or `host.AssertNoDuplicateTargets()` to catch collisions deterministically at `0 B` GC.
:::

## 3. Reading Live Interaction State (`GetInteraction`) & Disabled Controls

Call [`b.GetInteraction(key)`](/api/ravia/framebuilder/) **before** emitting a target to read its immutable [`InteractionState`](/api/ravia/interactionstate/) (`IsHovered`, `IsPressed`, `IsFocused`, `ShowFocusRing`). Always mutate state inside `OnEvent` / `DispatchEvent`, never inside `Render`:

[!code-csharp[M15Components.cs](../../../../snippets/Ravia.Learn.Snippets/M15Components.cs#M15Toggle)]

Because a pre-emission interaction snapshot cannot infer whether your control just became disabled on the current frame, skip `GetInteraction`, omit interactive flags (`InteractionPresets.None`), and pass `ElementNode.NoEventSlot` when disabled:

[!code-csharp[M15Components.cs](../../../../snippets/Ravia.Learn.Snippets/M15Components.cs#M15DisabledPattern)]

## 4. Forwarded & Repeated Fragments (`RenderFragment<TContext>`)

Both `RenderFragment.Invoke(ref b)` and `RenderFragment<TContext>.Invoke(ref b, in item, itemKey)` automatically switch `FrameBuilder` to the fragment author's captured `ComponentId` and key scope, then restore the host component's owner in `finally` (including across exceptions and `<ErrorBoundary>` rollbacks):

[!code-csharp[M15Components.cs](../../../../snippets/Ravia.Learn.Snippets/M15Components.cs#M15Fragments)]

:::note[Memoized fragment hosts]
When a handwritten host renders a child that receives a `RenderFragment` whose captured state can change without ordinary parameter equality changing, pass `forceRender: true` to `b.RenderChild(...)` so the child re-invokes the fragment cleanly.
:::

## 5. Scoped 2D Vector Drawing (`CanvasScope` & `CanvasBudget`)

Open a guarded 2D vector surface with [`b.Canvas(in style, mode, key)`](/api/ravia/framebuilder/) (`InteractionMode.None`, `InteractionMode.Click`, or `InteractionMode.Drag`). Hold the returned `CanvasScope` in a **mutable local variable** (`var c = ...; try { ... } finally { c.Dispose(); }`) — never copy it into a `readonly` variable or draw through a stale copy:

[!code-csharp[M15Components.cs](../../../../snippets/Ravia.Learn.Snippets/M15Components.cs#M15DraggableAndMultiTargetCanvas)]

Important `CanvasScope` rules:

1. **Exclusive builder lock:** While a `CanvasScope` is open, competing mutations on the owning `FrameBuilder` (opening a nested canvas, writing text, or changing owner) throw `InvalidOperationException` before corrupting arena cursors. Capture `c.NodeIndex` and `c.StableKey`, close `c.Dispose()` in `finally`, and attach metadata such as `b.SetAccessibilityLabel(node, b.OwnerId.Value, key, "...")` **after** `c.Dispose()`.
2. **Pre-flight capacity checks (`CanvasBudget`):** Inspect `c.IsOpen` (distinguishing a failed open at node/depth capacity from a valid empty canvas) and `c.RemainingBudget.CanFit(commands, points, gradients, utf8Bytes)` before emitting a batch so oversized batches degrade cleanly to a smaller fallback.
3. **Distinct keys on passive canvases:** Even with `InteractionMode.None`, every measured canvas caches its settled bounds by `(ComponentId, StableKey)`. Give every sibling canvas its own non-zero key.
4. **Explicit sizes on `Ravia.Web` HTML fallback:** On `RaviaWebHost` (non-Taffy DOM fallback), `CanvasScope` resolves `Width`/`Height` from explicit `Dimension.Px(...)` style sizes.

## 6. Testing & Diagnostics Inspection by Identity

When multiple instances share local keys (such as two `Stepper`s both using `Up = 2u`), target a specific instance unambiguously with [`UiTarget.ByIdentity(componentId, stableKey)`](/api/ravia-testing/uitarget/) and verify zero key collisions across both [`RaviaTestHost`](/api/ravia-testing/raviatesthost/) and [`RaviaRemoteDriver`](/api/ravia-diagnostics/raviaremotedriver/):

[!code-csharp[M15Components.cs](../../../../snippets/Ravia.Learn.Snippets/M15Components.cs#M15TestingAndDiagnosticsInspection)]

---

## Migrating from `0.1.0-alpha.5` to `0.1.0-alpha.6`

`0.1.0-alpha.6` introduces a **single, source- and binary-breaking** simplification of `IRaviaComponent` and `RaviaComponent`: the redundant `ComponentId selfId` parameter is removed from `Render`.

### 1. Update Handwritten `Render` Overrides & Read `b.OwnerId`

Remove the second parameter from every `Render` override and read `ComponentId selfId = b.OwnerId;` whenever you need the active generational component ID (for example, when mounting child components, pushing cascading values, or calling raw `Open*` APIs):

[!code-csharp[M15Components.cs](../../../../snippets/Ravia.Learn.Snippets/M15Components.cs#M15OwnerIdAndRenderChild)]

### 2. Always Render Children via `b.RenderChild(...)` — Never `child.Render(ref b)`

:::caution[Never call `child.Render(ref b)` directly]
Under the 1-arg contract, `FrameBuilder` tracks the active owner on the stack. Calling `child.Render(ref b)` directly skips `ComponentHost`'s ownership transition, leaves `b.OwnerId` pointing at the **parent**, and silently misroutes the child's buttons, focus, canvas keys, and `OnEvent` callbacks to the parent. Always render mounted child components through `b.RenderChild(child, childId, paramsChanged: ..., forceRender: ...)`.
:::

### 3. Event Dispatch Slot Reservation (`65535` & `65534`)

- `ElementNode.SimpleEventSlot` (`65535`) is reserved for `RaviaComponent.OnEvent(in UiEvent)`.
- `Ravia.Compiler` caps generated event slots per component at `ElementNode.MaxGeneratedEventSlot` (`65534`), emitting `RAV003` on overflow.
- If a handwritten component overrides **both** `DispatchEvent(int slotId, in UiEvent e)` and uses `b.Button(...)` / `b.Canvas(...)` / `OnEvent`, forward `ElementNode.SimpleEventSlot` to `base.DispatchEvent(slotId, in e)` (generated `.ravia` components forward this automatically).

### 4. Mandatory Clean Rebuild & Debug Restart

Because the abstract `RaviaComponent.Render` signature changed with no compatibility shim:

1. Upgrade **all** `Ravia.*` packages (including `Ravia.Compiler` and `Ravia.App`) together to `0.1.0-alpha.6`.
2. Delete stale generated `.g.cs` files (`dotnet clean` or remove `obj/`) before rebuilding so `Ravia.Compiler` regenerates 1-arg `Render(scoped ref FrameBuilder b)` partials cleanly.
3. Perform a full **Debug restart** (live Hot Reload cannot apply an abstract method signature change across binaries).

## Next Steps

- [Programmatic `FrameBuilder` & Fluent API](/components/fluent-builder/)
- [Events, focus & keyboard navigation](/components/events-and-focus/)
- [UI Testing (`Ravia.Testing`)](/fundamentals/testing/)
- [Live Diagnostics, Remote E2E & MCP](/fundamentals/diagnostics-and-live-e2e/)
