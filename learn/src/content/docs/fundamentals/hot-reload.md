---
title: "Live Hot Reload"
description: "Edit .ravia (or .razor) markup, Tailwind Class tokens, and .ravia.cs code-behind live across Desktop, iOS Simulator, and Android Emulator without restarting your Ravia UI window."
---

Ravia UI supports live .NET Hot Reload (`dotnet watch`, JetBrains Rider, and VS Code) across **Desktop (`net11.0`)**, **iOS Simulator (`net11.0-ios`)**, and **Android Emulator (`net11.0-android`)**—updating `.ravia` / `.razor` markup, Tailwind classes, and `.ravia.cs` code-behind while preserving live component state, focus, and scroll offsets.

## Running with Hot Reload

### Desktop (`net11.0`)

```bash
dotnet watch --project MyApp/MyApp.csproj -f net11.0
```

### iOS Simulator (`net11.0-ios`)

On `.NET 11` CoreCLR iOS, Hot Reload works out of the box in `Debug` (and when running on Mono with `UseMonoRuntime=true`, `Ravia.App` automatically enables `<UseInterpreter>true</UseInterpreter>` in `Debug` while keeping `Release` builds 100% NativeAOT):

```bash
dotnet build -t:Run -f net11.0-ios MyApp/MyApp.csproj
# Or start with dotnet watch / Rider Debug F5 targeting an iOS Simulator
dotnet watch --project MyApp/MyApp.csproj -f net11.0-ios
```

### Android Emulator (`net11.0-android`)

Start a hardware-accelerated Vulkan emulator (`make android-emu` or Android Studio Device Manager), then launch in `Debug` with standard `.NET 11` Android FastDeploy / Hot Reload defaults:

```bash
dotnet watch --project MyApp/MyApp.csproj -f net11.0-android
```

## How Ravia Delivers Hot Reload Across Desktop & Mobile

When you save a `.ravia` / `.razor` or `.ravia.cs` file in `Debug`:

1. Roslyn incrementally re-runs `Ravia.Compiler` and regenerates only the edited `.ravia.g.cs` file.
2. .NET applies the EnC (Edit-and-Continue) metadata delta and invokes Ravia's `[MetadataUpdateHandler(typeof(RaviaHotReloadHandler))]` hook.
3. [`RaviaHotReloadRegistry`](/api/ravia/raviahotreloadregistry/) increments `UpdateCount`, queues the updated types onto every registered [`ComponentHost`](/api/ravia/componenthost/), and notifies opt-in `HotReloadApplied` observers outside the registry lock.
4. The active host wakes its demand-driven UI loop without blocking the metadata-update thread:
   - **macOS Desktop:** posts a single coalesced OS wakeup to the AppKit run loop.
   - **iOS (`IosRaviaAppDelegate`):** dispatches non-blocking `BeginInvokeOnMainThread` (never synchronous `InvokeOnMainThread`, preventing EnC deadlocks) and wakes `CADisplayLink` only while foregrounded and dirty.
   - **Android (`AndroidRaviaActivity`):** dispatches a guarded `RunOnUiThread` wakeup that skips `Choreographer` when `IsDestroyed`, backgrounded, or `SurfaceDestroyed`.
5. If a Hot Reload edit arrives while a mobile app is **backgrounded** or its Android Vulkan surface is **detached**, the pending update stays queued on `ComponentHost` at **`0.0%` background CPU** and renders automatically on foreground/surface resume—incrementing `ComponentHost.HotReloadGeneration` while preserving live instance fields and returning to **`0 B` steady-state GC**.

## Why Ravia Generated Code Is Hot Reload Safe

Certain C# patterns cause .NET Edit-and-Continue "rude edits" that force an app restart. `Ravia.Compiler` is engineered specifically to avoid them:

- **Static style factory methods (no `static readonly Style` fields):** Editing a Tailwind `Class="..."` string only changes the body of a `private static Style Style_N0_Base()` method—which EnC updates cleanly without field layout changes, and constant-folds under `Release` NativeAOT.
- **Zero anonymous closures in `DispatchEvent`:** Event handlers lower to an integer-indexed `switch (slotId)` statement (including single-argument captured-key lambdas), preventing compiler-generated `<>c__DisplayClass` renumbering rude edits and per-frame closure allocations.
- **Ancestor memoization propagation:** Updating a nested child component propagates dirty invalidation up through memoized parent slices automatically, so only the affected branch re-renders while sibling state stays intact.
- **Live `EventSlotId` tracking:** Controls such as `<Image>` and `<TextInput>` update their `EventSlotId` in-place during `Render` so renumbering handlers during Hot Reload never dispatches events to the wrong slot.

:::caution[Important]
Hot Reload is a development-time JIT/interpreter workflow (`Debug` configuration). `Release` builds compile ahead-of-time (`PublishAot=true` on desktop, Android and iPhone; `dotnet build` for iPhone and the Simulator stays on CoreCLR) with `MetadataUpdater.IsSupported == false` and zero Hot Reload overhead.
:::

## Next Steps

- [Events, focus & keyboard navigation](/components/events-and-focus/)
- [Compiler diagnostics (`RAV`)](/reference/compiler-diagnostics/)
- [Live Diagnostics, Remote E2E & MCP](/fundamentals/diagnostics-and-live-e2e/)
