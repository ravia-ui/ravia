# Android host compatibility checks

Run from the repository root with the Android workload, SDK, NDK, JDK 21 + Gradle 8.13 (for AAR-bearing adapters when AARs are not already built), and arm64 Rust target used by the mobile gate. These checks use separate temporary build directories. Run them one at a time.

The validation plan uses two version-matched baseline feeds with isolated package caches:

- **Feed A (pre-Android-split host):** `artifacts/nuget-previous` (built from `9c72b478`), compared against the default candidate feed (`artifacts/nuget`).
- **Feed B (pre-DX3 optional plugins):** `artifacts/nuget-pre-dx3` (built with `--include-camera --include-audio --include-webview --include-billing --include-push`), compared against the candidate optional feed.

Run the default probes with `make check-android-consumers PREVIOUS_FEED=artifacts/nuget-previous` (optionally adding `PRE_DX3_FEED=<path>` and `PRE_DX3_MANIFEST=<sha256-manifest>`). To run each probe separately, use the commands below.

```sh
python3 -B tools/validation/cleanup.py gate -- python3 -B tests/AndroidHostConsumers/verify.py source-and-pack

python3 -B tools/validation/cleanup.py gate -- python3 -B tests/AndroidHostConsumers/verify.py legacy \
  --previous-feed artifacts/nuget-previous --feed artifacts/nuget

python3 -B tools/validation/cleanup.py gate -- python3 -B tests/AndroidHostConsumers/verify.py adapters-legacy \
  --pre-dx3-feed artifacts/nuget-pre-dx3 --feed artifacts/nuget --manifest artifacts/dx3/w1/nuget-pre-dx3.sha256
```

**Lean** publishes eight individually restored arm64 NativeAOT source activities:

1. `Lean`: `Ravia.Host.Android.Core` alone (excludes `Ravia.Host.Android`, `Ravia.Video`, `Ravia.Video.Android`, and all optional adapters).
2. `ExplicitPlayback`: `Ravia.Host.Android.Core` + `Ravia.Video.Android` (excludes `Ravia.Host.Android` compatibility host).
3. `LegacySource`: `Ravia.Host.Android` compatibility host (verifies compatibility source builds remain intact).
4. `Adapters/{Audio,Billing,Camera,PushNotifications,WebView}`: five individually restored `Core + one adapter` lean source probes. Each verifies the evaluated MSBuild `ProjectReference` closure, restore graph, assets, resolved compile references, compile inputs, signed NativeAOT APK and AAB, single `libravia_native.so`, expected adapter DEX payload, absence of sibling adapters, and complete exclusion of `Ravia.Host.Android`, `Ravia.Video`, and `Ravia.Video.Android`.

Pass `--only core|playback|legacy-source|audio|billing|camera|push|webview` to `lean` to run a single probe.

**Pack** directly packs all five optional Android adapters (`Audio`, `Billing`, `Camera`, `PushNotifications`, `WebView`) and `Ravia.Host.Android` without `tools/pack-nuget.sh`'s entry-project property. It verifies every `.nupkg` and `.snupkg` `.nuspec` depends on `Ravia.Host.Android` at the repository version, never leaks `Ravia.Host.Android.Core` or Video, preserves AARs and `buildTransitive` targets without duplicates, and leaves source build outputs untouched. It also evaluates `Ravia.Video.Android` and all five optional adapters under `RaviaNativeFlavor=three` to confirm only `Ravia.Host.Android.Core` inherits the Three engine flavor.

**Legacy (Feed A)** compares `Ravia.App` and `Ravia.Host.Android` against `artifacts/nuget-previous` using isolated per-feed package caches, runs strict .NET SDK API compatibility (`ValidateAssembliesTask`), runs a precompiled consumer built against Feed A after dropping in candidate assemblies, and publishes a CNG-generated NativeAOT activity.

**Adapters-Legacy (Feed B)** compares all five optional Android adapters against `artifacts/nuget-pre-dx3` using isolated per-feed package caches. For each adapter it verifies exact `.nupkg`/`.snupkg` dependency and asset parity, identical resolved packages, target frameworks, and `buildTransitive` properties/AARs/Maven items, strict .NET SDK API compatibility (`ValidateAssembliesTask`), drop-in execution of a precompiled Feed B consumer with candidate assemblies swapped in without rebuilding, and a clean-feed CNG-generated NativeAOT APK and AAB publish.

Publishing does not exercise live Android hardware or third-party cloud credentials. Physical device lifecycle/permissions, Play Billing credentials, Firebase/FCM credentials, DRM playback, Windows, and Linux remain unverified by these checks.
