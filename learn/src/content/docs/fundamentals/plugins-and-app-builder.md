---
title: "Plugins, RaviaAppBuilder & OS Host Hooks"
description: "Configure trim-safe NativeAOT plugins with RaviaAppBuilder, resolve bridge services in O(1) with 0 B GC, swap E2E fakes, and attach native Apple/Android host hooks and external GPU textures."
---

[`RaviaAppBuilder`](/api/ravia/raviaappbuilder/) and [`IRaviaPlugin`](/api/ravia/iraviaplugin/) replace ad-hoc host factory wiring with an explicit, reflection-free, NativeAOT-trim-safe startup pipeline shared across macOS, iOS, Android, and headless [`RaviaTestHost`](/api/ravia-testing/raviatesthost/).

## Shared App Startup & Custom Plugins

Keep shared app configuration in a single `Configure(RaviaAppBuilder)` helper. Because optional packages expose fluent `Use*()` extension methods on `RaviaAppBuilder` directly (without depending on `Ravia.Host`), any plugin you do not call trims to **`0 B`** under `PublishAot=true`:

[!code-csharp[M6a1AppBuilderSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/M6a1AppBuilderSnippets.cs#M6a1SharedStartup)]

### Platform Entrypoints (Zero Host Forking)

- **macOS:** Call `builder.UseMacOsBridge().UseHttpImageFetcher()` and launch with `RaviaApp.Run(builder)`.
- **iOS (`IosRaviaAppDelegate`):** Override `ConfigureApp(RaviaAppBuilder builder)` and call `builder.UseMauiEssentialsBridge().UseIosHostBridge()` (overriding `CreateScene()` is no longer required).
- **Android (`AndroidRaviaActivity`):** Override `ConfigureApp(RaviaAppBuilder builder)` and call `builder.UseMauiEssentialsBridge().UseAndroidHostBridge().UseAndroidVideo()`. `UseMauiEssentialsBridge()` automatically hooks `Platform.Init`, `OnResume`, `OnNewIntent`, and `OnRequestPermissionsResult` through `IAndroidPlatformLifecycleSource` on bare `Android.App.Activity` (zero `AppCompatActivity`, zero `Microsoft.Maui.Controls`).

:::note
When using [`IWebAuthenticator`](/api/ravia-bridge/iwebauthenticator/) on Android with `UseMauiEssentialsBridge()`, register a `[Activity]` subclass of `Microsoft.Maui.Authentication.WebAuthenticatorCallbackActivity` declaring your custom OAuth callback scheme `<intent-filter>` in your Android head project.
:::

## O(1) Generic-Slot `RaviaBridgeServices` & E2E Fake Swapping

[`RaviaBridgeServices`](/api/ravia-bridge/raviabridgeservices/) stores instantiated capabilities and custom plugin services in an ARM64-atomic volatile-published per-instance array indexed by a static generic slot ID:

- **Steady-state `Bridge.TryGetService<T>(out var service)`:** lock-free `O(1)` array read with **`0 B` GC**, zero hashing, zero boxing, and full isolation across parallel test hosts.
- **Two-phase registration & DI unification:** Platform bridges and plugins register defaults via `RegisterOrUpdateDefault<T>`. Calls to `builder.ReplaceBridgeService<T>(fake)` execute in a dedicated post-plugin phase and take precedence across `Bridge.<Capability>`, `Bridge.TryGetService<T>`, Constructor DI, and `@inject` — even if the app also registered the service in its own `IServiceProvider`.
- **Deterministic 5-stage teardown:** All 4 hosts tear down in exact order: `ComponentHost.Clear()` (`OnUnmount`) → reverse `IRaviaPlugin` disposal → `RaviaBridgeServices` disposal → `ExternalTextureHost` disposal → GPU/surface disposal.

## Expanded Core `Ravia.Bridge` Capabilities

In addition to `IClipboard`, `IFileDialog` (multi-file, folder picking, and save-as with explicit `CanSave` capability reporting — returning POSIX destination paths on desktop/iOS where `IAppleHostHooks.TryStartAccessingSecurityScopedResource` resolves picked-folder write access, and SAF `content://` URIs with persistable grants on Android; standalone `MauiEssentialsFileDialog` reports `CanSave = false` until `UseIosHostBridge()` / `UseAndroidHostBridge()` is layered), `ISecureStore`, `IShare` (now including `CanRevealInFileManager` / `RevealInFileManagerAsync` for macOS Finder reveal and multi-file mobile sharing), `INotifications`, `IMenuBar`, `ITrayIcon`, and `IHaptics`, core `Ravia.Bridge` includes:

| Interface | macOS | iOS / Android |
|---|---|---|
| [`IAppDirectories`](/api/ravia-bridge/iappdirectories/) | App-scoped `Application Support` / `Caches` + `NSURLIsExcludedFromBackupKey` | `Maui.Essentials` `FileSystem` + iOS `IsExcludedFromBackupKey` |
| [`IWebAuthenticator`](/api/ravia-bridge/iwebauthenticator/) | Lazy `ASWebAuthenticationSession` (custom callback scheme) | `Maui.Essentials` `WebAuthenticator.Default` |
| [`IDeepLinkService`](/api/ravia-bridge/ideeplinkservice/) | `RaviaMacOsAppDelegate` (`openURLs:`, `continueUserActivity:`) | `IosRaviaSceneDelegate`/`AppDelegate` & Android `LaunchIntent`/`OnNewIntent` |
| [`IMediaPicker`](/api/ravia-bridge/imediapicker/) | Media-UTI `NSOpenPanel` (`Photo`/`Video`/`Any`; `IsCaptureSupported = false`) | `Maui.Essentials` `MediaPicker.Default` (`Photo`/`Video` pick + camera capture; `MediaKind.Any` returns `Unavailable`) |
| [`IPrintService`](/api/ravia-bridge/iprintservice/) | `NSPrintOperation` + lazy `PDFKit.framework` | `UIPrintInteractionController` / Android `PrintManager` |

## Typed OS Host Hooks & `<GpuViewport>` External Textures

Retrieve host extensions inside `IRaviaPlugin.Register` via `context.HostContext.TryGetHostExtension<T>(out var ext)`:

- **`IAppleHostHooks`** (shared across macOS & iOS; plus `IIosHostHooks` in `Ravia.Host.iOS`): presentation handles, `InitialOpenUrl`, `RegisterOpenUrlHandler`, `RegisterContinueUserActivityHandler`, APNs callbacks, `RegisterBackgroundUrlSessionHandler`, security-scoped bookmarks, `TryStartAccessingSecurityScopedResource(..., out IDisposable? accessScope)`, and `TrySetExcludeFromBackup`.
- **`IAndroidHostHooks`** (`Ravia.Host.Android`, bare `Activity`): `CurrentActivity`, `LaunchIntent`, monotonic request-code (`0x4000..0x7FFE`) `LaunchActivityForResultAsync(Intent)` and `RequestPermissionsAsync(string[])`, `RegisterNewIntentHandler`, `RegisterLifecycleObserver`, and foldable `DisplayFeatureRect` hooks.
- **`IExternalTextureHost`** (`Ravia`): register generational `ExternalTextureId` slots, bind their `IGpuViewport` straight to `<GpuViewport Viewport="@_vp" />`, and push zero-copy Apple `IOSurfaceRef` frames (`PublishAppleIoSurface`) or triple-buffered unmanaged `RGBA8` frames (`PublishRgba8`, `0 B` steady-state GC, waking only the target `<GpuViewport>` at `0.0%` idle CPU).
