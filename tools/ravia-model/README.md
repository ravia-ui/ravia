# ravia-model

The build-time glTF optimizer behind `<RaviaModel Optimize="true">`. It runs on the developer's machine and is never part of an app or a NuGet package. For use in a project, see [Make a model smaller](../../learn/src/content/docs/three/gltf-optimize.mdx).

```bash
cd tools/ravia-model      # needs Node 20 or later
npm ci                    # meshoptimizer 1.3.0 (MIT)
npm run fetch             # Basis Universal encoder v2_50 (Apache-2.0), 3.4 MB from GitHub, checked by SHA-256
npm test                  # or `make model-tool-test` in the repository root
node convert.mjs model.gltf model.glb [--max-texture-size 1024] [--no-textures]
```

These two commands are the only ones that download anything. `node_modules/` and `vendor/` are not tracked. `make ci` skips the tests with a message when they are missing.

| File | Content |
|---|---|
| `convert.mjs` | Entry point, checks the version of Node |
| `main.mjs` | The list that the build writes, the record that skips unchanged models, messages |
| `optimize.mjs` | One model: pack, write, compare the result with the source |
| `budget.mjs` | What the reader allows on phones and desktops, and the warning |
| `gltf.mjs` | Reads and writes glTF and GLB |
| `geometry.mjs` | `EXT_meshopt_compression` |
| `textures.mjs`, `encoder.mjs` | `KHR_texture_basisu`: which image has which role, and the encoder in worker threads |
| `images.mjs` | Recognizes image files and refuses those that Ravia does not read |
| `ktx2.mjs` | Reads KTX2 and removes levels above `MaxTextureSize` |
| `fetch.mjs` | The download |
| `test/*.test.mjs` | The tests: tool and list, reader, textures and threads, limits |
| `test/fixtures.mjs` | Writes the models in `tests/Ravia.Three.Tests/Loaders/Fixtures/optimized` |

## The list

The build starts the tool once per project and target framework:

```
node convert.mjs --list <models.list> --project <folder> --output <folder>
```

One model per line, five fields separated by tabs: source, name in the app, `Link` or `LogicalName` as written, `MaxTextureSize`, `Textures`. The last three may be empty. Outputs go to `<output>/files/<name in the app>`. For each one the tool writes a record to `<output>/records/`, with a SHA-256 over the model, every file it refers to, the options and the tool itself. If that is unchanged, the model is skipped. Outputs of models that left the list are deleted before anything new is written, and so are folders that are empty then.

Messages have the form that MSBuild reads: `file : error RAVM001: text`. `RAVM001` is a model or an option, `RAVM002` a missing tool, library or Node, `RAVM010` a warning. `RAVM003` comes from the build alone: the `Compile` target ran without a full build before it.

## Rules to keep

- The same input gives the same bytes. Each encoder uses one thread; several images are encoded side by side.
- Every run decodes its own output and compares it with the source. Only buffers, buffer views, images, textures and the texture indices in the material slots listed in `textures.mjs` may differ. What an unknown extension seems to use keeps its bytes. Whole numbers above 2^53 are BigInt inside the tool, so no digit is lost. Large doubles are written with an exponent, so that they are not read as whole numbers.
- `budget.mjs` repeats limits from `src/Ravia.Three/Loaders/AssetWorker.cs` and `native/ravia_three/src/loaders`. Checked against the real reader on 2026-12-27. For 15 models, its estimate for reading was within 0.1 MiB of the smallest grant that the reader accepted, and so was the estimate for unpacking four KTX2 files with up to 1 MiB of metadata. Its estimate for what stays was within 0.02 MiB of what the loader reserved for 13 models. For the two with converted textures the loader reserved 4 and 5 MiB more, because the test had no device and made RGBA8. Textures assume a device that is ready and reads ASTC, BC7 or ETC2; without one they take four times as much. Check it again when those files change.
- After a change that alters the output, run `node test/fixtures.mjs` and the `OptimizedModelTests` in `tests/Ravia.Three.Tests`.
- The encoder's commit is the one that the native transcoder is pinned to (`native/ravia_three/third_party/basisu/MANIFEST.md`). Move both together.
