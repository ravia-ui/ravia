---
title: CLI Feature Add, Signed Mobile Packaging, Well-Known Routes & LAN QR Pairing
description: Install Ravia.* capabilities with ravia add, build signed iOS .ipa and Android .aab/.apk packages with zero argv secrets, export Universal Links & App Links manifests, run ravia plugin codegen, and pair physical devices over Wi-Fi QR.
---

Ravia CLI (`ravia`) streamlines day-to-day mobile and native plugin workflows from one command surface while enforcing strict zero-argv-secret hygiene and `0 B` steady-state GC invariants.

## 1. One-Command Feature Installation (`ravia add`)

Install any of Ravia's 14 packaged optional features (`camera`, `audio`, `webview`, `billing`, `push`, `video`, `maps`, `maplibre`, `richtext`, `a2ui`, `sqlite`, `rust`, `three`, `testing`) into single-project multi-TFM or `--split` workspaces:

```bash
ravia add camera --project MyApp/MyApp.csproj
ravia add --list --json
```

`ravia add camera`:

1. Injects `Ravia.Camera` plus TFM-conditioned `Ravia.Camera.Apple` (`ios` or desktop `''`) and `Ravia.Camera.Android` (`android`), preserving `$(RaviaVersion)` and emitting paired `'$(RaviaRepoRoot)' != ''` `<ProjectReference>` entries for local repo dogfooding.
2. Adds `<RaviaPermission Include="Camera" UsageDescription="..." />` (placed on `.iOS`/`.Android`/`.Desktop` heads in `--split` workspaces).
3. Wires real platform-conditional hardware adapters (`UseAndroidCamera()` / `UseAppleCamera()` / `OperatingSystem.IsMacOS()`) into `App.cs`.
4. Remains 100% idempotent when re-run; pass `--dry-run`, `--no-wire`, or `--json` for CI/IDE automation.

## 2. Signed Mobile Packaging (`ravia package ios` & `ravia package android`)

Release packages are NativeAOT by default: machine code only, without CoreCLR or `.dll` files. See [Phone apps](/fundamentals/native-aot/#phone-apps-android--iphone) for the opt-out and for apps created before this default.

Both mobile packagers reject raw password flags (`--keystore-pass`, `--key-pass`, `--password`, `--apple-password`) with exit code `2` so signing credentials never appear in `ps aux` or shell logs.

### Android `.aab` / `.apk`

```bash
export ANDROID_KEYSTORE_PASS="..."
export ANDROID_KEY_PASS="..."

ravia package android --project MyApp/MyApp.csproj \
  --format aab \
  --keystore certs/upload.keystore \
  --key-alias upload \
  --keystore-pass-env ANDROID_KEYSTORE_PASS \
  --key-pass-env ANDROID_KEY_PASS \
  --output dist/MyApp.aab --json
```

- Writes an atomic `0600` ephemeral `.props` file imported via `-p:CustomAfterMicrosoftCommonProps=<temp>` with MSBuild `%`/`$`/`@`/`;`/`?`/`*` escaping, then deletes it in `finally`.
- Publishes with an explicit `-o <tempPublishDir>` (immune to `<UseArtifactsOutput>true</UseArtifactsOutput>`) and verifies via `jarsigner -verify` (`.aab`) or `apksigner verify` (`.apk`).

### iOS `.ipa`

```bash
ravia package ios --project MyApp/MyApp.csproj \
  --codesign-identity "Apple Distribution: Acme Inc (ABCDE12345)" \
  --provisioning-profile "Acme AppStore" \
  --validate --notary-profile "AcmeNotary" \
  --output dist/MyApp.ipa --json
```

- Drives `Microsoft.iOS.Sdk` with `-p:BuildIpa=true`, `-p:IpaPackageDir=<temp>`, `-p:CodesignKey`, and `-p:CodesignProvision` (or `--unsigned`).
- Extracts `Payload/<App>.app` with Zip-Slip path confinement and verifies signatures with `codesign --verify --deep --strict`.
- Optional `--validate` runs `xcrun altool --validate-app` via Keychain `--notary-profile` or a `0700` temporary `API_PRIVATE_KEYS_DIR` staging `AuthKey_<ID>.p8`.

## 3. Universal Links & Android App Links (`ravia routes --well-known`)

Scan `@page` directives across your app and its `<ProjectReference>`s (including `--split` `*.Shared` projects) and emit deterministic `.well-known` manifests:

```bash
ravia routes --project MyApp/MyApp.csproj --well-known \
  --host app.example.com \
  --team-id ABCDE12345 \
  --keystore certs/upload.keystore --key-alias upload \
  --keystore-pass-env ANDROID_KEYSTORE_PASS \
  --output dist/.well-known --json
```

- Preserves the raw `<ApplicationId>` (e.g., `com.acme.my-app`) for `apple-app-site-association` while normalizing Android's `assetlinks.json` package name (`com.acme.my_app`) via `TryNormalizeAndroidPackageName`.
- Extracts keystore SHA-256 fingerprints strictly via `keytool -storepass:env` or `-storepass:file` (zero argv secrets).

## 4. Native Plugin Codegen (`ravia plugin codegen`)

Scaffold zero-`unsafe` Swift 6 + Kotlin federated plugins and keep generated bridges verified in CI:

```bash
dotnet new raviaplugin -n MyHaptics
cd MyHaptics
ravia plugin codegen --check     # SHA-256 on *.generated.*, existence-only on *Impl.swift / Default*Impl.kt
ravia plugin codegen --json      # Regenerate Swift 6, Kotlin, and ProGuard stubs
```

`ravia plugin codegen` compiles each plugin `.csproj` through Roslyn `NativeModuleDiscovery.DiscoverOutcomes` (surfacing `RAV070`–`RAV076` errors) and emits deterministic `*.generated.swift`, `*.generated.kt`, and `consumer-rules-<snake>.generated.pro` files without overwriting your custom `*Impl.swift` or `Default*Impl.kt` code.

## 5. Debug-Only LAN Wi-Fi QR Pairing & `ravia run --watch` Hotkeys

Debug consumer apps automatically unlock opt-in authenticated LAN binding via `RaviaDiagnosticsBootstrap.cs` (`#if DEBUG RaviaDiagnosticsAgent.EnableLanCapability()`), while Release builds strip `Ravia.Diagnostics` to `0 B` and refuse non-loopback binds.

```bash
ravia run -t ios --watch --lan
ravia run -t android --watch --lan --no-tunnel --lan-host 192.168.1.42
```

- Prints a high-contrast UTF-8 half-block QR code (Versions 1–6 EC-L, 2-module quiet zone) encoding `ravia-dev://<host>:<port>/?token=<256-bit-base64url>&v=1` (IPv4 and bracketed IPv6).
- Stages Android LAN tokens zero-argv via `adb shell run-as <pkg> sh -c "umask 077 && cat > files/.ravia-diagnostics-lan"` (deleted immediately after one-shot read).
- Redacts `RAVIA_DIAGNOSTICS_TOKEN` as `"<redacted>"` in `--dry-run --json`, omits the token from `DiagnosticsServerInfo`, and renders a pre-encoded `0 B` GC `LAN: <host>:<port>` badge inside the Mobile Dev Menu.
- Interactive hotkeys: `[r]` Hot Reload, `[R]` Rebuild, `[t]` Toggle Theme, `[i]` Toggle Inspector/Pick (preserving active overlay layers), `[o]` Overlay, `[s]` Stats, `[w]` Reprint QR, `[q]` Quit.
