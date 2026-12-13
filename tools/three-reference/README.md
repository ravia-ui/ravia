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

three.js is MIT-licensed (`node_modules/three/LICENSE`); see `src/Ravia.Three/THIRD-PARTY-NOTICES.md`.
