---
title: "Visual Effects, OS Accessibility, Foldables & Hero Transitions"
description: "Cascaded AccessibilityPreferences and live SystemColorScheme, Dual-Kawase BackdropFilter frosted glass, foreground blur-*, 4-layer cutout shadows, foldable SplitView, and cross-route HeroKey flights."
---

Ravia UI ships native GPU visual polish and OS-synchronized accessibility preferences with **zero steady-state GC allocations**, **0% idle CPU**, and a **zero-cost single-pass fast path** whenever no blur nodes are present in a frame.

## Cascaded `AccessibilityPreferences` & `ThemeFollowMode.System`

Every `ComponentHost` automatically cascades an immutable [`AccessibilityPreferences`](/api/ravia/accessibilitypreferences/) struct at the root of the component tree:

- `PrefersReducedMotion` — Snaps decorative springs/tweens, FLIP transitions, and programmatic `<NavHost>` Push/Pop + `HeroKey` flights instantaneously, while preserving 1:1 finger-tracked interactive swipe gestures and non-decorative loading indicators (`<Spinner>`).
- `PrefersReducedTransparency`, `PrefersHighContrast`, `InvertColors` — Combined into `ShouldDegradeGlass`, which automatically skips GPU `BackdropFilter` passes and paints an `O(1)` theme-palette-preserving solid fallback fill.
- `SystemColorScheme` (`Light` / `Dark`) & `OsTextScale` — Synced natively from macOS (`NSWorkspace` / `NSApplication.effectiveAppearance`), iOS (`UIAccessibility` / `UIFontMetrics` / `UITraitUserInterfaceStyle`), and Android (`UiMode.NightMask`, `FontScale`, `AnimatorDurationScale`, API 31+ `disable_window_blurs`).

Opt into automatic OS Light/Dark palette switching with [`RaviaAppBuilder.UseTheme(followMode: ThemeFollowMode.System)`](/api/ravia/raviaappbuilder/). When no component reads `AccessibilityPreferences`, OS appearance flips take the `O(1)` GPU uniform-buffer `CachedThemeRedraw` path with **0 relayouts**. Manual theme toggles (such as `KeyCode.T`) override until the next OS appearance change.

## Dual-Kawase `BackdropFilter` & Foreground `blur-*`

Use compile-time validated Tailwind utility tokens on any Ravia primitive:

- **Backdrop frosted glass:** `backdrop-blur-none`, `backdrop-blur-xs` (`4px`) through `backdrop-blur-3xl` (`64px`), arbitrary `backdrop-blur-[24px]`, and Rec. 709 saturation `backdrop-saturate-0` (grayscale), `50`, `100`, `125`, `150`, `200`, or `backdrop-saturate-[1.5]` / `backdrop-saturate-[175%]`.
- **Foreground subtree blur:** `blur-none`, `blur-xs` (`4px`) through `blur-3xl` (`64px`), and arbitrary `blur-[14px]` for ambient glow orbs and out-of-focus cards.
- **Lazy GPU scratch pool & budget:** Blur scratch textures (`scene_tex`, 4-level half-res Kawase pyramid, and viewport-aligned half-res `fg_tex`) are allocated strictly on demand, capped at `16` active blur passes per frame (flattening nested blurs deterministically), auto-released after `60` blur-free frames, and purged immediately on resize or aggressive cache trims.

> **Important `<NativeHost>` Underlay Caveat:** `BackdropFilter` samples Ravia's GPU `scene_tex` backing buffer. Because `<NativeHost>` embeds OS-composited native subviews (`WKWebView`, platform map/video surfaces) outside Ravia's swapchain pass, a `BackdropFilter` node positioned over a `<NativeHost>` hole-punch will blur Ravia's own rendered UI layers rather than live OS subview pixels underneath.

## 4-Layer Cutout Shadows & Independent `ring-*`

- **Analytic interior cutout:** All outer shadows (`KIND_SHADOW`) analytically mask out the host node's interior rounded rectangle, preventing shadow overdraw from muddying translucent frosted-glass surfaces.
- **Up to 4 stacked outer shadows:** Use `StyleOverride.WithShadows(...)` or `StyleOverride.AddShadow(...)` for multi-layer elevation stacks (1 inline `Style` shadow + up to 3 `ExtraShadow` entries).
- **Non-clobbering `shadow-*` + `ring-*`:** Tailwind `ring-*` tokens (`ring-1`, `ring-2`, `ring-4`, `ring-0`, `ring-accent`, `focus:ring-2`, etc.) occupy a dedicated `ExtraShadow` slot independent of `shadow-*` across base, responsive, and interactive state variants (`Class="shadow-lg ring-2 ring-accent hover:shadow-none focus:ring-4"`).

## Cross-Route `HeroKey` Shared-Element Transitions

Tag matching elements on outgoing and incoming `<NavHost>` routes with `HeroKey="card-42"` (constant-folded at compile time via FNV-1a to a zero-GC `HeroKey` literal) or wrap subtrees in `<Hero Key="...">`. During Push, Pop, and interactive Cupertino swipe-back transitions, Ravia hoists the destination Hero into a GPU-only Pass-2 overlay (`NodeEffectFlags.HeroOverlay`) and interpolates its transform/scale between settled layout boxes with **zero extra Flexbox relayouts** and **zero sibling collapse**.

## Foldable `DisplayFeatureRect` & `<SplitView>`

Android Jetpack WindowManager / host hooks publish physical `Fold` and `Hinge` rectangles (`DisplayFeatureRect`) into cascaded `ViewportInfo.DisplayFeature`. `<SplitView AvoidDisplayFold="true">` (enabled by default) automatically detects vertical book-mode hinges, promotes to two-pane mode, aligns the Master pane to the hinge's left edge, reserves the exact hinge width as a non-occluded gap, and places the Detail pane cleanly to the right—even when nested at a non-zero horizontal offset.

## Compile-Checked C# Examples

[!code-csharp[M6c1aSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/M6c1aSnippets.cs)]

## Next Steps

- [On-Demand Accessibility (VoiceOver)](/fundamentals/accessibility/)
- [Theming & O(1) Swaps](/styling/theming/)
- [Animations & Transitions](/styling/animations/)
- [Navigation, Shells & Adaptive Overlays](/components/controls/navigation-and-overlays/)
