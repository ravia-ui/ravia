using System.Diagnostics.CodeAnalysis;
using Ravia;
using Ravia.Bridge;

namespace Acme.Scanner;

/// <summary>
/// Apple (<c>macOS</c>/<c>iOS</c>) <see cref="IBarcodeScannerService"/> bound strictly through
/// public <see cref="IMacOsWindowContext"/>, <see cref="IHostWindowLifecycle"/>,
/// <see cref="IBridgeHostContext.TryPostMainThreadAction"/>, and <see cref="IPermissions"/>.
/// </summary>
public sealed class AppleBarcodeScannerService : IBarcodeScannerService, IDisposable
{
    private readonly IBridgeHostContext _host;
    private readonly IPermissions? _permissions;
    private readonly IHostWindowLifecycle? _lifecycle;
    private readonly IDisposable? _lifecycleSub;
    private readonly Lock _disposeLock = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly long _windowGeneration;
    private int _state;
    private int _windowClosingOrClosed;
    private int _permissionPromptCount;
    private int _disposed;

    /// <summary>Creates an <see cref="AppleBarcodeScannerService"/> bound to <paramref name="host"/>.</summary>
    public AppleBarcodeScannerService(IBridgeHostContext host, IPermissions? permissions = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
        _permissions = permissions;

        if (host.TryGetHostExtension<IMacOsWindowContext>(out IMacOsWindowContext? macCtx))
        {
            _windowGeneration = macCtx.WindowGeneration;
            SetState(macCtx.NsWindowHandle != 0 ? ScannerState.Ready : ScannerState.Unsupported);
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

    /// <summary>Number of runtime camera permission prompts issued by this service.</summary>
    public int PermissionPromptCount => Volatile.Read(ref _permissionPromptCount);

    /// <summary>
    /// Optional delay hook invoked before posting completion onto the main thread (used by tests to
    /// exercise window close or component unmount during a pending scan).
    /// </summary>
    public Func<CancellationToken, Task>? BeforeMainThreadPostAsync { get; set; }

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

        if (currentState == ScannerState.Denied)
        {
            throw new ScannerOperationException(
                ScannerState.Denied,
                "Camera permission was previously denied on this Apple host.");
        }

        if (currentState == ScannerState.Unsupported)
        {
            throw new ScannerOperationException(
                ScannerState.Unsupported,
                "Apple barcode scanner requires an active macOS/iOS window context.");
        }

        if (_permissions is { IsSupported: true })
        {
            AppPermissionStatus current = await _permissions
                .CheckStatusAsync(AppPermission.Camera, linked.Token)
                .ConfigureAwait(false);
            if (IsDisposed || IsWindowClosingOrClosed)
            {
                SetState(ScannerState.Disconnected);
                throw new OperationCanceledException(linked.Token);
            }

            if (current == AppPermissionStatus.Denied)
            {
                SetState(ScannerState.Denied);
                throw new ScannerOperationException(
                    ScannerState.Denied,
                    "Camera permission is denied; refusing to loop permission prompts.");
            }

            if (current != AppPermissionStatus.Granted)
            {
                SetState(ScannerState.PermissionRequired);
                _ = Interlocked.Increment(ref _permissionPromptCount);
                AppPermissionStatus requested = await _permissions
                    .RequestAsync(AppPermission.Camera, linked.Token)
                    .ConfigureAwait(false);
                if (IsDisposed || IsWindowClosingOrClosed)
                {
                    SetState(ScannerState.Disconnected);
                    throw new OperationCanceledException(linked.Token);
                }

                if (requested != AppPermissionStatus.Granted)
                {
                    SetState(ScannerState.Denied);
                    throw new ScannerOperationException(
                        ScannerState.Denied,
                        $"Camera permission request was not granted ({requested}).");
                }

                SetState(ScannerState.Ready);
            }
        }

        if (BeforeMainThreadPostAsync is { } hook)
        {
            await hook(linked.Token).ConfigureAwait(false);
        }
        else
        {
            await Task.Yield();
        }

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

            if (_host.TryGetHostExtension<IMacOsWindowContext>(out IMacOsWindowContext? currentMac) &&
                currentMac.WindowGeneration == _windowGeneration &&
                currentMac.NsWindowHandle != 0)
            {
                _ = tcs.TrySetResult($"ACME-APPLE-GEN-{currentMac.WindowGeneration}");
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
/// Apple <see cref="NativeViewAdapter{TProps}"/> for <see cref="BarcodeScannerPreview"/> bound to
/// a window's <see cref="IHostWindowLifecycle"/> and backed by a fixed 16-slot
/// <see cref="ScannerResultRingBuffer"/> (<c>0 B</c> steady-state GC).
/// </summary>
public sealed class AppleScannerPreviewAdapter : NativeViewAdapter<ScannerPreviewProps>, IScannerPreviewEventSource
{
    private static int s_nextHandle = 7000;

    private readonly ScannerResultRingBuffer _ring = new();
    private readonly IHostWindowLifecycle? _lifecycle;
    private readonly IDisposable? _lifecycleSub;
    private nint _handle;
    private int _windowClosed;

    /// <summary>Creates an <see cref="AppleScannerPreviewAdapter"/> bound to <paramref name="host"/>.</summary>
    public AppleScannerPreviewAdapter(IBridgeHostContext host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (host.TryGetHostExtension<IMacOsWindowContext>(out IMacOsWindowContext? macCtx))
        {
            BoundWindowGeneration = macCtx.WindowGeneration;
        }

        if (host.TryGetHostExtension<IHostWindowLifecycle>(out IHostWindowLifecycle? lifecycle))
        {
            _lifecycle = lifecycle;
            if (lifecycle.IsClosed)
            {
                _windowClosed = 1;
            }
            else
            {
                _lifecycleSub = lifecycle.Subscribe(evt =>
                {
                    if (evt is HostWindowLifecycleEvent.Closing or HostWindowLifecycleEvent.Closed)
                    {
                        Volatile.Write(ref _windowClosed, 1);
                        _ring.Clear();
                    }
                });
            }
        }
    }

    /// <summary>Window generation captured when this preview adapter was created.</summary>
    public long BoundWindowGeneration { get; }

    /// <summary>Number of times <see cref="TryEnsureNativeViewCreated"/> executed.</summary>
    public int CreateCount { get; private set; }

    /// <summary>Number of times <see cref="OnPropsUpdated"/> executed.</summary>
    public int PropsWriteCount { get; private set; }

    /// <summary>Number of times <see cref="DisposeNativeView"/> executed.</summary>
    public int DisposeCount { get; private set; }

    /// <summary>Latest <see cref="ScannerPreviewProps"/> applied to the native view.</summary>
    public ScannerPreviewProps LastProps { get; private set; }

    /// <inheritdoc />
    public int DroppedResultCount => _ring.DroppedResultCount;

    /// <summary>
    /// Simulates a native camera frame barcode callback from any thread. Silently ignored once the
    /// adapter is disposed or its bound window has closed.
    /// </summary>
    public bool TryEmitNativeScan(string payload, long sourceWindowGeneration)
    {
        if (IsDisposed ||
            Volatile.Read(ref _windowClosed) != 0 ||
            _lifecycle is { IsClosed: true } ||
            (BoundWindowGeneration != 0 && sourceWindowGeneration != BoundWindowGeneration))
        {
            return false;
        }

        _ring.Enqueue(payload);
        NotifyStateChanged();
        return true;
    }

    /// <inheritdoc />
    public bool TryDequeueScanned([NotNullWhen(true)] out string? payload) =>
        _ring.TryDequeueScanned(out payload);

    /// <inheritdoc />
    protected override bool TryEnsureNativeViewCreated()
    {
        if (Volatile.Read(ref _windowClosed) != 0 || _lifecycle is { IsClosed: true })
        {
            return false;
        }

        CreateCount++;
        _handle = Interlocked.Increment(ref s_nextHandle);
        return true;
    }

    /// <inheritdoc />
    protected override nint GetNativeViewHandle() => _handle;

    /// <inheritdoc />
    protected override void OnPropsUpdated(in ScannerPreviewProps previous, in ScannerPreviewProps next, bool isInitial)
    {
        _ = previous;
        _ = isInitial;
        PropsWriteCount++;
        LastProps = next;
    }

    /// <inheritdoc />
    protected override void DisposeNativeView()
    {
        DisposeCount++;
        _handle = 0;
        _ring.Clear();
        _lifecycleSub?.Dispose();
    }
}

/// <summary>
/// Public parameterless-constructible <see cref="IRaviaPlugin"/> entrypoint for
/// <c>Acme.BarcodeScanner.Apple</c> (matching <c>Acme.BarcodeScanner</c> manifest
/// <c>entryPoint: "Acme.Scanner.AppleScannerPlugin"</c>).
/// </summary>
public sealed class AppleScannerPlugin : IRaviaPlugin, IDisposable
{
    private readonly Action<AppleBarcodeScannerService>? _onServiceCreated;
    private readonly Action<AppleScannerPreviewAdapter>? _onAdapterCreated;
    private int _disposed;

    /// <summary>Initializes a new <see cref="AppleScannerPlugin"/> instance.</summary>
    public AppleScannerPlugin()
        : this(onServiceCreated: null, onAdapterCreated: null)
    {
    }

    /// <summary>Initializes a new <see cref="AppleScannerPlugin"/> with optional creation observers.</summary>
    public AppleScannerPlugin(
        Action<AppleBarcodeScannerService>? onServiceCreated,
        Action<AppleScannerPreviewAdapter>? onAdapterCreated = null)
    {
        _onServiceCreated = onServiceCreated;
        _onAdapterCreated = onAdapterCreated;
    }

    /// <summary>True once <see cref="Dispose"/> has executed.</summary>
    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    /// <inheritdoc />
    public void Register(RaviaPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        IBridgeHostContext host = context.HostContext;
        RaviaBridgeServices bridge = context.Bridge;

        bridge.RegisterOrUpdateDefault<IBarcodeScannerService>(
            () =>
            {
                _ = bridge.TryGetService<IPermissions>(out IPermissions? permissions);
                var service = new AppleBarcodeScannerService(host, permissions);
                _onServiceCreated?.Invoke(service);
                return service;
            },
            ownsLifetime: true);

        bridge.RegisterNativeView<ScannerPreviewProps>(
            AcmeScannerConstants.PreviewViewKey,
            host,
            hostCtx =>
            {
                var adapter = new AppleScannerPreviewAdapter(hostCtx);
                _onAdapterCreated?.Invoke(adapter);
                return adapter;
            });
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _ = Interlocked.Exchange(ref _disposed, 1);
    }
}
