---
title: Core OS Bridges, Multi-Window & Accessibility v2
description: NativeAOT-clean core platform bridges (including IBiometrics), macOS multi-window/file-drop/inset titlebar, Accessibility v2 semantics, 2D FocusScope, and Android API 34 continuous predictive back.
---

Ravia UI ships ten reuse-backed core platform bridges (`ILauncher`, `IPreferences`, `IConnectivity`, `IAppInfo`, `IDeviceInfo`, `IPermissions`, `IGeolocation`, `ISensors`, `IWakelock`, and `IBiometrics`), desktop multi-window lifecycle management (`IWindowManager`) with `InsetCustom` titlebars and Finder file-drop, Accessibility v2 semantics (`<SemanticBox>`, `IAccessibilityAnnouncer`), 2D directional `<FocusScope>`, and Android API 34 continuous predictive-back gestures — all with **0 B steady-state GC**, **0% idle CPU**, **zero `Microsoft.Maui.Controls`**, and **zero `AndroidX`**.

## Core OS Bridges & `IBiometrics`

Every capability is available directly on `RaviaComponent.Bridge` (and via `@inject` / `IServiceProvider`). Unused platform bridges never load optional OS frameworks (`LocalAuthentication`, `Network`, `IOKit`, `CoreLocation`, `AVFoundation`) until first access.

```csharp
using Ravia.Bridge;

BiometricCapability cap = await Bridge.Biometrics.GetCapabilityAsync();
if (cap.IsAvailable)
{
    BiometricAuthResult auth = await Bridge.Biometrics.AuthenticateAsync(
        new BiometricAuthRequest(
            Reason: "Unlock vault credentials",
            Title: "Authenticate",
            AllowDeviceCredentialFallback: true));
    if (auth.IsSucceeded)
    {
        Bridge.Preferences.SetBool("vault.unlocked", true);
        Bridge.AccessibilityAnnouncer.Announce(
            "Vault unlocked",
            AccessibilityAnnouncementPriority.Polite);
    }
}

ConnectivityState net = Bridge.Connectivity.CurrentState;
string device = $"{Bridge.DeviceInfo.Manufacturer} {Bridge.DeviceInfo.Model} ({Bridge.DeviceInfo.Platform})";
string app = $"{Bridge.AppInfo.Name} {Bridge.AppInfo.VersionString} ({Bridge.AppInfo.BuildString})";
using IDisposable keepAwake = Bridge.Wakelock.AcquireScope();
LauncherResult launched = await Bridge.Launcher.OpenAsync(new Uri("https://ravia-ui.dev/docs"));
```

### Zero-Byte NativeAOT Per-Capability Opt-In

Instead of registering all OS adapters, minimal NativeAOT apps can root only the exact capabilities they need via `RaviaAppBuilder`. Unreferenced adapters trim to **0 B**:

```csharp
RaviaApp.Run(
    RaviaAppBuilder.Create()
        .UseTitle("Vault")
        .UseMacOsPreferences()
        .UseMacOsBiometrics()
        .UseRoot<VaultApp>());
```

On iOS and Android (`Ravia.Bridge.MauiEssentials`), equivalent per-capability extensions (`UseMauiEssentialsPreferences()`, `UseMauiEssentialsBiometrics()`, `UseMauiEssentialsConnectivity()`, etc.) automatically attach the standalone `Maui.Essentials` Android lifecycle hooks once per builder with **zero `Microsoft.Maui.Controls`** and **zero `AndroidX`**.

## macOS Multi-Window, Inset Custom Titlebars & Finder File-Drop

Secondary windows run on a shared AppKit event loop (`0%` idle CPU when all windows are clean) while owning dedicated 1:1 GPU, `ImageCacheManager`, `FrameArena`, and `FrameLoopController` resources.

