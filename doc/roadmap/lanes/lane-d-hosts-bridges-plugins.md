# Lane D — Platform Hosts, Reuse-Backed OS Bridges & Commercial Plugins

| | |
|---|---|
| **Status** | ⬜ Ready for Wave 1 (after `0.1.0-alpha.3` baseline commit) |
| **Owned Paths (Read/Write)** | `src/Ravia.Host/`, `src/Ravia.Host.iOS/`, `src/Ravia.Host.Android/`, `src/Ravia.Bridge/`, `src/Ravia.Bridge.MauiEssentials/`, `src/Ravia.Camera*/`, `src/Ravia.Video/`, `src/Ravia/Controls/NativeTextInputOverlaySpec.cs` & `src/Ravia.RichText/RichTextEditor*.cs` (strictly for the mobile IME overlay attachment seam in `D1`), new `src/Ravia.{Audio,Billing,PushNotifications,WebView}/` (Wave 3), `tests/Ravia.Tests/LaneD*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneD*Snippets.cs`, and this file |
| **Off-Limits (Read-Only)** | `native/ravia_native/`, `src/Ravia.Compiler/`, `src/Ravia.LanguageServer/`, `src/Ravia.Controls/`, `src/Ravia.Cli/`, `doc/roadmap/progress.md` |
| **Master Roadmap** | [`../flutter-parity-parallel-roadmap.md`](../flutter-parity-parallel-roadmap.md) |

---

## 1. Wave Queue & Checklist

- [ ] **Wave 1 (`D1` — `M6d.2`): Mobile Multiline `<TextArea>` & `<RichTextEditor>` Soft-Keyboard Fixes + Android `INotifications` & macOS `IHaptics`**
  - **iOS Multiline Overlay (`IosTextInputOverlay.cs`):** Pool a multi-line `UITextView` alongside the single-line `UITextField`; when `spec.IsMultiline == true`, activate `UITextView` (zero inset padding, matching font/color, newline insertion on `Return`, scroll-sync) while keeping `UITextField` for single-line inputs & autofill.
  - **Android Multiline Overlay (`AndroidTextInputOverlay.cs`):** Reconfigure `_editText` dynamically based on `spec.IsMultiline` (`SetSingleLine(!spec.IsMultiline)`, `InputType.ClassText | InputType.TextFlagMultiLine`, `GravityFlags.Top | GravityFlags.Start`, `ImeAction.None` so `Enter` inserts `\n`).
  - **`RichTextEditor` Mobile Soft Keyboard:** Bridge `RichTextEditor` (`Ravia.RichText`) into `NativeTextInputOverlayCoordinator` (via a hidden/caret-anchored IME proxy or active block session) so tapping `RichTextEditor` on iOS and Android opens the virtual keyboard, commits dictated/typed/IME text & backspaces into `RichDocument`, and respects `SafeAreaInsets.KeyboardBottom`.
  - **Fix Existing Bridge Stubs:** Implement real Android local notifications in `INotifications` (`NotificationManager` + default channel + Android 13 `POST_NOTIFICATIONS` permission check via `IAndroidHostHooks`) and macOS trackpad `NSHapticFeedbackManager` in `IHaptics`.
- [ ] **Wave 2 (`D2` — `M7c` + `M8c.1`): `Maui.Essentials` Bridges, `IBiometrics`, macOS Multi-Window/File-Drop & `a11y` v2**
  - **Reuse-Backed Core Bridges:** Thin NativeAOT-clean `Ravia.Bridge` interfaces + `Maui.Essentials` (iOS/Android) + macOS `[LibraryImport]` adapters + `InMemory*` test doubles for `ILauncher`, `IPreferences`, `IConnectivity`, `IAppInfo`/`IDeviceInfo`, `IPermissions`, `IGeolocation`, `ISensors`, `IWakelock`, and `IBiometrics` (Apple `LAContext` Face ID / macOS+iOS Touch ID + Android API 28+ `BiometricPrompt`).
  - **macOS Multi-Window & OS File-Drop (`M7c`):** Replace `MacOsWindowBackend.s_activeInstance` with multi-window `IWindowManager`, `WindowOptions` min/max/fullscreen/maximize/minimize/position/close-guard (`ICanDeactivate`) APIs, inset custom titlebar (`fullSizeContentView`), and `NSDraggingDestination` Finder file-drop events.
  - **Accessibility v2 & Predictive Back:** `IAccessibilityAnnouncer` live screen-reader announcements, `Heading`/`Link`/`Table`/`Dialog` semantic roles & states, 2D directional `FocusScope`, and Android API 34 `IOnBackAnimationCallback` continuous predictive-back progress.
