using Xunit;

namespace Ravia.Runtime.Tests;

/// <summary>
/// Describes how <see cref="ComponentHost"/> names a style target for inspection. Only the identifier is stored,
/// so the name is rebuilt from the component type and kept only when it hashes back to the identifier.
/// </summary>
public sealed class ComponentStyleTargetNameTests
{
    private class Gauge(StyleTargetId target) : RaviaComponent
    {
        public override StyleTargetId StyleTarget => target;

        public override void Render(scoped ref FrameBuilder b) => _ = b.Box(Ravia.Style.Default, b.OwnerId.Value, 1u);
    }

    private sealed class Gauge<T>(StyleTargetId target) : Gauge(target);

    private sealed class AppGauge(StyleTargetId target) : Gauge(target);

    [Theory]
    [InlineData("Ravia.Runtime.Tests/Gauge", true)]
    [InlineData("Ravia.Controls/Gauge", true)] // A component outside the library that takes over the target of a control.
    [InlineData("Acme/Gauge", false)]
    [InlineData("Ravia.Controls/Dial", false)]
    public void TargetName_IsKnownForTheOwnNamespaceAndForTheControlLibrary(string qualifiedName, bool isKnown)
    {
        StyleTargetId target = StyleTargetId.ForQualified(qualifiedName);
        AssertName(new Gauge(target), target, isKnown ? qualifiedName : null);
        AssertName(new Gauge<int>(target), target, isKnown ? qualifiedName : null);
    }

    [Theory]
    [InlineData("Ravia.Runtime.Tests/Gauge")]
    [InlineData("Ravia.Controls/Gauge")]
    public void TargetName_IsUnknownForADerivedComponentWithAnotherName(string qualifiedName)
    {
        StyleTargetId target = StyleTargetId.ForQualified(qualifiedName);
        AssertName(new AppGauge(target), target, expected: null);
    }

    private static void AssertName(RaviaComponent component, StyleTargetId target, string? expected)
    {
        var host = new ComponentHost();
        ComponentId id = host.MountRoot(component);

        Assert.True(host.TryGetComponentStyleTarget(id, out StyleTargetId actual, out string? name));
        Assert.Equal(target, actual);
        Assert.Equal(expected, name);

        using var arena = new FrameArena();
        InteractionSnapshot input = default;
        host.BeginRenderFrame();
        FrameBuilder builder = arena.BeginFrame(100f, 100f, 1f, in input, host);
        host.RenderRoot(ref builder, id);
        host.PruneUnvisitedChildren();

        Assert.True(host.TryGetComponentStyledRootNodeIndex(id, out uint root));
        Assert.True(host.TryFindComponentByStyledRootNode(root, out ComponentId found, out actual, out name));
        Assert.Equal(id, found);
        Assert.Equal(target, actual);
        Assert.Equal(expected, name);
    }
}
