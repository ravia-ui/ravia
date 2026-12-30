using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Ravia.Gpu;
using Xunit;
using Xunit.Abstractions;

namespace Ravia.Engine.Tests;

[Collection("EngineHeadlessAndZeroGc")]
public sealed unsafe class EngineNativeLibraryProbeTests(ITestOutputHelper output)
{
    private const string ExpectedPathEnv = "RAVIA_ENGINE_PROBE_EXPECTED_PATH";
    private const string ExpectedSha256Env = "RAVIA_ENGINE_PROBE_EXPECTED_SHA256";
    private const string ExpectedFlavorEnv = "RAVIA_ENGINE_PROBE_EXPECTED_FLAVOR";
    private const string ExpectedRootWidthEnv = "RAVIA_ENGINE_PROBE_EXPECT_ROOT_WIDTH";

    [Fact]
    public void EngineConsumer_LoadedNativeLibrary_MatchesExpectedPathDigestAndFlavor()
    {
        // Trigger real P/Invoke through Ravia.Gpu.NativeMethods so CoreCLR binds ravia_native.
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();

        FrameBuilder fb = arena.BeginFrame(300f, 120f, 1f);
        uint root = fb.OpenRow(Style.Default with
        {
            Width = Dimension.Px(160f),
            Height = Dimension.Px(40f),
        });
        fb.CloseRow();
        ctx.ComputeLayout(arena);
        float solvedWidth = arena.ActiveLayoutBoxes[(int)root].Width;

        string loadedPath = EngineProbeLibraryLoader.ResolveLoadedLibraryCanonicalPath();
        Assert.True(File.Exists(loadedPath), $"OS-resolved native library path does not exist: {loadedPath}");
        string loadedSha256 = EngineProbeLibraryLoader.ComputeSha256Hex(loadedPath);

        RaviaNativeRendererCapabilities caps = default;
        Assert.Equal(RaviaStatus.Ok, NativeMethods.RendererQueryCapabilities(&caps));
        bool softwareCompiled = caps.Flags.HasFlag(RaviaNativeRendererCapabilityFlags.SoftwareCompiled);
        bool threeExported = EngineProbeLibraryLoader.HasExport("ravia_three_context_create");
        string detectedFlavor = threeExported
            ? "three"
            : (softwareCompiled ? "default" : "no-software");

        string probeJson = SerializeProbeJson(
            loadedPath,
            loadedSha256,
            detectedFlavor,
            softwareCompiled,
            threeExported,
            solvedWidth);
        string probeLine = "[engine-probe] " + probeJson;
        output.WriteLine(probeLine);
        Console.WriteLine(probeLine);

        string? expectedPath = Environment.GetEnvironmentVariable(ExpectedPathEnv);
        if (!string.IsNullOrWhiteSpace(expectedPath))
        {
            string expectedCanonical = EngineProbeLibraryLoader.CanonicalizePath(expectedPath.Trim());
            Assert.Equal(expectedCanonical, loadedPath);
        }

        string? expectedSha = Environment.GetEnvironmentVariable(ExpectedSha256Env);
        if (!string.IsNullOrWhiteSpace(expectedSha))
        {
            Assert.Equal(expectedSha.Trim().ToLowerInvariant(), loadedSha256);
        }

        string? expectedFlavor = Environment.GetEnvironmentVariable(ExpectedFlavorEnv);
        if (!string.IsNullOrWhiteSpace(expectedFlavor))
        {
            Assert.Equal(expectedFlavor.Trim().ToLowerInvariant(), detectedFlavor);
        }

        string? expectedWidthRaw = Environment.GetEnvironmentVariable(ExpectedRootWidthEnv);
        if (!string.IsNullOrWhiteSpace(expectedWidthRaw))
        {
            float expectedWidth = float.Parse(expectedWidthRaw.Trim(), CultureInfo.InvariantCulture);
            Assert.Equal(expectedWidth, solvedWidth, precision: 2);
        }
        else
        {
            Assert.Equal(160f, solvedWidth, precision: 2);
        }
    }

    [Fact]
    public void EngineConsumer_LiveProcessLibrarySwap_IsRefused()
    {
        // Ensure the library handle is bound first and record its actual handle, OS-resolved path, and configured path.
        nint originalHandle = EngineProbeLibraryLoader.GetLoadedLibraryHandle();
        string originalPath = EngineProbeLibraryLoader.ResolveLoadedLibraryCanonicalPath();
        string? originalConfiguredPath = EngineProbeLibraryLoader.ConfiguredProbePath;
        Assert.NotEqual(nint.Zero, originalHandle);

        // Attempting to configure a second library path after load must be refused and leave handle, path & config unchanged.
        string fakePath = Path.Combine(Path.GetTempPath(), "fake-libravia_native.dylib");
        bool reconfigured = EngineProbeLibraryLoader.TryConfigureProbePath(fakePath, out string reason);
        Assert.False(reconfigured);
        Assert.Contains("Refusing live-process native library swap", reason, StringComparison.Ordinal);
        Assert.Equal(originalHandle, EngineProbeLibraryLoader.GetLoadedLibraryHandle());
        Assert.Equal(originalPath, EngineProbeLibraryLoader.ResolveLoadedLibraryCanonicalPath());
        Assert.Equal(originalConfiguredPath, EngineProbeLibraryLoader.ConfiguredProbePath);

        // Attempting to re-run Initialize() with a changed RAVIA_ENGINE_PROBE_LIB_PATH must not alter the active binding or state.
        string? priorEnv = Environment.GetEnvironmentVariable("RAVIA_ENGINE_PROBE_LIB_PATH");
        try
        {
            Environment.SetEnvironmentVariable("RAVIA_ENGINE_PROBE_LIB_PATH", fakePath);
            EngineProbeLibraryLoader.Initialize();
            Assert.Equal(originalHandle, EngineProbeLibraryLoader.GetLoadedLibraryHandle());
            Assert.Equal(originalPath, EngineProbeLibraryLoader.ResolveLoadedLibraryCanonicalPath());
            Assert.Equal(originalConfiguredPath, EngineProbeLibraryLoader.ConfiguredProbePath);
        }
        finally
        {
            Environment.SetEnvironmentVariable("RAVIA_ENGINE_PROBE_LIB_PATH", priorEnv);
        }

        // CoreCLR also forbids replacing the assembly's DllImportResolver after one is active.
        if (EngineProbeLibraryLoader.ConfiguredProbePath is not null)
        {
            Assert.Throws<InvalidOperationException>(() =>
                NativeLibrary.SetDllImportResolver(typeof(RaviaGpuContext).Assembly, static (_, _, _) => nint.Zero));
        }
    }

    private static string SerializeProbeJson(
        string loadedPath,
        string loadedSha256,
        string flavor,
        bool softwareCompiled,
        bool threeExported,
        float solvedRootWidth)
    {
        using var ms = new MemoryStream(256);
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            writer.WriteString("loaded_path", loadedPath);
            writer.WriteString("loaded_sha256", loadedSha256);
            writer.WriteString("flavor", flavor);
            writer.WriteString("software_compiled", softwareCompiled ? "True" : "False");
            writer.WriteString("three_exported", threeExported ? "True" : "False");
            writer.WriteString("solved_root_width", solvedRootWidth.ToString("F2", CultureInfo.InvariantCulture));
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }
}