- [ ] **Wave 3 (`D3` — `M8c.2`): `Ravia.Audio`, `Ravia.Camera` Capture, `Ravia.Billing`, `Ravia.PushNotifications`, `Ravia.WebView`, Add-to-App & `IRestorationState`**
  - Ship opt-in monorepo packages wrapping official SDKs (each trimmed to `0 B` when unused): `Ravia.Audio` (playback/UI SFX/lock-screen media session/mic capture), `Ravia.Camera` (`CapturePhotoAsync` + video recording + real multi-lens enumeration), `Ravia.Billing` (`StoreKit 2` Swift `.xcframework` + Google Play `billing-ktx` v7 `.aar`), `Ravia.PushNotifications` (APNs + `firebase-messaging` `.aar`), `Ravia.WebView` (OS `WKWebView` / Android `WebView` over `<NativeHost>`), `IBackgroundTasks`, Add-to-App `RaviaView` (`UIView`/`Android.Views.View`/`NSView`), NativeAOT `Sentry` crash hook, and mobile OS process-death **`IRestorationState`**.

---

## 2. Copy-Paste Agent Prompts

### Wave 1 Prompt (`D1` — Mobile Multiline `<TextArea>` & `<RichTextEditor>` IME + Notifications/Haptics)

```text
You are working as the **Lane D (Platform Hosts & Bridges)** agent in an isolated git worktree of Ravia UI. Other agents are working concurrently in other worktrees on this same Mac.

Start by reading, in order:
1. AGENTS.md (and load the `ravia-csharp` skill)
2. doc/roadmap/flutter-parity-parallel-roadmap.md
3. doc/roadmap/lanes/README.md
4. doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md
5. src/Ravia.Host/Mobile/NativeTextInputOverlay.cs, src/Ravia.Host.iOS/IosTextInputOverlay.cs, src/Ravia.Host.Android/AndroidTextInputOverlay.cs, src/Ravia.RichText/RichTextEditor.cs, src/Ravia.Bridge.MauiEssentials/

Strict Multi-Agent Lane Boundaries:
- You may ONLY edit files under `src/Ravia.Host/`, `src/Ravia.Host.iOS/`, `src/Ravia.Host.Android/`, `src/Ravia.Bridge/`, `src/Ravia.Bridge.MauiEssentials/`, `src/Ravia.RichText/` (strictly for the mobile IME input bridge seam; do NOT touch `src/Ravia/Controls/TextInputBuffer*.cs` or `src/Ravia/Interaction/InteractionController.TextInput.cs`, which Lane C owns in Wave 1!), new `tests/Ravia.Tests/LaneDW1MobileImeAndBridgeTests.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneDW1Snippets.cs`, and `doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md`.
- Do NOT edit `native/ravia_native/`, `src/Ravia.Compiler/`, `src/Ravia.Controls/`, `src/Ravia.Cli/`, `RaviaUi.slnx`, or `doc/roadmap/progress.md`.
- Run fast scoped tests ONLY (`dotnet test tests/Ravia.Tests/Ravia.Tests.csproj --filter LaneDW1`, `dotnet build src/Ravia.Host.iOS/Ravia.Host.iOS.csproj -c Release`, `dotnet build src/Ravia.Host.Android/Ravia.Host.Android.csproj -c Release`). Do NOT run full `make ci` or `make aot-check` concurrently.

Your Task (Wave 1 — Slice D1: Mobile Multiline `<TextArea>` & `<RichTextEditor>` Soft-Keyboard Fixes + Android `INotifications` + macOS `IHaptics`):
1. Run `plan-critique-loop` to write and lock `doc/plans/lane-d-w1-mobile-multiline-ime-notifications.plan.md` covering iOS pooled `UITextView` vs `UITextField` switching on `spec.IsMultiline`, Android dynamic `SetSingleLine`/multiline `InputType` switching, `RichTextEditor` mobile soft-keyboard activation & IME delta commits without breaking inline spans, Android `NotificationManager` local notifications + API 33 permission prompt via `IAndroidHostHooks`, and macOS `NSHapticFeedbackManager` `IHaptics`.
2. Implement `D1` (`0 B` steady-state GC, `IsAotCompatible=true`, zero trim warnings, `<= 1,000` LOC per non-test file), verify headless coordinator tests + Release iOS/Android host builds, run `implement-review-fix` (scoped to Lane D builds/tests), tick `D1` in `lane-d-hosts-bridges-plugins.md`, and stop for coordinator serial merge.
```

