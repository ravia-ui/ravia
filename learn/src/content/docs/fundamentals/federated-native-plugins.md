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

Install `Ravia.Templates` and scaffold a complete 4-project federated plugin solution (Abstractions, Apple Swift `.xcframework`, Android Kotlin `.aar`, and `Ravia.Testing` starter tests):

```bash
dotnet new raviaplugin -n Contoso.Scanner --package-id com.contoso.scanner
```

The generated template wires:
- `tools/build-apple-xcframework.sh` — compiles Swift Package slices (`macos-arm64`, `ios-arm64`, `ios-arm64-simulator`, or `--macos-only`), creates real `.framework` bundles with `Info.plist` and `@rpath/<Name>.framework/<Name>` install names, and packages `<Name>.xcframework` via `xcodebuild -create-xcframework`.
- `tools/build-android-aar.sh` — builds a release Kotlin `.aar` via Gradle and binds it through `buildTransitive/*.targets` (`<AndroidLibrary>` + optional `<AndroidMavenLibrary>`).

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
