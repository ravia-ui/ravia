using Ravia;

namespace Acme.Scanner;

/// <summary>
/// Portable <c>&lt;BarcodeScannerPreview&gt;</c> component wrapping
/// <see cref="NativeView{TProps}"/> (<c>ViewKey="Acme.Scanner.Preview"</c>) with
/// post-<c>RenderChild</c> event draining, <see cref="RaviaCallback{T}"/> delivery,
/// <c>0 B</c> steady-state GC, and an automatic portable placeholder fallback when native preview
/// hosting is unavailable (for example under Linux Wayland service-only adapters).
/// </summary>
public sealed class BarcodeScannerPreview : RaviaComponent
{
    private static readonly RenderFragmentDelegate s_renderPortableFallback = RenderPortableFallback;

    private readonly RenderFragmentDelegate _cachedFallbackDelegate;
    private NativeView<ScannerPreviewProps>? _nativeView;
    private CancellationTokenSource? _ownedOperationCts;

    /// <summary>Initializes a new <see cref="BarcodeScannerPreview"/> component.</summary>
    public BarcodeScannerPreview()
    {
        _cachedFallbackDelegate = s_renderPortableFallback;
    }

    /// <summary>Typed preview configuration diffed at <c>0 B</c> steady-state GC.</summary>
    [Parameter]
    public ScannerPreviewProps Props { get; set; } = new(DeviceIndex: 0, TorchEnabled: false, OverlayLabel: string.Empty);

    /// <summary>Zero-GC callback invoked once per scanned barcode payload drained from the active adapter.</summary>
    [Parameter]
    public RaviaCallback<string> OnScanned { get; set; }

    /// <summary>When <c>true</c>, hides the native preview without disposing its adapter.</summary>
    [Parameter]
    public bool Hidden { get; set; }

    /// <summary>Optional accessibility label applied to the native preview host.</summary>
    [Parameter]
    public string? AccessibilityLabel { get; set; }

    /// <summary>Optional style override applied to the preview surface.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Currently mounted child <see cref="NativeView{TProps}"/>, or <c>null</c> before first render.</summary>
    public NativeView<ScannerPreviewProps>? HostedNativeView => _nativeView;

    /// <summary>True when a native preview adapter is currently mounted and active.</summary>
    public bool IsNativePreviewActive => _nativeView is { ActiveAdapter: not null } && !Hidden;

    /// <summary>True when the preview is displaying its portable placeholder fallback.</summary>
    public bool IsPortableFallbackActive => !Hidden && _nativeView is { ActiveAdapter: null };

    /// <summary>
    /// Starts an asynchronous scan bound to this component's lifetime so unmounting cancels any
    /// in-flight scan cleanly (never called during <see cref="Render"/>).
    /// </summary>
    public ValueTask<string> StartOwnedScanAsync(CancellationToken externalCancellation = default)
    {
        if (IsUnmounted)
        {
            return ValueTask.FromCanceled<string>(new CancellationToken(canceled: true));
        }

        if (!Bridge.TryGetService<IBarcodeScannerService>(out IBarcodeScannerService? service) || service is null)
        {
            throw new ScannerOperationException(
                ScannerState.Unsupported,
                "No IBarcodeScannerService is registered on the active Ravia bridge.");
        }

        CancellationTokenSource owned = _ownedOperationCts ??= new CancellationTokenSource();
        if (!externalCancellation.CanBeCanceled)
        {
            return service.ScanAsync(owned.Token);
        }

        return ScanWithLinkedTokenAsync(service, owned.Token, externalCancellation);
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        // Never check or request runtime permissions during Render (D-EXT-6).
        ComponentId selfId = b.OwnerId;

        if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 1u, out NativeView<ScannerPreviewProps>? nativeView, out ComponentId childId))
        {
            nativeView = new NativeView<ScannerPreviewProps>();
            childId = b.MountChild(selfId, callSiteId: 1u, stableKey: 1u, nativeView);
        }

        _nativeView = nativeView;
        nativeView.ViewKey = AcmeScannerConstants.PreviewViewKey;
        nativeView.Props = Props;
        nativeView.Hidden = Hidden;
        nativeView.AccessibilityLabel = AccessibilityLabel ?? "Barcode scanner preview";
        nativeView.Style = Style;
        nativeView.UnsupportedFallback = new RenderFragment(this, selfId, _cachedFallbackDelegate, scopeKey: 1u);

        // Render child BEFORE draining so frame-1 ReconcileAdapter() runs before event inspection (D-EXT-4).
        b.RenderChild(nativeView, childId, paramsChanged: true);

        if (!Hidden && nativeView.ActiveAdapter is IScannerPreviewEventSource eventSource)
        {
            while (eventSource.TryDequeueScanned(out string? payload))
            {
                OnScanned.Invoke(payload);
            }
        }
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        CancellationTokenSource? cts = Interlocked.Exchange(ref _ownedOperationCts, null);
        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            finally
            {
                cts.Dispose();
            }
        }

        _nativeView = null;
        base.OnUnmount();
    }

    private static async ValueTask<string> ScanWithLinkedTokenAsync(
        IBarcodeScannerService service,
        CancellationToken ownedToken,
        CancellationToken externalToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ownedToken, externalToken);
        return await service.ScanAsync(linked.Token).ConfigureAwait(false);
    }

    private static void RenderPortableFallback(
        object owner,
        scoped ref FrameBuilder b,
        ComponentId ownerId,
        uint scopeKey)
    {
        _ = owner;
        Style containerStyle = FallbackContainerStyle();
        Style labelStyle = FallbackTextStyle();
        _ = b.OpenCol(in containerStyle, ownerId.Value, scopeKey + 10u);
        _ = b.Text(in labelStyle, "Scanner preview unavailable on this platform"u8, ownerId.Value, scopeKey + 11u);
        b.CloseCol();
    }

    private static Style FallbackContainerStyle() => Ravia.Style.Default with
    {
        Width = Dimension.Percent(100f),
        Height = Dimension.Percent(100f),
        AlignItems = AlignItems.Center,
        JustifyContent = JustifyContent.Center,
        Background = ColorToken.FromTheme(ThemeColorId.Surface),
        Padding = Edges.All(12f),
    };

    private static Style FallbackTextStyle() => Ravia.Style.Default with
    {
        FontSize = 13f,
        TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
    };
}
