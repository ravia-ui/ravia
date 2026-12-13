import AVFoundation
import CoreGraphics
import CoreMedia
import Foundation

// Video recording (D16): AVAssetWriter fed from the existing BGRA AVCaptureVideoDataOutput (VideoToolbox converts
// internally) plus an AVCaptureAudioDataOutput attached only while recording with audio. AVCaptureMovieFileOutput is
// not used because iOS does not support it concurrently with the data output.
//
// Stop reason codes match C# `CameraRecordingStopReason`: 1 requested, 2 max duration, 3 max size, 4 interrupted,
// 5 error. Status codes match `CameraCaptureStatus`.

final class CameraRecorder {
    let writer: AVAssetWriter
    let videoInput: AVAssetWriterInput
    let audioInput: AVAssetWriterInput?
    let path: String
    let maxSeconds: Double
    let maxBytes: Int64
    private(set) var started = false
    private(set) var finishing = false
    private var firstPts = CMTime.invalid
    private var lastPts = CMTime.invalid
    private var dropped = 0
    private var frames = 0

    init(
        path: String,
        videoSettings: [String: Any]?,
        audioSettings: [String: Any]?,
        rotationDegrees: CGFloat,
        maxSeconds: Double,
        maxBytes: Int64
    ) throws {
        let url = URL(fileURLWithPath: path)
        try? FileManager.default.createDirectory(
            at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? FileManager.default.removeItem(at: url)
        writer = try AVAssetWriter(outputURL: url, fileType: .mp4)
        videoInput = AVAssetWriterInput(mediaType: .video, outputSettings: videoSettings)
        videoInput.expectsMediaDataInRealTime = true
        // Front cameras record unmirrored (data-output frames are never mirrored); only rotation is applied.
        videoInput.transform = CGAffineTransform(rotationAngle: rotationDegrees * .pi / 180)
        guard writer.canAdd(videoInput) else {
            throw NSError(domain: "RaviaCamera", code: 1, userInfo: [NSLocalizedDescriptionKey: "Cannot add video input"])
        }
        writer.add(videoInput)
        if let audioSettings = audioSettings {
            let input = AVAssetWriterInput(mediaType: .audio, outputSettings: audioSettings)
            input.expectsMediaDataInRealTime = true
            if writer.canAdd(input) {
                writer.add(input)
                audioInput = input
            } else {
                audioInput = nil
            }
        } else {
            audioInput = nil
        }
        self.path = path
        self.maxSeconds = maxSeconds
        self.maxBytes = maxBytes
    }

    /// Appends one video sample; returns a stop-reason code when a limit or error ends the recording, else 0.
    func appendVideo(_ sampleBuffer: CMSampleBuffer) -> Int32 {
        if finishing { return 0 }
        let pts = CMSampleBufferGetPresentationTimeStamp(sampleBuffer)
        if !started {
            guard writer.startWriting() else { return 5 }
            // The session starts on the first video PTS; audio is appended only after it.
            writer.startSession(atSourceTime: pts)
            firstPts = pts
            started = true
        }
        if videoInput.isReadyForMoreMediaData {
            if !videoInput.append(sampleBuffer) { dropped += 1 }
        } else {
            // Back-pressure: drop and count rather than block the capture queue.
            dropped += 1
        }
        lastPts = pts
        frames += 1
        if writer.status == .failed { return 5 }
        if maxSeconds > 0 && CMTimeGetSeconds(CMTimeSubtract(pts, firstPts)) >= maxSeconds { return 2 }
        if maxBytes > 0 && frames % 15 == 0 && currentFileSize() >= maxBytes { return 3 }
        return 0
    }

    func appendAudio(_ sampleBuffer: CMSampleBuffer) {
        guard started, !finishing, let input = audioInput, input.isReadyForMoreMediaData else { return }
        let pts = CMSampleBufferGetPresentationTimeStamp(sampleBuffer)
        if CMTimeCompare(pts, firstPts) < 0 { return }
        _ = input.append(sampleBuffer)
    }

    /// Finishes asynchronously on the writer's queue and reports the result row.
    func finish(reason: Int32, completion: @escaping (String) -> Void) {
        if finishing { return }
        finishing = true
        if !started {
            writer.cancelWriting()
            try? FileManager.default.removeItem(atPath: path)
            completion(ravia_resultRow(status: 6, path: "", width: 0, height: 0, millis: 0,
                                       reason: reason, dropped: 0, error: "No video frames were captured"))
            return
        }
        videoInput.markAsFinished()
        audioInput?.markAsFinished()
        let durationMs = Int64(max(0, CMTimeGetSeconds(CMTimeSubtract(lastPts, firstPts))) * 1000)
        let droppedFrames = dropped
        let filePath = path
        let w = writer
        w.finishWriting {
            let ok = w.status == .completed
            let status: Int32 = ok && reason != 5 ? 0 : 6
            completion(ravia_resultRow(status: status, path: ok ? filePath : "", width: 0, height: 0,
                                       millis: durationMs, reason: ok ? reason : 5, dropped: droppedFrames,
                                       error: ok ? nil : (w.error?.localizedDescription ?? "Writer failed")))
        }
    }

    private func currentFileSize() -> Int64 {
        let attrs = try? FileManager.default.attributesOfItem(atPath: path)
        return (attrs?[.size] as? NSNumber)?.int64Value ?? 0
    }
}

extension CameraSessionHolder {
    func recordingPrecondition() -> Int32 {
        if !wantsVideo || videoOutput == nil { return 1 }
        if isStopped { return 2 }
        if recorder != nil { return 3 }
        return 0
    }

