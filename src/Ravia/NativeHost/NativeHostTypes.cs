namespace Ravia;

/// <summary>
/// Platform-neutral handle representing an OS-managed underlay surface hosted inside a
/// <c>&lt;NativeHost Host="@_surface" /&gt;</c> element (or automatically by <c>&lt;Video DrmProtected="true" /&gt;</c>).
/// </summary>
/// <remarks>
/// <c>&lt;NativeHost&gt;</c> operates strictly in <b>underlay mode</b>: the OS surface sits behind
/// Ravia's swapchain while Ravia punches an anti-aliased transparent hole (<c>alpha = 0</c>) at its
/// exact Flexbox coordinates and composites all <c>.ravia</c> controls cleanly on top.
/// </remarks>
public interface INativeHostSurface
{
    /// <summary>
    /// Optional native OS layer/view handle exposed directly to the platform backend
    /// (e.g., <c>CALayer*</c> / <c>AVPlayerLayer*</c> on Apple, or <c>0</c> when managed via callbacks).
    /// </summary>
    nint NativeLayerHandle => 0;

    /// <summary>Invoked on the UI thread when this underlay is attached to a platform host container.</summary>
    /// <param name="parentContainerHandle">Platform underlay container handle (e.g., root underlay <c>CALayer*</c>, <c>UIView*</c>, or <c>FrameLayout*</c>).</param>
    void OnAttached(nint parentContainerHandle)
    {
        _ = parentContainerHandle;
    }

    /// <summary>Invoked on the UI thread whenever layout bounds, ancestor clip, or visibility change (0 B GC).</summary>
    void OnPlacementUpdated(in NativeHostPlacement placement)
    {
        _ = placement;
    }

    /// <summary>Invoked on the UI thread when this underlay is unmounted or the host detaches/disposes.</summary>
    void OnDetached()
    {
    }
}

/// <summary>
/// Zero-GC value-type specification describing a mounted <c>&lt;NativeHost&gt;</c> underlay's
/// Flexbox geometry, hierarchical ancestor clip rect, corner radii, and visibility.
/// </summary>
public readonly struct NativeHostPlacement : IEquatable<NativeHostPlacement>
{
    /// <summary>Stable 1-based slot identifier for this underlay within the host.</summary>
    public readonly uint HostId;

    /// <summary>True when this underlay is visible (non-zero clipped area, app active, surface attached).</summary>
    public readonly bool IsVisible;

    /// <summary>Logical X coordinate of the underlay content box relative to the window origin.</summary>
    public readonly float X;

    /// <summary>Logical Y coordinate of the underlay content box relative to the window origin.</summary>
    public readonly float Y;

    /// <summary>Logical width of the underlay content box.</summary>
    public readonly float Width;

    /// <summary>Logical height of the underlay content box.</summary>
    public readonly float Height;

    /// <summary>Hierarchical logical clip X coordinate (intersection of ancestor <c>OverflowMode.Clip</c>/<c>Scroll</c>).</summary>
    public readonly float ClipX;

    /// <summary>Hierarchical logical clip Y coordinate.</summary>
    public readonly float ClipY;

    /// <summary>Hierarchical logical clip width.</summary>
    public readonly float ClipWidth;

    /// <summary>Hierarchical logical clip height.</summary>
    public readonly float ClipHeight;

    /// <summary>Per-window DPI scale factor.</summary>
    public readonly float DpiScale;

    /// <summary>Logical corner radii matching the GPU hole-punch SDF.</summary>
    public readonly Corners CornerRadii;

    /// <summary>Creates a <see cref="NativeHostPlacement"/>.</summary>
    public NativeHostPlacement(
        uint hostId,
        bool isVisible,
        float x,
        float y,
        float width,
        float height,
        float clipX,
        float clipY,
        float clipWidth,
        float clipHeight,
        float dpiScale,
        Corners cornerRadii)
    {
        HostId = hostId;
        IsVisible = isVisible;
        X = x;
        Y = y;
        Width = width;
        Height = height;
        ClipX = clipX;
        ClipY = clipY;
        ClipWidth = clipWidth;
        ClipHeight = clipHeight;
        DpiScale = dpiScale;
        CornerRadii = cornerRadii;
    }

    /// <summary>Compares layout and clip geometry within <paramref name="epsilon"/> logical points.</summary>
    public bool Matches(in NativeHostPlacement other, float epsilon = 0.05f) =>
        HostId == other.HostId &&
        IsVisible == other.IsVisible &&
        MathF.Abs(X - other.X) <= epsilon &&
        MathF.Abs(Y - other.Y) <= epsilon &&
        MathF.Abs(Width - other.Width) <= epsilon &&
        MathF.Abs(Height - other.Height) <= epsilon &&
        MathF.Abs(ClipX - other.ClipX) <= epsilon &&
        MathF.Abs(ClipY - other.ClipY) <= epsilon &&
        MathF.Abs(ClipWidth - other.ClipWidth) <= epsilon &&
        MathF.Abs(ClipHeight - other.ClipHeight) <= epsilon &&
        MathF.Abs(DpiScale - other.DpiScale) <= epsilon &&
        MathF.Abs(CornerRadii.TopLeft - other.CornerRadii.TopLeft) <= epsilon &&
        MathF.Abs(CornerRadii.TopRight - other.CornerRadii.TopRight) <= epsilon &&
        MathF.Abs(CornerRadii.BottomRight - other.CornerRadii.BottomRight) <= epsilon &&
        MathF.Abs(CornerRadii.BottomLeft - other.CornerRadii.BottomLeft) <= epsilon;

    /// <inheritdoc />
    public bool Equals(NativeHostPlacement other) => Matches(in other, 0f);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is NativeHostPlacement other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(HostId);
        hc.Add(IsVisible);
        hc.Add(X);
        hc.Add(Y);
        hc.Add(Width);
        hc.Add(Height);
        hc.Add(ClipX);
        hc.Add(ClipY);
        hc.Add(ClipWidth);
        hc.Add(ClipHeight);
        hc.Add(DpiScale);
        return hc.ToHashCode();
    }

    /// <summary>Equality operator.</summary>
    public static bool operator ==(NativeHostPlacement left, NativeHostPlacement right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(NativeHostPlacement left, NativeHostPlacement right) => !left.Equals(right);
}

/// <summary>
/// Platform host seam implemented by desktop/mobile window backends to mount and position
/// sibling OS underlay surfaces behind Ravia's GPU swapchain layer.
/// </summary>
public interface INativeHostBackend
{
    /// <summary>Notifies the platform window backend whether transparent swapchain underlay mode is active.</summary>
    void SetUnderlayModeActive(bool active);

    /// <summary>Attaches <paramref name="surface"/> into the platform underlay container behind the GPU layer.</summary>
    void AttachUnderlay(uint hostId, INativeHostSurface surface);

    /// <summary>Updates the underlay's screen-aligned bounds, clip mask, and visibility (0 B GC).</summary>
    void UpdateUnderlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement placement);

    /// <summary>Detaches and removes <paramref name="surface"/> from the platform underlay container.</summary>
    void DetachUnderlay(uint hostId, INativeHostSurface surface);
}
