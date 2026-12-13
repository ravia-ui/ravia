import AVFoundation
import CoreGraphics
import Foundation

// Still capture via AVCapturePhotoOutput (D16). Images are written straight to the requested file; the C# side only
// ever receives the result row `status \t path \t width \t height \t 0 \t orientationDegrees \t 0 [\t error]`.

/// `AVCaptureDevice.RotationCoordinator` (iOS 17+ / macOS 14+) for horizon-level stills and recordings.
func ravia_makeRotationCoordinator(_ device: AVCaptureDevice) -> Any? {
    if #available(iOS 17.0, macOS 14.0, *) {
        return AVCaptureDevice.RotationCoordinator(device: device, previewLayer: nil)
    }
    return nil
}

/// Rotation (degrees) to apply so captured media is upright. iOS 16 assumes portrait; macOS cameras are upright.
func ravia_captureRotationDegrees(_ coordinator: Any?) -> CGFloat {
    #if os(iOS)
    if #available(iOS 17.0, *), let coord = coordinator as? AVCaptureDevice.RotationCoordinator {
        return coord.videoRotationAngleForHorizonLevelCapture
    }
    return 90
    #else
    return 0
    #endif
}

func ravia_resultRow(
    status: Int32,
    path: String,
    width: Int32,
    height: Int32,
    millis: Int64,
    reason: Int32,
    dropped: Int,
    error: String? = nil
) -> String {
    var row = "\(status)\t\(ravia_sanitize(path))\t\(width)\t\(height)\t\(millis)\t\(reason)\t\(dropped)"
    if let error = error, !error.isEmpty {
        row += "\t" + ravia_sanitize(error)
    }
    return row
}

final class CameraPhotoDelegate: NSObject, AVCapturePhotoCaptureDelegate {
    let requestId: Int64
    let url: URL
    let rotation: Int32
    weak var holder: CameraSessionHolder?
    private var row: String?

    init(requestId: Int64, url: URL, rotation: Int32, holder: CameraSessionHolder) {
        self.requestId = requestId
        self.url = url
        self.rotation = rotation
        self.holder = holder
        super.init()
    }

    func photoOutput(_ output: AVCapturePhotoOutput, didFinishProcessingPhoto photo: AVCapturePhoto, error: Error?) {
        if let error = error {
            row = ravia_resultRow(status: 6, path: "", width: 0, height: 0, millis: 0, reason: 0, dropped: 0,
                                  error: error.localizedDescription)
            return
        }
        guard let data = photo.fileDataRepresentation() else {
            row = ravia_resultRow(status: 6, path: "", width: 0, height: 0, millis: 0, reason: 0, dropped: 0,
                                  error: "No photo data")
            return
        }
        do {
            try data.write(to: url, options: .atomic)
            let dims = photo.resolvedSettings.photoDimensions
            row = ravia_resultRow(status: 0, path: url.path, width: dims.width, height: dims.height, millis: 0,
                                  reason: rotation, dropped: 0)
        } catch {
            row = ravia_resultRow(status: 6, path: "", width: 0, height: 0, millis: 0, reason: 0, dropped: 0,
                                  error: error.localizedDescription)
        }
    }

    func photoOutput(
        _ output: AVCapturePhotoOutput,
        didFinishCaptureFor resolvedSettings: AVCaptureResolvedPhotoSettings,
        error: Error?
    ) {
        let final = row ?? ravia_resultRow(status: 6, path: "", width: 0, height: 0, millis: 0, reason: 0, dropped: 0,
                                           error: error?.localizedDescription ?? "Capture failed")
        guard let holder = holder else { return }
        let id = requestId
        holder.captureQueue.async { [weak holder] in
            guard let holder = holder else { return }
            holder.pendingPhotos.removeValue(forKey: id)
            holder.emitCaptureLocked(kind: 1, requestId: id, row: final)
        }
    }
}

extension CameraSessionHolder {
    /// Returns 0 when accepted (result via `captureCallback` kind 1), otherwise a `CameraCaptureStatus` code.
    func capturePhoto(path: String, format: UInt32, quality: Float, flash: UInt32, requestId: Int64) -> Int32 {
        let rotation = ravia_captureRotationDegrees(rotationCoordinator)
        return captureQueue.sync {
            guard let output = photoOutput else { return 1 }
            if isStopped { return 2 }
            if pendingPhotos.count >= 4 { return 3 }

            let codec: AVVideoCodecType =
                (format == 1 && output.availablePhotoCodecTypes.contains(.hevc)) ? .hevc : .jpeg
            var fmt: [String: Any] = [AVVideoCodecKey: codec]
            if codec == .jpeg {
                let q = quality > 0 && quality <= 1 ? quality : 0.9
                fmt[AVVideoCompressionPropertiesKey] = [AVVideoQualityKey: NSNumber(value: q)]
            }
            let settings = AVCapturePhotoSettings(format: fmt)
            let mode: AVCaptureDevice.FlashMode = flash == 1 ? .on : (flash == 2 ? .auto : .off)
            if output.supportedFlashModes.contains(mode) {
                settings.flashMode = mode
            }
            settings.maxPhotoDimensions = output.maxPhotoDimensions

            if let conn = output.connection(with: .video) {
                if #available(iOS 17.0, macOS 14.0, *) {
                    if conn.isVideoRotationAngleSupported(rotation) {
                        conn.videoRotationAngle = rotation
                    }
                }
            }

            var url = URL(fileURLWithPath: path)
            if format == 1 && codec == .jpeg && ["heic", "heif"].contains(url.pathExtension.lowercased()) {
                // HEVC unavailable: the still is JPEG, so the file must not claim to be HEIF (the result row reports
                // the path actually written).
                url = url.deletingPathExtension().appendingPathExtension("jpg")
            }
            try? FileManager.default.createDirectory(
                at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            let delegate = CameraPhotoDelegate(
                requestId: requestId, url: url, rotation: Int32(rotation), holder: self)
            pendingPhotos[requestId] = delegate
            output.capturePhoto(with: settings, delegate: delegate)
            return 0
        }
    }
}

@_cdecl("ravia_camera_apple_capture_photo")
public func ravia_camera_apple_capture_photo(
    _ handle: UInt64,
    _ path: UnsafePointer<UInt8>?,
    _ pathLen: Int32,
    _ format: UInt32,
    _ quality: Float,
    _ flash: UInt32,
    _ requestId: Int64
) -> Int32 {
    guard let holder = ravia_holder(handle) else { return 2 }
    guard let filePath = ravia_string(path, pathLen) else { return 6 }
    return holder.capturePhoto(path: filePath, format: format, quality: quality, flash: flash, requestId: requestId)
}
