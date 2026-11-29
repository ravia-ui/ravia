---
title: "Tutorial: Bounded image gallery & IME search"
description: "Build a 1,000-row avatar gallery with a 640x200 standalone hero banner, 2-tier GPU texture cache, aggressive trim, and macOS NSTextInputClient IME search."
---

This tutorial walks through `samples/Ravia.Samples.M2a2`, which demonstrates Ravia UI's **2-tier bounded GPU image cache**, `ImageSource.FromBytes` cache keys, opt-in HTTP(S) image fetching, manual GPU cache trimming, and native macOS `NSTextInputClient` IME input.

Run the complete sample anytime:

```bash
dotnet run --project samples/Ravia.Samples.M2a2
```

Try these interactions once the window opens:
- Type accented characters using macOS dead keys (**Option+E**, then **E** → `é`) or **press-and-hold** on a vowel key.
- Switch to a CJK input source (Pinyin / Hiragana) to verify underlined preedit composition, candidate-popup anchoring at the caret, and commit-only `OnInput` filtering.
- Scroll smoothly through 1,000 rows sharing 24 `64×64` shelf-atlas avatars (`0 B` GC).
- Click **Trim Image Cache** to drop GPU textures to `0 B` and watch visible images seamlessly re-stage.

## 1. Opt-In HTTP(S) Image Fetching (`Program.cs`)

Remote HTTP(S) fetching is **opt-in** via `WindowOptions.ImageFetcherFactory` so local-only NativeAOT apps never link `System.Net.Http` or TLS overhead:

[!code-csharp[Program.cs](../../../../../samples/Ravia.Samples.M2a2/Program.cs)]

## 2. Creating Deduplicated `ImageSource` Instances (`App.razor.cs`)

For pre-loaded or bundled bytes, wrap them with [`ImageSource.FromBytes`](/api/ravia/imagesource/#frombytes-string-readonlymemory-byte) using any unique, stable `cacheKey` string (such as `"ravia://m2a2/logo"`):

[!code-csharp[App.razor.cs](../../../../../samples/Ravia.Samples.M2a2/App.razor.cs)]

:::note
`"ravia://m2a2/logo"` is not a network protocol—it is simply a caller-chosen string key stored in `ImageSource.Location` so `ImageCacheManager` can look up the decoded GPU texture in `O(1)` with **0 B GC** every frame without re-hashing the PNG bytes.
:::

## 3. Declarative View (`App.razor`)

Notice how the `640×200` hero uses Tier 2 (standalone texture, `object-cover` with rounded border over photo), while the logo and all 1,000 virtualized `64×64` avatars pack into Tier 1 (shared `2048×2048` shelf atlas—**1 draw call** for the entire feed):

[!code-razor[App.razor](../../../../../samples/Ravia.Samples.M2a2/App.razor)]

## Next Steps

- [Image & GPU Texture Cache](/components/controls/image/) — Deep dive into `ImageSource`, `Fit`, GPU tiers, and `TrimImageCache`.
- [TextInput & macOS IME](/components/controls/text-input/) — How `NSTextInputClient`, preedit underlines, and controlled `Value` sync work.
- [Smoke-check telemetry gates](/reference/smoke-check/) — Understand `SmokeCheckOptions` for image-populated apps.
