using Ravia;

namespace Acme.Viewport;

/// <summary>Active rendering mode chosen by <see cref="ViewportProbe"/>.</summary>
public enum ViewportProbeRenderMode
{
    /// <summary>Component has not rendered yet.</summary>
    Uninitialized = 0,

    /// <summary>Publishing RGBA8 frames through <see cref="IExternalTextureHost"/> into <c>&lt;GpuViewport&gt;</c>.</summary>
    GpuTexture = 1,

    /// <summary>Graceful portable CPU fallback active (<see cref="RenderCapabilities.None"/> or missing host).</summary>
    CpuFallback = 2,
}

/// <summary>
/// Portable <c>&lt;ViewportProbe&gt;</c> component exercising <c>&lt;GpuViewport&gt;</c> +
/// <see cref="IExternalTextureHost"/> with strict <c>FrameSeed != _lastPublishedSeed</c> idle gating,
/// a single constructor-allocated 4 KiB staging buffer (<c>0 B</c> steady-state GC), deterministic
/// <c>AllGpu -> None</c> &amp; <see cref="OnUnmount"/> unregistration, and readable <c>BuiltInCpu</c> fallback.
/// </summary>
public sealed class ViewportProbe : RaviaComponent
{
    /// <summary>Fixed texture width in pixels (<c>32</c>).</summary>
    public const uint TextureWidth = 32u;

    /// <summary>Fixed texture height in pixels (<c>32</c>).</summary>
    public const uint TextureHeight = 32u;

    // Single constructor-allocated 4 KiB RGBA8 staging buffer (non-LOH, 0 B steady-state GC, zero unmanaged leak risk).
    private readonly byte[] _rgbaStaging = new byte[TextureWidth * TextureHeight * 4u];

    private IExternalTextureHost? _boundHost;
    private ExternalTextureId _textureId;
    private IGpuViewport? _viewport;
    private int _lastPublishedSeed;
    private bool _hasPublished;

    /// <summary>Monotonic frame seed; <c>PublishRgba8</c> runs strictly when this value changes.</summary>
    [Parameter]
    public int FrameSeed { get; set; }

    /// <summary>Logical viewport width in points.</summary>
    [Parameter]
    public float Width { get; set; } = 160f;

    /// <summary>Logical viewport height in points.</summary>
    [Parameter]
    public float Height { get; set; } = 96f;

    /// <summary>Optional style override applied to the viewport or CPU fallback surface.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Active rendering mode chosen during the most recent render.</summary>
    public ViewportProbeRenderMode ActiveMode { get; private set; }

    /// <summary>Currently registered <see cref="ExternalTextureId"/>, or <see cref="ExternalTextureId.None"/>.</summary>
    public ExternalTextureId ActiveTextureId => _textureId;

    /// <summary>Total number of <see cref="IExternalTextureHost.RegisterTexture"/> calls made by this instance.</summary>
    public int RegisterCount { get; private set; }

    /// <summary>Total number of <see cref="IExternalTextureHost.PublishRgba8"/> uploads performed by this instance.</summary>
    public int PublishCount { get; private set; }

    /// <summary>Total number of <see cref="IExternalTextureHost.UnregisterTexture"/> cleanups performed by this instance.</summary>
    public int UnregisterCount { get; private set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        float width = float.IsFinite(Width) && Width > 0f ? Width : 160f;
        float height = float.IsFinite(Height) && Height > 0f ? Height : 96f;

        Style surfaceStyle = SurfaceStyle(width, height);
        Style.ApplyTo(ref surfaceStyle);

        IExternalTextureHost? host = null;
        bool gpuCapable = b.ActiveCapabilities != RenderCapabilities.None &&
            Bridge.TryGetService<IExternalTextureHost>(out host) &&
            host is not null;

        if (!gpuCapable)
        {
            UnregisterActiveTexture();
            ActiveMode = ViewportProbeRenderMode.CpuFallback;
            RenderCpuFallback(ref b, selfId, in surfaceStyle);
            return;
        }

        if (!ReferenceEquals(_boundHost, host) || !_textureId.IsValid)
        {
            UnregisterActiveTexture();
            _boundHost = host;
            _textureId = host!.RegisterTexture(new GpuViewportOptions(
                flags: GpuViewportFlags.PremultipliedAlpha | GpuViewportFlags.ExternalBacking));
            RegisterCount++;
            _ = host.TryGetViewport(_textureId, out _viewport);
            _hasPublished = false;
        }

        // Gate PublishRgba8 strictly on FrameSeed change so steady-state frames emit 0 idle wakeups (D-EXT-5).
        int seed = FrameSeed;
        if (!_hasPublished || seed != _lastPublishedSeed)
        {
            FillDeterministicPattern(_rgbaStaging, seed);
            if (_boundHost!.PublishRgba8(
                    _textureId,
                    _rgbaStaging,
                    TextureWidth,
                    TextureHeight,
                    TextureWidth * 4u,
                    GpuViewportFlags.PremultipliedAlpha))
            {
                _lastPublishedSeed = seed;
                _hasPublished = true;
                PublishCount++;
            }
        }

        ActiveMode = ViewportProbeRenderMode.GpuTexture;
        _ = b.OpenGpuViewport(in surfaceStyle, _viewport, selfId.Value, 1u);
        b.CloseGpuViewport();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        UnregisterActiveTexture();
        base.OnUnmount();
    }

    private void UnregisterActiveTexture()
    {
        if (_boundHost is not null && _textureId.IsValid)
        {
            _ = _boundHost.UnregisterTexture(_textureId);
            UnregisterCount++;
        }

        _boundHost = null;
        _textureId = ExternalTextureId.None;
        _viewport = null;
        _hasPublished = false;
    }

    private static void FillDeterministicPattern(byte[] buffer, int seed)
    {
        byte rBase = unchecked((byte)((seed * 37) + 41));
        byte gBase = unchecked((byte)((seed * 73) + 89));
        byte bBase = unchecked((byte)((seed * 113) + 157));
        int offset = 0;
        for (uint y = 0; y < TextureHeight; y++)
        {
            for (uint x = 0; x < TextureWidth; x++)
            {
                buffer[offset++] = unchecked((byte)(rBase + (x * 4u)));
                buffer[offset++] = unchecked((byte)(gBase + (y * 4u)));
                buffer[offset++] = bBase;
                buffer[offset++] = 255;
            }
        }
    }

    private static void RenderCpuFallback(scoped ref FrameBuilder b, ComponentId selfId, in Style surfaceStyle)
    {
        Style fallbackContainer = surfaceStyle with
        {
            Direction = FlexDirection.Column,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            Padding = Edges.All(8f),
        };
        Style labelStyle = FallbackTextStyle();

        _ = b.OpenCol(in fallbackContainer, selfId.Value, 10u);
        _ = b.Text(in labelStyle, "Viewport probe: CPU software fallback"u8, selfId.Value, 11u);
        b.CloseCol();
    }

    private static Style SurfaceStyle(float width, float height) => Ravia.Style.Default with
    {
        Width = Dimension.Px(width),
        Height = Dimension.Px(height),
        Background = ColorToken.FromTheme(ThemeColorId.Surface),
    };

    private static Style FallbackTextStyle() => Ravia.Style.Default with
    {
        FontSize = 12f,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
    };
}
