using Acme.Scanner;
using Ravia;
using Ravia.Bridge;

namespace Community.Acme;

/// <summary>
/// Community Linux service-only <see cref="IBarcodeScannerService"/> replacement over public
/// <see cref="ILinuxHostContext"/> (handles both Wayland <c>SupportsNativeViewEmbedding == false</c>
/// and non-dereferenced X11 Window XIDs without registering any native preview adapter).
/// </summary>
public sealed class LinuxBarcodeScannerService : IBarcodeScannerService, IDisposable
{
    private readonly IBridgeHostContext _host;
    private readonly IHostWindowLifecycle? _lifecycle;
    private readonly IDisposable? _lifecycleSub;
    private readonly Lock _disposeLock = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly long _windowGeneration;
    private readonly LinuxDisplayBackend _backend;
    private int _state;
    private int _windowClosingOrClosed;
    private int _disposed;

    /// <summary>Creates a <see cref="LinuxBarcodeScannerService"/> bound to <paramref name="host"/>.</summary>
    public LinuxBarcodeScannerService(IBridgeHostContext host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;

        if (host.TryGetHostExtension<ILinuxHostContext>(out ILinuxHostContext? linuxCtx))
        {
            _backend = linuxCtx.Backend;
            _windowGeneration = linuxCtx.WindowGeneration;
            // Wayland and X11 both provide usable service scanning without dereferencing PrimaryHandle.
            SetState(linuxCtx.Backend is LinuxDisplayBackend.Wayland or LinuxDisplayBackend.X11
                ? ScannerState.Ready
                : ScannerState.Unsupported);
        }
        else
        {
            _backend = LinuxDisplayBackend.None;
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

    /// <summary>Active display backend detected from <see cref="ILinuxHostContext"/>.</summary>
    public LinuxDisplayBackend DisplayBackend => _backend;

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
            throw new ScannerOperationException(
                currentState,
                $"Community Linux scanner cannot scan in state {currentState}.");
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

            if (_host.TryGetHostExtension<ILinuxHostContext>(out ILinuxHostContext? currentLinux) &&
                currentLinux.WindowGeneration == _windowGeneration &&
                currentLinux.Backend is LinuxDisplayBackend.Wayland or LinuxDisplayBackend.X11)
            {
                // Format X11 XID / Wayland handle numerically only — never dereference X11 XIDs.
                _ = tcs.TrySetResult(
                    $"COMMUNITY-LINUX-{currentLinux.Backend}-GEN-{currentLinux.WindowGeneration}-H{(long)currentLinux.PrimaryHandle}");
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

/// <summary>
/// Public parameterless-constructible <see cref="IRaviaPlugin"/> entrypoint for
/// <c>Community.Acme.Scanner.Linux</c> (matching <c>ravia/ravia.plugin.json</c>
/// <c>entryPoint: "Community.Acme.LinuxScannerPlugin"</c>).
/// Intentionally registers ONLY <see cref="IBarcodeScannerService"/> (no native preview adapter).
/// </summary>
public sealed class LinuxScannerPlugin : IRaviaPlugin, IDisposable
{
    private int _disposed;

    /// <summary>Initializes a new <see cref="LinuxScannerPlugin"/> instance.</summary>
    public LinuxScannerPlugin()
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
            () => new LinuxBarcodeScannerService(host),
            ownsLifetime: true);
        // Service-only adapter: intentionally does NOT register AcmeScannerConstants.PreviewViewKey
        // so <BarcodeScannerPreview> degrades cleanly to its portable fallback on Wayland/X11.
    }

    /// <inheritdoc />
    public void Dispose() => _ = Interlocked.Exchange(ref _disposed, 1);
}
