// Ravia UI (Apache-2.0). Generator of the committed SciFiHelmet ASTC fixture (plan m10c F3a-3, K13/Q4 as switched on
// 2026-12-21): samples/Ravia.Samples.M10.Shared/Assets/SciFiHelmet-astc.glb.
//
// Reads Khronos glTF-Sample-Assets Models/SciFiHelmet/glTF (CC0-1.0; the .gltf, its .bin and four PNGs, checked against
// the SHA-256 values below), halves every texture to --max-edge, builds the full mip chain itself (sRGB-correct box
// filter for base colour, linear for metal-roughness and occlusion, renormalised normals), encodes every level to ASTC
// 4x4 with macOS ImageIO (org.khronos.astc, deterministic) and writes one self-contained GLB: the geometry bytes
// unchanged, and four precompressed KTX2 images (vkFormat 158 sRGB / 157 UNORM, no Zstd) referenced through
// KHR_texture_basisu (Ravia's documented precompressed superset, plan Q5). Prints sizes, GPU bytes and PSNR per level.
// The full-size sources are never committed.
//
// Usage: swift make-helmet-ktx2.swift SOURCE_DIR OUT.glb [--max-edge N]   (default 1024)
//        swift make-helmet-ktx2.swift --check
//   --check  only verify that ImageIO's ASTC encoder stores raw channel values (no colour management), top row first
import CryptoKit
import CoreGraphics
import Foundation
import ImageIO

/// The pinned sources: Khronos glTF-Sample-Assets commit 6927e3f720516e33929f0361d564a2c075f4b3d2.
let pinned = [
    "SciFiHelmet.gltf": "4b9e64c5337ddaba5b44821d76786bcad3b5b78f877cf034ec6163dc8baca35a",
    "SciFiHelmet.bin": "6a7af42896359f8e0d9ba65260cbb7b1a1d36aa787439d3775a48aba1f9a25ba",
    "SciFiHelmet_BaseColor.png": "bda08dd029775ea0964d5721b779a639da091222eaa750233ba34e01e3eeace2",
    "SciFiHelmet_MetallicRoughness.png": "f38f025af3201697679e2a04ba4cf01b4506e68ce4e0e0f09c268a7dfb80b2c3",
    "SciFiHelmet_Normal.png": "437c034b60900b503bb41be3328011ab3b7602c8454f8eebcab98929ea25fe99",
    "SciFiHelmet_AmbientOcclusion.png": "95823e77b0a6e45308b53be4fdf1b7a7b6ac085c190dc1c5ef47097d0e35eb2f",
]
// One colour space for every decode and encode: the encoder's input values are then the file's stored values.
let space = CGColorSpace(name: CGColorSpace.sRGB)!

enum Role: String { case baseColor, metallicRoughness, occlusion, normal }

func fail(_ message: String) -> Never {
    FileHandle.standardError.write(Data("make-helmet-ktx2: \(message)\n".utf8))
    exit(1)
}

// MARK: pixels

struct Pixels {
    var width: Int, height: Int
    var rgba: [UInt8]
}

func decode(_ data: Data) -> Pixels {
    guard let source = CGImageSourceCreateWithData(data as CFData, nil),
          let image = CGImageSourceCreateImageAtIndex(source, 0, [kCGImageSourceShouldCache: false] as CFDictionary)
    else { fail("cannot decode an image") }
    // Drawing into `space` converts a tagged image from its own profile. The stored values are only kept when the
    // image is untagged or already sRGB, so any other embedded ICC profile is rejected instead of silently converted.
    let props = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any]
    if let profile = props?[kCGImagePropertyProfileName] as? String, !profile.lowercased().contains("srgb") {
        fail("image carries the ICC profile \"\(profile)\"; only untagged or sRGB images are supported")
    }
    if let cs = image.colorSpace, cs.model != .rgb { fail("image is not RGB (colour model \(cs.model.rawValue))") }
    // Drawing premultiplies, so a transparent texel would change the stored colour.
    if image.alphaInfo != .none, image.alphaInfo != .noneSkipLast, image.alphaInfo != .noneSkipFirst {
        guard image.bitsPerPixel == 32, image.alphaInfo == .last || image.alphaInfo == .premultipliedLast,
              let raw = image.dataProvider?.data as Data? else { fail("unexpected alpha layout \(image.alphaInfo.rawValue)") }
        for y in 0..<image.height {
            for x in 0..<image.width where raw[y * image.bytesPerRow + x * 4 + 3] != 255 { fail("image is not opaque") }
        }
    }
    return draw(image)
}

