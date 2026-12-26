---
title: Federated Native Plugins, Camera & RichText
description: Build NativeAOT-safe Swift (.xcframework) and Kotlin (.aar) plugins, stream Android Vulkan AHardwareBuffer frames, and use Ravia.Camera and Ravia.RichText.
---

Ravia UI keeps its core engine small and free of browser engines or `Microsoft.Maui.Controls`. Platform-native capabilities—such as camera capture, ML barcode scanning, biometrics, or custom SDKs—ship as **federated opt-in plugin packages** split into:

1. **`MyPlugin.Abstractions`** (`net11.0`) — portable interfaces, `IRaviaPlugin`, `UseMyPlugin()`, and deterministic `InMemory` test fakes.
2. **`MyPlugin.Apple`** (`net11.0;net11.0-ios`) — Swift `@_cdecl` C-ABI shim compiled into a dynamic `.xcframework` bundle and bound via `[LibraryImport]` + `NativeLibrary.SetDllImportResolver` + `[UnmanagedCallersOnly]` callbacks (zero Objective-C Sharpie bindings).
3. **`MyPlugin.Android`** (`net11.0-android`) — Kotlin `@JvmStatic` Android Library (`.aar`) built strictly against bare `Activity` Android SDK APIs (zero `AppCompatActivity` or `AndroidX` dependency in core hosts), wired to `IAndroidHostHooks` and `AndroidExternalTextureSurface`.

---

## Scaffolding a Plugin with `dotnet new raviaplugin`

Install `Ravia.Templates` and scaffold a federated plugin solution with a schema-v1 `ravia/ravia.plugin.json` manifest, top-level public parameterless `IRaviaPlugin` entry points, and `0 B` GC `Ravia.Testing` starter tests:

```bash
# Default: Swift (.xcframework) + Kotlin (.aar) native service plugin
dotnet new raviaplugin -n Contoso.Scanner --package-id com.contoso.scanner

# Native service + typed <NativeView TProps="..." /> preview control
dotnet new raviaplugin -n Contoso.Scanner --kind native-view

# Pure portable net11.0 Ravia control library (kind=portable, zero OS adapter projects)
dotnet new raviaplugin -n Contoso.Sparkline --kind portable
```

Validate packed `.nupkg` manifests and compiled `entryPoint` contracts across all `lib/` TFMs (`RAVPLG002` / `RAVPLG006`) before publishing:

```bash
ravia plugin verify ./artifacts/com.contoso.scanner.Abstractions.0.1.0-alpha.6.nupkg --feed ./artifacts --json
```

The generated native template wires:
- `RaviaNativePlugin.Abstractions/ravia/ravia.plugin.json` — schema v1 manifest declaring exact target RIDs, simulator RIDs, native asset kinds, and public `IRaviaPlugin` entry points.
- `tools/build-apple-xcframework.sh` — compiles Swift Package slices (`macos-arm64`, `ios-arm64`, `ios-arm64-simulator`, or `--macos-only`), creates real `.framework` bundles with `Info.plist` and `@rpath/<Name>.framework/<Name>` install names, and packages `<Name>.xcframework` via `xcodebuild -create-xcframework`.
- `tools/build-android-aar.sh` — builds a release Kotlin `.aar` via Gradle and binds it through `buildTransitive/*.targets` (`<AndroidLibrary>` + optional `<AndroidMavenLibrary>`).

---

## Installing Plugins by One Public ID & Static CNG Registration

Applications declare third-party or first-party plugins once at the workspace root in `ravia.plugins.json`. `ravia add` / `ravia plugin restore` resolves target adapters deterministically into `ravia.plugins.lock.json` and pre-restore `ravia.plugins.generated.props` (plus `ravia.plugins.versions.props` under Central Package Management):

```bash
ravia add Acme.BarcodeScanner --dry-run --json
ravia add Acme.BarcodeScanner
ravia plugin check --platform linux --json
ravia plugin remove Acme.BarcodeScanner
```

At build time, `Ravia.App` validates every auto-registered `entryPoint` against compiled reference metadata (`RAVPLG006`) and synthesizes a reflection-free, NativeAOT-trim-safe `RaviaPlugins.g.cs` ordered topologically by inter-plugin `.nuspec` dependencies (`RAVPLG003` on cycles, duplicate activation, or unrelated service/view-key collisions). Set `"manualRegistration": true` in `ravia.plugins.json` to keep package selection while opting out of generated registration for a plugin.

