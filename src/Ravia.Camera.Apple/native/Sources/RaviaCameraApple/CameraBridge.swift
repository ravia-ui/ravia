import AVFoundation
import CoreFoundation
import CoreVideo
import Foundation
import IOSurface
import QuartzCore
import Vision

public typealias RaviaCameraFrameCallback =
    @convention(c) (UnsafeMutableRawPointer?, UnsafeRawPointer?, UInt32, UInt32, Int32) -> Void
public typealias RaviaCameraBarcodeCallback =
    @convention(c) (UnsafeMutableRawPointer?, UnsafePointer<UInt8>?, UInt, UInt32, Int64) -> Void
public typealias RaviaCameraStateCallback =
    @convention(c) (UnsafeMutableRawPointer?, UInt32) -> Void
public typealias RaviaCameraPingCallback =
    @convention(c) (UnsafeMutableRawPointer?, Int32) -> Void
/// `(userData, kind, requestId, utf8Row, rowLen)`; kinds 1 = photo, 2 = recording started (async permission),
/// 3 = recording finished. Rows are parsed by C# `CameraCaptureMessages`.
public typealias RaviaCameraCaptureCallback =
    @convention(c) (UnsafeMutableRawPointer?, Int32, Int64, UnsafePointer<UInt8>?, UInt) -> Void

