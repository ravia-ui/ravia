# three.js reference harness (dev-only)

Generates the three.js **r186** reference data that `tests/Ravia.Three.Tests` compares against. Nothing here ships; `node_modules/` is gitignored.

```bash
cd tools/three-reference
npm ci             # installs the pinned three@0.186.0 from package-lock.json
npm run fixtures   # writes tests/Ravia.Three.Tests/Fixtures/three-r186/*.json
```

- `dump-fixtures.mjs` checks `THREE.REVISION === '186'` and uses a fixed-seed Mulberry32 generator, so reruns produce the same files. Inputs are rounded to float32 so the C# tests receive identical values.
- The output files cover math operations (`math.json`), colour parsing and transfer (`color.json`), camera projections and frustums in both coordinate systems (`cameras.json`), object hierarchies and rotation-sync sequences (`object3d.json`), and every primitive geometry (`geometries.json`).
- Regenerate only when moving to a new three.js revision. Bump the `three` version, the revision check and the `three-r186` folder name together, then re-run the fixture tests.

## Goldens (renderer pixels)

`npm run goldens` (`node render-goldens.mjs [--only name,name] [--chrome <path>]`) renders every scene in `tests/Ravia.Three.Tests/Goldens/three-r186/scenes.json` with three.js r186 `WebGPURenderer` (`antialias: true`, pixel ratio 1, 512×512) and writes `<scene>.png` plus `manifest.json` (three and Chrome versions, adapter per scene).

- Needs a local Google Chrome with WebGPU (default path `/Applications/Google Chrome.app`; the current goldens come from Chrome 159 on Apple Silicon / Metal). `puppeteer-core` (pinned) drives it headless; it never downloads a browser.
- The script fails loudly without real WebGPU: no `navigator.gpu`, a fallback adapter, or a WebGL2 backend are errors, never a silent fallback. Only scenes marked `"renderer": "webgl"` use `WebGLRenderer` (the `three-webgl` import-map alias in `golden-page/index.html`), reserved for `MeshDepthMaterial` (plan F1b Q3).
- Pixels are read in the page (`drawImage` of the WebGPU canvas into a 2D canvas, `getImageData`), so the PNGs hold straight sRGB RGBA without compositor or display-profile effects. Reruns on the same machine are byte-identical.
- `GoldenSceneTests` (macOS only) compares Ravia's native render against them with an OKLab ΔE metric. Regenerate only when the scenes, three.js revision or reference Chrome change, and say so in the commit.

three.js is MIT-licensed (`node_modules/three/LICENSE`); see `src/Ravia.Three/THIRD-PARTY-NOTICES.md`.
