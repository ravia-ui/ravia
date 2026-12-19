# Milestone 14 — `SW3` Software Rendering Benchmark & `SW4` Size Report

> **Date (UTC):** 2026-12-19  
> **Host Hardware:** Apple Silicon (`macOS 27.2.1`, `Arm64`, Release C# + Release Rust `libravia_native`)  
> **Scene:** `M14SharedFormScene` (`samples/Ravia.Samples.M14/Shared/M14SharedFormScene.ravia` — rounded cards, borders, text, `<TextInput>`, `<Image>`, 1,000-row `<Virtualize>` inside `<ScrollView>`, pinned `RaviaGoldenFont`)  
> **Repro Commands:**
> - 3×3 Headless Release Matrix (`Warmup=5`, `Measured=30`, `ColdStart=3`, `IdleChecks=5`):
>   `RAVIA_M14_SW3_REPORT_DIR=/tmp/sw3 dotnet test tests/Ravia.Tests/Ravia.Tests.csproj -c Release --filter MF2_LiveTinySkia_Sw3Benchmark_BudgetsAndZeroGc`
> - Live NativeAOT macOS Metal vs. CPU Window (`1920x1240@2x` Retina):
>   `make aot-check` (`Ravia.Samples.M14 --smoke-check` and `--renderer=software --tab=shared --smoke-check`)
> - Desktop Opt-Out (`-p:RaviaEnableSoftwareRenderer=false`) & `SW4` Symbol/Size Audit:
>   `make check-software-optout` and `make pack`

---

## 1. Executive Summary (`SW3` & `SW4` Verdicts)

| Budget / Gate | Requirement | Measured Result | Verdict |
|---|---|---|---|
| `SW3` Interactive `1x` Frame Time (`960x620@1x`) | `p95 <= 33.3 ms` (`>= 30 fps`) | `0.25 ms` (Static), `0.74 ms` (Typing), `3.56 ms` (1,000-row Scroll) | **PASS** (9.4×–133× headroom) |
| `SW3` Steady-State Managed Render GC | `0 B` across all 3×3 cells + live window | `0 B` across all 9 CPU cells, 9 GPU cells, and live 24-frame CPU window | **PASS** |
| `SW3` Idle CPU / Idle Submissions | `0` idle frames | `0` idle frames across all 18 matrix cells + live 500 ms CPU window | **PASS** |
| `SW3` Active CPU Pixel Buffer Budget | `<= 2` active buffers, `<= 64.0 MiB` at `4K` | `2` buffers (`4.54 MiB` @ 1x, `18.16 MiB` @ 2x, `63.28 MiB` @ 4K) | **PASS** |
| `SW3` Bounded CPU Image Cache | `<= 48.0 MiB` (`50,331,648 B`) | `0.06 MiB` (`65,536 B`) steady-state; aggressive trim PASS | **PASS** |
| `SW4` Desktop Binary Size Impact | Minimal opt-out delta; default enabled on desktop | `+113.0 KiB` (`+0.94%`) on linked Release NativeAOT `Ravia.Samples.M14` | **PASS** |
| `SW4` Mobile Binary Overhead | `0` `ravia_native::software::` symbols on iOS & Android | `0` symbols across `ios-arm64`, `iossimulator-arm64`, and `android-arm64` | **PASS** |

---

## 2. Full `SW3` 3×3 Matrix — Built-In CPU (`tiny-skia`, `SoftwareOnly`)

*Note: Headless `M14BenchmarkHarness` CPU timings transparently include `TestFrameRenderer`'s `CopyRgba8Straight` readback copy into a reusable unmanaged slab (`IncludesHeadlessReadbackCopy = true`), representing a conservative upper bound versus native `MacOsCpuBitmapPresenter` (`BGRA8` direct presentation).*

| Resolution | Workload | Backend | Wgpu | Cold (ms) | p50 (ms) | p95 (ms) | Max (ms) | Buffers | Buf MiB | Cache MiB | Working Set (MiB) | Idle | Render GC (B) | Workload GC (B)* | Verdict |
|---|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|
| `960x620@1x` * | `StaticForm` | `BuiltInCpu` | no | 9.78 | 0.23 | 0.25 | 0.35 | 2 | 4.54 | 0.06 | 165.52 | 0 | 0 | 0 | **PASS** |
| `960x620@1x` * | `InteractiveTyping` | `BuiltInCpu` | no | 9.78 | 0.67 | 0.74 | 0.80 | 2 | 4.54 | 0.06 | 165.81 | 0 | 0 | 2,160 | **PASS** |
| `960x620@1x` * | `VirtualizedScroll1000` | `BuiltInCpu` | no | 9.78 | 3.39 | 3.56 | 3.65 | 2 | 4.54 | 0.06 | 166.06 | 0 | 0 | 0 | **PASS** |
| `1920x1240@2x` | `StaticForm` | `BuiltInCpu` | no | 15.99 | 0.84 | 0.88 | 0.91 | 2 | 18.16 | 0.06 | 215.16 | 0 | 0 | 0 | **PASS** |
| `1920x1240@2x` | `InteractiveTyping` | `BuiltInCpu` | no | 15.99 | 1.86 | 2.04 | 2.06 | 2 | 18.16 | 0.06 | 215.44 | 0 | 0 | 2,160 | **PASS** |
| `1920x1240@2x` | `VirtualizedScroll1000` | `BuiltInCpu` | no | 15.99 | 11.64 | 12.30 | 12.44 | 2 | 18.16 | 0.06 | 218.50 | 0 | 0 | 0 | **PASS** |
| `3840x2160@1x` | `StaticForm` | `BuiltInCpu` | no | 57.13 | 2.94 | 7.13 | 15.23 | 2 | 63.28 | 0.06 | 367.88 | 0 | 0 | 0 | **PASS** |
| `3840x2160@1x` | `InteractiveTyping` | `BuiltInCpu` | no | 57.13 | 3.79 | 3.99 | 3.99 | 2 | 63.28 | 0.06 | 367.98 | 0 | 0 | 2,160 | **PASS** |
| `3840x2160@1x` | `VirtualizedScroll1000` | `BuiltInCpu` | no | 57.13 | 47.28 | 48.38 | 49.63 | 2 | 63.28 | 0.06 | 368.14 | 0 | 0 | 0 | **PASS** |

*\* `Workload GC (B)` reflects `InteractiveTyping`'s test-driver string-snapshot bookkeeping inside the xUnit runner (identical `2,160 B` on both CPU and Metal GPU); `SteadyStateRenderAllocBytes` (`Render GC (B)`) is strictly **`0 B`** across all 9 CPU cells. Working Set figures above are measured inside the full xUnit `dotnet test` JIT process (see §4 for standalone NativeAOT `phys_footprint`).*

---

## 3. Full `SW3` 3×3 Matrix — Hardware GPU Baseline (`wgpu` Metal, `HardwareOnly`)

| Resolution | Workload | Backend | Wgpu | Cold (ms) | p50 (ms) | p95 (ms) | Max (ms) | Buffers | Buf MiB | Cache MiB | Working Set (MiB) | Idle | Render GC (B) | Workload GC (B) | Verdict |
|---|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|
| `960x620@1x` * | `StaticForm` | `HardwareGpu` | yes | 22.66 | 1.30 | 1.39 | 2.43 | 0 | 0.00 | 4.00 | 385.31 | 0 | 0 | 0 | **PASS** |
| `960x620@1x` * | `InteractiveTyping` | `HardwareGpu` | yes | 22.66 | 1.42 | 2.52 | 2.61 | 0 | 0.00 | 4.00 | 385.38 | 0 | 0 | 2,160 | **PASS** |
| `960x620@1x` * | `VirtualizedScroll1000` | `HardwareGpu` | yes | 22.66 | 1.41 | 1.60 | 2.54 | 0 | 0.00 | 4.00 | 385.89 | 0 | 0 | 0 | **PASS** |
| `1920x1240@2x` | `StaticForm` | `HardwareGpu` | yes | 26.59 | 2.67 | 3.79 | 3.87 | 0 | 0.00 | 4.00 | 410.98 | 0 | 0 | 0 | **PASS** |
| `1920x1240@2x` | `InteractiveTyping` | `HardwareGpu` | yes | 26.59 | 2.86 | 4.12 | 4.13 | 0 | 0.00 | 4.00 | 411.12 | 0 | 0 | 2,160 | **PASS** |
| `1920x1240@2x` | `VirtualizedScroll1000` | `HardwareGpu` | yes | 26.59 | 2.87 | 4.15 | 4.26 | 0 | 0.00 | 4.00 | 411.17 | 0 | 0 | 0 | **PASS** |
| `3840x2160@1x` | `StaticForm` | `HardwareGpu` | yes | 37.47 | 7.76 | 9.06 | 9.07 | 0 | 0.00 | 4.00 | 497.39 | 0 | 0 | 0 | **PASS** |
| `3840x2160@1x` | `InteractiveTyping` | `HardwareGpu` | yes | 37.47 | 8.23 | 9.38 | 10.50 | 0 | 0.00 | 4.00 | 497.52 | 0 | 0 | 2,160 | **PASS** |
| `3840x2160@1x` | `VirtualizedScroll1000` | `HardwareGpu` | yes | 37.47 | 8.30 | 9.52 | 9.60 | 0 | 0.00 | 4.00 | 497.56 | 0 | 0 | 0 | **PASS** |

*Takeaways comparing headless CPU vs. Metal GPU:*
- **Cold start (1x & 2x):** `BuiltInCpu` starts **2.3× faster** at `960x620@1x` (`9.78 ms` vs. `22.66 ms`) and **1.7× faster** at `1920x1240@2x` (`15.99 ms` vs. `26.59 ms`) because it bypasses `wgpu` adapter/device/pipeline creation completely (`WgpuInitialized = false`).
- **4K scroll scaling:** `HardwareGpu` dominates full-viewport 4K scrolling (`9.52 ms` vs. `48.38 ms` p95), while `BuiltInCpu` stays well within the `64.0 MiB` 4K buffer cap (`63.28 MiB`, 2 buffers) and maintains `> 80 fps` (`12.30 ms` p95) at Retina `1920x1240@2x`.

---

## 4. Live Release NativeAOT macOS Window Comparison (`Ravia.Samples.M14`, Retina `1920x1240@2x`)

Measured directly from the published standalone Release NativeAOT executable (`samples/Ravia.Samples.M14/bin/Release/aot-publish/Ravia.Samples.M14`):

| Metric | Live Metal GPU (`--smoke-check`) | Live Built-In CPU (`--renderer=software --tab=shared --smoke-check`) |
|---|---|---|
| Active Backend | `HardwareGpu` (`MetalWindow`, `CAMetalLayer`) | `BuiltInCpu` (`MacOsCpuWindow`, plain `CALayer`, `HasMetalLayer=False`, `WgpuInitialized=False`) |
| Active Capabilities | Full Metal GPU | `RenderCapabilities.None` (`0x0`) |
| Renderer / Swapchain Init | `14.54 ms` | `0.37 ms` |
| Engine First Frame | `24.95 ms` (`draw_calls=1`, `instances=349`, `glyphs=326`) | `17.84 ms` (`draw_calls=71`, `instances=375`, `glyphs=334`) |
| Warm Retina Frame Time (`1920x1240`) | `mean=2.648 ms`, `p95=3.593 ms` (120 frames) | `mean=8.988 ms`, `p95=9.291 ms` (24 frames) |
| Steady-State Managed GC | `0 B` | `0 B` |
| Idle Frame Submissions | `0` (over `1,200 ms`) | `0` (over `500 ms`) |
| Theme Swap (`SW2`) | `PASS` (`O(1)` GPU redraw) | `PASS` (clean `FullRender`) |
| Standalone `phys_footprint` | `52.80 MiB` idle / `52.77 MiB` active | `76.13 MiB` active (includes 2 Retina `BGRA8` buffers + `CALayer` backing) |
| Bounded Image Cache | `4.00 MiB` / `48.00 MiB` (`trim=PASS`) | `0.06 MiB` (`65,536 B`) / `48.00 MiB` (`trim=PASS`) |

---

## 5. `SW4` Binary & Package Size Impact (Default Desktop vs. Opt-Out vs. Mobile)

Because `ravia_native` already links `tiny-skia` for `<SvgImage>` (`resvg`) and `<Canvas>`, enabling the desktop `software-renderer` Cargo feature adds only the minimal `ravia_native::software::*` rasterizer & cache glue:

| Artifact (`osx-arm64` Release) | Default (`RaviaEnableSoftwareRenderer=true`) | Opt-Out (`RaviaEnableSoftwareRenderer=false`) | Delta |
|---|---:|---:|---:|
| `libravia_native.a` (NativeAOT staticlib) | `20,047,512 B` (`19.12 MiB`) | `19,888,472 B` (`18.97 MiB`) | `+159,040 B` (`+155.3 KiB`, `+0.80%`) |
| `libravia_native.dylib` (Desktop JIT cdylib) | `9,550,912 B` (`9.11 MiB`) | `9,427,136 B` (`8.99 MiB`) | `+123,776 B` (`+120.9 KiB`, `+1.31%`) |
| `Ravia.Samples.M14` (Linked NativeAOT exe) | `12,468,416 B` (`11.89 MiB`) | `12,352,704 B` (`11.78 MiB`) | `+115,712 B` (`+113.0 KiB`, `+0.94%`) |

### `SW4` Symbol-Table Audit (Enforced in `tools/pack-nuget.sh` & `make check-software-optout`)

| Target Artifact | Exported `ravia_software_create` C-ABI Stub (`nm -g` / `llvm-nm -gD`) | Full-Table `ravia_native::software::` Symbols (`nm` / `llvm-nm`) | Policy |
|---|---|---|---|
| `Ravia.Native.osx-arm64` (`libravia_native.a`) | Present (`1`) | Present (`> 0`) | Desktop default enabled (`SW4`) |
| Desktop Opt-Out (`native/target/no-software/release/libravia_native.a`) | Present (`1`, returns `Unsupported`) | **`0`** | Source opt-out verified (`make check-software-optout`) |
| `Ravia.Native.ios` (`ios-arm64` & `iossimulator-arm64`) | Present (`1`, returns `Unsupported`) | **`0`** | Omitted from mobile builds (`SW4`) |
| `Ravia.Native.android-arm64` (`arm64-v8a/libravia_native.so`) | Present (`1`, returns `Unsupported`) | **`0`** | Omitted from mobile builds (`SW4`) |
