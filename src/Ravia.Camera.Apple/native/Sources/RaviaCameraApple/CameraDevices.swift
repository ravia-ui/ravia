import AVFoundation
import Foundation

// Logical camera enumeration (D18). `AVCaptureDevice.DiscoverySession` never requires camera permission, so the
// table can be read before the first prompt. Wire format (parsed by C# `CameraDeviceTable.Parse`), one row per device:
//   id \t name \t facing \t lens \t focal35 \t torch \t virtual

enum CameraLensCode: Int {
    case unknown = 0, wide = 1, ultraWide = 2, telephoto = 3, trueDepth = 4, external = 5, virtual = 6
}

func ravia_discoveryDeviceTypes() -> [AVCaptureDevice.DeviceType] {
    #if os(iOS)
    var types: [AVCaptureDevice.DeviceType] = [
        .builtInWideAngleCamera,
        .builtInUltraWideCamera,
        .builtInTelephotoCamera,
        .builtInTrueDepthCamera,
        .builtInDualCamera,
        .builtInDualWideCamera,
        .builtInTripleCamera,
    ]
    if #available(iOS 17.0, *) {
        types.append(.external)
    }
    return types
    #else
    if #available(macOS 14.0, *) {
        return [.builtInWideAngleCamera, .external, .continuityCamera]
    }
    return [.builtInWideAngleCamera]
    #endif
}

func ravia_discoverDevices() -> [AVCaptureDevice] {
    AVCaptureDevice.DiscoverySession(
        deviceTypes: ravia_discoveryDeviceTypes(),
        mediaType: .video,
        position: .unspecified
    ).devices
}

func ravia_findDevice(uniqueID: String) -> AVCaptureDevice? {
    if let match = ravia_discoverDevices().first(where: { $0.uniqueID == uniqueID }) {
        return match
    }
    return AVCaptureDevice(uniqueID: uniqueID)
}

func ravia_lensCode(_ device: AVCaptureDevice) -> CameraLensCode {
    if ravia_isExternal(device) { return .external }
    #if os(iOS)
    switch device.deviceType {
    case .builtInUltraWideCamera: return .ultraWide
    case .builtInTelephotoCamera: return .telephoto
    case .builtInTrueDepthCamera: return .trueDepth
    case .builtInDualCamera, .builtInDualWideCamera, .builtInTripleCamera: return .virtual
    case .builtInWideAngleCamera: return .wide
    default: return .unknown
    }
    #else
    return device.deviceType == .builtInWideAngleCamera ? .wide : .unknown
    #endif
}

func ravia_isExternal(_ device: AVCaptureDevice) -> Bool {
    #if os(iOS)
    if #available(iOS 17.0, *) { return device.deviceType == .external }
    return false
    #else
    if #available(macOS 14.0, *) {
        return device.deviceType == .external || device.deviceType == .continuityCamera
    }
    return false
    #endif
}

/// Facing code (`CameraFacing`): 0 back, 1 front, 2 external. The built-in Mac camera faces the user.
func ravia_facingCode(_ device: AVCaptureDevice) -> Int {
    if ravia_isExternal(device) { return 2 }
    switch device.position {
    case .back: return 0
    case .front: return 1
    default:
        #if os(macOS)
        return 1
        #else
        return 0
        #endif
    }
}

/// 35 mm-equivalent focal length from the active format's horizontal field of view (iOS only; 0 when unknown).
func ravia_focal35(_ device: AVCaptureDevice) -> Double {
    #if os(iOS)
    let fov = Double(device.activeFormat.videoFieldOfView)
    guard fov > 1, fov < 179 else { return 0 }
    return 36.0 / (2.0 * tan(fov * Double.pi / 360.0))
    #else
    return 0
    #endif
}

func ravia_isVirtual(_ device: AVCaptureDevice) -> Bool {
    #if os(iOS)
    return device.isVirtualDevice
    #else
    return false
    #endif
}

func ravia_sanitize(_ value: String) -> String {
    value.replacingOccurrences(of: "\t", with: " ").replacingOccurrences(of: "\n", with: " ")
}

func ravia_deviceTable() -> String {
    var rows: [String] = []
    for device in ravia_discoverDevices() {
        let focal = ravia_focal35(device)
        rows.append([
            ravia_sanitize(device.uniqueID),
            ravia_sanitize(device.localizedName),
            String(ravia_facingCode(device)),
            String(ravia_lensCode(device).rawValue),
            String(format: "%.2f", locale: Locale(identifier: "en_US_POSIX"), focal),
            device.hasTorch ? "1" : "0",
            ravia_isVirtual(device) ? "1" : "0",
        ].joined(separator: "\t"))
    }
    return rows.joined(separator: "\n")
}

/// Copies the UTF-8 device table into `buffer` (up to `capacity` bytes) and returns the full length in bytes, so
/// callers can size a buffer with a first `(nil, 0)` call. Works before camera permission is granted.
@_cdecl("ravia_camera_apple_copy_devices")
public func ravia_camera_apple_copy_devices(_ buffer: UnsafeMutablePointer<UInt8>?, _ capacity: Int32) -> Int32 {
    let utf8 = Array(ravia_deviceTable().utf8)
    if let buf = buffer, capacity > 0 {
        let count = min(Int(capacity), utf8.count)
        utf8.withUnsafeBufferPointer { src in
            if let base = src.baseAddress, count > 0 {
                buf.update(from: base, count: count)
            }
        }
    }
    return Int32(clamping: utf8.count)
}
