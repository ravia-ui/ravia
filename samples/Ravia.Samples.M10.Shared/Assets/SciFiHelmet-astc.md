# SciFiHelmet-astc.glb

Derived from **SciFi Helmet** in Khronos [glTF-Sample-Assets](https://github.com/KhronosGroup/glTF-Sample-Assets/tree/6927e3f720516e33929f0361d564a2c075f4b3d2/Models/SciFiHelmet), commit `6927e3f720516e33929f0361d564a2c075f4b3d2`.

**Licence:** the model, its textures and its binary files are dedicated to the public domain under [CC0 1.0 Universal](https://creativecommons.org/publicdomain/zero/1.0/legalcode) (`CC0-1.0`), as that folder's `LICENSE.md` states. The licence excludes logos and trademarks. This derived file is offered under the same terms.

**Changes:** the four 2048² PNG textures are reduced to 1024² and stored as ASTC 4×4 KTX2 files with full mip chains (no Zstd), referenced through `KHR_texture_basisu`. Precompressed ASTC in that extension is a Ravia superset, so other viewers may refuse the file. The geometry bytes are unchanged. The model has no emissive map.

**Output:** 9,240,988 B, SHA-256 `004342d7411b712a1c9a651c3be78619a6eb4bdd99646618ad69ef28f623baeb`.

**On phones:** `GLTFLoader` refuses a single file of 8 MiB or more there, so it cannot open this GLB directly. The M10 routes open byte ranges of it as a `.gltf` and two `.bin` files (`SciFiHelmet.cs`).

**Generator:** `swift tools/three-reference/scifi-helmet/make-helmet-ktx2.swift SOURCE_DIR OUT.glb` on macOS. It refuses sources whose SHA-256 differs from this list:

| Source file | SHA-256 |
|---|---|
| `SciFiHelmet.gltf` | `4b9e64c5337ddaba5b44821d76786bcad3b5b78f877cf034ec6163dc8baca35a` |
| `SciFiHelmet.bin` | `6a7af42896359f8e0d9ba65260cbb7b1a1d36aa787439d3775a48aba1f9a25ba` |
| `SciFiHelmet_BaseColor.png` | `bda08dd029775ea0964d5721b779a639da091222eaa750233ba34e01e3eeace2` |
| `SciFiHelmet_MetallicRoughness.png` | `f38f025af3201697679e2a04ba4cf01b4506e68ce4e0e0f09c268a7dfb80b2c3` |
| `SciFiHelmet_Normal.png` | `437c034b60900b503bb41be3328011ab3b7602c8454f8eebcab98929ea25fe99` |
| `SciFiHelmet_AmbientOcclusion.png` | `95823e77b0a6e45308b53be4fdf1b7a7b6ac085c190dc1c5ef47097d0e35eb2f` |
