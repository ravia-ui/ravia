---
title: "Unified Dev Loop & Stateful Hot Reload (`ravia run --watch`)"
description: "Build, deploy, tunnel diagnostics, stream logs, and apply sub-25 ms stateful Hot Reload across macOS desktop, iOS Simulator, physical iOS USB, Android Emulator/USB, and Browser WebAssembly with a single `ravia run` command."
---

Ravia UI's **`ravia run`** command unifies the developer inner loop across **macOS desktop, iOS Simulator, physical iOS USB, Android Emulator/USB, and Browser WebAssembly (`Ravia.Web` / `Ravia.WebGpu`)** with automatic loopback/USB/ADB diagnostics tunneling, real-time log streaming, stateful Hot Reload, and non-polling interactive terminal controls.

---

## 1. Quick Start

```bash
# macOS desktop with dotnet watch stateful Hot Reload + interactive keys
ravia run samples/Ravia.Samples.M3a --watch

# iOS Simulator (auto-boots + waits via simctl bootstatus -b, host-arch RID)
ravia run MyApp/MyApp.csproj -t ios --device "iPhone 16 Pro" --watch

# Physical iOS USB device (devicectl install/launch + iproxy hostPort -> 5921)
ravia run MyApp/MyApp.csproj -t ios --device usb --watch

# Android Emulator / USB (adb forward hostPort -> 5921 + bounded logcat -T 1)
ravia run MyApp/MyApp.csproj -t android --device emulator-5554 --watch

# Browser WebAssembly (Microsoft.NET.Sdk.WebAssembly, tunnelMode: "none")
ravia run samples/Ravia.Samples.M7d.Web.Browser -t web --watch

# Inspect resolved commands and watch roots as JSON without spawning build/launch tools
ravia run samples/Ravia.Samples.M3a -t macos --watch --dry-run --json
```

---

## 2. Target Resolution & Device Selection

`ravia run` resolves single-project multi-TFM apps (`net11.0;net11.0-ios;net11.0-android`), split-project apps (`.Desktop`, `.iOS`, `.Android`, `.Web`, `.Shared`), standalone macOS projects, `.slnx` solutions, and `.NET 11` Browser WASM projects (`Microsoft.NET.Sdk.WebAssembly` / `browser-wasm`) automatically:

| Target | Build & Launch Pipeline | Diagnostics Tunnel |
|---|---|---|
| `macos` | `dotnet watch --non-interactive run` (`--watch`) or `dotnet run` | Direct loopback `127.0.0.1:<hostPort>` (`RAVIA_DIAGNOSTICS_PORT`) |
| `ios` (Simulator) | `dotnet build -r iossimulator-<arm64\|x64>` → `simctl boot` + `bootstatus -b` → `simctl install` → `simctl launch --terminate-running-process` | Loopback `127.0.0.1:<hostPort>` (`SIMCTL_CHILD_RAVIA_DIAGNOSTICS_PORT`) |
| `ios` (Physical USB) | `dotnet build -r ios-arm64` (with `-c Release`: `dotnet publish`, so the app is NativeAOT) → `devicectl device install app` → `devicectl device process launch --terminate-existing` | `iproxy <hostPort>:5921 -u <udid>` (`DEVICECTL_CHILD_RAVIA_DIAGNOSTICS_PORT=5921`) |
| `android` | `dotnet build -t:Install -p:AdbTarget=-s <serial>` → `adb shell monkey` → `adb logcat -T 1` | `adb -s <serial> forward tcp:<hostPort> tcp:5921` (always removed in `finally`) |
| `web` | `dotnet watch --non-interactive run` or `dotnet run` on the WASM project | `none` (`diagnosticsPort: null`) |

> **Port Collision Protection:** When `--port` is omitted, `ravia run` probes `127.0.0.1:5921..5930` to pick an open host port so concurrent desktop and mobile sessions never collide. Passing `-c Release` automatically implies `--no-tunnel` so Release NativeAOT binaries remain 100% production-identical. The iOS Simulator is the exception: the SDK cannot publish for it, so a Release run there uses CoreCLR.

---

## 3. Sub-25 ms `.ravia` Style Hot-Patching & Stateful Hot Reload

When running mobile targets with `--watch`:

1. **Fast Path (`< 25 ms`, 100% state preserved):** Pure `.ravia` `Class="..."` edits inside the resettable scalar subset (padding, margin, gap, sizing, border radius/width, background/border/text colors, font size/weight, opacity, `hidden`/`block`) are dispatched in a single `diagnostics.applySourceStylePatch` RPC. The live `RaviaDiagnosticsAgent` matches canonicalized `(FilePath, Line)` source entries across every mounted `(ComponentId, StableKey)` instance and explicitly resets removed scalar properties so no ghost styles remain.
2. **Automatic Rebuild Fallback:** Structural markup edits, C# `@code` edits, responsive/state variants (`sm:`, `hover:`), or non-resettable flex/grid/shadow changes return `RequiresRebuild = true` and coalesce into a single-flight debounced (`250 ms`) incremental build and redeploy.

### Interactive Terminal Commands

While `ravia run` is attached to an interactive terminal (disable with `--non-interactive`), single-key shortcuts control the live app without polling:

| Key | Action |
|---|---|
| `r` | Trigger stateful Hot Reload (`diagnostics.triggerHotReload`) without losing component state |
| `R` | Force full rebuild & restart |
| `t` | Toggle Light / Dark theme (`O(1)` palette swap) |
| `o` | Toggle GPU Box-Model + Frame/GC HUD overlay |
| `s` | Print live server info & frame/GC metrics |
| `q` | Clean shutdown (terminates child process trees and removes `adb forward` / `iproxy` tunnels) |

---

## 4. Programmatic Hot Reload RPC (`RaviaRemoteDriver`)

Automated dev tooling and IDE extensions can query and drive Hot Reload over the loopback WebSocket diagnostics protocol:

```csharp
await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync();

DiagnosticsHotReloadStatus status = await driver.GetHotReloadStatusAsync();
RpcHotReloadTriggerResult reload = await driver.TriggerHotReloadAsync();

RpcApplySourceStylePatchResult patch = await driver.ApplySourceStylePatchAsync(
    filePath: "App.ravia",
    line: 32,
    newClasses: "px-4 py-2 bg-surface rounded-xl",
    baselineClasses: "px-3 py-1.5 bg-surface rounded-full");
```