final class CameraSessionHolder: NSObject,
    AVCaptureVideoDataOutputSampleBufferDelegate,
    AVCaptureAudioDataOutputSampleBufferDelegate
{
    let facing: UInt32
    let previewMode: UInt32
    let barcodeFormats: UInt32
    let targetWidth: UInt32
    let targetHeight: UInt32
    /// `CameraCaptureModes` bits: 1 = photo, 2 = video.
    let captureModes: UInt32
    let requestedDeviceId: String?
    let captureQueue = DispatchQueue(label: "dev.raviaui.camera.capture")
    let visionQueue = DispatchQueue(label: "dev.raviaui.camera.vision")
    let session = AVCaptureSession()
    var previewLayer: AVCaptureVideoPreviewLayer?
    var videoDevice: AVCaptureDevice?
    var frameCallback: RaviaCameraFrameCallback?
    var barcodeCallback: RaviaCameraBarcodeCallback?
    var stateCallback: RaviaCameraStateCallback?
    var captureCallback: RaviaCameraCaptureCallback?
    var userData: UnsafeMutableRawPointer?
    var isStopped = false
    var visionInFlight = false
    var lastBarcodeTimeNs: UInt64 = 0
    // Capture outputs (D15/D16). All mutated on `captureQueue` only.
    var videoInput: AVCaptureDeviceInput?
    var videoOutput: AVCaptureVideoDataOutput?
    var photoOutput: AVCapturePhotoOutput?
    var audioInput: AVCaptureDeviceInput?
    var audioOutput: AVCaptureAudioDataOutput?
    var recorder: CameraRecorder?
    var pendingPhotos: [Int64: CameraPhotoDelegate] = [:]
    /// `AVCaptureDevice.RotationCoordinator` on iOS 17+ (typed `Any?` to avoid availability on stored properties).
    var rotationCoordinator: Any?
    #if os(iOS)
    var savedAudioCategory: AVAudioSession.Category?
    var savedAudioMode: AVAudioSession.Mode = .default
    var savedAudioOptions: AVAudioSession.CategoryOptions = []
    #endif

    var wantsPhoto: Bool { (captureModes & 1) != 0 }
    var wantsVideo: Bool { (captureModes & 2) != 0 }

    init(
        facing: UInt32,
        previewMode: UInt32,
        barcodeFormats: UInt32,
        targetWidth: UInt32,
        targetHeight: UInt32,
        captureModes: UInt32,
        requestedDeviceId: String?,
        frameCallback: RaviaCameraFrameCallback?,
        barcodeCallback: RaviaCameraBarcodeCallback?,
        stateCallback: RaviaCameraStateCallback?,
        captureCallback: RaviaCameraCaptureCallback?,
        userData: UnsafeMutableRawPointer?
    ) {
        self.facing = facing
        self.previewMode = previewMode
        self.barcodeFormats = barcodeFormats
        self.targetWidth = targetWidth
        self.targetHeight = targetHeight
        self.captureModes = captureModes
        self.requestedDeviceId = requestedDeviceId
        self.frameCallback = frameCallback
        self.barcodeCallback = barcodeCallback
        self.stateCallback = stateCallback
        self.captureCallback = captureCallback
        self.userData = userData
        super.init()
    }

    func selectDevice() -> AVCaptureDevice? {
        if let id = requestedDeviceId, let device = ravia_findDevice(uniqueID: id) {
            return device
        }

        let position: AVCaptureDevice.Position = facing == 1 ? .front : .back
        let deviceTypes: [AVCaptureDevice.DeviceType]
        #if os(iOS)
        deviceTypes = [.builtInWideAngleCamera, .builtInUltraWideCamera]
        #else
        if #available(macOS 14.0, *) {
            deviceTypes = [.builtInWideAngleCamera, .external]
        } else {
            deviceTypes = [.builtInWideAngleCamera]
        }
        #endif
        let discovery = AVCaptureDevice.DiscoverySession(
            deviceTypes: deviceTypes,
            mediaType: .video,
            position: facing == 2 ? .unspecified : position
        )
        return discovery.devices.first ?? AVCaptureDevice.default(for: .video)
    }

    func start() -> Int32 {
        let auth = AVCaptureDevice.authorizationStatus(for: .video)
        if auth == .denied || auth == .restricted {
            return 2
        }

        guard let device = selectDevice() else {
            return 1
        }
        guard let input = try? AVCaptureDeviceInput(device: device) else {
            return 1
        }
        let coordinator = ravia_makeRotationCoordinator(device)

        captureQueue.sync {
            session.beginConfiguration()
            #if os(iOS)
            // D26: Ravia.Audio owns the AVAudioSession category; the camera only adjusts it while recording audio.
            session.automaticallyConfiguresApplicationAudioSession = false
            #endif
            for existing in session.inputs { session.removeInput(existing) }
            for existing in session.outputs { session.removeOutput(existing) }
            videoOutput = nil
            photoOutput = nil
            audioInput = nil
            audioOutput = nil
            if wantsPhoto && !wantsVideo && session.canSetSessionPreset(.photo) {
                session.sessionPreset = .photo
            } else if wantsVideo && session.canSetSessionPreset(.high) {
                session.sessionPreset = .high
            }
            if session.canAddInput(input) {
                session.addInput(input)
                videoInput = input
            }
            videoDevice = device
            rotationCoordinator = coordinator

            if previewMode == 0 || barcodeFormats != 0 || wantsVideo {
                let output = AVCaptureVideoDataOutput()
                output.alwaysDiscardsLateVideoFrames = true
                output.videoSettings = [
                    kCVPixelBufferPixelFormatTypeKey as String: Int(kCVPixelFormatType_32BGRA)
                ]
                output.setSampleBufferDelegate(self, queue: captureQueue)
                if session.canAddOutput(output) {
                    session.addOutput(output)
                    videoOutput = output
                    pinDataOutputRotation()
                }
            }

            if wantsPhoto {
                let output = AVCapturePhotoOutput()
                if session.canAddOutput(output) {
                    session.addOutput(output)
                    photoOutput = output
                    configurePhotoDimensions()
                }
            }

            if previewMode == 1 {
                let layer = AVCaptureVideoPreviewLayer(session: session)
                layer.videoGravity = .resizeAspectFill
                previewLayer = layer
            }

            session.commitConfiguration()
            isStopped = false
        }

        captureQueue.async { [weak self] in
            guard let self = self, !self.isStopped else { return }
            self.session.startRunning()
        }
        return 0
    }

    func stop() -> Int32 {
        captureQueue.sync {
            isStopped = true
            _ = finishRecordingLocked(reason: 4)
            // Inputs are already marked finished: drop the mic and restore the app's AVAudioSession category now
            // rather than only when the (asynchronous) writer completes.
            detachAudioLocked()
            if session.isRunning {
                session.stopRunning()
            }
        }
        visionQueue.sync {}
        return 0
    }

    func destroy() {
        _ = stop()
        captureQueue.sync {
            frameCallback = nil
            barcodeCallback = nil
            stateCallback = nil
            captureCallback = nil
            userData = nil
            previewLayer = nil
            videoDevice = nil
            pendingPhotos.removeAll()
        }
    }

    /// Keeps data-output frames in sensor orientation (the GPU preview and the writer transform rotate them).
    func pinDataOutputRotation() {
        guard let conn = videoOutput?.connection(with: .video) else { return }
        if #available(macOS 14.0, iOS 17.0, *) {
            if conn.isVideoRotationAngleSupported(0) {
                conn.videoRotationAngle = 0
            }
        }
    }

    /// With Video enabled stills are limited to the active format; Photo-only uses the `.photo` preset maximum.
    func configurePhotoDimensions() {
        guard let output = photoOutput, let device = videoDevice else { return }
        if let largest = device.activeFormat.supportedMaxPhotoDimensions.last {
            output.maxPhotoDimensions = largest
        }
    }

    /// Lens switch (D18): swaps the `AVCaptureDeviceInput` inside one configuration transaction.
    func switchDevice(_ uniqueID: String) -> Int32 {
        guard let device = ravia_findDevice(uniqueID: uniqueID),
              let input = try? AVCaptureDeviceInput(device: device)
        else { return 1 }
        let coordinator = ravia_makeRotationCoordinator(device)
        return captureQueue.sync {
            if recorder != nil { return 3 }
            session.beginConfiguration()
            let old = videoInput
            if let old = old { session.removeInput(old) }
            guard session.canAddInput(input) else {
                if let old = old, session.canAddInput(old) { session.addInput(old) }
                session.commitConfiguration()
                return 1
            }
            session.addInput(input)
            videoInput = input
            videoDevice = device
            rotationCoordinator = coordinator
            pinDataOutputRotation()
            configurePhotoDimensions()
            session.commitConfiguration()
            return 0
        }
    }

    /// `CameraCapabilities` bits for the configured outputs and the active device.
    func capabilities() -> UInt32 {
        captureQueue.sync {
            var caps: UInt32 = 8
            if photoOutput != nil {
                caps |= 1
                if videoDevice?.hasFlash == true { caps |= 16 }
            }
            if wantsVideo && videoOutput != nil {
                caps |= 2
                if AVCaptureDevice.default(for: .audio) != nil { caps |= 4 }
            }
            if barcodeFormats != 0 && captureModes != 0 { caps |= 32 }
            return caps
        }
    }

    func emitCaptureLocked(kind: Int32, requestId: Int64, row: String) {
        guard let cb = captureCallback else { return }
        let utf8 = Array(row.utf8)
        utf8.withUnsafeBufferPointer { buf in
            cb(userData, kind, requestId, buf.baseAddress, UInt(buf.count))
        }
    }

    func emitCapture(kind: Int32, requestId: Int64, row: String) {
        captureQueue.async { [weak self] in
            self?.emitCaptureLocked(kind: kind, requestId: requestId, row: row)
        }
    }

    func setTorch(_ enabled: Bool) -> Bool {
        captureQueue.sync {
            guard let dev = videoDevice, dev.hasTorch else { return false }
            do {
                try dev.lockForConfiguration()
                dev.torchMode = enabled ? .on : .off
                dev.unlockForConfiguration()
                return true
            } catch {
                return false
            }
        }
    }

    func captureOutput(
        _ output: AVCaptureOutput,
        didOutput sampleBuffer: CMSampleBuffer,
        from connection: AVCaptureConnection
    ) {
        if output === audioOutput {
            recorder?.appendAudio(sampleBuffer)
            return
        }
        if isStopped { return }
        if recorder != nil { handleRecordingVideoSample(sampleBuffer) }
        guard let pixelBuffer = CMSampleBufferGetImageBuffer(sampleBuffer) else { return }

        if previewMode == 0, let cb = frameCallback, let surface = CVPixelBufferGetIOSurface(pixelBuffer)?.takeUnretainedValue() {
            let retained = Unmanaged.passRetained(surface).toOpaque()
            let w = UInt32(IOSurfaceGetWidth(surface))
            let h = UInt32(IOSurfaceGetHeight(surface))
            cb(userData, UnsafeRawPointer(retained), w, h, 0)
        }

        if barcodeFormats != 0, barcodeCallback != nil, !visionInFlight {
            let nowNs = DispatchTime.now().uptimeNanoseconds
            if nowNs &- lastBarcodeTimeNs >= 120_000_000 {
                lastBarcodeTimeNs = nowNs
                visionInFlight = true
                let retainedBuffer = pixelBuffer
                visionQueue.async { [weak self] in
                    self?.runVisionBarcodes(pixelBuffer: retainedBuffer)
                }
            }
        }
    }

    private func runVisionBarcodes(pixelBuffer: CVPixelBuffer) {
        defer {
            captureQueue.async { [weak self] in self?.visionInFlight = false }
        }
        let req = VNDetectBarcodesRequest()
        req.symbologies = mapSymbologies(barcodeFormats)
        let handler = VNImageRequestHandler(cvPixelBuffer: pixelBuffer, options: [:])
        guard (try? handler.perform([req])) != nil,
              let results = req.results,
              let first = results.first,
              let payload = first.payloadStringValue,
              !payload.isEmpty
        else { return }

        let formatMask = reverseSymbology(first.symbology)
        let tsMs = Int64(Date().timeIntervalSince1970 * 1000.0)
        captureQueue.sync {
            guard !isStopped, let cb = barcodeCallback else { return }
            let utf8 = Array(payload.utf8)
            utf8.withUnsafeBufferPointer { buf in
                cb(userData, buf.baseAddress, UInt(buf.count), formatMask, tsMs)
            }
        }
    }
}

