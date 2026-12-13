---
title: Audio — Sound Effects, Streaming & Microphone
description: Play low-latency UI sound effects, stream audio over HTTPS with lock-screen Now Playing controls, handle interruptions and audio focus, and read microphone PCM with a level meter using Ravia.Audio.
---

`Ravia.Audio` covers the audio most apps need: short UI sound effects (taps, ticks, success chimes), streaming playback of a file or an HTTPS URL, and a live microphone PCM stream for level meters or speech-to-text front ends. It uses each platform's own APIs: AVFoundation and MediaPlayer on Apple, and the built-in `SoundPool`, `MediaPlayer`, `AudioRecord` and `AudioFocusRequest` APIs on Android. No Media3/ExoPlayer, no AndroidX and no `Microsoft.Maui.Controls` are involved.

| Package | Platforms | What it contains |
|---|---|---|
| `Ravia.Audio` | all | The `IAudioService` contract, pure policies (`AudioFocusPolicy`, `AudioUiNotifier`, `AudioLevelMeter`, `NowPlayingBinder`) and the `InMemoryAudioService` test double |
| `Ravia.Audio.Apple` | iOS 16+, macOS 13+ | A small Swift framework (`RaviaAudioApple`) over `AVAudioEngine`, `AVPlayer`, `AVAudioSession` and `MPNowPlayingInfoCenter` |
| `Ravia.Audio.Android` | Android 9+ (API 28) | C# over the built-in Android media APIs (no Kotlin side-car) |

| Feature | iOS | macOS | Android |
|---|---|---|---|
| Sound effects | `AVAudioEngine` voice pool | `AVAudioEngine` voice pool | `SoundPool` (`USAGE_ASSISTANCE_SONIFICATION`) |
| Streaming | `AVPlayer` (MP3, AAC, HLS, local files) | `AVPlayer` | `MediaPlayer` |
| Session / focus | `AVAudioSession` categories, interruptions, route changes | — (no session) | `AudioFocusRequest`, "becoming noisy" |
| Now Playing | Lock screen, Control Center | Now Playing menu, media keys | Not yet (needs a foreground service) |
| Microphone PCM | `AVAudioEngine` input tap | `AVAudioEngine` input tap | `AudioRecord` on an urgent-audio thread |

## Registering the service

Heads that build their own bridge register the platform service in `BridgeFactory`. Registration is lazy: the native framework loads the first time a component asks for `IAudioService`.

```csharp
// iOS / macOS
services.RegisterAppleAudio(hostContext);

// Android
services.RegisterAndroidAudio(hostContext);
```

Apps using the plugin pipeline call `builder.UseAppleAudio()` or `builder.UseAndroidAudio()`. Components resolve the service with `Bridge.TryGetService<IAudioService>(out var audio)`. If nothing is registered, `IRaviaBridge.GetAudio()` returns `UnsupportedAudioService.Instance`, whose members report `Unsupported` or `Unavailable` instead of throwing.

## Sound effects and streaming

