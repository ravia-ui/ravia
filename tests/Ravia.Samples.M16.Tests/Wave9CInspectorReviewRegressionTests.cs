using System.Text;
using Ravia.Samples.M16.LaneE;
using Ravia.Testing;
using Xunit;

namespace Ravia.Samples.M16.Tests;

[Collection("M4d1DiagnosticsNonParallel")]
public sealed class Wave9CInspectorReviewRegressionTests
{
    [Fact]
    public void R19_LaneEShowcasePage_UpdatesCachedReadoutOnLightAndDarkSchemeChange_WithZeroSteadyStateGc()
    {
        var page = new LaneEShowcasePage();
        Assert.True(page.SyncShellAppearance(ColorScheme.Dark, SystemColorScheme.Dark));
        Assert.False(page.SyncShellAppearance(ColorScheme.Dark, SystemColorScheme.Dark));

        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(page);
        InteractionSnapshot snap = default;

        host.BeginRenderFrame();
        FrameBuilder fbDark = arena.BeginFrame(904f, 470f, 1f, in snap, host);
        host.RenderRoot(ref fbDark, rootId);
        host.PruneUnvisitedChildren();
        string darkAllText = ExtractAllText(arena);

        Assert.Contains("Scheme: Dark", darkAllText, StringComparison.Ordinal);

        // Switch to Light scheme -> cached readout refreshes with Light scheme & Light palette resolved tokens!
        Assert.True(page.SyncShellAppearance(ColorScheme.Light, SystemColorScheme.Light));
        host.MarkComponentDirty(rootId);
        host.BeginRenderFrame();
        FrameBuilder fbLight = arena.BeginFrame(904f, 470f, 1f, in snap, host);
        host.RenderRoot(ref fbLight, rootId);
        host.PruneUnvisitedChildren();
        string lightAllText = ExtractAllText(arena);

        Assert.Contains("Scheme: Light", lightAllText, StringComparison.Ordinal);
        Assert.NotEqual(darkAllText, lightAllText);

        // Warm steady-state render allocates 0 B GC!
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            host.MarkComponentDirty(rootId);
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in snap, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
        }, warmupIterations: 3, measuredIterations: 10);
    }

    private static string ExtractAllText(FrameArena arena)
    {
        var sb = new StringBuilder();
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<byte> utf8 = arena.ActiveUtf8Bytes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Text && nodes[i].TextUtf8Length > 0)
            {
                sb.Append(Encoding.UTF8.GetString(utf8.Slice((int)nodes[i].TextUtf8Offset, (int)nodes[i].TextUtf8Length))).Append('\n');
            }
        }

        return sb.ToString();
    }
}