private func mapSymbologies(_ mask: UInt32) -> [VNBarcodeSymbology] {
    var list: [VNBarcodeSymbology] = []
    if (mask & (1 << 0)) != 0 { list.append(.qr) }
    if (mask & (1 << 1)) != 0 { list.append(.ean13) }
    if (mask & (1 << 2)) != 0 { list.append(.ean8) }
    if (mask & (1 << 3)) != 0 { list.append(.code128) }
    if (mask & (1 << 4)) != 0 { list.append(.code39) }
    if (mask & (1 << 5)) != 0 { list.append(.pdf417) }
    if (mask & (1 << 6)) != 0 { list.append(.dataMatrix) }
    if (mask & (1 << 7)) != 0 { list.append(.aztec) }
    if (mask & (1 << 9)) != 0 { list.append(.upce) }
    return list
}

private func reverseSymbology(_ sym: VNBarcodeSymbology) -> UInt32 {
    switch sym {
    case .qr: return 1 << 0
    case .ean13: return 1 << 1
    case .ean8: return 1 << 2
    case .code128: return 1 << 3
    case .code39: return 1 << 4
    case .pdf417: return 1 << 5
    case .dataMatrix: return 1 << 6
    case .aztec: return 1 << 7
    case .upce: return 1 << 9
    default: return 1 << 0
    }
}

