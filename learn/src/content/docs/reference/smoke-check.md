---
title: "Smoke-Check Telemetry Gates"
description: "Use --warmup-shader-cache, --smoke-check, and SmokeCheckOptions to verify NativeAOT startup after shader warm-up, memory footprint, idle frame count, draw calls, and 0 B GC."
---

The repository’s `make aot-check` target publishes each configured Release NativeAOT sample, warms its shader cache, then starts a new process for the smoke check.

## Running `--smoke-check`

```bash
./out/m2a/Ravia.Samples.M2a --warmup-shader-cache
./out/m2a/Ravia.Samples.M2a --smoke-check
```

`--warmup-shader-cache` pre-compiles OS Metal/GPU shader pipelines so cold shader compilation does not skew first-frame timing.

## Default Strict Gates (`SmokeCheckOptions == null`)

| Stage | Metric | Default Gate |
|---|---|---|
| **Stage 1** | GPU Swapchain Init | `< 50.00 ms` |
| **Stage 1** | Engine First Frame | `< 100.00 ms`, `draw_calls == 1` |
| **Stage 2** | Live Idle Frames (over 2,000 ms) | `== 0` |
| **Stage 2** | Idle `phys_footprint` | `< 45.0 MiB` |
| **Stage 3** | `O(1)` Theme Swap (`T` key) | `CachedThemeRedraw`, `0` relayouts, active Retina `< 55.0 MiB` |
| **Stage 4a** | Live `CAMetalLayer` Drawable Cycling (8 frames, `Immediate`) | `0 B` managed GC |
| **Stage 4b** | 120 Retina Frames Throughput + GC | `mean < 8.33 ms` and `p95 < 8.33 ms` (120 Hz budget) & **`0 B` managed GC** |

Idle memory is read after 2 seconds without rendering, because the graphics driver usually returns some memory about a second after the last frame. The active limit is higher than the idle limit because a visible window keeps a second window image while it draws, about 9 MiB at 1920×1240.

## Workload-specific smoke checks

M0 and M1 use the default limits. M2a targets 45 MiB idle and requires less than 50 MiB idle and 60 MiB active. It keeps the single draw call requirement. Only the smoke check uses these overrides.

Pass [`SmokeCheckOptions`](/api/ravia-host/smokecheckoptions/) on `WindowOptions` to configure the workload. For example, M2a2 allows for resident images and checks that the image cache can be trimmed.

[!code-csharp[Program.cs](../../../../../samples/Ravia.Samples.M2a2/Program.cs)]

| Property | Default | Purpose |
|---|---|---|
| `AwaitInitialImages` | `true` | Waits for initial off-thread image decodes to settle before idle & benchmark stages. |
| `MaxExpectedDrawCalls` | `4` | Allows `@group(1)` standalone hero batches alongside the single base/atlas UI batch. |
| `MaxIdleFootprintMiB` | `72.0` | Adjusted idle memory ceiling accounting for resident GPU textures (`M2a2` sets `86.0` at `2240×1520` Retina). |
| `MaxActiveFootprintMiB` | `80.0` | Adjusted active Retina memory ceiling (`M2a2` sets `91.0`). |
| `VerifyAggressiveImageTrim` | `true` | Calls `TrimImageCache(aggressive: true)` at the end and asserts GPU `ResidentBytes == 0`. |

## Next Steps

- [NativeAOT & memory budget](/fundamentals/native-aot/)
- [Image & GPU Texture Cache](/components/controls/image/)
