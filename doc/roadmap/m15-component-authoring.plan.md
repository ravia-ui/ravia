# M15 — Component-aware rendering and RaviaComponent

**Detailed designs** · [Authoring a component with FrameBuilder](design/m15/component-authoring.md) · [Razor lowering, nested ownership and fragment dispatch](design/m15/razor-and-fragments.md)

**Design baseline** · [Wave 8 execution and owners](milestones/m15.md) · [Independent critique](m15-component-authoring.review.md) · baseline `v0.1.0-alpha.5` (`e6a30bf`). This describes the target API. Implementation and measurements are pending.

## Decisions (locked)

A handwritten control and a generated component share one base class and one render method. The builder knows who authored the current elements. The host still decides which component runs. A developer supplies local keys to distinguish interactive or independently measured targets. The engine retains full generational IDs, resolved keys and event slots.

### Example usage

Target C# after the serial migration. A mounted button increments once on activation even if layout settles twice. The label is formatted directly into the arena.

```csharp
public sealed class Counter : RaviaComponent
{
    private int _count;

    public override void Render(scoped ref FrameBuilder b)
    {
        b.Button($"Count: {_count}");
    }

    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click)
            return;

        _count++;
        StateHasChanged();
    }
}
```

For two actions use `const uint Save = 1, Delete = 2;`, then emit `b.OpenRow(Style.Default);`, `b.Button("Save"u8, key: Save);`, `b.Button("Delete"u8, key: Delete);` and `b.CloseRow();` in order. Read `b.GetInteraction(Save).IsHovered` before emission. Switch on `e.StableKey` in this unscoped component. A repeated template instead binds the item through its existing keyed callback.

```razor
<Card>
    <Button OnClick="@Save">Save</Button>
</Card>
```

Card can surround this fragment with its own buttons. Activating Save must call the author once and leave Card's following button owned by Card. Existing Razor syntax stays unchanged.

### Closed decisions

| Decision | Choice | Status | Why |
|---|---|---|---|
| Ownership | Builder-local owner and scope, one RaviaComponent | Accepted | Nested renders and fragments can change author independently |
| Lifecycle | One abstract single-parameter Render after a single source and binary breaking migration during alpha | Accepted | Keep compile-time enforcement and avoid silent empty renders |
| Compatibility | Add helpers first, preserve raw APIs and explicit generated identities | Accepted | Old code stays buildable until coordinated cutover |
| Dispatch | One simple authoring route alongside explicit slots | Provisional | Verify reserved number against compiler and adapters in M15.0 |
| Drawing | Scoped canvas with one mutable command cursor | Provisional | Compile the ref-safety fixture before freezing the surface |
| Backend | Managed-only, existing arena, CPU/GPU and host contracts | Accepted | No ABI or renderer feature required |

**Out of scope.** No new base class, persistent widget tree, automatic order-based IDs, gesture engine, Razor syntax, Rust or native ABI change. Defer plotting, docking, property inspectors, scrubbing and additional complex controls. Slider and NumericField are regression pilots. Release numbering beyond alpha.5 is separate.

## Implementation contract

### 1. Owner and entry points · M15.0 and A8a

- Add internal readonly `RenderOwner(ComponentId Component, uint KeyScope)` as an ordinary value type in `FrameBuilderState`. Default means no owner. Expose read-only `FrameBuilder.OwnerId`. Store the entire generational ID. Never derive it from a node index, a slot alone, a thread static or a global. Keep `RaviaComponent.Id` as mounted instance identity.
- Use internal `FrameBuilder.RenderOwned(RaviaComponent component, ComponentId id)` to enter `(id, 0)`. Save only the previous pair in a local, call the render override on the same builder by ref and restore in a finally. Use the existing two-argument call until cutover. New scopes must be stack-only and lexical. Avoid copying the builder, allocating a stack, wrapping renders in delegates or tying component depth to container depth.
- In [ComponentHost.Memoization.cs](../../src/Ravia/Components/ComponentHost.Memoization.cs) wrap the actual root and child calls only. Keep host validation, lifecycle, service scopes, current rendering slot, dependency reads, dirty propagation, profiling and cache metadata unchanged. On cache hit copy the existing nodes with their resolved identities and leave the calling owner untouched. Keep owner state in the builder checkpoint restored by [ErrorBoundary](../../src/Ravia/Components/ErrorBoundary.cs).
- New owner-dependent calls outside an owned scope throw InvalidOperationException before writing a node. Existing raw OpenBox, OpenButton, BeginCanvas, explicit IDs, parameterless Fluent() and ownerless scenes keep their semantics. Direct component callers must enter through mounted host rendering or the owned adapter. Map direct calls before removing the old signature. Verify internal access for friend assemblies. Do not invent an ID for unmounted interactive controls.

