# fox.glb

Derived from **Fox** in Khronos [glTF-Sample-Assets](https://github.com/KhronosGroup/glTF-Sample-Assets/tree/6927e3f720516e33929f0361d564a2c075f4b3d2/Models/Fox), commit `6927e3f720516e33929f0361d564a2c075f4b3d2`. The file is the same in commit `5bad5aaa0bbb5d0f9cdc934e626f27d0df1e79b8`, which the third-party notices name. The source is the committed test file `tests/Ravia.Three.Tests/Loaders/Fixtures/Fox.glb`, 162,852 B, SHA-256 `d97044e701822bac5a62696459b27d7b375aada5de8574ed4362edbba94771f7`.

**Licence and credits:**

- Model by [PixelMannen](https://opengameart.org/content/fox-and-shiba), [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/legalcode).
- Rigging and animation by [@tomkranis](https://sketchfab.com/3d-models/low-poly-fox-by-pixelmannen-animated-371dea88d7e04a76af5763f2a36866bc), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
- Conversion to glTF by [@AsoboStudio and @scurest](https://github.com/KhronosGroup/glTF-Sample-Models/pull/150#issuecomment-406300118), CC BY 4.0.

An app that shows the model has to name them. The gallery page does.

**Changes:** the geometry is compressed with `EXT_meshopt_compression` without loss. The PNG texture is unchanged, because it would be larger as Basis Universal. The skin and the clips Survey, Walk and Run are unchanged.

**Output:** 115,768 B, SHA-256 `f7f75800ba9e94c601c95555ed25c9ca0cf7dee595a817f6127c81354dd8b3e1`.

**Generator:** `node tools/ravia-model/convert.mjs tests/Ravia.Three.Tests/Loaders/Fixtures/Fox.glb /tmp/ravia-fox/fox.glb --no-textures`, from the root of the repository. The output needs a folder of its own: on macOS and Windows `Fox.glb` and `fox.glb` are one file.

**Tool:** `tools/ravia-model` of commit `9b3d9ab` (meshoptimizer 1.3.0, Basis Universal encoder v2_50), Node 24.8. Two runs gave the same bytes.
