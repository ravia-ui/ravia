---
title: Zero-Platforms CNG & MSBuild Config Plugins
description: Build single-project Desktop, iOS, Android, and Browser WASM apps from one App.cs with Continuous Native Generation (CNG), per-file eject overrides, declarative <RaviaPermission> & <RaviaDeepLink> config plugins, and compile-time RAV060 validation.
---

Ravia UI ships **Continuous Native Generation (CNG)** and **MSBuild Config Plugins** directly inside `Ravia.App`. New single-project apps created with `dotnet new ravia` require **zero `Platforms/` directory**: every platform entrypoint and OS manifest is deterministically synthesized into `$(IntermediateOutputPath)ravia-cng/` at build time with **0 B** added to your runtime binary or NativeAOT footprint.

## 1. Single Cross-Platform `App.cs`

Create a single `App.cs` in your project root exposing `public static void Configure(RaviaAppBuilder builder)` using only `using Ravia;` (no desktop-only `using Ravia.Host;` needed):

[!code-csharp[App.cs](../../../../snippets/Ravia.Learn.Snippets/LaneEW4aSnippets.cs#ZeroPlatformsAppEntry)]

Your `.csproj` declares your target frameworks, application metadata, optional permissions, and deep links—with zero platform boilerplate:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>net11.0;net11.0-ios;net11.0-android</TargetFrameworks>
    <OutputType>Exe</OutputType>
    <AssemblyName>MyNotes</AssemblyName>
    <RootNamespace>MyNotes</RootNamespace>
    <ApplicationTitle>My Notes</ApplicationTitle>
    <ApplicationId>com.acme.mynotes</ApplicationId>
    <ApplicationDisplayVersion>1.0.0</ApplicationDisplayVersion>
    <ApplicationVersion>1</ApplicationVersion>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Ravia.App" Version="0.1.0-alpha.3" />
    <PackageReference Include="Ravia.Camera" Version="0.1.0-alpha.3" />
  </ItemGroup>

  <ItemGroup>
    <RaviaAsset Include="Assets/app-icon.svg" />
    <RaviaIcon Include="Assets/app-icon.svg" Background="#0A0D12" />
    <RaviaSplashScreen Include="Assets/app-icon.svg" Background="#0A0D12" />

    <RaviaPermission Include="Camera" UsageDescription="Scan QR codes and attach receipts." />
    <RaviaPermission Include="Notifications" />

    <RaviaDeepLink Include="mynotes" Host="open" PathPrefix="/notes" />
    <RaviaDeepLink Include="web-notes" Scheme="https" Host="notes.acme.com" PathPrefix="/notes" AutoVerify="true" />
  </ItemGroup>
</Project>
```

You can point CNG at a different bootstrapper type via `<RaviaAppEntryType>MyNotes.CustomAppBootstrapper</RaviaAppEntryType>`:

[!code-csharp[CustomAppBootstrapper.cs](../../../../snippets/Ravia.Learn.Snippets/LaneEW4aSnippets.cs#CustomAppEntryWithDi)]

## 2. Synthesized Platform Outputs & Per-File Eject

CNG writes deterministic UTF-8 (no BOM) files under `$(IntermediateOutputPath)ravia-cng/` using byte-identical write-if-changed semantics so incremental builds stay a true no-op:

| Target | Generated Files | Per-File Eject Path (or Property) |
|---|---|---|
| Desktop (`net11.0`) | `Program.g.cs` | `Platforms/Desktop/Program.cs` or `Program.cs` (`RaviaGenerateDesktopEntrypoint=false`) |
| iOS (`net11.0-ios`) | `Main.g.cs`, `AppDelegate.g.cs`, `Info.plist` (or split partial plists), `Ravia.Config.Entitlements.plist` | `Platforms/iOS/{Main.cs,AppDelegate.cs,Info.plist}` (`RaviaGenerateIosMain`, `RaviaGenerateIosAppDelegate`, `RaviaGenerateInfoPlist`) |
| Android (`net11.0-android`) | `MainActivity.g.cs`, `AndroidManifest.xml` (or `Ravia.Config.Overlay.xml`) | `Platforms/Android/{MainActivity.cs,AndroidManifest.xml}` (`RaviaGenerateAndroidMainActivity`, `RaviaGenerateAndroidManifest`) |
| Browser WASM (`browser-wasm`) | `Program.g.cs` (when `Ravia.Web` is referenced) | `Platforms/Web/Program.cs` or `Program.cs` (`RaviaGenerateWebEntrypoint=false`) |

Dropping a custom file into `Platforms/<Platform>/<File>` immediately disables CNG for that specific file, automatically prunes the stale `.g.cs` stub from `obj/`, and keeps CNG active for all remaining files and platforms:

- **Ejected `Info.plist`**: CNG keeps your scalar keys untouched via `Ravia.Config.Partial.plist` (`Overwrite="false"`) and safely unions `UIBackgroundModes` and `CFBundleURLTypes` entries via `Ravia.Config.Partial.Arrays.plist` (`Overwrite="true"`).
- **Ejected `AndroidManifest.xml`**: CNG emits `Ravia.Config.Overlay.xml` wired into `AndroidManifestOverlay` so `<uses-permission>` entries merge cleanly without editing your tracked manifest.
- **Zero-asset iOS launch**: When `LaunchScreen.storyboard` has not been generated yet, synthesized `Info.plist` emits `<key>UILaunchScreen</key><dict />` so iOS boots at full native resolution and passes App Store Connect validation. Run `ravia assets generate` whenever you are ready to materialize custom icons and launch screens under `Platforms/`.

## 3. Standard `<RaviaPermission>` Catalog

| Permission | Apple `Info.plist` Key(s) / Background Mode | Apple TCC (`RAV060`) | Android `<uses-permission>` |
|---|---|---:|---|
| `Camera` | `NSCameraUsageDescription` | Required | `CAMERA` |
| `Microphone` | `NSMicrophoneUsageDescription` | Required | `RECORD_AUDIO` |
| `PhotoLibrary` | `NSPhotoLibraryUsageDescription` | Required | `READ_MEDIA_IMAGES`, `READ_MEDIA_VIDEO`, `READ_EXTERNAL_STORAGE` (`maxSdkVersion=32`) |
| `PhotoLibraryAdd` | `NSPhotoLibraryAddUsageDescription` | Required | `WRITE_EXTERNAL_STORAGE` (`maxSdkVersion=28`) |
| `LocationWhenInUse` | `NSLocationWhenInUseUsageDescription` | Required | `ACCESS_COARSE_LOCATION`, `ACCESS_FINE_LOCATION` |
| `LocationAlways` | `NSLocationAlwaysAndWhenInUseUsageDescription`, `NSLocationWhenInUseUsageDescription` | Required | `ACCESS_COARSE_LOCATION`, `ACCESS_FINE_LOCATION`, `ACCESS_BACKGROUND_LOCATION` |
| `FaceId` (alias `Biometrics`) | `NSFaceIDUsageDescription` | Required | `USE_BIOMETRIC` |
| `Contacts` | `NSContactsUsageDescription` | Required | `READ_CONTACTS` |
| `Calendars` | `NSCalendarsUsageDescription` | Required | `READ_CALENDAR`, `WRITE_CALENDAR` |
| `Bluetooth` | `NSBluetoothAlwaysUsageDescription` | Required | `BLUETOOTH_SCAN`, `BLUETOOTH_CONNECT`, `BLUETOOTH` (`maxSdkVersion=30`) |
| `Motion` | `NSMotionUsageDescription` | Required | `ACTIVITY_RECOGNITION` |
| `SpeechRecognition` | `NSSpeechRecognitionUsageDescription` | Required | `RECORD_AUDIO` |
| `LocalNetwork` | `NSLocalNetworkUsageDescription` | Required | `ACCESS_WIFI_STATE`, `CHANGE_WIFI_MULTICAST_STATE` |
| `Tracking` | `NSUserTrackingUsageDescription` | Required | — |
| `Notifications` | — | No | `POST_NOTIFICATIONS` |
| `Internet` / `NetworkState` / `Vibrate` / `WakeLock` | — | No | `INTERNET`, `ACCESS_NETWORK_STATE`, `VIBRATE`, `WAKE_LOCK` |
| `BackgroundAudio` | `UIBackgroundModes`: `audio` | No | `FOREGROUND_SERVICE`, `FOREGROUND_SERVICE_MEDIA_PLAYBACK` |
| `BackgroundLocation` | `UIBackgroundModes`: `location` | No | `FOREGROUND_SERVICE`, `FOREGROUND_SERVICE_LOCATION` |
| `BackgroundFetch` / `BackgroundProcessing` / `BackgroundRemoteNotifications` | `UIBackgroundModes`: `fetch` / `processing` / `remote-notification` | No | — |

Custom third-party permissions are supported directly via `IosPlistKey`, `AndroidPermission`, `AndroidMaxSdkVersion`, and `IosBackgroundMode` metadata on `<RaviaPermission>`.

## 4. First-Party Plugin Feature Gates & Third-Party Authoring

First-party plugins contribute `<RaviaRequiredPermission>` items automatically across both NuGet `<PackageReference>` (`buildTransitive/*.props`) and local/transitive `<ProjectReference>` (`_RaviaGetExportedRequiredPermissions`):

- **`Ravia.Camera`**: requires `Camera` (Apple builds fail fast with `RAV060` until `UsageDescription` is provided).
- **`Ravia.Audio`**: playback-only by default (zero TCC prompts); opt into `Microphone` via `<RaviaAudioCapture>true</RaviaAudioCapture>` and `BackgroundAudio` via `<RaviaAudioBackground>true</RaviaAudioBackground>`.
- **`Ravia.PushNotifications`**: contributes `Notifications`; opt into `BackgroundRemoteNotifications` via `<RaviaPushBackground>true</RaviaPushBackground>`.
- **`Ravia.Bridge.MauiEssentials`**: contributes non-TCC `NetworkState` & `Vibrate`; opt into `LocationWhenInUse` via `<RaviaUseGeolocation>true</RaviaUseGeolocation>` and `FaceId` via `<RaviaUseBiometrics>true</RaviaUseBiometrics>`.

Third-party plugin authors can participate identically by packing `buildTransitive/MyPlugin.props` (with `<RaviaRequiredPermission Include="..." Source="MyPlugin" />`), importing it in their `.csproj`, and exposing the recursive `_RaviaGetExportedRequiredPermissions` target.

## 5. Deep Links, Universal Links & Diagnostics Reference

- Custom schemes (`<RaviaDeepLink Include="mynotes" Host="open" PathPrefix="/notes" />`) emit Apple `CFBundleURLTypes`, Android `[IntentFilter]`, lazy desktop `HostDeepLinkService` wiring (`0 B` ILC overhead when unused), and `ravia package macos` `CFBundleURLTypes`.
- Universal Links / App Links (`Scheme="https" Host="notes.acme.com" AutoVerify="true"`) emit Android `AutoVerify = true` intent filters and `Ravia.Config.Entitlements.plist` (`com.apple.developer.associated-domains`).

| Diagnostic | Severity | Meaning & Fix |
|---|---|---|
| `RAV060` | Error | An Apple build (`ios`, `macos`, `maccatalyst`, or macOS desktop with empty/`osx*` RID) requires a TCC `NS*UsageDescription` key that is missing from `<RaviaPermission>` and the root `<plist><dict>` of `Info.plist`. Add `<RaviaPermission Include="..." UsageDescription="..." />`. |
| `RAV062` | Error | Invalid permission name (without custom metadata), malformed Apple plist key / Android permission, invalid `<RaviaDeepLink>` scheme/host/path, invalid `RaviaAppEntryType`, or Java reserved keyword in Android `ApplicationId`. |
| `RAV063` | Warning | Android `MainActivity.cs` is ejected while `<RaviaDeepLink>` items exist and `RaviaDeepLinkActivityName` is unset. Add `[IntentFilter]` attributes to `MainActivity.cs` or set `<RaviaDeepLinkActivityName>`. |
| `RAV064` | Warning | iOS Universal Link `com.apple.developer.associated-domains` `CustomEntitlements` injection was skipped on an unprovisioned iOS Device build (no `CodesignProvision`/`CodesignKey`). Configure signing or set `<RaviaGenerateAssociatedDomainsEntitlement>true</RaviaGenerateAssociatedDomainsEntitlement>`. |