### 2. Fragment and key rules · A8a, B8a

- In both [RenderFragment.Invoke overloads](../../src/Ravia/Components/RenderFragment.cs) keep the existing empty handle guard, static thunk and generic in-context argument. Compute effectiveScope exactly as today. For nonzero itemKey mix captured scope and itemKey via RaviaKeys.Combine. Enter (captured ownerId, effectiveScope) around just the thunk and restore the previous pair in finally. Forwarded fragments retain the original author. A nested component starts at scope zero. Fallback fragments enter their own captured scope after rollback.
- Example trace: P/0 → Card/0 → P/S101 → Child/0 → P/S101 → Card/0 → P/0. Resolve the same local key under S102 independently. Supply stable item keys on repeated invocation and unique call-site scopes for distinct handwritten fragments. Reordering must preserve the identity of the item.
- One resolver for emission and queries: default local key 1, reject explicit zero. Return local unchanged at scope zero, otherwise RaviaKeys.Combine(scope, local). This is a deterministic hash, not a uniqueness proof. All independently interactive siblings within the same owner/scope need distinct keys, including unkeyed defaults. Detect duplicate effective targets in debug/test using emitted interactive nodes without a per-frame collection. Include every measured Canvas even in None mode. Two differently sized passive canvases need different keys. Ignore passive text children. Preserve existing explicit-key paths.
- Keep generated __scopeKey, @key, loop mixing, child lookup keys, layout waiters and forceRender for fragments. Generated low-level calls already use effective keys. Never mix them again. Handwritten fragment hosts must force child render when content can change without parameter changes. Validate interaction-only invalidation and reordering through cache hits and misses.

### 3. Interaction and dispatch · C8a, B8a

- Public readonly value type InteractionState with bool IsHovered, IsPressed, IsFocused and ShowFocusRing. Expose `GetInteraction(uint key = 1)` on FrameBuilder. Reuse snapshot queries and focus-ring policy. Keep the existing Interaction property. Return default under interaction suppression. A pre-emission snapshot cannot infer disabled state. Disabled controls use `Disabled ? default : b.GetInteraction(key)` and omit interaction flags and slots when emitting through the raw API. Render only reads state. Click, drag, cancellation and commit run in dispatch.
- Add `protected virtual void OnEvent(in UiEvent e)` with empty default. Keep DispatchEvent(int slotId, in UiEvent e) for the existing runtime. Reserve ushort.MaxValue for simple events in newly compiled code, zero remains NoEventSlot. Audit all existing slot users before freezing, including generated bind/ref, drag/drop, contexts, keyed lambdas and platform transport. Cap generator allocations at 65534 with RAV003 on overflow (update the limit text and test both boundaries). Generate a reserved switch case forwarding to base.DispatchEvent before other cases. Existing advanced overrides using simple helpers must forward that slot to base and preserve all other explicit handlers. Test mixed generated and simple handlers on the same component. Rebuild compiler and runtime together.
- Base dispatch invokes OnEvent once only for this reserved route. Use existing host generational validation, input capture, keyboard and accessibility activation. UiEvent.StableKey stays the effective key. Never reverse a mixed key. Use existing static keyed handlers for templated payloads. Do not create a new event table.
- Add `Button(ReadOnlySpan<byte> label, uint key = 1)` and corresponding arena interpolated-string-handler overload, returning the button node index for existing metadata helpers. Use OpenButton with existing defaults and reserved slot, emit passive text and balance CloseButton even under truncation. Preserve default focus ring, accessibility role and accessible name. No string overload that captures interpolated text. Keep raw primitives for custom styling.

