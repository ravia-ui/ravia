---
title: Crash Reporting & NativeAOT Sentry Symbolication
description: Wire opt-in crash hooks (IRaviaCrashReporter) with zero core SDK dependencies, preserve Ravia.Diagnostics coexistence, and upload NativeAOT dSYM, Android .so, and R8 mapping symbols to Sentry.
---

Ravia UI keeps core packages (`Ravia.Bridge`, `Ravia`, `Ravia.Host`) strictly free of third-party crash SDKs (`0 B` trimmed when unused). Applications opt in via `IRaviaCrashReporter` and `builder.UseCrashReporter(...)`, bringing their own official `Sentry` NuGet package in the app head.

---

## 1. Opt-In Crash Hook Pipeline

When `UseCrashReporter(reporter, options)` is configured, `RaviaCrashHookInstaller` wires:

1. **`AppDomain.CurrentDomain.UnhandledException`** — captures terminating/non-terminating unhandled crashes and calls `reporter.Flush(options.EffectiveUnhandledFlushTimeout)` (default `2s`) when `IsTerminating == true`.
2. **`TaskScheduler.UnobservedTaskException`** — captures unobserved background task faults.
3. **`RaviaUiSynchronizationContext.SetCrashErrorSink`** — captures UI-thread `async void` / posted continuation faults **without clobbering `RaviaDiagnosticsSession.RecordRuntimeError`**. A thread-safe 4-slot `WeakReference<Exception>` deduplication ring suppresses duplicate reporting when `SynchronizationContext.Post` rethrows into `AppDomain.UnhandledException` while still flushing on termination.
4. **`ComponentHost.SetCrashErrorSink`** — captures `<ErrorBoundary>` catches (`Handled = true`) and unhandled `RaviaComponent.RunAsync` faults (`Handled = false`) alongside `Ravia.Diagnostics`.
5. **Zero-GC Lifecycle & Memory Breadcrumbs** — `FrameLoopController` forwards `AppLifecycleState` and `MemoryPressureLevel` transitions via `in CrashBreadcrumb` (`readonly record struct`) with static pre-allocated strings (`0 B` GC on all normal frames).

All reporter calls are isolated inside a `[ThreadStatic]` re-entrancy guard and `try/catch` so a misbehaving or network-blocked crash reporter can never crash the host.

[!code-csharp[LaneDW3cSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneDW3cSnippets.cs#RestorationAppBootstrap)]

---

## 2. Implementing an App-Side `Sentry` Adapter

Install the official `Sentry` NuGet package in your executable app project only, then adapt `IRaviaCrashReporter`:

[!code-csharp[LaneDW3cSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneDW3cSnippets.cs#SentryCrashReporterAdapter)]

---

## 3. NativeAOT Symbolication (`sentry-cli`)

Because Ravia UI compiles C# and Rust (`ravia_native`) ahead-of-time to native machine code under `PublishAot=true`, stack traces contain native instruction addresses that require debug symbols uploaded during CI builds.

### macOS & iOS (`.dSYM` Bundles)

Enable native debug symbols in Release builds (stripped from the shipped binary while emitted into `.dSYM`). New apps already use NativeAOT; for an older one, see [Add it to an existing app](/fundamentals/native-aot/#add-it-to-an-existing-app):

```xml
<PropertyGroup Condition="'$(Configuration)' == 'Release'">
  <StripSymbols>true</StripSymbols>
  <NativeDebugSymbols>true</NativeDebugSymbols>
</PropertyGroup>
```

Upload the generated `.dSYM` bundles (both the NativeAOT app executable and `libravia_native` if shipped dynamically):

```bash
sentry-cli debug-files upload \
  --org "$SENTRY_ORG" \
  --project "$SENTRY_PROJECT" \
  --include-sources \
  ./bin/Release/net11.0-ios/ios-arm64/publish/*.dSYM
```

### Android Native `.so` + ProGuard/R8 `mapping.txt`

For Android Release builds (`net11.0-android`), upload both the debug symbols of the app library (`lib<App>.dbg.so`, written next to the stripped `lib<App>.so`) and the R8/ProGuard `mapping.txt`:

```bash
# 1. NativeAOT debug symbols (lib<App>.dbg.so)
sentry-cli debug-files upload \
  --org "$SENTRY_ORG" \
  --project "$SENTRY_PROJECT" \
  ./bin/Release/net11.0-android/android-arm64/native/

# 2. Java/Kotlin interop R8 mapping.txt (if AndroidLinkTool=r8 is enabled)
sentry-cli proguard upload \
  --org "$SENTRY_ORG" \
  --project "$SENTRY_PROJECT" \
  ./obj/Release/net11.0-android/proguard/mapping.txt
```

Frames in your own `.cs` and `.ravia` files show the file and line. Frames inside Ravia's packages and the prebuilt Rust engine show function names only.

### Verifying Crash Hooks in CI

Use `InMemoryCrashReporter` (from `Ravia.Bridge`) inside headless unit tests to assert that `<ErrorBoundary>`, `RunAsync`, `SynchronizationContext.Post`, and lifecycle breadcrumbs reach your reporter without requiring network access or live Sentry credentials.
