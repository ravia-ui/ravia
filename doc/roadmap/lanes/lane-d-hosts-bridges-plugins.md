# Lane D — Platform Hosts, Reuse-Backed OS Bridges & Commercial Plugins

| | |
|---|---|
| **Status** | ⬜ M15 queued · ✅ Complete through `M14` (`D1`–`D7b`) — all macOS/iOS/Android/Web slices shipped on `main` (Windows & Linux hosts moved to [Lane G](lane-g-windows-host.md) / [Lane H](lane-h-linux-host.md)) |
| **Next after alpha.5** | ⬜ [M15](../milestones/m15.md) · D8a |
| **After M15** | ⬜ [M9.0 → verified M9.1](../milestones/m9.md#3-order-and-next-step) → [M9c decision](../milestones/m9.md#m9c-reassessment) → [M16](../milestones/m16.md) → [M17](../milestones/m17.md) → [M18](../milestones/m18.md) → [M19](../milestones/m19.md) |
| **[M9 window](README.md#m9-integration-windows)** | ⬜ After serial M9.0, M9.1D shared runtime and macOS extraction, then M9c.2 public plugin fixtures. Follow the [M9 checklist](../milestones/m9.md). Leave Windows/Linux implementation paths to G/H. |
| **M9 design reading** | [Hosting](../design/m9/hosting.md) · [Extensions](../design/m9/extensions.md) · [Plugins](../design/m9/plugins.md) |
| **Owned Paths (Read/Write)** | `src/Ravia.Host/`, `src/Ravia.Host.iOS/`, `src/Ravia.Host.Android/`, `src/Ravia.Bridge/`, `src/Ravia.Bridge.MauiEssentials/`, **`src/Ravia.Web/Bridges/`**, **`src/Ravia.Web/wwwroot/ravia-bridges.js`**, **`samples/Ravia.Samples.M7d.Web/Showcases/WebBridgesShowcase.ravia{,.cs}`** *(Option 0A; Coordinator wires tabs & `M7d.Web.Browser` `.csproj` link at merge)*, Web media/map adapters *(for `M12` Waves `5A`/`5C`)*, `src/Ravia.Camera*/`, `src/Ravia.Video/`, `src/Ravia.Maps/`, `src/Ravia.MapLibre/`, `src/Ravia.{Audio,Billing,PushNotifications,WebView}*/`, `src/Ravia.Sqlite/`, `tools/Ravia.*NativeBuild.targets`, `tools/ensure-*.sh`, `tests/Ravia.Tests/LaneD*.cs`, `tests/Ravia.Web.Tests/LaneD*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneD*Snippets.cs`, `samples/Ravia.Samples.M14/D/` (M14 only), and this file |
| **Off-Limits (Read-Only)** | `native/ravia_native/`, `src/Ravia.Compiler/`, `src/Ravia.LanguageServer/`, `src/Ravia.WebGpu/`, `src/Ravia.Web/Rendering/`, `src/Ravia.Web/RaviaWebHost.cs`, `src/Ravia.Web/wwwroot/ravia-web.*`, `src/Ravia.Controls/`, `src/Ravia.Cli/`, `doc/roadmap/progress.md` |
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
- [x] **Wave 3a (`D3a` — `M8c.2a`): `Ravia.Audio`, `Ravia.Camera` Photo/Video Capture & `Ravia.WebView` (`<NativeHost>`)**
  - Ship `Ravia.Audio` (UI SFX, streaming playback, lock-screen `MPNowPlayingInfoCenter`/`MediaSession`, mic capture), `Ravia.Camera` (`CapturePhotoAsync` + video recording + real multi-lens enumeration), and `Ravia.WebView` (OS `WKWebView` / Android `WebView` over `<NativeHost>` for 3-D Secure checkout & legacy SSO).
  - [x] **Pass 1 — `Ravia.WebView` + interactive `<NativeHost>` overlay seam** (branch `lane/d-w3a`; Camera = Pass 2, Audio = Pass 3).
    - **Phase-0 macOS spike (primary approach, Plan B not needed):** the `WKWebView` sits in a clip `NSView` added as a subview of `RaviaMetalView` with layer `zPosition = 2`, placed by `NativeOverlayFrameMath` from `NativeHostManager` placements. The spike ran against the real implementation path in `samples/Ravia.Samples.M8c2a`, using synthetic `NSEvent`s and in-process window captures.
      - S1 render above the `CAMetalLayer`, clipped: pass.
      - S2 input routing: pass (synthetic). Covered clicks, typing, Cmd+A/C/X/V/Z, the web→Ravia bridge, `myapp://` interception, a selection drag leaving the rect, and right-click.
      - S3 resize, shrink and fullscreen: pass. Frames were exact, with no stale frame in 16 ms captures.
      - S4 GPU/web frame consistency within one frame: pass.
      - S5 Popover occlusion: pass. The view hides within one frame, the modal stays clickable, and the scroll position survives.
      - S6 idle on a static page: pass, at 0.0% CPU with 0 idle wakeups over 15 s.
      - **Still to check by hand:** Kotoeri IME, trackpad momentum scrolling, moving between 2x and 1x displays, live-resize drag and Mission Control.
    - **D10b:** only visible *true* underlays turn the swapchain (and the iOS/Android underlay mode) transparent. Interactive overlays stay on an opaque swapchain.
  - [x] **Pass 2 — `Ravia.Camera` photo/video capture + multi-lens enumeration** (branch `lane/d-w3a`).
    - **API:** capture members are default interface members on `ICameraSession`, so older sessions report `Unsupported`. `CameraOptions.DeviceId`/`CaptureModes` and `CameraDeviceInfo.Lens`/`Equivalent35mmFocalLength`/`IsVirtual` are init-only, so the original positional shape stays binary-compatible. `<CameraView>` gains `DeviceId` (lens switch without recreate), `CaptureModes`, `OnRecordingCompleted`, `CapturePhotoAsync`, `StartRecordingAsync` and `StopRecordingAsync`.
    - **Shared helpers:** `CameraStreamPlan`, which counts the preview surface and drops the barcode analyzer whenever capture is on; the tab-separated device-table and result-row parsers; `CameraCapturePaths`, which writes to `<CacheDirectory>/ravia-camera/`; and `Ravia.Bridge.MicrophoneArbiter`, where the first owner wins and recording without audio never acquires the microphone.
    - **Apple:** new Swift files `CameraDevices`, `CameraPhotoCapture` and `CameraRecorder`. Recording uses `AVAssetWriter` fed from the BGRA data output, with a dropped-frame count. The iOS `AVAudioSession` is switched to `.playAndRecord` only while recording with audio, and the previous category is restored afterwards.
    - **Android:** Kotlin `RaviaCameraDevices`, `RaviaCameraCapture` and `startSessionEx`/`switchCamera`, with every JNI name and signature in `AndroidCameraJni.cs`. Stills use `ImageReader(JPEG)`. Each recording gets a new `MediaRecorder` on a persistent input surface, with limits handled by `OnInfoListener`. No CameraX or Media3.
    - **Samples:** CameraLab tab in `samples/Ravia.Samples.M8c2a` and the camera tab in the M2c Media Lab (`MediaLabCamera`).
    - **Tests:** `LaneDW3aCameraCaptureTests` (MF #5 and the camera half of MF #7) and `LaneDW3aBoundaryAbiAndZeroGcTests.Camera` (MF #8 camera rows: Swift and Kotlin ABI drift, package boundaries).
    - **Docs:** Learn guide `guides/camera-photo-video-and-lenses.md`.
  - [x] **Pass 3 — `Ravia.Audio` UI SFX, streaming, Now Playing, mic capture** (branch `lane/d-w3a`).
    - **Core (`Ravia.Audio`):** `IAudioService` (`ISoundEffects`, `IAudioPlayer`, `IAudioSession`, `INowPlaying`, `IAudioCapture` + `IAudioCaptureSink`). Pure, tested policies: `SoundEffectVoicePool` (`RejectNew`/`StealOldest`), `SoundClipBudget` (~1 MiB `TooLarge`), `SfxEngineIdlePolicy` (stop 2 s after the last voice), `PlaybackTickGate` (ticks only while `Playing`), `AudioFocusPolicy` + `AudioFocusCodes`, `NowPlayingBinder`, `MicrophonePermissionGate` (bridge `IPermissions` first, native fallback), `AudioCaptureDispatcher` + `AudioLevelMeter` (0 B), `AudioUiNotifier` (one post per drain, ≥ 33 ms apart) and `AudioMainThread`. `InMemoryAudioService` simulates time, focus, routes, remote commands and PCM.
    - **Apple:** Swift `RaviaAudioApple.xcframework` (`native/build-xcframework.sh`; macOS arm64 + iOS + simulator). `AVAudioEngine` SFX voice pool with lazy start and a one-shot idle stop, `AVPlayer` streaming with a periodic observer only while playing, `AVAudioSession` interruptions/route changes/media reset, `MPNowPlayingInfoCenter` + `MPRemoteCommandCenter` (72-byte blittable `RaviaNowPlayingInfo`), and a dedicated `AVAudioEngine` input tap for PCM. On iOS, capture switches to `.playAndRecord` only when the category cannot record. Pack gate: `RaviaPackAudioNative`.
    - **Android:** C# only over built-in APIs (no AndroidX, Media3/ExoPlayer or Kotlin): `SoundPool` with a `MediaExtractor` size probe, `MediaPlayer` (701/702 → `Buffering`, `Handler.PostDelayed` ticks only while playing, pause on activity stop), `AudioFocusRequest` + a `RECEIVER_NOT_EXPORTED` noisy receiver held only while focused, and `AudioRecord` on an urgent-audio thread reading into a cached direct buffer. Now Playing/`MediaSession`/background playback are deferred to D3c.
    - **Samples:** AudioLab tab in `samples/Ravia.Samples.M8c2a` and the audio tab in the M2c Media Lab (`MediaLabAudio`); M2c.iOS gains `UIBackgroundModes` → `audio`.
    - **Tests:** `LaneDW3aAudioTests` (MF #6, MF #7 incl. the audio half of the arbiter) and `LaneDW3aBoundaryAbiAndZeroGcTests.Audio` (MF #8 audio rows: Swift ABI drift, Now Playing layout, package boundaries, 0 B SFX play / PCM dispatch / notifier / meter).
    - **Docs:** Learn guide `guides/audio-sfx-streaming-and-capture.md`.
  - **Wave 3a summary (✅ gate-verified, landed uncommitted on main (awaiting operator approval/commit)):** all 3 passes shipped in one squash with `C3b` (integration branch `wave/w3b-p2`). Plan: [`lane-d-w3a-audio-camera-webview.plan.md`](../../plans/lane-d-w3a-audio-camera-webview.plan.md). Review: 2 rounds dual-model + `spec-auditor` (R2 clear). Tests: `LaneDW3a` `126/126` + Camera/Audio/WebView/VideoAndNativeHost/LaneDW1/LaneDW2 regressions green. Coordinator wiring: `tools/pack-nuget.sh` suite 26→28, `publish-nuget.yml`, Learn sidebar/DocFX. **Deferred:** Android NowPlaying foreground service + `MediaSession` → `D3c`; mic record-to-file; WebView cookie/ephemeral options; multi-physical camera; `AudioUiNotifier` trailing flush. Manual/device checks owed: see [`known-issues-later.md`](../known-issues-later.md).
- [x] **Wave 3b (`D3b` — `M8c.2b`): Commercial Store Plugins (`Ravia.Billing` & `Ravia.PushNotifications`) + Android `.aar` Auto-Build Parity**
  - Ship federated `Ravia.Billing` (Apple `StoreKit 2` Swift `.xcframework` + Google Play Billing v7 pure-callback `billing:7.1.1` Kotlin `.aar`) and `Ravia.PushNotifications` (Swift `@_cdecl` APNs/`UNUserNotificationCenter` `.xcframework` + `firebase-messaging:24.1.0` `.aar`), with `InMemory*` fakes and `0 B` trim overhead when unreferenced.
  - Extend `D3a`'s `tools/Ravia.AppleNativeBuild.targets` auto-build pattern to **Android Kotlin `.aar` modules** (`tools/Ravia.AndroidNativeBuild.targets` + `tools/ensure-android-aar.sh` wired to `Ravia.Camera.Android`, `Ravia.Billing.Android`, and `Ravia.PushNotifications.Android` so `csproj` builds produce missing/stale `.aar`s automatically).
- [x] **Wave 3c (`D3c` — `M8c.2c`): Mobile `IRestorationState`, `IBackgroundTasks`, NativeAOT `Sentry` Hook & Add-to-App `RaviaView`**
  - Ship mobile OS process-death **`IRestorationState`** (restoring nav stacks, scroll offsets, and form drafts across iOS/Android background eviction), `IBackgroundTasks` (`BGTaskScheduler`/`WorkManager`), Android `MediaSession` NowPlaying foreground service (deferred from `D3a`), NativeAOT `Sentry` crash-symbolication hook/guide, and brownfield Add-to-App `RaviaView` (`UIView`/`Android.Views.View`/`NSView`).
- [x] **Wave 4a (`D4a` — `M11c`): `Ravia.WebView` v1.1 `"use dom"` Bundle Scheme (`ravia-asset://`), Occlusion Snapshot Backdrop & Typed `JsonTypeInfo<T>` RPC**
  - Serve multi-file embedded `<RaviaAsset>` web bundles via `WKURLSchemeHandler` (`ravia-asset://{packageId}/...` on Apple) and `WebViewAssetLoader` (`https://{packageId}.appassets.ravia.local/...` on Android) backed zero-reflection by `RaviaAssetPackage` (`M4e`) and normalized in `AllowedBridgeOrigins`.
  - Add 1-shot frozen snapshot backdrop during `OverlayPortal` occlusion (`WKWebView.takeSnapshot` on Apple + `WebView` bitmap on Android uploaded to GPU image cache and rendered behind the Ravia modal while the native view is hidden, evicted on un-occlude, `0 B` steady-state GC, `0.0%` idle CPU).
  - Add AOT-safe `PostJson<T>(T value, JsonTypeInfo<T> typeInfo)` / `WebViewMessage.TryDeserialize<T>` helpers over `D3a`'s string bridge, and resolve `D3a`'s deferred cookie/ephemeral `WebViewOptions` & macOS cold-load `OverlayInputSnapshot` follow-up *(note: `UseUniversalLinks()` lives in `Lane C` `C4` inside `src/Ravia.Navigation/` for zero cross-lane overlap)*.
  - **Converged (`lane/d-w4a`):** Logical `ravia-asset://{pkg}` (`EmbeddedWebViewAssetBundle`/`InMemoryWebViewAssetBundle`, Apple `WKURLSchemeHandler` `HTTPURLResponse` + `stop(_:)` safety, Android `ShouldInterceptRequest` `https://{pkg}.appassets.ravia.local` zero-DNS-leak + `ResolveDomOriginForPostMessage` + `AddWebMessageListener` HTTPS translation), 1-shot `≤ 1024` px `UnmanagedByteBuffer` occlusion snapshot (`INativeOverlayOcclusionListener` pre-hide across macOS/iOS/Android + `RaviaComponent.RawImages.cs` + `ImageCacheManager.RawRgba8.cs` + `ImageSource.FromHandle`, `0 B` 120-frame GC), null-safe `PostJson<T>`/`TryDeserialize<T>`, iOS 16+ `WKContentRuleList` + Android 3-mode `CookieManager` + granular `ClearSiteDataAsync`, macOS cold-load input/controller/`LoadHtml` hardening, `M8c2a` multi-file ES-module WebLab showcase, Learn guide & snippets. Plan: [`lane-d-w4a-webview-assets-and-typed-rpc.plan.md`](../../plans/lane-d-w4a-webview-assets-and-typed-rpc.plan.md). Review: 2 rounds dual-model + `spec-auditor` (`verdict: clear` / `spec_verdict: met`). Tests: `LaneDW4a|LaneDW3a` `136/136` + `Ravia.WebView.Apple` (`.xcframework` macOS+iOS+Sim) & `Ravia.WebView.Android` Release PASS.
- [x] **Wave 4b (`D4b` — `M11e` Runtime Half): SwiftUI (`UIHostingController`) & Jetpack Compose (`ComposeView`) `NativeViewAdapter<TProps>` over `InteractiveOverlay`**
  - Ship a typed, ~20-line declarative `NativeViewAdapter<TProps>` SDK over `D3a`'s `NativeHostLayer.InteractiveOverlay` (`UIHostingController` / `NSView` wrapper on Apple, `ComposeView` / `android.view.View` wrapper on Android) for OS-mandated native controls (`Apple Pay`, `Google Pay`, `Sign in with Apple`, `ARKit`/brownfield widgets).
  - **Implemented (`lane/d-w4b`):** Additive `src/Ravia/NativeHost/` (`NativeViewAdapter<TProps>`, `<NativeView TProps="..." />`, accumulative `INativeViewRegistry` + `UseNativeView`/`RegisterNativeView` + `InMemoryNativeViewAdapter<TProps>`, `ComponentHost.NativeViewWakeup.cs`), `INativeHostLayerSurface.NativeViewControllerHandle`, `MacOsNativeViewAdapter<TProps>` + `MacOsWindowBackend.NativeOverlay.cs` descendant responder hardening + `RaviaApp.SmokeCheck.cs` overlay controller wiring, `IosNativeViewAdapter<TProps>` + `IosNativeHostBackend.Overlay.cs` `UIViewController` parent/child containment & `EndEditing(true)`, `AndroidNativeViewAdapter<TProps>` + `IAndroidContextNativeHostSurface` + `IAndroidHostHooks.{IsStarted,IsResumed}` (zero AndroidX), `M8c2a` Tab 6 `NativeViewLab` (`--tab=nativeview --smoke-check` exit 0, `0 B` GC, `0` idle frames), `M2c` mobile `MediaLabNativeView` (iOS `UIViewController` + Android `LinearLayout`), `LaneDW4bNativeViewAdapterTests` (`47/47` pass with regressions), Learn guide & snippets.
- [x] **Wave 4c (`D4c` — `M11g`): Opt-In NativeAOT `Ravia.Sqlite` & Shared App-Group Storage**
  - Ship opt-in `IsAotCompatible=true` `src/Ravia.Sqlite` (`e_sqlite3` + compile-time row reader + `IRaviaObservable` table-change invalidation for `Observe(...)`, `0 B` steady-state render GC, `0 B` when unreferenced) plus `IAppDirectories.GetSharedContainerPath(string groupId)` for iOS/macOS App Groups & Android companion `WidgetKit` / `Glance` extensions.
  - **Converged (`lane/d-w4c`):** Opt-in `src/Ravia.Sqlite/` + `src/Ravia.Sqlite.Generators/` (`SourceGear.sqlite3 3.55.0` native-assets-only + `buildTransitive/Ravia.Sqlite.targets` pruning Apple `e_sqlite3` to `0 B`; pure `[LibraryImport]` + `[assembly: DisableRuntimeMarshalling]`; inline tagged union `SqliteParam` + `ISqlRowReader<TSelf>`; commit-consistent `[UnmanagedCallersOnly]` hooks + `SqliteLiveQuery<T>` `Sync()` + latched `ReadOnlySpan<T>` `0 B` steady-state render GC; `RSQL001`–`RSQL006` + Roslyn-tokenized `.ravia` `@code` scanner), `IAppDirectories.GetSharedContainerPath` + `RegisterDefaultIfMissing<TService>` across `Ravia.Bridge`, macOS, iOS (`IosAppDirectories`), Android (`AndroidAppDirectories`), and `MauiEssentials`, `M8c2a` Tab 7 `SqliteLab` (`--tab=sqlite --smoke-check` `0 B` GC / `0` idle frames / `39.92 MiB`), `M2c.Shared` Tab 6 `MediaLabSqlite` (`M2c.iOS` `0 B` `e_sqlite3.a` & `M2c.Android` `.apk` `libe_sqlite3.so` `0x4000` 16 KB ELF), Learn guide & snippets. Plan: [`lane-d-w4c-sqlite-and-app-groups.plan.md`](../../plans/lane-d-w4c-sqlite-and-app-groups.plan.md). Review: 2 rounds dual-model (`neon-r2` + `carbon-r2` 0 critical/high) + `spec-auditor` (`spec_verdict: met`).
- [x] **Wave 5A (`D5a` — `M12d.1`): Full `Ravia.Bridge` Browser Parity & Browser Persistence (`src/Ravia.Web/Bridges/`)**
  - Implement zero-`IJSRuntime` `[JSImport]` browser adapters for `IWebAuthenticator` (OIDC PKCE popup/redirect + `history.replaceState` URL scrubber), `IBiometrics` (WebAuthn `navigator.credentials`), `IFileDialog` (File System Access API + `<input type="file">` fallback), `IShare`, `IGeolocation`, `IPreferences` (`localStorage`), `ISecureStore` & `IRestorationState` (`sessionStorage`/IndexedDB), `IConnectivity`, `IWakelock`, `INotifications`, `IDeepLinkService`, and `IAppDirectories` (plus `Ravia.Sqlite` OPFS/WASM guidance).
  - **Implemented (`lane/d-w5a`, Option 0A + Path D1):** Decomposed `IBrowserInteropBridge` into `IBrowserInteropBase` + 6 trim-isolated capability sub-interfaces + `[SupportedOSPlatform("browser")] BrowserBridgesModule` & `BrowserSliceJsInterops` (strictly `<= 3`-arg `Action` `[JSImport]` callbacks, `Span<double>` `MemoryView` geolocation/sensor pulls, monotonic `int operationId` + `CancelPendingOperation` abort, C# snapshot parsing); added `BrowserWebAuthenticator` (OIDC PKCE popup + `COOP` severance detection + `sessionStorage` pending redirect state + fail-closed Login CSRF + C# `BrowserOAuthUrlScrubber`), upgraded `BrowserWebAuthnBiometrics`, `BrowserSecureStore` (`SessionEncrypted` tab-keyed IDB 8-entry ring + IDB-blocked orphan wipe; opt-in `PersistentIndexedDb` race-safe `get`/`add` + `ConstraintError` re-read; fail-closed `Unavailable`; `:` key separator), synchronous `BrowserRestorationHostSource` (`sessionStorage` / `PersistAcrossDesktopLaunches` `localStorage` + `bfcache`-safe `pagehide`/`visibilitychange`), `BrowserAppDirectories` (virtual OPFS paths + `Ravia.Sqlite` OPFS/Worker roadmap), `BrowserFileDialog` + shared 64-handle LRU `BrowserFileHandleStore`, `BrowserGeolocation`, `BrowserWakelock`, `BrowserNotifications`, pre-scrubbed `BrowserDeepLinkService`, lazy `BrowserConnectivity` (`navigator.connection`), `BrowserShare` clipboard fallback, `BrowserPreferences` suite isolation + key guard, `BrowserAppInfo`, `BrowserDeviceInfo`, 9-value `BrowserPermissions` (+ iOS Safari motion+orientation permission), `BrowserHaptics`, `BrowserSensors` (C# Euler→quaternion `0 B` GC), granular `UseBrowser*()` (`RegisterOrUpdateDefault` + per-`RaviaBridgeServices` slice interop reuse + `SetBrowserAfterEventCallback` + `CA1416`-clean non-browser guard), `ravia-bridges.js` (823 LOC, `node --check` clean), `WebBridgesShowcase.ravia{,.cs}`, `LaneDW5aSnippets.cs`, and `Ravia.Web.Tests` (`41/41` pass, `0 B` steady-state GC, `0` idle listeners). Plan: `lane-d-w5a-web-bridges-parity.plan.md` (absent from checkout).
- [x] **Wave 5C (`D5b` — `M12d.2`): Opt-In Production Web Media & Map Adapters (`Video`, `MapLibre`, `Audio`, `Camera`)**
  - Ship trim-safe opt-in Web adapters (`UseWebVideo`, `UseWebMapLibre`, `UseWebAudio`, `UseWebCamera`): HTML5 `<video>` + HLS/PiP/`MediaSession`, `Ravia.MapLibre` (`maplibre-gl` JS bridge matching `M5c.3` camera/GeoJSON/clustering/popups/events), `Ravia.Audio` Web Audio `AudioContext` SFX pools + `MediaRecorder` mic, and `Ravia.Camera` `getUserMedia` + `BarcodeDetector` (`0 B` when unused).
  - **Converged (`lane/d-w5b`, Fork `W4-A` + Option `0A`):** Shipped 4 federated opt-in `.Web` packages (`src/Ravia.Video.Web/`, `src/Ravia.MapLibre.Web/`, `src/Ravia.Audio.Web/`, `src/Ravia.Camera.Web/`) with package-prefixed `buildTransitive/Ravia.*.Web.targets`, lazy ESM assets under `_content/Ravia.*.Web/`, `browser-wasm` native dylib skip in `Ravia.MapLibre.targets`, surgical owned seams in `Ravia.Video`/`Ravia.MapLibre`/`Ravia.Camera` (`0` edits to `src/Ravia.Web/`), unified `samples/Ravia.Samples.M7d.Web/Showcases/D5b/WebMediaAndMapsShowcase.ravia{,.cs}`, `LaneDW5bSnippets.cs`, and `tests/Ravia.Web.Tests/LaneDW5b*.cs`. Plan: [`lane-d-w5b-web-media-and-maplibre.plan.md`](../../plans/lane-d-w5b-web-media-and-maplibre.plan.md). Review: 2 rounds dual-model (`d-neon-r2: clear`, `d-carbon-r2: clear`) + `spec-auditor: met`. Verification: `14/14` `LaneDW5b` + `8/8` core regressions (`Ravia.Tests`), `6/6` JS ESM `node --check`, `0 B` steady-state GC, max `889` LOC non-test file (`<= 1,000` LOC), all 4 `.Web` Release builds + `M7d.Web.Browser` + `Ravia.Learn.Snippets` clean (`0` warnings/errors).
- [x] **Wave 6A (`D6a` — `M13d`): macOS `<SystemMaterial>` Window Vibrancy (`NSGlassEffectView` / `NSVisualEffectView`), EDR Host Plumbing & OS Low-Power Policy *(after `M12` + `Pre-Wave-6 Sync`)***
  - Wire `WindowOptions.Material` & region-scoped `<SystemMaterial>` (`Glass`, `Sidebar`, `Header`, `Popover`, `HudWindow`, `UnderWindowBackground`) onto Ravia's `CATransaction`-synced `_underlayLayer` + transparent `CAMetalLayer` + `hole_punch.wgsl` pipeline on macOS—probing macOS 26+ `NSGlassEffectView` at runtime with `NSVisualEffectView` (`behindWindow`) fallback, solid theme tint fallback under `PrefersReducedTransparency` or `RaviaTestHost` headless runs, and opaque-fill (`alpha >= 1.0`) idle bypass.
  - Wire Apple EDR headroom queries (`NSScreen.maximumExtendedDynamicRangeColorComponentValue` / iOS `UIScreen.potentialEDRHeadroom`) + `CAMetalLayer.wantsExtendedDynamicRangeContent` when `WindowOptions.EnableEdr == true`, expose OS Low Power Mode (`NSProcessInfo.isLowPowerModeEnabled` / Android `PowerManager.IsPowerSaveMode`) on `AccessibilityPreferences` / `IDeviceInfo` for FX battery throttling, lock cross-OS `INativeWindowBackend` vibrancy/EDR hooks ready for `M9` Windows 11 Mica/Acrylic & Wayland blur, and ship a vibrancy/EDR lab tab in `samples/Ravia.Samples.M8c2a/`.
  - **Converged (`lane/d-w6a`, Path A):** Pure zero-GC `MacOsMaterialPolicy` + runtime macOS 26+ `NSGlassEffectView` probe & semantic `NSVisualEffectView` (`behindWindow`) fallback, non-hit-testing `RaviaMaterialClipView` (`zPosition = -2.0/-1.0`) + `InsetCustom` `!IsDescendantOfRaviaView(hit)` guard, single-authority `OnNativeHostsSyncedInternal` swapchain/window opacity with opaque-root idle bypass & `M14` zero-hole fallback, `(ComponentId, StableKey, ViewKind)`-keyed `MacOsSystemMaterialProvider` with bounded `<= 4` free-list & `InvalidateSystemMaterialProvider()`, Apple Metal EDR (`wantsExtendedDynamicRangeContent` + cross-lane `kCGColorSpaceExtendedSRGB` strictly before `RaviaGpuSurface` creation on macOS & iOS + event-driven headroom observation + dynamic `RenderCapabilities.ExtendedDynamicRange` preserving `_requestedCapabilities`), OS Low Power Mode across macOS (`NSProcessInfoPowerStateDidChangeNotification` main-thread marshaled), iOS (4-arg `AddObserver` on `NSOperationQueue.MainQueue`), Android (`PowerManager.IsPowerSaveMode` + `RECEIVER_NOT_EXPORTED` `AndroidPowerSaveReceiver`), and `MauiEssentialsDeviceInfo`, `M8c2a` Tab 8 `MaterialLab`, `LaneDW6aSnippets.cs`, and `tests/Ravia.Tests/LaneDW6aSystemMaterialEdrLowPowerTests.cs`. Plan: [`lane-d-w6a-system-materials-edr-lowpower.plan.md`](../../plans/lane-d-w6a-system-materials-edr-lowpower.plan.md). Review: 2 rounds dual-lens (`Lens A R2: clear`, `Lens B R2: clear`) + `spec-auditor: met`. Verification: `LaneDW6a` + regressions `65/65` pass (`0 B` steady-state GC, `0` idle frames), live macOS `M8c2a --tab=material --material=underwindow --edr --smoke-check` `0 B` GC / `0` idle frames, Release builds clean on `Ravia.Host.iOS`, `Ravia.Host.Android`, `Ravia.Bridge.MauiEssentials`, `Ravia.Samples.M8c2a`, and `Ravia.Learn.Snippets`, max `951` LOC non-test file (`<= 1,000` LOC).

### [M14 software rendering fallback](../milestones/m14.md)

- [x] **Wave 7A (`D7a` — `M14d.1`, `76f4716`)** macOS bitmap presentation.
  - **Shipped (`76f4716`):** `RaviaRendererSelector` (bounded 8-attempt startup policy over `IRendererStartupProbe`, forced modes, `RAVIA_RENDERER` precedence, validated secondary-window inheritance), `CpuFrameRenderer` + defaulted 3-arg `IFrameRenderer.Resize(..., dpiScale)` (`TryRedrawCached -> false`, `SetTransparentSwapchain(true) -> false`, lease-release-before-throw), `MacOsBitmapFormatPolicy` + `MacOsCoreGraphics` + lock-guarded/autorelease-pooled `MacOsCpuBitmapPresenter` (`CFData` + `CGImageCreate` + `CALayer.contents` + `CATransaction`, `Bgra8Premul`/`Rgba8Premul`/`Rgba8Straight`, non-tight stride, HiDPI, `0 B` steady-state GC), `MacOsWindowBackend.CpuPresentation` (`createMetalLayer: false` + `ActivateCpuPresentationLayer()` + `SystemMaterial`/EDR gating with pre-swap EDR headroom notification), `LaneDShowcasePage` (`IDisposable`), `LaneDW7aSnippets.cs`, and `LaneDW7a*.cs` test suites. Plan: [`lane-d-w7a-macos-bitmap-presenter.plan.md`](../../plans/lane-d-w7a-macos-bitmap-presenter.plan.md).
- [x] **Wave 7B (`D7b` — `M14d.2`, `a465da8`)** Automatic startup and service fallback.
  - **Shipped (`a465da8`, Path A across `D7b-1`..`D7b-7`):** `RaviaRendererCli` (`--renderer=auto|hardware|software|system-software` + `SW1` precedence, `0 B` GC) + `UseRendererArgs`/`UseRendererFailureReporter`, `IRendererFailureReporter`/`RaviaRendererFailureFormatter`/`ConsoleRendererFailureReporter` + main-thread-guarded `MacOsRendererFailureDialog` (`NSAlert`), `MacOsRendererStartupProbe` + `MacOsWindowRendererSession` (`A7b` native adapter-attempt detail retention, GPU surface failure rollback to `ActivateCpuPresentationLayer()`, partial-failure disposal), `MacOsWindowManager.Renderer` (pre-window uncompiled `SoftwareOnly` fast-fail, single-owner primary failure reporting after unattached backend disposal, secondary-window backend inheritance without re-probing `wgpu` + non-modal `RaviaRendererSelectionException`), `MacOsWindowHost` CPU capability clamping / `ClampMetricsForCpuResize` / `windowDidExpose:` hook + null-backend `GpuViewportManager(null)` & `VideoManager(null, null)`, `RaviaApp.SmokeCheck.Software` (`SW2` `FullRender` theme swap + CPU smoke gates) & `WarmupShaderCache` `SW1` skip, `<Video>` CPU fallback & `SyntheticYuvVideoPlayer` DRM non-readback guard, `<MapLibreView>` lazy render-time `MapLibreController.CreateUnavailable` + zero-collision `<Fallback>`, 2D `<MapView>` strict `1x` + `MaxCpuEnqueuesPerFrame = 8` CPU budgeting, upgraded `<ScrollView>`-wrapped `LaneDShowcasePage`, `LaneDW7bSnippets.cs`, and `LaneDW7b*.cs` (`MF1`–`MF8`). Verified: `make test-lane` `139/139` pass (`0 B` steady-state GC, `0` idle frames), `Ravia.Samples.M14` & `Ravia.Learn.Snippets` `0` warnings/errors, live macOS `Ravia.Samples.M14 --tab=d --renderer=software --smoke-check` exit `0` (`BuiltInCpu`, `WgpuInitialized=False`, `HasMetalLayer=False`, `0 B` GC, `0` idle frames, `SW2` ThemeSwap PASS, CPU cache trim PASS), max non-test file `911` LOC (`<= 1,000` LOC). Plan: [`lane-d-w7b-live-startup-and-service-fallback.plan.md`](../../plans/lane-d-w7b-live-startup-and-service-fallback.plan.md).

*(Win32 `HWND` + CPU presentation + Windows bridges moved to [Lane G](lane-g-windows-host.md) `G2`–`G3`; Linux Wayland/X11 + CPU presentation + XDG Portals moved to [Lane H](lane-h-linux-host.md) `H2`–`H3`.)*

### [M15 component-aware rendering and RaviaComponent](../milestones/m15.md)

[Rendering design](../m15-component-authoring.plan.md) · [milestone steps](../milestones/m15.md) · [integration rules](README.md#wave-8-ownership). Only the following M15 exceptions extend historical ownership. Use src/Ravia.Camera.Web/WebCameraAdapterRegistry.cs and host test fixtures. Leave the final call signature to B8c. Own `LaneDM15*Tests.cs` in the relevant test projects, `samples/Ravia.Samples.M15/LaneD/` and this tracker. Shared shell and signatures stay with the serial integrator.

- [x] **Wave 8C (`D8a` — `M15e`)** Host and device validation. Start after all of Wave 8B has merged and passed verification.
  - Design · [Component authoring — A third-party drawing control](../design/m15/component-authoring.md#a-third-party-drawing-control) · [Razor and fragments — Migration and acceptance](../design/m15/razor-and-fragments.md#migration-and-acceptance)
  - Check the existing camera reconciliation fragment owner, offscreen and multi-window isolation. Own device smoke on desktop, iOS and Android. Show an adapter nested in a fragment. Record unavailable checks. T6.
  - **Converged (`lane/d-m15-8c`, Path A, `doc/plans/m15-d8a.{plan,review}.md`, readiness **GO**):** Closed `F3` in `src/Ravia.Camera.Web/WebCameraAdapterRegistry.cs` (244 LOC; eager `SweepStaleMounts` on entry for `!host.IsMounted` & unconditional `host.RootId != _armedRootId` reset, `ReferenceEquals(existing.View, view)` mismatch unbind+replace, post-reconcile `_mounts.Add` on `isNewMount`, unconditional `mount.BoundSession?.UnbindPreviewDom(); mount.BoundSession = null;` in `catch` for clean Frame-3 re-bind, `finally` `ArmPostPruneSweep`; preserved 2-arg `rec.View.Render(ref fb, ownerId)` until `B8c`) and added `<InternalsVisibleTo Include="Ravia.Web.Tests" />` to `Ravia.Camera.Web.csproj` (zero friend access to `Ravia`); implemented non-friend `samples/Ravia.Samples.M15/LaneD/LaneDShowcasePage.cs` (516 LOC; fragment-nested adapter child + owner trace, lazy-on-click reused secondary `ComponentHost` + `FrameArena` probe disposed in `OnUnmount()`, interactive `b.Canvas` tile, `0 B` GC); shipped `tests/Ravia.Web.Tests/LaneDM15CameraAdapterTests.cs` (`D8a-MF1`–`MF3`, `MF7`) and `tests/Ravia.Tests/LaneDM15HostOwnershipTests.cs` (`D8a-MF4`–`MF8` incl. multi-window, `CreateDeferred` mobile root, dual `RaviaEmbeddedRuntime`, GPU+CPU+`CAMetalLayer` `CreateShared` `RaviaOffscreenRenderer`, ownerless fail-fast, leaked-`CanvasScope` recovery, and `#if`-aware Roslyn host audit across `src/Ravia.Host*` + `src/Ravia.Gpu/`).
  - **Review & Verification:** Dual-lens `fresh-context-review-loop` + `spec-auditor` on `Gemini Neon (High)` converged (**Lens A R2: `clear`**, **Lens B R2: `clear`**, **spec-auditor delta: `met`**); `LaneDM15|LaneDW5b` Web tests `18/18` PASS, `LaneDM15` Host tests `5/5` PASS (`0 B` GC). Desktop macOS Release NativeAOT `Ravia.Samples.M15 --tab=d --smoke-check` PASS on GPU (`19.77 ms` swapchain, `32.67 ms` first frame, `39.31 / 42.02 MiB`, `mean=2.854 ms`, `p95=4.844 ms`, `0` idle frames, `0 B` GC/120f) and CPU (`--renderer=software`: `BuiltInCpu`, `12.07 ms` first frame, `SW2` ThemeSwap PASS, `0` idle frames, `0 B` GC/24f). iOS Release `Ravia.Samples.M2c.iOS` built (`0` C# warnings, `0` errors) and passed live iOS Simulator launch smoke (`dev.raviaui.samples.m2c` ALIVE after 3s on `iPhone Duo`, shut down cleanly). Android Release `Ravia.Samples.M2c.Android` built signed APK (`dev.raviaui.samples.m2c-Signed.apk`, `0` warnings, `0` errors); **caveat:** no Android emulator was running (connected physical personal Android phone `SM-S936B`, Android 17, was intentionally left untouched; mobile M15 ownership parity is proven by `CreateDeferred` + `RaviaEmbeddedRuntime` + Roslyn audit, with emulator install smoke deferred to `E8b` post-cutover device pass).

### [M9 queue and launch prompts](../milestones/m9.md#3-order-and-next-step)

Use each item only at its [scheduled window](README.md#m9-integration-windows).

- [x] **M9.1D** after serial M9.0 (`ed7869f`). Extract the Mac host and prove existing startup, embedding and mobile behavior against the frozen interfaces.
  - **Implemented (`lane/d-m9-1d`, Path A, [`doc/plans/m9-1d-macos-host-extraction.plan.md`](../../plans/m9-1d-macos-host-extraction.plan.md), [`doc/plans/m9-1d-macos-host-extraction.review.md`](../../plans/m9-1d-macos-host-extraction.review.md)):**
    - Moved all 54 macOS files out of `src/Ravia.Host/MacOS/**` into `src/Ravia.Host.MacOS/**` (retiring `MacOsWindowHost.cs` and `MacOsWindowManager.Renderer.cs` in favor of shared `Ravia.Host` orchestration), added `MacOsDesktopHostProvider`, `MacOsWindowBackend.LifecycleContext.cs`, `UseMacOsHost()`, and head-only `buildTransitive/Ravia.Host.MacOS.targets` (`Exe`/`WinExe`/`RaviaRegisterDesktopHost == 'true'`, desktop-only + `browser-wasm`/`UsingMicrosoftNETSdkWebAssembly` exclusions, evaluation-time `<RaviaDesktopHostRegistration>` for `RAVHOST001`, `%3B` escaping, `WriteOnlyWhenDifferent`).
    - Decoupled `src/Ravia.Host.iOS/` completely from `Ravia.Host.MacOS` via shared `src/Ravia.Host/AppleMaterialPolicy.cs` and 5 internalized `[LibraryImport]` P/Invokes in `src/Ravia.Host.iOS/IosObjCInterop.cs` (`0` `Ravia.Host.MacOS` references in `Ravia.Host.iOS` `.cs`/`.csproj`).
    - Extracted shared desktop orchestration (`DesktopCoordinatorHostHooks`, `DesktopRendererStartupCoordinator`, `DesktopWindowLoopScheduler`, `DesktopWindowSession`, `DesktopWindowCoordinator`) + public `IDesktopEventPump` + additive `IRaviaWindow.HostContext` (`IBridgeHostContext? HostContext => null;`), fixed UI-thread continuation affinity on async close guards, unified/split `RaviaApp.SmokeCheck.Provider.cs` + `RaviaApp.SmokeCheck.Provider.Cpu.cs`, and wired live `D4` (`IMacOsWindowContext`, `IHostWindowLifecycle`, `WindowGeneration`, non-aliasing `ManagerBridgeHostContext`, `RaviaView` detach/re-attach vs `Dispose()`).
    - **Verification (`-nr:false` across all lane gates):** `solutions/Ravia.Core.slnx -p:RaviaNativeMode=ManagedOnly` `5/5` PASS (`128 ms`); `solutions/Ravia.MacOS.slnx -p:RaviaNativeMode=Source` `15/15` PASS (`5/5` `Ravia.Portable.Tests` + `10/10` `Ravia.Host.MacOS.Tests`); `solutions/Ravia.MacOS.slnx -c Release` `15/15` PASS (`29.06 s`, incl. Release NativeAOT `PublishAot=true` `[ModuleInitializer]` + `RAVHOST001` + double-import idempotency in `MF2`, `0 B` steady-state GC incl. `ref int` `ResolveWaitTimeoutWithFence` in `MF7`, and live Apple Silicon GPU/CPU/embedded `RaviaView` smoke in `MF8`); `Ravia.Host.iOS` Release (`-p:RaviaIosUseXcframework=false`) `0` warnings / `0` errors; `Ravia.Host.Android` Release `0` warnings / `0` errors; `dotnet format whitespace --verify-no-changes` `0` diffs; `DesktopWindowCoordinator` split into `618 + 383` LOC (max moved file `944` LOC `MacOsWindowBackend.SystemMaterialAndEdr.cs`; all `<= 1,000` LOC across 189 checked non-test files); `0` leftover `/tmp/ravia-m9-1d-*` directories; review converged (`Lens A R2: 0C/0H/3M fixed`, `Lens B R2: clear`, `spec-auditor delta: met`); Coordinator serial `M9.1` handoff (`H1`–`H7`) documented in plan §5.2.
  - **Retained Public API Table (moved unchanged in namespace from `Ravia.Host.dll` to `Ravia.Host.MacOS.dll` + additive shared APIs):**
    | Assembly | Namespace | Public Types / Members |
    |---|---|---|
    | `Ravia.Host.MacOS` | `Ravia.Host` | `MacOsBridgeBuilderExtensions` (`UseMacOsHost()`, `UseMacOsBridge()`), `MacOsBridge`, `MacOsBridgeOptions`, `RaviaView` |
    | `Ravia.Host.MacOS` | `Ravia.Host.MacOS` | `MacOsDesktopHostProvider` (`Instance`, `RegisterDefaultDesktopHost()`), `MacOsDesktopHostInfo`, `MacOsNativeViewAdapter<TProps>`, `MacOsCpuBitmapPresenter`, `MacOsRendererFailureDialog` |
    | `Ravia.Host.MacOS` | `Ravia.Host.MacOS.Bridge` | `MacOsBackgroundTasks`, `MacOsRestorationHostSource` |
    | `Ravia.Host` | `Ravia.Host` | `IDesktopEventPump` (new), `INativeWindowBackend` additive defaulted lifecycle/material/main-thread hooks (`BeginClosing()`, `HasPendingMainThreadActions`, `DrainMainThreadActions()`, `ResetPointerButtons()`, `TitleBarStyle`, `SetContentSize()`, callbacks) |
    | `Ravia.Bridge` | `Ravia.Bridge` | `IRaviaWindow.HostContext` (`IBridgeHostContext? HostContext => null;` additive defaulted per-window host context accessor) |
  - **Excess-Abstractions Risk Check (M9 Risk Table):**
    | Abstraction | Concrete OS Variation Justifying It | Production Caller(s) | Failure Mode if Omitted | Steady-State GC |
    |---|---|---|---|---|
    | `IDesktopEventPump` | AppKit `NSApplication` run-loop vs Win32 `MsgWaitForMultipleObjects` vs Linux `epoll`/Wayland dispatch | `DesktopWindowCoordinator`, `DesktopWindowLoopScheduler`, `MacOsWindowManager` | Duplicate lost-wakeup fence / idle sleep bugs across 3 OS hosts | `0 B` |
    | `DesktopWindowCoordinator` / `DesktopWindowSession` / `DesktopWindowLoopScheduler` / `DesktopRendererStartupCoordinator` | Shared multi-window lifecycle, `OnMainWindowClose` async guards, `SW1` renderer fallback, `0%` idle sleep over OS-specific `INativeWindowBackend` | `MacOsWindowManager` (live now), future `Ravia.Host.Windows` & `Ravia.Host.Linux` | 3x copy-pasted teardown / IME / DPI / recovery logic | `0 B` |
    | `IRaviaWindow.HostContext` | Distinct per-window `NSWindow`/`HWND`/`wl_surface` handles + `WindowGeneration` + `IHostWindowLifecycle` | `DesktopWindowSession`, `MF4` / `MF5`, future `M16` `D9a`/`D9b` per-window appearance | `ManagerBridgeHostContext` aliasing a shifting `ActiveHost` corrupts multi-window plugins | `0 B` |
    | `AppleMaterialPolicy` | Shared pure material/EDR capability resolution across macOS and iOS without referencing AppKit | `DesktopWindowSession`, `MacOsMaterialPolicy`, `IosRaviaAppDelegate`, `IosMetalView` | `Ravia.Host.iOS` would keep a compile-time dependency on `Ravia.Host.MacOS` | `0 B` |
  - **Shared Host Conformance Matrix (`Suite Rev 1`, `M9DesktopHostConformanceTests.MF6` + `MF7`):**
    | ID | Contract | Fake Provider | `MacOS (osx-arm64)` | `Windows (win-*)` | `Linux (linux-*)` |
    |---|---|---|---|---|---|
    | `HC-01` | Open & clean close (single-shot `Closing`/`Closed`, idempotent double `Dispose`) | PASS | PASS | Pending (`M9a`) | Pending (`M9b`) |
    | `HC-02` | Multi-window render & focus isolation | PASS | PASS | Pending (`M9a`) | Pending (`M9b`) |
    | `HC-03` | IME composition focus loss calls `DiscardImeMarkedText()` | PASS | PASS | Pending (`M9a`) | Pending (`M9b`) |
    | `HC-04` | Window 2 DPI change (`> 0.0001f`) fires `DpiChanged` on W2 only | PASS | PASS | Pending (`M9a`) | Pending (`M9b`) |
    | `HC-05` | Pointer dispatch & cancel on resign-key | PASS | PASS | Pending (`M9a`) | Pending (`M9b`) |
    | `HC-06` | Idle wait `null` + lost-wakeup fence clears latch before recheck (`null -> 0.0`) | PASS | PASS | Pending (`M9a`) | Pending (`M9b`) |
    | `HC-07` | Surface timeout arms recovery deadline & recovers on scheduled ticket | PASS | PASS | Pending (`M9a`) | Pending (`M9b`) |
    | `HC-08` | App defaults → `IRaviaPlugin` → `ReplaceBridgeService<T>` override before eager root | PASS (`MF5`) | PASS (`MF5`) | Pending (`M9a`) | Pending (`M9b`) |
    | `HC-09` | Recycled numeric OS handle gets strictly higher `WindowGeneration` | PASS (`MF4`) | PASS (`MF4`) | Pending (`M9a`) | Pending (`M9b`) |
    | `HC-10` | Post-open presenter/surface failure disposes unattached backend & probe once | PASS (`MF3`) | PASS (`MF3`) | Pending (`M9a`) | Pending (`M9b`) |
    | `HC-11` | Cross-OS `TryGetHostExtension<T>` returns `false` + Wayland `SupportsNativeViewEmbedding == false` fallback | PASS | PASS | Pending (`M9a`) | Pending (`M9b`) |
    | `HC-12` | Steady-state render/input/scheduler/lifecycle/`MacOsCpuBitmapPresenter` GC delta `== 0 B` | PASS (`MF7`) | PASS (`MF7`) | Pending (`M9a`) | Pending (`M9b`) |
  - **Manual Consumer Trace (Permanent `M9c` Reassessment Control — `M9PublicExtensionProofTests.MF5`):**
    - Verified strictly via public APIs (`Ravia.Bridge`, `Ravia.Host`, `Ravia.Host.MacOS`; zero `InternalsVisibleTo` calls): (1) unregistered `IInventoryScanner` → `ScannerState.Unsupported`; (2) private `RegisterBridgeService<IInventoryScanner>(host => ...)` binding `IMacOsWindowContext` + `IHostWindowLifecycle` with `TryPostMainThreadAction` UI-thread affinity and scope disposal; (3) exact precedence `app-default -> plugin-register -> override-factory -> root-ctor:FakeOverrideScanner` before eager root construction without clobbering `ScannerPlugin`'s `NativeViewAdapter<ScannerPreviewProps>` factory; (4) `NativeViewAdapter<ScannerPreviewProps>` distinct dual mounts, `1,000` equal props = `0` duplicate SDK writes and `0 B` GC, `Hidden` preserves adapter without disposal, unmount disposes once with zero double-release; (5) Wayland `SupportsNativeViewEmbedding == false` fallback keeps scanner service ready while `TryGetHostExtension<IMacOsWindowContext>` returns `false`.
  - **Before/After Apple Silicon Baseline Comparison (`osx-arm64`, Release):**
    | Scenario | `M9.0` Pre-Extraction (NativeAOT `Ravia.Samples.M14` / `M0`) | `M9.1D` Post-Extraction (`MF8` auto-registered `Ravia.Host.MacOS` Release harness) |
    |---|---|---|
    | GPU `Mode=MetalWindow` | Swapchain `12.76–14.75 ms`, 1st frame `21.14–23.66 ms`, `0` idle frames, `O(1)` ThemeSwap PASS, `mean=2.841–3.378 ms`, `0 B` GC/120f | Swapchain `12.16 ms` (`< 50 ms`), 1st frame `28.95 ms` (`< 100 ms`), `0` idle frames, `O(1)` ThemeSwap PASS, `120` Retina frames `mean=1.354 ms / p95=1.378 ms` (`< 8.33 ms`), `8/8` drawables (`0 B` GC), `0 B` GC/120f (`60.77 MiB` JIT CoreCLR; NativeAOT `M0`/`M14` re-verified at Serial `M9.1`) |
    | CPU `Mode=MacOsCpuWindow` (`--renderer=software`) | `WgpuInitialized=False, HasMetalLayer=False`, `0` idle frames, `SW2` ThemeSwap PASS, `mean=8.729 ms`, `0 B` GC/24f | `WgpuInitialized=False, HasMetalLayer=False`, `0` idle frames, `SW2` ThemeSwap PASS, `24` warm CPU frames `mean=0.274 ms / p95=0.343 ms` (`<= 33.3 ms`), CPU image cache trim PASS, `0 B` GC/24f |
    | Embedded `RaviaView.Create<T>` | AppKit `NSView` handle without nested desktop pump | `EMBEDDED_OK gen=1`: detached `NsWindowHandle == 0`, live `NsViewHandle == Handle`, `WindowGeneration > 0`, `Dispose()` fires `Closed` & zeroes `NsViewHandle` |
  - **Actual `M16` Dependencies Audit (for `M9c` Reassessment):**
    - `D9a` (`M16d.1` live per-window appearance switching in `Ravia/App` + `Ravia.Host`) and `D9b` (`M16d.2` platform appearance on iOS/Android/desktop) depend ONLY on `IRaviaWindow.HostContext`, `IBridgeHostContext`, `DesktopWindowSession`, and manual `ConfigureBridge` / `RegisterBridgeService`. **Zero** `M16` slice requires `M9c` automatic plugin package resolution (`ravia.plugins.lock.json`) or `Ravia.App` CNG generated registration.

```text
Take Lane D, M9.1D only. Check the verified revision for serial M9.0 in doc/roadmap/milestones/m9.md §3.
Read AGENTS.md, the M9 decision log, assigned guides in doc/roadmap/design/README.md and the lane playbook.
Extract the Mac host and prove existing startup, embedding and mobile behavior against the frozen interfaces.
Supply a manual consumer trace, host conformance results and actual M16 dependencies for the M9c reassessment.
Follow the slice planning, review and serial integration rules. Return proof and revision to the coordinator.
```

- [x] **M9c.2** after integrated Wave 9A. Build external service and native control fixtures from D5 with manual registration. Hand them to E for the joint test before 9B. Support E after 9D.
  - **Implemented (`lane/d-m9c-2`, Path B locked plan [`doc/plans/m9c-2-reference-plugins.plan.md`](../../plans/m9c-2-reference-plugins.plan.md), [`doc/plans/m9c-prebranch-contract.md`](../../plans/m9c-prebranch-contract.md) pinned on `099897b`):**
    - **Phase 1 — Extracted `src/Ravia.Video.Apple/` (single-TFM `net11.0`, `D3` zero iOS workload required):** Moved `AppleAvFoundationRuntime.cs` and `AppleAvFoundationVideoPlayer.cs` out of `src/Ravia.Video/` into `src/Ravia.Video.Apple/`, added `VideoPlatformPlayerFactory` + thread-safe `Interlocked.Exchange` `RaviaVideo.RegisterDefaultPlatformFactory` (returning previous delegate) + `HasRegisteredPlatformFactory`, promoted `RaviaVideoPlugin` (0-arg ctor), added `AppleRaviaVideo`, public parameterless `AppleVideoPlugin`, `UseAppleVideo()`, and `RegisterAppleVideo()` (zero `[ModuleInitializer]`, `0 B` trim when unused). Verified **zero** Objective-C/AVFoundation/CoreVideo/CoreMedia/QuartzCore P/Invokes and zero `Ravia.Video.Apple` references in `Ravia.Video.dll`.
    - **Phase 2 — First-party `D5` manifests & public parameterless `IRaviaPlugin` entry points:** Packed schema-validated `ravia/ravia.plugin.json` (`PackagePath="ravia/ravia.plugin.json"`) inside `Ravia.Video`, `Ravia.Camera` (`permissions: ["Camera"]` across `macos`/`ios`/`android`/`web`), `Ravia.Audio` (omitting unconditional `Microphone`/`BackgroundAudio`), and `Ravia.WebView` (`permissions: ["Internet"]` on `android`). Promoted all 8 existing adapter plugins (`AppleCameraPlugin`, `AndroidCameraPlugin`, `WebCameraPlugin`, `AppleAudioPlugin`, `AndroidAudioPlugin`, `WebAudioPlugin`, `AppleWebViewPlugin`, `AndroidWebViewPlugin`) to top-level public classes with explicit 0-arg constructors while preserving all `Use*()`/`Register*()` APIs; wired `TryGetHostExtension<RaviaWebHost>` inside `WebCameraPlugin` (`CameraView` DOM adapter + wakeup) and `WebAudioPlugin` (Browser WASM demand-frame wakeup) with graceful bridge-only fallback.
    - **Phase 3 — Hermetic outside-framework reference fixtures (`tests/Ravia.M9c.ExternalFixtures/`):** Zero `RaviaRepoRoot`, zero `InternalsVisibleTo`, zero repo `<ProjectReference>`, standalone `Directory.Build.props`/`Directory.Build.targets`/`Directory.Packages.props`. Shipped `Acme.BarcodeScanner` `2.4.0` (`<BarcodeScannerPreview>` post-`RenderChild` drain + 16-slot drop-oldest `ScannerResultRingBuffer` + `RaviaCallback<string>` + `InMemoryBarcodeScanner*`), official zero-manifest stubs `Acme.BarcodeScanner.{Apple,Windows,Android}` `2.4.0`, community service-only replacement `Community.Acme.Scanner.Linux` `1.1.0` (Wayland & X11, zero preview registration), `Acme.PortableCharts` `1.0.0` (`<SparklineChart>` over `CanvasScope`), `Acme.ViewportProbe` `1.0.0` (`<ViewportProbe>` over `<GpuViewport>` + `IExternalTextureHost`, ctor 4 KiB staging buffer, strict `FrameSeed != _lastPublishedSeed` idle gate, `AllGpu -> None` & `OnUnmount()` unregister, `BuiltInCpu` fallback), and `Acme.ExternalConsumer` (no-native-link Release NativeAOT `PublishAot=true` boundary).
    - **Phase 4 — Verification (`-nr:false`, 100% runnable inside `.worktrees/lane-d`):**
      - All 13 first-party libraries (`Ravia.Video`, `Ravia.Video.Apple`, `Ravia.Camera{,.Apple,.Android,.Web}`, `Ravia.Audio{,.Apple,.Android,.Web}`, `Ravia.WebView{,.Apple,.Android}`) Release builds: `0` warnings / `0` errors.
      - `dotnet test solutions/Ravia.Core.slnx -p:RaviaNativeMode=ManagedOnly -nr:false`: `26/26` PASS.
      - `make test-lane PROJECT=tests/Ravia.Web.Tests/Ravia.Web.Tests.csproj FILTER="FullyQualifiedName~LaneDM9c2|FullyQualifiedName~LaneDW5b"`: `18/18` PASS (4 new `MF8` Web plugin entry-point & `RaviaWebHost` hook tests + 14 `LaneDW5b` regressions).
      - `make test-lane PROJECT=tests/Ravia.Host.MacOS.Tests/Ravia.Host.MacOS.Tests.csproj FILTER="FullyQualifiedName~LaneDM9c2|FullyQualifiedName~M9PublicExtensionProof"`: `2/2` PASS (`MF1`–`MF8`: 9 Ravia packages + 7 external packages packed to local feed, all 8 manifests + 3 zero-manifest stubs + zero-ObjC `Ravia.Video.dll` IL audited, Debug/CoreCLR AND **Release NativeAOT `PublishAot=true`** `Acme.ExternalConsumer` executed exit `0` with `0` trim/AOT warnings, `0 B` steady-state GC over 1,000 frames, `0` idle wakeups, `0` leftover `/tmp/ravia-m9c2-*` dirs).
    - **Coordinator Serial `E → D` Handoff:** Apply §5.2 `H1`–`H7` (`RaviaUi.slnx`/`solutions/Ravia.{MacOS,iOS}.slnx` + `Ravia.Video.Apple`, `Ravia.Tests.csproj` + `VideoAndNativeHostTests.cs` lines 413/421, `Ravia.Samples.M3b` macOS opt-in while leaving Lane F `M10*` untouched, `tools/pack-nuget.sh` 39→40 + `--version` manifest parity check, `learn/docfx.json`, cross-lane `E → D` `RaviaPluginManifestValidator` + `ravia add`/`plugin restore` joint test, and deferred `H7` Android/Web `Ravia.Video` manifest blocks).

```text
Take Lane D, M9c.2 only. Check the recorded M9c decision in §5 and the verified revision for integrated Wave 9A in doc/roadmap/milestones/m9.md §3.
Read AGENTS.md, the M9 decision log, assigned guides in doc/roadmap/design/README.md and the lane playbook.
Build external service and native control fixtures from D5 with manual registration. Hand them to E for the joint test before 9B. Support E after 9D.
Follow the slice planning, review and serial integration rules. Return proof and revision to the coordinator.
```

### [M16 Global styling and runtime appearance](../milestones/m16.md)

[Design](../m16-global-styling.plan.md) · [review](../m16-global-styling.review.md) · [Wave 9 rules](README.md#waves-912-ownership). Use only the listed M16 paths plus this tracker, LaneDM16* tests and the LaneD sample route.

- [x] **Wave 9B (`D9a` — `M16d.1`)** Live appearance switching. Start after Wave 9A and the [verified M9c.1 and M9c.2 handoff](../milestones/m9.md#3-order-and-next-step).
  - Design · [Runtime appearance — Window experiment](../design/m16/runtime-appearance.md#window-experiment)
  - Test inherited defaults, equal-value overrides, reset, late window creation and disposal before queued updates.
  - Register per-window appearance services. Batch changes on the UI thread, retain explicit color scheme and connect palette-only requests to cached redraw. Use mock providers until integration. Verify T4, T6.
  - Scope: `src/Ravia/App/, src/Ravia.Host/`.
  - **Implemented (`lane/d-m16-9b`, Path A locked plan [`doc/plans/m16-d9a.plan.md`](../../plans/m16-d9a.plan.md), critique [`doc/plans/m16-d9a.review.md`](../../plans/m16-d9a.review.md), readiness **GO**, base `1d0b856`):**
    - **Builder registration (`src/Ravia/App/`):** Added `RaviaAppBuilder.Appearance.cs` (`UseStyleProvider`, `UseStyleProviders`, `UseDesignSystem`, `UseColorScheme` valid with 0 providers, `UseAppearance`, fluent-order-independent `BuildConfiguration()` validation) and `RaviaAppConfiguration.{StyleProviders,InitialDesignSystemId,InitialColorScheme,HasAppearanceConfiguration,ResolveInitialColorScheme}` (`0` overhead & byte-identical behavior when unconfigured).
    - **Host appearance runtime (`src/Ravia.Host/`):** Shipped `HostAppearanceCoordinator` (`HostAppearanceCoordinator.cs` 649 LOC + `HostAppearanceCoordinator.Flush.cs` 373 LOC — application-scope `IAppearanceService`, immutable provider table, safe zero-`unsafe` SIMD `float`-span `ThemePalettesEqual`, OS scheme intake, pre-allocated `_cachedFlushAction`, atomic lost-wakeup-free & exception-safe `_flushPosted` latch, reentrant `_flushingSingle` skip, separate immediate vs coalesced window drain with suppressed-flush recovery) and `WindowAppearanceHandle` (Path A double-buffered desired vs published state, independent `InheritsSystem`/`InheritsColorScheme` flags, non-stepping equal-value UI-thread fast path, revert-to-same pending cancellation, atomic late-window snapshot of desired defaults, bounded 32-pass reentrant single-handle drain, desired-state `ToggleColorScheme` for rapid `KeyCode.T`).
    - **Scene, FrameLoop & Desktop/Smoke host wiring:** Added defaulted `IRaviaScene.{StyleInvalidationTarget,AttachAppearanceService,ApplyStyleProvider}`, `ComponentScene.Appearance.cs` (`isFixed: true` `IAppearanceService` cascade honoring `IRaviaBridgeOverrideProvider`, single-authority OS scheme & `KeyCode.T`), `FrameLoopController.Appearance.cs` (`_isSteppingFrame` tear guard, pre-frame flush in `StepCore`, `StyleImpact.PaletteOnly` → `CachedThemeRedraw` / `TryRedrawCached` with `SW2` `FullRender` fallback on `BuiltInCpu`, non-palette → `FullRender` without remounting or losing focus/selection/scroll/capture), `DesktopWindowSession.Appearance.cs` (28-property `WindowScopedBridge` with `TryGetOverride` first + `GetService(typeof(IRaviaBridge)) == this`, `RaviaWindowAppearanceExtensions.TryGetAppearance`, `AppearanceHostWiring` across all 3 `RaviaApp.SmokeCheck*.cs` runners, eager `DisposeSessionAppearance()` inside `MarkClosedForTeardown()`'s `try` block + ctor `try/catch`), and gated `DesktopWindowCoordinator` attachment on `_appConfig is { HasAppearanceConfiguration: true }`.
    - **Showcase, Review & Verification (`T4`, `T6`, `0 B` GC, `<= 1,000` LOC):** Upgraded `samples/Ravia.Samples.M16/LaneD/LaneDShowcasePage.cs` (629 LOC, self-contained 3-window coordinator sandbox with 6-step runner, coalescing batch demo, GPU/CPU toggle, `0 B` GC); `tests/Ravia.Portable.Tests/LaneDM16LiveAppearancePortableTests.cs` (`Ravia.Core.slnx` `ManagedOnly` `32/32` PASS); `tests/Ravia.Tests/LaneDM16LiveAppearanceTests.cs` (filtered `make test-lane` `17/17` PASS incl. `MF1`–`MF8`, `0 B` steady-state GC on coordinator + `FrameLoopController` + `LaneDShowcasePage`, all 19 non-test files `<= 989` LOC); `Ravia.Samples.M16` `TreatWarningsAsErrors=true` `0` warnings / `0` errors; dual-lens fresh-context review + `spec-auditor` converged (**Lens A R2 delta: `clear`**, **Lens B R2 delta: `clear`**, **spec-auditor R2: `met`**).
    - **Serial `F2` Integration Handoff:** Connect `B9b` generated `IStyleProvider` tables via `RaviaAppBuilder.UseAppearance(...)` and verify `A9b`'s selective memoization invalidation receives `HostAppearanceCoordinator`'s `ComponentHost.InvalidateStyles(version, impact)` (switching a cached fragment in Window B and counting remeasurement); `samples/Ravia.Samples.M16/Program.cs` can switch from `M16ShowcaseScene` to `RaviaAppBuilder.UseAppearance(...)` during `F2` / `E9b`.
- [x] **Wave 9E (`D9b` — `M16d.2`)** Platform appearance. Start after Wave 9D and the [verified M9c.3 handoff](../milestones/m9.md#3-order-and-next-step).
  - Design · [Runtime appearance — Window experiment](../design/m16/runtime-appearance.md#window-experiment)
  - Check native input overlays, system changes, two windows, headless CPU, high contrast and reduced transparency. Exercise switching with focused input and an active pointer capture. Verify T4, T6.
  - Scope: `src/Ravia.Host.iOS/, src/Ravia.Host.Android/, src/Ravia.Host/` (+ post-`M9.1D` `src/Ravia.Host.MacOS/`).
  - **Implemented (`lane/d-m16-9e`, Path A locked plan [`doc/plans/m16-d9b.plan.md`](../../plans/m16-d9b.plan.md), critique [`doc/plans/m16-d9b.review.md`](../../plans/m16-d9b.review.md), readiness **GO**, base `f3b341f7`, converged: `Lens A R2: clear`, `Lens B R2: clear`, `spec-auditor R2: met`):**
    - **Shared host core (`src/Ravia.Host/`):** Added `Volatile.Write`/`Volatile.Read`-synchronized `HostAppearanceCoordinator.TryReloadProvider(IStyleProvider?)` (rejecting `null`/invalid/`Version == 0`/stale/unregistered/disposed with `0` mutation) and `providerChanged` `metadataController` gate in `WindowAppearanceHandle` (`StyleImpact.None` updates `ActiveStyleProvider` with `0` frames); extended `AppearanceHostWiring` with two-phase `CreateCoordinatorAndRegisterBridge(..., registerOnBridge)` + `AttachSceneToCoordinator(...)` rollback; updated `RaviaEmbeddedRuntime` with two-phase wiring before `ApplyToHost` (`registerOnBridge: _ownsBridge` preserving caller `SharedBridge`), ctor `try/catch` cleanup with `CancelShutdownToken()`, optional `initialAccessibilityPreferences` + `postAppearanceFlush`; added pure zero-GC `MobileOverlayAppearancePolicy` (`EvaluateIosReloadInputViews`, `ShouldUpdateAndroidLayoutParams`, `NormalizeAndroidFontWeight`).
    - **macOS host & embedded `RaviaView` (`src/Ravia.Host.MacOS/`):** Added `MacOsEmbeddedMetalView.Preferences.cs` observing `effectiveAppearance`, `NSWorkspaceAccessibilityDisplayOptionsDidChangeNotification`, and `NSProcessInfoPowerStateDidChangeNotification` via atomic `_preferencesRefreshPending` drained in `DrainWakeupImp` before `_onStepFrame()`, targeted `removeObserver:name:object:`, refresh in `ViewDidMoveToWindowImp`, and `_wakeupLock` disposal barrier in `MacOsEmbeddedMetalView.PostWakeup`/`Dispose`; wired `RaviaView.Appearance`, initial OS preferences, coalesced `TryPostCoalescedAction`, and `NeedsFrame`-gated main-thread wakeups.
    - **iOS host (`src/Ravia.Host.iOS/`):** Added `IosRaviaAppDelegate.Appearance.cs` (two-phase wiring, shutdown-only `TryPostAppearanceAction` guard, `Appearance` property, disposal); updated `IosMetalView` (`TraitCollection.AccessibilityContrast == High`, dirty-gated `RequestFrame()`, `MovedToWindow` trait sync), `IosTextInputOverlay` (deferred `ReloadInputViews()` during `MarkedTextRange`, flushed on composition end/`UnmarkText`, sibling flag clearing), and `RaviaView` (initial prefs, null-safe `OnAfterMainThreadAction` display-link wakeup, `public new IAppearanceService? Appearance`).
    - **Android host (`src/Ravia.Host.Android/`, `AndroidChoreographerDriver.cs` untouched):** Added shared `AndroidAccessibilityPreferencesReader` + JNI-peer-safe `AndroidAccessibilitySettingsObserver` (`ContentObserver` on `MainLooper`, `UnregisterAndDetach`) + JNI-peer-safe `AndroidPowerSaveReceiver.Detach()`; added `AndroidRaviaActivity.Appearance.cs` (two-phase wiring, cached async `Handler(Looper.MainLooper!)` `TryPostAppearanceAction`, `Appearance`, live observer on `OnStart`/`OnStop`, `renderIfDirty: false` Choreographer-paced preference sync); updated `AndroidTextInputOverlay` (skip `LayoutParams` reallocation on unchanged pixel bounds, apply `spec.FontWeight`, reset `_hasStyledOnce` & `_hasLayoutOnce` in `ReleaseEditors()`); updated `RaviaView` (initial prefs, cached async `Handler(Looper.MainLooper!)` `TryPostCoalescedAction`, live `ContentObserver` + detached `AndroidPowerSaveReceiver`, `OnConfigurationChanged`/`OnAttachedToWindow`/`OnHostActivityStarted` sync with `renderIfDirty: false`, null-safe `OnAfterMainThreadAction` Choreographer wakeup, `Appearance`).
    - **Showcase & Tests (`MF1`–`MF8`, `T4`, `T6`, `0 B` GC, `<= 1,000` LOC):** Split `samples/Ravia.Samples.M16/LaneD/LaneDShowcasePage.cs` (642 LOC) + `LaneDShowcasePage.PlatformAppearance.cs` (328 LOC) with focused `<TextInput>` live switch, `PointerCapture` drag pad, HC/RT opaque fallback toggles, and `F5` invalid-reload probe; added `LaneDM16PlatformAppearancePortableTests` (`Ravia.Core.slnx` `ManagedOnly`: `11/11` PASS), `LaneDM16PlatformAppearanceTests` (`Ravia.Tests` `LaneDM16`: `20/20` PASS covering `MF1`–`MF8` incl. active `PointerCapture` `0 B` GC loop + `D9a`), and `LaneDM16MacOsAppearanceTests` (`Ravia.Host.MacOS.Tests` `LaneDM16`: `3/3` PASS). All 21 modified/added non-test files `<= 935` LOC (hard gate `<= 1,000`).
    - **Builds, Live Smoke & Device/Simulator Accounting:**
      - `Ravia.Host.MacOS` (`-c Release`): `0` warnings / `0` errors.
      - `Ravia.Host.iOS` (`-c Release -p:RaviaIosUseXcframework=false`): `0` warnings / `0` errors (`0` `Microsoft.Maui.Controls`).
      - `Ravia.Host.Android` (`-c Release`): `0` warnings / `0` errors (`0` `Microsoft.Maui.Controls`).
      - `Ravia.Samples.M16` (`-p:TreatWarningsAsErrors=true`, Debug + Release): `0` warnings / `0` errors.
      - Live macOS `Ravia.Samples.M16 --tab=d --renderer=software --smoke-check` (Release, `BuiltInCpu`, `WgpuInitialized=False`, `HasMetalLayer=False`): **PASS** (`Engine First Frame=58.22 ms`, `Live Idle Frames=0`, `SW2 ThemeSwap=PASS`, `GC=0 B`).
      - Live macOS `Ravia.Samples.M16 --tab=d --smoke-check` (Release MetalWindow under parallel-wave host CPU load): `Live Idle Frames=0`, `O(1) ThemeSwap=PASS`, `120 Retina Frames mean=1.934 ms / p95=2.911 ms`, `GC=0 B` (cold swapchain/first-frame wall time affected by concurrent sibling builds; full Release NativeAOT cold-start gate runs in Coordinator serial integration).
      - **Unavailable live device/simulator checks (explicitly recorded):** `adb devices` reported `0` attached Android devices/emulators and `xcrun simctl list devices booted` reported `0` booted iOS simulators during this parallel wave; iOS/Android host libraries verified via Release builds + portable/desktop `MobileOverlayAppearancePolicy` & `NativeTextInputOverlayCoordinator` unit tests (`MF1`, `MF7`).
    - **Serial Integration Handoff (`F5` & Full Gates):** Run full `make ci`, `make aot-check`, `make aot-check-mobile`, and `F5` (`B9e + D9b`) compiler+host stylesheet reload retention test via `HostAppearanceCoordinator.TryReloadProvider`.

### [M17 Geometry and editing foundations](../milestones/m17.md)

[Design](../m17-geometry-editing.plan.md) · [review](../m17-geometry-editing.review.md) · [Wave 10 rules](README.md#waves-912-ownership). Use only the listed M17 paths plus this tracker, LaneDM17* tests and the LaneD sample route.

- [ ] **Wave 10B (`D10a` — `M17c.2`)** Input adapters. Start after all of Wave 10A has merged and passed verification.
  - Design · [Viewport and interaction — Capture state machine](../design/m17/viewport-and-interaction.md#capture-state-machine)
  - Exercise capture cancellation, touch versus scrolling, modifier routing and pen or mouse input using the merged tracker. Use the fixed viewport fixture until integration. Verify T3, T6.
  - Scope: `src/Ravia.Host/, src/Ravia.Host.iOS/, src/Ravia.Host.Android/`.

### [M18 Drawing, visualization and property inspection](../milestones/m18.md)

[Design](../m18-drawing-visualization.plan.md) · [review](../m18-drawing-visualization.review.md) · [Wave 11 rules](README.md#waves-912-ownership). Use only the listed M18 paths plus this tracker, LaneDM18* tests and the LaneD sample route.

- [ ] **Wave 11C (`D11a` — `M18c.2`)** Mobile editing. Start after all of Wave 11B has merged and passed verification.
  - Design · [Drawing — Tool protocol](../design/m18/drawing.md#tool-protocol)
  - Exercise pen, touch, pinch arbitration, IME, screen reader and accessible numeric alternatives using merged 11B APIs. Own devices and record follow-up cases for the new handles. Verify T2, T6.
  - Scope: `tests/Ravia.Tests/, samples/Ravia.Samples.M18/LaneD/`.
- [ ] **Wave 11E (`D11b` — `M18g.2`)** Device validation. Start after all of Wave 11D has merged and passed verification.
  - Design · [Drawing — Path editor](../design/m18/drawing.md#path-editor) · [Visualization — Dense data and third-party series](../design/m18/visualization.md#dense-data-and-third-party-series) · [Property inspector — Acceptance](../design/m18/property-inspector.md#acceptance)
  - Repeat 11C traces on merged handles, overlays and dense charts. Verify cancellation, undo and platform accessibility. Report outstanding physical-device coverage. Verify T2, T6.
  - Scope: `tests/Ravia.Tests/, samples/Ravia.Samples.M18/LaneD/`.

### [M19 Professional workspaces and developer tools](../milestones/m19.md)

[Design](../m19-professional-workspaces.plan.md) · [review](../m19-professional-workspaces.review.md) · [Wave 12 rules](README.md#waves-912-ownership). Use only the listed M19 paths plus this tracker, LaneDM19* tests and the LaneD sample route.

- [ ] **Wave 12A (`D12a` — `M19a.2`)** Window integration. Start after M19.0 has merged and passed verification.
  - Design · [Docking — Moving a panel to another host](../design/m19/docking.md#moving-a-panel-to-another-host)
  - Require a destination factory for detach. Test remount under the destination appearance and rollback on failure.
  - Adapt IWindowManager to the frozen panel session interface. Simulate failed opening, secondary close and display loss. Show same-window fallback on platforms without floating windows. Verify T2, T3.
  - Scope: `src/Ravia.Docking/Hosting/, src/Ravia.Host/`.
- [ ] **Wave 12C (`D12b` — `M19a.5`)** Restore workspace. Start after all of Wave 12B has merged and passed verification.
  - Design · [Docking — Persistence and acceptance](../design/m19/docking.md#persistence-and-acceptance) · [Commands and diagnostics — Replay experiment](../design/m19/commands-and-diagnostics.md#replay-experiment) · [Docking workspace](../design/m19/docking.md#docking-reference)
  - Serialize versioned bounded layout data through an opt-in restoration adapter. Test invalid data, missing panels, stale display bounds, DPI changes and app restart. Verify T1, T3.
  - Scope: `src/Ravia.Docking/Restoration/`.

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

Mandatory Multi-Model Workflow (Wave 3b — Slice D3b: `Ravia.Billing`, `Ravia.PushNotifications` & Android `.aar` Auto-Build Parity):
1. Run `plan-critique-loop` (`doc/plans/lane-d-w3b-billing-and-push.plan.md`) with a contrasting model for `plan-critic`, wrapping official Apple `StoreKit 2` (Swift `.xcframework`) + Google Play `billing-ktx` v7 (Kotlin `.aar`) and APNs + `firebase-messaging` (`.aar`) with `InMemory*` fakes, AND extending `tools/Ravia.AppleNativeBuild.targets` with `tools/Ravia.AndroidNativeBuild.targets` (`ensure-android-aar.sh`, opt-out `-p:RaviaSkipAndroidNativeBuild=true`) across `Ravia.Camera.Android`, `Ravia.Billing.Android`, and `Ravia.PushNotifications.Android`. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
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

### Wave 4a Prompt (`D4a` — `M11c` `Ravia.WebView` v1.1 `ravia-asset://` Bundle Scheme & Typed JSON RPC)

```text
You are working as the **Lane D (WebView v1.1 `"use dom"` Bundle Hosting)** agent in `.worktrees/lane-d` (`D3c` is merged on `main`). Independent `Lane F` is a non-blocker.

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m11.md` (`X4`, `F1`), `doc/roadmap/known-issues-later.md`, and `doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md`.

Mandatory Multi-Model Workflow (Wave 4a — Slice D4a / M11c: `Ravia.WebView` v1.1 `ravia-asset://` Bundle Hosting & Typed `JsonTypeInfo<T>` RPC):
1. Run `plan-critique-loop` (`doc/plans/lane-d-w4a-webview-assets-and-typed-rpc.plan.md`) with a contrasting model for `plan-critic`, covering `WKURLSchemeHandler` (`ravia-asset://{packageId}/...`) on Apple + `WebViewAssetLoader` (`https://{packageId}.appassets.ravia.local/...`) on Android backed zero-reflection by `RaviaAssetPackage`, `AllowedBridgeOrigins` logical origin normalization, 1-shot frozen snapshot backdrop (`WKWebView.takeSnapshot` / Android `WebView` bitmap -> GPU image slot, evicted on un-occlude, `0 B` steady-state GC) while occluded by `OverlayPortal`, `PostJson<T>` / `TryDeserialize<T>` (`JsonTypeInfo<T>`) extensions, `WebViewOptions` ephemeral/cookie policy + macOS cold-load `OverlayInputSnapshot` fix, and an embedded multi-file ES-module widget demo in `samples/Ravia.Samples.M8c2a/`. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` steady-state GC, `0 B` trim overhead when unused, `<= 1,000` LOC), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `D4a`, and stop for two-approval landing on `main`.
```

### Wave 4b Prompt (`D4b` — `M11e` SwiftUI/Compose `NativeViewAdapter<TProps>` over `InteractiveOverlay`)

```text
You are working as the **Lane D (Declarative Native View Hosting)** agent in `.worktrees/lane-d` (`D4a` is merged on `main`).

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m11.md` (`X6`), and `doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md`.

Mandatory Multi-Model Workflow (Wave 4b — Slice D4b / M11e Runtime Half: SwiftUI & Jetpack Compose `NativeViewAdapter<TProps>`):
1. Run `plan-critique-loop` (`doc/plans/lane-d-w4b-native-view-adapter.plan.md`) with a contrasting model for `plan-critic`, covering typed `NativeViewAdapter<TProps>` + `<NativeView>` mounting `UIHostingController`/AppKit `NSView` on Apple and `ComposeView`/`android.view.View` on Android over `NativeHostLayer.InteractiveOverlay` (prop diffing without per-frame allocations, popover occlusion, `0.0%` idle CPU, and interactive showcase in `samples/Ravia.Samples.M8c2a/` or `M2c`). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` steady-state GC, `<= 1,000` LOC), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `D4b`, and stop for two-approval landing on `main`.
```

### Wave 4c Prompt (`D4c` — `M11g` Opt-In NativeAOT `Ravia.Sqlite` & Shared App-Group Storage)

```text
You are working as the **Lane D (Local-First Storage & Shared App Containers)** agent in `.worktrees/lane-d` (`D4b` and pre-wave `src/Ravia.Sqlite/Ravia.Sqlite.csproj` stub are merged on `main`).

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m11.md` (`X7`), and `doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md`.

Mandatory Multi-Model Workflow (Wave 4c — Slice D4c / M11g: Opt-In NativeAOT `Ravia.Sqlite` & Shared App-Group Storage):
1. Run `plan-critique-loop` (`doc/plans/lane-d-w4c-sqlite-and-app-groups.plan.md`) with a contrasting model for `plan-critic`, covering NativeAOT-clean `Ravia.Sqlite` (`IsAotCompatible=true`, zero reflection, parameterized UTF-8 bindings, `[RaviaSqlRow]` or span reader, table-keyed `IRaviaObservable` invalidation for `Observe(...)` at `0 B` render GC), `IAppDirectories.GetSharedContainerPath(string groupId)` across macOS/iOS App Groups & Android, and an offline-first sample + WidgetKit/Glance companion data-sharing Learn guide. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` when unreferenced, `<= 1,000` LOC), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `D4c`, and stop for two-approval landing on `main`.
```

### Wave 5A Prompt (`D5a` — `M12d.1` Full `Ravia.Bridge` Browser Parity & Storage)

```text
You are working as the **Lane D (Browser Platform Bridges & Storage)** agent in `.worktrees/lane-d` (`D1`–`D4c` are merged on `main`). Sibling lanes `A5a` (`src/Ravia.WebGpu/`) and `B6a` (`src/Ravia.Compiler/`, `src/Ravia.Web/Rendering/`) may run concurrently; independent `Lane F` (`M10`) and separate `M9` (Windows/Linux) are non-blockers.

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m12.md` (`W7`), `src/Ravia.Web/Bridges/`, `src/Ravia.Web/wwwroot/ravia-bridges.js`, and `doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md`.
Strict Boundaries: edit ONLY `src/Ravia.Web/Bridges/`, `src/Ravia.Web/wwwroot/ravia-bridges.js`, `samples/Ravia.Samples.M7d.Web/Showcases/WebBridgesShowcase.ravia` (+ `.ravia.cs`; Option 0A — Coordinator wires tabs & `M7d.Web.Browser` `.csproj` link at merge), `tests/Ravia.Web.Tests/LaneDW5a*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneDW5aSnippets.cs`, and this file. Do NOT edit `src/Ravia.Web/Rendering/`, `src/Ravia.Web/RaviaWebHost.cs`, `src/Ravia.Web/wwwroot/ravia-web.*`, `src/Ravia.WebGpu/`, `src/Ravia.Compiler/`, `src/Ravia.Bridge/`, `src/Ravia.Sqlite/`, `RaviaUi.slnx`, any `.csproj` files, or `doc/roadmap/progress.md`.

Mandatory Multi-Model Workflow (Wave 5A — Slice D5a / M12d.1: Full `Ravia.Bridge` Browser Parity & Storage):
1. Run `plan-critique-loop` (`doc/plans/lane-d-w5a-web-bridges-parity.plan.md`) with a contrasting model for `plan-critic`, locking fork `W7` (`[JSImport]` browser adapters for `IWebAuthenticator` OIDC PKCE + URL scrubber, WebAuthn `IBiometrics`, `IFileDialog`, `IShare`, `IGeolocation`, `IPreferences`/`ISecureStore`/`IRestorationState`, `IConnectivity`, `IWakelock`, `INotifications`, `IDeepLinkService`, `IAppDirectories` with full headless mockability and `0 B` trim overhead when unused). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` steady-state GC, `<= 1,000` LOC), verify with `make test-lane PROJECT=tests/Ravia.Web.Tests/Ravia.Web.Tests.csproj FILTER=LaneDW5a`, converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `D5a`, and stop for serial landing on `main`.
```

### Wave 5C Prompt (`D5b` — `M12d.2` Opt-In Web Media & Map Adapters)

```text
You are working as the **Lane D (Web Media & MapLibre Adapters)** agent in `.worktrees/lane-d` (Waves 5A–5B are merged on `main`). Sibling lanes `C5b` (`Ravia.RichText`/`Ravia.A2Ui`) and `E5a` (`Ravia.Cli`/`templates/`) may run concurrently.

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m12.md` (`W4`), `samples/Ravia.Samples.M7d.Web/WebMediaAdapters.cs`, and `doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md`.

Mandatory Multi-Model Workflow (Wave 5C — Slice D5b / M12d.2: Opt-In Web `<Video>`, `Ravia.MapLibre`, `Ravia.Audio` & `Ravia.Camera` Adapters):
1. Run `plan-critique-loop` (`doc/plans/lane-d-w5b-web-media-and-maplibre.plan.md`) with a contrasting model for `plan-critic`, locking fork `W4` (trim-safe opt-in `UseWebVideo`, `UseWebMapLibre` over `maplibre-gl` matching `M5c.3`, `UseWebAudio` over Web Audio `AudioContext` + `MediaRecorder`, and `UseWebCamera` over `getUserMedia` + `BarcodeDetector`, keeping unused stacks at `0 B` WASM overhead). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` steady-state GC, `<= 1,000` LOC), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `D5b`, and stop for serial landing on `main`.
```

### Wave 6A Prompt (`D6a` — `M13d` macOS `<SystemMaterial>` Window Vibrancy, EDR Host & OS Low-Power Policy)

```text
You are working as the **Lane D (Desktop System Materials, EDR Host & Battery Policy)** agent in `.worktrees/lane-d` (`M12` Waves 5A–5D and the `Pre-Wave-6` `WindowMaterial`/`EnableEdr` sync are merged on `main`). Sibling lanes `A6a` (`native/ravia_native/`, `src/Ravia.Gpu/`) and `B7a` (`src/Ravia.Compiler/`, `src/Ravia.Web/Rendering/`) may run concurrently; independent `Lane F` (`M10`) and separate `M9` (Windows/Linux) are non-blockers.

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m13.md` (`FX5`, `FX6`), `src/Ravia.Host/MacOS/MacOsWindowBackend.NativeHost.cs`, `src/Ravia.Host/WindowOptions.cs`, and `doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md`.
Strict Boundaries: edit ONLY `src/Ravia.Host/`, `src/Ravia.Host.iOS/`, `src/Ravia.Host.Android/`, `src/Ravia.Bridge/`, `src/Ravia.Bridge.MauiEssentials/`, `samples/Ravia.Samples.M8c2a/`, `tests/Ravia.Tests/LaneDW6a*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneDW6aSnippets.cs`, and this file.

Mandatory Multi-Model Workflow (Wave 6A — Slice D6a / M13d: macOS `<SystemMaterial>` Window Vibrancy, EDR Host & Low-Power Policy):
M13 compatibility check for M14 — Verify a readable opaque window background with system materials and EDR disabled. Avoid transparent holes when no underlay exists.
1. Run `plan-critique-loop` (`doc/plans/lane-d-w6a-system-materials-edr-lowpower.plan.md`) using `gemini-4-neon-high` for `plan-critic`, locking fork `FX5` (`WindowOptions.Material` + `<SystemMaterial>` composing macOS 26+ `NSGlassEffectView` / `NSVisualEffectView` `behindWindow` inside `CATransaction`-synced `_underlayLayer` + transparent `CAMetalLayer` + hole-punch, solid tint fallback in `RaviaTestHost` & `PrefersReducedTransparency`, opaque-fill idle bypass, Apple EDR headroom & `wantsExtendedDynamicRangeContent`, OS Low Power Mode notification across macOS/iOS/Android, cross-OS `INativeWindowBackend` hooks ready for `M9` Windows Mica/Acrylic & Wayland blur, and an interactive vibrancy/EDR tab in `samples/Ravia.Samples.M8c2a/`). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` steady-state GC, `0.0%` idle CPU, `<= 1,000` LOC per non-test file), verify with `make test-lane PROJECT=tests/Ravia.Tests/Ravia.Tests.csproj FILTER=LaneDW6a` plus Release iOS/Android host builds, converge `fresh-context-review-loop` (`gemini-4-neon-high` Lens A + `gemini-4-neon-high` Lens B) + `spec-auditor`, tick `D6a`, and stop for serial landing on `main`.
```

### Wave 7A prompt (`D7a` — macOS bitmap presentation)

```text
Run Lane D slice D7a (M14d.1) once the M14.0 types and fixtures have landed. Read AGENTS.md, doc/roadmap/lanes/README.md, doc/roadmap/milestones/m14.md and this lane tracker. Follow the planning, readiness, review and serial merge rules in the lane playbook.

Present a synthetic CPU buffer without requiring a Metal surface. Test row stride, buffer lifetime, HiDPI, resize, expose, multiple windows and teardown. Use fake adapters to test the M14 selection policy while A7a builds the renderer.

Limit product changes to src/Ravia.Host*/ and, for service fallbacks, src/Ravia.Video/, src/Ravia.Maps/ and src/Ravia.MapLibre/. Include a runnable samples/Ravia.Samples.M14/D/ page, tests/Ravia.Tests/LaneDW7a*.cs and a dedicated Learn snippet. Keep shared contracts, routes and packaging with the coordinator. Track this slice here and in doc/plans/.
```

### Wave 7B prompt (`D7b` — Automatic startup and service fallback)

```text
Run Lane D slice D7b (M14d.2) after the Wave 7A benchmark review. Read AGENTS.md, doc/roadmap/lanes/README.md, doc/roadmap/milestones/m14.md and this lane tracker. Follow the planning, readiness, review and serial merge rules in the lane playbook.

Connect the real CPU presenter and renderer, honoring explicit modes and bounded adapter attempts. Handle failed surface creation before a GPU exists. Guard viewport, video, map and image service setup, retain accessible placeholders and show an actionable native error if all options fail. Test IME, resize, disposal and existing transient surface recovery.

Limit product changes to src/Ravia.Host*/ and, for service fallbacks, src/Ravia.Video/, src/Ravia.Maps/ and src/Ravia.MapLibre/. Include a runnable samples/Ravia.Samples.M14/D/ page, tests/Ravia.Tests/LaneDW7b*.cs and a dedicated Learn snippet. Keep shared contracts, routes and packaging with the coordinator. Track this slice here and in doc/plans/.
```

### Wave 8C prompt (`D8a` — Host and device validation)

```text
Take Lane D, D8a (M15e) only. Confirm all of Wave 8B has merged and passed verification before starting.
Read doc/roadmap/design/m15/component-authoring.md#a-third-party-drawing-control and doc/roadmap/design/m15/razor-and-fragments.md#migration-and-acceptance. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/m15-component-authoring.plan.md and its review, doc/roadmap/milestones/m15.md and the M15 checklist in doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md.
Follow the lane playbook for planning, readiness and fresh-context review. Stay within the assigned paths.
Check the existing camera reconciliation fragment owner, offscreen and multi-window isolation. Own device smoke on desktop, iOS and Android. Show an adapter nested in a fragment. Record unavailable checks. T6.
Verify the LaneD showcase in samples/Ravia.Samples.M15. Keep the existing Render signature. Use filtered make test-lane checks and leave full gates to serial integration.
Record evidence, review verdict and outstanding checks in this lane.
```

### Wave 9B prompt (`D9a` — Live appearance switching)

```text
Take Lane D, D9a (M16d.1) only after Wave 9A and M9c.1 and M9c.2 are merged and verified. Confirm the post-plugin base in doc/roadmap/milestones/m9.md §3.
Read doc/roadmap/design/m16/runtime-appearance.md#window-experiment. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Test inherited defaults, equal-value overrides, reset, late window creation and disposal before queued updates.
Read AGENTS.md, doc/roadmap/milestones/m16.md, doc/roadmap/m16-global-styling.plan.md, its review, and the M16 queue in doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia/App/, src/Ravia.Host/ plus assigned tests, showcase and tracker.
Register per-window appearance services. Batch changes on the UI thread, retain explicit color scheme and connect palette-only requests to cached redraw. Use mock providers until integration.
Verify T4, T6 and samples/Ravia.Samples.M16/LaneD/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 9E prompt (`D9b` — Platform appearance)

```text
Take Lane D, D9b (M16d.2) only after Wave 9D and M9c.3 are merged and verified. Confirm the post-plugin base in doc/roadmap/milestones/m9.md §3.
Read doc/roadmap/design/m16/runtime-appearance.md#window-experiment. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m16.md, doc/roadmap/m16-global-styling.plan.md, its review, and the M16 queue in doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Host.iOS/, src/Ravia.Host.Android/, src/Ravia.Host/ plus assigned tests, showcase and tracker.
Check native input overlays, system changes, two windows, headless CPU, high contrast and reduced transparency. Exercise switching with focused input and an active pointer capture.
Verify T4, T6 and samples/Ravia.Samples.M16/LaneD/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 10B prompt (`D10a` — Input adapters)

```text
Take Lane D, D10a (M17c.2) only after all of Wave 10A is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m17/viewport-and-interaction.md#capture-state-machine. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m17.md, doc/roadmap/m17-geometry-editing.plan.md, its review, and the M17 queue in doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Host/, src/Ravia.Host.iOS/, src/Ravia.Host.Android/ plus assigned tests, showcase and tracker.
Exercise capture cancellation, touch versus scrolling, modifier routing and pen or mouse input using the merged tracker. Use the fixed viewport fixture until integration.
Verify T3, T6 and samples/Ravia.Samples.M17/LaneD/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 11C prompt (`D11a` — Mobile editing)

```text
Take Lane D, D11a (M18c.2) only after all of Wave 11B is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m18/drawing.md#tool-protocol. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m18.md, doc/roadmap/m18-drawing-visualization.plan.md, its review, and the M18 queue in doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md.
Follow the lane planning, readiness and fresh review rules. Work within tests/Ravia.Tests/, samples/Ravia.Samples.M18/LaneD/ plus assigned tests, showcase and tracker.
Exercise pen, touch, pinch arbitration, IME, screen reader and accessible numeric alternatives using merged 11B APIs. Own devices and record follow-up cases for the new handles.
Verify T2, T6 and samples/Ravia.Samples.M18/LaneD/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 11E prompt (`D11b` — Device validation)

```text
Take Lane D, D11b (M18g.2) only after all of Wave 11D is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m18/drawing.md#path-editor and doc/roadmap/design/m18/visualization.md#dense-data-and-third-party-series and doc/roadmap/design/m18/property-inspector.md#acceptance. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m18.md, doc/roadmap/m18-drawing-visualization.plan.md, its review, and the M18 queue in doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md.
Follow the lane planning, readiness and fresh review rules. Work within tests/Ravia.Tests/, samples/Ravia.Samples.M18/LaneD/ plus assigned tests, showcase and tracker.
Repeat 11C traces on merged handles, overlays and dense charts. Verify cancellation, undo and platform accessibility. Report outstanding physical-device coverage.
Verify T2, T6 and samples/Ravia.Samples.M18/LaneD/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 12A prompt (`D12a` — Window integration)

```text
Take Lane D, D12a (M19a.2) only after M19.0 is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m19/docking.md#moving-a-panel-to-another-host. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Require a destination factory for detach. Test remount under the destination appearance and rollback on failure.
Read AGENTS.md, doc/roadmap/milestones/m19.md, doc/roadmap/m19-professional-workspaces.plan.md, its review, and the M19 queue in doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Docking/Hosting/, src/Ravia.Host/ plus assigned tests, showcase and tracker.
Adapt IWindowManager to the frozen panel session interface. Simulate failed opening, secondary close and display loss. Show same-window fallback on platforms without floating windows.
Verify T2, T3 and samples/Ravia.Samples.M19/LaneD/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 12C prompt (`D12b` — Restore workspace)

```text
Take Lane D, D12b (M19a.5) only after all of Wave 12B is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m19/docking.md#persistence-and-acceptance and doc/roadmap/design/m19/commands-and-diagnostics.md#replay-experiment and doc/roadmap/design/m19/docking.md#docking-reference. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m19.md, doc/roadmap/m19-professional-workspaces.plan.md, its review, and the M19 queue in doc/roadmap/lanes/lane-d-hosts-bridges-plugins.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Docking/Restoration/ plus assigned tests, showcase and tracker.
Serialize versioned bounded layout data through an opt-in restoration adapter. Test invalid data, missing panels, stale display bounds, DPI changes and app restart.
Verify T1, T3 and samples/Ravia.Samples.M19/LaneD/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```
