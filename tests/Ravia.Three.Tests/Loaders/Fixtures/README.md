# glTF test fixtures

[Fox.glb](https://github.com/KhronosGroup/glTF-Sample-Assets/blob/5bad5aaa0bbb5d0f9cdc934e626f27d0df1e79b8/Models/Fox/glTF-Binary/Fox.glb) is unmodified and used only by tests; the M10 sample apps contain a changed copy (`samples/Ravia.Samples.M10.Shared/Models/fox.md`). It is distributed under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).

Model by [PixelMannen](https://opengameart.org/content/fox-and-shiba) and [@tomkranis](https://sketchfab.com/3d-models/low-poly-fox-by-pixelmannen-animated-371dea88d7e04a76af5763f2a36866bc) and [@AsoboStudio with @scurest](https://github.com/KhronosGroup/glTF-Sample-Models/pull/150#issuecomment-406300118).

The verified file is 162852 bytes with SHA-256 `d97044e701822bac5a62696459b27d7b375aada5de8574ed4362edbba94771f7` and Git blob `1ef5c0d05658caea339680fe581aa2c8302b3365`.

## Authored image vectors

The two 2×2 RGBA PNGs use filter 0, stored zlib blocks and row-major pixels (255,1,2,0), (3,254,4,255), (5,6,253,127), (0,0,0,255). Adam7 emits passes 1, 6 and 7. Both 5×3 grayscale JPEGs use unit quantization, one zero DC and an EOB with one-bit Huffman codes, followed by one-bit fill. SOF0 uses one scan. SOF2 splits DC and AC. Every expected sample is 128.

- `transparent.png` 86 bytes, SHA-256 `65f0c6c64bf5dc05686729a77bb117997ac466b740c9689bc48b04a8d9d56697`
- `interlaced.png` 87 bytes, SHA-256 `fd153bb4f0c35a7e13ad6a70f9897fc262a2a8f498a3da168989d0684328a73b`
- `gray.jpg` 137 bytes, SHA-256 `825b8f33801b77c7766beb3e18f41750ccc7a7e5259fa2f3906677edc4e420e9`
- `progressive.jpg` 148 bytes, SHA-256 `36861ff483205976d5d77bb4e0e26e352cea7c3f593db45f2f8a1841e89d00d7`

## Authored panel

Four XY corners at ±1 form a strip with faces (0,1,2) and (2,1,3). JSON embeds the same little-endian float data as the GLB. The quantized variant uses padded signed shorts. The meshopt variant stores a v1 delta index sequence in buffer 0 with a required URI-less fallback placeholder.

The scene pair adds a second, amber triangle at z = 0.01. The bindings variant adds a directional light, infinite-far camera and a PNG used as both sRGB and linear data.

- `scene.glb` 1044 bytes, SHA-256 `7b76d0ea00af0768c9258ca92209b52787b8650a414b6c409f7c39a4e2a77edd`
- `scene.gltf` 2006 bytes, SHA-256 `4ce8e979bfeb61d7c885d0f4a84842013c4095d1e8f0616305bec6ed236db4df`
- `meshopt.glb` 1004 bytes, SHA-256 `db127f0558273d6f5a78b50ab0e389d95cee7f5f676c81636c8fb5a77bc5a2bb`
- `quantized.glb` 720 bytes, SHA-256 `2d095504822a798ef67cda2b8740f84c397cc200a2bc7f780aeed72b0f6f3490`
- `bindings.glb` 1628 bytes, SHA-256 `93e3ed9d056a1642262c815a4b2524c8286e416a95e0bcab135597f49b42e516`

## Optimized models

Output of `tools/ravia-model`, written by `node tools/ravia-model/test/fixtures.mjs`. The tool's tests fail when they are out of date.

- `optimized/Fox.glb` is the Fox above with compressed geometry and its texture as UASTC at 256×256. It is under the same CC BY 4.0 licence and attribution.
- `optimized/everything.source.glb` is authored in `tools/ravia-model/test/models.mjs`: a grid with a skin, a clip, a morph target, three index types and one image that is both a colour and a normal map, and a mesh with sparse data. `optimized/everything.glb` is made from it.

## Independent r186 checks

From the provisioned `tools/three-reference` directory, `node render-goldens.mjs --loader` reads these six models, writes `expected.json` and renders only the panel into `../Goldens/scene.png` relative to this fixture directory. The r186 reference records local matrices and hierarchy, primitive counts, source associations, material type, side, alpha, texture transforms and clip tracks. For Fox, the assertions cover all 24 joint links, 1,728 nonindexed vertices by count, sampled positions and UVs at the first, middle and last vertices, and all tracks’ paths, key counts, time endpoints and first values. No Fox pixel or animation playback comparison is implied. Two Chrome 159 WebGPU runs produced the same panel PNG, SHA-256 `be355dd22cfbb3cfac791626d968cc18544bd078199adac92656595213c24a5f`.
