---
title: "Startup, WindowOptions & Hosting"
description: "Learn how Program.cs boots a Ravia UI window, configures WindowOptions, and runs the 0% idle CPU demand-driven event loop."
---

Ravia UI apps boot through a thin, zero-reflection entrypoint in `Program.cs` using [`RaviaApp`](/api/ravia-host/raviaapp/) and [`ComponentScene<TRoot>`](/api/ravia-host/componentscene-troot/).

## Minimal Entrypoint

[!code-csharp[Program.cs](../../../../snippets/Ravia.Learn.Snippets/ProgramSnippets.cs#MinimalProgram)]

## Configuring `WindowOptions`

[`WindowOptions`](/api/ravia-host/windowoptions/) controls initial window dimensions, GPU image memory limits, optional HTTP(S) image fetching, and `--smoke-check` gates:

| Property | Type | Default | Description |
|---|---|---|---|
| `Title` | `string` | *(required)* | Native window title bar text. |
| `LogicalWidth` | `float` | `960f` | Initial logical width in points (scaled automatically by display DPI / Retina backing factor). |
| `LogicalHeight` | `float` | `620f` | Initial logical height in points. |
| `SmokeCheckMode` | `bool` | `false` | When `true`, runs deterministic telemetry gates and exits with `0` (pass) or `1` (fail). |
| `MaxImageCacheBytes` | `ulong` | `48 MiB` | Maximum resident GPU byte budget for `<Image>` textures (shelf atlas + standalone pool). Clamps to `1 MiB` minimum. |
| `SmokeCheckOptions` | `SmokeCheckOptions?` | `null` | Workload-specific smoke check settings. With `null`, idle memory must stay below 45 MiB, active memory below 55 MiB, and the first frame must use one draw call. |
| `ImageFetcherFactory` | `Func<IImageFetcher>?` | `null` | Lazy factory for remote `http://` / `https://` `<Image>` URLs (e.g., `HttpImageFetcher.CreateDefault`). |
| `BridgeFactory` | `Func<IBridgeHostContext, IRaviaBridge>?` | `null` | Opt-in factory for native OS bridge capabilities (e.g., `MacOsBridge.CreateDefault`). Leave `null` for minimal apps to keep optional adapters trimmed. |

### Enabling Remote HTTP(S) Images

[!code-csharp[Program.cs](../../../../snippets/Ravia.Learn.Snippets/ProgramSnippets.cs#HttpImageOptions)]

:::tip
Leave `ImageFetcherFactory` as `null` when your app only loads local files or `ImageSource.FromBytes(...)` assets. That allows NativeAOT to trim `HttpImageFetcher` and `System.Net.Http` completely out of the published executable.
:::

## Demand-Driven 0% Idle CPU Loop

Unlike game engines that spin a `while (true)` loop at 60–120 FPS, [`FrameLoopController`](/api/ravia-host/frameloopcontroller/) parks the main thread inside the OS event loop (`NSApplication.nextEventMatchingMask`) whenever the UI is idle:

- **Idle state:** `0` frames rendered, `0.0%` CPU usage.
- **Wakeup triggers:** OS pointer/keyboard/scroll/IME events, window resize/DPI changes, active `UseSpring` or scroll momentum/rubber-band ticks, `.ravia` / `.razor` Hot Reload updates, or cross-thread `StateHasChanged()` / completed background image decodes via `backend.PostWakeup()`.
- **O(1) theme swap shortcut:** Pressing **T** (when no `<TextInput>` is focused) swaps `ThemePalettes.Dark` ↔ `ThemePalettes.Light` via a single GPU uniform upload without relayout.

## Next Steps

- [Live Hot Reload](/fundamentals/hot-reload/)
- [NativeAOT & memory budget](/fundamentals/native-aot/)
- [Smoke-check telemetry gates](/reference/smoke-check/)
