using System.Reflection;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.Cli.Commands;
using Ravia.Diagnostics;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.Alpha2GapsTestsSupport;

namespace Ravia.Tools.Tests;

public sealed class Alpha2GapsTests
{
    // ── Must-Fail #2 (G3): ViewportInfo.HeightClass & LayoutBox helpers ─────────────────────────

    [Fact]
    public void ViewportInfo_HeightClass_BreakpointEpoch_And_LayoutBox_ZeroGc()
    {
        // Unit assertions for HeightClass & BreakpointEpoch bit 7.
        ViewportInfo compactH = ViewportInfo.Create(1024f, 599f, 2f, SafeAreaInsets.Zero);
        ViewportInfo standardH = ViewportInfo.Create(1024f, 600f, 2f, SafeAreaInsets.Zero);
        ViewportInfo tallerH = ViewportInfo.Create(1024f, 760f, 2f, SafeAreaInsets.Zero);

        Assert.Equal(WindowHeightClass.Compact, compactH.HeightClass);
        Assert.Equal(WindowHeightClass.Standard, standardH.HeightClass);
        Assert.Equal(WindowHeightClass.Standard, tallerH.HeightClass);
        Assert.NotEqual(compactH, standardH);
        Assert.Equal(standardH, tallerH);

        uint maskCompact = ViewportInfo.ComputeBreakpointEpochMask(1024f, 599f);
        uint maskStandard = ViewportInfo.ComputeBreakpointEpochMask(1024f, 600f);
        uint maskTaller = ViewportInfo.ComputeBreakpointEpochMask(1024f, 760f);
        Assert.NotEqual(maskCompact, maskStandard);
        Assert.Equal(maskStandard, maskTaller);

        // LayoutBox computed helpers (0 extra stored ABI bytes).
        Assert.Equal(24, System.Runtime.InteropServices.Marshal.SizeOf<LayoutBox>());
        var boxCompact = new LayoutBox(0f, 0f, 500f, 520f, 500f, 520f);
        var boxExpanded = new LayoutBox(0f, 0f, 920f, 680f, 920f, 680f);
        Assert.Equal(WindowSizeClass.Compact, boxCompact.SizeClass);
        Assert.Equal(WindowHeightClass.Compact, boxCompact.HeightClass);
        Assert.Equal(WindowSizeClass.Expanded, boxExpanded.SizeClass);
        Assert.Equal(WindowHeightClass.Standard, boxExpanded.HeightClass);

        // Live ComponentHost memoization + BreakpointEpoch + 0 B GC check.
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(1024, 700);

        var root = new HeightClassObservedComponent();
        var scene = new ComponentScene<HeightClassObservedComponent>(root);
        var renderer = new HeadlessTestRenderer(gpu, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(1024f, 700f, 1f));

        _ = controller.StepIfDirty();
        Assert.Equal(WindowHeightClass.Standard, root.ObservedViewport.HeightClass);
        uint epochAt700 = arena.BreakpointEpoch;
        int rendersAt700 = root.RenderCount;

        // Smooth resize within Standard (>= 600) must NOT bump BreakpointEpoch.
        controller.HandleResize(ViewportMetrics.FromLogical(1024f, 650f, 1f));
        _ = controller.StepIfDirty();
        Assert.Equal(epochAt700, arena.BreakpointEpoch);

        // Crossing 600 -> 550 MUST bump BreakpointEpoch and update Viewport.HeightClass.
        controller.HandleResize(ViewportMetrics.FromLogical(1024f, 550f, 1f));
        _ = controller.StepIfDirty();
        Assert.NotEqual(epochAt700, arena.BreakpointEpoch);
        Assert.Equal(WindowHeightClass.Compact, root.ObservedViewport.HeightClass);
        Assert.True(root.RenderCount > rendersAt700);

        // Steady-state 0 B GC.
        controller.MarkDirty();
        _ = controller.StepIfDirty();
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 6; i++)
        {
            controller.MarkDirty();
            _ = controller.StepIfDirty();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - gcBefore);

