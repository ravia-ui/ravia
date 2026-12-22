---
title: "Live Diagnostics, Remote E2E & MCP (Ravia.Diagnostics)"
description: "Debug-only loopback WebSocket JSON-RPC 2.0 agent (ws://127.0.0.1:5921), compile-time .ravia SourceMap & reflection-free InspectState(), live Tailwind StyleOverride tweaking, zero-GC GPU Box-Model & Tap-to-Pick overlay, RaviaRemoteDriver : IRaviaDriver live E2E automation, mobile CI permission helpers, and BOM-free MCP server."
---

`Ravia.Diagnostics` turns any running Desktop, iOS Simulator, or Android Emulator Ravia UI application into an inspectable, automatable target over a loopback-only JSON-RPC 2.0 WebSocket (`ws://127.0.0.1:5921/`), with **0 B steady-state GC overhead when detached** and **0 B footprint in standard `Release` NativeAOT builds**.

## Zero-Overhead `Debug` Attachment & `Release` Stripping

- **Automatic in `Debug`:** Referencing `Ravia.Diagnostics` (including its `buildTransitive/Ravia.Diagnostics.targets`) automatically registers the loopback listener in `Debug` executables and mobile heads (`'$(IsTestProject)' != 'true'`). If default port `5921` is already bound by another debug session (for example, Desktop + iOS Simulator running side by side), `RaviaDiagnosticsAgent` tries sequential discovery ports `5922..5925` before falling back to an OS-assigned ephemeral loopback port (`127.0.0.1:0`) and prints the bound `ws://127.0.0.1:<port>/` URL to `stderr`.
- **Stripped to `0 B` in `Release`:** Standard `Release` builds set the trimmable feature switch `Ravia.Diagnostics.IsSupported = false`, allowing NativeAOT ILC to constant-fold and strip all diagnostics hooks cleanly.
- **Opt-in `Release` NativeAOT E2E builds:** Pass `-p:EnableRaviaDiagnostics=true` (`RAVIA_DIAGNOSTICS`) when publishing an E2E verification build to retain `SourceMap`, `InspectState()`, and the loopback agent under full `PublishAot=true`.
- **Loopback & CSWSH security:** The listener binds strictly to `127.0.0.1` and rejects browser-originated HTTP Upgrade requests carrying an `Origin` header (`403 Forbidden`) unless an explicit bearer token (`RAVIA_DIAGNOSTICS_TOKEN` / `DiagnosticsAuthToken`) matches.

## Opt-In Zero-GC Server-Push Events & IDE Live Inspectors

To power native Live Visual Tree & Property Explorer tool windows in JetBrains Rider and VS Code ([IDE Tooling](/fundamentals/ide-tooling/)) without adding overhead to pull-based E2E drivers, `RaviaDiagnosticsAgent` supports opt-in JSON-RPC 2.0 server-push subscriptions:

- **`diagnostics.subscribe` / `diagnostics.unsubscribe`:** Opt-in per client (bypassing `_rpcLock` so active gestures never block IDE subscription changes). Supports `frameThrottleMs` (`16..1000`, default `100`) and `includeHoverPick`.
- **`diagnostics.frameUpdated`:** Coalesced post-commit frame telemetry (`frameSequence`, `totalPresentedFrames`, `fullRenderCount`, `cachedRedrawCount`, `nodeCount`, `lastFrameCpuMs`, `lastFrameAllocatedBytes`, `isDirty`, `hasActiveAnimations`, and monotonic `treeVersion` that bumps on full renders / node-count changes without falsely firing on `O(1)` cached theme redraws).
- **`diagnostics.nodePicked`:** Pushed immediately when clicking an element in `PickMode` (`locked: true`, carrying `(nodeIndex, componentId, stableKey)` and zero-GC resolved `.ravia` `Source`), with optional throttled hover pushes (`locked: false`).
- **`diagnostics.styleOverrideChanged` & `diagnostics.listActiveOverrides`:** Broadcasts full-replacement per-element `StyleOverridePatch` updates (including individual `PaddingTop/Right/Bottom/Left` and `MarginTop/Right/Bottom/Left` edges, `ComputedStyle` in `diagnostics.inspectElement`, and `DisplayNone` inspection/unhiding) and prunes overrides automatically when components unmount.
- **Zero-GC & `0.0%` idle CPU guarantee:** UI-thread `OnAfterFrame` and `InterceptPointerEvent` stage primitive snapshots through wait-free `Interlocked` seqlocks and signal a lazily-started background publisher thread (`0 B` UI-thread GC even with active subscribers; `0.0%` idle CPU when idle). On the client side, `RaviaRemoteDriver` dispatches push notifications (`FrameUpdated`, `NodePicked`, `StyleOverrideChanged`) through a dedicated FIFO `Channel`, allowing handlers to invoke `InspectElementAsync` without deadlocking `ReceiveLoopAsync`.
- **Physical iOS USB tunneling (`IosTunnelHelper` & `ravia devices tunnel-ios`):** Parallel bounded discovery (`xcrun devicectl` with `idevice_id -l` fallback) and managed `iproxy` USB TCP forwarding alongside `MobileDiagnosticsHelper.ForwardAndroidPortAsync`.

