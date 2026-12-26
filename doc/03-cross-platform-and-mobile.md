# 03 — Cross-Platform Hosts, Mobile, Web & System Bridge

Ravia UI is designed as a single UI & application architecture spanning **Windows, macOS, Linux, iOS, and Android** without compromising startup speed or the ~35–45 MB memory budget.

---

## 1. Why Mobile Hardware (`iOS` & `Android`) Fits Even Better Than Desktop

1. **iOS Requires AOT Anyway:** Apple forbids JIT compilation on the App Store. Because Ravia compiles `.razor` files via Roslyn Source Generators at build time with zero runtime reflection, it pairs natively with `.NET` **`PublishAot=true` (`net11.0-ios` / `net11.0-android`)** for **~100–150 ms cold starts**.
2. **Surviving OS Background Memory Killers:** iOS (`Jetsam`) and Android (`lmkd`) aggressively terminate backgrounded apps holding 300–500 MB. Sitting at **~35–45 MB** keeps mobile apps resident in memory dramatically longer when users switch apps.
3. **Mobile Tile-Based GPUs Love Single-Pass SDF Shaders:**
   Mobile GPUs (Apple Silicon, Qualcomm Adreno, ARM Mali) use **Tile-Based Deferred Rendering (TBDR)**. Switching offscreen render targets for blurred shadows or layer masks flushes tile memory to system RAM, draining battery and dropping frames. Ravia's analytic SDF rounded rects + SDF shadows + single font atlas run in **one render pass** inside on-chip tile memory—delivering **120 Hz ProMotion** at minimal power draw.

---

## 2. Solving the 3 Mobile Boss Fights Up Front

Any framework that renders directly to Metal/Vulkan instead of using OS widgets (like Flutter) faces three mobile-specific UX challenges. Ravia addresses all three pragmatically rather than reimplementing years of OS plumbing:

### A. Text Input, Virtual Keyboard, Autocorrect & Autofill *(Single Pooled Native Overlay)*
* **The Trap:** Rendering static `<Text>` on the GPU is easy, but reimplementing iOS/Android swipe keyboards, predictive autocorrect, CJK IME composition, SMS OTP / password autofill, and the native magnifying loupe from scratch is a massive trap.
* **Ravia's Solution:** Render 100% of static UI and unfocused text fields on the GPU, **except the single currently focused `<TextInput>`**. When a user taps an input box, Ravia positions **one** pooled native `UITextField` (iOS) or `EditText` (Android) directly over that node's computed Flexbox coordinates.
  * **Cost:** Only *one* native control ever exists at a time (~0 MB memory impact).
  * **Payoff:** 100% authentic OS autocorrect, Password/Passkey Autofill, Dictation, Emoji, and native selection handles out of the box.

### B. Authentic Scroll Physics & Dynamic Safe Areas
* Plug platform-matched scroll inertia formulas (~200 lines of pure math) into `<ScrollView>`: Apple's spring/rubber-band deceleration curve on iOS/macOS, and Android's spline fling physics on Android.
* Pipe OS safe-area insets (Dynamic Island, notches, home indicator, and frame-synced sliding software keyboard height) straight into root Flexbox variables every frame.

### C. On-Demand Accessibility & `<NativeHost>` Escape Hatch
* **VoiceOver (iOS/macOS) & TalkBack (Android):** Screen readers cannot see raw GPU pixels unless backed by an accessibility tree (`UIAccessibilityElement` / `AccessibilityNodeProvider` / Windows UI Automation). Ravia maps interactive/text `FrameArena` nodes to OS accessibility nodes **lazily—materialized only when the OS reports an active screen reader**, costing **0 MB** during normal usage.
* **`<NativeHost>` View Hole-Punching (Strict Last Resort):** Interactive maps, 3D views, and charts do **not** require native OS views—they run cross-platform from a single codebase via Ravia's `<GpuViewport>` (e.g., `MapLibre Native` over `wgpu`; see [02 — Core Architecture](./02-architecture-and-rendering.md#7-extensible-gpuviewport--single-codebase-maps-maplibre)). `<NativeHost>` is reserved strictly for OS-restricted surfaces such as a live hardware Camera viewfinder, platform payment sheets, or hardware-DRM video playback, punching a transparent clip rect in the GPU quad pass synchronized to the Flexbox layout box.

---

## 3. Window Host & Native System Bridge: Why We Skip `Microsoft.Maui.Controls`

 developers often think of **".NET MAUI"** as one monolith, when in reality .NET's cross-platform stack consists of **three completely independent layers**:

