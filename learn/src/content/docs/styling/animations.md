---
title: "Spring Animations (UseSpring)"
description: "Animate layout dimensions, colors, and transitions at 120 Hz with zero-GC physics springs that automatically sleep at 0% idle CPU when settled."
---

[`RaviaComponent.UseSpring`](/api/ravia/raviacomponent/#usespring-scoped-ref-framebuilder-uint-float-in-springconfig-out-bool) provides damped harmonic spring physics backed by [`AnimationPool`](/api/ravia/animationpool/) with **0 bytes of GC allocation** and automatic **0% idle CPU sleep** once every spring converges.

## Example

[!code-csharp[FluentCard.cs](../../../../snippets/Ravia.Learn.Snippets/FluentCard.cs#SpringAndFluent)]

## Built-In `SpringConfig` Presets

| Preset | Character | Common use |
|---|---|---|
| `SpringConfig.Default` | Balanced critically-damped feel | Panels, cards, progress indicators |
| `SpringConfig.Snappy` | High stiffness, crisp response | Toggle switches, buttons, hover expand |
| `SpringConfig.Gentle` | Soft deceleration | Drawers, hero transitions, large cards |
| `new SpringConfig(stiffness, damping, mass, restDelta)` | Custom physics | Domain-specific motion |

## Lifecycle & CPU Behavior

1. Each spring is keyed by `(ComponentId, uint key)` inside `ComponentHost`'s flat `AnimationPool`.
2. While any spring is still moving (`HasActiveAnimations == true`), `FrameLoopController` steps physics on the display refresh cadence and marks only the owning component dirty.
3. The instant velocity and displacement drop below `RestDelta`, the spring snaps to `target` and marks itself settled. Once all springs settle, the host returns to **0% idle CPU**.
4. When a component unmounts, all of its springs are reclaimed automatically.

## Next Steps

- [Programmatic FrameBuilder & Fluent API](/components/fluent-builder/)
- [Startup, WindowOptions & hosting](/fundamentals/startup-and-hosting/)