func draw(_ image: CGImage) -> Pixels {
    let (w, h) = (image.width, image.height)
    var rgba = [UInt8](repeating: 0, count: w * h * 4)
    rgba.withUnsafeMutableBytes { raw in
        let ctx = CGContext(data: raw.baseAddress, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w * 4,
                            space: space, bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)!
        ctx.interpolationQuality = .none
        ctx.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
    }
    for i in stride(from: 3, to: rgba.count, by: 4) { rgba[i] = 255 }
    return Pixels(width: w, height: h, rgba: rgba)
}

func image(_ p: Pixels) -> CGImage {
    let provider = CGDataProvider(data: Data(p.rgba) as CFData)!
    return CGImage(width: p.width, height: p.height, bitsPerComponent: 8, bitsPerPixel: 32, bytesPerRow: p.width * 4,
                   space: space, bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.noneSkipLast.rawValue),
                   provider: provider, decode: nil, shouldInterpolate: false, intent: .defaultIntent)!
}

func toLinear(_ v: UInt8) -> Double {
    let c = Double(v) / 255
    return c <= 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4)
}

func toSrgb(_ c: Double) -> UInt8 {
    let v = c <= 0.0031308 ? c * 12.92 : 1.055 * pow(c, 1 / 2.4) - 0.055
    return UInt8(max(0, min(255, (v * 255).rounded())))
}

func unorm(_ v: Double) -> UInt8 { UInt8(max(0, min(255, (v * 255).rounded()))) }

/// Box-filters `p` to half size (minimum 1) for `role`.
// Source samples and coverage weights of output pixel `i` when `size` source pixels shrink to `out`.
func footprint(_ i: Int, _ size: Int, _ out: Int) -> [(Int, Double)] {
    let scale = Double(size) / Double(out)
    let lo = Double(i) * scale, hi = Double(i + 1) * scale
    var taps: [(Int, Double)] = []
    var s = Int(lo.rounded(.down))
    while Double(s) < hi && s < size {
        let w = min(hi, Double(s + 1)) - max(lo, Double(s))
        if w > 1e-9 { taps.append((s, w)) }
        s += 1
    }
    return taps
}

func half(_ p: Pixels, _ role: Role) -> Pixels {
    let (w, h) = (max(1, p.width / 2), max(1, p.height / 2))
    var o = [UInt8](repeating: 255, count: w * h * 4)
    for y in 0..<h {
        for x in 0..<w {
            var acc = [0.0, 0.0, 0.0]
            var n = 0.0
            // Area-weighted box over the source footprint [x*W/w, (x+1)*W/w): an odd edge spreads its last row or
            // column over the two neighbouring output pixels instead of dropping it.
            for (sy, wy) in footprint(y, p.height, h) {
                for (sx, wx) in footprint(x, p.width, w) {
                    let i = (sy * p.width + sx) * 4
                    let weight = wy * wx
                    for c in 0..<3 {
                        let v = p.rgba[i + c]
                        switch role {
                        case .baseColor: acc[c] += weight * toLinear(v)
                        case .normal: acc[c] += weight * (Double(v) / 127.5 - 1)
                        case .metallicRoughness, .occlusion: acc[c] += weight * Double(v) / 255
                        }
                    }
                    n += weight
                }
            }
            let j = (y * w + x) * 4
            switch role {
            case .baseColor:
                for c in 0..<3 { o[j + c] = toSrgb(acc[c] / n) }
            case .normal:
                var len = (acc[0] * acc[0] + acc[1] * acc[1] + acc[2] * acc[2]).squareRoot()
                if len < 1e-6 { acc = [0, 0, n]; len = n }
                for c in 0..<3 { o[j + c] = unorm((acc[c] / len + 1) / 2) }
            case .metallicRoughness, .occlusion:
                for c in 0..<3 { o[j + c] = unorm(acc[c] / n) }
            }
        }
    }
    return Pixels(width: w, height: h, rgba: o)
}

