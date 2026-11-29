---
title: "Smoke-Check Telemetry Gates"
description: "Use --warmup-shader-cache, --smoke-check, and SmokeCheckOptions to verify NativeAOT cold start, memory footprint, 0% idle CPU, draw calls, and 0 B GC."
---

Every Ravia UI app built on [`RaviaApp`](/api/ravia-host/raviaapp/) supports built-in deterministic telemetry verification via `--warmup-shader-cache` and `--smoke-check`. The repository's `make aot-check` target publishes and runs these gates on every Release NativeAOT sample.

## Running `--smoke-check`

```bash
./out/m2a/Ravia.Samples.M2a --warmup-shader-cache
./out/m2a/Ravia.Samples.M2a --smoke-check
```

`--warmup-shader-cache` pre-compiles OS Metal/GPU shader pipelines so cold shader compilation does not skew first-frame timing.

## Default Strict Gates (`SmokeCheckOptions == null`)

| Stage | Metric | Default Gate |
|---|---|---|
| **Stage 1** | GPU Swapchain Init | `< 30.00 ms` |
| **Stage 1** | Engine First Frame | `< 100.00 ms`, `draw_calls == 1` |
| **Stage 2** | Live Idle Frames (over 1,200 ms) | `== 0` (verifies `0.0%` idle CPU) |
| **Stage 2** | Idle `phys_footprint` | `< 35.0 MiB` |
| **Stage 3** | `O(1)` Theme Swap (`T` key) | `CachedThemeRedraw`, `0` relayouts, active Retina `< 45.0 MiB` |
| **Stage 4a** | Live `CAMetalLayer` Drawable Cycling (8 frames, `Immediate`) | `0 B` managed GC |
| **Stage 4b** | 120 Retina Frames Throughput + GC | `mean < 8.33 ms` (120 Hz budget) & **`0 B` managed GC** |

## Customizing for Image-Populated Apps (`SmokeCheckOptions`)

Apps that render resident `<Image>` textures (shelf atlas + standalone hero banners) can pass [`SmokeCheckOptions`](/api/ravia-host/smokecheckoptions/) on `WindowOptions` without loosening the strict default gates for `M0`–`M2a` apps:

[!code-csharp[Program.cs](../../../../../samples/Ravia.Samples.M2a2/Program.cs)]

| Property | Default | Purpose |
|---|---|---|
| `AwaitInitialImages` | `true` | Waits for initial off-thread image decodes to settle before idle & benchmark stages. |
| `MaxExpectedDrawCalls` | `4` | Allows `@group(1)` standalone hero batches alongside the single base/atlas UI batch. |
| `MaxIdleFootprintMiB` | `72.0` | Adjusted idle memory ceiling accounting for resident GPU textures (`M2a2` sets `80.0` at `2240×1520` Retina). |
| `MaxActiveFootprintMiB` | `80.0` | Adjusted active Retina memory ceiling (`M2a2` sets `85.0`). |
| `VerifyAggressiveImageTrim` | `true` | Calls `TrimImageCache(aggressive: true)` at the end and asserts GPU `ResidentBytes == 0`. |

## Next Steps

- [NativeAOT & memory budget](/fundamentals/native-aot/)
- [Image & GPU Texture Cache](/components/controls/image/)
