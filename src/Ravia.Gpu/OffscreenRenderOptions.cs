namespace Ravia.Gpu;

/// <summary>
/// Configuration for <see cref="RaviaOffscreenRenderer"/> describing output physical resolution,
/// logical DPI scale, theme palette, and bounded GPU image cache budget.
/// </summary>
public readonly record struct OffscreenRenderOptions
{
    /// <summary>Default offscreen GPU image cache byte budget (<c>64 MiB</c>).</summary>
    public const ulong DefaultMaxImageCacheBytes = 64UL * 1024UL * 1024UL;

    /// <summary>Output render target width in physical pixels (must be <c>&gt; 0</c>).</summary>
    public uint Width { get; init; }

    /// <summary>Output render target height in physical pixels (must be <c>&gt; 0</c>).</summary>
    public uint Height { get; init; }

    /// <summary>
    /// Logical-to-physical DPI scale factor (e.g., <c>1.0</c> for 72/96 DPI, <c>2.0</c> for Retina,
    /// <c>300f / 72f</c> for 300 DPI print export). Defaults to <c>1.0</c>.
    /// </summary>
    public float DpiScale { get; init; } = 1f;

    /// <summary>Initial <see cref="ThemePalette"/> (defaults to <see cref="ThemePalettes.Light"/>).</summary>
    public ThemePalette? Theme { get; init; }

    /// <summary>Bounded GPU image cache budget in bytes for this offscreen renderer.</summary>
    public ulong MaxImageCacheBytes { get; init; } = DefaultMaxImageCacheBytes;

    /// <summary>OS accessibility text scale multiplier (clamped to <c>[0.5, 4.0]</c>; defaults to <c>1.0</c>).</summary>
    public float OsTextScale { get; init; } = 1f;

    /// <summary>Requested renderer selection mode (<c>M14</c> <c>SW1</c>; defaults to <see cref="RaviaRendererMode.Auto"/>).</summary>
    public RaviaRendererMode RendererMode { get; init; } = RaviaRendererMode.Auto;

    /// <summary>When <c>true</c> under <see cref="RaviaRendererMode.Auto"/>, requests a system software GPU adapter (<c>wgpu</c> fallback) first for testing.</summary>
    public bool ForceSystemSoftwareAdapter { get; init; }

    /// <summary>Creates an <see cref="OffscreenRenderOptions"/> with explicit physical dimensions.</summary>
    public OffscreenRenderOptions(
        uint width,
        uint height,
        float dpiScale = 1f,
        ThemePalette? theme = null,
        ulong maxImageCacheBytes = DefaultMaxImageCacheBytes,
        float osTextScale = 1f,
        RaviaRendererMode rendererMode = RaviaRendererMode.Auto,
        bool forceSystemSoftwareAdapter = false)
    {
        Width = width;
        Height = height;
        DpiScale = dpiScale;
        Theme = theme;
        MaxImageCacheBytes = maxImageCacheBytes;
        OsTextScale = osTextScale;
        RendererMode = rendererMode;
        ForceSystemSoftwareAdapter = forceSystemSoftwareAdapter;
    }
}