### 4. Scoped drawing and pilots · A8b, C8b

- Add `Canvas(in Style style, InteractionMode mode = InteractionMode.None, uint key = 1)` returning a stack-only CanvasScope. Modes None, Click and Drag. None has no input slot. Click uses existing button hit flags. Drag uses capture, move, hover, focus and key input as in Slider. Keep existing gesture arbitration, cancellation, pointer coordinates and keyboard dispatch. Supply accessible role/value/label and keyboard equivalent in the control.
- Preserve BeginCanvas settled dimensions, node index, overlay ordering and clipping. Expose Width, Height, NodeIndex, State. For a mutable drawing context use an explicit local and finally, e.g. `var c = b.Canvas(style, InteractionMode.Drag); try { c.DrawCircle(c.Width / 2, c.Height / 2, 8, fill); } finally { c.Dispose(); }`. The scope owns a private mutable CanvasDrawContext field. Never mutate a defensive copy through a readonly using variable or a by-value property. Hold a ref to FrameBuilderState as existing container scopes do. Commit the mutated cursor exactly once then close, guard failed opens and repeated disposal. Keep explicit Begin/Commit/End for overlay children. Verify C# escape analysis in M15.0 before rollout.
- **Review disposition (guarded drawing).** BeginCanvas snapshots the arena's UTF-8, command, point and gradient cursors. Give each scoped open an exclusive builder-side token with generation and sequence. Reject nested opens, competing writes (including interpolated handler construction), or owner changes before mutation. Verify every mutating path, including fluent aliases. Release in finally even on throw. On NoneIndex skip commit and still balance EndCanvas exactly once to drain skipped depth. Test a following sibling. A copied or stale handle must never commit a second time or draw into a later scope. Track a mutation revision both in the builder and in the handle. Advance both on each guarded operation. Reject a divergent copy before it can draw or commit. A token alone cannot protect an exposed copy of the cursor. In the sync prototype keep the cursor private and expose guarded drawing methods on the scope, forwarding to one live cursor. If copy safety cannot be proven, retain explicit Begin/Commit/End and record a reviewed plan delta before adding public sugar.
- Port Slider and NumericField incrementally. Retain measurement keys, test IDs, IME, focus, touch targets, accessibility, disabled/read-only behavior, change versus commit semantics and existing specialized handlers where needed. Verify behavioral equivalence and record remaining explicit IDs.

- **Public drawing capacity (T5, T7).** M15.0 must compile a consumer outside the core assembly using the proposed scope contract. A8b proves it against the implementation. Expose a read-only remaining budget for commands, points, gradient entries and UTF-8 bytes after earlier siblings and pending writes, plus a visible truncation result. Use value types and existing cursor limits. Keep pointers and mutable cursors private. A failed open reports failure independently of a successful empty drawing. Test exact fit and one unit short per resource. A rejected batch must leave room for a smaller fallback. If any resource cannot be checked, resolve the contract before freezing it for M18.

### 5. Compiler and adapters · B8a, B8b, D8a, serial cutover