### Wave 2 Prompt (`D2` — Reuse-Backed Core Bridges, `IBiometrics`, macOS Multi-Window & `a11y` v2)

```text
You are working as the **Lane D (Platform Hosts & Bridges)** agent in an isolated git worktree of Ravia UI (`D1` is merged on `main`).

Read `AGENTS.md` (`ravia-csharp`), `doc/roadmap/flutter-parity-parallel-roadmap.md`, `doc/roadmap/lanes/README.md`, and `doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md`. Respect Lane D's directory boundaries and scoped-test rules.

Your Task (Wave 2 — Slice D2: `Maui.Essentials` Bridges, `IBiometrics`, macOS Multi-Window/File-Drop & `a11y` v2):
1. Run `plan-critique-loop` for `doc/plans/lane-d-w2-core-bridges-multiwindow-a11y.plan.md` covering `ILauncher`, `IPreferences`, `IConnectivity`, `IAppInfo`/`IDeviceInfo`, `IPermissions`, `IGeolocation`, `ISensors`, `IWakelock`, `IBiometrics` (`LAContext` + Android API 28+ `BiometricPrompt`), macOS multi-window `IWindowManager` + window state/custom titlebar + Finder file-drop, `IAccessibilityAnnouncer`, and Android API 34 predictive back.
2. Implement with full `InMemory*` test doubles (`0` `Maui.Controls` references, unused bridges trimmed to `0 B`), verify iOS/Android/macOS builds + unit tests, update `lane-d-hosts-bridges-plugins.md`, and stop for coordinator serial merge.
```

### Wave 3 Prompt (`D3` — `Audio`, `Camera` Capture, `Billing`, `Push`, `<WebView>` & State Restoration)

```text
You are working as the **Lane D (Commercial Plugins & App Lifecycle)** agent in an isolated git worktree of Ravia UI (ensure pre-wave `.csproj` stubs are registered on `main` before starting).

Read `AGENTS.md` (`ravia-csharp`), `doc/roadmap/flutter-parity-parallel-roadmap.md`, `doc/roadmap/lanes/README.md`, and `doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md`.

Your Task (Wave 3 — Slice D3: Media, Commercial Store Plugins, `<WebView>`, Add-to-App & `IRestorationState`):
1. Run `plan-critique-loop` (splitting into focused sub-slices `D3a` Media/WebView, `D3b` Billing/Push, `D3c` Restoration/Add-to-App as needed) wrapping official SDKs (`AVPlayer`/`ExoPlayer`, `StoreKit 2` + `billing-ktx` v7, APNs + `firebase-messaging`, `WKWebView`/Android `WebView` over `<NativeHost>`) and implementing mobile `IRestorationState`.
2. Implement with `InMemory*` fakes, `0 B` trim overhead when unused, and iOS/Android/macOS verification, update `lane-d-hosts-bridges-plugins.md`, and stop for coordinator serial merge.
```
