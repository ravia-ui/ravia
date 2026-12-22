using System.Globalization;
using System.Xml.Linq;
using Ravia.Samples.M15;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// <c>M15f.2 / E8b</c> close-out contract tests verifying <c>0.1.0-alpha.6</c> pre-pack version alignment,
/// negative smoke verification failure (<c>lanes/README.md#m15m19-verification-coverage</c>),
/// Group 8 <c>m15-authoring-canvas</c> parity registration, and clean-feed Section 5b wiring.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneEM15E8bCloseoutTests
{
    private const string ExpectedVersion = "0.1.0-alpha.6";

    // E8b-MF1: Every active version pin (Directory.Build.props, Ravia.App.props, AddCommand, publish-nuget.yml,
    // and all 7 template files) aligns cleanly on 0.1.0-alpha.6 before packing.
    [Fact]
    public void E8b_MF1_VersionContracts_AllBuildCliWorkflowAndTemplatesPinAlpha6()
    {
        string repoRoot = LocateRepoRoot();

        XDocument buildProps = XDocument.Load(Path.Combine(repoRoot, "Directory.Build.props"));
        Assert.Equal(ExpectedVersion, buildProps.Descendants("Version").First().Value.Trim());

        string appProps = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.App", "buildTransitive", "Ravia.App.props"));
        Assert.Contains($">{ExpectedVersion}<", appProps, StringComparison.Ordinal);

        string addCmd = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.Cli", "Commands", "AddCommand.cs"));
        Assert.Contains($"DefaultFallbackVersion = \"{ExpectedVersion}\"", addCmd, StringComparison.Ordinal);

        string workflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "publish-nuget.yml"));
        Assert.Contains($"(e.g. {ExpectedVersion})", workflow, StringComparison.Ordinal);
        Assert.Contains($"default: \"{ExpectedVersion}\"", workflow, StringComparison.Ordinal);

        string[] templateFiles =
        [
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-app", ".template.config", "template.json"),
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-lib", ".template.config", "template.json"),
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-lib", "RaviaComponentLib", "RaviaComponentLib.csproj"),
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-plugin", ".template.config", "template.json"),
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-plugin", "RaviaNativePlugin.Abstractions", "RaviaNativePlugin.Abstractions.csproj"),
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-plugin", "RaviaNativePlugin.Apple", "RaviaNativePlugin.Apple.csproj"),
            Path.Combine("templates", "Ravia.Templates", "content", "ravia-plugin", "RaviaNativePlugin.Android", "RaviaNativePlugin.Android.csproj"),
        ];
        foreach (string rel in templateFiles)
        {
            string text = File.ReadAllText(Path.Combine(repoRoot, rel));
            Assert.Contains(ExpectedVersion, text, StringComparison.Ordinal);
            Assert.DoesNotContain("0.1.0-alpha.5", text, StringComparison.Ordinal);
        }
    }

    // E8b-MF7: Negative smoke verification fails cleanly with an actionable failure reason when an
    // expectation is broken, and passes cleanly on the live 1-arg Render contract.
    [Fact]
    public void E8b_MF7_M15SyncSmokeVerifier_PassesOnValidContract_AndFailsOnBrokenExpectation()
    {
        Assert.True(M15SyncSmokeVerifier.TryVerify(out string? okReason), okReason);
        Assert.Null(okReason);

        Assert.False(M15SyncSmokeVerifier.TryVerify(out string? failReason, injectBrokenExpectation: true));
        Assert.False(string.IsNullOrWhiteSpace(failReason));
        Assert.Contains("SimpleEventSlot", failReason, StringComparison.Ordinal);
    }

    // E8b-MF2 / E8b-MF3 / E8b-MF4: Verify m15-authoring-canvas parity scripts, Section 5b clean-feed
    // helper wiring (<= 1,000 LOC), and Learn migration guide required coverage.
    [Fact]
    public void E8b_CloseoutContracts_WebParityNuGetHelperAndLearnMigrationAreWired()
    {
        string repoRoot = LocateRepoRoot();

        string verifyParitySh = File.ReadAllText(Path.Combine(repoRoot, "tools", "verify-web-parity.sh"));
        Assert.Contains("m15-authoring-canvas", verifyParitySh, StringComparison.Ordinal);

        string parityScenariosMjs = File.ReadAllText(Path.Combine(repoRoot, "tools", "web-e2e", "scenarios", "parity-scenarios.mjs"));
        Assert.Contains("slug: 'm15-authoring-canvas'", parityScenariosMjs, StringComparison.Ordinal);
        Assert.Contains("stepperA=0;stepperB=1;order=102,101;i101=1;i102=0;canvas=1", parityScenariosMjs, StringComparison.Ordinal);

        string verifyFeedPath = Path.Combine(repoRoot, "tools", "verify-nuget-feed.sh");
        string verifyM15Path = Path.Combine(repoRoot, "tools", "verify-nuget-m15-external.sh");
        Assert.True(File.Exists(verifyM15Path));
        Assert.Contains("verify-nuget-m15-external.sh", File.ReadAllText(verifyFeedPath), StringComparison.Ordinal);
        Assert.True(File.ReadAllLines(verifyFeedPath).Length <= 1000, "verify-nuget-feed.sh exceeded 1,000 LOC cap.");
        Assert.True(File.ReadAllLines(verifyM15Path).Length <= 1000, "verify-nuget-m15-external.sh exceeded 1,000 LOC cap.");

        string migrationDoc = File.ReadAllText(Path.Combine(repoRoot, "learn", "src", "content", "docs", "components", "custom-controls-and-migration.md"));
        Assert.Contains("FrameBuilder.OwnerId", migrationDoc, StringComparison.Ordinal);
        Assert.Contains("b.RenderChild", migrationDoc, StringComparison.Ordinal);
        Assert.Contains("child.Render(ref b)", migrationDoc, StringComparison.Ordinal);
        Assert.Contains("M15OwnerIdAndRenderChild", migrationDoc, StringComparison.Ordinal);
    }

    // Regression test for non-generic primitive AppendFormatted overloads on CanvasUtf8InterpolatedStringHandler
    // (eliminating IUtf8SpanFormattable boxing on Mono WASM for CanvasScope.DrawText($"...")).
    [Fact]
    public void E8b_CanvasUtf8InterpolatedStringHandler_PrimitiveOverloadsFormatZeroGc()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var comp = new CanvasPrimitiveFormatComponent();
        ComponentId rootId = host.MountRoot(comp);
        InteractionSnapshot empty = default;

        // Warmup
        for (int i = 0; i < 3; i++)
        {
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(400f, 120f, 1f, in empty, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(400f, 120f, 1f, in empty, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.False(comp.LastTruncated);
        string decoded = System.Text.Encoding.UTF8.GetString(arena.ActiveUtf8Bytes);
        Assert.Contains("i=-7 u=42 l=-99 ul=123 f=1.25 d=3.50 hx=2A", decoded, StringComparison.Ordinal);
    }

    [Fact]
    public void E8b_CanvasUtf8InterpolatedStringHandler_EdgeValuesCultureInvarianceAndOverflowRollback()
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            using var arena = new FrameArena();
            var host = new ComponentHost();
            var comp = new CanvasEdgeAndOverflowComponent();
            ComponentId rootId = host.MountRoot(comp);
            InteractionSnapshot empty = default;

            // 1. Edge values (MinValue/MaxValue/NaN/Infinity + F5/G fallback) under fr-FR culture (must use '.' invariant decimals).
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(400f, 120f, 1f, in empty, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();

            Assert.False(comp.LastTruncated);
            string decoded = System.Text.Encoding.UTF8.GetString(arena.ActiveUtf8Bytes);
            Assert.Contains($"im={int.MinValue} lm={long.MinValue} um={ulong.MaxValue}", decoded, StringComparison.Ordinal);
            Assert.Contains("f2=1.25 d2=3.50 f5=1.12345 dg=2.75 fn=NaN di=Infinity", decoded, StringComparison.Ordinal);

            // 2. UTF-8 slab exhaustion triggers clean rollback (Overflowed == true, Length == 0, c.Truncated == true).
            comp.TriggerOverflow = true;
            host.BeginRenderFrame();
            FrameBuilder fb2 = arena.BeginFrame(400f, 120f, 1f, in empty, host);
            host.RenderRoot(ref fb2, rootId);
            host.PruneUnvisitedChildren();

            Assert.True(comp.LastTruncated);
            Assert.True(comp.ObservedOverflowRollback);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    // Regression test ensuring non-generic float/double CanvasUtf8InterpolatedStringHandler overloads match
    // standard .NET invariant IUtf8SpanFormattable formatting (round-to-even midpoints, negative zero, F0..F4,
    // precision boundaries) with 0 B steady-state GC.
    [Fact]
    public void E8b_CanvasUtf8InterpolatedStringHandler_FloatAndDoubleMatchStandardInvariantFormatting()
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            using var arena = new FrameArena();
            var host = new ComponentHost();
            var comp = new CanvasFloatParityComponent();
            ComponentId rootId = host.MountRoot(comp);
            InteractionSnapshot empty = default;

            // Warmup
            for (int i = 0; i < 3; i++)
            {
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(400f, 120f, 1f, in empty, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10; i++)
            {
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(400f, 120f, 1f, in empty, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0L, allocated);
            Assert.False(comp.LastTruncated);

            string decoded = System.Text.Encoding.UTF8.GetString(arena.ActiveUtf8Bytes);
            string expectedDouble =
                $"d0={FormatViaGeneric(2.5, "F0")} d1={FormatViaGeneric(1.125, "F2")} " +
                $"dn={FormatViaGeneric(-0.001, "F2")} d2={FormatViaGeneric(2.675, "F2")} " +
                $"dz={FormatViaGeneric(-0.0, "F2")} d3={FormatViaGeneric(1.2345, "F3")} " +
                $"d4={FormatViaGeneric(0.00005, "F4")} de={FormatViaGeneric(double.Epsilon, "R")}";
            string expectedFloat =
                $"f0={FormatViaGeneric(2.5f, "F0")} f1={FormatViaGeneric(1.125f, "F2")} " +
                $"fn={FormatViaGeneric(-0.001f, "F2")} fz={FormatViaGeneric(-0.0f, "F2")} " +
                $"f3={FormatViaGeneric(3.1415f, "F3")} f4={FormatViaGeneric(0.12345f, "F4")} " +
                $"fm={FormatViaGeneric(float.MaxValue, "G")}";

            Assert.Contains(expectedDouble, decoded, StringComparison.Ordinal);
            Assert.Contains(expectedFloat, decoded, StringComparison.Ordinal);
            Assert.Contains("d0=2 d1=1.12 dn=-0.00 d2=2.67 dz=-0.00", decoded, StringComparison.Ordinal);
            Assert.Contains("f0=2 f1=1.12 fn=-0.00 fz=-0.00", decoded, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    private static string FormatViaGeneric<T>(T value, string format)
        where T : IUtf8SpanFormattable
    {
        Span<byte> buf = stackalloc byte[64];
        Assert.True(value.TryFormat(buf, out int written, format, CultureInfo.InvariantCulture));
        return System.Text.Encoding.UTF8.GetString(buf[..written]);
    }

    private sealed class CanvasFloatParityComponent : RaviaComponent
    {
        public bool LastTruncated { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            Style cs = Style.Default with { Width = Dimension.Px(360f), Height = Dimension.Px(80f) };
            double d0 = 2.5, d1 = 1.125, dn = -0.001, d2 = 2.675, dz = -0.0, d3 = 1.2345, d4 = 0.00005, de = double.Epsilon;
            float f0 = 2.5f, f1 = 1.125f, fn = -0.001f, fz = -0.0f, f3 = 3.1415f, f4 = 0.12345f, fm = float.MaxValue;

            var c = b.Canvas(in cs, InteractionMode.None, key: 1u);
            try
            {
                c.DrawText(4f, 4f, 340f, 12f, ColorToken.FromTheme(ThemeColorId.TextPrimary), $"d0={d0:F0} d1={d1:F2} dn={dn:F2} d2={d2:F2} dz={dz:F2} d3={d3:F3} d4={d4:F4} de={de:R}");
                c.DrawText(4f, 20f, 340f, 12f, ColorToken.FromTheme(ThemeColorId.TextPrimary), $"f0={f0:F0} f1={f1:F2} fn={fn:F2} fz={fz:F2} f3={f3:F3} f4={f4:F4} fm={fm:G}");
                LastTruncated = c.Truncated;
            }
            finally
            {
                c.Dispose();
            }
        }
    }

    private sealed class CanvasEdgeAndOverflowComponent : RaviaComponent
    {
        public bool TriggerOverflow { get; set; }
        public bool LastTruncated { get; private set; }
        public bool ObservedOverflowRollback { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default);
            try
            {
                if (TriggerOverflow)
                {
                    // Fill UTF-8 slab so fewer than 16 bytes remain, forcing primitive AppendFormatted overflow rollback.
                    byte[] filler = new byte[32768];
                    filler.AsSpan().Fill((byte)'x');
                    while (b.RemainingCanvasBudget.RemainingUtf8Bytes > 8u)
                    {
                        uint beforeRem = b.RemainingCanvasBudget.RemainingUtf8Bytes;
                        int chunk = (int)Math.Min((uint)filler.Length, beforeRem - 8u);
                        _ = b.Text(Style.Default, filler.AsSpan(0, chunk));
                        if (b.RemainingCanvasBudget.RemainingUtf8Bytes == beforeRem)
                        {
                            break;
                        }
                    }
                }

                Style cs = Style.Default with { Width = Dimension.Px(360f), Height = Dimension.Px(60f) };
                uint utf8Before = b.RemainingCanvasBudget.RemainingUtf8Bytes;
                var c = b.Canvas(in cs, InteractionMode.None, key: 1u);
                try
                {
                    if (!TriggerOverflow)
                    {
                        int im = int.MinValue;
                        long lm = long.MinValue;
                        ulong um = ulong.MaxValue;
                        float f2 = 1.25f;
                        double d2 = 3.5;
                        float f5 = 1.12345f;
                        double dg = 2.75;
                        float fn = float.NaN;
                        double di = double.PositiveInfinity;
                        c.DrawText(4f, 4f, 340f, 12f, ColorToken.FromTheme(ThemeColorId.TextPrimary), $"im={im} lm={lm} um={um}");
                        c.DrawText(4f, 20f, 340f, 12f, ColorToken.FromTheme(ThemeColorId.TextPrimary), $"f2={f2:F2} d2={d2:F2} f5={f5:F5} dg={dg:G} fn={fn} di={di}");
                    }
                    else
                    {
                        long big = long.MinValue;
                        c.DrawText(4f, 4f, 340f, 12f, ColorToken.FromTheme(ThemeColorId.TextPrimary), $"x={big}");
                        ObservedOverflowRollback = utf8Before <= 8u && c.RemainingBudget.RemainingUtf8Bytes == utf8Before;
                    }

                    LastTruncated = c.Truncated;
                }
                finally
                {
                    c.Dispose();
                }
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    private sealed class CanvasPrimitiveFormatComponent : RaviaComponent
    {
        public bool LastTruncated { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            Style cs = Style.Default with { Width = Dimension.Px(360f), Height = Dimension.Px(60f) };
            int iv = -7;
            uint uv = 42u;
            long lv = -99L;
            ulong ulv = 123UL;
            float fv = 1.25f;
            double dv = 3.5;

            var c = b.Canvas(in cs, InteractionMode.None, key: 1u);
            try
            {
                c.DrawText(
                    4f,
                    4f,
                    340f,
                    12f,
                    ColorToken.FromTheme(ThemeColorId.TextPrimary),
                    $"i={iv} u={uv} l={lv} ul={ulv} f={fv:F2} d={dv:F2} hx={uv:X}");
                LastTruncated = c.Truncated;
            }
            finally
            {
                c.Dispose();
            }
        }
    }

    private static string LocateRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate RaviaUi.slnx ancestor.");
    }
}
