# Native app code, external services and custom controls

[Design conventions](../README.md#m9) · [M9 checklist](../../milestones/m9.md) · [Plugin distribution](plugins.md)

**Scheduled design for M9.1D, M9c.2, G2/G3 and H2/H3.** Use the same public APIs for app-local code and third-party packages. The scanner types are illustrative. Existing Ravia methods are linked below. Compile examples in a separate consumer before freezing new APIs.

## Choose the smallest extension

| Requirement | Portable surface | Platform work |
|---|---|---|
| Business rules or a chart | Ordinary .NET service or RaviaComponent using FrameBuilder | None for a portable control |
| Read a scanner device | Application-defined interface and bridge slot | Vendor SDK service per supported OS |
| Live native scanner preview | Shared component, value props and a view key | Adapter per supported windowing system |
| Render GPU content | Existing viewport and external texture contracts | Validate texture import, synchronization and fallback for each backend |
| Application-only shell behavior | Private head code with typed context | No plugin package or catalog entry required |

An application may expose functionality only on one OS. Keep vendor types in the head. If the feature later becomes a distributable plugin, move the interface and portable control into the public package and publish the existing provider separately. No framework checkout or internal friend access should be required.

## Worked example — a private app service

```text
Stock.Shared/       IScanner.cs, ScannerPanel.razor, PreviewProps.cs
Stock.Windows/      Program.cs, WindowsScanner.cs, WindowsPreview.cs
Stock.Linux/        Program.cs, LinuxScanner.cs
Stock.Tests/        FakeScanner.cs
```

The app declares a contract for one deliberate scan. A cancellation is distinct from a device error. The service can exist while permission is denied or hardware is disconnected.

```csharp
public enum ScannerState { Unsupported, PermissionRequired, Denied, Disconnected, Ready }

public interface IScanner
{
    ScannerState State { get; }
    ValueTask<string> ScanAsync(CancellationToken cancellationToken);
}
```

The Windows executable registers a factory at startup. The shared component resolves the service during initialization through its bridge. Missing registration maps to Unsupported. Do not allocate a factory, request permission or invoke the SDK during Render.

```csharp
builder.RegisterBridgeService<IScanner>(
    static host => new WindowsScanner(host));
```

A test or enterprise app can deliberately replace the plugin implementation.

```csharp
builder.ReplaceBridgeService<IScanner>(
    static _ => new FakeScanner());
```

Use [RaviaAppBuilder](../../../../src/Ravia/App/RaviaAppBuilder.cs), [typed bridge slots](../../../../src/Ravia.Bridge/RaviaBridgeServices.Registry.cs) and [IBridgeHostContext](../../../../src/Ravia.Bridge/RaviaBridgeServices.cs). Respect ownsLifetime. A borrowed singleton remains the application's responsibility. A host-owned service releases subscriptions when its scope ends. Never capture the first window forever in a global registration.

## Typed host access

Use TryGetHostExtension for an OS-specific extension owned by the platform package. Proposed Windows access exposes HWND and HINSTANCE. Mac access exposes the relevant window and content view. Linux distinguishes X11 from Wayland. A headless context may have zero handles. Return unavailable when the extension is absent.

Treat raw handles as borrowed, window-scoped values. Subscribe once to supported lifecycle notifications and return a disposable subscription. Marshal SDK callbacks through TryPostMainThreadAction, observe ShutdownToken and reject a late callback after disposal or window replacement. Recheck validity inside the posted action. Never block the UI thread waiting for an SDK callback that must run on it.

**Proof for D/G/H.** Two windows acquire different contexts. A worker completes after one closes. The result cannot update the other window. Repeat with rejected posting, cancellation and repeated disposal. Freeze event order, handle validity and thread affinity in milestone §5.

## From service to packaged plugin

[IRaviaPlugin](../../../../src/Ravia/App/IRaviaPlugin.cs) receives the current host, service registry and external texture registry. A proposed adapter entry point can register both a service and a preview. This example uses the existing factory overloads.

```csharp
public readonly record struct PreviewProps(int DeviceIndex, bool Torch);

public sealed class WindowsScannerPlugin : IRaviaPlugin
{
    public void Register(RaviaPluginContext context)
    {
        var host = context.HostContext;
        context.Bridge.RegisterOrUpdateDefault<IScanner>(
            () => new WindowsScanner(host), ownsLifetime: true);
        context.Bridge.RegisterNativeView<PreviewProps>(
            "Acme.Scanner.Preview", host,
            static h => new WindowsPreview(h));
    }
}
```

Allocate registration delegates during setup only. Run host defaults, application defaults, plugin registrations, then explicit application overrides before root initialization. Test the order using an eagerly resolved root. Guard duplicate providers in the resolver. Service replacement and swapping a native view factory are different operations. Advertise a separate adapter override in metadata when both must change.

## Native preview lifecycle

The wrapper uses [NativeView](../../../../src/Ravia/NativeHost/NativeView.cs) with either an explicit Adapter or a registered ViewKey. The [registry](../../../../src/Ravia/NativeHost/NativeViewRegistry.cs) pairs the exact props type with a case-sensitive key. An instance created by the registry belongs to that mount. An externally supplied instance remains externally owned unless disposal is explicitly requested.

```razor
<NativeView TProps="PreviewProps"
            ViewKey="Acme.Scanner.Preview"
            Props="@_preview" />
```

| Transition | Adapter obligation | Test observation |
|---|---|---|
| Mount | TryEnsureNativeViewCreated obtains the native view under current host ownership. | No view shared between two mounts. Deferred creation retains the latest props. |
| First props and change | OnPropsUpdated handles initial values and changed fields by readonly reference. | Repeat an equal value 1,000 times. No duplicate SDK writes or steady-state GC. |
| Move, DPI change, occlusion | Honor placement, native input ownership and overlay occlusion. | Clipped or hidden areas cannot consume input through a portal. |
| Native event | Update bounded state and signal NotifyStateChanged. Route application events through stable component identity. | Multiple wakeups coalesce. A scan result is delivered exactly once. |
| Hidden or detached | Suspend preview and disconnect input. Hidden preserves the adapter for reuse. | Showing again resumes with current props. No idle polling. |
| Key change or unmount | Remove subscriptions and dispose owned resources after native detach. | No double release or late event after replacement. |

Follow [NativeViewAdapter](../../../../src/Ravia/NativeHost/NativeViewAdapter.cs) and [WebView](../../../../src/Ravia.WebView/WebView.cs) for existing behavior. NotifyStateChanged is an invalidation signal, not a result transport. Define event storage and overflow behavior separately.

For Wayland, require a demonstrated compatible embedding path before reporting support. A scanner can remain usable without a preview. Provide a portable placeholder, separate native window or documented unsupported state. Test accessibility, keyboard focus, clipping, transforms, z-order, occlusion and disposal independently. Never infer overlay support from successful GPU presentation.

Keep the manually registered consumer as a permanent control for the [M9c reassessment](../../milestones/m9.md#m9c-reassessment). Compare it with the generated path once available. The same service, view and explicit override must behave identically in both.

## External acceptance

Pack a service-only plugin, a portable chart, a native preview and a viewport example from outside the repository. Use a consumer with no RaviaRepoRoot or internal references. Verify fake and native behavior, denied access without a permission loop, SDK unavailable, explicit override and unload during a pending operation. Verify a CPU-only renderer has a usable fallback for GPU content. Publish NativeAOT without reflection or trim warnings. Use [the existing plugin template](../../../../templates/Ravia.Templates/content/ravia-plugin) as the Swift/Kotlin starting point and test desktop native assets on both architectures.