// MARK: ASTC through ImageIO

func flipped(_ p: Pixels) -> Pixels {
    var o = [UInt8](repeating: 0, count: p.rgba.count)
    let row = p.width * 4
    for y in 0..<p.height { o.replaceSubrange(y * row..<(y + 1) * row, with: p.rgba[(p.height - 1 - y) * row..<(p.height - y) * row]) }
    return Pixels(width: p.width, height: p.height, rgba: o)
}

/// ASTC 4x4 blocks of `p` (the .astc file without its 16-byte header), first block row at the top (KTX2 "rd").
/// ImageIO's .astc writer stores the image bottom row first, so the input is flipped before encoding; its reader
/// returns the stored order unflipped, so `unastc` needs no flip.
func astc(_ p: Pixels) -> Data {
    let data = NSMutableData()
    guard let d = CGImageDestinationCreateWithData(data, "org.khronos.astc" as CFString, 1, nil) else {
        fail("ImageIO cannot write ASTC on this macOS")
    }
    CGImageDestinationAddImage(d, image(flipped(p)), nil)
    guard CGImageDestinationFinalize(d) else { fail("ASTC encode failed at \(p.width)x\(p.height)") }
    let bytes = data as Data
    let magic = bytes.prefix(4)
    guard magic == Data([0x13, 0xAB, 0xA1, 0x5C]), bytes[4] == 4, bytes[5] == 4, bytes[6] == 1 else {
        fail("ImageIO wrote an unexpected ASTC header")
    }
    let blocks = ((p.width + 3) / 4) * ((p.height + 3) / 4) * 16
    guard bytes.count == 16 + blocks else { fail("ASTC payload is \(bytes.count - 16) B, expected \(blocks) B") }
    return bytes.subdata(in: 16..<bytes.count)
}

/// Decodes ASTC blocks back through ImageIO (for the PSNR report).
func unastc(_ blocks: Data, _ w: Int, _ h: Int) -> Pixels {
    var file = Data([0x13, 0xAB, 0xA1, 0x5C, 4, 4, 1])
    for v in [w, h, 1] { file.append(contentsOf: [UInt8(v & 0xFF), UInt8((v >> 8) & 0xFF), UInt8((v >> 16) & 0xFF)]) }
    file.append(blocks)
    return decode(file)
}

func psnr(_ a: Pixels, _ b: Pixels) -> Double {
    var se = 0.0
    var n = 0.0
    for i in 0..<a.rgba.count where i % 4 != 3 {
        let d = Double(a.rgba[i]) - Double(b.rgba[i])
        se += d * d
        n += 1
    }
    return se == 0 ? 99 : 10 * log10(255 * 255 / (se / n))
}

/// A solid image must encode to void-extent blocks holding the raw channel values: proves the encoder does not
/// colour-manage normal or metal-roughness data.
func checkRawValues() {
    for (r, g, b) in [(200, 60, 128), (128, 128, 255), (10, 240, 90)] {
        var p = Pixels(width: 8, height: 8, rgba: [])
        for _ in 0..<64 { p.rgba += [UInt8(r), UInt8(g), UInt8(b), 255] }
        let blocks = astc(p)
        let block = [UInt8](blocks.prefix(16))
        guard block[0] == 0xFC, block[1] & 0x01 == 0x01 else {
            fail("solid input did not encode to a void-extent block: \(block)")
        }
        func u16(_ at: Int) -> Int { Int(block[at]) | Int(block[at + 1]) << 8 }
        let stored = [u16(8), u16(10), u16(12)].map { Int((Double($0) / 65535 * 255).rounded()) }
        guard stored == [r, g, b] else { fail("ImageIO changed raw values: stored \(stored), input \([r, g, b])") }
    }
    var bands = Pixels(width: 4, height: 8, rgba: [])
    for y in 0..<8 { for _ in 0..<4 { bands.rgba += y < 4 ? [255, 0, 0, 255] : [0, 0, 255, 255] } }
    let order = [UInt8](astc(bands))
    guard order[9] == 0xFF, order[13] == 0, order[25] == 0, order[29] == 0xFF else {
        fail("ASTC block rows are not stored top row first")
    }
    print("ImageIO ASTC encoder stores raw channel values, top block row first (void-extent checks passed)")
}