private let registryLock = NSLock()
private var nextHandle: UInt64 = 1
private var sessions: [UInt64: CameraSessionHolder] = [:]

@_cdecl("ravia_camera_apple_create")
public func ravia_camera_apple_create(
    _ facing: UInt32,
    _ previewMode: UInt32,
    _ barcodeFormats: UInt32,
    _ targetWidth: UInt32,
    _ targetHeight: UInt32,
    _ frameCallback: RaviaCameraFrameCallback?,
    _ barcodeCallback: RaviaCameraBarcodeCallback?,
    _ stateCallback: RaviaCameraStateCallback?,
    _ userData: UnsafeMutableRawPointer?
) -> UInt64 {
    ravia_camera_apple_create_ex(
        facing, previewMode, barcodeFormats, targetWidth, targetHeight,
        nil, 0, 0,
        frameCallback, barcodeCallback, stateCallback, nil, userData
    )
}

/// Extended create (D15): optional logical `deviceId` (UTF-8, from `copy_devices`), `CameraCaptureModes` bits and the
/// capture-result callback. `ravia_camera_apple_create` delegates here.
@_cdecl("ravia_camera_apple_create_ex")
public func ravia_camera_apple_create_ex(
    _ facing: UInt32,
    _ previewMode: UInt32,
    _ barcodeFormats: UInt32,
    _ targetWidth: UInt32,
    _ targetHeight: UInt32,
    _ deviceId: UnsafePointer<UInt8>?,
    _ deviceIdLen: Int32,
    _ captureModes: UInt32,
    _ frameCallback: RaviaCameraFrameCallback?,
    _ barcodeCallback: RaviaCameraBarcodeCallback?,
    _ stateCallback: RaviaCameraStateCallback?,
    _ captureCallback: RaviaCameraCaptureCallback?,
    _ userData: UnsafeMutableRawPointer?
) -> UInt64 {
    let holder = CameraSessionHolder(
        facing: facing,
        previewMode: previewMode,
        barcodeFormats: barcodeFormats,
        targetWidth: targetWidth,
        targetHeight: targetHeight,
        captureModes: captureModes,
        requestedDeviceId: ravia_string(deviceId, deviceIdLen),
        frameCallback: frameCallback,
        barcodeCallback: barcodeCallback,
        stateCallback: stateCallback,
        captureCallback: captureCallback,
        userData: userData
    )
    registryLock.lock()
    let handle = nextHandle
    nextHandle &+= 1
    if nextHandle == 0 { nextHandle = 1 }
    sessions[handle] = holder
    registryLock.unlock()
    return handle
}

