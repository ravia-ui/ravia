using Ravia.Gpu;
using Ravia.Tests;
using Xunit;
using Xunit.Abstractions;

namespace Ravia.Controls.Rendering.Tests;

/// <summary>
/// Verifies normal CoreCLR dynamic loading (with zero custom <c>DllImportResolver</c>) of
/// <c>ravia_native</c> inside the <c>Ravia.Controls.Rendering.Tests</c> process.
/// </summary>
public sealed class ControlsRenderingNativeIdentityTests(ITestOutputHelper output)
{
    [Fact]
    public void NormalLoader_ResolvesStagedUnifiedEngineInsideOutputDirectory()
    {
        // Trigger a real P/Invoke through RaviaGpuContext so CoreCLR binds ravia_native normally.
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
        Assert.Equal(160f, arena.ActiveLayoutBoxes[(int)root].Width, precision: 2);

        RaviaNativeRendererCapabilities caps = RaviaSoftwareRenderer.QueryNativeCapabilities();
        Assert.True(caps.IsSoftwareCompiled, "Unified ravia_native must report SoftwareCompiled=true.");

        string loadedPath = NativeLibraryIdentity.ResolveNormalLoadedCanonicalPath();
        Assert.True(File.Exists(loadedPath), $"OS-resolved native library path does not exist: {loadedPath}");
        string loadedSha256 = NativeLibraryIdentity.ComputeSha256Hex(loadedPath);

        Assert.True(
            NativeLibraryIdentity.HasNormalExport("ravia_context_create"),
            "Loaded ravia_native must export ravia_context_create.");
        Assert.True(
            NativeLibraryIdentity.HasNormalExport("ravia_three_renderer_create"),
            "Unified ravia_native must export ravia_three_renderer_create.");

        string canonicalBaseDir = NativeLibraryIdentity.CanonicalizePath(AppContext.BaseDirectory);
        string baseDirPrefix = canonicalBaseDir.EndsWith(Path.DirectorySeparatorChar)
            ? canonicalBaseDir
            : canonicalBaseDir + Path.DirectorySeparatorChar;
        StringComparison pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        Assert.True(
            loadedPath.StartsWith(baseDirPrefix, pathComparison),
            $"Loaded native library '{loadedPath}' must reside inside test output directory '{canonicalBaseDir}'.");

        string stagedPath = NativeLibraryIdentity.CanonicalizePath(
            Path.Combine(AppContext.BaseDirectory, NativeLibraryIdentity.PlatformDynamicLibraryFileName));
        string sourcePath = loadedPath;
        string sourceSha256 = loadedSha256;
        if (File.Exists(stagedPath))
        {
            string stagedSha256 = NativeLibraryIdentity.ComputeSha256Hex(stagedPath);
            Assert.Equal(stagedPath, loadedPath);
            Assert.Equal(stagedSha256, loadedSha256);
            sourcePath = stagedPath;
            sourceSha256 = stagedSha256;
        }

        string? expectedPathRaw = Environment.GetEnvironmentVariable(NativeLibraryIdentity.ExpectedNativePathEnv);
        if (!string.IsNullOrWhiteSpace(expectedPathRaw))
        {
            sourcePath = NativeLibraryIdentity.CanonicalizePath(expectedPathRaw.Trim());
            Assert.True(File.Exists(sourcePath), $"Expected authoritative native library not found: {sourcePath}");
            sourceSha256 = NativeLibraryIdentity.ComputeSha256Hex(sourcePath);
        }

        string? expectedShaRaw = Environment.GetEnvironmentVariable(NativeLibraryIdentity.ExpectedNativeSha256Env);
        if (!string.IsNullOrWhiteSpace(expectedShaRaw))
        {
            sourceSha256 = expectedShaRaw.Trim().ToLowerInvariant();
        }

        string identityLine = NativeLibraryIdentity.FormatIdentityLine(loadedPath, loadedSha256, sourcePath, sourceSha256);
        output.WriteLine(identityLine);
        Console.WriteLine(identityLine);

        if (!string.IsNullOrWhiteSpace(expectedPathRaw))
        {
            Assert.Equal(NativeLibraryIdentity.ComputeSha256Hex(sourcePath), loadedSha256);
        }

        if (!string.IsNullOrWhiteSpace(expectedShaRaw))
        {
            Assert.Equal(expectedShaRaw.Trim().ToLowerInvariant(), loadedSha256);
        }
    }
}
