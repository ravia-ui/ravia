namespace Ravia.Three;

/// <summary>Records drawing commands synchronously in a private Ravia Canvas on the UI thread.</summary>
public delegate void CanvasTextureDraw(ref CanvasDrawContext context);

/// <summary>A reusable offscreen Ravia Canvas. Set <see cref="Texture.NeedsUpdate"/> to redraw.</summary>
/// <remarks>Dimensions are physical pixels. Set <see cref="Texture.ColorSpace"/> to sRGB for color maps.
/// The callback must not re-enter rendering or reference images in a mounted host's store.</remarks>
public sealed class CanvasTexture : Texture
{
    /// <summary>Creates a dirty Canvas texture. Its allocation and first draw wait for a GPU.</summary>
    public CanvasTexture(int width, int height, CanvasTextureDraw draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        Draw = draw;
        SetSize(width, height);
    }

    internal CanvasTextureDraw Draw { get; }
    internal ThemePalette Palette = ThemePalettes.Dark;

    /// <summary>Resizes the offscreen surface and marks it dirty on the UI thread.</summary>
    public void SetSize(int width, int height)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        int limit = WebGPURenderer.IsMobilePlatform ? 2048 : 4096;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, limit);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, limit);
        if (Width == width && Height == height) return;
        Image = new TextureImage(width, height);
        NeedsUpdate = true;
    }

    /// <summary>Copies the palette used by subsequent drawings and schedules a redraw.</summary>
    public void SetPalette(in ThemePalette palette)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        Palette = palette;
        NeedsUpdate = true;
    }

    /// <summary>Copies settings and shares the drawing callback. Each clone renders to an independent texture.</summary>
    public override CanvasTexture Clone()
    {
        var clone = new CanvasTexture(Width, Height, Draw) { Palette = Palette };
        TextureSource source = clone.Source;
        clone.Copy(this);
        clone.Source = source;
        return clone;
    }
}
