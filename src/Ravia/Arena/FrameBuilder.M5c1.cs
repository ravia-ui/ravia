namespace Ravia;

public unsafe ref partial struct FrameBuilder
{
    /// <summary>DPI scale factor of the active frame (<c>Physical / Logical</c>, defaults to <c>1.0</c>).</summary>
    public readonly float DpiScale
    {
        get
        {
            float dpi = _state.Arena?.DpiScale ?? 1f;
            return float.IsFinite(dpi) && dpi > 0f ? dpi : 1f;
        }
    }

    /// <summary>Current monotonic render frame counter of the attached <see cref="IComponentHost"/> (or <c>0</c> if unbound).</summary>
    public readonly uint CurrentFrame => _state.ComponentHost?.CurrentFrame ?? 0u;

    /// <summary>Optional bounded zero-LOH <see cref="ImageCacheManager"/> attached to the active <see cref="IComponentHost"/>.</summary>
    public readonly ImageCacheManager? Images => _state.ComponentHost?.Images;
}
