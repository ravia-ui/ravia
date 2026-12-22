---
title: "Animations & Transitions"
description: "Drive 120 Hz springs, cubic-Bézier tweens, GPU transforms/opacity, and declarative Tailwind transitions with 0 B GC, 0 Flexbox relayouts, and 0% idle CPU."
---

Ravia UI combines a flat, zero-GC [`AnimationPool`](/api/ravia/animationpool/) with a post-layout GPU [`VisualEffect`](/api/ravia/visualeffect/) side-table inside `FrameArena`. Animating opacity, translation, scale, rotation, colors, shadows, or border radius runs at **120 Hz** with **0 bytes of GC allocation**, **0 `taffy` Flexbox relayouts**, and automatic **0% idle CPU** sleep when settled or backgrounded.

## Declarative Tailwind Transitions & Presets

Add `transition*`, `duration-*`, `ease-*`, `opacity-*`, `scale-*`, `translate-*`, `origin-*`, and `animate-*` tokens directly in `.ravia` `Class` attributes:

[!code-razor[MotionExample.ravia](../../../../snippets/Ravia.Learn.Snippets/MotionExample.ravia)]

[!code-csharp[MotionExample.ravia.cs](../../../../snippets/Ravia.Learn.Snippets/MotionExample.ravia.cs)]

### Transition Directives & Presets

| Utility | Effect |
|---|---|
| `transition` | Transitions colors, opacity, shadow, and transform (`TransitionProperty.Default`). |
| `transition-all` | Transitions colors, opacity, shadow, transform, and border radius (`TransitionProperty.All`; excludes `BorderWidth` to keep layout 0-relayout). |
| `transition-colors` / `transition-opacity` / `transition-shadow` / `transition-transform` / `transition-none` | Scoped zero-relayout transition groups. |
| `transition-layout` | Automatic same-frame 0-flicker FLIP layout/position gliding (`TransitionProperty.Layout`; opt-in, excluded from `transition-all`, spring default). |
| `duration-0` … `duration-1000`, `duration-[250ms]` | Transition duration (`150ms` default). |
| `ease-linear`, `ease-in`, `ease-out`, `ease-in-out`, `ease-spring` | Cubic-Bézier [`EasingCurve`](/api/ravia/easingcurve/) or damped spring (`ease-spring`). |
| `opacity-0` … `opacity-100`, `opacity-[0.35]` | Hierarchical single-pass GPU opacity (culls `<= 0.001` subtrees & overlays; blends `<NativeHost>` underlays via premultiplied hole-punch scaling). |
| `scale-*`, `scale-x-*`, `scale-y-*`, `scale-[1.03]` | Post-layout GPU scale around `origin-*` (glyphs remain crisp and unscaled in the atlas). |
| `translate-x-*`, `translate-y-*`, `-translate-x-*`, `-translate-y-*` | Post-layout GPU offset (supports spacing scale, `[12px]`, `[-12px]`, and `-translate-x-[12px]`). |
| `origin-center`, `origin-top`, `origin-top-left`, … | Normalized transform pivot in `[0, 1]`. |
| `animate-spin`, `animate-pulse`, `animate-bounce`, `animate-ping`, `animate-none` | Built-in looping GPU presets (auto-pruned when `@if`-hidden and auto-paused in `Background`). |

:::note
Place motion directives (`transition*`, `duration-*`, `ease-*`, `animate-*`) in base `Class` or conditional ternaries (`@(_loading ? "animate-spin" : "animate-none")`). Prefixing them with `hover:`/`sm:` emits `RAV012`, and placing them on a custom component emits `RAV029`. Visual-effect tokens (`opacity-*`, `scale-*`, `translate-*`, `origin-*`) work everywhere—including `hover:`/`active:`/`sm:` and custom component `Class` via [`StyleOverride`](/api/ravia/styleoverride/).
:::

## Imperative Zero-GC Motion API

For gesture velocity handoffs, custom curves, or programmatic loops, use `FrameBuilder` / `AnimationPool` directly:

- **Springs:** `UseSpring`, `KickSpring` (velocity handoff from pointer/touch gestures), `SetSpringVelocity`, `SetSpringValue`.
- **Cubic-Bézier Tweens:** `UseTween(ownerId, key, target, durationSeconds, in curve)` with [`EasingCurve`](/api/ravia/easingcurve/) (`Linear`, `Ease`, `EaseIn`, `EaseOut`, `EaseInOut`, or custom control points).
- **Loops:** `UseLoop` / `UseLoopPhase` (`LoopMode.Repeat` or `LoopMode.PingPong`), automatically pruned when unvisited and paused when backgrounded.
- **Theme-Safe Color Interpolation:** `UseColorTransition` interpolates perceptual sRGB RGBA while moving and restores the exact [`ThemeColorId`](/api/ravia/themecolorid/) upon settling so `O(1)` Light/Dark theme swaps keep working with zero relayout.

