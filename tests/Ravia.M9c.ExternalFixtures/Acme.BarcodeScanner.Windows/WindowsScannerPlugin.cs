using System.Diagnostics.CodeAnalysis;
using Ravia;
using Ravia.Bridge;

namespace Acme.Scanner;

/// <summary>
/// Windows <see cref="IBarcodeScannerService"/> stub bound strictly through public
/// <see cref="IWindowsHostContext"/> and <see cref="IHostWindowLifecycle"/> contracts.
/// </summary>
public sealed class WindowsBarcodeScannerService : IBarcodeScannerService, IDisposable
{
    private readonly IBridgeHostContext _host;
    private readonly IHostWindowLifecycle? _lifecycle;
    private readonly IDisposable? _lifecycleSub;
    private readonly Lock _disposeLock = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly long _windowGeneration;
    private int _state;
    private int _windowClosingOrClosed;
    private int _disposed;

    /// <summary>Creates a <see cref="WindowsBarcodeScannerService"/> bound to <paramref name="host"/>.</summary>
    public WindowsBarcodeScannerService(IBridgeHostContext host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
        if (host.TryGetHostExtension<IWindowsHostContext>(out IWindowsHostContext? winCtx))
        {
            _windowGeneration = winCtx.WindowGeneration;
            SetState(winCtx.Hwnd != 0 ? ScannerState.Ready : ScannerState.Unsupported);
        }
        else
        {
            SetState(ScannerState.Unsupported);
        }

        if (host.TryGetHostExtension<IHostWindowLifecycle>(out IHostWindowLifecycle? lifecycle))
        {
            _lifecycle = lifecycle;
            if (lifecycle.IsClosed)
            {
                Volatile.Write(ref _windowClosingOrClosed, 1);
                SetState(ScannerState.Disconnected);
            }
            else
            {
                _lifecycleSub = lifecycle.Subscribe(evt =>
                {
                    if (evt is HostWindowLifecycleEvent.Closing or HostWindowLifecycleEvent.Closed)
                    {
                        Volatile.Write(ref _windowClosingOrClosed, 1);
                        SetState(ScannerState.Disconnected);
                    }
                });
            }
        }
    }

    /// <inheritdoc />
    public ScannerState State => (ScannerState)Volatile.Read(ref _state);

    /// <inheritdoc />
    public long BoundWindowGeneration => _windowGeneration;

    /// <summary>True once <see cref="Dispose"/> has executed.</summary>
    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    /// <inheritdoc />
    public async ValueTask<string> ScanAsync(CancellationToken cancellationToken)
    {
        using CancellationTokenSource linked = CreateLinkedScanCts(cancellationToken);
        linked.Token.ThrowIfCancellationRequested();

        ScannerState currentState = State;
        if (IsDisposed || IsWindowClosingOrClosed || currentState == ScannerState.Disconnected)
        {
            SetState(ScannerState.Disconnected);
            throw new OperationCanceledException(linked.Token);
        }

        if (currentState != ScannerState.Ready)
        {
            throw new ScannerOperationException(currentState, $"Windows scanner unavailable in state {currentState}.");
        }

        await Task.Yield();
        linked.Token.ThrowIfCancellationRequested();
        if (IsDisposed || IsWindowClosingOrClosed || State == ScannerState.Disconnected)
        {
            SetState(ScannerState.Disconnected);
            throw new OperationCanceledException(linked.Token);
        }

        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenRegistration cancelReg = linked.Token.Register(
            static state => _ = ((TaskCompletionSource<string>)state!).TrySetCanceled(),
            tcs);

        bool posted = _host.TryPostMainThreadAction(() =>
        {
            if (IsDisposed || IsWindowClosingOrClosed || State == ScannerState.Disconnected)
            {
                _ = tcs.TrySetCanceled();
                return;
            }

            if (_host.TryGetHostExtension<IWindowsHostContext>(out IWindowsHostContext? currentWin) &&
                currentWin.WindowGeneration == _windowGeneration &&
                currentWin.Hwnd != 0)
            {
                _ = tcs.TrySetResult($"ACME-WIN-GEN-{currentWin.WindowGeneration}");
                return;
            }

            _ = tcs.TrySetCanceled();
        });

        if (!posted)
        {
            throw new OperationCanceledException(linked.Token);
        }

        return await tcs.Task.ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        SetState(ScannerState.Disconnected);
        _lifecycleSub?.Dispose();
        lock (_disposeLock)
        {
            _disposeCts.Cancel();
            _disposeCts.Dispose();
        }
    }

    private bool IsWindowClosingOrClosed =>
        Volatile.Read(ref _windowClosingOrClosed) != 0 || _lifecycle is { IsClosed: true };

    private void SetState(ScannerState next) => Volatile.Write(ref _state, (int)next);

    private CancellationTokenSource CreateLinkedScanCts(CancellationToken cancellationToken)
    {
        lock (_disposeLock)
        {
            if (IsDisposed || IsWindowClosingOrClosed || State == ScannerState.Disconnected)
            {
                SetState(ScannerState.Disconnected);
                throw new OperationCanceledException(cancellationToken);
            }

            return CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                _host.ShutdownToken,
                _disposeCts.Token);
        }
    }
}

/// <summary>Windows stub <see cref="NativeViewAdapter{TProps}"/> for <see cref="BarcodeScannerPreview"/>.</summary>
public sealed class WindowsScannerPreviewAdapter : NativeViewAdapter<ScannerPreviewProps>, IScannerPreviewEventSource
{
    private static int s_nextHandle = 8000;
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
/// <c>Acme.BarcodeScanner.Windows</c> (matching <c>Acme.BarcodeScanner</c> manifest
/// <c>entryPoint: "Acme.Scanner.WindowsScannerPlugin"</c>).
/// </summary>
public sealed class WindowsScannerPlugin : IRaviaPlugin, IDisposable
{
    private int _disposed;

    /// <summary>Initializes a new <see cref="WindowsScannerPlugin"/> instance.</summary>
    public WindowsScannerPlugin()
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
            () => new WindowsBarcodeScannerService(host),
            ownsLifetime: true);
        context.Bridge.RegisterNativeView<ScannerPreviewProps>(
            AcmeScannerConstants.PreviewViewKey,
            host,
            static _ => new WindowsScannerPreviewAdapter());
    }

    /// <inheritdoc />
    public void Dispose() => _ = Interlocked.Exchange(ref _disposed, 1);
}
