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

## Eight Built-In Capabilities

| Interface | Desktop / Mobile Implementation | Key Notes |
|---|---|---|
| [`IClipboard`](/api/ravia-bridge/iclipboard/) | `NSPasteboard` / `Maui.Essentials` | Zero-GC `TryReadUtf8` / `WriteUtf8` for `<TextInput>`, plus full-length `GetText()` / `SetText()` / `Clear()`. |
| [`IFileDialog`](/api/ravia-bridge/ifiledialog/) | `NSOpenPanel` / `NSSavePanel` / `FilePicker` | Deferred to top-level UI event loop (zero `DispatchEvent` reentrancy) with lazy `UTType`/extension filters. |
| [`ISecureStore`](/api/ravia-bridge/isecurestore/) | Keychain Services / `SecureStorage` | Lazy `Security.framework`, atomic upsert, off-UI-thread execution, collision-free composite keys on mobile. |
| [`IShare`](/api/ravia-bridge/ishare/) | `NSSharingServicePicker` / `Share` | Anchored to logical window rectangles (`ShareAnchorRect`) with delegate completion (`Presented` / `Cancelled`). |
| [`INotifications`](/api/ravia-bridge/inotifications/) | `UNUserNotificationCenter` (macOS/iOS) / `NotificationManager` (Android) | Checks `CFBundleIdentifier` on macOS (`RequiresAppBundle` when unbundled); manages `ravia_default`/`ravia_silent` channels and API 33 `POST_NOTIFICATIONS` prompts on Android. |
| [`IMenuBar`](/api/ravia-bridge/imenubar/) | `NSApplication.mainMenu` | Automatically synthesizes the macOS index-0 Application menu (`Quit Cmd+Q`) ahead of your `MenuSection`s. |
| [`ITrayIcon`](/api/ravia-bridge/itrayicon/) | `NSStatusItem` | Strictly lazy; supports text titles, 18×18 pt PNG template icons, direct clicks, or dropdown menus. |
| [`IHaptics`](/api/ravia-bridge/ihaptics/) | `NSHapticFeedbackManager` (macOS) / UIKit Feedback Generators (iOS) / `HapticFeedbackConstants` (Android) | Zero-GC synchronous `bool Trigger(HapticFeedbackKind)` across `Selection`, `ImpactLight/Medium/Heavy`, `Success`, `Warning`, and `Error` (including Force Touch trackpads on macOS). |

## Using `Bridge` and `RunAsync` Inside Components

Use `RaviaComponent.RunAsync(Func<Task>)` instead of raw `async void` in UI event handlers. `RaviaApp` installs [`RaviaUiSynchronizationContext`](/api/ravia-host/raviauisynchronizationcontext/) on the main thread so `await` continuations resume safely on the UI thread, and unhandled exceptions route to `OnUnhandledAsyncException(Exception)`:

[!code-razor[BridgeExamples.razor](../../../../snippets/Ravia.Learn.Snippets/BridgeExamples.razor)]

[!code-csharp[BridgeExamples.razor.cs](../../../../snippets/Ravia.Learn.Snippets/BridgeExamples.razor.cs#BridgeUsage)]

## Deterministic Unit Testing (`InMemoryRaviaBridge`)

[`InMemoryRaviaBridge`](/api/ravia-bridge/inmemoryraviabridge/) provides zero-dependency in-memory doubles for all eight interfaces (`InMemoryClipboard`, `InMemoryFileDialog`, `InMemorySecureStore`, `InMemoryShare`, `InMemoryNotifications`, `InMemoryMenuBar`, `InMemoryTrayIcon`, `InMemoryHaptics`) so application workflows test cleanly on headless CI without popping OS modals or touching the login Keychain.

## Next Steps

- [On-Demand VoiceOver Accessibility](/fundamentals/accessibility/)
- [Startup, WindowOptions & Hosting](/fundamentals/startup-and-hosting/)
- [`Ravia.Bridge` API Reference](/api/ravia-bridge/)
