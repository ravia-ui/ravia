# Razor lowering, nested ownership and fragment dispatch

[Design status and shared gates](../README.md) · [M15 checklist](../../milestones/m15.md) · [Contract and blocking tests](../../m15-component-authoring.plan.md#must-fail-matrix)

**Scheduled design.** API examples are proposals. Apply the M15 plan and its serial proofs before relying on them.

## Four identities

**Locked.** Keep these values separate even when their numeric representations coincide.

| Value | Lifetime and purpose | Counterexample |
|---|---|---|
| ComponentId | Mounted instance including generation, validated by host | Reusing a slot after disposal |
| Effective key | Target within an owner, stable across frames | Using a list index after reorder |
| Dispatch slot | Handler route for a component type | Using a slot as item identity |
| Qualified type | Build-time assembly and target identity for M16 | Styling a single mounted instance as a type |

The view host owns lifecycle, memoization and dependency tracking. The builder carries the current author and key scope. No thread-local owner, global stack or per-frame delegate. Container nesting need not match author nesting.

## Walk a forwarded template

```razor
<Card>
    <Button OnClick="@Save">Save</Button>
</Card>
```

Let parent P author Save. Card K emits its own header, invokes the fragment, then emits a footer. To stress the same code, forward the template through another host, render items 101 and 102 and put a mounted editor E inside item 101.

| Operation | Active author / key scope | Required result |
|---|---|---|
| Enter P, mount K | P/0 → K/0 | Header belongs to K |
| Invoke P's template at item 101 | P/S101 | Save calls P with item 101 |
| Render E | E/0 | Its default key belongs to E |
| Leave E, then template | P/S101 → K/0 | Footer belongs to K |
| Invoke item 102 | P/S102 | Same local key, different target |
| Leave K | P/0 | Parent queries unchanged |

Visual styling follows the insertion point, including deferred overlay placement. Forwarding preserves the original author. Reorder to 102,101 while E has focus. Verify the same logical item, editor state and callback. Remove 101 and replay its stale event. It must do nothing.

## Lowering model

**Proposed API**, schematic expansion of the owned entry after cutover. The actual generated path must preserve the compiler's existing slot, key and context tables.

```csharp
var previous = state.Owner;
state.Owner = new RenderOwner(validatedId, 0);
try { component.Render(ref builder); }
finally { state.Owner = previous; }
```

1. Wrap only actual invocations in RenderOwned. A memoization hit copies already resolved nodes without changing the caller. On a miss use the host's validated ID. Restore owner in error-boundary checkpoints, independent builders and reentrant host paths.
2. Enter fragments with the captured author and existing generated scope. Retain call-site salts, loop mixing, @key and child lookup. A handwritten local key k resolves to k at scope zero or `RaviaKeys.Combine(scope, k)` otherwise. Never remix a generated effective key. Debug-check duplicate interactive and measured targets, including default 1 and explicit 1. Reject local zero.
3. Emit the existing low-level button with author P, effective key and generated Save slot. Dispatch by slot to Save. For repeated templates use the existing static keyed payload route. A hash cannot recover the item. On changed fragment content force child rendering even if ordinary parameters compare equal.
4. On exceptions restore the prior pair in finally. Test fresh, cached, interaction-only dirty and failed paths for both generic and plain fragments. Test the same author under two distinct M16 scopes.

### Generator snapshot for Save

Use [RazorCodeEmitter](../../../../src/Ravia.Compiler/Emission/RazorCodeEmitter.cs) as the starting point. The following schematic excerpt shows the identity-bearing parts of the generated Save fragment. Style, text and generated handler names are illustrative. Retain the actual generated accessibility metadata, line directives and static style methods.

```csharp
// Inside the static fragment thunk, selfId is the captured author.
uint key = scopeKey == 0 ? saveLocalKey
                         : RaviaKeys.Combine(scopeKey, saveLocalKey);
b.OpenButton(saveStyle, selfId.Value, key, flags, saveSlot);
try { EmitPassiveSaveLabel(ref b); }
finally { b.CloseButton(); }

// Inside the author's generated DispatchEvent override.
switch (slotId)
{
    case SimpleEventSlot: base.DispatchEvent(slotId, in e); break;
    case saveSlot: Save(); break;
}
```

In a mounted Render body a generated local can read `var selfId = b.OwnerId;` when needed. Preserve explicit fragment thunk parameters. In both [Invoke overloads](../../../../src/Ravia/Components/RenderFragment.cs) keep the empty guard and compute `itemKey == 0 ? _scopeKey : RaviaKeys.Combine(_scopeKey, itemKey)`. Enter the captured owner only around the thunk. Pass generic context by readonly reference. Verify with a handwritten host calling `ChildContent.Invoke(ref b)` and `ItemTemplate.Invoke(ref b, in item, itemKey)`. Check the captured and active IDs match inside the thunk and the host ID returns afterward.

Keep separate RenderWeb and web fragment contracts. Wrap native fallback calls in scratch builders. Verify the camera adapter's existing owner setup. Leave scene and viewport render signatures alone. At cutover require a clean consumer rebuild and Debug restart. No binary compatibility shim is planned.

## Migration and acceptance

**Proposed reservation.** Audit zero as NoEventSlot and 65535 as simple dispatch. If available, generated slots end at 65534. Test the last valid allocation and RAV003 on the next, including bind, ref, drag, context and keyed paths. Generated switch and advanced overrides forward the reserved route to base exactly once. Preserve Debug Hot Reload.

**Locked sequence.** Keep the two-argument Render during parallel work. Compare native and Web emitted snapshots, offscreen, camera, windows and mobile direct callers. Ownerless helpers fail before writing. Existing raw scenes still work. B8c migrates generator, overrides, adapters, benchmarks, templates and fakes together after 8C. Rebuild compiler and runtime together, then E8b repeats the clean consumer. T1–T3 and T6–T8 include nested exceptions and zero warmed allocation through fragment dispatch.

## Implementation mapping

A8a (M15a), B8a (M15b.1), C8a (M15c.1), B8b (M15b.2), D8a (M15e), E8a (M15f.1), B8c (M15b.3), E8b (M15f.2). Follow the [slice order and ownership](../../milestones/m15.md#2-steps-per-slice). Record the applicable example, failure case and result under the existing test IDs.
