---
title: Camera Photos, Video & Lenses
description: Take photos, record .mp4 video with an optional microphone track, list logical lenses before permission is granted, and switch lenses at runtime with Ravia.Camera's CameraView.
---

`Ravia.Camera` can do more than show a camera preview. A `<CameraView>` can also take still photos, record video to `.mp4` files, and switch between the device's logical lenses (ultra-wide, wide, telephoto, front) without restarting the session. Capture uses the platform's own APIs: AVFoundation on Apple, and the built-in Camera2 and `MediaRecorder` APIs on Android. No CameraX, no Media3 and no `Microsoft.Maui.Controls` are involved. Preview set-up and barcode scanning are covered in [Federated Native Plugins, Camera & RichText](/fundamentals/federated-native-plugins/).

| Platform | Photo | Video | Lenses listed |
|---|---|---|---|
| iOS 16+ | `AVCapturePhotoOutput` (HEIF or JPEG) | `AVAssetWriter` (HEVC for `High`, H.264 otherwise; AAC audio) | Wide, ultra-wide, telephoto, TrueDepth, plus the dual/triple virtual devices; external cameras on iOS 17+ |
| macOS 13+ | `AVCapturePhotoOutput` | `AVAssetWriter` | Built-in, external and Continuity cameras |
| Android 9+ (API 28) | Camera2 `ImageReader` (JPEG) | A new `MediaRecorder` per recording, fed from a persistent input surface (H.264 + AAC) | Every logical `CameraManager` camera |
| Windows, Linux, Web | — | — | — |

## Enabling capture

Capture is opt-in for each view. Use `CaptureModes` to choose the outputs the session sets up:

| `CaptureModes` | Outputs | Notes |
|---|---|---|
| `Preview` (default) | preview (+ barcode analyzer) | Same behaviour as before capture existed |
| `Photo` | preview + still output | |
| `Video` | preview + recorder | |
| `Photo \| Video` | preview + recorder + still output | Photos use the recording resolution; the barcode analyzer is turned off |

Use `Session.Capabilities` to find out what the running session supports. It reports `Photo`, `Video`, `VideoWithAudio`, `LensSwitching` and `Flash`. Only Apple reports `BarcodeWithCapture`: there, barcode scanning keeps working while capture is on.

Changing `CaptureModes` restarts the camera session. Changing only `DeviceId` switches lenses on the running session.

## Photos, recordings and lens switching

[!code-csharp[LaneDW3aSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneDW3aSnippets.cs#CameraCapture)]

- **Files, not buffers.** `CapturePhotoAsync` and `StopRecordingAsync` return the path of the file they wrote. They never return managed byte arrays. When `OutputPath` is `null`, files go to `<CacheDirectory>/ravia-camera/` and are named `IMG_<utc>_<n>.jpg|.heic` or `VID_<utc>_<n>.mp4`.
- **Photo format.** HEIF is used where the Apple device supports HEVC. Android always writes JPEG. When a HEIF request falls back to JPEG, a `.heic`/`.heif` output path is rewritten to `.jpg`, so always use the `Path` from the result.
- **Using a session directly.** `<CameraView>` puts default outputs under `IAppDirectories.CacheDirectory`. An `ICameraSession` used without the component (and with a `null` `OutputPath`) writes to `<temp>/ravia-camera/` instead. Move files you want to keep: the OS may purge cache and temp folders.
- **Auto-stop limits.** Set `MaxDuration` and `MaxFileSizeBytes` to stop the recording automatically. Every finished recording raises `OnRecordingCompleted`, whatever the reason: `Requested`, `MaxDurationReached`, `MaxFileSizeReached`, `Interrupted` (the session stopped, was backgrounded or was taken away by the OS) or `Error`. The result arrives on the UI thread on the next frame.
- **Dropped frames.** On Apple, `DroppedFrames` counts frames dropped because the encoder could not keep up.
- **Lens switching** is refused while a recording is running. If a switch fails, `<CameraView>` rebuilds the session with the requested device. A still that is still being captured when the lens switches completes as `Cancelled`. If a re-render recreates the session during a recording (for example a `DeviceId` change the running session cannot apply), the recording ends with `Interrupted`.
- **Callback threads.** `ICameraSession.RecordingCompleted` is never raised on the camera's capture queue, so a handler may call back into the session (for example to start the next recording). `<CameraView>` delivers `OnRecordingCompleted` on the UI thread.

## Listing lenses

`ICameraService.GetAvailableDevices()` lists the logical devices **before** camera permission is granted, so you can build a lens picker up front. Each `CameraDeviceInfo` includes these fields:

- `Lens`: one of `Wide`, `UltraWide`, `Telephoto`, `TrueDepth`, `External` or `Virtual`. Apple reads it from the device type. Android works it out from the 35 mm-equivalent focal length: below 20 mm is ultra-wide, below 40 mm is wide, anything longer is telephoto.
- `Equivalent35mmFocalLength`: reported on iOS and Android, and `0` on macOS.
- `IsVirtual`: `true` for multi-lens devices that switch lenses on their own. These are the iOS dual/triple cameras and Android logical multi-cameras. Android does not list the physical sub-cameras of a logical camera.

## Microphone ownership

Recording with `IncludeAudio: true` needs microphone permission. It also takes ownership of the microphone through `Ravia.Bridge.MicrophoneArbiter`, which serves one owner at a time. While audio capture holds the microphone, starting a recording with audio returns `CameraCaptureStatus.MicrophoneBusy`. The reverse also holds: audio capture is refused while a camera recording owns the microphone. A recording without audio never touches the microphone.

On iOS, Ravia switches the shared `AVAudioSession` to `.playAndRecord` only while a recording with audio is running, then puts back the category your app had before.

## Permissions and set-up

| Platform | Requirement |
|---|---|
| iOS | `NSCameraUsageDescription`, plus `NSMicrophoneUsageDescription` for recordings with audio |
| macOS | The same keys in a bundled app's `Info.plist`; sandboxed apps also need `com.apple.security.device.camera` and `com.apple.security.device.audio-input` |
| Android | `<uses-permission android:name="android.permission.CAMERA" />`, plus `RECORD_AUDIO` for audio. The Android adapter asks for `RECORD_AUDIO` the first time you record with audio. |

When the app builds its bridge itself (in a head's `BridgeFactory`), register the platform service directly:

```csharp
// iOS / macOS
services.RegisterAppleCamera();

// Android
services.RegisterAndroidCamera(hostContext);
```

## Testing without hardware

`InMemoryCameraService` writes small deterministic files and records nothing. Use `SimulateRecordingElapsed` to move the recording clock forward, so tests can check auto-stop, microphone ownership and results without a camera:

[!code-csharp[LaneDW3aSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneDW3aSnippets.cs#CameraCaptureTesting)]

## Limits in this release

- Simultaneous multi-camera capture and direct control of the physical lenses behind a virtual device are not supported.
- Android always records H.264 and always writes JPEG stills.
- Android `Photo | Video` relies on the PRIV + PRIV + JPEG stream combination that every device level guarantees. Stills therefore use the recording resolution.
- Recording does not pause or resume. Background recording is not supported: going to the background ends the recording with `Interrupted`.