// MARK: KTX2

func le32(_ v: Int) -> [UInt8] { (0..<4).map { UInt8((v >> ($0 * 8)) & 0xFF) } }
func le64(_ v: Int) -> [UInt8] { (0..<8).map { UInt8((v >> ($0 * 8)) & 0xFF) } }
func align16(_ v: Int) -> Int { (v + 15) & ~15 }

func ktx2(_ levels: [Data], width: Int, height: Int, srgb: Bool) -> Data {
    var dfd = [UInt8](repeating: 0, count: 44)
    dfd.replaceSubrange(0..<4, with: le32(44))
    dfd.replaceSubrange(8..<12, with: le32(2 | (40 << 16)))
    (dfd[12], dfd[13], dfd[14], dfd[16], dfd[17], dfd[20]) = (162, 1, srgb ? 2 : 1, 3, 3, 16)
    dfd.replaceSubrange(28..<32, with: le32(127 << 16))
    dfd.replaceSubrange(40..<44, with: le32(-1 & 0xFFFF_FFFF))
    let kvd: [UInt8] = le32(18) + Array("KTXorientation\0rd\0".utf8) + [0, 0]
    let dfdAt = 80 + 24 * levels.count
    let kvdAt = dfdAt + dfd.count
    var at = align16(kvdAt + kvd.count)
    var offsets = [Int](repeating: 0, count: levels.count)
    for l in stride(from: levels.count - 1, through: 0, by: -1) {
        offsets[l] = at
        at = align16(at + levels[l].count)
    }
    var file = [UInt8](repeating: 0, count: at)
    file.replaceSubrange(0..<12, with: [0xAB, 0x4B, 0x54, 0x58, 0x20, 0x32, 0x30, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A])
    let header = [srgb ? 158 : 157, 1, width, height, 0, 0, 1, levels.count, 0, dfdAt, dfd.count, kvdAt, kvd.count]
    for (i, v) in header.enumerated() { file.replaceSubrange(12 + 4 * i..<16 + 4 * i, with: le32(v)) }
    for (l, level) in levels.enumerated() {
        let e = 80 + 24 * l
        file.replaceSubrange(e..<e + 8, with: le64(offsets[l]))
        file.replaceSubrange(e + 8..<e + 16, with: le64(level.count))
        file.replaceSubrange(e + 16..<e + 24, with: le64(level.count))
        file.replaceSubrange(offsets[l]..<offsets[l] + level.count, with: [UInt8](level))
    }
    file.replaceSubrange(dfdAt..<dfdAt + dfd.count, with: dfd)
    file.replaceSubrange(kvdAt..<kvdAt + kvd.count, with: kvd)
    return Data(file)
}

// MARK: GLB

func writeGlb(_ json: [String: Any], _ bin: Data) -> Data {
    var text = try! JSONSerialization.data(withJSONObject: json, options: [.sortedKeys])
    while text.count % 4 != 0 { text.append(0x20) }
    var payload = bin
    while payload.count % 4 != 0 { payload.append(0) }
    var file = Data()
    file.append(contentsOf: le32(0x4654_6C67) + le32(2) + le32(12 + 8 + text.count + 8 + payload.count))
    file.append(contentsOf: le32(text.count) + le32(0x4E4F_534A))
    file.append(text)
    file.append(contentsOf: le32(payload.count) + le32(0x004E_4942))
    file.append(payload)
    return file
}

// MARK: main

var maxEdge = 1024
var paths = [String]()
var args = CommandLine.arguments.dropFirst()
var checkOnly = false
while let a = args.popFirst() {
    switch a {
    case "--max-edge":
        guard let n = Int(args.popFirst() ?? ""), n > 0 else { fail("--max-edge needs a positive number") }
        maxEdge = n
    case "--check": checkOnly = true
    case _ where a.hasPrefix("-"): fail("unknown argument \(a)")
    default: paths.append(a)
    }
}

