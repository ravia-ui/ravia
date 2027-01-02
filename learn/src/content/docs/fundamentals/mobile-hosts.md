---
title: "Mobile Hosts (iOS & Android)"
description: "Run portable .ravia (Razor-based) views on bare net11.0-ios (CAMetalLayer) and net11.0-android (SurfaceView/Vulkan) hosts with safe-area tokens, pooled native TextInput overlays, IHaptics, and standalone Maui.Essentials."
---

Ravia UI targets **iOS (`net11.0-ios`)** and **Android (`net11.0-android`)** using bare OS hosts (**zero `Microsoft.Maui.Controls`** and zero `AppCompatActivity`), sharing the exact same `.ravia` (or `.razor`) components, Flexbox engine, and single-pass `wgpu` shaders as desktop.

## When the display stops updating

If the GPU times out while acquiring a surface texture, Ravia skips that frame and hides native views. It cancels unfinished text composition and suspends interaction until a full redraw succeeds. The host can make one automatic attempt on a later display callback if less than 1,250 ms has elapsed since the original frame began. A driver call already in progress can take longer.

If recovery stalls, tap the view, press a hardware key, or activate **Retry display** with a screen reader. Ravia consumes that interaction through release. Use a new interaction after the display returns. After a failed manual attempt, further requests within one second share a single delayed attempt. Returning to the foreground or replacing the surface also allows a fresh redraw.

This behavior applies to standalone and embedded Android, iOS, and macOS hosts. Deploy matching native and managed libraries. Older native libraries cannot report `RaviaStatus.SurfaceTimeout` (17). Low-level surface calls still throw `RaviaNativeException` on timeout. A host observing `FrameStepKind.SurfaceTimeout` should count no presentation.

## Portable `.ravia` / `.razor` with Safe-Area & Keyboard Tokens

Use compile-time safe-area tokens (`pt-safe`, `pr-safe`, `pb-safe`, `pl-safe`, `p-safe`, `px-safe`, `py-safe`, and `pb-keyboard`) to adapt additively to notches, Dynamic Island, home indicators, and animated software keyboards with **0 B GC allocation per frame**:

[!code-razor[MobileShowcaseExample.razor](../../../../snippets/Ravia.Learn.Snippets/MobileShowcaseExample.razor)]

