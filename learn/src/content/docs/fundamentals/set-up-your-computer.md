---
title: "Set up your computer"
description: "Prepare a computer for Ravia development with ravia setup: .NET workloads, Android SDK and JDK, and NativeAOT packages for Android, iPhone, desktop and web."
---

Install the .NET 11 SDK from [dot.net/download](https://dot.net/download), then let `ravia setup` find and install the rest:

```bash
dotnet tool install -g Ravia.Cli --version 0.1.0-alpha.6
ravia setup --target android
```

It shows what is missing and asks before it installs anything:

```console
Checking this computer...

Ready     .NET SDK 11.0.100
Ready     .NET workloads
Missing   1. Android SDK and JDK
             Microsoft's installer. SDK folder: /Users/me/Library/Android/sdk, JDK folder: /Users/me/Library/Android/microsoft-21.jdk
Missing   2. NativeAOT packages for android
             From NuGet, about 64 MB

Install these 2? [y/N]
```

**On a Mac or on Linux**, the first run usually shows a `sudo dotnet workload install …` command instead. Run it yourself, then run `ravia setup` again.

**Before it installs the Android SDK**, setup asks separately whether you accept Google's licence.

Run setup again at any time. When nothing is missing, it changes nothing.

## Options

| Option | Meaning |
|---|---|
| `--target android\|ios\|desktop\|web` | What you want to build for. Repeat it for several platforms. Without it, setup asks; in CI it is required. |
| `--dry-run` | Shows the list and the exact commands, and installs nothing. |
| `--yes` | Does not ask, for example in CI. It does not accept the Android licence. |
| `--accept-android-licenses` | Accepts [Google's Android SDK licence](https://developer.android.com/studio/terms). |

The exit code is 0 when everything is ready, 1 when something is still missing (also with `--dry-run`, or after you answer no), and 2 for wrong options.

## What setup leaves to you

Setup never uses `sudo`, never changes your shell profile and never installs Xcode. It prints the command or the steps instead:

- **.NET workloads on macOS and Linux:** the .NET folder usually belongs to the administrator. Run the printed `sudo dotnet workload install …`, then run `ravia setup` again.
- **iPhone:** you need a Mac with the Xcode version that the .NET workload was built for, and an iOS Simulator runtime.
- **Android on Linux:** if setup installed the JDK, add the `export JAVA_HOME=…` line that it prints to your shell profile.
- **Desktop:** Release builds need Apple's command line tools: `xcode-select --install`.

An existing JDK is never changed. If yours is too old or too new for Android, setup puts a second one into its own folder.

## What each platform needs

Use this table to install things yourself.

| Platform | You need | By hand |
|---|---|---|
| All | .NET 11 SDK | [dot.net/download](https://dot.net/download) |
| Android | Mobile workload | `dotnet workload install maui-mobile` (on Linux `maui-android`) |
| | Android SDK: `platform-tools`, `build-tools`, and the platform of the workload (`android-37.0` for .NET 11.0.100) | Android Studio's SDK Manager |
| | JDK 21 to 25. The one inside Android Studio does not count | Any vendor; set `JAVA_HOME` |
| iPhone (Mac only) | The Xcode version of the workload (27.2 for .NET 11.0.100) | [Apple's downloads](https://developer.apple.com/download/all/), then `sudo xcode-select -s /Applications/Xcode.app/Contents/Developer` |
| | iOS Simulator runtime | `xcodebuild -downloadPlatform iOS` |
| | Mobile workload | `dotnet workload install maui-mobile` |
| Desktop (Mac with Apple silicon only) | Apple's command line tools | `xcode-select --install` |
| Web | WebAssembly workload | `dotnet workload install wasm-tools` |

You do not need the Android NDK or Rust: they are only for building Rust code. You do not need an Android emulator either, because a phone works too.

The NativeAOT packages need no installation. NuGet downloads them with your first Release build; setup only does it earlier. Your app's own packages are not included, so the first build still needs the internet.

## Windows and Linux

You can build Android and web apps there. Desktop apps for Windows and Linux are planned. The default template also contains a desktop and an iPhone app, so choose the platform when you build:

```bash
dotnet build MyApp/MyApp.csproj -p:RaviaTargets=android
```

We test setup on macOS only. If it fails on your system, please report it and use the table above.

## If something does not work

`ravia doctor --target android` checks the workload, Android SDK and JDK without installing anything, and prints a fix for each problem. See [ravia doctor](/guides/doctor-and-macos-packaging/).

## Next steps

- [Create an app from a template](/fundamentals/templates-preview-cli/). If you prepared only `desktop`, add `--desktop-only` to `dotnet new ravia`: the default template also needs the mobile workloads.
- [NativeAOT for phone apps](/fundamentals/native-aot/#phone-apps-android--iphone)