checkRawValues()
if checkOnly { exit(0) }
guard paths.count == 2 else { fail("usage: make-helmet-ktx2.swift SOURCE_DIR OUT.glb [--max-edge N]") }

func hex(_ data: Data) -> String { SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined() }

func read(_ name: String) -> Data {
    let url = URL(fileURLWithPath: paths[0]).appendingPathComponent(name)
    guard let expected = pinned[name] else { fail("\(name) is not a pinned source") }
    guard let data = try? Data(contentsOf: url) else { fail("missing \(url.path)") }
    guard hex(data) == expected else { fail("\(name) does not match its pinned SHA-256") }
    return data
}

var json = try! JSONSerialization.jsonObject(with: read("SciFiHelmet.gltf")) as! [String: Any]
var bin = read((json["buffers"] as! [[String: Any]])[0]["uri"] as! String)
var images = json["images"] as! [[String: Any]]
var textures = json["textures"] as! [[String: Any]]
var views = json["bufferViews"] as! [[String: Any]]
let material = (json["materials"] as! [[String: Any]])[0]
let pbr = material["pbrMetallicRoughness"] as! [String: Any]
func source(_ ref: Any?) -> Int { textures[(ref as! [String: Any])["index"] as! Int]["source"] as! Int }
let roles: [Int: Role] = [
    source(pbr["baseColorTexture"]): .baseColor,
    source(pbr["metallicRoughnessTexture"]): .metallicRoughness,
    source(material["occlusionTexture"]): .occlusion,
    source(material["normalTexture"]): .normal,
]
guard roles.count == images.count else { fail("expected one role per image, got \(roles.count) for \(images.count)") }

// The geometry keeps its bytes and offsets; one 16-byte aligned view per KTX2 image follows it.
let geometry = bin.count
var gpuTotal = 0
for index in images.indices {
    let role = roles[index]!
    var level = decode(read(images[index]["uri"] as! String))
    while max(level.width, level.height) > maxEdge { level = half(level, role) }
    let (width, height) = (level.width, level.height)
    var levels = [Data]()
    var line = "\(role.rawValue) \(width)x\(height) \(role == .baseColor ? "sRGB" : "linear"):"
    while true {
        let blocks = astc(level)
        levels.append(blocks)
        gpuTotal += blocks.count
        line += String(format: " L%d %.1fdB", levels.count - 1, psnr(level, unastc(blocks, level.width, level.height)))
        if level.width == 1 && level.height == 1 { break }
        level = half(level, role)
    }
    let file = ktx2(levels, width: width, height: height, srgb: role == .baseColor)
    while bin.count % 16 != 0 { bin.append(0) }
    views.append(["buffer": 0, "byteOffset": bin.count, "byteLength": file.count])
    bin.append(file)
    images[index] = ["bufferView": views.count - 1, "mimeType": "image/ktx2"]
    print("\(line)\n  \(levels.count) levels, \(levels.reduce(0) { $0 + $1.count }) B blocks, file \(file.count) B")
}
for i in textures.indices {
    let src = textures[i].removeValue(forKey: "source") as! Int
    textures[i]["extensions"] = ["KHR_texture_basisu": ["source": src]]
}
var asset = json["asset"] as! [String: Any]
asset["copyright"] = "CC0-1.0"
asset["extras"] = ["source": "KhronosGroup/glTF-Sample-Assets@6927e3f720516e33929f0361d564a2c075f4b3d2 Models/SciFiHelmet",
                   "changes": "textures reduced to \(maxEdge) px and re-encoded as ASTC 4x4 KTX2; geometry unchanged"]
json["asset"] = asset
json["bufferViews"] = views
json["images"] = images
json["textures"] = textures
json["buffers"] = [["byteLength": bin.count]]
json["extensionsUsed"] = ["KHR_texture_basisu"]
json["extensionsRequired"] = ["KHR_texture_basisu"]
let model = writeGlb(json, bin)
try! model.write(to: URL(fileURLWithPath: paths[1]))
print("geometry \(geometry) B unchanged; GPU blocks \(gpuTotal) B (\(String(format: "%.2f", Double(gpuTotal) / 1_048_576)) MiB)")
print("model \(model.count) B, SHA-256 \(hex(model))")