Explicit `ReplaceBridgeService<T>` overrides always win after generated plugins and before eager root Constructor DI, and portable fallback calls (`UseCamera()`, `UseVideo()`) use `RegisterDefaultIfMissing` so existing apps migrate cleanly:

```csharp snippet="LaneEM9c3PluginSnippets.cs#m9c3-app-override-precedence"
```

Headless unit tests can opt a builder out of head-level generated plugins cleanly:

```csharp snippet="LaneEM9c3PluginSnippets.cs#m9c3-disable-generated-plugins"
```

In `Debug` or `EnableRaviaDiagnostics=true` builds (trimmed to `0 B` in standard Release NativeAOT), query active generated and manual plugins via `diagnostics.getPlugins` or the MCP `get_plugins` tool:

```csharp snippet="LaneEM9c3PluginSnippets.cs#m9c3-diagnostics-get-plugins"
```

---

## Zero-Copy External Textures on Apple & Android

Plugins that stream video or camera frames into Ravia's `<GpuViewport>` publish directly to `IExternalTextureHost`:

- **Apple (`IOSurfaceRef`)**: `PublishAppleIoSurface(...)` imports BGRA8 `IOSurface` frames directly into Metal (`wgpu-hal`) with `0 B` GC and zero per-frame `BindGroup` churn.
- **Android (`AHardwareBuffer*`)**: `PublishAndroidHardwareBuffer(...)` imports `AHARDWAREBUFFER_FORMAT_R8G8B8A8_UNORM` / `R8G8B8X8_UNORM` frames via Vulkan 1.1+ (`VK_ANDROID_external_memory_android_hardware_buffer` + `VK_EXT_queue_family_foreign` + optional `VK_KHR_external_semaphore_fd`), executing a GPU-side `vkCmdCopyImage` into a primed `wgpu::Texture` to preserve Adreno/Mali UBWC/AFBC compression.
- **Automatic Fallback**: On API 28 or devices without AHB Vulkan import support, `ExternalTextureHost.IsAndroidHardwareBufferFallbackActive(id)` latches `true` and `AndroidExternalTextureSurface` automatically switches to `PublishRgba8(...)` with zero manual intervention.

---

## Using `Ravia.Camera` (`<CameraView>`)

Register `Ravia.Camera` via `UseCamera()` (and layer `UseAppleCamera()` on Apple or `UseAndroidCamera()` on Android):

```csharp snippet="M6a2NativePluginsSnippets.cs#m6a2-camera-registration"
```

Mount `<CameraView>` in `CameraPreviewMode.GpuViewport` (default, composited inside Ravia's GPU tree so rounded corners, overlays, and modals layer cleanly on top) or `CameraPreviewMode.NativeUnderlay` (`AVCaptureVideoPreviewLayer` / `SurfaceView`). Setting `Active = false` or unmounting stops capture immediately (`0.0%` idle CPU):

```csharp snippet="M6a2NativePluginsSnippets.cs#m6a2-camera-view"
```

---

## Using `Ravia.RichText` (`RichDocument` & `<RichTextEditor>`)

`Ravia.RichText` is a **pure `net11.0`** library with zero native dependencies:

- **`RichDocument`**: Multi-block reactive document (`RaviaObservable`) supporting headings (`H1`–`H3`), bullet/numbered lists, blockquotes, inline marks (`Bold`, `Italic`, `Underline`, `Strikethrough`, `Code`), sanitized links, foreground colors, and bounded undo/redo (`MaxUndoDepth = 100`).
- **Safe HTML & Markdown Codecs**: Iterative, zero-reflection `RichDocumentHtmlCodec` enforces `MaxNestingDepth = 32`, validates `http:`/`https:`/`mailto:` link schemes, strips `<script>`, `<style>`, `<iframe>`, and `on*` attributes, and escapes all serialized text/attributes:

```csharp snippet="M6a2NativePluginsSnippets.cs#m6a2-richtext-document"
```

- **`<RichTextEditor>`**: Renders unfocused blocks (and blurred active blocks) via `<RichText>` while editing the focused block in-place via zero-GC `TextAreaUtf8`, avoiding mobile native overlay ghost text. Supports `Standard`, `Minimal`, and `None` toolbar modes, `Cmd/Ctrl+B/I/U/K/Z/Shift+Z/Y` shortcuts, and `SubmitOnEnter`:

```csharp snippet="M6a2NativePluginsSnippets.cs#m6a2-richtext-editor"
```