### Spring Example

[!code-csharp[FluentCard.cs](../../../../snippets/Ravia.Learn.Snippets/FluentCard.cs#SpringAndFluent)]

### Built-In `SpringConfig` Presets

| Preset | Character | Common use |
|---|---|---|
| `SpringConfig.Default` | Balanced critically-damped feel | Panels, cards, progress indicators |
| `SpringConfig.Snappy` | High stiffness, crisp response | Toggle switches, buttons, hover expand |
| `SpringConfig.Gentle` | Soft deceleration | Drawers, hero transitions, large cards |
| `new SpringConfig(stiffness, damping, mass, restDelta)` | Custom physics | Domain-specific motion |

## Zero-Relayout & Idle CPU Guarantees

1. **Zero `taffy` relayouts:** `ravia_native`'s canonical layout cache skips `TaffyTree` completely whenever only `VisualEffect`, colors, shadows, or border radii change.
2. **Lazy transition slots:** Resting elements with `transition-*` occupy **0** active animation slots; child slots allocate only when a target changes and free immediately on settle.
3. **Keyspace isolation:** Imperative keys (`UseSpring(ref b, key: 1u, ...)`) live in a separate scope from compiler-generated transitions and preset loops, so they never collide.
4. **Auto-prune & background pause:** Hiding an `animate-spin` node with `@if`, unmounting its owner, or entering `AppLifecycleState.Background` pauses/reclaims active motion immediately, returning the host to **0% idle CPU**.

## Single-Pass SDF Tap Ripple & `<AnimatedPresence>`

- **Tap Ripple (`ripple`, `ripple-accent`, `ripple-none`):** Add `ripple` or `ripple-accent` to `<Button>`, `<Box>`, `<Row>`, `<Col>`, or `<Icon>` to trigger a single-pass GPU SDF ripple clipped to the element's rounded corners (`0` Flexbox relayouts, `0 B` steady-state GC, automatic pointer-up & resign-key release, and `Enter`/`Space` centered activation).
- **Exit / Unmount Lifecycle (`<AnimatedPresence>`):** Wrap conditionally visible subtrees in `<AnimatedPresence Visible="@_open" Enter="@PresenceTransition.SlideUpFade" Exit="@PresenceTransition.Fade" OnExitComplete="HandleClosed">` to keep exiting children mounted while animating out, automatically suppress pointer/focus interaction across direct and memoized children during exit, support gesture-driven `ManualProgress` + spring handoff (`ManualVelocity`), and fire `OnExitComplete` strictly after unmounted children are pruned.

[!code-razor[M4b1PrimitivesExample.ravia](../../../../snippets/Ravia.Learn.Snippets/M4b1PrimitivesExample.ravia)]

## Automatic FLIP Layout Motion (`transition-layout`)

Add `transition-layout` to any keyed primitive (`<Box>`, `<Row>`, `<Col>`, `<Draggable>`, etc.) to automatically glide moved items into their new `taffy` `LayoutBox` positions using post-layout GPU `TranslateX`/`TranslateY` with **0-frame flicker**, **0 extra `taffy` relayouts**, and **0 B steady-state GC**:

```razor
<Box Class="grid grid-cols-2 md:grid-cols-4 gap-3">
    @foreach (TaskCard item in _items)
    {
        <Draggable @key="item.Id" Payload="@item.Id"
                   Class="transition-layout transition-colors ease-spring p-3 rounded-lg bg-surface-elevated">
            <Text Class="text-sm font-semibold text-primary">@item.Title</Text>
        </Draggable>
    }
</Box>
```

- **Spring default & curve precedence:** `transition-layout` defaults to `SpringConfig.Default` for interruptible mid-flight retargeting. Adding explicit `duration-*` or `ease-linear`/`ease-in`/`ease-out`/`ease-in-out` switches FLIP to that timed cubic-Bézier curve; adding `ease-spring` explicitly selects spring physics even when paired with `duration-*` for sibling `transition-colors`.
- **Scroll-offset immune & nesting-safe:** `FlipLayoutTable` tracks positions in scroll-content space relative to the nearest FLIP-enabled ancestor, resets across `OverlayPortal`, skips suppressed drag-ghost overlays, rebases memoized clean children, and restores exact `BaseVisualEffect` + hairline snapping upon settle (`0.0%` idle CPU).
- **Loop `@key` lint (`RAV037`):** Using `transition-layout` inside an unkeyed `@foreach`/`@for` loop without `@key` on the element or an enclosing ancestor emits compiler warning **`RAV037`**.

## Next Steps

- [Tailwind utility reference](/styling/tailwind-tokens/)
- [Theming & O(1) swaps](/styling/theming/)
- [Programmatic FrameBuilder & Fluent API](/components/fluent-builder/)