1. **Raw .NET OS SDKs (`net11.0-ios`, `net11.0-android`, `net11.0-macos`):** Thin, AOT-friendly C# bindings over Apple UIKit/Metal and Android SDK/NDK. *(Keep!)*
2. **`Microsoft.Maui.Essentials` (`<UseMauiEssentials>true</UseMauiEssentials>`):** Standalone cross-platform device APIs (`SecureStorage`, `FilePicker`, `Clipboard`, `Geolocation`, `Share`, `Haptics`, permissions) usable **without** pulling in MAUI's UI framework. *(Keep on Mobile!)*
3. **`Microsoft.Maui.Controls` (`<UseMaui>true</UseMaui>`):** The heavy XAML/Handler UI framework. *(Avoid as core host!)*

### Consequences of Hosting Inside Full `Microsoft.Maui.Controls`
If a greenfield app boots `MauiApp` (`Microsoft.Maui.Controls`) just to display a full-screen GPU view:
* **+50–120 MB Baseline RAM & Slow Startup:** Loads handler registries, XAML infrastructure, Android `AppCompat`/Material bloat, and **WinUI 3 / Windows App SDK** on Windows (which alone adds ~60 MB of baseline memory and slow window creation).
* **No Linux Desktop Support:** Full MAUI has no official Linux target, whereas Ravia's GPU stack runs natively on Wayland/X11.
* **NativeAOT Trimming Friction:** Full MAUI carries significantly more trim/reflection surface area than bare OS targets.

*(Note: Ravia can still ship a tiny optional `Ravia.MauiHost` wrapper—like `SKCanvasView`—strictly so existing legacy MAUI apps can embed a 120 Hz Ravia view incrementally.)*

---

## 4. Ravia's Clean Host + Bridge Architecture

```
┌────────────────────────────────────────────────────────────────┐
│               Application (.razor + C# 15 Domain)              │
├─────────────────────────────┬──────────────────────────────────┤
│      Ravia UI Engine        │     Ravia.Bridge Interfaces      │
│  (Arena + Flexbox + GPU)    │  (IFileDialog, ISecureStore,     │
│                             │   IClipboard, INotifications...) │
├──────────────┬──────────────┼─────────────────┬────────────────┤
│ Desktop Host │ Mobile Host  │  Mobile Bridge  │ Desktop Bridge │
│ SDL3 or Raw  │ Bare iOS &   │  Standalone     │ Direct Native  │
│ Win32/Cocoa/ │ Android      │ Maui.Essentials │ [LibraryImport]│
│ Wayland      │ Surface      │ (No Controls!)  │ Win32 / Cocoa /│
│ (<30ms boot) │ (~150 LOC)   │ + C# OS SDKs    │ XDG Portals    │
└──────────────┴──────────────┴─────────────────┴────────────────┘
```

