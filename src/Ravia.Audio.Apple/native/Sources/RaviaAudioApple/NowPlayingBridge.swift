import AVFoundation
import Foundation
import MediaPlayer
#if os(iOS)
import UIKit
#else
import AppKit
#endif

/// `commandCb(userData, command, position, interval)` — main thread; `command` is a single `RemoteCommands` flag.
public typealias RaviaRemoteCommandCallback =
    @convention(c) (UnsafeMutableRawPointer?, Int32, Double, Double) -> Void

/// Byte layout of the blittable `RaviaNowPlayingInfo` struct passed by C# (`Marshal.OffsetOf` is pinned to these values by
/// the Lane D ABI tests): four UTF-8 pointers, four `Int32` lengths, two `Double`s, one `Float` and one reserved `Int32`.
enum RaviaNowPlayingInfoLayout {
    static let title = 0
    static let artist = 8
    static let album = 16
    static let artworkPath = 24
    static let titleLength = 32
    static let artistLength = 36
    static let albumLength = 40
    static let artworkPathLength = 44
    static let durationSeconds = 48
    static let elapsedSeconds = 56
    static let playbackRate = 64
    static let reserved = 68
    static let size = 72
}

/// `MPNowPlayingInfoCenter` metadata + `MPRemoteCommandCenter` targets for the enabled `RemoteCommands` mask.
enum RaviaNowPlayingBridge {
    private static var targets: [(MPRemoteCommand, Any)] = []
    private static var callback: RaviaRemoteCommandCallback?
    private static var userData: UnsafeMutableRawPointer?

    static func string(_ info: UnsafeRawPointer, _ pointerOffset: Int, _ lengthOffset: Int) -> String? {
        let ptr = info.load(fromByteOffset: pointerOffset, as: UnsafePointer<UInt8>?.self)
        let len = info.load(fromByteOffset: lengthOffset, as: Int32.self)
        return raviaAudioString(ptr, len)
    }

    static func update(_ info: UnsafeRawPointer) {
        typealias L = RaviaNowPlayingInfoLayout
        var dict: [String: Any] = [:]
        dict[MPMediaItemPropertyTitle] = string(info, L.title, L.titleLength) ?? ""
        if let artist = string(info, L.artist, L.artistLength) { dict[MPMediaItemPropertyArtist] = artist }
        if let album = string(info, L.album, L.albumLength) { dict[MPMediaItemPropertyAlbumTitle] = album }
        let duration = info.load(fromByteOffset: L.durationSeconds, as: Double.self)
        let elapsed = info.load(fromByteOffset: L.elapsedSeconds, as: Double.self)
        let rate = info.load(fromByteOffset: L.playbackRate, as: Float.self)
        if duration > 0 {
            dict[MPMediaItemPropertyPlaybackDuration] = duration
        } else {
            dict[MPNowPlayingInfoPropertyIsLiveStream] = true
        }

        dict[MPNowPlayingInfoPropertyElapsedPlaybackTime] = max(0, elapsed)
        dict[MPNowPlayingInfoPropertyPlaybackRate] = Double(rate)
        dict[MPNowPlayingInfoPropertyMediaType] = MPNowPlayingInfoMediaType.audio.rawValue
        if let path = string(info, L.artworkPath, L.artworkPathLength), let artwork = loadArtwork(path) {
            dict[MPMediaItemPropertyArtwork] = artwork
        }

        let center = MPNowPlayingInfoCenter.default()
        center.nowPlayingInfo = dict
        #if os(macOS)
        center.playbackState = rate > 0 ? .playing : .paused
        #endif
    }

    static func clear() {
        let center = MPNowPlayingInfoCenter.default()
        center.nowPlayingInfo = nil
        #if os(macOS)
        center.playbackState = .stopped
        #endif
    }

    private static func loadArtwork(_ path: String) -> MPMediaItemArtwork? {
        #if os(iOS)
        guard let image = UIImage(contentsOfFile: path) else { return nil }
        #else
        guard let image = NSImage(contentsOfFile: path) else { return nil }
        #endif
        return MPMediaItemArtwork(boundsSize: image.size) { _ in image }
    }

    static func setCommands(_ mask: Int32, _ cb: RaviaRemoteCommandCallback?, _ data: UnsafeMutableRawPointer?) {
        for (command, token) in targets {
            command.removeTarget(token)
            command.isEnabled = false
        }

        targets.removeAll()
        callback = cb
        userData = data
        guard cb != nil else { return }
        let center = MPRemoteCommandCenter.shared()
        add(center.playCommand, 1, mask)
        add(center.pauseCommand, 2, mask)
        add(center.togglePlayPauseCommand, 4, mask)
        add(center.stopCommand, 8, mask)
        add(center.nextTrackCommand, 16, mask)
        add(center.previousTrackCommand, 32, mask)
        if mask & 64 != 0 { center.skipForwardCommand.preferredIntervals = [15] }
        if mask & 128 != 0 { center.skipBackwardCommand.preferredIntervals = [15] }
        add(center.skipForwardCommand, 64, mask)
        add(center.skipBackwardCommand, 128, mask)
        add(center.changePlaybackPositionCommand, 256, mask)
    }

    private static func add(_ command: MPRemoteCommand, _ flag: Int32, _ mask: Int32) {
        guard mask & flag != 0 else {
            command.isEnabled = false
            return
        }

        command.isEnabled = true
        let token = command.addTarget { event in
            var position = 0.0
            var interval = 0.0
            if let change = event as? MPChangePlaybackPositionCommandEvent { position = change.positionTime }
            if let skip = event as? MPSkipIntervalCommandEvent { interval = skip.interval }
            guard let cb = callback else { return .commandFailed }
            cb(userData, flag, position, interval)
            return .success
        }
        targets.append((command, token))
    }
}

@_cdecl("ravia_audio_apple_nowplaying_update")
public func ravia_audio_apple_nowplaying_update(_ info: UnsafeRawPointer?) -> Int32 {
    guard let info = info else { return 0 }
    RaviaNowPlayingBridge.update(info)
    return 1
}

@_cdecl("ravia_audio_apple_nowplaying_clear")
public func ravia_audio_apple_nowplaying_clear() {
    RaviaNowPlayingBridge.clear()
}

@_cdecl("ravia_audio_apple_nowplaying_set_commands")
public func ravia_audio_apple_nowplaying_set_commands(
    _ mask: Int32,
    _ callback: RaviaRemoteCommandCallback?,
    _ userData: UnsafeMutableRawPointer?
) {
    RaviaNowPlayingBridge.setCommands(mask, callback, userData)
}

@_cdecl("ravia_audio_apple_nowplaying_info_size")
public func ravia_audio_apple_nowplaying_info_size() -> Int32 {
    Int32(RaviaNowPlayingInfoLayout.size)
}