- **`WindowTitleBarStyle.InsetCustom`:** Extends Ravia's GPU surface under macOS's transparent titlebar (`NSWindowStyleMaskFullSizeContentView`) while preserving native Close/Minimize/Zoom traffic-light buttons, double-click zoom, and native drag via `performWindowDragWithEvent:`.
- **`IWindowCloseGuard`:** Mirrors `ICanDeactivate`'s `0 B` GC sync fast path (`CanCloseNow()`) + async confirmation (`CanCloseAsync()`) across every user close path (window close button, `Escape`, `CloseAsync()`, `Cmd+Q`).
- **`EnableFileDrop`:** Wires `NSDraggingDestination` with `wantsPeriodicDraggingUpdates -> NO` (`0%` idle CPU during stationary hover) and resolves Finder file-reference URLs to canonical POSIX paths.

```csharp
IRaviaWindow? inspector = await Bridge.Windows.OpenWindowAsync(
    new WindowCreateOptions(
        Title: "Inspector",
        LogicalWidth: 420f,
        LogicalHeight: 540f,
        MinLogicalWidth: 320f,
        MinLogicalHeight: 260f,
        TitleBarStyle: WindowTitleBarStyle.InsetCustom,
        EnableFileDrop: true,
        CloseOnUnhandledEscape: false,
        CloseGuard: new DelegateWindowCloseGuard(
            canCloseNow: () => !state.HasUnsavedChanges,
            canCloseAsync: ct => state.ConfirmDiscardAsync(ct))),
    contentFactory: () => new InspectorPanel(state));
```

## Accessibility v2, 2D `<FocusScope>` & Android API 34 Predictive Back

- **`<SemanticBox>`:** Annotates containers or leaf controls with Accessibility v2 roles (`Heading` levels 1–6, `Link`, `Table`/`TableRow`/`TableCell`, `Dialog`) and `AccessibilityStates` bitmasks (`Disabled`, `Expanded`, `Collapsed`, `Selected`, `Checked`, `Mixed`, `Required`, `Invalid`, `Modal`, `Busy`, `LivePolite`, `LiveAssertive`). `Heading` and `Link` project as semantic leaves so VoiceOver and TalkBack never double-announce nested text; `Disabled` strips all interactive actions on that node (mark individual disabled child controls directly rather than expecting descendant inheritance).
- **`IAccessibilityAnnouncer`:** Posts live polite or assertive announcements (`AXAnnouncementRequested` on macOS, `UIAccessibility.PostNotification` on iOS, `AccessibilityEvent` on Android), short-circuiting in `0 B` GC when assistive tech is inactive or the message is whitespace.
- **2D `<FocusScope>`:** Enables `0 B` GC geometric arrow-key navigation (`Directional2D="true"`, `Wrap="true"`) across grids/toolbars and inline `Tab`/`Shift+Tab` confinement (`Trap="true"`), excluding hidden, zero-size, and `Disabled` nodes and never stealing arrow keys from a focused `<TextInput>`. Inline `<FocusScope Trap="true">` traps `Tab`/`Shift+Tab` once focus enters the scope (and yields to any topmost modal `OverlayFocusTrap`; for automatic initial focus entry and focus restoration on close, wrap modal dialogs in an overlay portal).
- **Android API 34+ Continuous Predictive Back:** Register an `IPredictiveBackHandler` via `RaviaPredictiveBack.Register(this, handler)` to receive continuous `0.0..1.0` edge-swipe progress in logical points on Android 14+, with automatic discrete back fallback on Android API 28–33 and automatic cleanup on component unmount.

```razor
<SemanticBox Role="AccessibilityRole.Heading" HeadingLevel="@((byte)2)" AriaLabel="Tool Palette">
    <Text Class="text-sm font-semibold text-primary">Tool Palette</Text>
</SemanticBox>

<FocusScope Directional2D="true" Wrap="true" Trap="true" AriaLabel="Tools">
    <Row Class="gap-2">
        <Button OnClick="@SelectPen" Class="px-3 h-9 rounded-lg">Pen</Button>
        <Button OnClick="@SelectEraser" Class="px-3 h-9 rounded-lg">Eraser</Button>
    </Row>
</FocusScope>

<SemanticBox Role="AccessibilityRole.Link" OnClick="@OpenDocs" AriaLabel="Documentation">
    <Text Class="text-xs text-accent">ravia-ui.dev/docs</Text>
</SemanticBox>
```
