using Microsoft.CodeAnalysis;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class GpuViewportCompilerTests
{
    [Fact]
    public void GpuViewport_Unlocked_EmitsOpenClose_DirectChildren_And_OnPointerMoveFlags()
    {
        const string markup = """
            @namespace Ravia.Tests
            <GpuViewport Viewport="@_vp"
                         AriaLabel="Custom Shader"
                         OnPointerDown="@HandleDown(e)"
                         OnPointerMove="@HandleMove(e)"
                         OnPointerUp="@HandleUp(e)"
                         Class="relative flex-1 rounded-xl border border-subtle overflow-hidden">
                <Row Class="absolute top-2 left-2">
                    <Text>HUD</Text>
                </Row>
            </GpuViewport>
            @code {
                private Ravia.IGpuViewport? _vp;
                private void HandleDown(in Ravia.UiEvent e) { }
                private void HandleMove(in Ravia.UiEvent e) { }
                private void HandleUp(in Ravia.UiEvent e) { }
            }
            """;

        GeneratorDriverRunResult result = RazorParserTests.RunGenerator("ViewportTest.ravia", markup);
        Assert.Empty(result.Diagnostics);
        string src = Assert.Single(result.GeneratedTrees).ToString();
        Assert.Contains("b.OpenGpuViewport(", src, StringComparison.Ordinal);
        Assert.Contains("(global::Ravia.IGpuViewport?)(_vp)", src, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.InteractionFlags.PointerCapture", src, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.InteractionFlags.PointerMove", src, StringComparison.Ordinal);
        Assert.Contains("ariaLabel: \"Custom Shader\"", src, StringComparison.Ordinal);
        Assert.Contains("b.OpenRow(", src, StringComparison.Ordinal);
        Assert.Contains("b.CloseGpuViewport();", src, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.UiEventKind.PointerMove:", src, StringComparison.Ordinal);
    }

    [Fact]
    public void GpuViewport_MissingOrLiteralViewport_EmitsRav004()
    {
        GeneratorDriverRunResult missing = RazorParserTests.RunGenerator("MissingVp.ravia", "<GpuViewport Class=\"flex-1\" />");
        Assert.Contains(missing.Diagnostics, d => d.Id == "RAV004" && d.GetMessage().Contains("Viewport", StringComparison.Ordinal));

        GeneratorDriverRunResult literal = RazorParserTests.RunGenerator("LiteralVp.ravia", "<GpuViewport Viewport=\"not-an-expr\" />");
        Assert.Contains(literal.Diagnostics, d => d.Id == "RAV004" && d.GetMessage().Contains("IGpuViewport", StringComparison.Ordinal));

        GeneratorDriverRunResult unknownAttr = RazorParserTests.RunGenerator("UnknownAttrVp.ravia", "<GpuViewport Viewport=\"@_vp\" Bogus=\"1\" />");
        Assert.Contains(unknownAttr.Diagnostics, d => d.Id == "RAV004" && d.GetMessage().Contains("Bogus", StringComparison.Ordinal));
    }

    [Fact]
    public void FutureM3bAndM3cPrimitives_RemainReservedWithRav005()
    {
        GeneratorDriverRunResult result = RazorParserTests.RunGenerator("ReservedM3bc.ravia", """
            <Col>
                <Video />
                <MapView />
                <MapMarker />
                <NativeHost />
            </Col>
            """);

        Assert.Equal(4, result.Diagnostics.Length);
        Assert.All(result.Diagnostics, d => Assert.Equal("RAV005", d.Id));
    }
}