- Preserve generated low-level identity parameters during Wave 8. B checks ordinary and generic child emission, fragment thunks, source mappings, bindings, scoped styles, Hot Reload and event exhaustion. Keep static style methods, cached static delegates and generated DispatchEvent switches. No new Razor grammar.
- Wrap scratch-builder fallback renders in RaviaWebHost and WebTreeBuilder.Components. Keep separate RenderWeb and web fragment contracts intact. Test native fragment translation and nested fallback ranges. D verifies Camera.Web ReconcileFragment already establishes the captured owner. At cutover call rec.View.Render(ref fb) there without adding friend access. D checks and multi-window, mobile, headless and offscreen entry points. Never assume every Render method is a component.
- One integrator after parallel merges changes IRaviaComponent and RaviaComponent to `void Render(scoped ref FrameBuilder b)` (public abstract on the class), owned calls and all matching handwritten overrides, compiler emission, templates, fixtures, benchmarks, samples and snippets atomically. Generated method bodies can begin with `var selfId = b.OwnerId;` where referenced. Preserve explicit fragment thunk parameters. Search for direct calls, custom implementations, emitted strings and stale API snapshots before and after. Keep separate scene, viewport and web contracts. Rebuild all consumers and document mandatory recompilation and Debug restart across the signature change. No compatibility shim or binary compatibility claim.

### M16 compatibility requirements · M15.0 through E8b

[Global styling](m16-global-styling.plan.md) starts after M15 and the [verified M9.1 platform base](milestones/m9.md#3-order-and-next-step) with the [M9c reassessment](milestones/m9.md#m9c-reassessment) recorded. Preserve the following seams within the existing work. No stylesheet parser, runtime style provider, extra node fields or inactive rendering work in M15.

| Owner | Compatibility contract | Evidence before release |
|---|---|---|
| M15.0 and B8a | Keep mounted instance ID, element key, dispatch slot and stable component **type** distinct. Preserve qualified type and assembly identity in generated metadata. A future target must also work for built-in Button and untyped-looking helpers. | Compile two same-named controls from different assemblies. Re-mount one and verify type identity is unchanged while the old instance stops receiving events. |
| A8a and B8b | Author identity and placement are independent. Changing a fragment owner must not reset the receiving visual or cascading context. Preserve error recovery and Web scratch behavior. | Parent content rendered under a child's distinct cascading marker reads the child marker and dispatches to the parent. Verify sibling restoration after an exception. |
| A8a and B8c | Preserve an extension point for a future style version and scope fingerprint in subtree cache validity, including descendant reads. No new epoch until M16. | Exercise existing theme, breakpoint and cascading changes across cache hits and misses. Record where a provider change would invalidate a cached child. |
| C8a and C8b | Keep structural constraints, visual defaults and per-field Class/Style patches distinct. Do not flatten explicit zero or transparent values into unspecified fields. Keep one shared primitive path for style injection. | Verify p-4 plus px-5, border-0 and transparent reset via existing masks, retaining focus and touch bounds. Compare raw, helper and generated controls. |
| A8b and E8b | Leave public drawing metadata and custom controls usable from external assemblies. No privileged internal access required by future packages. | Build a standalone control against the packed runtime. Record tests and limitations in the M15 handoff. |

## File tree and reuse map

Paths are relative to the repository. Globs denote the audited matching consumers, never permission to edit unrelated files. D = none.

| Change | Paths | Reuse |
|---|---|---|
| A | src/Ravia/Arena/FrameBuilder{,State}.Ownership.cs, FrameBuilder.Interaction.cs, FrameBuilder.CanvasScope.cs | FrameBuilderState, FrameBuilderFluent, InteractionSuppressionScope and CanvasDrawContext |
| M | src/Ravia/Components/{ComponentHost.Memoization,RenderFragment,RaviaComponent}.cs | Mounted entry points, existing keyed dispatch, checkpoint and RaviaKeys |
| M | src/Ravia.Compiler/Emission/RazorCodeEmitter*.cs, src/Ravia.Web/{RaviaWebHost,Rendering/WebTreeBuilder.Components}.cs | Fragment scopes, slot allocation, scratch translation |
| M | src/Ravia.Camera.Web/WebCameraAdapterRegistry.cs, src/Ravia.Controls/Inputs/{Slider,NumericField}.cs | Existing adapters and controls |
| A | tests/{Ravia.Tests,Ravia.Compiler.Tests,Ravia.Web.Tests}/Lane?M15*Tests.cs | FrameBuilderFluentTests, SubtreeMemoizationTests, FragmentsAndVideoControlTests, ZeroGcAllocationGateTests |
| M | src/**, tests/**, samples/**, tools/**, learn/** matching contract uses at serial cutover | Existing overrides, template strings, benchmarks and fixtures |
| A | learn/snippets/Ravia.Learn.Snippets/M15Components.cs, doc/benchmarks/m15.md | Compile-checked examples and baseline results |

Additional integration files under the serial owner: **A** samples/Ravia.Samples.M15/{Program.cs,Ravia.Samples.M15.csproj,Lane*/}, **M** RaviaUi.slnx and existing sample registration. Lane A owns the Canvas guard changes in **M** src/Ravia/Arena/FrameBuilderState*.cs and the handler write guards during 8B only. Sync owns shared state and event declarations during M15.0. C owns **A** src/Ravia/Arena/FrameBuilder.Interaction.cs. See the [milestone](milestones/m15.md) for all merge barriers.

