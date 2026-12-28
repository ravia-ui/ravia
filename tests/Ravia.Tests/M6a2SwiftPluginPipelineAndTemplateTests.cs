using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Ravia.Camera;
using Ravia.Camera.Apple;
using Ravia.Rust;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

[Collection("M4d1DiagnosticsNonParallel")]
public sealed unsafe partial class M6a2SwiftPluginPipelineAndTemplateTests
{
    private const string LiveTestLibraryName = "RaviaCameraAppleLiveTest";
    private static int s_liveResolverRegistered;
    private static string? s_liveFrameworkBinaryPath;
    private static int s_liveResolverHits;
    private static int s_swiftFramesReceived;
    private static int s_lastSwiftSeq;
    private static nint s_lastSwiftUserData;

    [LibraryImport(LiveTestLibraryName, EntryPoint = "ravia_camera_apple_stream_test")]
    private static partial int NativeStreamTest(int count, nint callback, nint userData);

    private static void EnsureLiveTestResolver()
    {
        if (Interlocked.Exchange(ref s_liveResolverRegistered, 1) == 0)
        {
            RustNativeLibraryResolver.RegisterFallbackResolver(
                typeof(M6a2SwiftPluginPipelineAndTemplateTests).Assembly,
                ResolveLiveTestLibrary);
        }
    }

