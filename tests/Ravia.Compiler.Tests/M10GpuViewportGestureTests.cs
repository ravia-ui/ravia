using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Ravia.Compiler.Tests;

/// <summary>
/// M10.0 (F0a) D15: <c>&lt;GpuViewport&gt;</c> accepts gesture events (including secondary-button pan) and
/// registers a gesture target, so 3D scenes get orbit (pan), zoom (pinch/wheel), and tilt (right-drag).
/// </summary>
public sealed class M10GpuViewportGestureTests
{
    [Fact]
    public void GpuViewport_GestureEvents_RegisterGestureTarget_AndCompile()
    {
        const string markup = """
            <Col Class="flex-1">
                <GpuViewport Viewport="@_viewport"
                             GestureEager="true"
                             OnPanUpdate="HandlePan"
                             OnPinchUpdate="HandlePinch"
                             OnSecondaryPanStart="HandleTiltStart"
                             OnSecondaryPanUpdate="HandleTilt"
                             OnSecondaryPanEnd="HandleTiltEnd"
                             OnDoubleTap="HandleReset"
                             OnWheel="HandleWheel"
                             Class="w-64 h-48" />
                <GpuViewport Viewport="@_viewport" OnSecondaryPanUpdate="HandleTilt" GestureEager="@_eager" Class="w-16 h-16" />
                <GpuViewport Viewport="@_viewport" OnClick="HandleReset" Class="w-16 h-16" />
            </Col>

            @code {
                private IGpuViewport? _viewport;
                private bool _eager;
                private void HandlePan(in UiEvent e) { }
                private void HandlePinch(in UiEvent e) { }
                private void HandleTiltStart(in UiEvent e) { }
                private void HandleTilt(in UiEvent e) { }
                private void HandleTiltEnd() { }
                private void HandleReset() { }
                private void HandleWheel(in UiEvent e) { }
            }
            """;

        (ImmutableArray<SyntaxTree> trees, ImmutableArray<Diagnostic> genDiags, var updated) =
            M5b1CompilerTests.RunGenerator([("/proj/Scene.ravia", markup)]);

        Assert.DoesNotContain(genDiags, static d => d.Severity == DiagnosticSeverity.Error);
        string generated = string.Join("\n", trees.Select(static t => t.ToString()));
        int regCount = generated.Split("RegisterGestureTarget(", StringSplitOptions.None).Length - 1;
        Assert.Equal(2, regCount);
        Assert.Contains("GestureCapabilities.SecondaryPan", generated, StringComparison.Ordinal);
        Assert.Contains("GestureCapabilities.Pinch", generated, StringComparison.Ordinal);
        Assert.Contains("GestureCapabilities.PanEager", generated, StringComparison.Ordinal);
        Assert.Contains("UiEventKind.SecondaryPanUpdate", generated, StringComparison.Ordinal);
        Assert.Contains("UiEventKind.SecondaryPanStart", generated, StringComparison.Ordinal);
        Assert.Contains("UiEventKind.SecondaryPanEnd", generated, StringComparison.Ordinal);

        ImmutableArray<Diagnostic> compileErrors = updated.GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();
        Assert.Empty(compileErrors);
    }

    [Fact]
    public void GpuViewport_InvalidGestureEager_And_SecondaryPanOnDraggable_ReportRav004()
    {
        const string markup = """
            <Col>
                <GpuViewport Viewport="@_viewport" GestureEager="maybe" OnPanUpdate="HandlePan" />
                <Draggable Payload="@_card" OnSecondaryPanUpdate="HandlePan"><Text>x</Text></Draggable>
            </Col>

            @code {
                private IGpuViewport? _viewport;
                private string _card = "c";
                private void HandlePan(in UiEvent e) { }
            }
            """;

        (_, ImmutableArray<Diagnostic> diags, _) = M5b1CompilerTests.RunGenerator([("/proj/Bad.ravia", markup)]);
        Assert.Contains(diags, static d => d.Id == "RAV004" && d.GetMessage().Contains("GestureEager", StringComparison.Ordinal));
        Assert.Contains(diags, static d => d.Id == "RAV004" && d.GetMessage().Contains("OnSecondaryPanUpdate", StringComparison.Ordinal));
    }
}
