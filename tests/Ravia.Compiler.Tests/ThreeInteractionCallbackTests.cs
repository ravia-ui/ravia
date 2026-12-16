using Microsoft.CodeAnalysis;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class ThreeInteractionCallbackTests
{
    [Theory]
    [InlineData("ThreePointerEvent", false)]
    [InlineData("string", true)]
    public void ComponentClickUsesTypedPayload(string parameter, bool invalid)
    {
        const string helper = """
            using Ravia;
            namespace Interaction;
            public readonly struct ThreePointerEvent { }
            public sealed class Mesh : RaviaComponent
            {
                [Parameter] public RaviaCallback<ThreePointerEvent> OnClick { get; set; }
                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }
            """;
        string markup = $$"""
            @using Interaction
            <Mesh OnClick="Select" />
            @code {
                private void Select({{parameter}} e) { }
            }
            """;
        var (trees, diagnostics, output) = M5b1CompilerTests.RunGenerator([("/proj/Cubes.ravia", markup)], [helper]);
        var errors = diagnostics.Concat(output.GetDiagnostics()).Where(d => d.Severity == DiagnosticSeverity.Error);
        if (invalid) Assert.NotEmpty(errors);
        else
        {
            Assert.Empty(errors);
            Assert.Contains("RaviaCallback<", string.Join("\n", trees), StringComparison.Ordinal);
        }
    }
}
