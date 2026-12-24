using System.Diagnostics.CodeAnalysis;
using Ravia;
using Ravia.Bridge;

namespace Acme.Scanner;

/// <summary>Android stub <see cref="IBarcodeScannerService"/> fixture (no Android workload required).</summary>
public sealed class AndroidBarcodeScannerService : IBarcodeScannerService, IDisposable
{
    private readonly IBridgeHostContext _host;
    private int _state = (int)ScannerState.Ready;
    private int _disposed;

    /// <summary>Creates an <see cref="AndroidBarcodeScannerService"/> bound to <paramref name="host"/>.</summary>
    public AndroidBarcodeScannerService(IBridgeHostContext host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
    }

    /// <inheritdoc />
    public ScannerState State => (ScannerState)Volatile.Read(ref _state);

    /// <inheritdoc />
    public long BoundWindowGeneration => 0;

    /// <inheritdoc />
    public ValueTask<string> ScanAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_host.ShutdownToken.IsCancellationRequested || Volatile.Read(ref _disposed) != 0)
        {
            CancellationToken canceledToken = _host.ShutdownToken.IsCancellationRequested
                ? _host.ShutdownToken
                : new CancellationToken(canceled: true);
            return ValueTask.FromCanceled<string>(canceledToken);
        }

        return ValueTask.FromResult("ACME-ANDROID-001");
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            Volatile.Write(ref _state, (int)ScannerState.Disconnected);
        }
    }
}

/// <summary>Android stub <see cref="NativeViewAdapter{TProps}"/> for <see cref="BarcodeScannerPreview"/>.</summary>
public sealed class AndroidScannerPreviewAdapter : NativeViewAdapter<ScannerPreviewProps>, IScannerPreviewEventSource
{
    private static int s_nextHandle = 9000;
    private readonly ScannerResultRingBuffer _ring = new();
    private nint _handle;

    /// <inheritdoc />
    public int DroppedResultCount => _ring.DroppedResultCount;

    /// <inheritdoc />
    public bool TryDequeueScanned([NotNullWhen(true)] out string? payload) =>
        _ring.TryDequeueScanned(out payload);

    /// <inheritdoc />
    protected override bool TryEnsureNativeViewCreated()
    {
        _handle = Interlocked.Increment(ref s_nextHandle);
        return true;
    }

    /// <inheritdoc />
    protected override nint GetNativeViewHandle() => _handle;

    /// <inheritdoc />
    protected override void OnPropsUpdated(in ScannerPreviewProps previous, in ScannerPreviewProps next, bool isInitial)
    {
        _ = previous;
        _ = next;
        _ = isInitial;
    }

    /// <inheritdoc />
    protected override void DisposeNativeView()
    {
        _handle = 0;
        _ring.Clear();
    }
}

/// <summary>
/// Public parameterless-constructible <see cref="IRaviaPlugin"/> entrypoint for
/// <c>Acme.BarcodeScanner.Android</c> (matching <c>Acme.BarcodeScanner</c> manifest
/// <c>entryPoint: "Acme.Scanner.AndroidScannerPlugin"</c>).
/// </summary>
public sealed class AndroidScannerPlugin : IRaviaPlugin, IDisposable
{
    private int _disposed;

    /// <summary>Initializes a new <see cref="AndroidScannerPlugin"/> instance.</summary>
    public AndroidScannerPlugin()
    {
    }

    /// <summary>True once <see cref="Dispose"/> has executed.</summary>
    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    /// <inheritdoc />
    public void Register(RaviaPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        IBridgeHostContext host = context.HostContext;
        context.Bridge.RegisterOrUpdateDefault<IBarcodeScannerService>(
            () => new AndroidBarcodeScannerService(host),
            ownsLifetime: true);
        context.Bridge.RegisterNativeView<ScannerPreviewProps>(
            AcmeScannerConstants.PreviewViewKey,
            host,
            static _ => new AndroidScannerPreviewAdapter());
    }

    /// <inheritdoc />
    public void Dispose() => _ = Interlocked.Exchange(ref _disposed, 1);
}
