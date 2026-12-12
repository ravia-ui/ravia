# Lane D — Platform Hosts, Reuse-Backed OS Bridges & Commercial Plugins

| | |
|---|---|
| **Status** | ✅ Wave 2 (`D2`) Complete — Ready for Wave 3a (`D3a`) |
| **Owned Paths (Read/Write)** | `src/Ravia.Host/`, `src/Ravia.Host.iOS/`, `src/Ravia.Host.Android/`, `src/Ravia.Bridge/`, `src/Ravia.Bridge.MauiEssentials/`, `src/Ravia.Camera*/`, `src/Ravia.Video/`, `src/Ravia.RichText/RichTextEditor*.cs` (strictly for the mobile IME overlay attachment seam in `D1`), new `src/Ravia.{Audio,Billing,PushNotifications,WebView}/` (Wave 3), `tests/Ravia.Tests/LaneD*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneD*Snippets.cs`, and this file |
| **Off-Limits (Read-Only)** | `native/ravia_native/`, `src/Ravia.Compiler/`, `src/Ravia.LanguageServer/`, `src/Ravia.Controls/`, `src/Ravia.Cli/`, `doc/roadmap/progress.md` |
| **Master Roadmap** | [`../flutter-parity-parallel-roadmap.md`](../flutter-parity-parallel-roadmap.md) |

---

## 1. Wave Queue & Checklist

- [x] **Wave 1 (`D1` — `M6d.2`): Mobile Multiline `<TextArea>` & `<RichTextEditor>` Soft-Keyboard Fixes + Android `INotifications` & macOS `IHaptics`**
  - **iOS Multiline Overlay (`IosTextInputOverlay.cs`):** Pool a multi-line `UITextView` alongside the single-line `UITextField`; when `spec.IsMultiline == true`, activate `UITextView` (zero inset padding, matching font/color, newline insertion on `Return`, scroll-sync) while keeping `UITextField` for single-line inputs & autofill.
  - **Android Multiline Overlay (`AndroidTextInputOverlay.cs`):** Reconfigure `_editText` dynamically based on `spec.IsMultiline` (`SetSingleLine(!spec.IsMultiline)`, `InputType.ClassText | InputType.TextFlagMultiLine`, `GravityFlags.Top | GravityFlags.Start`, `ImeAction.None` so `Enter` inserts `\n`).
  - **`RichTextEditor` Mobile Soft Keyboard:** Bridge `RichTextEditor` (`Ravia.RichText`) into `NativeTextInputOverlayCoordinator` so tapping `RichTextEditor` on iOS and Android opens the virtual keyboard, commits dictated/typed/IME text & backspaces into `RichDocument`, and respects `SafeAreaInsets.KeyboardBottom`.
  - **Fix Existing Bridge Stubs:** Implement real Android local notifications in `INotifications` (`NotificationManager` + default channel + Android 13 `POST_NOTIFICATIONS` permission check via `IAndroidHostHooks`) and macOS trackpad `NSHapticFeedbackManager` in `IHaptics`.
- [x] **Wave 2 (`D2` — `M7c` + `M8c.1`): `Maui.Essentials` Bridges, `IBiometrics`, macOS Multi-Window/File-Drop & `a11y` v2**
  - **Reuse-Backed Core Bridges:** Thin NativeAOT-clean `Ravia.Bridge` interfaces + `Maui.Essentials` (iOS/Android) + macOS `[LibraryImport]` adapters + `InMemory*` test doubles for `ILauncher`, `IPreferences`, `IConnectivity`, `IAppInfo`/`IDeviceInfo`, `IPermissions`, `IGeolocation`, `ISensors`, `IWakelock`, and `IBiometrics` (Apple `LAContext` Face ID / macOS+iOS Touch ID + Android API 28+ `BiometricPrompt`).
  - **macOS Multi-Window & OS File-Drop (`M7c`):** Replace `MacOsWindowBackend.s_activeInstance` with multi-window `IWindowManager`, `WindowOptions` min/max/fullscreen/maximize/minimize/position/close-guard (`ICanDeactivate`) APIs, inset custom titlebar (`fullSizeContentView`), and `NSDraggingDestination` Finder file-drop events.
  - **Accessibility v2 & Predictive Back:** `IAccessibilityAnnouncer` live screen-reader announcements, `Heading`/`Link`/`Table`/`Dialog` semantic roles & states, 2D directional `FocusScope`, and Android API 34 `IOnBackAnimationCallback` continuous predictive-back progress.
- [ ] **Wave 3a (`D3a` — `M8c.2a`): `Ravia.Audio`, `Ravia.Camera` Photo/Video Capture & `Ravia.WebView` (`<NativeHost>`)**
  - Ship `Ravia.Audio` (UI SFX, streaming playback, lock-screen `MPNowPlayingInfoCenter`/`MediaSession`, mic capture), `Ravia.Camera` (`CapturePhotoAsync` + video recording + real multi-lens enumeration), and `Ravia.WebView` (OS `WKWebView` / Android `WebView` over `<NativeHost>` for 3-D Secure checkout & legacy SSO).