    /// Returns 0 when recording started, 100 when pending the microphone prompt (result via `captureCallback`
    /// kind 2), otherwise a `CameraCaptureStatus` code.
    func startRecording(path: String, includeAudio: Bool, maxSeconds: Double, maxBytes: Int64, quality: UInt32) -> Int32 {
        let rotation = ravia_captureRotationDegrees(rotationCoordinator)
        if includeAudio {
            switch AVCaptureDevice.authorizationStatus(for: .audio) {
            case .denied, .restricted:
                return 4
            case .notDetermined:
                let pre = captureQueue.sync { recordingPrecondition() }
                if pre != 0 { return pre }
                AVCaptureDevice.requestAccess(for: .audio) { [weak self] granted in
                    guard let self = self else { return }
                    self.captureQueue.async {
                        let status: Int32 = granted
                            ? self.beginRecordingLocked(path: path, includeAudio: true, maxSeconds: maxSeconds,
                                                        maxBytes: maxBytes, quality: quality, rotation: rotation)
                            : 4
                        self.emitCaptureLocked(kind: 2, requestId: 0, row: ravia_resultRow(
                            status: status, path: status == 0 ? path : "", width: 0, height: 0, millis: 0,
                            reason: 0, dropped: 0))
                    }
                }
                return 100
            default:
                break
            }
        }
        return captureQueue.sync {
            beginRecordingLocked(path: path, includeAudio: includeAudio, maxSeconds: maxSeconds,
                                 maxBytes: maxBytes, quality: quality, rotation: rotation)
        }
    }

    func beginRecordingLocked(
        path: String,
        includeAudio: Bool,
        maxSeconds: Double,
        maxBytes: Int64,
        quality: UInt32,
        rotation: CGFloat
    ) -> Int32 {
        let pre = recordingPrecondition()
        if pre != 0 { return pre }
        guard let output = videoOutput else { return 1 }

        var videoSettings: [String: Any]?
        if quality == 2, output.availableVideoCodecTypesForAssetWriter(writingTo: .mp4).contains(.hevc) {
            videoSettings = output.recommendedVideoSettings(forVideoCodecType: .hevc, assetWriterOutputFileType: .mp4)
        }
        if videoSettings == nil {
            videoSettings = output.recommendedVideoSettingsForAssetWriter(writingTo: .mp4)
        }
        if quality < 2, var settings = videoSettings,
           var compression = settings[AVVideoCompressionPropertiesKey] as? [String: Any] {
            compression[AVVideoAverageBitRateKey] = quality == 0 ? 2_000_000 : 6_000_000
            settings[AVVideoCompressionPropertiesKey] = compression
            videoSettings = settings
        }

        var audioSettings: [String: Any]?
        if includeAudio {
            guard attachAudioLocked() else { return 1 }
            audioSettings = audioOutput?.recommendedAudioSettingsForAssetWriter(writingTo: .mp4) as? [String: Any]
            if audioSettings == nil {
                audioSettings = [
                    AVFormatIDKey: kAudioFormatMPEG4AAC,
                    AVNumberOfChannelsKey: 1,
                    AVSampleRateKey: 44_100,
                    AVEncoderBitRateKey: 96_000,
                ]
            }
        }

        do {
            recorder = try CameraRecorder(
                path: path,
                videoSettings: videoSettings,
                audioSettings: audioSettings,
                rotationDegrees: rotation,
                maxSeconds: maxSeconds,
                maxBytes: maxBytes)
            return 0
        } catch {
            detachAudioLocked()
            return 6
        }
    }

