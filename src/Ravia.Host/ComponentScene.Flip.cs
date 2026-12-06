namespace Ravia.Host;

public sealed partial class ComponentScene<TRoot>
{
    /// <inheritdoc />
    public bool HasAnyFlipLayoutTargets => _host.HasAnyFlipLayoutTargets;

    /// <inheritdoc />
    public bool HasCurrentFrameFlipLayoutTargets => _host.HasCurrentFrameFlipLayoutTargets;

    /// <inheritdoc />
    public void ApplyPostLayoutFlip(FrameArena arena, bool hasFreshLayout = true, bool snapToLayout = false) =>
        _host.ApplyPostLayoutFlip(arena, hasFreshLayout, snapToLayout);
}
