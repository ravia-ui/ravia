---
title: "Mobile Hosts (iOS & Android)"
description: "Run portable .ravia (Razor-based) views on bare net11.0-ios (CAMetalLayer) and net11.0-android (SurfaceView/Vulkan) hosts with safe-area tokens, pooled native TextInput overlays, IHaptics, and standalone Maui.Essentials."
---

Ravia UI targets **iOS (`net11.0-ios`)** and **Android (`net11.0-android`)** using bare OS hosts (**zero `Microsoft.Maui.Controls`** and zero `AppCompatActivity`), sharing the exact same `.ravia` (or `.razor`) components, Flexbox engine, and single-pass `wgpu` shaders as desktop.

## Portable `.ravia` / `.razor` with Safe-Area & Keyboard Tokens

Use compile-time safe-area tokens (`pt-safe`, `pr-safe`, `pb-safe`, `pl-safe`, `p-safe`, `px-safe`, `py-safe`, and `pb-keyboard`) to adapt additively to notches, Dynamic Island, home indicators, and animated software keyboards with **0 B GC allocation per frame**:

[!code-razor[MobileShowcaseExample.razor](../../../../snippets/Ravia.Learn.Snippets/MobileShowcaseExample.razor)]

[!code-csharp[MobileShowcaseExample.razor.cs](../../../../snippets/Ravia.Learn.Snippets/MobileShowcaseExample.razor.cs#MobileLifecycleAndHaptics)]

:::tip
Safe-area tokens compose **additively** with fixed padding (`p-4 pt-safe` resolves to `16f + safe.Top`). Use `pb-safe` for chrome home-indicator clearance and `pb-keyboard` (`max(Bottom, KeyboardBottom)`) on root containers that lift above the software keyboard—avoid repeating `pb-safe` on child bars inside a `pb-keyboard` root.
:::

## How Ravia Solves the 3 Mobile UX Pillars

1. **Single Pooled Native `<TextInput>` Overlay (`NativeTextInputOverlayCoordinator`):**
   - Unfocused `<TextInput>` controls render 100% on the GPU with **0 native views allocated**.
   - When a user taps an editable `<TextInput>`, mobile hosts position **one** lazily pooled native `UITextField` (iOS) or `EditText` (Android) directly over the clipped Flexbox `LayoutBox` while suppressing GPU text/caret painting inside that single focused box (zero double-text ghosting, full OS autocorrect, swipe-typing, CJK IME, autofill, and selection handles).
   - Scrolling an input off-screen or opening an occluding `<Popover>` automatically hides the floating native control.
2. **Platform-Matched Scroll Physics & Touch Disambiguation (`TouchScrollGestureRecognizer`):**
   - `ScrollPhysicsProfile.AppleRubberBand` (iOS/macOS) applies overscroll resistance and harmonic snap-back springs settling cleanly to `0.0%` idle CPU.
   - `ScrollPhysicsProfile.AndroidSplineFling` (Android) strictly clamps `[0, max]` during both finger drags and spline fling deceleration.
   - Touch sequences fire immediate press feedback and invoke `InteractionController.HandlePointerCancel` cleanly once movement crosses `8 pt` touch slop into scroll-drag mode.
3. **Background Memory Purge & On-Demand Screen Readers:**
   - Mobile hosts configure a **`24 MiB`** GPU image cache budget and wire `DidEnterBackground` / `OnStop` / `OnTrimMemory` into [`FrameLoopController.HandleLifecycleChanged`](/api/ravia-host/frameloopcontroller/) and `HandleMemoryPressure`, calling `TrimImageCache(aggressive: true)` and pausing animation ticks while backgrounded.
   - On Android, `AndroidVulkanSurfaceView` tears down `RaviaGpuSurface` and calls `FrameLoopController.SuspendSurface()` before `ANativeWindow_release` in `SurfaceDestroyed`, then rebinds via `ResumeSurface(...)` in `SurfaceCreated`.
   - VoiceOver (`IosAccessibilityProjection`) and TalkBack (`AndroidAccessibilityProvider`) materialize accessibility nodes strictly on demand.

## Standalone `Ravia.Bridge.MauiEssentials` (Zero `Maui.Controls`)

`src/Ravia.Bridge.MauiEssentials` sets `<UseMauiEssentials>true</UseMauiEssentials>` **without** referencing `Microsoft.Maui.Controls`. It implements `IClipboard`, `IFileDialog`, `ISecureStore`, `IShare`, native UIKit/Android `IHaptics` (for all 7 [`HapticFeedbackKind`](/api/ravia-bridge/hapticfeedbackkind/) values), and thin OS `INotifications` behind `MauiEssentialsBridge.CreateDefault`.

## Building Mobile Targets (`RaviaUi.slnx`)

All desktop, `net11.0-ios`, and `net11.0-android` projects live in the single unified solution `RaviaUi.slnx`. Cross-check Rust mobile targets anytime with:

```bash
make check-rust-mobile   # aarch64-apple-ios, aarch64-apple-ios-sim, aarch64-linux-android
```

With the `.NET 11` mobile workload (`dotnet workload install maui-mobile`) and platform SDKs installed, build the full solution or individual Release mobile heads with:

```bash
dotnet build RaviaUi.slnx
make build-mobile        # or: make build-ios / make build-android
```

## Next Steps

- [Tailwind Utility Reference (Safe-Area Tokens)](/styling/tailwind-tokens/)
- [Platform Bridge (`Ravia.Bridge` & `IHaptics`)](/fundamentals/platform-bridge/)
- [On-Demand Accessibility](/fundamentals/accessibility/)
