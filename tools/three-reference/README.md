# three.js reference harness (dev-only)

Generates the three.js **r186** reference data that `tests/Ravia.Three.Tests` compares against. Nothing here ships; `node_modules/` is gitignored.

```bash
cd tools/three-reference
npm ci             # installs the pinned three@0.186.0 from package-lock.json
npm run fixtures   # writes tests/Ravia.Three.Tests/Fixtures/three-r186/*.json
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