[!code-csharp[LaneDW3aSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneDW3aSnippets.cs#AudioSfxAndStreaming)]

**Sound effects** are meant for clips shorter than about a second:

- `LoadAsync` decodes a local file once (WAV, CAF, AIFF, MP3, M4A/AAC, OGG on Android) and returns a `SoundEffectId`. Failures come back as a status, never an exception: `NotFound`, `UnsupportedFormat`, `TooLarge` or `Failed`.
- On Android, clips whose decoded PCM would exceed about 1 MiB (roughly 5.5 s of 48 kHz stereo) return `TooLarge`, because `SoundPool` would truncate them. Use an `IAudioPlayer` for longer audio.
- `Play` is safe to call from a click handler on every frame: it is one native call and allocates nothing. It returns `false` when the id is not loaded or when all voices are busy. Set the voice count with `MaxPolyphony` (default 8) and choose `RejectNew` (default) or `StealOldest` with `VoicePolicy` in `AppleAudioOptions` / `AndroidAudioOptions`.
- **Latency is best-effort, not a hard guarantee.** Expect roughly 10–25 ms from `Play` to sound with `AVAudioEngine` on iOS and macOS, and roughly 40–100 ms with Android `SoundPool` (device-dependent; `SoundPool` is not a low-latency path). The first `Play` after the idle stop also pays the engine start-up on Apple.
- **0% idle CPU.** On Apple, the sound-effect engine starts on the first `Play` and stops 2 seconds after the last voice finishes. There is no timer while it is stopped. `SoundPool` manages its own threads.

**Streaming** uses `IAudioPlayer`:

- `OpenAsync` accepts `https://`, `http://` (subject to App Transport Security and Android cleartext rules) and `file://` sources. The state goes `Opening` → `Ready`, then `Playing`, `Buffering` (while the network stalls), `Paused`, `Ended` or `Failed` (see `LastError`).
- `PositionChanged` fires every `PositionUpdateInterval` (default 250 ms, between 50 ms and 5 s) **only while the state is `Playing`**. A paused or buffering player schedules no ticks.
- Events arrive on the UI thread. Calling `StateHasChanged()` from them is enough to re-render.
- On iOS, the first `Play` activates the audio session with the `Playback` category unless you activated one yourself through `IAudioSession`, or the microphone is in use. Add `UIBackgroundModes` → `audio` to `Info.plist` to keep playing in the background.
- On Android, players pause when the activity stops (`AndroidAudioOptions.PauseOnBackground`). Background playback needs a foreground service with a `MediaSession`, which is planned for a later release.

### Now Playing and remote commands

`NowPlayingBinder` connects an `IAudioPlayer` to `INowPlaying`. It publishes the title, artist, duration, elapsed time and rate whenever the player's state changes. It also maps lock-screen, Control Center, headset and media-key commands to the player: play, pause, toggle, stop, seek (`ChangePlaybackPosition`), and skip forward/backward (15 s unless the OS supplies an interval). `NextTrack` and `PreviousTrack` are raised as events for your playlist logic. Disposing the binder removes the commands and clears the Now Playing entry.

### Interruptions, focus and route changes

Each player has an `AudioFocusPolicy` that applies the platform conventions for you:

| Event | What happens |
|---|---|
| Phone call, alarm, Siri (iOS interruption) / `AUDIOFOCUS_LOSS_TRANSIENT` | A playing player pauses and remembers to resume |
| Interruption ends with "should resume" / `AUDIOFOCUS_GAIN` | The player resumes, but only if the policy paused it |
| `AUDIOFOCUS_LOSS_TRANSIENT_CAN_DUCK` | Volume drops to 20 % until focus returns |
| `AUDIOFOCUS_LOSS` (another app started playing) | The player pauses and never resumes on its own |
| Headphones unplugged / Bluetooth disconnected | The player pauses and does not resume |
| You call `Pause()` or `Stop()` | Any pending automatic resume is cancelled |

On iOS the OS may pause `AVPlayer` itself just before the interruption notification arrives. The policy still counts that player as playing, so it resumes when the interruption ends.

`IAudioSession.Interrupted` and `RouteChanged` expose the same events if you need your own handling. On iOS, `ActivateAsync(category, options)` sets the `AVAudioSession` category (`Ambient`, `SoloAmbient`, `Playback`, `Record`, `PlayAndRecord`) with options such as `MixWithOthers` and `DuckOthers`. On Android, it requests audio focus.

## Microphone PCM

[!code-csharp[LaneDW3aSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneDW3aSnippets.cs#AudioMicCapture)]

- `StartStreamAsync` delivers interleaved 16-bit or 32-bit float PCM to your `IAudioCaptureSink` at the requested sample rate and channel count (the platform converts as needed). `AudioBufferInfo` carries the frame count, format, a host timestamp in nanoseconds and a sequence number.
- `OnBuffer` runs **on the audio thread**, and the span points at native memory that is only valid during the call. Do not allocate, block or call `StateHasChanged()` there. Update an `AudioLevelMeter`, copy into your own buffer, and call `AudioUiNotifier.Signal()`. The notifier posts at most one UI refresh per 33 ms no matter how many buffers arrive, and its callback runs on the UI thread. Exceptions thrown by a sink are caught and counted, so they never reach the native thread.
- **Start failures leave the capture idle.** If the permission prompt is cancelled (through the `CancellationToken`) or the permission service throws, `StartStreamAsync` rethrows and `State` goes back to `Idle`, so a later start works.
- **Permission.** The service asks through `IPermissions` (`AppPermission.Microphone`) when the bridge provides it, and otherwise falls back to the platform prompt. Denied or restricted access returns `PermissionDenied`.
- **One owner at a time.** The microphone is shared with camera recordings through `MicrophoneArbiter`. While a `<CameraView>` records with audio, `StartStreamAsync` returns `Busy`, and a recording with audio returns `MicrophoneBusy` while capture is running.
- On iOS, capture switches the session to `PlayAndRecord` (speaker output, Bluetooth headsets allowed) only when the current category cannot record, and restores it when capture stops.
- This release streams PCM only. To record to a file, write the buffers yourself or use a camera recording with audio.

| Platform | Requirement |
|---|---|
| iOS | `NSMicrophoneUsageDescription` |
| macOS | `NSMicrophoneUsageDescription` in a bundled app's `Info.plist`; sandboxed apps also need `com.apple.security.device.audio-input` |
| Android | `<uses-permission android:name="android.permission.RECORD_AUDIO" />` |

## Testing without hardware

`InMemoryAudioService` simulates the whole stack. `AdvanceTime` moves a virtual clock that ends sound-effect voices, fires the 2-second idle engine stop and advances playing players. `SimulateInterruption`, `SimulateFocusChange` (Android focus codes `1`, `-1`, `-2`, `-3`), `SimulateRouteChange` and `SimulateRemoteCommand` exercise the focus policy and Now Playing. `Microphone.PumpSine` feeds the sink a test tone, and `ManualPoster` lets you check exactly when `AudioUiNotifier` posts:

[!code-csharp[LaneDW3aSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneDW3aSnippets.cs#AudioTesting)]

## Limits in this release

- Android has no Now Playing entry, `MediaSession` or background playback yet. These need a foreground service and are planned for a later release.
- No recording to file, no gapless playlists, no equalizer or effects, and no Windows, Linux or Web adapters yet.
- macOS has no audio session: `ActivateAsync` succeeds without doing anything, and no interruption events are raised.
