# three.js reference harness (dev-only)

Generates the three.js **r186** reference data that `tests/Ravia.Three.Tests` compares against. Nothing here ships; `node_modules/` is gitignored.

```bash
cd tools/three-reference
npm ci             # installs the pinned three@0.186.0 from package-lock.json
npm run fixtures   # writes tests/Ravia.Three.Tests/Fixtures/three-r186/*.json and assets/fixtures/three-r186/sorting.json
npm run textures   # writes the eight golden textures (tests/Ravia.Three.Tests/Goldens/three-r186/textures/*.png)
npm run textures:check   # renders them twice in memory: both runs and the files on disk must be byte-identical
```

- `dump-fixtures.mjs` checks `THREE.REVISION === '186'` and uses a fixed-seed Mulberry32 generator, so reruns produce the same files. Inputs are rounded to float32 so the C# tests receive identical values.
- The output files cover math operations (`math.json`), colour parsing and transfer (`color.json`), camera projections and frustums in both coordinate systems (`cameras.json`), object hierarchies and rotation-sync sequences (`object3d.json`), every primitive geometry (`geometries.json`), and
  `Texture`/`DataTexture` defaults, `updateMatrix`, `transformUv`, copy/clone and material map properties (`textures.json`,
  plan m10b F2b; generated last so the earlier files keep their random sequence).
- `make-textures.mjs` (plan m10b F2b D13) draws the repo-owned, Apache-2.0 golden textures (`uv_grid`, `checker_alpha`,
  `normal_bumps`, `height_bumps`, `ao_rings`, `orm`, `matcap_clay`, `emissive_dots`, all ≤ 256², 8-bit RGBA) from pure
  maths with `node:zlib` only; no third-party art and no npm dependency.
- Regenerate only when moving to a new three.js revision. Bump the `three` version, the revision check and the `three-r186` folder name together, then re-run the fixture tests.

## Goldens (renderer pixels)

`npm run goldens` (`node render-goldens.mjs [--only name,name] [--chrome <path>]`) renders every scene in `tests/Ravia.Three.Tests/Goldens/three-r186/scenes.json` with three.js r186 `WebGPURenderer` (`antialias: true`, pixel ratio 1, 512×512) and writes `<scene>.png` plus `manifest.json` (three and Chrome versions, adapter per scene).

- Needs a local Google Chrome with WebGPU (default path `/Applications/Google Chrome.app`; the current goldens come from Chrome 159 on Apple Silicon / Metal). `puppeteer-core` (pinned) drives it headless; it never downloads a browser.
- The script fails loudly without real WebGPU: no `navigator.gpu`, a fallback adapter, or a WebGL2 backend are errors, never a silent fallback. Only scenes marked `"renderer": "webgl"` use `WebGLRenderer` (the `three-webgl` import-map alias in `golden-page/index.html`), reserved for `MeshDepthMaterial` (plan F1b Q3).
- **Schema 2** (plan m10b F2b): `scenes.json` has a file-level `textures` dictionary (an image `src` relative to the goldens
  folder, served at `/goldens/`, or inline `DataTexture` `data`/`width`/`height`/`format`/`type`, plus r186 texture properties
  with three.js numeric constants). Material map properties (`map`, `normalMap`, …) name an entry; `normalScale` and
  `clearcoatNormalScale` are `[x, y]`; geometry `"uv1": true` adds `uv1` = `uv`. Scenes without maps render exactly as in
  schema 1. `--out <dir>` renders into another folder without touching `manifest.json` (two-run self-comparisons).
- F2c keeps schema 2. A scene can set `shadowMap`, lights can set `shadow`, `castShadow` and a spotlight `map`,
  and meshes can set `castShadow` and `receiveShadow`. The two example ports and four focused shadow scenes
  use WebGPU. To reproduce them run
  `node render-goldens.mjs --only webgl_shadowmap,webgl_lights_spotlight,shadow_point_seam,shadow_vsm,shadow_alpha,spot_map_only`.
  The `shadows.json` fixture pins the light camera defaults and eight projection matrices independently of the images.
- Pixels are read in the page (`drawImage` of the WebGPU canvas into a 2D canvas, `getImageData`), so the PNGs hold straight sRGB RGBA without compositor or display-profile effects. Reruns on the same machine are byte-identical.
- `GoldenSceneTests` (macOS only) compares Ravia's native render against them with an OKLab ΔE metric. Regenerate only when the scenes, three.js revision or reference Chrome change, and say so in the commit.

three.js is MIT-licensed (`node_modules/three/LICENSE`); see `src/Ravia.Three/THIRD-PARTY-NOTICES.md`.

## HDR scenes and material maps (schema 3)

Run these commands from this directory after restoring the pinned packages. The second render goes into an ignored directory. Both renders must agree before refreshing the fixture hashes.