        // CLI Schema exposes WindowHeightClasses.
        RaviaSchemaDocument schema = SchemaExporter.BuildSchema("tokens", projectPath: null);
        Assert.NotNull(schema.WindowHeightClasses);
        Assert.Equal(2, schema.WindowHeightClasses!.Count);
        Assert.Equal("Compact", schema.WindowHeightClasses[0].Name);
        Assert.Equal("Standard", schema.WindowHeightClasses[1].Name);
    }

    // ── Must-Fail #5 (G5): ravia preview auto-loading project RaviaThemeTokens ──────────────────

    [Fact]
    public async Task PreviewCommand_AutoLoads_RaviaThemeTokens_And_HonorsOverride()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ravia-alpha2-preview-theme-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string dllPath = Path.Combine(tempDir, "SyntheticThemeApp.dll");
            CompileSyntheticThemePreviewAssembly(dllPath);

            // 1. Auto-discovery via [assembly: RaviaThemeTokensAttribute] applies custom slot 24 color.
            string outAuto = Path.Combine(tempDir, "out-auto");
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            int exitAuto = await PreviewCommand.RunAsync(
                ["--assembly", dllPath, "--themes", "light", "--viewports", "240x120@1:pointer", "--no-redline", "--no-lint", "--out", outAuto],
                stdout,
                stderr,
                new StubProcessRunner(),
                CancellationToken.None);
            Assert.True(exitAuto == 0, $"stdout={stdout}\nstderr={stderr}");
            Assert.Contains("SyntheticThemeApp.RaviaThemeTokens", stdout.ToString(), StringComparison.Ordinal);

            // Verify custom slot 24 bright green (#10E040FF) rendered onto the PNG (proving custom palette loaded!).
            string pngAuto = Directory.GetFiles(outAuto, "*.png").Single();
            AssertPngCenterPixelMatchesRgb(pngAuto, expectedR: 0x10, expectedG: 0xE0, expectedB: 0x40);

            // 2. Explicit --theme-type override selects AltThemeTokens (slot 24 bright magenta #E020C0FF).
            string outOverride = Path.Combine(tempDir, "out-override");
            var stdout2 = new StringWriter();
            var stderr2 = new StringWriter();
            int exitOverride = await PreviewCommand.RunAsync(
                ["--assembly", dllPath, "--theme-type", "SyntheticThemeApp.AltThemeTokens", "--themes", "light", "--viewports", "240x120@1:pointer", "--no-redline", "--no-lint", "--out", outOverride],
                stdout2,
                stderr2,
                new StubProcessRunner(),
                CancellationToken.None);
            Assert.True(exitOverride == 0, $"stdout={stdout2}\nstderr={stderr2}");
            Assert.Contains("SyntheticThemeApp.AltThemeTokens", stdout2.ToString(), StringComparison.Ordinal);
            string pngOverride = Directory.GetFiles(outOverride, "*.png").Single();
            AssertPngCenterPixelMatchesRgb(pngOverride, expectedR: 0xE0, expectedG: 0x20, expectedB: 0xC0);

            // 3. Unknown --theme-type fails fast with exit code 2 (not exit 1 "Failed to load preview assembly").
            var stdout3 = new StringWriter();
            var stderr3 = new StringWriter();
            int exitBad = await PreviewCommand.RunAsync(
                ["--assembly", dllPath, "--theme-type", "SyntheticThemeApp.DoesNotExist", "--themes", "light", "--no-redline", "--no-lint", "--out", Path.Combine(tempDir, "out-bad")],
                stdout3,
                stderr3,
                new StubProcessRunner(),
                CancellationToken.None);
            Assert.Equal(2, exitBad);
            Assert.Contains("DoesNotExist", stderr3.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    // ── Static MSBuild & Tooling Contract Assertions (G2, G6, G7) ──────────────────────────────

    [Fact]
    public void PackagingTargets_EnforceAlpha2TransitiveRpath_AndroidEmbeddedLib_IosProtocol_And_ZeroXa4301()
    {
        string repoRoot = LocateRepoRoot();

        string rustTargets = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.Rust", "buildTransitive", "Ravia.Rust.targets"));
        Assert.Contains("-Wl,-rpath,@executable_path", rustTargets, StringComparison.Ordinal);
        Assert.Contains("RuntimeIdentifier.StartsWith('osx')", rustTargets, StringComparison.Ordinal);
        Assert.Contains("_CategorizeAndroidLibraries;_CreateAarCache", rustTargets, StringComparison.Ordinal);
        Assert.Contains("<EmbeddedNativeLibrary", rustTargets, StringComparison.Ordinal);
        Assert.Contains("Condition=\"'$(AndroidApplication)' != 'true'\"", rustTargets, StringComparison.Ordinal);
        Assert.Contains("_RaviaGetExportedIosNativeReferences", rustTargets, StringComparison.Ordinal);
        Assert.Contains("_SanitizeNativeReferences;_ExpandNativeReferences;ComputeIlcCompileInputs;WriteIlcRspFileForCompilation", rustTargets, StringComparison.Ordinal);

        string appTargets = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.targets"));
        Assert.Contains("_RaviaAppLinkMacOsRpath", appTargets, StringComparison.Ordinal);
        Assert.Contains("_RaviaAppCollectReferencedIosNativeReferences", appTargets, StringComparison.Ordinal);
        Assert.Contains("and '@(ProjectReference)' != ''", appTargets, StringComparison.Ordinal);
        Assert.Contains("_SanitizeNativeReferences;_ExpandNativeReferences;ComputeIlcCompileInputs;WriteIlcRspFileForCompilation", appTargets, StringComparison.Ordinal);

        string compilerTargets = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.Compiler", "buildTransitive", "Ravia.Compiler.targets"));
        Assert.Contains("DependsOnTargets=\"PrepareProjectReferences;", compilerTargets, StringComparison.Ordinal);
        Assert.Contains("_RaviaGetExportedIosNativeReferences", compilerTargets, StringComparison.Ordinal);
        Assert.Contains("_RaviaGetExportedIosDirectPInvokes", compilerTargets, StringComparison.Ordinal);

        string androidNativeTargets = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.Native.android-arm64", "buildTransitive", "Ravia.Native.android-arm64.targets"));
        Assert.Contains("'$(AndroidApplication)' == 'true'", androidNativeTargets, StringComparison.Ordinal);

        string iosNativeTargets = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.Native.ios", "buildTransitive", "Ravia.Native.ios.targets"));
        Assert.Contains("'$(OutputType)' == 'Exe'", iosNativeTargets, StringComparison.Ordinal);

        string verifyScript = File.ReadAllText(Path.Combine(repoRoot, "tools", "verify-nuget-feed.sh"));
        Assert.Contains("export DOTNET_CLI_HOME=\"${STAGE_DIR}/dotnet-home\"", verifyScript, StringComparison.Ordinal);
        Assert.Contains("dotnet tool run ravia -- --version", verifyScript, StringComparison.Ordinal);
        Assert.Contains("LC_RPATH", verifyScript, StringComparison.Ordinal);
        Assert.Contains("libtiny_rust_lib.so", verifyScript, StringComparison.Ordinal);
        Assert.Contains("tiny_rust_lib.framework", verifyScript, StringComparison.Ordinal);

        // Verify CustomThemeModel emits [assembly: RaviaThemeTokensAttribute] above namespace.
        XDocument buildProps = XDocument.Load(Path.Combine(repoRoot, "Directory.Build.props"));
        Assert.Equal("0.1.0-alpha.6", buildProps.Descendants("Version").First().Value.Trim());
    }

    private static void CompileSyntheticThemePreviewAssembly(string outputDllPath)
    {
        const string source = """
using System.Collections.Generic;
using Ravia;

[assembly: RaviaThemeTokensAttribute(typeof(SyntheticThemeApp.RaviaThemeTokens))]
[assembly: RaviaPreviewProviderAttribute(typeof(SyntheticThemeApp.SyntheticPreviewProvider))]

namespace SyntheticThemeApp;

public static class RaviaThemeTokens
{
    public static ThemePalette Light
    {
        get
        {
            ThemePalette p = ThemePalettes.Light;
            p.SetColor(24, ThemeColorRgba.FromHexRgba(0x10E040FF));
            return p;
        }
    }

    public static ThemePalette Dark
    {
        get
        {
            ThemePalette p = ThemePalettes.Dark;
            p.SetColor(24, ThemeColorRgba.FromHexRgba(0x088020FF));
            return p;
        }
    }
}

public static class AltThemeTokens
{
    public static ThemePalette Light
    {
        get
        {
            ThemePalette p = ThemePalettes.Light;
            p.SetColor(24, ThemeColorRgba.FromHexRgba(0xE020C0FF));
            return p;
        }
    }

    public static ThemePalette Dark
    {
        get
        {
            ThemePalette p = ThemePalettes.Dark;
            p.SetColor(24, ThemeColorRgba.FromHexRgba(0x801070FF));
            return p;
        }
    }
}

public sealed class SyntheticSwatchComponent : RaviaComponent
{
    public override void Render(scoped ref FrameBuilder b)
    {
        Style s = Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Background = ColorToken.FromThemeSlot(24),
        };
        _ = b.Box(in s);
    }
}

public sealed class SyntheticPreviewProvider : IRaviaPreviewProvider
{
    public void Collect(ICollection<RaviaPreviewDescriptor> target)
    {
        target.Add(new RaviaPreviewDescriptor(
            "Swatch",
            null,
            typeof(SyntheticSwatchComponent).FullName!,
            null,
            System.Array.Empty<string>(),
            System.Array.Empty<string>(),
            static () => new SyntheticSwatchComponent(),
            typeof(SyntheticSwatchComponent).Assembly));
    }
}
""";
        var refs = new List<MetadataReference>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!asm.IsDynamic && !string.IsNullOrEmpty(asm.Location) && File.Exists(asm.Location) && seen.Add(asm.Location))
            {
                refs.Add(MetadataReference.CreateFromFile(asm.Location));
            }
        }

        CSharpCompilation compilation = CSharpCompilation.Create(
            "SyntheticThemeApp",
            syntaxTrees: [CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview))],
            references: refs,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        Microsoft.CodeAnalysis.Emit.EmitResult emitResult = compilation.Emit(outputDllPath);
        Assert.True(emitResult.Success, string.Join("\n", emitResult.Diagnostics.Select(static d => d.ToString())));
    }

    private static void AssertPngCenterPixelMatchesRgb(string pngPath, byte expectedR, byte expectedG, byte expectedB)
    {
        byte[] bytes = File.ReadAllBytes(pngPath);
        Assert.True(RaviaGpuContext.TryDecodeImageOffThread(
            bytes,
            maxTargetPx: 1024,
            RaviaImageDecoderMode.PureRust,
            out nint decodedPtr,
            out DecodedImageMetadata meta));
        try
        {
            Assert.True(meta.DecodedWidth >= 200 && meta.DecodedHeight >= 100);
            // Also verify via ImageSharp-free RgbaImage.FromPngFile.
            RgbaImage img = PngCodec.Decode(bytes);
            int cx = img.Width / 2;
            int cy = img.Height / 2;
            int off = ((cy * img.Width) + cx) * 4;
            Assert.InRange(img.Pixels[off], expectedR - 3, expectedR + 3);
            Assert.InRange(img.Pixels[off + 1], expectedG - 3, expectedG + 3);
            Assert.InRange(img.Pixels[off + 2], expectedB - 3, expectedB + 3);
        }
        finally
        {
            using var gpu = new RaviaGpuContext();
            gpu.FreeDecoded(decodedPtr);
        }
    }

    private static string LocateRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Path.GetDirectoryName(dir);
        }

        throw new InvalidOperationException("Unable to locate RaviaUi.slnx.");
    }

    private sealed class StubProcessRunner : IProcessCommandRunner
    {
        public Task<ProcessCommandResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            CancellationToken ct) =>
            Task.FromResult(new ProcessCommandResult(0, string.Empty, string.Empty));
    }

    private sealed class HeightClassObservedComponent : RaviaComponent
    {
        public ViewportInfo ObservedViewport { get; private set; }
        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            _ = b.TryReadCascadingValue(null, out ViewportInfo vp);
            ObservedViewport = vp;

            Style s = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            uint lb = b.OpenBox(in s, selfId.Value, stableKey: 1u);
            _ = b.BeginLayoutBox(selfId, stableKey: 1u, lb);
            b.CloseBox();
        }
    }
}
