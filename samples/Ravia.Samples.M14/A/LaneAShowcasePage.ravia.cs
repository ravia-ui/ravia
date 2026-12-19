using Ravia.Gpu;

namespace Ravia.Samples.M14.A;

/// <summary>
/// Interactive Lane A (<c>A7a</c> / <c>M14a.1</c>) showcase demonstrating native capability query,
/// clipped rounded <c>&lt;Image&gt;</c>, per-side borders, typography/input, degraded M13 fallback,
/// and live zero-<c>wgpu</c> <see cref="RaviaSoftwareRenderer"/> CPU snapshot capture.
/// </summary>
public partial class LaneAShowcasePage : RaviaComponent
{
    private readonly RaviaNativeRendererCapabilities _capabilities;
    private readonly string _statusSummary;
    private ImageFit _imageFit = ImageFit.Contain;
    private string _sampleText = "Ravia tiny-skia CPU";
    private string _snapshotReadout = "No CPU snapshot captured yet";

    /// <summary>
    /// Initializes the Lane A showcase and caches native capability text once (0 B per-render GC).
    /// </summary>
    public LaneAShowcasePage()
    {
        _capabilities = RaviaSoftwareRenderer.QueryNativeCapabilities();
        _statusSummary =
            $"Status: A7a tiny-skia CPU ready (Compiled={_capabilities.IsSoftwareCompiled}, Max={_capabilities.MaxCpuWidth}px, Budget={_capabilities.MaxCpuBufferMiB}MiB, Cache={_capabilities.DefaultCpuImageCacheMiB}MiB)";
    }

    private string StatusSummary => _statusSummary;

    private string FitModeLabel => _imageFit == ImageFit.Contain ? "Contain" : "Cover";

    private string FitToggleLabel => _imageFit == ImageFit.Contain ? "Fit: Contain" : "Fit: Cover";

    private void ToggleImageFit()
    {
        _imageFit = _imageFit == ImageFit.Contain ? ImageFit.Cover : ImageFit.Contain;
        StateHasChanged();
    }

    private void CaptureCpuSnapshot()
    {
        if (!_capabilities.IsSoftwareCompiled)
        {
            _snapshotReadout = "CPU renderer not compiled in this build";
            StateHasChanged();
            return;
        }

        const uint width = 240;
        const uint height = 96;
        var opts = new RaviaSoftwareRendererOptions
        {
            Width = width,
            Height = height,
            PreferredFormat = RaviaCpuPixelFormat.Bgra8Premul,
            Flags = 0,
            MaxImageCacheBytes = CpuPixelBufferBounds.DefaultImageCacheBytes,
        };

        using var context = new RaviaGpuContext();
        using var arena = new FrameArena();
        arena.SetRenderCapabilities(RenderCapabilities.None);
        using var renderer = new RaviaSoftwareRenderer(in opts);

        FrameBuilder ui = arena.BeginFrame(width, height, 1f);
        Style rootStyle = Style.Default with
        {
            Width = Dimension.Px(width),
            Height = Dimension.Px(height),
            Direction = FlexDirection.Column,
            Padding = Edges.All(12f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            BorderRadius = Corners.All(12f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
        };
        _ = ui.OpenCol(in rootStyle, 1u, 1u);
        Style textStyle = Style.Default with
        {
            FontSize = 14f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        _ = ui.Text(in textStyle, $"{_sampleText}", 1u, 2u);
        ui.CloseCol();

        ThemePalette palette = ThemePalettes.Dark;
        RaviaStatus renderStatus = renderer.RenderFrame(context, arena, in palette, out RaviaRenderStats stats);
        if (renderStatus != RaviaStatus.Ok)
        {
            _snapshotReadout = $"Render failed: {renderStatus}";
            StateHasChanged();
            return;
        }

        uint generation = 0;
        uint stride = 0;
        RaviaCpuPixelFormat fmt = RaviaCpuPixelFormat.Rgba8Premul;
        int nonZeroPixels = 0;
        if (renderer.AcquireFrameLease(out RaviaCpuPixelLease lease) == RaviaStatus.Ok)
        {
            using (lease)
            {
                RaviaCpuPixelBufferView view = lease.View;
                generation = view.Generation;
                stride = view.StrideBytes;
                fmt = view.PixelFormat;
                nonZeroPixels = CountNonZeroAlphaPixels(in view);
            }
        }

        ulong cacheBytes = renderer.TryGetImageCacheStats(out RaviaImageCacheStats cacheStats)
            ? cacheStats.ResidentBytes
            : 0UL;

        _snapshotReadout = $"Gen={generation} · {fmt} · Stride={stride}B · Draws={stats.DrawCalls} · Px={nonZeroPixels} · Cache={cacheBytes}B";
        StateHasChanged();
    }

    private static unsafe int CountNonZeroAlphaPixels(in RaviaCpuPixelBufferView view)
    {
        if (view.DataPtr == 0 || view.ByteLength == 0)
        {
            return 0;
        }

        ReadOnlySpan<byte> pixels = new((void*)view.DataPtr, checked((int)view.ByteLength));
        int count = 0;
        for (int i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] > 0)
            {
                count++;
            }
        }

        return count;
    }
}