```bash
node make-environments.mjs
names=webgl_materials_envmaps_hdr,webgl_materials_standard,webgl_materials_physical,webgl_materials_toon,webgl_materials_matcap,env_room,env_blur,env_legacy,env_cube_axes,env_object_normal,env_normal_maps,env_depth_maps
node render-goldens.mjs --only "$names"
node render-goldens.mjs --only "$names" --out tmp/f2d-reference
for scene in tmp/f2d-reference/*.png; do
    cmp "$scene" "../../tests/Ravia.Three.Tests/Goldens/three-r186/${scene##*/}" || exit 1
done
node dump-fixtures.mjs --environments-only
```

The seven Radiance files are generated from integer coordinates in this repository. The 128 × 128 faces have distinct colours, a vertical gradient, off-axis lights and one to six white bars at the top left in +X, −X, +Y, −Y, +Z, −Z order. The 512 × 256 studio panorama uses four of those patterns. The reference loader decodes the files in the browser. The managed tests decode the same files through Ravia's loaders. The fixture `environments.json` pins the SHA-256 digests of the inputs and rendered PNGs along with the r186 defaults.

An `environmentSetup` object selects the F2d harness. It can name a `sky` and `lighting`, specify background blur, intensity and XYZ Euler rotations, and set `sigma` for the room capture. Scene and material texture references share four renderer-local names. `#studio` is the panorama, `#cube` is the raw HDR cube, `#filtered` is its CubeUV target, and `#room` is a filtered RoomEnvironment capture. Existing names continue to reference the file-level texture dictionary.

- [webgl_materials_envmaps_hdr](https://raw.githubusercontent.com/mrdoob/three.js/r186/examples/webgl_materials_envmaps_hdr.html) uses the HDR branch with project-owned faces, a fixed rotation of (0.30, 0.65, 0), roughness 0.15, metalness 1 and the debug floor visible. It runs under the common WebGPU harness with ACES and no GUI, orbit controls or time input.
- The Standard and Physical scenes reuse the geometry and materials of `materials_standard_grid` and `materials_physical`. Panorama lighting replaces the direct lights. Two Physical materials use a cube override, an independent rotation and the UV1 occlusion map. The Toon and Matcap scenes retain the objects and lights from `toon_gradient_3tone` and `matcap_clay` under a rotated panorama.
- Focused cases cover a room capture, sky blur, Basic/Lambert/Phong mixing, cube orientation, object-space normals, bump and displacement, and WebGL Depth cutouts. Only the Depth scene selects WebGL. All twelve use the default comparison limit. On 2026-12-15 both r186 passes yielded identical PNGs for each scene.

## Gallery models

`node render-goldens.mjs --gallery` draws the gallery page (route 34) with r186's own `KTX2Loader` and `MeshoptDecoder`, from the same model files as the sample. The page's camera, lights, tone mapping and the place of each model are in `tests/Ravia.Samples.M10.Tests/Loaders/Goldens/gallery/views.json`. `GalleryTests` does not read them: it draws the page's own scene at 512², so a change of the page fails until `views.json` and the images follow. Unknown options and `--out` without a folder stop the tool before it draws (`npm test`). It writes the PNGs and `reference.json` (hashes of the models, triangles, texture formats) beside it, or into `--out DIR` for a comparison of two runs.

Two things that Ravia does not draw are left out of the reference: transmission (`transmissionOff` counts the materials), and with `derivedTangents` the tangents of the file. SciFiHelmet needs the second one: in a close view r186 differs from Ravia in 0.76 % of the pixels with its tangents (limit 0.1 %) and in 0.000 % without them. FlightHelmet is compared with its tangents, 0.07 %.

## SciFiHelmet ASTC fixture

`swift scifi-helmet/make-helmet-ktx2.swift SOURCE_DIR OUT.glb [--max-edge 1024]` turns Khronos SciFi Helmet (CC0-1.0) into the committed `samples/Ravia.Samples.M10.Shared/Assets/SciFiHelmet-astc.glb`: unchanged geometry and four 1024² ASTC 4×4 KTX2 images referenced through `KHR_texture_basisu`. SOURCE_DIR holds `Models/SciFiHelmet/glTF` from glTF-Sample-Assets commit `6927e3f720516e33929f0361d564a2c075f4b3d2`; the tool refuses any file whose SHA-256 differs, and the full-size sources are never committed. It uses macOS ImageIO's built-in ASTC encoder, prints the PSNR of every level, and gives identical bytes on every run (a different macOS version may encode differently). [SciFiHelmet-astc.md](../../samples/Ravia.Samples.M10.Shared/Assets/SciFiHelmet-astc.md) records the hashes and the licence.