    private static nint ResolveLiveTestLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, LiveTestLibraryName, StringComparison.Ordinal))
        {
            return 0;
        }

        string? path = Volatile.Read(ref s_liveFrameworkBinaryPath);
        if (string.IsNullOrEmpty(path))
        {
            return 0;
        }

        Interlocked.Increment(ref s_liveResolverHits);
        return NativeLibrary.TryLoad(path, assembly, searchPath, out nint handle) ? handle : 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnSwiftTestFrame(nint userData, int seq)
    {
        Interlocked.Increment(ref s_swiftFramesReceived);
        Volatile.Write(ref s_lastSwiftSeq, seq);
        Volatile.Write(ref s_lastSwiftUserData, userData);
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "AGENTS.md")) && File.Exists(Path.Combine(dir, "Makefile")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }

    private static (int ExitCode, string Stdout, string Stderr) RunProcess(string fileName, IReadOnlyList<string> args, string workingDir)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {fileName}");
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        return (proc.ExitCode, stdout, stderr);
    }

    [Fact]
    public void AppleCameraNativeMethods_ProbeCandidatesOrientationAndBarcodeDecode_AreDeterministic()
    {
        string[] candidates = AppleCameraNativeMethods.GetProbeCandidates("/app/bin");
        Assert.Contains("@rpath/RaviaCameraApple.framework/RaviaCameraApple", candidates);
        Assert.Contains(Path.Combine("/app/bin", "RaviaCameraApple.framework", "RaviaCameraApple"), candidates);
        Assert.Contains(Path.Combine("/app/bin", "libRaviaCameraApple.dylib"), candidates);

        Assert.Equal(CameraFrameOrientation.Upright, AppleCameraNativeMethods.MapOrientation(0));
        Assert.Equal(CameraFrameOrientation.Rotate90, AppleCameraNativeMethods.MapOrientation(90));
        Assert.Equal(CameraFrameOrientation.Rotate180, AppleCameraNativeMethods.MapOrientation(180));
        Assert.Equal(CameraFrameOrientation.Rotate270, AppleCameraNativeMethods.MapOrientation(270));
        Assert.Equal(CameraFrameOrientation.Upright, AppleCameraNativeMethods.MapOrientation(45));

        byte[] qr = Encoding.UTF8.GetBytes("https://ravia.dev/qr");
        BarcodeDetection det = AppleCameraNativeMethods.DecodeBarcodePayload(
            qr,
            (uint)BarcodeFormat.QrCode,
            1700000000000L);
        Assert.Equal(BarcodeFormat.QrCode, det.Format);
        Assert.Equal("https://ravia.dev/qr", det.RawValue);
        Assert.Equal(1700000000000L, det.TimestampUnixMs);

        BarcodeDetection empty = AppleCameraNativeMethods.DecodeBarcodePayload(ReadOnlySpan<byte>.Empty, (uint)BarcodeFormat.Ean13, 0L);
        Assert.Equal(string.Empty, empty.RawValue);

        // Idempotent DllImportResolver registration & UseAppleCamera plugin registration.
        AppleCameraNativeMethods.EnsureResolverRegistered();
        AppleCameraNativeMethods.EnsureResolverRegistered();
        RaviaAppBuilder builder = RaviaAppBuilder.Create().UseAppleCamera();
        Assert.NotNull(builder);
    }

    [Fact]
    public unsafe void LiveMacOsSwiftFramework_BuildsViaScriptAndStreamsZeroGcCallbacks()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        string repoRoot = FindRepoRoot();
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ravia-swift-xcf-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            string scriptPath = Path.Combine(repoRoot, "tools", "build-apple-xcframework.sh");
            string packageDir = Path.Combine(repoRoot, "src", "Ravia.Camera.Apple", "native");
            string outXcf = Path.Combine(tempRoot, "RaviaCameraApple.xcframework");

            (int exit, string stdout, string stderr) = RunProcess(
                "/bin/bash",
                [scriptPath, packageDir, "RaviaCameraApple", outXcf, "--macos-only"],
                repoRoot);
            Assert.True(exit == 0, $"build-apple-xcframework.sh failed ({exit}):\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
            Assert.True(Directory.Exists(outXcf));

            string frameworkDir = Path.Combine(outXcf, "macos-arm64", "RaviaCameraApple.framework");
            string binaryPath = Path.Combine(frameworkDir, "RaviaCameraApple");
            string plistPath = Path.Combine(frameworkDir, "Info.plist");
            Assert.True(File.Exists(binaryPath), $"Missing framework binary at {binaryPath}");
            Assert.True(File.Exists(plistPath), $"Missing framework Info.plist at {plistPath}");

            // Verify @rpath install name via otool -D.
            (int otoolExit, string otoolOut, _) = RunProcess("/usr/bin/otool", ["-D", binaryPath], repoRoot);
            Assert.Equal(0, otoolExit);
            Assert.Contains("@rpath/RaviaCameraApple.framework/RaviaCameraApple", otoolOut, StringComparison.Ordinal);

            // Load via NativeLibrary.SetDllImportResolver + [LibraryImport] and stream callbacks into [UnmanagedCallersOnly].
            EnsureLiveTestResolver();
            Volatile.Write(ref s_liveFrameworkBinaryPath, binaryPath);
            Volatile.Write(ref s_liveResolverHits, 0);
            delegate* unmanaged[Cdecl]<nint, int, void> cb = &OnSwiftTestFrame;
            nint cbPtr = (nint)cb;

            // Warmup triggers DllImportResolver + [LibraryImport] binding.
            Volatile.Write(ref s_swiftFramesReceived, 0);
            int warm = NativeStreamTest(2, cbPtr, new nint(1));
            Assert.Equal(2, warm);
            Assert.True(Volatile.Read(ref s_liveResolverHits) >= 1, "Expected NativeLibrary.SetDllImportResolver to resolve live Swift .framework.");

            // Steady-state 100 callbacks must allocate 0 B on the managed GC heap.
            int emitted = 0;
            ZeroGcAssert.AssertZeroAllocations(
                () =>
                {
                    Volatile.Write(ref s_swiftFramesReceived, 0);
                    emitted = NativeStreamTest(100, cbPtr, new nint(42));
                    if (emitted != 100)
                    {
                        throw new InvalidOperationException("Unexpected frame count.");
                    }
                },
                warmupIterations: 4,
                measuredIterations: 20,
                label: "M6a2SwiftUnmanagedCallersOnlyStream");

            Assert.Equal(100, emitted);
            Assert.Equal(100, Volatile.Read(ref s_swiftFramesReceived));
            Assert.Equal(99, Volatile.Read(ref s_lastSwiftSeq));
            Assert.Equal(new nint(42), Volatile.Read(ref s_lastSwiftUserData));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void DotnetNewRaviaPlugin_HermeticCustomHive_BuildsAndTestsWithZeroWarningsAndZeroMauiControls()
    {
        string repoRoot = FindRepoRoot();
        string templateDir = Path.Combine(repoRoot, "templates", "Ravia.Templates", "content", "ravia-plugin");
        Assert.True(Directory.Exists(templateDir));

        string templateJsonPath = Path.Combine(templateDir, ".template.config", "template.json");
        using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(templateJsonPath)))
        {
            Assert.Equal("raviaplugin", doc.RootElement.GetProperty("shortName").GetString());
            Assert.Equal("RaviaNativePlugin", doc.RootElement.GetProperty("sourceName").GetString());
        }

        string tempBase = OperatingSystem.IsMacOS() && Directory.Exists("/private/tmp")
            ? Environment.GetEnvironmentVariable("RAVIA_RUN_TMP") ?? "/private/tmp"
            : Path.GetTempPath();
        string tempRoot = Path.Combine(tempBase, $"ravia-plugin-tpl-{Guid.NewGuid():N}");
        string hiveDir = Path.Combine(tempRoot, "hive");
        string outDir = Path.Combine(tempRoot, "Acme.Biometrics");
        Directory.CreateDirectory(hiveDir);
        Directory.CreateDirectory(outDir);

        try
        {
            // 1. Install into isolated custom hive (never touches ~/.templateengine).
            (int installExit, string installOut, string installErr) = RunProcess(
                "dotnet",
                ["new", "install", templateDir, "--debug:custom-hive", hiveDir],
                repoRoot);
            Assert.True(installExit == 0, $"dotnet new install failed ({installExit}):\n{installOut}\n{installErr}");

            // 2. Instantiate template with dotted name (Plan §2.4 Example Usage: -n Acme.Biometrics) + --ravia-repo.
            (int createExit, string createOut, string createErr) = RunProcess(
                "dotnet",
                [
                    "new",
                    "raviaplugin",
                    "-n",
                    "Acme.Biometrics",
                    "--package-id",
                    "com.acme.biometrics",
                    "--ravia-repo",
                    repoRoot,
                    "-o",
                    outDir,
                    "--debug:custom-hive",
                    hiveDir,
                ],
                repoRoot);
            Assert.True(createExit == 0, $"dotnet new raviaplugin failed ({createExit}):\n{createOut}\n{createErr}");

            // 3. Verify generated files (dotted project names + dot-stripped identifiers) and zero forbidden references.
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.slnx")));
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.Abstractions", "Acme.Biometrics.Abstractions.csproj")));
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.Abstractions", "IAcmeBiometricsService.cs")));
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.Apple", "Acme.Biometrics.Apple.csproj")));
            Assert.True(Directory.Exists(Path.Combine(outDir, "Acme.Biometrics.Apple", "native", "Sources", "AcmeBiometricsApple")));
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.Apple", "native", "Sources", "AcmeBiometricsApple", "AcmeBiometricsBridge.generated.swift")));
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.Apple", "native", "Sources", "AcmeBiometricsApple", "AcmeBiometricsImpl.swift")));
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.Android", "Acme.Biometrics.Android.csproj")));
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.Android", "native", "src", "main", "kotlin", "dev", "raviaui", "plugin", "AcmeBiometricsFacade.generated.kt")));
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.Android", "native", "src", "main", "kotlin", "dev", "raviaui", "plugin", "DefaultAcmeBiometricsImpl.kt")));
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.Android", "native", "consumer-rules-acme_biometrics.generated.pro")));
            Assert.True(File.Exists(Path.Combine(outDir, "Acme.Biometrics.Tests", "Acme.Biometrics.Tests.csproj")));

            foreach (string file in Directory.EnumerateFiles(outDir, "*.*", SearchOption.AllDirectories))
            {
                string content = File.ReadAllText(file);
                Assert.DoesNotContain("PackageReference Include=\"Microsoft.Maui.Controls", content, StringComparison.Ordinal);
                Assert.DoesNotContain("using Microsoft.Maui.Controls", content, StringComparison.Ordinal);
                Assert.DoesNotContain("androidx.appcompat", content, StringComparison.Ordinal);
                Assert.DoesNotContain("extends AppCompatActivity", content, StringComparison.Ordinal);
                Assert.DoesNotContain(": AppCompatActivity", content, StringComparison.Ordinal);
            }

            // 4. Build & execute generated Abstractions + Tests under TreatWarningsAsErrors=true.
            string testsProj = Path.Combine(outDir, "Acme.Biometrics.Tests", "Acme.Biometrics.Tests.csproj");
            (int testExit, string testOut, string testErr) = RunProcess(
                "dotnet",
                [
                    "test",
                    testsProj,
                    "-p:TreatWarningsAsErrors=true",
                    "-p:RaviaExcludeDesktopNativeLib=true",
                    "-p:NuGetAudit=false",
                    "-p:RestoreIgnoreFailedSources=true",
                    "--verbosity",
                    "minimal",
                ],
                outDir);
            Assert.True(testExit == 0, $"Generated plugin tests failed ({testExit}):\n{testOut}\n{testErr}");
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
