using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Ravia.Compiler.NativeModules;
using Ravia.Navigation;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class LaneBW5NativeModuleGeneratorTests
{
    private static readonly CSharpParseOptions ParseOpts =
        CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    private const string MinimalAndroidJniStubs = """
        using System;

        namespace Java.Lang
        {
            public class Throwable : Exception
            {
                public Throwable(string? message = null) : base(message) { }
            }
        }

        namespace Android.Runtime
        {
            public enum JniHandleOwnership
            {
                DoNotTransfer = 0,
                TransferLocalRef = 1,
            }

            public static unsafe class JNIEnv
            {
                public static string? GetString(nint handle, JniHandleOwnership transfer) => string.Empty;
            }
        }

        namespace Java.Interop
        {
            public readonly struct JniObjectReference
            {
                public nint Handle { get; }
                public bool IsValid => Handle != 0;
                public JniObjectReference(nint handle) => Handle = handle;
                public JniObjectReference NewGlobalRef() => new(Handle);
                public static void Dispose(ref JniObjectReference reference) => reference = default;
            }

            public sealed class JniMethodInfo
            {
                public nint ID { get; }
                public JniMethodInfo(nint id) => ID = id;
            }

            public readonly struct JniArgumentValue
            {
                public JniArgumentValue(bool v) { }
                public JniArgumentValue(sbyte v) { }
                public JniArgumentValue(short v) { }
                public JniArgumentValue(int v) { }
                public JniArgumentValue(long v) { }
                public JniArgumentValue(float v) { }
                public JniArgumentValue(double v) { }
                public JniArgumentValue(JniObjectReference v) { }
            }

            public readonly unsafe struct JniNativeMethod
            {
                public readonly byte* Name;
                public readonly byte* Signature;
                public readonly nint FnPtr;
                public JniNativeMethod(byte* name, byte* signature, nint fnPtr)
                {
                    Name = name;
                    Signature = signature;
                    FnPtr = fnPtr;
                }
            }

            public readonly struct JniTransition : IDisposable
            {
                public JniTransition(nint environmentPointer) { _ = environmentPointer; }
                public void Dispose() { }
            }

            public static class JniEnvironment
            {
                public static class Types
                {
                    public static JniObjectReference FindClass(string name) => new(1);
                    public static void RegisterNatives(JniObjectReference clazz, ReadOnlySpan<JniNativeMethod> methods) { }
                }

                public static class Strings
                {
                    public static JniObjectReference NewString(string value) => new(1);
                }

                public static unsafe class StaticMethods
                {
                    public static JniMethodInfo GetStaticMethodID(JniObjectReference clazz, string name, string sig) => new(1);
                    public static void CallStaticVoidMethod(JniObjectReference clazz, JniMethodInfo mid) { }
                    public static void CallStaticVoidMethod(JniObjectReference clazz, JniMethodInfo mid, JniArgumentValue* args) { }
                    public static bool CallStaticBooleanMethod(JniObjectReference clazz, JniMethodInfo mid) => false;
                    public static bool CallStaticBooleanMethod(JniObjectReference clazz, JniMethodInfo mid, JniArgumentValue* args) => false;
                    public static sbyte CallStaticByteMethod(JniObjectReference clazz, JniMethodInfo mid) => 0;
                    public static sbyte CallStaticByteMethod(JniObjectReference clazz, JniMethodInfo mid, JniArgumentValue* args) => 0;
                    public static short CallStaticShortMethod(JniObjectReference clazz, JniMethodInfo mid) => 0;
                    public static short CallStaticShortMethod(JniObjectReference clazz, JniMethodInfo mid, JniArgumentValue* args) => 0;
                    public static int CallStaticIntMethod(JniObjectReference clazz, JniMethodInfo mid) => 0;
                    public static int CallStaticIntMethod(JniObjectReference clazz, JniMethodInfo mid, JniArgumentValue* args) => 0;
                    public static long CallStaticLongMethod(JniObjectReference clazz, JniMethodInfo mid) => 0;
                    public static long CallStaticLongMethod(JniObjectReference clazz, JniMethodInfo mid, JniArgumentValue* args) => 0;
                    public static float CallStaticFloatMethod(JniObjectReference clazz, JniMethodInfo mid) => 0f;
                    public static float CallStaticFloatMethod(JniObjectReference clazz, JniMethodInfo mid, JniArgumentValue* args) => 0f;
                    public static double CallStaticDoubleMethod(JniObjectReference clazz, JniMethodInfo mid) => 0.0;
                    public static double CallStaticDoubleMethod(JniObjectReference clazz, JniMethodInfo mid, JniArgumentValue* args) => 0.0;
                    public static JniObjectReference CallStaticObjectMethod(JniObjectReference clazz, JniMethodInfo mid) => default;
                    public static JniObjectReference CallStaticObjectMethod(JniObjectReference clazz, JniMethodInfo mid, JniArgumentValue* args) => default;
                }

                public static unsafe class Arrays
                {
                    public static JniObjectReference NewByteArray(int length) => new(1);
                    public static void SetByteArrayRegion(JniObjectReference array, int start, int len, sbyte* buffer) { }
                }
            }
        }
        """;

    // Must-Fail #1
    [Fact]
    public void Generator_CoexistsWithRaviaRazorGenerator_AndCachesIncrementally()
    {
        const string moduleCs = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using Ravia;

            namespace SamplePlugin;

            [RaviaNativeModule(Name = "PluginIdent", AppleLibrary = "PluginIdentApple", AndroidClass = "dev/raviaui/plugin/PluginIdentFacade")]
            public sealed partial class NativePluginIdentModule
            {
                [RaviaNativeMethod]
                public partial int PingSync(int seed);

                [RaviaNativeMethod]
                public partial ValueTask<int> PingAsync(int seed, CancellationToken cancellationToken = default);

                [RaviaNativeEvent]
                public partial EventSubscription SubscribeTicks(Action<int, double> onTick);
            }
            """;

        const string unrelatedV1 = """
            namespace SamplePlugin;
            public static class UnrelatedHelper { public static int Compute() => 1; }
            """;

        const string unrelatedV2 = """
            namespace SamplePlugin;
            public static class UnrelatedHelper { public static int Compute() => 2; }
            """;

        SyntaxTree moduleTree = CSharpSyntaxTree.ParseText(moduleCs, ParseOpts, path: "NativePluginIdentModule.cs");
        SyntaxTree unrelatedTree1 = CSharpSyntaxTree.ParseText(unrelatedV1, ParseOpts, path: "Unrelated.cs");
        CSharpCompilation comp1 = CreateCompilation(
            "CoexistApp",
            [moduleTree, unrelatedTree1],
            allowUnsafe: true,
            includeNavigation: true);

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator(), new RaviaNativeModuleGenerator().AsSourceGenerator()],
            parseOptions: ParseOpts,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGeneratorsAndUpdateCompilation(comp1, out Compilation outComp1, out ImmutableArray<Diagnostic> genDiags1);
        AssertNoErrors(genDiags1, "generator pass 1");
        AssertNoErrors(outComp1.GetDiagnostics(), "compilation pass 1");

        // Verify zero CS0101/CS0436/CS0579 collisions when coexisting with RaviaRazorGenerator + Ravia.Navigation.
        Assert.DoesNotContain(outComp1.GetDiagnostics(), d => d.Id is "CS0101" or "CS0436" or "CS0579");

        // Edit unrelated file and re-run driver — native module emission & runtime support MUST be Cached/Unchanged.
        SyntaxTree unrelatedTree2 = CSharpSyntaxTree.ParseText(unrelatedV2, ParseOpts, path: "Unrelated.cs");
        CSharpCompilation comp2 = comp1.ReplaceSyntaxTree(unrelatedTree1, unrelatedTree2);
        driver = driver.RunGeneratorsAndUpdateCompilation(comp2, out Compilation outComp2, out ImmutableArray<Diagnostic> genDiags2);
        AssertNoErrors(genDiags2, "generator pass 2");
        AssertNoErrors(outComp2.GetDiagnostics(), "compilation pass 2");

        GeneratorDriverRunResult run2 = driver.GetRunResult();
        GeneratorRunResult nativeResult = Assert.Single(run2.Results, r => r.Generator.GetGeneratorType() == typeof(RaviaNativeModuleGenerator));

        AssertStepCached(nativeResult, RaviaNativeModuleGenerator.EmissionModelStepName);
        AssertStepCached(nativeResult, RaviaNativeModuleGenerator.RuntimeSupportStepName);
    }

    // Must-Fail #2
    [Fact]
    public void AppleEmitter_CompilesZeroWarnings_PublicModuleNestedSubscriptionAndSharedResolver()
    {
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using Ravia;

            namespace DualApple;

            public enum SampleMode : int { Fast = 1, Accurate = 2 }

            [RaviaNativeModule(
                Name = "Alpha",
                AppleLibrary = "AlphaApple",
                AsyncPoolCapacity = 32,
                EventPoolCapacity = 16)]
            public sealed partial class NativeAlphaModule
            {
                [RaviaNativeMethod]
                public partial int Add(int a, int b);

                [RaviaNativeMethod(EntryPoint = "getpid")]
                public partial int GetProcessId();

                [RaviaNativeMethod]
                public partial bool Toggle(bool flag, SampleMode mode);

                [RaviaNativeMethod]
                public partial string FormatGreeting(string name);

                [RaviaNativeMethod]
                public partial string? MaybeEcho(string? input);

                [RaviaNativeMethod]
                public partial int Checksum(ReadOnlySpan<byte> payload);

                [RaviaNativeMethod]
                public partial ValueTask NotifyAsync(int code, CancellationToken ct = default);

                [RaviaNativeMethod]
                public partial ValueTask<int> ComputeAsync(int seed, CancellationToken ct = default);

                [RaviaNativeMethod]
                public partial ValueTask<string> FetchLabelAsync(string key, CancellationToken ct = default);

                [RaviaNativeEvent]
                public partial EventSubscription SubscribeTicks(Action<int, double> onTick);

                [RaviaNativeEvent]
                public partial EventSubscription SubscribeTicks<TState>(TState state, Action<TState, int, double> onTick);
            }

            [RaviaNativeModule(
                Name = "Beta",
                AppleLibrary = "BetaApple",
                Target = NativeModuleTarget.Apple,
                SkipDllImportResolver = true)]
            public sealed partial class NativeBetaModule
            {
                [RaviaNativeMethod]
                public partial nint MirrorHandle(nint handle, nuint flags);
            }
            """;

        (Compilation outComp, GeneratorDriverRunResult runResult) = RunGenerator(
            "DualAppleAssembly",
            [("Modules.cs", source)],
            allowUnsafe: true,
            treatWarningsAsErrors: true);

        AssertNoErrors(runResult.Diagnostics, "generator");
        AssertNoErrors(outComp.GetDiagnostics(), "compilation");

        // Zero CS0050 / CS8795 / CS8895 / SYSLIB1054.
        Assert.DoesNotContain(outComp.GetDiagnostics(), d => d.Id is "CS0050" or "CS8795" or "CS8895" or "SYSLIB1054");

        string alphaSrc = GetGeneratedSource(runResult, "DualApple.NativeAlphaModule.NativeModule.g.cs");
        string betaSrc = GetGeneratedSource(runResult, "DualApple.NativeBetaModule.NativeModule.g.cs");
        string supportSrc = GetGeneratedSource(runResult, NativeModuleRuntimeSupportSource.HintName);

        // Shared resolver emitted once for both modules.
        Assert.Contains("internal static class __RaviaNativeModuleResolver", supportSrc, StringComparison.Ordinal);
        Assert.Contains("\"AlphaApple\"", supportSrc, StringComparison.Ordinal);
        Assert.Contains("\"BetaApple\"", supportSrc, StringComparison.Ordinal);

        // Alpha auto-registers resolver; Beta honors SkipDllImportResolver = true.
        Assert.Contains("__RaviaNativeModuleResolver.EnsureRegistered();", alphaSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("__RaviaNativeModuleResolver.EnsureRegistered();", betaSrc, StringComparison.Ordinal);

        // Blittable-only ExactSpelling = true DllImport + single-call stack writer + public nested EventSubscription + UnmanagedCallersOnly.
        Assert.Contains("ExactSpelling = true", alphaSrc, StringComparison.Ordinal);
        Assert.Contains("EntryPoint = \"getpid\"", alphaSrc, StringComparison.Ordinal);
        Assert.Contains("public readonly struct EventSubscription : global::System.IDisposable", alphaSrc, StringComparison.Ordinal);
        Assert.Contains("__RaviaWriteUtf8String", alphaSrc, StringComparison.Ordinal);
        Assert.Contains("UnmanagedCallersOnly", alphaSrc, StringComparison.Ordinal);
        Assert.Contains("public static readonly string[] GeneratedEntryPoints", alphaSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("[LibraryImport", alphaSrc, StringComparison.Ordinal);
    }

    // Must-Fail #3
    [Fact]
    public void AndroidEmitter_CompilesZeroWarnings_CachesGlobalRefAndRegistersNativeCallbacks()
    {
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using Ravia;

            namespace SampleAndroid;

            public enum Priority : byte { Low = 1, High = 2 }

            [RaviaNativeModule(
                Name = "PluginIdent",
                AndroidClass = "dev/raviaui/plugin/PluginIdentFacade",
                Target = NativeModuleTarget.Android,
                AsyncPoolCapacity = 32,
                EventPoolCapacity = 16)]
            public sealed partial class NativePluginIdentModule
            {
                [RaviaNativeMethod]
                public partial int PingSync(int seed, bool flag, Priority priority);

                [RaviaNativeMethod]
                public partial string FormatGreeting(string name);

                [RaviaNativeMethod]
                public partial int HashBytes(ReadOnlySpan<byte> payload);

                [RaviaNativeMethod]
                public partial ValueTask NotifyAsync(int code, CancellationToken ct = default);

                [RaviaNativeMethod]
                public partial ValueTask<int> PingAsync(int seed, CancellationToken ct = default);

                [RaviaNativeMethod]
                public partial ValueTask<string> FetchAsync(string key, CancellationToken ct = default);

                [RaviaNativeEvent]
                public partial EventSubscription SubscribeTicks(Action<int, double, string> onTick);

                [RaviaNativeEvent]
                public partial EventSubscription SubscribeTicks<TState>(TState state, Action<TState, int, double, string> onTick);
            }
            """;

        (Compilation outComp, GeneratorDriverRunResult runResult) = RunGenerator(
            "SampleAndroidAssembly",
            [("AndroidStubs.cs", MinimalAndroidJniStubs), ("NativePluginIdentModule.cs", source)],
            allowUnsafe: true,
            treatWarningsAsErrors: true,
            msbuildProperties: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.RaviaNativeModuleTarget"] = "Android",
            });

        AssertNoErrors(runResult.Diagnostics, "generator");
        AssertNoErrors(outComp.GetDiagnostics(), "compilation");

        string androidSrc = GetGeneratedSource(runResult, "SampleAndroid.NativePluginIdentModule.NativeModule.g.cs");

        Assert.Contains("localCls.NewGlobalRef()", androidSrc, StringComparison.Ordinal);
        Assert.Contains("JniObjectReference.Dispose(ref globalRef)", androidSrc, StringComparison.Ordinal);
        Assert.Contains("JniEnvironment.StaticMethods.GetStaticMethodID(globalRef,", androidSrc, StringComparison.Ordinal);
        Assert.Contains("if (__mid_PingSync is null || __mid_PingSync.ID == 0)", androidSrc, StringComparison.Ordinal);
        Assert.Contains("JniEnvironment.StaticMethods.CallStaticIntMethod(__jniClassRef, __mid_PingSync!, __args)", androidSrc, StringComparison.Ordinal);
        Assert.Contains("JniArgumentValue* __args = stackalloc", androidSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("JNIEnv.CallStatic", androidSrc, StringComparison.Ordinal);
        Assert.Contains("JniHandleOwnership.TransferLocalRef", androidSrc, StringComparison.Ordinal);
        Assert.Contains("JniEnvironment.Strings.NewString(", androidSrc, StringComparison.Ordinal);
        Assert.Contains("JniObjectReference.Dispose(ref __j_", androidSrc, StringComparison.Ordinal);
        Assert.Contains("JniEnvironment.Arrays.NewByteArray(", androidSrc, StringComparison.Ordinal);
        Assert.Contains("JniEnvironment.Arrays.SetByteArrayRegion(", androidSrc, StringComparison.Ordinal);
        Assert.Contains("JniEnvironment.Types.RegisterNatives(localCls, __natives)", androidSrc, StringComparison.Ordinal);
        Assert.Contains("new global::Java.Interop.JniTransition(env)", androidSrc, StringComparison.Ordinal);
        Assert.Contains("TrySetException(token, __ex)", androidSrc, StringComparison.Ordinal);
        Assert.Contains("UnmanagedCallersOnly", androidSrc, StringComparison.Ordinal);
        Assert.Contains("catch (global::Java.Lang.Throwable __ex)", androidSrc, StringComparison.Ordinal);

        // Verify 1:1 JNI descriptor parity with KotlinStubEmitter.
        ImmutableArray<NativeModuleModel> models = NativeModuleDiscovery.Discover(outComp);
        NativeModuleModel model = Assert.Single(models);
        string kotlinFacade = KotlinStubEmitter.EmitFacade(model);
        List<string> expectedSigs = AndroidCSharpEmitter.CollectJniSignatures(model);

        Assert.NotEmpty(expectedSigs);
        foreach (string sig in expectedSigs)
        {
            Assert.Contains($"\"{sig}\"", androidSrc, StringComparison.Ordinal);
            Assert.Contains($"// JNI: {sig}", kotlinFacade, StringComparison.Ordinal);
        }

        Assert.Contains("-keep class dev.raviaui.plugin.PluginIdentFacade", kotlinFacade, StringComparison.Ordinal);
    }

    // Must-Fail #4
    [Fact]
    public void Diagnostics_EmitRAV070ThroughRAV076_WithSafeFallbackStubs()
    {
        // 1. RAV071 (AllowUnsafe = false) — must emit RAV071 with safe non-unsafe fallback stubs (zero CS8795 / CS0227).
        const string unsafeRequiredSrc = """
            using System;
            using Ravia;

            namespace DiagUnsafe;

            [RaviaNativeModule(Name = "SafeOnly")]
            public sealed partial class SafeOnlyModule
            {
                [RaviaNativeMethod]
                public partial int Ping(int x);

                [RaviaNativeEvent]
                public partial EventSubscription Subscribe(Action<int> onVal);
            }
            """;

        (Compilation unsafeOut, GeneratorDriverRunResult unsafeRun) = RunGenerator(
            "UnsafeDisabled",
            [("SafeOnly.cs", unsafeRequiredSrc)],
            allowUnsafe: false,
            treatWarningsAsErrors: false);

        Assert.Contains(unsafeRun.Diagnostics, d => d.Id == "RAV071");
        Assert.DoesNotContain(unsafeOut.GetDiagnostics(), d => d.Id is "CS8795" or "CS0227");

        // 2. RAV070, RAV072, RAV073, RAV074, RAV075, RAV076.
        const string allDiagsSrc = """
            using System;
            using System.Runtime.InteropServices;
            using System.Threading;
            using System.Threading.Tasks;
            using Ravia;

            namespace DiagSuite;

            [StructLayout(LayoutKind.Sequential)]
            public struct CustomPoint { public int X; public int Y; }

            // RAV070: non-partial class
            [RaviaNativeModule(Name = "NonPartial")]
            public sealed class NonPartialModule { }

            // RAV074: invalid name + invalid pool capacity
            [RaviaNativeModule(Name = "123-bad", AsyncPoolCapacity = 0, AndroidClass = "dev/raviaui/BadFacade")]
            public sealed partial class InvalidMembersModule
            {
                // RAV072: Task<T> unsupported
                [RaviaNativeMethod]
                public partial Task<int> BadTaskAsync();

                // RAV072: user [StructLayout] struct unsupported
                [RaviaNativeMethod]
                public partial int BadStruct(CustomPoint pt);

                // RAV072: nint on Android-targeted module
                [RaviaNativeMethod]
                public partial nint BadPointerOnAndroid(nint ptr);

                // RAV073: duplicate entry point
                [RaviaNativeMethod(EntryPoint = "dup_symbol")]
                public partial int FirstDup();

                [RaviaNativeMethod(EntryPoint = "dup_symbol")]
                public partial int SecondDup();

                // RAV075: non-partial method
                [RaviaNativeMethod]
                public int NotPartial() => 0;

                // RAV076: warning for CancellationToken on synchronous method
                [RaviaNativeMethod]
                public partial int SyncWithToken(int x, CancellationToken ct = default);
            }
            """;

        (Compilation diagOut, GeneratorDriverRunResult diagRun) = RunGenerator(
            "DiagSuiteAssembly",
            [("AllDiags.cs", allDiagsSrc)],
            allowUnsafe: true,
            treatWarningsAsErrors: false);

        HashSet<string> ids = diagRun.Diagnostics.Select(static d => d.Id).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("RAV070", ids);
        Assert.Contains("RAV072", ids);
        Assert.Contains("RAV073", ids);
        Assert.Contains("RAV074", ids);
        Assert.Contains("RAV075", ids);
        Assert.Contains("RAV076", ids);

        Diagnostic rav076 = Assert.Single(diagRun.Diagnostics, d => d.Id == "RAV076");
        Assert.Equal(DiagnosticSeverity.Warning, rav076.Severity);

        // Safe fallback stubs eliminate cascading CS8795 / CS0227 errors on invalid partial methods.
        Assert.DoesNotContain(diagOut.GetDiagnostics(), d => d.Id is "CS8795" or "CS0227");
    }

    // Must-Fail #7
    [Fact]
    public void SwiftAndKotlinStubEmitters_DeterministicOutputDiscoverFromSourcesAndAbiParity()
    {
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using Ravia;

            namespace ParityPlugin;

            [RaviaNativeModule(
                Name = "PluginIdent",
                AppleLibrary = "PluginIdentApple",
                AndroidClass = "dev/raviaui/plugin/PluginIdentFacade",
                Target = NativeModuleTarget.Both,
                AsyncPoolCapacity = 64)]
            public sealed partial class NativePluginIdentModule
            {
                [RaviaNativeMethod]
                public partial int PingSync(int seed);

                [RaviaNativeMethod(EntryPoint = "custom_pid", JniMethod = "customPid")]
                public partial int GetCustomPid();

                [RaviaNativeMethod]
                public partial string FormatGreeting(string name);

                [RaviaNativeMethod]
                public partial int SumBytes(ReadOnlySpan<byte> payload);

                [RaviaNativeMethod]
                public partial ValueTask<int> PingAsync(int seed, CancellationToken cancellationToken = default);

                [RaviaNativeMethod]
                public partial ValueTask<string> GreetAsync(string name, CancellationToken cancellationToken = default);

                [RaviaNativeMethod]
                public partial ValueTask ResetAsync(CancellationToken cancellationToken = default);

                [RaviaNativeEvent]
                public partial EventSubscription SubscribeTicks(Action<int, double> onTick);

                [RaviaNativeEvent]
                public partial EventSubscription SubscribeTicks<TState>(TState state, Action<TState, int, double> onTick);
            }
            """;

        List<MetadataReference> refs = GetDefaultReferences(includeNavigation: false);
        ImmutableArray<NativeModuleModel> run1 = NativeModuleDiscovery.DiscoverFromSources(
            [("NativePluginIdentModule.cs", source)],
            refs);
        ImmutableArray<NativeModuleModel> run2 = NativeModuleDiscovery.DiscoverFromSources(
            [("NativePluginIdentModule.cs", source)],
            refs);

        NativeModuleModel model1 = Assert.Single(run1);
        NativeModuleModel model2 = Assert.Single(run2);
        Assert.Equal(model1, model2);

        NativeModuleStubBundle bundle1 = NativeModuleStubEmitter.EmitAll(model1);
        NativeModuleStubBundle bundle2 = NativeModuleStubEmitter.EmitAll(model2);
        Assert.Equal(bundle1, bundle2);
        Assert.Equal(5, bundle1.Files.Length);

        // Verify byte-identical contents and SHA-256 checksums across runs.
        for (int i = 0; i < bundle1.Files.Length; i++)
        {
            Assert.Equal(bundle1.Files[i].RelativePath, bundle2.Files[i].RelativePath);
            Assert.Equal(bundle1.Files[i].Content, bundle2.Files[i].Content);
            Assert.Equal(bundle1.Files[i].Sha256Hex, bundle2.Files[i].Sha256Hex);
            Assert.Equal(64, bundle1.Files[i].Sha256Hex.Length);
        }

        NativeModuleStubFile swiftBridge = Assert.Single(bundle1.Files.AsImmutableArray(), f => f.RelativePath.EndsWith("Bridge.generated.swift", StringComparison.Ordinal));
        NativeModuleStubFile swiftImpl = Assert.Single(bundle1.Files.AsImmutableArray(), f => f.RelativePath.EndsWith("Impl.swift", StringComparison.Ordinal));
        NativeModuleStubFile ktFacade = Assert.Single(bundle1.Files.AsImmutableArray(), f => f.RelativePath.EndsWith("Facade.generated.kt", StringComparison.Ordinal));
        NativeModuleStubFile ktImpl = Assert.Single(bundle1.Files.AsImmutableArray(), f => f.RelativePath.EndsWith("DefaultPluginIdentImpl.kt", StringComparison.Ordinal));
        NativeModuleStubFile proguard = Assert.Single(bundle1.Files.AsImmutableArray(), f => f.RelativePath.EndsWith(".generated.pro", StringComparison.Ordinal));

        Assert.True(swiftBridge.OverwriteExisting);
        Assert.False(swiftImpl.OverwriteExisting);
        Assert.True(ktFacade.OverwriteExisting);
        Assert.False(ktImpl.OverwriteExisting);
        Assert.True(proguard.OverwriteExisting);

        // Swift 6 Sendable & bootstrap invariants.
        Assert.Contains("public protocol PluginIdentImpl: AnyObject, Sendable", swiftBridge.Content, StringComparison.Ordinal);
        Assert.Contains("@escaping @Sendable", swiftBridge.Content, StringComparison.Ordinal);
        Assert.Contains("DefaultPluginIdentImpl()", swiftBridge.Content, StringComparison.Ordinal);
        Assert.Contains("invokeMissingImplError", swiftBridge.Content, StringComparison.Ordinal);

        // Apple C# GeneratedEntryPoints 1:1 parity with Swift @_cdecl symbols.
        string appleCs = AppleCSharpEmitter.Emit(model1);
        string[] expectedAppleEntryPoints =
        [
            "ravia_plugin_ident_ping_sync",
            "custom_pid",
            "ravia_plugin_ident_format_greeting",
            "ravia_plugin_ident_sum_bytes",
            "ravia_plugin_ident_ping_async",
            "ravia_plugin_ident_greet_async",
            "ravia_plugin_ident_reset_async",
            "ravia_plugin_ident_subscribe_ticks",
            "ravia_plugin_ident_unsubscribe_ticks",
        ];

        foreach (string ep in expectedAppleEntryPoints)
        {
            Assert.Contains($"\"{ep}\"", appleCs, StringComparison.Ordinal);
            Assert.Contains($"@_cdecl(\"{ep}\")", swiftBridge.Content, StringComparison.Ordinal);
        }

        // Android C# GeneratedJniSignatures 1:1 parity with Kotlin @JvmStatic & external fun declarations.
        string androidCs = AndroidCSharpEmitter.Emit(model1);
        List<string> expectedJni = AndroidCSharpEmitter.CollectJniSignatures(model1);
        foreach (string sig in expectedJni)
        {
            Assert.Contains($"\"{sig}\"", androidCs, StringComparison.Ordinal);
            Assert.Contains($"// JNI: {sig}", ktFacade.Content, StringComparison.Ordinal);
        }

        Assert.Contains("external fun __raviaOnPingAsync(", ktFacade.Content, StringComparison.Ordinal);
        Assert.Contains("external fun __raviaOnGreetAsync(", ktFacade.Content, StringComparison.Ordinal);
        Assert.Contains("external fun __raviaOnResetAsync(", ktFacade.Content, StringComparison.Ordinal);
        Assert.Contains("external fun __raviaOnSubscribeTicks(", ktFacade.Content, StringComparison.Ordinal);
        Assert.Contains("-keep class dev.raviaui.plugin.PluginIdentFacade", proguard.Content, StringComparison.Ordinal);
    }

    // Round 1 Regression: Swift multi-string nullable event stub, decoupled Swift unsubscribe name, & keyword escaping.
    [Fact]
    public void SwiftStubEmitter_MultiStringNullableEvent_PreservesNonNilSiblingAndDecouplesUnsubscribeName()
    {
        const string source = """
            using System;
            using Ravia;

            namespace SwiftReg;

            [RaviaNativeModule(Name = "Alerts", AppleLibrary = "AlertsApple", Target = NativeModuleTarget.Apple)]
            public sealed partial class NativeAlertsModule
            {
                [RaviaNativeEvent(JniUnsubscribeMethod = "stopCustomAndroidStream")]
                public partial EventSubscription SubscribeMessages(string @in, ReadOnlySpan<byte> filter, Action<string?, string, string?> onMessage);
            }
            """;

        ImmutableArray<NativeModuleModel> models = NativeModuleDiscovery.DiscoverFromSources(
            [("Alerts.cs", source)],
            GetDefaultReferences(includeNavigation: false));
        NativeModuleModel model = Assert.Single(models);
        string bridge = SwiftStubEmitter.EmitBridge(model);
        string impl = SwiftStubEmitter.EmitDefaultImpl(model);

        // Unsubscribe protocol name MUST derive from ev.Name (unsubscribeMessages), NOT JniUnsubscribeMethod!
        Assert.Contains("func unsubscribeMessages(token: UInt64)", bridge, StringComparison.Ordinal);
        Assert.Contains("AlertsBridge.current()?.unsubscribeMessages(token: __raviaToken)", bridge, StringComparison.Ordinal);
        Assert.Contains("public func unsubscribeMessages(token: UInt64)", impl, StringComparison.Ordinal);
        Assert.DoesNotContain("stopCustomAndroidStream", bridge, StringComparison.Ordinal);

        // Keyword parameter label in Swift call args (Swift 6 forbids redundant backticks on argument labels).
        Assert.Contains("in: __arg_in", bridge, StringComparison.Ordinal);

        // Multi-string nullable event: when arg0 is nil, arg1 MUST still be marshaled with withUTF8 (NEVER dropped to nil, 0)!
        Assert.DoesNotContain("__raviaCallback(__raviaToken, nil, -1, nil, 0", bridge, StringComparison.Ordinal);
        Assert.Contains("__raviaCallback(__raviaToken, nil, -1, __b_arg1.baseAddress, Int32(__b_arg1.count), __b_arg2.baseAddress, Int32(__b_arg2.count))", bridge, StringComparison.Ordinal);
        Assert.Contains("__raviaCallback(__raviaToken, nil, -1, __b_arg1.baseAddress, Int32(__b_arg1.count), nil, -1)", bridge, StringComparison.Ordinal);
        Assert.Contains("__raviaCallback(__raviaToken, __b_arg0.baseAddress, Int32(__b_arg0.count), __b_arg1.baseAddress, Int32(__b_arg1.count), nil, -1)", bridge, StringComparison.Ordinal);
    }

    // Round 1 Regression: Target = Auto rejects nint/nuint (RAV072); overloaded C# names emit RAV073 without CS0101/CS0102/CS0111/CS0030.
    [Fact]
    public void Discovery_TargetAutoRejectsNativePointers_AndOverloadedMemberNamesEmitRAV073()
    {
        const string source = """
            using System;
            using Ravia;

            namespace AutoAndOverload;

            [RaviaNativeModule(Name = "AutoPtrs")]
            public sealed partial class AutoPtrsModule
            {
                [RaviaNativeMethod]
                public partial nint BadNint(nint x);

                [RaviaNativeMethod]
                public partial nuint BadNuint(nuint y);

                [RaviaNativeMethod(EntryPoint = "ping_int", JniMethod = "pingInt")]
                public partial int Ping(int a);

                [RaviaNativeMethod(EntryPoint = "ping_str", JniMethod = "pingStr")]
                public partial int Ping(string b);

                [RaviaNativeEvent(SubscribeEntryPoint = "sub_ping", UnsubscribeEntryPoint = "unsub_ping", JniSubscribeMethod = "subPing", JniUnsubscribeMethod = "unsubPing")]
                public partial EventSubscription Ping(Action<int> cb);
            }
            """;

        (Compilation outComp, GeneratorDriverRunResult runResult) = RunGenerator(
            "AutoAndOverloadAsm",
            [("AutoAndOverload.cs", source)],
            allowUnsafe: true,
            treatWarningsAsErrors: false);

        Assert.True(runResult.Diagnostics.Count(d => d.Id == "RAV072") >= 2, "Expected RAV072 for nint and nuint on Target = Auto.");
        Assert.True(runResult.Diagnostics.Count(d => d.Id == "RAV073") >= 2, "Expected RAV073 for overloaded C# method and event names.");

        // Zero cascading C# duplicate member or missing partial implementation errors.
        Assert.DoesNotContain(outComp.GetDiagnostics(), d => d.Id is "CS0101" or "CS0102" or "CS0111" or "CS0030" or "CS8795" or "CS0759");
    }

    // Round 1 Regression: Exact fallback signatures for ref/out/in/params, malformed events, generic/static methods, and dual-attributed members.
    [Fact]
    public void Diagnostics_InvalidPartialSignatures_RefOutMalformedEventsAndDualAttributed_ZeroCascadingCS8795OrCS0759()
    {
        const string source = """
            using System;
            using Ravia;

            namespace FallbackSigs;

            [RaviaNativeModule(Name = "BadSigs")]
            public sealed partial class BadSigsModule
            {
                [RaviaNativeMethod]
                public partial void RefOutInParams(ref int a, out string b, in double c, params int[] rest);

                [RaviaNativeMethod]
                public static partial int StaticMethod(int x);

                [RaviaNativeMethod]
                public partial T GenericMethod<T>(T value) where T : struct;

                [RaviaNativeEvent]
                public partial void WrongEventReturn(Action<int> cb);

                [RaviaNativeEvent]
                public partial EventSubscription MissingCallback();

                [RaviaNativeEvent]
                public partial EventSubscription TooManyTypeParams<T1, T2>(T1 a, T2 b, Action<T1, T2> cb) where T1 : class;

                [RaviaNativeMethod]
                [RaviaNativeEvent]
                public partial int DualMethod(int a, out int b);

                [RaviaNativeMethod]
                [RaviaNativeEvent]
                public partial EventSubscription DualEvent(Action<int> cb);
            }
            """;

        (Compilation outComp, GeneratorDriverRunResult runResult) = RunGenerator(
            "FallbackSigsAsm",
            [("BadSigs.cs", source)],
            allowUnsafe: true,
            treatWarningsAsErrors: false);

        Assert.Contains(runResult.Diagnostics, d => d.Id == "RAV072");
        Assert.Contains(runResult.Diagnostics, d => d.Id == "RAV074");
        Assert.Contains(runResult.Diagnostics, d => d.Id == "RAV075");

        // Zero CS8795 / CS0759 / CS0761 / CS0177 cascading compiler errors!
        ImmutableArray<Diagnostic> compErrors = outComp.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();
        Assert.DoesNotContain(compErrors, d => d.Id is "CS8795" or "CS0759" or "CS0761" or "CS0177");
        AssertNoErrors(compErrors, "fallback signature compilation");
    }

    // Round 1 Regression: AndroidCSharpEmitter non-unsafe fallback (AllowUnsafe = false).
    [Fact]
    public void AndroidEmitter_NonUnsafeFallback_EmitsRAV071WithSafeThrowingStubs()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;
            using Ravia;

            namespace AndroidSafeFallback;

            [RaviaNativeModule(Name = "SafeDroid", AndroidClass = "dev/raviaui/SafeDroidFacade", Target = NativeModuleTarget.Android)]
            public sealed partial class SafeDroidModule
            {
                [RaviaNativeMethod]
                public partial int Ping(int x);

                [RaviaNativeMethod]
                public partial ValueTask<string> FetchAsync(string key);

                [RaviaNativeEvent]
                public partial EventSubscription Subscribe(string topic, Action<string> onMessage);
            }
            """;

        (Compilation outComp, GeneratorDriverRunResult runResult) = RunGenerator(
            "AndroidSafeFallbackAsm",
            [("SafeDroid.cs", source)],
            allowUnsafe: false,
            treatWarningsAsErrors: false,
            msbuildProperties: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.RaviaNativeModuleTarget"] = "Android",
            });

        Assert.Contains(runResult.Diagnostics, d => d.Id == "RAV071");
        Assert.DoesNotContain(outComp.GetDiagnostics(), d => d.Id is "CS8795" or "CS0227");
        string androidSrc = GetGeneratedSource(runResult, "AndroidSafeFallback.SafeDroidModule.NativeModule.g.cs");
        Assert.Contains("GeneratedJniSignatures", androidSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe", androidSrc, StringComparison.Ordinal);
    }

    // Round 1 Regression: Leading string + ReadOnlySpan<byte> event params, user partial static ctor, Apple try-scoped string encode, & async catch TrySetException.
    [Fact]
    public void AppleAndAndroid_LeadingStringSpanEventParams_AndUserPartialStaticCtor_CompileZeroWarnings()
    {
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using Ravia;

            namespace LeadingEventParams;

            [RaviaNativeModule(Name = "StreamHost", AppleLibrary = "StreamHostApple", AndroidClass = "dev/raviaui/StreamHostFacade")]
            public sealed partial class StreamHostModule
            {
                public static int UserStaticInitCount { get; }

                static StreamHostModule()
                {
                    UserStaticInitCount = 1;
                }

                [RaviaNativeMethod]
                public partial string EchoPair(string first, string? second);

                [RaviaNativeMethod]
                public partial ValueTask<string?> FetchAsync(string key, CancellationToken ct = default);

                [RaviaNativeEvent]
                public partial EventSubscription SubscribeChannel(string channel, ReadOnlySpan<byte> filter, Action<string?, int> onEvent);

                [RaviaNativeEvent]
                public partial EventSubscription SubscribeChannel<TState>(string channel, ReadOnlySpan<byte> filter, TState state, Action<TState, string?, int> onEvent);
            }
            """;

        // 1. Apple target compiles zero warnings (no CS0111 static ctor collision, no CS0414 unused field).
        (Compilation appleComp, GeneratorDriverRunResult appleRun) = RunGenerator(
            "LeadingParamsApple",
            [("StreamHost.cs", source)],
            allowUnsafe: true,
            treatWarningsAsErrors: true,
            msbuildProperties: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.RaviaNativeModuleTarget"] = "Apple",
            });

        AssertNoErrors(appleRun.Diagnostics, "apple generator");
        AssertNoErrors(appleComp.GetDiagnostics(), "apple compilation");

        string appleSrc = GetGeneratedSource(appleRun, "LeadingEventParams.StreamHostModule.NativeModule.g.cs");
        Assert.Contains("private static readonly int __raviaResolverInit", appleSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("static StreamHostModule()", appleSrc, StringComparison.Ordinal);
        Assert.Contains("TryEnterInvoke(token, out __EventSlotBase_SubscribeChannel? slot)", appleSrc, StringComparison.Ordinal);
        Assert.Contains("TrySetException(token, __ex)", appleSrc, StringComparison.Ordinal);

        // Verify Apple string encoding runs INSIDE try { ... } after byte[]? __rented_* declarations.
        int rentDeclIdx = appleSrc.IndexOf("byte[]? __rented_first = null;", StringComparison.Ordinal);
        int tryIdx = appleSrc.IndexOf("try", rentDeclIdx, StringComparison.Ordinal);
        int getByteCountIdx = appleSrc.IndexOf("GetByteCount(@first)", rentDeclIdx, StringComparison.Ordinal);
        Assert.True(rentDeclIdx > 0 && tryIdx > rentDeclIdx && getByteCountIdx > tryIdx, "Expected UTF-8 encoding & ArrayPool.Rent inside try block.");

        // 2. Android target compiles zero warnings with leading string + ReadOnlySpan<byte> event params.
        (Compilation androidComp, GeneratorDriverRunResult androidRun) = RunGenerator(
            "LeadingParamsAndroid",
            [("AndroidStubs.cs", MinimalAndroidJniStubs), ("StreamHost.cs", source)],
            allowUnsafe: true,
            treatWarningsAsErrors: true,
            msbuildProperties: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.RaviaNativeModuleTarget"] = "Android",
            });

        AssertNoErrors(androidRun.Diagnostics, "android generator");
        AssertNoErrors(androidComp.GetDiagnostics(), "android compilation");

        string androidSrc = GetGeneratedSource(androidRun, "LeadingEventParams.StreamHostModule.NativeModule.g.cs");
        Assert.Contains("TryEnterInvoke(unchecked((ulong)rawToken), out __EventSlotBase_SubscribeChannel? slot)", androidSrc, StringComparison.Ordinal);
        Assert.Contains("new global::Java.Interop.JniTransition(env)", androidSrc, StringComparison.Ordinal);
        Assert.Contains("JniEnvironment.Strings.NewString(@channel)", androidSrc, StringComparison.Ordinal);
        Assert.Contains("JniEnvironment.Arrays.NewByteArray(@filter.Length)", androidSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("JNIEnv.CallStatic", androidSrc, StringComparison.Ordinal);
    }

    // Round 2 Regression (carbon-b5-r2): Generic [RaviaNativeEvent] constraints (class/notnull) preserve where-clause (no CS0761),
    // and allows-ref-struct TState is rejected cleanly with RAV074 (no CS9244/CS8795).
    [Fact]
    public void GenericEventConstraints_ClassCompilesClean_AllowsRefStructEmitsRav074()
    {
        const string validConstrained = """
            using System;
            using Ravia;

            namespace ConstrainedEvents;

            [RaviaNativeModule(Name = "Ticker", AppleLibrary = "TickerApple", AndroidClass = "dev/raviaui/TickerFacade")]
            public sealed partial class TickerModule
            {
                [RaviaNativeEvent]
                public partial EventSubscription OnTick<TState>(TState state, Action<TState, int> onTick)
                    where TState : class;
            }
            """;

        (Compilation appleComp, GeneratorDriverRunResult appleRun) = RunGenerator(
            "ConstrainedEventsApple",
            [("Ticker.cs", validConstrained)],
            allowUnsafe: true,
            treatWarningsAsErrors: true,
            msbuildProperties: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.RaviaNativeModuleTarget"] = "Apple",
            });

        AssertNoErrors(appleRun.Diagnostics, "constrained apple generator");
        AssertNoErrors(appleComp.GetDiagnostics(), "constrained apple compilation");
        string appleSrc = GetGeneratedSource(appleRun, "ConstrainedEvents.TickerModule.NativeModule.g.cs");
        Assert.Contains("where TState : class", appleSrc, StringComparison.Ordinal);

        (Compilation androidComp, GeneratorDriverRunResult androidRun) = RunGenerator(
            "ConstrainedEventsAndroid",
            [("AndroidStubs.cs", MinimalAndroidJniStubs), ("Ticker.cs", validConstrained)],
            allowUnsafe: true,
            treatWarningsAsErrors: true,
            msbuildProperties: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.RaviaNativeModuleTarget"] = "Android",
            });

        AssertNoErrors(androidRun.Diagnostics, "constrained android generator");
        AssertNoErrors(androidComp.GetDiagnostics(), "constrained android compilation");
        string androidSrc = GetGeneratedSource(androidRun, "ConstrainedEvents.TickerModule.NativeModule.g.cs");
        Assert.Contains("where TState : class", androidSrc, StringComparison.Ordinal);

        const string invalidRefStruct = """
            using System;
            using Ravia;

            namespace RefStructEvents;

            [RaviaNativeModule(Name = "BadTicker", AppleLibrary = "BadTickerApple")]
            public sealed partial class BadTickerModule
            {
                [RaviaNativeEvent]
                public partial EventSubscription OnTick<TState>(TState state, Action<TState, int> onTick)
                    where TState : allows ref struct;

                [RaviaNativeMethod]
                public unsafe partial void BadPointer(int* ptr);
            }
            """;

        (Compilation badComp, GeneratorDriverRunResult badRun) = RunGenerator(
            "RefStructEventsApple",
            [("BadTicker.cs", invalidRefStruct)],
            allowUnsafe: true,
            treatWarningsAsErrors: false,
            msbuildProperties: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.RaviaNativeModuleTarget"] = "Apple",
            });

        Assert.Contains(badRun.Diagnostics, static d => d.Id == "RAV074");
        Assert.Contains(badRun.Diagnostics, static d => d.Id == "RAV072");
        ImmutableArray<Diagnostic> badErrors = badComp.GetDiagnostics();
        Assert.DoesNotContain(badErrors, static d => d.Id is "CS9244" or "CS8795" or "CS0761" or "CS0214");
    }

    // Round 3 Regression (neon-b5-r3 #2): Compile generated Android module against REAL Microsoft.Android.Ref Java.Interop.dll + Mono.Android.dll when installed.
    [Fact]
    public void AndroidEmitter_CompilesAgainstRealAndroidRefAssemblies_WhenInstalled()
    {
        string? javaInteropPath = TryFindAndroidRefAssembly("Java.Interop.dll");
        string? monoAndroidPath = TryFindAndroidRefAssembly("Mono.Android.dll");
        if (javaInteropPath is null || monoAndroidPath is null)
        {
            return;
        }

        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using Ravia;

            namespace RealAndroidRefTest;

            public enum RealMode : byte { A = 1, B = 2 }

            [RaviaNativeModule(Name = "RealDroid", AndroidClass = "dev/raviaui/RealDroidFacade", Target = NativeModuleTarget.Android)]
            public sealed partial class RealDroidModule
            {
                [RaviaNativeMethod]
                public partial void PingVoid();

                [RaviaNativeMethod]
                public partial bool CheckBool(bool b, byte u8, sbyte i8, short i16, ushort u16, int i32, uint u32, long i64, ulong u64, float f32, double f64, RealMode mode);

                [RaviaNativeMethod]
                public partial byte RetByte();

                [RaviaNativeMethod]
                public partial sbyte RetSByte();

                [RaviaNativeMethod]
                public partial short RetShort();

                [RaviaNativeMethod]
                public partial int RetInt(ReadOnlySpan<byte> payload);

                [RaviaNativeMethod]
                public partial long RetLong();

                [RaviaNativeMethod]
                public partial float RetFloat();

                [RaviaNativeMethod]
                public partial double RetDouble();

                [RaviaNativeMethod]
                public partial string EchoString(string input);

                [RaviaNativeMethod]
                public partial string? EchoNullable(string? input);

                [RaviaNativeMethod]
                public partial ValueTask NotifyAsync(int code, CancellationToken ct = default);

                [RaviaNativeMethod]
                public partial ValueTask<string?> FetchAsync(string key, CancellationToken ct = default);

                [RaviaNativeEvent]
                public partial EventSubscription OnData(string topic, ReadOnlySpan<byte> filter, Action<string?, int, byte> onData);

                [RaviaNativeEvent]
                public partial EventSubscription OnData<TState>(string topic, ReadOnlySpan<byte> filter, TState state, Action<TState, string?, int, byte> onData);
            }
            """;

        List<MetadataReference> refs = GetDefaultReferences(includeNavigation: false);
        refs.Add(MetadataReference.CreateFromFile(javaInteropPath));
        refs.Add(MetadataReference.CreateFromFile(monoAndroidPath));

        var options = new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary,
            allowUnsafe: true,
            nullableContextOptions: NullableContextOptions.Enable,
            generalDiagnosticOption: ReportDiagnostic.Error);

        CSharpCompilation comp = CSharpCompilation.Create(
            "RealAndroidRefAsm",
            [CSharpSyntaxTree.ParseText(source, ParseOpts, path: "RealDroid.cs")],
            refs,
            options);

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaNativeModuleGenerator().AsSourceGenerator()],
            optionsProvider: new DictionaryAnalyzerConfigOptionsProvider(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.RaviaNativeModuleTarget"] = "Android",
            }),
            parseOptions: ParseOpts);

        _ = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation outComp, out ImmutableArray<Diagnostic> genDiags);
        AssertNoErrors(genDiags, "real android generator");
        AssertNoErrors(outComp.GetDiagnostics(), "real android ref compilation");
    }

    // Round 3 Regression (carbon-b5-r3 #1 & #4): Synthetic parameter collision & Swift/Kotlin keyword escaping, verified with live swiftc -swift-version 6.
    [Fact]
    public void SwiftAndKotlinStubs_CollidingParamNamesAndKeywords_EmitValidCodeAndPassSwift6Typecheck()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;
            using Ravia;

            namespace CollisionTest;

            [RaviaNativeModule(Name = "EdgeAuth", AppleLibrary = "EdgeAuthApple", AndroidClass = "dev/in/when/EdgeAuthFacade")]
            public sealed partial class EdgeAuthModule
            {
                [RaviaNativeMethod]
                public partial ValueTask<bool> ValidateAsync(string token);

                [RaviaNativeMethod]
                public partial ValueTask RefreshAsync(long token, int completion, int onComplete, int onError);

                [RaviaNativeMethod]
                public partial string DescribeContext(int context, int writer, int impl, int callback);

                [RaviaNativeMethod]
                public partial void Import(string path);

                [RaviaNativeMethod]
                public partial bool Is(string role);

                [RaviaNativeMethod]
                public partial void Configure(int init, int repeat, int @where, string typealias);

                [RaviaNativeEvent]
                public partial EventSubscription SubscribeSession(string token, int emit, Action<bool> onChanged);
            }
            """;

        (Compilation outComp, GeneratorDriverRunResult run) = RunGenerator(
            "CollisionTestAsm",
            [("EdgeAuth.cs", source)],
            allowUnsafe: true,
            treatWarningsAsErrors: true,
            msbuildProperties: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.RaviaNativeModuleTarget"] = "Apple",
            });

        AssertNoErrors(run.Diagnostics, "collision generator");
        AssertNoErrors(outComp.GetDiagnostics(), "collision compilation");

        NativeModuleModel model = Assert.Single(NativeModuleDiscovery.Discover(outComp));
        string swiftBridge = SwiftStubEmitter.EmitBridge(model);
        string swiftDefault = SwiftStubEmitter.EmitDefaultImpl(model);
        string kotlinFacade = KotlinStubEmitter.EmitFacade(model);
        string kotlinDefault = KotlinStubEmitter.EmitDefaultImpl(model);

        // Kotlin: package segments, colliding synthetic params, and hard keywords escaped/disambiguated.
        Assert.Contains("package dev.`in`.`when`", kotlinFacade, StringComparison.Ordinal);
        Assert.Contains("fun validateAsync(__raviaToken: Long, __p_token: String)", kotlinFacade, StringComparison.Ordinal);
        Assert.Contains("fun `is`(__p_role: String): Boolean", kotlinFacade, StringComparison.Ordinal);
        Assert.Contains("`typealias`: String", kotlinFacade, StringComparison.Ordinal);
        Assert.Contains("raviaOnComplete: () -> Unit, raviaOnError: (Int, String) -> Unit", kotlinFacade, StringComparison.Ordinal);
        Assert.Contains("raviaToken: Long, token: String, emit: Int, raviaEmit: (Boolean) -> Unit", kotlinFacade, StringComparison.Ordinal);
        Assert.Contains("raviaOnComplete()", kotlinDefault, StringComparison.Ordinal);

        // Swift: synthetic @_cdecl params prefixed, keywords backtick-escaped, and protocol params disambiguated.
        Assert.Contains("_ __raviaToken: UInt64", swiftBridge, StringComparison.Ordinal);
        Assert.Contains("_ __raviaWriter:", swiftBridge, StringComparison.Ordinal);
        Assert.Contains("_ __raviaContext: Int", swiftBridge, StringComparison.Ordinal);
        Assert.Contains("func `import`(", swiftBridge, StringComparison.Ordinal);
        Assert.Contains("func `is`(", swiftBridge, StringComparison.Ordinal);
        Assert.Contains("raviaCompletion: @escaping @Sendable", swiftBridge, StringComparison.Ordinal);
        Assert.Contains("raviaToken: UInt64, token: String, emit: Int32, raviaEmit: @escaping @Sendable", swiftBridge, StringComparison.Ordinal);

        // On macOS, prove Swift 6 typechecks both generated files with -warnings-as-errors.
        if (OperatingSystem.IsMacOS() && File.Exists("/usr/bin/swiftc"))
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "ravia_b5_r3_swift6_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string bridgePath = Path.Combine(tempDir, "EdgeAuthBridge.generated.swift");
                string implPath = Path.Combine(tempDir, "EdgeAuthImpl.swift");
                File.WriteAllText(bridgePath, swiftBridge);
                File.WriteAllText(implPath, swiftDefault);

                var psi = new System.Diagnostics.ProcessStartInfo("/usr/bin/swiftc")
                {
                    WorkingDirectory = tempDir,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                };
                psi.ArgumentList.Add("-swift-version");
                psi.ArgumentList.Add("6");
                psi.ArgumentList.Add("-typecheck");
                psi.ArgumentList.Add("-warnings-as-errors");
                psi.ArgumentList.Add(bridgePath);
                psi.ArgumentList.Add(implPath);

                using System.Diagnostics.Process proc = System.Diagnostics.Process.Start(psi)!;
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                Assert.True(proc.ExitCode == 0, $"swiftc -swift-version 6 -typecheck failed:{Environment.NewLine}{stderr}");
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        }
    }

    // Round 3 Regression (carbon-b5-r3 #2, #3, #4, #5): scoped ReadOnlySpan<byte>, override/virtual/new, params ReadOnlySpan<byte>,
    // nullable <TState?>, keyword method name @return, file partial class, partial with body, and all-invalid events (no CS1522).
    [Fact]
    public void CSharpEdgeCases_ScopedModifiersNullableTStateKeywordsFileLocalBodyAndAllInvalidEvents()
    {
        const string validEdgeSrc = """
            using System;
            using Ravia;

            namespace EdgeValid;

            public abstract class BaseNative
            {
                public abstract int Ping();
                public virtual int HideMe() => 0;
            }

            [RaviaNativeModule(Name = "EdgeValid", AppleLibrary = "EdgeValidApple", AndroidClass = "dev/raviaui/EdgeValidFacade")]
            public partial class EdgeValidModule : BaseNative
            {
                [RaviaNativeMethod]
                public override partial int Ping();

                [RaviaNativeMethod]
                public new virtual partial int HideMe();

                [RaviaNativeMethod]
                public partial int Checksum(scoped ReadOnlySpan<byte> payload);

                [RaviaNativeMethod]
                public partial int @return(int x);

                [RaviaNativeEvent]
                public partial EventSubscription OnBytes<TState>(scoped ReadOnlySpan<byte> filter, TState? state, Action<TState?, int> onBytes);
            }
            """;

        (Compilation appleComp, GeneratorDriverRunResult appleRun) = RunGenerator(
            "EdgeValidApple",
            [("EdgeValid.cs", validEdgeSrc)],
            allowUnsafe: true,
            treatWarningsAsErrors: true,
            msbuildProperties: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.RaviaNativeModuleTarget"] = "Apple",
            });
        AssertNoErrors(appleRun.Diagnostics, "edge valid apple generator");
        AssertNoErrors(appleComp.GetDiagnostics(), "edge valid apple compilation");

        (Compilation androidComp, GeneratorDriverRunResult androidRun) = RunGenerator(
            "EdgeValidAndroid",
            [("AndroidStubs.cs", MinimalAndroidJniStubs), ("EdgeValid.cs", validEdgeSrc)],
            allowUnsafe: true,
            treatWarningsAsErrors: true,
            msbuildProperties: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.RaviaNativeModuleTarget"] = "Android",
            });
        AssertNoErrors(androidRun.Diagnostics, "edge valid android generator");
        AssertNoErrors(androidComp.GetDiagnostics(), "edge valid android compilation");

        const string invalidEdgeSrc = """
            using System;
            using Ravia;

            namespace EdgeInvalid;

            [RaviaNativeModule(Name = "FileLocal")]
            file sealed partial class FileLocalModule
            {
                [RaviaNativeMethod]
                public partial int Ping();
            }

            [RaviaNativeModule(Name = "EdgeBad", AppleLibrary = "EdgeBadApple")]
            public sealed partial class EdgeBadModule
            {
                [RaviaNativeMethod]
                public partial int ParamsSpan(params ReadOnlySpan<byte> bytes);

                [RaviaNativeMethod]
                public partial int AlreadyImplemented() => 42;

                [RaviaNativeEvent]
                public partial EventSubscription MismatchedNullable<TState>(TState? state, Action<TState, int> onTick);
            }
            """;

        (Compilation badComp, GeneratorDriverRunResult badRun) = RunGenerator(
            "EdgeInvalidApple",
            [("EdgeInvalid.cs", invalidEdgeSrc)],
            allowUnsafe: true,
            treatWarningsAsErrors: false,
            msbuildProperties: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.RaviaNativeModuleTarget"] = "Apple",
            });

        Assert.Contains(badRun.Diagnostics, static d => d.Id == "RAV070");
        Assert.Contains(badRun.Diagnostics, static d => d.Id == "RAV072");
        Assert.Contains(badRun.Diagnostics, static d => d.Id == "RAV074");
        Assert.Contains(badRun.Diagnostics, static d => d.Id == "RAV075");

        ImmutableArray<Diagnostic> badDiags = badComp.GetDiagnostics();
        Assert.DoesNotContain(badDiags, static d => d.Id is "CS9350" or "CS8988" or "CS8800" or "CS8611" or "CS0757" or "CS1522" or "CS1519");
    }

    private static string? TryFindAndroidRefAssembly(string fileName)
    {
        const string packsRoot = "/usr/local/share/dotnet/packs";
        if (!Directory.Exists(packsRoot))
        {
            return null;
        }

        foreach (string packDir in Directory.EnumerateDirectories(packsRoot, "Microsoft.Android.Ref.*").OrderByDescending(static p => p, StringComparer.Ordinal))
        {
            string? found = Directory.EnumerateFiles(packDir, fileName, SearchOption.AllDirectories).FirstOrDefault();
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static (Compilation OutputCompilation, GeneratorDriverRunResult RunResult) RunGenerator(
        string assemblyName,
        (string Path, string Text)[] sources,
        bool allowUnsafe,
        bool treatWarningsAsErrors,
        IReadOnlyDictionary<string, string>? msbuildProperties = null)
    {
        var trees = new List<SyntaxTree>(sources.Length);
        for (int i = 0; i < sources.Length; i++)
        {
            trees.Add(CSharpSyntaxTree.ParseText(sources[i].Text, ParseOpts, path: sources[i].Path));
        }

        CSharpCompilation compilation = CreateCompilation(
            assemblyName,
            trees,
            allowUnsafe: allowUnsafe,
            includeNavigation: false,
            treatWarningsAsErrors: treatWarningsAsErrors);

        AnalyzerConfigOptionsProvider? optionsProvider = msbuildProperties is not null
            ? new DictionaryAnalyzerConfigOptionsProvider(msbuildProperties)
            : null;

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaNativeModuleGenerator().AsSourceGenerator()],
            optionsProvider: optionsProvider,
            parseOptions: ParseOpts);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation outputComp, out _);
        return (outputComp, driver.GetRunResult());
    }

    private static CSharpCompilation CreateCompilation(
        string assemblyName,
        IEnumerable<SyntaxTree> trees,
        bool allowUnsafe,
        bool includeNavigation,
        bool treatWarningsAsErrors = false)
    {
        var options = new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary,
            allowUnsafe: allowUnsafe,
            nullableContextOptions: NullableContextOptions.Enable,
            generalDiagnosticOption: treatWarningsAsErrors ? ReportDiagnostic.Error : ReportDiagnostic.Default);

        return CSharpCompilation.Create(
            assemblyName,
            trees,
            GetDefaultReferences(includeNavigation),
            options);
    }

    private static List<MetadataReference> GetDefaultReferences(bool includeNavigation)
    {
        var refs = new List<MetadataReference>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string? path)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path) && seen.Add(path!))
            {
                refs.Add(MetadataReference.CreateFromFile(path!));
            }
        }

        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
        {
            foreach (string dll in tpa.Split(Path.PathSeparator))
            {
                string fileName = Path.GetFileName(dll);
                if (fileName.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
                    fileName.Equals("netstandard.dll", StringComparison.OrdinalIgnoreCase) ||
                    fileName.Equals("mscorlib.dll", StringComparison.OrdinalIgnoreCase))
                {
                    Add(dll);
                }
            }
        }

        Add(typeof(RaviaComponent).Assembly.Location);
        if (includeNavigation)
        {
            Add(typeof(RouteRegistry).Assembly.Location);
        }

        return refs;
    }

    private static string GetGeneratedSource(GeneratorDriverRunResult result, string hintSuffix)
    {
        foreach (GeneratedSourceResult src in result.Results.SelectMany(static r => r.GeneratedSources))
        {
            if (src.HintName.EndsWith(hintSuffix, StringComparison.Ordinal))
            {
                return src.SourceText.ToString();
            }
        }

        throw new Xunit.Sdk.XunitException($"Generated source ending with '{hintSuffix}' was not found.");
    }

    private static void AssertNoErrors(ImmutableArray<Diagnostic> diagnostics, string label)
    {
        List<Diagnostic> errors = diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error).ToList();
        if (errors.Count > 0)
        {
            string formatted = string.Join(Environment.NewLine, errors.Select(static e => $"{e.Id}: {e.GetMessage()} ({e.Location})"));
            throw new Xunit.Sdk.XunitException($"Unexpected errors in {label}:{Environment.NewLine}{formatted}");
        }
    }

    private static void AssertStepCached(GeneratorRunResult result, string stepName)
    {
        Assert.True(result.TrackedSteps.TryGetValue(stepName, out ImmutableArray<IncrementalGeneratorRunStep> steps), $"Tracked step '{stepName}' missing.");
        Assert.NotEmpty(steps);
        foreach (IncrementalGeneratorRunStep step in steps)
        {
            foreach ((_, IncrementalStepRunReason reason) in step.Outputs)
            {
                Assert.True(
                    reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
                    $"Expected step '{stepName}' to be Cached/Unchanged, got {reason}.");
            }
        }
    }

    private sealed class DictionaryAnalyzerConfigOptionsProvider(IReadOnlyDictionary<string, string> global) : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _global = new DictOptions(global);
        private readonly AnalyzerConfigOptions _empty = new DictOptions(new Dictionary<string, string>(StringComparer.Ordinal));

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _empty;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _empty;

        private sealed class DictOptions(IReadOnlyDictionary<string, string> map) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, out string value) => map.TryGetValue(key, out value!);
        }
    }
}