1. **Ultra-Thin Custom Window Hosts (~150–300 LOC per platform):**
   * **Desktop (`Windows`, `macOS`, `Linux`):** Target standard `net11.0` with `PublishAot=true` using **SDL3** (or raw Win32 `HWND` + Cocoa `NSWindow` + Wayland). Skipping WinUI 3 on Windows saves ~60 MB of RAM and opens the window in **< 30 ms**.
   * **Mobile (`iOS`, `Android`):** Target `net11.0-ios` and `net11.0-android` directly using a bare `UIApplicationDelegate` (`CAMetalLayer`) and bare `Activity` (`SurfaceView`). Release builds are NativeAOT on both, as on desktop; `Debug` stays on CoreCLR for Hot Reload. Measured on 2026-12-25 with a plain page of the M10 sample, which carries the 3D engine: 24.5 MiB on an iPhone 13 and 91 MiB on a Samsung SM-S936B, where graphics buffers and the driver take most of it ([numbers](benchmarks/m10-lane-f-verification.md#nativeaot-is-the-release-default-on-both-phones-2026-12-25)). `make aot-check-mobile` checks that the packages stay free of CoreCLR.
2. **AOT-Safe `Ravia.Bridge` Abstractions:**
   * Define clean, reflection-free C# interfaces (`IClipboard`, `IFileDialog`, `ISecureStore`, `IShare`, `IHaptics`, `INotifications`, `ITrayIcon`, `IMenuBar`).
   * **Mobile Implementation:** Delegate internally to standalone `<UseMauiEssentials>true</UseMauiEssentials>` + raw `UIKit`/`Android.*` bindings. Under `PublishAot=true`, unused `Essentials` classes are trimmed away completely—giving battle-tested mobile Keychain/Keystore, permissions, and sensors for kilobytes of binary size.
   * **Desktop Implementation:** Use direct `[LibraryImport]` P/Invoke calls (Win32 COM `IFileOpenDialog` / Credential Manager, macOS `NSOpenPanel` / Keychain, Linux XDG Desktop Portals via DBus), plus desktop-native capabilities MAUI lacks (system tray icons, native OS menu bars, global hotkeys, multi-window docking).

---

## 5. Phase-2 Web Strategy: `<canvas>` vs. HTML & JS Interop Guardrails

### Strategic Phasing: Desktop & Mobile First (Milestone 1)
Milestone 1 focuses **exclusively on Native Desktop & Mobile (`Ravia.Gpu`)**. Launching a `.razor` app in ~40 ms at ~35 MB RAM with 120 Hz GPU rendering and zero embedded browser/JS runtime is Ravia's core breakthrough. Web support is intentionally scoped to **Milestone 2** so browser glue never slows down or compromises the native C#/GPU architecture.

### Why `<canvas>` + WASM Alone Is Not Enough (`Ravia.WebGpu` vs. `Ravia.Web`)
Because Ravia renders via `wgpu` (the native implementation of the browser **WebGPU** standard), compiling Ravia to `.NET WebAssembly` inside an HTML `<canvas>` (**`Ravia.WebGpu`**) is technically straightforward and needs **zero DOM/JS interop**.
* **Where `Ravia.WebGpu` (`<canvas>`) excels:** Heavy workspace apps (Figma-like editors, CAD/3D studios, map command centers, internal dashboards, and live documentation playgrounds).
* **Where `<canvas>` WASM is a poor fit (the Flutter Web / Avalonia Browser lesson):** Public content websites, e-commerce, and marketing pages—due to 3–8 MB initial WASM + font payloads, lack of SEO indexing, broken native `Ctrl+F` / link context menus, and mobile browser address-bar/scroll quirks.

### Ravia's Unfair Web Advantage: Shared Primitives Over Blazor HTML (`Ravia.Web`)
Unlike Dart widget painters or XAML templates, Ravia's `.razor` primitives and Tailwind Flexbox classes map 1-to-1 onto semantic HTML/CSS—allowing a thin **`Ravia.Web`** adapter library built on top of existing Blazor WebAssembly + Tailwind CSS:

| Ravia Primitive | Native (`Ravia.Gpu` — Desktop & Mobile) | Web HTML (`Ravia.Web` — Phase 2) |
| :--- | :--- | :--- |
| `<Row>` / `<Col>` / `<Box>` | `FrameArena` Flexbox struct + SDF Quad shader | `<div class="flex ...">` + Tailwind CSS |
| `<Text>` / `<Button>` | GPU Glyph Atlas + static function pointer | `<span>` / `<button @onclick="...">` |
| `<Video>` | Zero-copy OS hardware YUV -> `wgpu` shader | Native HTML5 `<video>` |
| `<MapView>` + `<MapMarker>` | `MapLibre Native` (`wgpu`) + GPU-projected pins | **`MapLibre GL JS`** (shares identical `style.json` spec!) |

*(Compile-Time Guardrail: Ravia's Source Generator forbids raw HTML tags like `<div>` or `<table>` inside shared `.razor` views so shared components remain 100% portable between `Ravia.Gpu` and `Ravia.Web`.)*

### The JS Interop Trap on Web — And How to Prevent It
Real-world Blazor apps often suffer from heavy `IJSRuntime` interop friction in three exact areas:
1. **Synchronous Layout & Media Queries:** On `Ravia.Gpu`, reading element bounds (`Rect`) or scroll/media state is a `0 ns` synchronous struct read in C# memory. In standard Blazor, `IJSRuntime` is `async` (`InvokeAsync`) with JSON serialization—causing 1-frame popover/tooltip flicker, `async` API contagion, and severe WebSocket latency on Blazor Server.
2. **High-Frequency 60–120 Hz Loops (`<MapView>` Panning, Dragging, Virtual Scroll):** Firing per-frame JS <-> C# `IJSRuntime` callbacks to reposition 300 `<MapMarker>`s during a map pan turns 60fps interaction into a choppy slideshow.
3. **Third-Party Blazor NuGet Incompatibility:** Existing Blazor UI libraries (`MudBlazor`, `Radzen`) depend directly on `IJSRuntime` and cannot run on `Ravia.Gpu` (which has no JavaScript engine)—meaning Ravia must own its core primitive set cleanly.

#### Architectural Guardrails for `Ravia.Web` (Milestone 2)
* **Zero `IJSRuntime` in Application Code:** App code only talks to Ravia components and `Ravia.Bridge` C# interfaces; browser interop is strictly encapsulated inside `Ravia.Web`.
* **Target Client WASM (`net11.0-browser`) with `[JSImport]`, Never Blazor Server:** Use compile-time source-generated `[JSImport]` / `[JSExport]` bindings for fast, synchronous, zero-JSON calls within the browser thread.
* **Keep 60fps Visual Tracking on the Browser Side:** Pass declarative data across the C#->JS boundary *once* when state changes rather than every animation frame. For example, `ravia-map.js` hands marker coordinates to `maplibre-gl.js` so markers track panning inside the browser's own `requestAnimationFrame` loop (calling back into C# only on click/selection), and `<Popover>`/`<Tooltip>` use native **CSS Anchor Positioning** rather than C# measuring DOM rects via JS.