[!code-csharp[MobileShowcaseExample.razor.cs](../../../../snippets/Ravia.Learn.Snippets/MobileShowcaseExample.razor.cs#MobileLifecycleAndHaptics)]

:::tip
Safe-area tokens compose **additively** with fixed padding (`p-4 pt-safe` resolves to `16f + safe.Top`). Use `pb-safe` for chrome home-indicator clearance and `pb-keyboard` (`max(Bottom, KeyboardBottom)`) on root containers that lift above the software keyboard—avoid repeating `pb-safe` on child bars inside a `pb-keyboard` root.
:::

## How Ravia Solves the 3 Mobile UX Pillars

1. **Pooled Native `<TextInput>`, Multiline `<TextArea>`, and `<RichTextEditor>` IME (`NativeTextInputOverlayCoordinator`):**
   - Unfocused `<TextInput>`, `<TextArea>`, and `<RichTextEditor>` controls render 100% on the GPU with **0 native views allocated**.
   - Single-line `<TextInput>` (and all `IsPassword` fields) activate one lazily pooled `UITextField` (iOS) or single-line `EditText` (Android), while multi-line `<TextArea>` switches cleanly to a zero-inset pooled `UITextView` (iOS) or multiline `EditText` (`GravityFlags.Top | GravityFlags.Start`, newline `Enter`, `ImeFlags.NoExtractUi` on Android).
   - `<RichTextEditor>` implements [`IMobileTextInputTarget`](/api/ravia-bridge/imobiletextinputtarget/), attaching a transparent touch-pass-through IME proxy over the active block so tapping any block on iOS or Android raises the software keyboard, streams typed/dictated/CJK IME text, `Return` block splits, and `Backspace` block merges into `RichDocument`, keeps 120 Hz GPU WYSIWYG formatting spans live, and automatically scrolls the active caret above `SafeAreaInsets.KeyboardBottom`.
   - Scrolling an input off-screen or opening an occluding `<Popover>` automatically hides the floating native control.
2. **Platform-Matched Scroll Physics & Touch Disambiguation (`TouchScrollGestureRecognizer`):**
   - `ScrollPhysicsProfile.AppleRubberBand` (iOS/macOS) applies overscroll resistance and harmonic snap-back springs settling cleanly to `0.0%` idle CPU.
   - `ScrollPhysicsProfile.AndroidSplineFling` (Android) strictly clamps `[0, max]` during both finger drags and spline fling deceleration.
   - Touch sequences fire immediate press feedback and invoke `InteractionController.HandlePointerCancel` cleanly once movement crosses `8 pt` touch slop into scroll-drag mode, cancelling tentative focus on unfocused inputs and editors so scrolling never pops up the keyboard.
3. **Background Memory Purge & On-Demand Screen Readers:**
   - Mobile hosts configure a **`24 MiB`** GPU image cache budget and wire `DidEnterBackground` / `OnStop` / `OnTrimMemory` into [`FrameLoopController.HandleLifecycleChanged`](/api/ravia-host/frameloopcontroller/) and `HandleMemoryPressure`, calling `TrimImageCache(aggressive: true)` and pausing animation ticks while backgrounded.
   - On Android, `AndroidVulkanSurfaceView` tears down `RaviaGpuSurface` and calls `FrameLoopController.SuspendSurface()` before `ANativeWindow_release` in `SurfaceDestroyed`, then rebinds via `ResumeSurface(...)` in `SurfaceCreated`.
   - VoiceOver (`IosAccessibilityProjection`) and TalkBack (`AndroidAccessibilityProvider`) materialize accessibility nodes strictly on demand.

## Standalone `Ravia.Bridge.MauiEssentials` & Bare Host Notifications (Zero `Maui.Controls`)

`src/Ravia.Bridge.MauiEssentials` sets `<UseMauiEssentials>true</UseMauiEssentials>` **without** referencing `Microsoft.Maui.Controls`. `MauiEssentialsBridge.CreateDefault` (`UseMauiEssentialsBridge()`) implements `IClipboard`, `IFileDialog`, `ISecureStore`, `IShare`, native UIKit/Android `IHaptics` (for all 7 [`HapticFeedbackKind`](/api/ravia-bridge/hapticfeedbackkind/) values), and local `INotifications`—while `UseAndroidHostBridge()` also registers Android local `INotifications` directly for bare Android hosts, backed by zero-`AndroidX` `NotificationManager` (`ravia_default` / `ravia_silent` channels + Android 13 API 33 `android.permission.POST_NOTIFICATIONS` runtime prompt):

[!code-csharp[LaneDW1Snippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneDW1Snippets.cs#MobileImeAndLocalNotifications)]

## Building Mobile Targets (`RaviaUi.slnx`)

All desktop, `net11.0-ios`, and `net11.0-android` projects live in the single unified solution `RaviaUi.slnx`. Both `Ravia.Native.ios` and `Ravia.Native.android-arm64` ship the unified `ravia_native` engine (including `Ravia.Three` 3D support), while mobile hosts remain strictly GPU-rendered (automatic mobile CPU fallback is always off; explicit direct `RaviaSoftwareRenderer` use requires `<RaviaEnableSoftwareRenderer>true</RaviaEnableSoftwareRenderer>`). Cross-check Rust mobile targets anytime with:

```bash
make check-rust-mobile   # aarch64-apple-ios, aarch64-apple-ios-sim, aarch64-linux-android
```

With the `.NET 11` mobile workload and platform SDKs installed ([`ravia setup`](/fundamentals/set-up-your-computer/) does it), build the full solution or individual Release mobile heads with:

```bash
dotnet build RaviaUi.slnx
make build-mobile        # or: make build-ios / make build-android
```

## Next Steps

- [Tailwind Utility Reference (Safe-Area Tokens)](/styling/tailwind-tokens/)
- [Platform Bridge (`Ravia.Bridge` & `IHaptics`)](/fundamentals/platform-bridge/)
- [On-Demand Accessibility](/fundamentals/accessibility/)