- [ ] **Wave 3b (`D3b` — `M8c.2b`): Commercial Store Plugins (`Ravia.Billing` & `Ravia.PushNotifications`)**
  - Ship federated `Ravia.Billing` (Apple `StoreKit 2` Swift `.xcframework` + Google Play Billing `billing-ktx` v7 `.aar`) and `Ravia.PushNotifications` (APNs + `firebase-messaging` `.aar`), with `InMemory*` fakes and `0 B` trim overhead when unreferenced.
- [ ] **Wave 3c (`D3c` — `M8c.2c`): Mobile `IRestorationState`, `IBackgroundTasks`, NativeAOT `Sentry` Hook & Add-to-App `RaviaView`**
  - Ship mobile OS process-death **`IRestorationState`** (restoring nav stacks, scroll offsets, and form drafts across iOS/Android background eviction), `IBackgroundTasks` (`BGTaskScheduler`/`WorkManager`), NativeAOT `Sentry` crash-symbolication hook/guide, and brownfield Add-to-App `RaviaView` (`UIView`/`Android.Views.View`/`NSView`).

---

## 2. Copy-Paste Agent Prompts

### Wave 1 Prompt (`D1` — Mobile Multiline `<TextArea>` & `<RichTextEditor>` IME + Notifications/Haptics)

```text
You are working as the **Lane D (Platform Hosts & Bridges)** agent in an isolated git worktree of Ravia UI (`.worktrees/lane-d`). Other agents are working concurrently in sibling worktrees on this same Mac.

Start by reading, in order:
1. AGENTS.md (and load `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, and `implement-review-fix`)
2. doc/roadmap/flutter-parity-parallel-roadmap.md
3. doc/roadmap/lanes/README.md
4. doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md
5. src/Ravia.Host/Mobile/NativeTextInputOverlay.cs, src/Ravia.Host.iOS/IosTextInputOverlay.cs, src/Ravia.Host.Android/AndroidTextInputOverlay.cs, src/Ravia.RichText/RichTextEditor.cs, src/Ravia.Bridge.MauiEssentials/

Strict Multi-Agent Lane Boundaries:
- Edit ONLY `src/Ravia.Host/`, `src/Ravia.Host.iOS/`, `src/Ravia.Host.Android/`, `src/Ravia.Bridge/`, `src/Ravia.Bridge.MauiEssentials/`, `src/Ravia.RichText/` (strictly for the mobile IME input bridge seam; do NOT touch `src/Ravia/Controls/TextInputBuffer*.cs` or `src/Ravia/Interaction/InteractionController.TextInput.cs`, which Lane C owns in Wave 1!), `tests/Ravia.Tests/LaneDW1MobileImeAndBridgeTests.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneDW1Snippets.cs`, and `doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md`.
- Do NOT edit `native/ravia_native/`, `src/Ravia.Compiler/`, `src/Ravia.Controls/`, `src/Ravia.Cli/`, `RaviaUi.slnx`, or `doc/roadmap/progress.md`.
- Run fast lane-scoped checks ONLY (`make test-lane PROJECT=tests/Ravia.Tests/Ravia.Tests.csproj FILTER=LaneDW1`, `dotnet build src/Ravia.Host.iOS/Ravia.Host.iOS.csproj -c Release`, `dotnet build src/Ravia.Host.Android/Ravia.Host.Android.csproj -c Release`). Do NOT run full `make ci` or `make aot-check` concurrently.

