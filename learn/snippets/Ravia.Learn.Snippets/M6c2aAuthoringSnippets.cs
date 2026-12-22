using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;
using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Rust;
using Ravia.Testing;

namespace Ravia.Learn.Snippets;

#region Tier1ComponentContract
public sealed record DesignSystemTheme(ColorToken AccentColor, float CardRadius = 12f);

public sealed class Tier1MetricCard : RaviaComponent
{
    public StyleOverride Class { get; set; }

    public RenderFragment HeaderContent { get; set; }

    public DesignSystemTheme? Theme { get; set; }

    public string Title { get; set; } = "Active Sessions";

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        InputModality modality = b.TryReadCascadingValue(null, out ViewportInfo viewport)
            ? viewport.InputModality
            : InputModality.Pointer;
        float minHeight = ControlMetrics.ResolveMinHeight(modality, pointerHeight: 40f, touchHeight: 48f);

        Style style = Style.Default with
        {
            MinHeight = Dimension.Px(minHeight),
            Padding = Edges.Symmetric(vertical: 12f, horizontal: 16f),
            BorderRadius = Corners.All(Theme?.CardRadius ?? 12f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            BorderColor = Theme?.AccentColor ?? ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            BorderWidth = 1f,
        };
        Class.ApplyTo(ref style);

        _ = b.OpenCol(in style, selfId.Value);
        if (HeaderContent.HasValue)
        {
            HeaderContent.Invoke(ref b);
        }

        Style titleStyle = Style.Default with
        {
            FontSize = 15f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        _ = b.Text(in titleStyle, $"{Title}");
        b.CloseCol();
    }
}
#endregion

#region Tier1ZeroGcTest
public static class Tier1LibraryTestExample
{
    public static void VerifyZeroGcAndVisualLint()
    {
        using RaviaTestHost<Tier1MetricCard> host = RaviaTestHost.Create(
            new Tier1MetricCard { Title = "Throughput" },
            new RaviaTestHostOptions
            {
                LogicalWidth = 420f,
                LogicalHeight = 240f,
                DpiScale = 2f,
                InputModality = InputModality.Touch,
            });

        host.AssertNoVisualIssues();
        host.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 15);
        host.AssertIdleZeroRenders(idleChecks: 5);
    }
}
#endregion

#region Tier2CanvasAndViewport
public sealed class Tier2SparklineViewport : IGpuViewport
{
    private IGpuViewportInvalidationHost? _invalidationHost;
    private GpuPipelineHandle _pipeline;
    private bool _hasDataUpdate;

    public GpuViewportOptions Options => GpuViewportOptions.Default;

    public void AttachInvalidationHost(IGpuViewportInvalidationHost? host) => _invalidationHost = host;

    public void PushSample()
    {
        _hasDataUpdate = true;
        _invalidationHost?.RequestRedraw(); // Zero-relayout CachedViewportRedraw; 0% idle CPU between samples
    }

    public void OnGpuDeviceLost()
    {
        // Clear cached GPU handles on Android SurfaceDestroyed or dual-device handoff.
        _pipeline = default;
    }

    public void Render(ref GpuViewportRenderContext context)
    {
        if (!_hasDataUpdate && _pipeline.IsValid)
        {
            return;
        }

        _hasDataUpdate = false;
        context.Clear(0.08f, 0.10f, 0.14f, 1.0f);
    }
}

public static class Tier2CanvasAndOffscreenExample
{
    public static void DrawZeroGcSparkline(
        ref CanvasDrawContext canvas,
        float width,
        float height,
        ReadOnlySpan<float> normalizedValues)
    {
        if (normalizedValues.Length < 2)
        {
            return;
        }

        ColorToken stroke = ColorToken.FromHexRgba(0x38BDF8FFu);
        float stepX = width / (normalizedValues.Length - 1);
        for (int i = 1; i < normalizedValues.Length; i++)
        {
            float x0 = (i - 1) * stepX;
            float y0 = height * (1f - Math.Clamp(normalizedValues[i - 1], 0f, 1f));
            float x1 = i * stepX;
            float y1 = height * (1f - Math.Clamp(normalizedValues[i], 0f, 1f));
            canvas.DrawLine(x0, y0, x1, y1, strokeWidth: 2f, stroke);
        }
    }

    public static void ExportDeterministicPng(RaviaComponent page, string outputPath)
    {
        using RaviaOffscreenRenderer renderer = RaviaOffscreenRenderer.CreateStandalone(
            new OffscreenRenderOptions(width: 800, height: 450, dpiScale: 2f, theme: ThemePalettes.Dark));
        using RaviaEncodedImage png = renderer.RenderComponentToPng(page);
        png.SaveToFile(outputPath);
    }
}
#endregion

#region Tier3FederatedPlugin
public interface IBiometricAuthService
{
    ValueTask<bool> AuthenticateAsync(string reason, CancellationToken cancellationToken = default);
}

public sealed class InMemoryBiometricAuthService(bool alwaysAllow = true) : IBiometricAuthService
{
    public ValueTask<bool> AuthenticateAsync(string reason, CancellationToken cancellationToken = default)
        => ValueTask.FromResult(alwaysAllow);
}

public sealed class BiometricAuthPlugin(Func<IBridgeHostContext, IBiometricAuthService>? factory = null) : IRaviaPlugin
{
    public void Register(RaviaPluginContext context)
    {
        IBiometricAuthService service = factory?.Invoke(context.HostContext)
            ?? new InMemoryBiometricAuthService(alwaysAllow: false);
        context.Bridge.RegisterOrUpdateDefault<IBiometricAuthService>(service);
    }
}

public static class Tier3PluginRegistrationExample
{
    public static RaviaAppBuilder UseBiometricAuth(
        this RaviaAppBuilder builder,
        Func<IBridgeHostContext, IBiometricAuthService>? platformFactory = null)
        => builder.UsePlugin(new BiometricAuthPlugin(platformFactory));

    public static void SwapFakeForE2E(RaviaAppBuilder builder)
        => builder
            .UseBiometricAuth()
            .ReplaceBridgeService<IBiometricAuthService>(new InMemoryBiometricAuthService(alwaysAllow: true));
}
#endregion

#region Tier3NativeCallbackAndRust
public static unsafe class Tier3NativeInteropPatterns
{
    private static readonly RustCallbackRegistry<Action<double>> s_callbacks = new(capacity: 32);

    // Apple Swift @_cdecl -> C# [UnmanagedCallersOnly] zero-GC streaming callback.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    public static void OnNativeProgress(double fraction, ulong token)
    {
        if (s_callbacks.TryGet(token, out Action<double>? sink))
        {
            sink(fraction);
        }
    }

    // Zero-GC scoped native byte slice lease from a Rust csbindgen lane.
    public static int ChecksumZeroGcSlice(byte* ptr, nuint length)
    {
        using var lease = new RustSliceLease(ptr, length, &FreeNative);
        ReadOnlySpan<byte> bytes = lease.Span;
        int sum = 0;
        for (int i = 0; i < bytes.Length; i++)
        {
            sum += bytes[i];
        }

        return sum;
    }

    private static void FreeNative(byte* ptr, nuint length)
    {
        _ = length;
        if (ptr != null)
        {
            NativeMemory.Free(ptr);
        }
    }
}
#endregion
