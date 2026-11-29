---
title: "Platform Bridge (Ravia.Bridge)"
description: "Access native macOS file dialogs, Keychain secure storage, clipboard, share sheet, notifications, menu bar, and system tray with zero reflection and NativeAOT trimming."
---

[`Ravia.Bridge`](/api/ravia-bridge/) exposes zero-reflection, NativeAOT-compatible platform capability interfaces directly on [`RaviaComponent.Bridge`](/api/ravia/raviacomponent/) without pulling in `Microsoft.Maui.Controls`.

## Opting In (`WindowOptions.BridgeFactory`)

Pass [`MacOsBridge.CreateDefault`](/api/ravia-host/macosbridge/) to [`WindowOptions.BridgeFactory`](/api/ravia-host/windowoptions/) in `Program.cs`:

[!code-csharp[Program.cs](../../../../snippets/Ravia.Learn.Snippets/ProgramSnippets.cs#MacOsBridgeOptions)]

:::tip
Leaving `BridgeFactory` as `null` allows NativeAOT to trim optional OS bridge adapters completely out of minimal apps. Even when `MacOsBridge.CreateDefault` is enabled, optional Apple frameworks (`Security.framework`, `UserNotifications.framework`, `UniformTypeIdentifiers.framework`) and `NSStatusItem` are loaded **strictly lazily on first use**, keeping idle `phys_footprint` under `35 MiB`.
:::

## Seven Built-In Capabilities

| Interface | macOS Cocoa Implementation | Key Notes |
|---|---|---|
| [`IClipboard`](/api/ravia-bridge/iclipboard/) | `NSPasteboard` | Zero-GC `TryReadUtf8` / `WriteUtf8` for `<TextInput>`, plus full-length `GetText()` / `SetText()` / `Clear()`. |
| [`IFileDialog`](/api/ravia-bridge/ifiledialog/) | `NSOpenPanel` / `NSSavePanel` | Deferred to top-level UI event loop (zero `DispatchEvent` reentrancy) with lazy `UTType` extension filters. |
| [`ISecureStore`](/api/ravia-bridge/isecurestore/) | Keychain Services (`SecItem*`) | Lazy `Security.framework`, atomic upsert (`SecItemAdd` → `SecItemUpdate`), off-UI-thread execution, unmanaged buffer zeroing. |
| [`IShare`](/api/ravia-bridge/ishare/) | `NSSharingServicePicker` | Anchored to logical window rectangles (`ShareAnchorRect`) with delegate completion (`Presented` / `Cancelled`). |
| [`INotifications`](/api/ravia-bridge/inotifications/) | `UNUserNotificationCenter` | Checks `CFBundleIdentifier` first; returns `RequiresAppBundle` cleanly when launched as a bare CLI binary. |
| [`IMenuBar`](/api/ravia-bridge/imenubar/) | `NSApplication.mainMenu` | Automatically synthesizes the macOS index-0 Application menu (`Quit Cmd+Q`) ahead of your `MenuSection`s. |
| [`ITrayIcon`](/api/ravia-bridge/itrayicon/) | `NSStatusItem` | Strictly lazy; supports text titles, 18×18 pt PNG template icons, direct clicks, or dropdown menus. |

## Using `Bridge` and `RunAsync` Inside Components

Use `RaviaComponent.RunAsync(Func<Task>)` instead of raw `async void` in UI event handlers. `RaviaApp` installs [`RaviaUiSynchronizationContext`](/api/ravia-host/raviauisynchronizationcontext/) on the main thread so `await` continuations resume safely on the UI thread, and unhandled exceptions route to `OnUnhandledAsyncException(Exception)`:

[!code-razor[BridgeExamples.razor](../../../../snippets/Ravia.Learn.Snippets/BridgeExamples.razor)]

[!code-csharp[BridgeExamples.razor.cs](../../../../snippets/Ravia.Learn.Snippets/BridgeExamples.razor.cs#BridgeUsage)]

## Deterministic Unit Testing (`InMemoryRaviaBridge`)

[`InMemoryRaviaBridge`](/api/ravia-bridge/inmemoryraviabridge/) provides zero-dependency in-memory doubles for all seven interfaces (`InMemoryClipboard`, `InMemoryFileDialog`, `InMemorySecureStore`, `InMemoryShare`, `InMemoryNotifications`, `InMemoryMenuBar`, `InMemoryTrayIcon`) so application workflows test cleanly on headless CI without popping OS modals or touching the login Keychain.

## Next Steps

- [On-Demand VoiceOver Accessibility](/fundamentals/accessibility/)
- [Startup, WindowOptions & Hosting](/fundamentals/startup-and-hosting/)
- [`Ravia.Bridge` API Reference](/api/ravia-bridge/)
