using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Ravia.Gpu;
using Ravia.Testing;
using Ravia.Tests.Fixtures;
using Xunit;

namespace Ravia.Integration.Tests;

[Collection("GlobalRegistryAndZeroGc")]
[Trait("Group", "apps-m2a")]
[Trait("Requires", "M2a")]
public sealed class LaneAW2BidiRtlBordersTests
{

    [Fact]
    public void M2aShowcase_RendersRtlAndBorders_AndSmokeCheckPasses()
    {
        // 1. Load the declared samples/Ravia.Samples.M2a build.
        string m2aDll = BuiltFixtures.Get("M2a").AssemblyPath;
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
