namespace Ravia.Host;

/// <summary>
/// Portable virtual key codes delivered to <see cref="IRaviaScene.OnKeyDown"/>.
/// </summary>
public enum KeyCode : ushort
{
    /// <summary>Unmapped key.</summary>
    Unknown = 0,

    /// <summary>Letter T key (toggles O(1) Light/Dark theme in M0 showcase).</summary>
    T = 1,

    /// <summary>Letter Q key.</summary>
    Q = 2,

    /// <summary>Escape key.</summary>
    Escape = 3,

    /// <summary>Space bar key.</summary>
    Space = 4,

    /// <summary>Enter / Return key.</summary>
    Enter = 5,
}

/// <summary>
/// Per-window logical and physical viewport metrics (never stored as a static global).
/// </summary>
public readonly record struct ViewportMetrics(
    float LogicalWidth,
    float LogicalHeight,
    float DpiScale,
    uint PhysicalWidth,
    uint PhysicalHeight)
{
    /// <summary>Creates viewport metrics computing snapped physical pixel dimensions from logical size and DPI.</summary>
    public static ViewportMetrics FromLogical(float logicalWidth, float logicalHeight, float dpiScale)
    {
        float safeScale = dpiScale > 0f && float.IsFinite(dpiScale) ? dpiScale : 1f;
        float safeW = float.IsFinite(logicalWidth) ? MathF.Max(1f, logicalWidth) : 1f;
        float safeH = float.IsFinite(logicalHeight) ? MathF.Max(1f, logicalHeight) : 1f;
        uint physW = (uint)MathF.Max(1f, MathF.Round(safeW * safeScale, MidpointRounding.AwayFromZero));
        uint physH = (uint)MathF.Max(1f, MathF.Round(safeH * safeScale, MidpointRounding.AwayFromZero));
        return new ViewportMetrics(safeW, safeH, safeScale, physW, physH);
    }
}

/// <summary>
/// Zero-allocation invalidation collector passed by <c>ref</c> to scene input handlers.
/// </summary>
public struct SceneInvalidation
{
    private bool _layoutDirty;
    private bool _themeDirty;
    private ThemePalette _pendingPalette;

    /// <summary>True when scene layout/nodes must be rebuilt on the next frame.</summary>
    public readonly bool LayoutDirty => _layoutDirty;

    /// <summary>True when the GPU <see cref="ThemePalette"/> UBO must be updated.</summary>
    public readonly bool ThemeDirty => _themeDirty;

    /// <summary>Pending theme palette to upload when <see cref="ThemeDirty"/> is true.</summary>
    public readonly ThemePalette PendingPalette => _pendingPalette;

    /// <summary>Requests a full scene rebuild and Flexbox relayout on the next frame.</summary>
    public void MarkDirty()
    {
        _layoutDirty = true;
    }

    /// <summary>
    /// Requests an O(1) GPU <see cref="ThemePalette"/> uniform swap without triggering Flexbox relayout.
    /// </summary>
    public void SwapThemePalette(in ThemePalette palette)
    {
        _pendingPalette = palette;
        _themeDirty = true;
    }
}
