---
title: Native View Adapters (SwiftUI, AppKit & Jetpack Compose)
description: Host SwiftUI UIHostingController/NSHostingView, UIKit UIView, AppKit NSView, and Jetpack Compose ComposeView declaratively via <NativeView TProps="..." /> with 0 B steady-state GC.
---

Ravia renders 100% of your app UI directly on the GPU, but some OS-mandated or brownfield widgets — **Apple Pay**, **Sign in with Apple**, **Google Pay**, **SwiftUI** views, or **Jetpack Compose** subtrees — must live in a real native platform view.

`NativeViewAdapter<TProps>` and `<NativeView TProps="..." />` wrap Ravia's `NativeHostLayer.InteractiveOverlay` pipeline into a typed, ~20-line declarative SDK with:

1. **0 B steady-state GC prop diffing** — `where TProps : IEquatable<TProps>` compared via devirtualized `EqualityComparer<TProps>.Default.Equals` (zero boxing, zero per-frame closures via `RaviaCallback` / `RaviaCallback<bool>`).
2. **Clean `OverlayPortal` occlusion** — `<OccludedFallback>` renders strictly while an intersecting Ravia modal, sheet, or popover occludes the native view (staying hidden while live so transparent native views never bleed fallback UI through).
3. **Opaque swapchain (`D10b`) & `0.0%` idle CPU** — interactive overlays keep Ravia's swapchain opaque and wake the host frame loop strictly on demand via `NotifyStateChanged()`.
4. **First-class mobile lifecycle & containment** — automatic UIKit `UIViewController` parent/child containment (including deferred Add-to-App `RaviaView` retry and `EndEditing(true)` keyboard dismissal) and Android Activity/overlay lifecycle forwarding with **zero `Xamarin.AndroidX`** in `Ravia.Host.Android`.

---

## 1. Declare Props & Mount `<NativeView>` in `.ravia`

Define a value-type `readonly record struct` for your props so prop diffing allocates `0 B`:

```csharp
namespace MyApp.Views;

/// <summary>Value-type equatable props diffed at 0 B steady-state GC.</summary>
public readonly record struct PayButtonProps(string Label, int AmountCents, bool Enabled);
```

Mount `<NativeView TProps="..." />` in any portable `.ravia` component:

```razor
@namespace MyApp.Views
@using Ravia

<NativeView TProps="PayButtonProps"
            ViewKey="native.pay-button"
            Props="@_payProps"
            Hidden="@_hideNative"
            AccessibilityLabel="Apple Pay / Google Pay checkout button"
            Class="w-full h-12 rounded-xl"
            OnOccludedChanged="HandleOcclusion">
    <OccludedFallback>
        <Box Class="w-full h-full items-center justify-center rounded-xl bg-surface-elevated border border-subtle">
            <Text Class="text-xs text-secondary">Native view paused while modal is open</Text>
        </Box>
    </OccludedFallback>
    <UnsupportedFallback>
        <Box Class="w-full h-full items-center justify-center rounded-xl bg-surface-elevated border border-subtle">
            <Text Class="text-xs text-secondary">Native checkout unavailable on this host</Text>
        </Box>
    </UnsupportedFallback>
</NativeView>

@code {
    private PayButtonProps _payProps = new("Pay $19.99", 1999, true);
    private bool _hideNative;

    private void HandleOcclusion(bool occluded) => _ = occluded;
}
```

When `Hidden="true"` or no adapter is registered for `ViewKey`, `<NativeView>` renders a plain `Box` (or `UnsupportedFallback`) and never opens a `<NativeHost>` slot — degrading cleanly on headless or `Ravia.Web` targets.

---

## 2. iOS SwiftUI `UIHostingController` Adapter (`[RaviaNativeModule]`)

Expose your SwiftUI view from a Swift 6 module via `@_cdecl` (or `[RaviaNativeModule]`):

```swift
import SwiftUI
import UIKit

@MainActor
final class PayButtonModel: ObservableObject {
    @Published var label: String = "Pay"
    @Published var amountCents: Int32 = 1999
    @Published var enabled: Bool = true
}

struct PayButtonView: View {
    @ObservedObject var model: PayButtonModel
    let onTap: () -> Void

    var body: some View {
        Button(action: onTap) {
            Text(model.label)
                .font(.headline)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .buttonStyle(.borderedProminent)
        .disabled(!model.enabled)
    }
}

@MainActor
final class SwiftPayHandle {
    let model = PayButtonModel()
    let controller: UIHostingController<PayButtonView>

    init(onTap: @escaping @MainActor () -> Void) {
        self.controller = UIHostingController(rootView: PayButtonView(model: model, onTap: onTap))
    }
}

@_cdecl("swift_pay_create")
public func swiftPayCreate() -> UnsafeMutableRawPointer {
    let bits = MainActor.assumeIsolated {
        let handle = SwiftPayHandle(onTap: {})
        return Int(bitPattern: Unmanaged.passRetained(handle).toOpaque())
    }
    return UnsafeMutableRawPointer(bitPattern: bits)!
}

@_cdecl("swift_pay_controller")
public func swiftPayController(_ raw: UnsafeMutableRawPointer) -> UnsafeMutableRawPointer {
    let handle = Unmanaged<SwiftPayHandle>.fromOpaque(raw).takeUnretainedValue()
    let bits = MainActor.assumeIsolated {
        Int(bitPattern: Unmanaged.passUnretained(handle.controller).toOpaque())
    }
    return UnsafeMutableRawPointer(bitPattern: bits)!
}

@_cdecl("swift_pay_update")
public func swiftPayUpdate(_ raw: UnsafeMutableRawPointer, _ labelPtr: UnsafePointer<CChar>, _ cents: Int32, _ enabled: Bool) {
    let label = String(cString: labelPtr)
    let handle = Unmanaged<SwiftPayHandle>.fromOpaque(raw).takeUnretainedValue()
    MainActor.assumeIsolated {
        handle.model.label = label
        handle.model.amountCents = cents
        handle.model.enabled = enabled
    }
}

@_cdecl("swift_pay_destroy")
public func swiftPayDestroy(_ raw: UnsafeMutableRawPointer) {
    Unmanaged<SwiftPayHandle>.fromOpaque(raw).release()
}
```