Mandatory Multi-Model Workflow (Wave 1 — Slice D1: Mobile Multiline `<TextArea>` & `<RichTextEditor>` Soft-Keyboard Fixes + Android `INotifications` + macOS `IHaptics`):
1. Run `plan-critique-loop` to draft `doc/plans/lane-d-w1-mobile-multiline-ime-notifications.plan.md`. Spawn the fresh-context read-only `plan-critic` on a **different model** than your session (e.g. `gemini-4-neon-high` vs `gemini-4-carbon-high`) -> `.review.md`, covering iOS pooled `UITextView` vs `UITextField` switching on `spec.IsMultiline`, Android dynamic `SetSingleLine`/multiline `InputType` switching, `RichTextEditor` mobile soft-keyboard activation & IME delta commits, Android `NotificationManager` local notifications + API 33 permission prompt via `IAndroidHostHooks`, and macOS `NSHapticFeedbackManager` `IHaptics`. Pass `implementation-readiness-check` (**GO**) and STOP until I say implement.
2. After GO: implement `D1` (`0 B` steady-state GC, `IsAotCompatible=true`, zero trim warnings, `<= 1,000` LOC per non-test file) and verify headless coordinator tests + Release iOS/Android host builds.
3. Converge `fresh-context-review-loop` (`gemini-4-neon-high` Lens A + `gemini-4-carbon-high` Lens B parallel read-only reviewers) + `spec-auditor`, tick `D1` in `lane-d-hosts-bridges-plugins.md`, and stop for serial merge.
```

### Wave 2 Prompt (`D2` — Reuse-Backed Core Bridges, `IBiometrics`, macOS Multi-Window & `a11y` v2)

```text
You are working as the **Lane D (Platform Hosts & Bridges)** agent in `.worktrees/lane-d` (`D1` is merged on `main`).

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/flutter-parity-parallel-roadmap.md`, and `doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md`. Respect Lane D's directory boundaries and lane-scoped test rules.

Mandatory Multi-Model Workflow (Wave 2 — Slice D2: `Maui.Essentials` Bridges, `IBiometrics`, macOS Multi-Window/File-Drop & `a11y` v2):
1. Run `plan-critique-loop` (`doc/plans/lane-d-w2-core-bridges-multiwindow-a11y.plan.md`) with a contrasting model for `plan-critic`, covering `ILauncher`, `IPreferences`, `IConnectivity`, `IAppInfo`/`IDeviceInfo`, `IPermissions`, `IGeolocation`, `ISensors`, `IWakelock`, `IBiometrics` (`LAContext` + Android API 28+ `BiometricPrompt`), macOS multi-window `IWindowManager` + window state/custom titlebar + Finder file-drop, `IAccessibilityAnnouncer`, and Android API 34 predictive back. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0` `Maui.Controls` references, unused bridges trimmed to `0 B`, `<= 1,000` LOC), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `D2`, and stop for serial merge.
```

### Wave 3a Prompt (`D3a` — `Ravia.Audio`, `Ravia.Camera` Capture & `Ravia.WebView`)

```text
You are working as the **Lane D (Media & WebView Plugins)** agent in `.worktrees/lane-d` (pre-wave `.csproj` stubs for `Ravia.Audio` and `Ravia.WebView` are merged on `main`).

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `fresh-context-review-loop`, `doc/roadmap/flutter-parity-parallel-roadmap.md`, and `doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md`.

Mandatory Multi-Model Workflow (Wave 3a — Slice D3a: `Ravia.Audio`, `Ravia.Camera` Capture & `Ravia.WebView`):
1. Run `plan-critique-loop` (`doc/plans/lane-d-w3a-audio-camera-webview.plan.md`) with a contrasting model for `plan-critic`, covering `Ravia.Audio` (`AVPlayer`/`ExoPlayer` + lock-screen media session + mic capture), `Ravia.Camera` still photo + video recording + real multi-lens enumeration, and `Ravia.WebView` (`WKWebView`/Android `WebView` over `<NativeHost>`). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` trim overhead when unused, `<= 1,000` LOC), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `D3a`, and stop for serial merge.
```

### Wave 3b Prompt (`D3b` — `Ravia.Billing` & `Ravia.PushNotifications`)

```text
You are working as the **Lane D (Commercial Store Plugins)** agent in `.worktrees/lane-d` (`D3a` and pre-wave `.csproj` stubs for `Ravia.Billing` and `Ravia.PushNotifications` are merged on `main`).

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `fresh-context-review-loop`, `doc/roadmap/flutter-parity-parallel-roadmap.md`, and `doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md`.

Mandatory Multi-Model Workflow (Wave 3b — Slice D3b: `Ravia.Billing` & `Ravia.PushNotifications`):
1. Run `plan-critique-loop` (`doc/plans/lane-d-w3b-billing-and-push.plan.md`) with a contrasting model for `plan-critic`, wrapping official Apple `StoreKit 2` (Swift `.xcframework`) + Google Play `billing-ktx` v7 (Kotlin `.aar`) and APNs + `firebase-messaging` (`.aar`) with `InMemory*` fakes. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement, converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `D3b`, and stop for serial merge.
```

### Wave 3c Prompt (`D3c` — Mobile `IRestorationState`, `IBackgroundTasks` & Add-to-App `RaviaView`)

```text
You are working as the **Lane D (App Lifecycle & Add-to-App)** agent in `.worktrees/lane-d` (`D3b` is merged on `main`).

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `fresh-context-review-loop`, `doc/roadmap/flutter-parity-parallel-roadmap.md`, and `doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md`.

Mandatory Multi-Model Workflow (Wave 3c — Slice D3c: Mobile `IRestorationState`, `IBackgroundTasks`, `Sentry` Hook & Add-to-App `RaviaView`):
1. Run `plan-critique-loop` (`doc/plans/lane-d-w3c-restoration-background-addtoapp.plan.md`) with a contrasting model for `plan-critic`, covering OS process-death state restoration (`NavigationController`/`ScrollView`/`TextInput`), `BGTaskScheduler`/`WorkManager`, NativeAOT `Sentry` crash hook, and embeddable `RaviaView` (`UIView`/`Android.Views.View`/`NSView`). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement, converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `D3c`, and stop for serial merge.
```
