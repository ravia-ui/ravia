---
title: "[RaviaNativeModule] Swift & Kotlin Codegen"
description: "Compile-time zero-GC Swift 6 @_cdecl and Android JNI RegisterNatives source generation via [RaviaNativeModule], [RaviaNativeMethod], and [RaviaNativeEvent]."
---

Ravia UI's **`[RaviaNativeModule]`** Roslyn source generator eliminates hand-written `unsafe` C-ABI, `@rpath` library resolution, `[UnmanagedCallersOnly]` trampolines, and Android JNI boilerplate for federated Swift and Kotlin plugins—while keeping **0 bytes of steady-state GC allocation** and **zero runtime reflection** under NativeAOT.

## Declaring a Native Module

Mark a top-level, non-generic `partial class` with `[RaviaNativeModule]` and declare `partial` methods with `[RaviaNativeMethod]` or `[RaviaNativeEvent]`:

```csharp
using Ravia;

namespace MyPlugin.Native;

[RaviaNativeModule(
    Name = "PluginIdent",
    AppleLibrary = "PluginIdentApple",
    AndroidClass = "dev/raviaui/plugin/PluginIdentFacade",
    AsyncPoolCapacity = 64,
    EventPoolCapacity = 64)]
public sealed partial class NativePluginIdentModule
{
    [RaviaNativeMethod]
    public partial int PingSync(int seed);

    [RaviaNativeMethod(EntryPoint = "getpid", JniMethod = "getPid")]
    public partial int GetProcessId();

    [RaviaNativeMethod]
    public partial string FormatGreeting(string name);

    [RaviaNativeMethod]
    public partial int Checksum(ReadOnlySpan<byte> payload);

    [RaviaNativeMethod]
    public partial ValueTask<int> PingAsync(int seed, CancellationToken cancellationToken = default);

    [RaviaNativeEvent]
    public partial EventSubscription SubscribeTicks(Action<int, double> onTick);

    [RaviaNativeEvent]
    public partial EventSubscription SubscribeTicks<TState>(TState state, Action<TState, int, double> onTick);
}
```

Ensure `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>` is enabled in the project containing `[RaviaNativeModule]` (omitting it emits **`RAV071`** with safe non-unsafe fallback stubs).

## Supported Type Matrix (v1)

All types lower 1:1 across Apple Swift `@_cdecl` and Android JVM JNI with zero runtime marshaling:

| C# Type | Apple C-ABI / Swift 6 | Android JNI / Kotlin | Steady-State GC |
|---|---|---|---|
| `void` | `void` / `Void` | `V` / `Unit` | `0 B` |
| `bool` | `byte` / `UInt8` → `Bool` | `Z` / `Boolean` | `0 B` |
| `byte`, `sbyte`, `short`, `ushort`, `int`, `uint`, `long`, `ulong`, `float`, `double` | Matching fixed-width C / Swift primitives | `B`, `S`, `I`, `J`, `F`, `D` (`Byte`, `Short`, `Int`, `Long`, `Float`, `Double`) | `0 B` |
| `nint`, `nuint` *(Apple-only)* | `Int`, `UInt` | Rejected (`RAV072` on Android-targeted modules; use `long`) | `0 B` |
| Primitive-backed `enum` | Underlying integer primitive | Underlying integer JNI primitive | `0 B` |
| `ReadOnlySpan<byte>` *(parameter)* | `(UnsafePointer<UInt8>?, Int32)` → `Data` | Raw JNI `NewByteArray` + `SetByteArrayRegion` → `ByteArray` | `0 B` managed |
| `string` / `string?` *(parameter)* | `stackalloc byte[256]` (≤ 256 B) / `ArrayPool` → `String` | `JNIEnv.NewString` + `DeleteLocalRef` → `String` | `0 B` (Apple ≤ 256 B) |
| `string` / `string?` *(sync return)* | Single-call stack `@convention(c)` writer callback (native executes **once**) | `JNIEnv.GetString(..., TransferLocalRef)` | Returned `string` only |
| `ValueTask` / `ValueTask<T>` | Pooled `RaviaNativeAsyncPool<T>` + `[UnmanagedCallersOnly]` (`(token, value..., errCode, errPtr, errLen)`) | Pooled `RaviaNativeAsyncPool<T>` + raw JNI `RegisterNatives` (`@JvmStatic external fun __raviaOn*`) | `0 B` pooled |
| `EventSubscription` | Module-nested `readonly struct` + non-generic `EventSlotBase` / pooled `EventSlot<TState>` | Module-nested `readonly struct` + raw JNI `RegisterNatives` | `0 B` with `<TState>` |

> Complex `[StructLayout(Sequential)]` structs and managed object graphs are intentionally rejected with **`RAV072`** in v1—pass scalar parameters, `ReadOnlySpan<byte>`, or use **`Ravia.Rust`** for structured domain FFI.

## Apple `@rpath` Resolution & Coexistence with `Ravia.Rust`

For Apple targets, `RaviaNativeModuleGenerator` emits a single shared per-assembly `__RaviaNativeModuleResolver` that probes libraries in deterministic order:

1. `@rpath/<Lib>.framework/<Lib>`
2. `<AppContext.BaseDirectory>/<Lib>.framework/<Lib>`
3. `<AppContext.BaseDirectory>/lib<Lib>.dylib`
4. `lib<Lib>.dylib`

If your assembly also registers a `NativeLibrary.SetDllImportResolver` (for example via `Ravia.Rust`), set **`SkipDllImportResolver = true`** on `[RaviaNativeModule]` to suppress automatic registration and forward from your fallback resolver to `__RaviaNativeModuleResolver.Resolve`.

## Android JNI & R8 Keep Rules

On Android (`Target = NativeModuleTarget.Android`, `<RaviaNativeModuleTarget>Android</RaviaNativeModuleTarget>`, or when `Android.Runtime.JNIEnv` is referenced), the generator emits:

- Pinned `JNIEnv.NewGlobalRef` `jclass` and cached `jmethodID` static fields.
- Zero-allocation `stackalloc JValue[N]` argument marshaling and `TransferLocalRef` / `DeleteLocalRef` ownership hygiene.
- Raw JNI `JniEnvironment.Types.RegisterNatives` binding Kotlin `@JvmStatic external fun __raviaOn<Method>` directly to `[UnmanagedCallersOnly]` C# trampolines (`0 B` steady-state callback GC).
- Automatic `Java.Lang.Throwable` → `RaviaNativeModuleException` (`ExternalException`) translation so cross-assembly callers can `catch (ExternalException ex)` and read `ex.ErrorCode`.

Include the emitted R8/ProGuard keep rule in your Android library's `consumer-rules.pro`:

```proguard
-keep class dev.raviaui.plugin.PluginIdentFacade {
    public static *;
    native <methods>;
}
```

## Diagnostics (`RAV070`–`RAV076`)

See the [Compiler Diagnostics Reference](/reference/compiler-diagnostics/) for complete details on `RAV070` through `RAV076`.
