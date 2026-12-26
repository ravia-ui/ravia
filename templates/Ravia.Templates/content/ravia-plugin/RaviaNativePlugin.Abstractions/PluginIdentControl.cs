using Ravia;

namespace RaviaNativePlugin;

/// <summary>
/// Pure portable zero-GC <see cref="RaviaComponent"/> scaffolded for <c>--kind portable</c> plugins.
/// </summary>
public sealed class PluginIdentControl : RaviaComponent
{
    /// <summary>Optional numeric badge value displayed with 0 B steady-state GC.</summary>
    public int Value { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId id = b.OwnerId;
        b.Text(Style.Default, $"PluginIdent: {Value}", id.Value, 1u);
    }
}