## Must-fail matrix

| ID | Block merge if | Owner |
|---|---|---|
| T1 | Nested/sibling owners, independent builders, exceptions, fallback, unmount/remount or ownerless calls leak identity | A |
| T2 | Forwarded or generic repeated fragments misroute focus/click, mix keys twice, lose state on reorder or reuse stale cached visuals | A+B |
| T3 | Generated, keyed, context and simple callbacks overlap, exhaust silently, double-fire on settle or break Debug Hot Reload | B+C |
| T4 | Default/duplicate keys, suppression, capture cancel, keyboard, accessibility, IME or pilot commit semantics regress | C |
| T5 | Differently sized passive canvases alias, copied scopes double commit, interleaved writes corrupt cursors, Canvas writes lost, truncated opens unbalanced or geometry differs across HiDPI GPU, CPU and supported Web paths | A+B |
| T6 | Web translation, offscreen, multiple windows, camera adapter or mobile hosts lose ownership | B+D |
| T7 | Any warmed render, fragment, interpolation, input, Canvas or cache path allocates managed bytes | A+C |
| T8 | Clean consumer build, compiler snapshots, sample, docs, AOT or migration checks fail | E+integrator |

**Nonblocking follow-ups**: broader pilot adoption and additional fluent conveniences.

## Edge cases and architecture risks

| Risk | Required check |
|---|---|
| Hidden boxing or delegate allocation | Warm separately, assert GC.GetAllocatedBytesForCurrentThread delta exactly zero over repeated frames and dispatch. No shorthand unions, heap closures, LINQ or formatted strings |
| Trim, AOT, Hot Reload | Static dispatch, XML docs on public members, no reflection or suppressions. Verify Debug edits and Release publish |
| FFI, scaling and memory | Preserve ElementNode/Style layout, native status handling, GPU passes, global snapping, theme uniforms, bounded caches and thin hosts |
| Timing | Compare same-device alpha.5 baseline with merged build for deep nesting, 1,000 fragment calls, 10,000 queries and memoized frames. Report frame time, RSS, startup and idle wakeups against 120 Hz, ~35–45 MB, <100 ms and idle 0% goals |

## Consistency pass

The review findings are incorporated in §§2–5 and T4–T6. The chosen design keeps the low-level renderer, native layout, defaults and Razor output semantics. M15.0 must demonstrate the provisional slot and scope choices in compiling fixtures before parallel rollout. The M16 compatibility probes extend T1–T4 and T8. A failed proof requires a plan delta and updated lane contracts. The umbrella design does not certify per-slice readiness.

## Phased steps and success criteria

E8a records the diagnostics, driver identity and allocation baselines in 8C. After B8c migrates Render, E8b repeats the external control and sample checks against the packed runtime.

Follow [M15 steps and merge barriers](milestones/m15.md). Each product slice runs implementation-readiness-check, implement-review-fix and its targeted tests. Reserve full gates for serial integration. Keep non-test sources ≤1,000 lines. Complete fresh-context-review-loop to clear, make ci (format, lint, ≥90% lines), make aot-check, make docs and Web parity checks. Record exact outcomes and outstanding hardware checks before marking completion. Run make clean-temp after heavy gates.
