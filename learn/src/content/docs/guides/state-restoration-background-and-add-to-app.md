---
title: State Restoration, Background Tasks & Add-to-App RaviaView
description: Persist navigation, scroll offsets, and form drafts across mobile process death, schedule OS background tasks with cold-wakeup safety, enable Android MediaSession NowPlaying controls, and embed RaviaView inside existing UIKit, Android, and AppKit apps.
---

Ravia UI ships built-in, zero-reflection, NativeAOT-clean lifecycle infrastructure across iOS, Android, and macOS with zero `Microsoft.Maui.Controls`, zero AndroidX, and zero steady-state GC overhead.

---

## 1. Process-Death State Restoration (`IRestorationState`)

Mobile operating systems frequently evict backgrounded apps under memory pressure and recreate them when the user returns. `IRestorationState` preserves navigation stacks, scroll offsets, and form drafts via a compact binary TLV codec (`"RVRS"` v1, ~3× smaller than JSON) bounded to **`128 KiB`** by default (`RestorationOptions`) so Android's `Activity.OnSaveInstanceState(Bundle)` never triggers `TransactionTooLargeException`.

| Platform | Backing Store | Force-Quit & Backup Contract |
|---|---|---|
| **iOS** (`Ravia.Host.iOS`) | `<Library/Application Support>/ravia-restoration/<sessionId>.rvrs` (`NSURLIsExcludedFromBackupKey = true`, `<= 4` files × `128 KiB`, coalesced 1 atomic snapshot per background transition) | Keyed by `UISceneSession.PersistentIdentifier`; restores only when UIKit passes `session.StateRestorationActivity` (honoring Apple's swipe-force-quit contract). Immune to `<Caches>` purges. |
| **Android** (`Ravia.Host.Android`) | `Activity.OnSaveInstanceState(Bundle)` (`"ravia.restoration.v1"`, strictly capped to `MaxTotalBytes`) | Automatic Android process-death restoration across Activity recreation. |
| **macOS** (`Ravia.Host`) | Optional atomic file under `<Library/Application Support>/ravia-restoration/` (`PersistAcrossDesktopLaunches = true`) | Opt-in across normal desktop launches. |
| **Tests** (`Ravia.Bridge`) | `InMemoryRestorationState` with `SimulateProcessDeath()` | Deterministic headless round-trip testing. |

### One-Shot Restore (`TryConsumeBucket`) & Zero-GC Pull-on-Save

Always restore inside `OnInitialized()` using **`TryConsumeBucket(bucketId, out IRestorationReader? reader)`** (which consumes the bucket once so navigating away and remounting later in the same live session starts clean instead of replaying stale cold-boot drafts). Use `ContainsBucket(bucketId)` for non-destructive existence checks.

Snapshots run strictly on OS save transitions (`RegisterParticipant`), keeping steady-state scrolling, typing, and rendering at **`0 B` GC**.

[!code-csharp[LaneDW3cSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneDW3cSnippets.cs#RestorationComponentPattern)]

### Async `<Virtualize>` Scroll-Restoration Timing

When restoring scroll position on an asynchronous `<Virtualize>` or network-backed list whose initial content height is `0`, `ScrollStateTable` clamps pending `ScrollTo` commands to `[0, MaxOffsetY]` on the first layout pass. Read the saved offset in `OnInitialized()` via `ScrollRestoration.TryReadOffsets(reader, keyPrefix, out _, out float savedY)` and call `_scroll.ScrollTo(y: savedY)` immediately after the initial items commit.

### NativeAOT-Safe JSON Buckets

When persisting structured DTOs, pass an explicit source-generated `JsonTypeInfo<T>` to `RestorationJsonExtensions.TrySetJson` / `TryGetJson` (zero runtime reflection, zero trim warnings):

[!code-csharp[LaneDW3cSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneDW3cSnippets.cs#RestorationJsonModel)]

---

## 2. OS Background Tasks (`IBackgroundTasks`)

`IBackgroundTasks` wraps iOS **`BGTaskScheduler`** (`BGAppRefreshTaskRequest` / `BGProcessingTaskRequest`) and Android built-in **`JobScheduler`** + `RaviaBackgroundJobService` (API 28+, namespaced Ravia job IDs `0x5256_0000..0x5256_FFFF`, strictly filtered so host `WorkManager` jobs are never cancelled). macOS gracefully reports `IsSupported == false` (`Unavailable`, zero timers, `0.0%` idle CPU).

### Cold Post-Eviction Wakeup Safety

When Android `JobScheduler` or iOS `BGTaskScheduler` wakes a killed process in the background, **no `Activity` or `UIWindowScene` is created**. Register your handlers process-early via `[ModuleInitializer]` (or `IosRaviaAppDelegate.ConfigureBackgroundTasks` / `AndroidRaviaActivity.ConfigureBackgroundTasks`) into `BackgroundTaskHandlerRegistry`:

[!code-csharp[LaneDW3cSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneDW3cSnippets.cs#BackgroundTaskColdRegistration)]

### Platform Manifest / Info.plist Requirements

**iOS (`Info.plist`):** Declare permitted identifiers and background modes:

```xml
<key>UIBackgroundModes</key>
<array>
  <string>fetch</string>
  <string>processing</string>
</array>
<key>BGTaskSchedulerPermittedIdentifiers</key>
<array>
  <string>dev.raviaui.sync</string>
</array>
```

> **iOS Simulator note:** Apple's `BGTaskScheduler.Submit` returns `BGTaskSchedulerErrorCode.Unavailable` on the iOS Simulator; Ravia maps this cleanly to `BackgroundTaskScheduleStatus.Unavailable` without throwing.

**Android (`AndroidManifest.xml`):** `RaviaBackgroundJobService` is automatically declared via `[Service(Permission = "android.permission.BIND_JOB_SERVICE")]`. Add `android.permission.RECEIVE_BOOT_COMPLETED` only if you pass `PersistAcrossReboot: true`.

---

## 3. Android `MediaSession` NowPlaying Foreground Service

`Ravia.Audio.Android` implements `INowPlaying` over built-in Android APIs (`Android.Media.Session.MediaSession`, `MediaMetadata`, `PlaybackState`, `Notification.MediaStyle`, and `RaviaMediaPlaybackService` with `ForegroundService.TypeMediaPlayback` — zero AndroidX, zero Media3/ExoPlayer, zero Kotlin).

Add the foreground service permissions to `AndroidManifest.xml`:

```xml
<uses-permission android:name="android.permission.FOREGROUND_SERVICE" />
<uses-permission android:name="android.permission.FOREGROUND_SERVICE_MEDIA_PLAYBACK" />
```

Using `NowPlayingBinder` automatically calls `INowPlaying.BindPlayer(player)` so only the bound player continues playing in the background while unbound players still honor `AndroidAudioOptions.PauseOnBackground = true`. While background-paused, `RaviaMediaPlaybackService` remains foreground-attached in `StatePaused` (`0.0%` CPU, swipe-dismissible via `DeleteIntent`/`OnStop`) so lock-screen and Bluetooth headset Play taps resume reliably on Android 12–15 without `ForegroundServiceStartNotAllowedException`.

[!code-csharp[LaneDW3cSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneDW3cSnippets.cs#AndroidMediaSessionNowPlaying)]

---

## 4. Brownfield Add-to-App (`RaviaView`)

Embed any `RaviaComponent` inside an existing UIKit/SwiftUI, Android View/Compose, or AppKit hierarchy without relinquishing ownership of `UIApplicationDelegate`, `Activity.SetContentView`, `[NSApp run]`, or the host `SynchronizationContext`:

- **iOS (`Ravia.Host.iOS.RaviaView : UIView`):** Safely defers initial `CAMetalLayer` swapchain creation until `LayoutSubviews()` resolves positive bounds (AutoLayout `CGRect.Empty` / SwiftUI `UIViewRepresentable` ready). Pauses `CADisplayLink` at `0.0%` idle CPU when `Hidden`, removed from window, or backgrounded.
- **Android (`Ravia.Host.Android.RaviaView : FrameLayout`):** Unwraps `ContextWrapper` automatically to locate the hosting `Activity`, intersects `WindowInsets` against the view's own window rectangle so embedded panels are not crushed by non-overlapping system bars or IMEs, and pairs `Application.IActivityLifecycleCallbacks` symmetrically on attach/detach. `Dispose()` releases the GPU resources and leaves an empty view in its parent, so it is safe to call from `Activity.OnDestroy`. Call it on the UI thread. If the parent stays on screen, call `parent.RemoveView(view)` before `view.Dispose()`; in a `ListView`, remove the item from the adapter instead.
- **macOS (`Ravia.Host.RaviaView`):** Exposes a native `NSView*` (`Handle`) with sibling `_underlayLayer`/`_metalLayer`, `NSTrackingArea`, subview coordinate conversion + Y-flip, full `NSTextInputClient` IME, and clean `resignFirstResponder` focus handoff when clicking a sibling native `NSTextField`.

[!code-csharp[LaneDW3cSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneDW3cSnippets.cs#EmbeddedMacOsRaviaView)]

### Multi-Instance Memory Budget Guidance

Each `RaviaView` owns an isolated 1:1 `FrameArena` (`4.00 MiB`), `RaviaGpuContext`, and GPU texture caches (default embedded caps: `12 MiB` images / `16 MiB` viewports / `16 MiB` video via `RaviaViewOptions`). Embed `RaviaView` for **1–2 panels, sheets, or screens** inside a native host — do **not** instantiate unpooled per-row `RaviaView` instances inside scrolling `UITableView`, `UICollectionView`, or `RecyclerView` cells.