    func handleRecordingVideoSample(_ sampleBuffer: CMSampleBuffer) {
        guard let rec = recorder else { return }
        let reason = rec.appendVideo(sampleBuffer)
        if reason != 0 {
            _ = finishRecordingLocked(reason: reason)
        }
    }

    /// Must run on `captureQueue`. Returns false when no recording is active (or it is already finishing).
    func finishRecordingLocked(reason: Int32) -> Bool {
        guard let rec = recorder, !rec.finishing else { return false }
        // Strong capture: the holder must outlive finishWriting even when the session is destroyed mid-recording, so
        // the recorder is cleared, the microphone detached and the AVAudioSession category restored (the emit is a
        // no-op once destroy() cleared the callbacks).
        rec.finish(reason: reason) { row in
            self.captureQueue.async {
                if self.recorder === rec { self.recorder = nil }
                self.detachAudioLocked()
                self.emitCaptureLocked(kind: 3, requestId: 0, row: row)
            }
        }
        return true
    }

    func stopRecording() -> Int32 {
        captureQueue.sync { finishRecordingLocked(reason: 1) ? 0 : 2 }
    }

    /// Adds the microphone input/output for this recording only, so preview never triggers the mic indicator.
    func attachAudioLocked() -> Bool {
        if audioOutput != nil { return true }
        guard let mic = AVCaptureDevice.default(for: .audio),
              let input = try? AVCaptureDeviceInput(device: mic)
        else { return false }
        #if os(iOS)
        // D26: switch to a record-capable category only when needed; restore it on stop; never deactivate.
        let audioSession = AVAudioSession.sharedInstance()
        if audioSession.category != .playAndRecord && audioSession.category != .record {
            savedAudioCategory = audioSession.category
            savedAudioMode = audioSession.mode
            savedAudioOptions = audioSession.categoryOptions
            try? audioSession.setCategory(.playAndRecord, mode: .videoRecording,
                                          options: [.defaultToSpeaker, .allowBluetoothHFP])
        }
        try? audioSession.setActive(true)
        #endif
        let output = AVCaptureAudioDataOutput()
        output.setSampleBufferDelegate(self, queue: captureQueue)
        session.beginConfiguration()
        defer { session.commitConfiguration() }
        guard session.canAddInput(input), session.canAddOutput(output) else {
            restoreAudioSessionLocked()
            return false
        }
        session.addInput(input)
        session.addOutput(output)
        audioInput = input
        audioOutput = output
        return true
    }

    func detachAudioLocked() {
        guard audioInput != nil || audioOutput != nil else { return }
        session.beginConfiguration()
        if let input = audioInput { session.removeInput(input) }
        if let output = audioOutput { session.removeOutput(output) }
        session.commitConfiguration()
        audioInput = nil
        audioOutput = nil
        restoreAudioSessionLocked()
    }

    func restoreAudioSessionLocked() {
        #if os(iOS)
        if let category = savedAudioCategory {
            try? AVAudioSession.sharedInstance().setCategory(category, mode: savedAudioMode, options: savedAudioOptions)
            savedAudioCategory = nil
        }
        #endif
    }
}

@_cdecl("ravia_camera_apple_start_recording")
public func ravia_camera_apple_start_recording(
    _ handle: UInt64,
    _ path: UnsafePointer<UInt8>?,
    _ pathLen: Int32,
    _ includeAudio: Bool,
    _ maxSeconds: Double,
    _ maxBytes: Int64,
    _ quality: UInt32
) -> Int32 {
    guard let holder = ravia_holder(handle) else { return 2 }
    guard let filePath = ravia_string(path, pathLen) else { return 6 }
    return holder.startRecording(path: filePath, includeAudio: includeAudio, maxSeconds: maxSeconds,
                                 maxBytes: maxBytes, quality: quality)
}

@_cdecl("ravia_camera_apple_stop_recording")
public func ravia_camera_apple_stop_recording(_ handle: UInt64) -> Int32 {
    guard let holder = ravia_holder(handle) else { return 2 }
    return holder.stopRecording()
}