## Live-App E2E (`RaviaRemoteDriver : IRaviaDriver`) & Mobile CI Helpers

`RaviaRemoteDriver` implements the exact same `IRaviaDriver` interface as headless [`RaviaTestHost`](/fundamentals/testing/)—with zero Playwright, Appium, Patrol, or XCUITest dependencies. Before launching mobile E2E runs in CI, use `MobileDiagnosticsHelper` (`ProcessStartInfo.ArgumentList`, zero shell interpolation) to pre-grant OS permissions and forward Android's loopback port:

[!code-csharp[M4d1DiagnosticsSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/M4d1DiagnosticsSnippets.cs)]

## Compile-Time `SourceMap`, `InspectState()` & Live Tailwind Tweaking

Under `DEBUG || RAVIA_DIAGNOSTICS`, `Ravia.Compiler` emits two reflection-free overrides on `.ravia` components:

1. **`TryResolveSourceLocation` (`SourceMap`):** Maps every `.ravia` primitive (including `@foreach` / `@key` / `RenderFragment` elements) and parent instantiation call-sites of C#-authored `Ravia.Controls` (`<Select>`, `<Switch>`, `<Slider>`, `<Dialog>`, etc.) back to `(FilePath, Line, Column, TagName, RawClass)`.
2. **`InspectState(IDiagnosticsStateSink)`:** Serializes `[Parameter]`, `[CascadingParameter]`, and `@code` / code-behind properties and fields without reflection, pre-masking `*Password*` / `*Secret*` / `*Token*` members as `"••••••••"` without invoking getters and catching throwing computed properties safely.
3. **Live `StyleOverride` hot-tweaking:** `SetStyleOverrideAsync` applies Tailwind utility tokens (`px-*`, `py-*`, `gap-*`, `rounded-*`, `bg-*`, `text-*`, `opacity-*`, `grid-cols-*`, etc.) onto any mounted `(ComponentId, StableKey)`—including composite `<ScrollView>`, `<TextInput>`, and `<TextArea>` inner slots—and `ClearStyleOverridesAsync()` restores compiled styles cleanly across memoized subtrees.

## Zero-GC In-Engine GPU Box-Model & Tap-to-Pick Overlay (`F12`)

Press **`F12`** on desktop (or **`Shift+F12`** to toggle subtree memoization cache-hit outlines, or call `driver.SetOverlayOptionsAsync(...)` remotely) to activate the single-pass `OverlayPortal`:

- **Box-Model bands & source callout:** Draws Margin (coral), Border (amber), Padding (green), and Content (blue) bands plus a `<Tag> W×H · file.ravia:line` badge (including `<Canvas>` badges for `ElementKind.Canvas`) formatted directly into `FrameArena` via `ArenaInterpolatedStringHandler` (**`0 B` steady-state GC**).
- **Cross-boundary owner & duplicate-target inspection:** `diagnostics.inspectElement` reports `Element.EventSlotId` alongside cross-boundary `OwnerComponentId`, `OwnerStableKey`, and `OwnerEventSlotId` (matching topmost/`NodeIndex` resolution in `RaviaTestHost`), and `diagnostics.getDuplicateTarget` (`remoteDriver.GetDuplicateTargetAsync()`) surfaces colliding `(ComponentId, StableKey)` targets on live apps.
- **Tap-to-Pick (`HitTester.HitTestAnyVisibleNode`):** Highlights any visible container, text, icon, or control under the pointer (`0 B` GC) and locks selection on click.
- **Arena checkpoint isolation:** `FrameLoopController` snapshots and restores `FrameArena` immediately after `RenderFrame`, ensuring ping-pong subtree memoization, `GetTreeAsync()`, VoiceOver/TalkBack, and `VisualLinter` observe a 100% untouched scene tree.

## Thin MCP Server (`RaviaDiagnosticsMcpServer`)

`RaviaDiagnosticsMcpServer` bridges AI coding agents (Claude Code, Cursor, VS Code, Gemini CLI) to `ws://127.0.0.1:5921/` over BOM-free stdio (`\n` and `Content-Length:` auto-detected), exposing 7 tools:

| Tool | Purpose |
|---|---|
| `screenshot` | Captures live window / simulator `Rgba8Unorm` PNG (temporarily unsuppressing focused mobile `<TextInput>` GPU glyphs). |
| `inspect_tree` | Returns compact NativeAOT Layout Geometry JSON for the current frame. |
| `inspect_element` | Resolves `.ravia` file/line/col `SourceMap`, raw `Class`, box-model edges, and reflection-free `ComponentState`. |
| `tweak_style` | Applies or resets live Tailwind utility classes / `StyleOverridePatch` tweaks without recompiling. |
| `interact` | Performs `tap`, `doubleTap`, `longPress`, `contextMenu`, `drag`, `enterText`, `sendKey`, `back`, `setTheme`, or `waitSettled`. |
| `get_runtime_errors` | Returns unhandled synchronous `DispatchEvent` and async `RunAsync` / UI exceptions. |
| `export_e2e_test` | Generates a C#-escaped xUnit `IRaviaDriver` E2E test from recorded steps. |