func ravia_string(_ ptr: UnsafePointer<UInt8>?, _ len: Int32) -> String? {
    guard let ptr = ptr, len > 0 else { return nil }
    return String(decoding: UnsafeBufferPointer(start: ptr, count: Int(len)), as: UTF8.self)
}

func ravia_holder(_ handle: UInt64) -> CameraSessionHolder? {
    registryLock.lock()
    defer { registryLock.unlock() }
    return sessions[handle]
}

@_cdecl("ravia_camera_apple_switch_device")
public func ravia_camera_apple_switch_device(
    _ handle: UInt64,
    _ deviceId: UnsafePointer<UInt8>?,
    _ deviceIdLen: Int32
) -> Int32 {
    guard let holder = ravia_holder(handle), let id = ravia_string(deviceId, deviceIdLen) else { return 1 }
    return holder.switchDevice(id)
}

@_cdecl("ravia_camera_apple_capabilities")
public func ravia_camera_apple_capabilities(_ handle: UInt64) -> UInt32 {
    ravia_holder(handle)?.capabilities() ?? 0
}

@_cdecl("ravia_camera_apple_start")
public func ravia_camera_apple_start(_ handle: UInt64) -> Int32 {
    registryLock.lock()
    let holder = sessions[handle]
    registryLock.unlock()
    return holder?.start() ?? 1
}

@_cdecl("ravia_camera_apple_stop")
public func ravia_camera_apple_stop(_ handle: UInt64) -> Int32 {
    registryLock.lock()
    let holder = sessions[handle]
    registryLock.unlock()
    return holder?.stop() ?? 1
}

@_cdecl("ravia_camera_apple_destroy")
public func ravia_camera_apple_destroy(_ handle: UInt64) {
    registryLock.lock()
    let holder = sessions.removeValue(forKey: handle)
    registryLock.unlock()
    holder?.destroy()
}

@_cdecl("ravia_camera_apple_set_torch")
public func ravia_camera_apple_set_torch(_ handle: UInt64, _ enabled: Bool) -> Bool {
    registryLock.lock()
    let holder = sessions[handle]
    registryLock.unlock()
    return holder?.setTorch(enabled) ?? false
}

@_cdecl("ravia_camera_apple_get_preview_layer")
public func ravia_camera_apple_get_preview_layer(_ handle: UInt64) -> UnsafeMutableRawPointer? {
    registryLock.lock()
    let holder = sessions[handle]
    registryLock.unlock()
    guard let layer = holder?.previewLayer else { return nil }
    return Unmanaged.passUnretained(layer).toOpaque()
}

@_cdecl("ravia_camera_apple_release_iosurface")
public func ravia_camera_apple_release_iosurface(_ ioSurfaceRef: UnsafeMutableRawPointer?) {
    guard let ptr = ioSurfaceRef else { return }
    Unmanaged<IOSurfaceRef>.fromOpaque(ptr).release()
}

/// Deterministic zero-hardware C-ABI streaming self-test entrypoint used to verify Swift
/// `@_cdecl` `.framework` → C# `[LibraryImport]` + `[UnmanagedCallersOnly]` 0 B GC interop.
@_cdecl("ravia_camera_apple_stream_test")
public func ravia_camera_apple_stream_test(
    _ count: Int32,
    _ callback: RaviaCameraPingCallback?,
    _ userData: UnsafeMutableRawPointer?
) -> Int32 {
    guard let cb = callback, count > 0 else { return 0 }
    for i in 0..<count {
        cb(userData, i)
    }
    return count
}
