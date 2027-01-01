# Authored image decoder test vectors

Minimal project-authored PNG and JPEG vectors (Apache-2.0) shared by native `ravia_native` (`ffi_three::assets`) tests and managed `Ravia.Three.Tests`.

The two 2×2 RGBA PNGs use filter 0, stored zlib blocks and row-major pixels `(255,1,2,0)`, `(3,254,4,255)`, `(5,6,253,127)`, `(0,0,0,255)`. Adam7 emits passes 1, 6 and 7. Both 5×3 grayscale JPEGs use unit quantization, one zero DC and an EOB with one-bit Huffman codes, followed by one-bit fill. SOF0 uses one scan. SOF2 splits DC and AC. Every expected sample is 128.

- `transparent.png` — 86 bytes, SHA-256 `65f0c6c64bf5dc05686729a77bb117997ac466b740c9689bc48b04a8d9d56697`
- `interlaced.png` — 87 bytes, SHA-256 `fd153bb4f0c35a7e13ad6a70f9897fc262a2a8f498a3da168989d0684328a73b`
- `gray.jpg` — 137 bytes, SHA-256 `825b8f33801b77c7766beb3e18f41750ccc7a7e5259fa2f3906677edc4e420e9`
- `progressive.jpg` — 148 bytes, SHA-256 `36861ff483205976d5d77bb4e0e26e352cea7c3f593db45f2f8a1841e89d00d7`