Then wrap it in ~20 lines of C# with `IosNativeViewAdapter<TProps>`:

```csharp
public sealed class SwiftUiPayButtonAdapter : IosNativeViewAdapter<PayButtonProps>
{
    private nint _swiftHandle;

    protected override IosNativeViewContent CreateIosContent()
    {
        _swiftHandle = SwiftPayBridge.Create();
        return IosNativeViewContent.FromViewControllerHandle(SwiftPayBridge.GetController(_swiftHandle));
    }

    protected override void OnPropsUpdated(in PayButtonProps previous, in PayButtonProps next, bool isInitial)
    {
        if (_swiftHandle != 0 && (isInitial || previous != next))
        {
            SwiftPayBridge.Update(_swiftHandle, next.Label, next.AmountCents, next.Enabled);
        }
    }

    protected override void DisposeNativeView()
    {
        if (_swiftHandle != 0)
        {
            SwiftPayBridge.Destroy(_swiftHandle);
            _swiftHandle = 0;
        }
    }
}
```

`IosNativeHostBackend` automatically resolves the parent `UIViewController` via the responder chain (retrying lazily for Add-to-App `RaviaView`), calls `AddChildViewController` / `DidMoveToParentViewController`, auto-mounts `childVc.View`, dismisses descendant SwiftUI keyboards via `EndEditing(true)` on hide/detach, and runs `WillMoveToParentViewController(null)` / `RemoveFromParentViewController()` on unmount or teardown.

---

## 3. macOS AppKit `NSView` & SwiftUI `NSHostingView`

Subclass `MacOsNativeViewAdapter<TProps>` to host either raw AppKit `NSView` hierarchies or a SwiftUI `NSHostingView`:

```csharp
public sealed class MacOsSwiftUiPayAdapter()
    : MacOsNativeViewAdapter<PayButtonProps>(retainOnCreate: false, releaseOnDispose: false)
{
    private nint _swiftHandle;

    protected override nint CreateNsView()
    {
        _swiftHandle = MacSwiftPayBridge.CreateHostingView();
        return MacSwiftPayBridge.GetNsView(_swiftHandle);
    }

    protected override void OnPropsUpdated(in PayButtonProps previous, in PayButtonProps next, bool isInitial)
    {
        if (_swiftHandle != 0 && (isInitial || previous != next))
        {
            MacSwiftPayBridge.Update(_swiftHandle, next.Label, next.AmountCents, next.Enabled);
        }
    }

    protected override void DisposeNativeView()
    {
        if (_swiftHandle != 0)
        {
            MacSwiftPayBridge.Destroy(_swiftHandle);
            _swiftHandle = 0;
        }
    }
}
```

Pass `retainOnCreate: false, releaseOnDispose: false` to `base(...)` when Swift owns the `NSHostingView` lifetime, or leave the defaults (`retainOnCreate: false, releaseOnDispose: true`) for `+1` Objective-C `alloc/init` views.

---

## 4. Android `View` & Jetpack Compose `ComposeView`

`Ravia.Host.Android` stays **100% zero-AndroidX**. To host a Jetpack Compose `ComposeView` without pulling AndroidX into Ravia's core host, build a small Kotlin AAR (using `[RaviaNativeModule]` + `Ravia.AndroidNativeBuild.targets`) that attaches a `LifecycleRegistry` and `SavedStateRegistryController` to the `ComposeView` and accepts Ravia's deduplicated lifecycle events:

```kotlin
package com.example.pay

import android.content.Context
import androidx.compose.material3.Button
import androidx.compose.material3.Text
import androidx.compose.runtime.*
import androidx.compose.ui.platform.AndroidUiDispatcher
import androidx.compose.ui.platform.ComposeView
import androidx.compose.ui.platform.ViewCompositionStrategy
import androidx.lifecycle.*
import androidx.savedstate.*
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch

class RaviaComposePayBridge(context: Context) : LifecycleOwner, SavedStateRegistryOwner {
    private val lifecycleRegistry = LifecycleRegistry(this)
    private val savedStateController = SavedStateRegistryController.create(this)
    private val recomposerScope = CoroutineScope(AndroidUiDispatcher.CurrentThread + SupervisorJob())
    private val recomposer = Recomposer(AndroidUiDispatcher.CurrentThread)

    private var labelState by mutableStateOf("Pay")
    private var enabledState by mutableStateOf(true)

    val view: ComposeView = ComposeView(context)

    override val lifecycle: Lifecycle get() = lifecycleRegistry
    override val savedStateRegistry: SavedStateRegistry get() = savedStateController.savedStateRegistry

    init {
        savedStateController.performAttach()
        savedStateController.performRestore(null)
        lifecycleRegistry.handleLifecycleEvent(Lifecycle.Event.ON_CREATE)
        recomposerScope.launch { recomposer.runRecomposeAndApplyChanges() }
        view.setViewTreeLifecycleOwner(this)
        view.setViewTreeSavedStateRegistryOwner(this)
        view.setParentCompositionContext(recomposer)
        view.setViewCompositionStrategy(ViewCompositionStrategy.DisposeOnLifecycleDestroyed(lifecycleRegistry))
        view.setContent {
            Button(onClick = {}, enabled = enabledState) {
                Text(labelState)
            }
        }
    }

    fun updateProps(label: String, enabled: Boolean) {
        labelState = label
        enabledState = enabled
    }

    // Driven by AndroidNativeViewAdapter.OnAndroidLifecycleEvent (0..4):
    fun onLifecycleEvent(code: Int) {
        when (code) {
            0 -> lifecycleRegistry.handleLifecycleEvent(Lifecycle.Event.ON_START)
            1 -> lifecycleRegistry.handleLifecycleEvent(Lifecycle.Event.ON_RESUME)
            2 -> lifecycleRegistry.handleLifecycleEvent(Lifecycle.Event.ON_PAUSE)
            3 -> lifecycleRegistry.handleLifecycleEvent(Lifecycle.Event.ON_STOP)
            4 -> {
                lifecycleRegistry.handleLifecycleEvent(Lifecycle.Event.ON_DESTROY)
                recomposer.cancel()
                recomposerScope.cancel()
            }
        }
    }
}
```

In C#, subclass `AndroidNativeViewAdapter<TProps>`:

```csharp
public sealed class AndroidPayButtonAdapter(IAndroidHostHooks? hooks)
    : AndroidNativeViewAdapter<PayButtonProps>(hooks)
{
    private Android.Widget.Button? _button;

    protected override Android.Views.View CreateAndroidView(Android.Content.Context context)
    {
        _button = new Android.Widget.Button(context);
        _button.Click += (_, _) => NotifyStateChanged();
        return _button;
    }

    protected override void OnPropsUpdated(in PayButtonProps previous, in PayButtonProps next, bool isInitial)
    {
        if (_button is null) return;
        if (isInitial || previous.Label != next.Label) _button.Text = next.Label;
        if (isInitial || previous.Enabled != next.Enabled) _button.Enabled = next.Enabled;
    }

    protected override void OnAndroidLifecycleEvent(AndroidNativeViewLifecycleEvent evt)
    {
        // Forward Started/Resumed/Paused/Stopped/Destroyed to your Kotlin ComposeView bridge.
        // Hidden="true" emits Paused -> Stopped only (re-attachable); Destroyed fires once on Dispose/OnDestroy.
    }

    protected override void DisposeNativeView()
    {
        _button?.Dispose();
        _button = null;
    }
}
```

---

## 5. Host Registration (`RaviaAppBuilder` & `BridgeFactory`)

Registrations are **accumulative** — calling `UseNativeView` or `RegisterNativeView` multiple times populates a single shared `INativeViewRegistry` with zero reflection:

```csharp
// Single-project App.cs (RaviaAppBuilder):
builder
    .UseNativeView<PayButtonProps>("native.pay-button", static _ => new SwiftUiPayButtonAdapter())
    .UseNativeView<MapOverlayProps>("native.map-card", static () => new NativeMapCardAdapter());

// BridgeFactory hosts (macOS / iOS / Android):
services.RegisterNativeView<PayButtonProps>("native.pay-button", context, static ctx =>
{
    _ = ctx.TryGetHostExtension<IAndroidHostHooks>(out IAndroidHostHooks? hooks);
    return new AndroidPayButtonAdapter(hooks);
});
```

---

## 6. Demand-Driven Wakeups & Safe Disposal

- Call `NotifyStateChanged()` from native UI callbacks (`NSButton`, `UIButton`, `Android.Widget.Button`, SwiftUI actions, Compose `onClick`) or background threads. On the UI thread, Ravia marks `<NativeView>` dirty and wakes the host display link / choreographer immediately (`0 B` GC, `0.0%` idle CPU); off the UI thread, concurrent notifications coalesce into at most one posted wakeup.
- Swapping `ViewKey` or unmounting an attached `<NativeView>` automatically defers `Dispose()` until `OnDetached()` completes right after the platform backend removes the native view from its clip container — preventing use-after-dispose crashes in AppKit, UIKit, or Android `ViewGroup`.
