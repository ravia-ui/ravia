using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Ravia.Gpu;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneAW2BidiRtlBordersTests
{
    private sealed class RtlShowcaseTestComponent : RaviaComponent
    {
        public TextDirection ActiveDirection { get; set; } = TextDirection.Rtl;
        public bool HighlightBorder { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                GapRow = 10f,
                Padding = Edges.All(16f),
                Width = Dimension.Px(480f),
                Height = Dimension.Px(320f),
                Background = ColorToken.FromRgba(10, 12, 18, 255),
            };
            _ = b.OpenCol(in root, selfId.Value, 1u);

            using (DirectionScope dirScope = b.PushDirection(ActiveDirection))
            {
                _ = dirScope;
                // RTL Row mirroring: item 1 sits on visual right in RTL, visual left in LTR.
                Style rowStyle = Style.Default with
                {
                    Direction = FlexDirection.Row,
                    Width = Dimension.Px(440f),
                    Height = Dimension.Px(36f),
                    GapColumn = 8f,
                    JustifyContent = JustifyContent.SpaceBetween,
                };
                _ = b.OpenRow(in rowStyle, selfId.Value, 2u);

                Style itemStyle = Style.Default with
                {
                    Width = Dimension.Px(110f),
                    Height = Dimension.Px(32f),
                    Background = ColorToken.FromRgba(30, 41, 59, 255),
                    Padding = Edges.All(4f),
                };
                _ = b.OpenBox(in itemStyle, selfId.Value, 10u);
                Style labelStyle = Style.Default with
                {
                    FontSize = 14f,
                    TextColor = ColorToken.FromRgba(248, 250, 252, 255),
                };
                _ = b.Text(in labelStyle, "1 · البداية"u8, selfId.Value, 11u);
                b.CloseBox();

                _ = b.OpenBox(in itemStyle, selfId.Value, 20u);
                _ = b.Text(in labelStyle, "2 · Middle"u8, selfId.Value, 21u);
                b.CloseBox();

                _ = b.OpenBox(in itemStyle, selfId.Value, 30u);
                _ = b.Text(in labelStyle, "3 · النهاية"u8, selfId.Value, 31u);
                b.CloseBox();

                b.CloseRow();

                // Mixed Arabic/Hebrew + Latin BiDi paragraph
                Style bidiTextStyle = Style.Default with
                {
                    FontSize = 16f,
                    Width = Dimension.Px(440f),
                    TextColor = ColorToken.FromRgba(248, 250, 252, 255),
                };
                _ = b.Text(in bidiTextStyle, "مرحباً Ravia UI 2026 · שלום עולם"u8, selfId.Value, 40u);

                // Per-side border card: bottom-only red border + left-only rounded crescent + asymmetric elliptical
                Style borderCardBase = Style.Default with
                {
                    Width = Dimension.Px(120f),
                    Height = Dimension.Px(50f),
                    Background = ColorToken.FromRgba(20, 40, 200, 255),
                    BorderColor = HighlightBorder
                        ? ColorToken.FromRgba(34, 197, 94, 255)
                        : ColorToken.FromRgba(240, 20, 20, 255),
                };
                StyleOverride bottomBorder = StyleOverride.Empty.WithBorderBottom(4f);
                uint bCardIdx = b.OpenBox(in borderCardBase, selfId.Value, 50u);
                b.ApplyStyleOverrideLayout(bCardIdx, in bottomBorder);
                b.CloseBox();

                Style crescentBase = borderCardBase with
                {
                    BorderRadius = Corners.All(12f),
                };
                StyleOverride leftBorder = StyleOverride.Empty.WithBorderLeft(4f);
                uint cCardIdx = b.OpenBox(in crescentBase, selfId.Value, 60u);
                b.ApplyStyleOverrideLayout(cCardIdx, in leftBorder);
                b.CloseBox();

                Style ellBase = borderCardBase with
                {
                    BorderRadius = Corners.All(16f),
                    BorderColor = ColorToken.FromRgba(240, 20, 20, 140),
                };
                StyleOverride asymBorder = StyleOverride.Empty.WithBorderTop(2f).WithBorderLeft(6f);
                uint eCardIdx = b.OpenBox(in ellBase, selfId.Value, 70u);
                b.ApplyStyleOverrideLayout(eCardIdx, in asymBorder);
                b.CloseBox();
            }

            b.CloseCol();
        }
    }

    [Fact]
    public void ITextMetricsProvider_BidiOverloads_CaretHitTestAndDisjointSelection()
    {
        using var ctx = new RaviaGpuContext();
        ITextMetricsProvider provider = ctx;

        // 1. Pure RTL caret: byte 0 does NOT short-circuit to 0f (sits at visual right > 0), byte len sits at ~0.
        ReadOnlySpan<byte> rtl = "مرحبا"u8;
        float rtlStartX = provider.MeasureCaretX(rtl, byteIndex: 0, 16f, 22f, 400, 2f, TextDirection.Rtl);
        float rtlEndX = provider.MeasureCaretX(rtl, byteIndex: rtl.Length, 16f, 22f, 400, 2f, TextDirection.Rtl);
        Assert.True(rtlStartX > 10f, $"RTL byteIndex=0 must sit at visual right (>10), got {rtlStartX}");
        Assert.True(rtlEndX <= 0.5f, $"RTL byteIndex=len must sit at visual left (~0), got {rtlEndX}");
        Assert.True(rtlStartX > rtlEndX);

        // 2. LTR paragraph starting with RTL word ("مرحبا Hello"): byteIndex=0 sits at x > 0!
        ReadOnlySpan<byte> rtlLeadLtr = "مرحبا Hello"u8;
        float ltrLeadingRtlX = provider.MeasureCaretX(rtlLeadLtr, byteIndex: 0, 16f, 22f, 400, 2f, TextDirection.Ltr);
        Assert.True(ltrLeadingRtlX > 5f, $"byteIndex=0 of 'مرحبا Hello' under Ltr must NOT short-circuit to 0f, got {ltrLeadingRtlX}");

        // 3. Single-line HitTestX in RTL: x=0 hits visual left (byte len), x > width hits visual right (byte 0).
        int hitLeft = provider.HitTestX(rtl, logicalX: 0f, 16f, 22f, 400, 2f, TextDirection.Rtl);
        int hitRight = provider.HitTestX(rtl, logicalX: rtlStartX + 10f, 16f, 22f, 400, 2f, TextDirection.Rtl);
        Assert.Equal(rtl.Length, hitLeft);
        Assert.Equal(0, hitRight);

        // 4. Multi-line BiDi caret, hit-test, and selection (including empty RTL line right-alignment).
        MultilineCaretMetrics emptyRtlCaret = provider.MeasureMultilineCaret(
            ReadOnlySpan<byte>.Empty,
            byteIndex: 0,
            maxWidthLogical: 300f,
            fontSize: 16f,
            lineHeight: 22f,
            fontWeight: 400,
            dpiScale: 1f,
            TextDirection.Rtl);
        Assert.InRange(emptyRtlCaret.X, 299f, 301f);

        ReadOnlySpan<byte> mixed = "Hello مرحبا World"u8;
        MultilineCaretMetrics multiStart = provider.MeasureMultilineCaret(
            rtl, 0, 300f, 16f, 22f, 400, 1f, TextDirection.Rtl);
        Assert.InRange(multiStart.X, 298f, 301f);
        int multiHitRight = provider.HitTestMultiline(rtl, 299f, 10f, 300f, 16f, 22f, 400, 1f, TextDirection.Rtl);
        Assert.Equal(0, multiHitRight);

        Span<SelectionRect> multiSel = stackalloc SelectionRect[8];
        int multiCount = provider.MeasureMultilineSelectionRects(
            mixed, 3, 10, 400f, 16f, 22f, 400, 2f, TextDirection.Ltr, multiSel);
        Assert.Equal(2, multiCount);
        Assert.True(multiSel[1].X > multiSel[0].X + multiSel[0].Width + 2f);

        // 5. Extended MeasureSelectionExt & HitTestTextExt with disjoint BiDi selection + RTL RichText clickable link!
        Span<SelectionRect> extRects = stackalloc SelectionRect[8];
        int extCount = provider.MeasureSelectionExt(
            mixed,
            in NodeExt.Default,
            hasExt: false,
            ReadOnlySpan<RichTextSpan>.Empty,
            startByte: 3,
            endByte: 10,
            maxWidthLogical: 400f,
            fontSize: 16f,
            lineHeight: 22f,
            fontWeight: 400,
            noWrap: true,
            dpiScale: 2f,
            osTextScale: 1f,
            in NodeLayoutExt.Default,
            ambientRtl: false,
            extRects);
        Assert.Equal(2, extCount);
        Assert.True(MathF.Abs(extRects[0].Y - extRects[1].Y) < 0.5f);
        Assert.True(extRects[1].X > extRects[0].X + extRects[0].Width + 2f);

        // RTL RichText clickable link hit-test after L2 visual reordering
        byte[] richBytes = Encoding.UTF8.GetBytes("مرحبا docs عالم");
        int docsOffset = Encoding.UTF8.GetByteCount("مرحبا ");
        RichTextSpan[] spans =
        [
            new RichTextSpan
            {
                ByteStart = (uint)docsOffset,
                ByteLength = 4u,
                Color = ColorToken.FromTheme(ThemeColorId.Accent),
                LinkId = 77,
            },
        ];
        NodeLayoutExt rtlLayoutExt = new() { TextDirection = TextDirection.Rtl };
        Span<SelectionRect> linkRects = stackalloc SelectionRect[4];
        int linkRectCount = provider.MeasureSelectionExt(
            richBytes,
            in NodeExt.Default,
            hasExt: false,
            spans,
            docsOffset,
            docsOffset + 4,
            maxWidthLogical: 300f,
            fontSize: 16f,
            lineHeight: 22f,
            fontWeight: 400,
            noWrap: true,
            dpiScale: 1f,
            osTextScale: 1f,
            in rtlLayoutExt,
            ambientRtl: true,
            linkRects);
        Assert.Equal(1, linkRectCount);

        TextHitTestExtResult linkHit = provider.HitTestTextExt(
            richBytes,
            in NodeExt.Default,
            hasExt: false,
            spans,
            logicalX: linkRects[0].X + (linkRects[0].Width * 0.5f),
            logicalY: 10f,
            maxWidthLogical: 300f,
            fontSize: 16f,
            lineHeight: 22f,
            fontWeight: 400,
            noWrap: true,
            dpiScale: 1f,
            osTextScale: 1f,
            in rtlLayoutExt,
            ambientRtl: true);
        Assert.Equal(0, linkHit.SpanIndex);
        Assert.Equal((ushort)77, linkHit.LinkId);

        // 6. TestFontTextMetricsProvider parity: RTL multiline caret matches RaviaGpuContext
        ushort goldenId = RaviaGoldenFont.EnsureRegistered();
        var testProvider = new TestFontTextMetricsProvider(ctx, goldenId);
        MultilineCaretMetrics testCaret = testProvider.MeasureMultilineCaret(
            rtl, 0, 300f, 16f, 22f, 400, 1f, TextDirection.Rtl);
        Assert.InRange(testCaret.X, 298f, 301f);
    }

    [Fact]
    public void SteadyState_RtlBidiAndPerSideBorders_ZeroGcAllocations()
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var renderer = new RaviaHeadlessRenderer(480, 320);
        var rootComp = new RtlShowcaseTestComponent { ActiveDirection = TextDirection.Rtl };
        var rootId = new ComponentId(1, 1);
        ThemePalette palette = ThemePalettes.Dark;
        byte[] rgba = new byte[480 * 320 * 4];
        byte[] mixed = Encoding.UTF8.GetBytes("Hello مرحبا World");
        byte[] rtl = Encoding.UTF8.GetBytes("مرحبا");
        SelectionRect[] selBuf = new SelectionRect[8];
        NodeLayoutExt rtlExt = new() { TextDirection = TextDirection.Rtl };
        ITextMetricsProvider metrics = ctx;

        void RenderAndQueryOnce()
        {
            FrameBuilder b = arena.BeginFrame(480f, 320f, 1f);
            b.RenderOwned(rootComp, rootId);
            _ = renderer.RenderFrame(ctx, arena, in palette, rgba);

            _ = metrics.MeasureCaretX(rtl, 0, 16f, 22f, 400, 1f, TextDirection.Rtl);
            _ = metrics.HitTestX(rtl, 10f, 16f, 22f, 400, 1f, TextDirection.Rtl);
            _ = metrics.MeasureMultilineCaret(rtl, 0, 300f, 16f, 22f, 400, 1f, TextDirection.Rtl);
            _ = metrics.HitTestMultiline(rtl, 280f, 10f, 300f, 16f, 22f, 400, 1f, TextDirection.Rtl);
            _ = metrics.MeasureMultilineSelectionRects(mixed, 3, 10, 400f, 16f, 22f, 400, 1f, TextDirection.Ltr, selBuf);
            _ = metrics.HitTestTextExt(mixed, in NodeExt.Default, false, ReadOnlySpan<RichTextSpan>.Empty, 20f, 10f, 400f, 16f, 22f, 400, true, 1f, 1f, in rtlExt, true);
            _ = metrics.MeasureSelectionExt(mixed, in NodeExt.Default, false, ReadOnlySpan<RichTextSpan>.Empty, 3, 10, 400f, 16f, 22f, 400, true, 1f, 1f, in NodeLayoutExt.Default, false, selBuf);
        }

        // Warm-up frames + all 7 BiDi ITextMetricsProvider overloads (triggers lazy OS font fallback once).
        for (int i = 0; i < 3; i++)
        {
            RenderAndQueryOnce();
        }

        ulong solvesBeforeVisualOnly = ctx.LayoutSolveCount;
        // Visual-only border color change MUST hit LayoutCache (0 new Taffy solves!).
        rootComp.HighlightBorder = true;
        RenderAndQueryOnce();
        Assert.Equal(solvesBeforeVisualOnly, ctx.LayoutSolveCount);

        // Steady-state 0 B managed GC allocation assertion across full pipeline + all 7 BiDi overloads!
        ZeroGcAssert.AssertZeroAllocations(RenderAndQueryOnce, warmupIterations: 2, measuredIterations: 10, label: "LaneAW2SteadyState");
    }

    [Fact]
    public void M2aShowcase_RendersRtlAndBorders_AndSmokeCheckPasses()
    {
        // 1. Locate (or build) the real samples/Ravia.Samples.M2a assembly without touching Ravia.Tests.csproj.
        string m2aDll = EnsureBuiltM2aAssembly();
        Assembly m2aAsm = AssemblyLoadContext.Default.LoadFromAssemblyPath(m2aDll);
        Type panelType = m2aAsm.GetType("Ravia.Samples.M2a.BidiShowcasePanel", throwOnError: true)!;
        Type appType = m2aAsm.GetType("Ravia.Samples.M2a.App", throwOnError: true)!;
        MethodInfo setDirection = panelType.GetMethod("SetDirection", [typeof(TextDirection)])!;
        MethodInfo showBidiShowcase = appType.GetMethod("ShowBidiShowcase", BindingFlags.Instance | BindingFlags.NonPublic)!;

        // 2. Render REAL Ravia.Samples.M2a.BidiShowcasePanel in LTR, RTL, and Auto modes headlessly.
        var panel = (RaviaComponent)Activator.CreateInstance(panelType)!;
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var renderer = new RaviaHeadlessRenderer(960, 640);
        ThemePalette palette = ThemePalettes.Dark;
        byte[] rgba = new byte[960 * 640 * 4];

        var panelHost = new ComponentHost();
        ComponentId panelRootId = panelHost.MountRoot(panel);
        float ltrFirstBadgeX = -1f;
        float rtlFirstBadgeX = -1f;

        foreach (TextDirection dir in new[] { TextDirection.Ltr, TextDirection.Rtl, TextDirection.Auto })
        {
            _ = setDirection.Invoke(panel, [dir]);
            RenderMountedRoot(panelHost, panel, panelRootId, arena, 960f, 640f);
            RaviaRenderStats stats = renderer.RenderFrame(ctx, arena, in palette, rgba);

            Assert.True(stats.GlyphCount > 60, $"Expected rich Arabic/Hebrew/Latin glyphs in real BidiShowcasePanel ({dir}), got {stats.GlyphCount}");
            Assert.True(stats.DrawCalls >= 1);

            // Verify Row badges ("1 · البداية" vs "3 · النهاية") mirror horizontally in RTL vs LTR,
            // and verify vertical stacking inside per-side border gallery cards (flex-col regression check).
            LayoutBox badge1 = FindTextBox(arena, "1 · البداية");
            LayoutBox badge3 = FindTextBox(arena, "3 · النهاية");
            LayoutBox borderTitle = FindTextBox(arena, "border-b-4");
            LayoutBox borderSubtitle = FindTextBox(arena, "Zero bleed on top/left/right");
            LayoutBox crescentTitle = FindTextBox(arena, "border-l-4 rounded-lg");
            LayoutBox crescentSubtitle = FindTextBox(arena, "CSS L3 curved crescent");
            LayoutBox popoverButton = FindTextBox(arena, "Logical Popover");

            Assert.True(borderSubtitle.Y > borderTitle.Y + 4f, $"Border gallery card must stack vertically (flex-col): title.Y={borderTitle.Y}, sub.Y={borderSubtitle.Y}");
            Assert.True(crescentSubtitle.Y > crescentTitle.Y + 4f, $"Crescent border card must stack vertically (flex-col): title.Y={crescentTitle.Y}, sub.Y={crescentSubtitle.Y}");
            Assert.True(popoverButton.Width > 0f, "Logical Popover trigger must be rendered inside BidiShowcasePanel");

            if (dir == TextDirection.Ltr)
            {
                ltrFirstBadgeX = badge1.X;
                Assert.True(badge1.X < badge3.X, $"LTR BidiShowcasePanel Row must place badge 1 left of badge 3: b1={badge1.X}, b3={badge3.X}");
            }
            else if (dir == TextDirection.Rtl)
            {
                rtlFirstBadgeX = badge1.X;
                Assert.True(badge1.X > badge3.X, $"RTL BidiShowcasePanel Row must mirror badge 1 right of badge 3: b1={badge1.X}, b3={badge3.X}");
            }

            // Verify real per-side border NodeLayoutExt entries exist and bottom-only border card renders
            // accent border on bottom edge with zero accent bleed on top edge.
            int perSideCardIdx = FindParentBoxOfText(arena, "border-b-4");
            Assert.True(perSideCardIdx >= 0, "Expected LayoutStyledBox parent for border-b-4 card");
            NodeLayoutExt cardExt = arena.ActiveNodeLayoutExts[perSideCardIdx];
            Assert.True(cardExt.HasPerSideBorders, "border-b-4 card must emit HasPerSideBorders");
            Assert.True(cardExt.BorderBottomPx16 > 0 && cardExt.BorderTopPx16 == 0, "border-b-4 card must set only bottom border width");

            LayoutBox cardBox = arena.ActiveLayoutBoxes[perSideCardIdx];
            int midX = Math.Clamp((int)(cardBox.X + (cardBox.Width * 0.5f)), 0, 959);
            int topY = Math.Clamp((int)cardBox.Y + 1, 0, 639);
            int botY = Math.Clamp((int)(cardBox.Y + cardBox.Height) - 2, 0, 639);
            int topIdx = ((topY * 960) + midX) * 4;
            int botIdx = ((botY * 960) + midX) * 4;
            int colorDiff = Math.Abs(rgba[botIdx] - rgba[topIdx])
                + Math.Abs(rgba[botIdx + 1] - rgba[topIdx + 1])
                + Math.Abs(rgba[botIdx + 2] - rgba[topIdx + 2]);
            Assert.True(colorDiff > 60, $"Expected distinct accent bottom border vs clean top edge on real border-b-4 card ({dir}), diff={colorDiff}");
        }

        Assert.True(rtlFirstBadgeX > ltrFirstBadgeX + 200f, $"Expected RTL mirroring delta > 200px: ltr={ltrFirstBadgeX}, rtl={rtlFirstBadgeX}");

        // 3. Verify REAL Ravia.Samples.M2a.App (exact --smoke-check root: 5k virtual list default + BiDi toggle):
        //    1 draw call, O(1) theme swap, 0 B steady-state GC, and clean switch to BidiShowcasePanel.
        var app = (RaviaComponent)Activator.CreateInstance(appType)!;
        var appHost = new ComponentHost();
        ComponentId appRootId = appHost.MountRoot(app);
        RenderMountedRoot(appHost, app, appRootId, arena, 960f, 620f);
        RaviaRenderStats appStatsDark = renderer.RenderFrame(ctx, arena, in palette, rgba);
        Assert.Equal(1u, appStatsDark.DrawCalls);
        Assert.True(appStatsDark.GlyphCount > 100, $"Expected M2a default Virtual List glyphs > 100, got {appStatsDark.GlyphCount}");

        ThemePalette lightPalette = ThemePalettes.Light;
        RaviaRenderStats appStatsLight = renderer.RenderFrame(ctx, arena, in lightPalette, rgba);
        Assert.Equal(1u, appStatsLight.DrawCalls);

        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                RenderMountedRoot(appHost, app, appRootId, arena, 960f, 620f);
                _ = renderer.RenderFrame(ctx, arena, in palette, rgba);
            },
            warmupIterations: 2,
            measuredIterations: 10,
            label: "M2aAppSmokeSteadyState");

        _ = showBidiShowcase.Invoke(app, null);
        RenderMountedRoot(appHost, app, appRootId, arena, 960f, 620f);
        RaviaRenderStats appShowcaseStats = renderer.RenderFrame(ctx, arena, in palette, rgba);
        Assert.True(appShowcaseStats.GlyphCount > 60, "Switching M2a App to BiDi Showcase must render non-empty BiDi glyphs");
        Assert.True(FindTextBox(arena, "border-b-4").Width > 0f, "Switching M2a App to BiDi Showcase must mount BidiShowcasePanel");
    }

    private static void RenderMountedRoot(
        ComponentHost host,
        RaviaComponent root,
        ComponentId rootId,
        FrameArena arena,
        float width,
        float height)
    {
        host.BeginRenderFrame();
        InteractionSnapshot empty = default;
        FrameBuilder b = arena.BeginFrame(width, height, 1f, in empty, host);
        b.RenderOwned(root, rootId);
    }

    private static string EnsureBuiltM2aAssembly()
    {
        string baseDir = AppContext.BaseDirectory;
        bool isRelease = baseDir.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);
        string config = isRelease ? "Release" : "Debug";

        DirectoryInfo? dir = new(baseDir);
        string? repoRoot = null;
        while (dir is not null)
        {
            string csproj = Path.Combine(dir.FullName, "samples", "Ravia.Samples.M2a", "Ravia.Samples.M2a.csproj");
            if (File.Exists(csproj))
            {
                repoRoot = dir.FullName;
                break;
            }

            dir = dir.Parent;
        }

        Assert.NotNull(repoRoot);
        string dllPath = Path.Combine(repoRoot!, "samples", "Ravia.Samples.M2a", "bin", config, "net11.0", "Ravia.Samples.M2a.dll");
        if (File.Exists(dllPath))
        {
            return dllPath;
        }

        string fallbackConfig = isRelease ? "Debug" : "Release";
        string fallbackDll = Path.Combine(repoRoot!, "samples", "Ravia.Samples.M2a", "bin", fallbackConfig, "net11.0", "Ravia.Samples.M2a.dll");
        if (File.Exists(fallbackDll))
        {
            return fallbackDll;
        }

        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = $"build \"{Path.Combine(repoRoot!, "samples", "Ravia.Samples.M2a", "Ravia.Samples.M2a.csproj")}\" -c {config} -nr:false",
            WorkingDirectory = repoRoot!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        })!;
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        Assert.True(proc.ExitCode == 0 && File.Exists(dllPath), $"Failed to build Ravia.Samples.M2a (exit {proc.ExitCode}):\n{stdout}\n{stderr}");
        return dllPath;
    }

    private static LayoutBox FindTextBox(FrameArena arena, string expectedText)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        for (int i = 0; i < nodes.Length; i++)
        {
            ReadOnlySpan<byte> utf8 = arena.GetNodeUtf8Text(in nodes[i]);
            if (utf8.IsEmpty)
            {
                continue;
            }

            string text = Encoding.UTF8.GetString(utf8);
            if (string.Equals(text, expectedText, StringComparison.Ordinal))
            {
                return boxes[i];
            }
        }

        Assert.Fail($"Text node '{expectedText}' was not found in FrameArena.");
        return default;
    }

    private static int FindParentBoxOfText(FrameArena arena, string expectedText)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        int targetIdx = -1;
        for (int i = 0; i < nodes.Length; i++)
        {
            ReadOnlySpan<byte> utf8 = arena.GetNodeUtf8Text(in nodes[i]);
            if (utf8.IsEmpty)
            {
                continue;
            }

            string text = Encoding.UTF8.GetString(utf8);
            if (string.Equals(text, expectedText, StringComparison.Ordinal))
            {
                targetIdx = i;
                break;
            }
        }

        if (targetIdx < 0)
        {
            return -1;
        }

        for (int p = 0; p < nodes.Length; p++)
        {
            uint child = nodes[p].FirstChildIndex;
            while (child != ElementNode.NoneIndex)
            {
                if ((int)child == targetIdx)
                {
                    return p;
                }

                child = nodes[(int)child].NextSiblingIndex;
            }
        }

        return -1;
    }
}
