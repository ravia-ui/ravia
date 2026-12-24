using System.Diagnostics.CodeAnalysis;
using Ravia;
using Ravia.Bridge;

namespace Acme.Scanner;

/// <summary>
/// Deterministic in-memory <see cref="IBarcodeScannerService"/> test double supporting fixed results,
/// configurable <see cref="ScannerState"/>, bounded single-prompt permission checks, and externally
/// controlled pending scan completions for unload-cancellation tests.
/// </summary>
public sealed class InMemoryBarcodeScannerService : IBarcodeScannerService
{
    private readonly string _fixedResult;
    private readonly IPermissions? _permissions;
    private readonly Lock _pendingLock = new();
    private TaskCompletionSource<string>? _manualPendingScan;
    private ScannerState _state;
    private int _permissionPromptCount;
    private int _scanCount;

    /// <summary>Creates an <see cref="InMemoryBarcodeScannerService"/>.</summary>
    /// <param name="fixedResult">Barcode payload returned when immediate completion is enabled.</param>
    /// <param name="initialState">Initial <see cref="ScannerState"/>.</param>
    /// <param name="permissions">Optional <see cref="IPermissions"/> gate checked during <see cref="ScanAsync"/>.</param>
    public InMemoryBarcodeScannerService(
        string fixedResult = "SKU-INMEMORY-001",
        ScannerState initialState = ScannerState.Ready,
        IPermissions? permissions = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(fixedResult);
        _fixedResult = fixedResult;
        _state = initialState;
        _permissions = permissions;
    }

    /// <inheritdoc />
    public ScannerState State => _state;

    /// <inheritdoc />
    public long BoundWindowGeneration => 0;

    /// <summary>Number of runtime permission prompts triggered by <see cref="ScanAsync"/>.</summary>
    public int PermissionPromptCount => Volatile.Read(ref _permissionPromptCount);

    /// <summary>Number of successful scan completions returned by this service.</summary>
    public int ScanCount => Volatile.Read(ref _scanCount);

    /// <summary>
    /// When <c>true</c>, <see cref="ScanAsync"/> suspends until <see cref="CompletePendingScan"/> or
    /// cancellation fires (used to verify unload-during-pending-scan behavior).
    /// </summary>
    public bool RequireManualCompletion { get; set; }

    /// <summary>Updates the simulated <see cref="ScannerState"/>.</summary>
    public void SetState(ScannerState state) => _state = state;

    /// <summary>Completes the currently suspended manual scan with <paramref name="payload"/>.</summary>
    public bool CompletePendingScan(string payload)
    {
        ArgumentException.ThrowIfNullOrEmpty(payload);
        TaskCompletionSource<string>? pending;
        lock (_pendingLock)
        {
            pending = _manualPendingScan;
            _manualPendingScan = null;
        }

        if (pending is not null && pending.TrySetResult(payload))
        {
            _ = Interlocked.Increment(ref _scanCount);
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public async ValueTask<string> ScanAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_state == ScannerState.Denied)
        {
            throw new ScannerOperationException(
                ScannerState.Denied,
                "Camera permission was previously denied; manual user intervention is required.");
        }

        if (_state == ScannerState.PermissionRequired)
        {
            if (_permissions is null || !_permissions.IsSupported)
            {
                _state = ScannerState.Denied;
                throw new ScannerOperationException(
                    ScannerState.PermissionRequired,
                    "Camera permission is required and no permission provider is available.");
            }

            AppPermissionStatus current = await _permissions.CheckStatusAsync(AppPermission.Camera, cancellationToken).ConfigureAwait(false);
            if (current != AppPermissionStatus.Granted)
            {
                if (current == AppPermissionStatus.Denied)
                {
                    _state = ScannerState.Denied;
                    throw new ScannerOperationException(
                        ScannerState.Denied,
                        "Camera permission is denied; refusing to loop permission prompts.");
                }

                _ = Interlocked.Increment(ref _permissionPromptCount);
                AppPermissionStatus requested = await _permissions.RequestAsync(AppPermission.Camera, cancellationToken).ConfigureAwait(false);
                if (requested != AppPermissionStatus.Granted)
                {
                    _state = ScannerState.Denied;
                    throw new ScannerOperationException(
                        ScannerState.Denied,
                        $"Camera permission request returned {requested}.");
                }
            }

            _state = ScannerState.Ready;
        }

        if (_state != ScannerState.Ready)
        {
            throw new ScannerOperationException(_state, $"Scanner cannot scan while in state {_state}.");
        }

        if (!RequireManualCompletion)
        {
            _ = Interlocked.Increment(ref _scanCount);
            return _fixedResult;
        }

        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_pendingLock)
        {
            if (_manualPendingScan is not null)
            {
                throw new InvalidOperationException("A manual barcode scan is already pending completion.");
            }

            _manualPendingScan = tcs;
        }

        using CancellationTokenRegistration reg = cancellationToken.Register(
            static state => _ = ((TaskCompletionSource<string>)state!).TrySetCanceled(),
            tcs);
        try
        {
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            lock (_pendingLock)
            {
                if (ReferenceEquals(_manualPendingScan, tcs))
                {
                    _manualPendingScan = null;
                }
            }
        }
    }
}

/// <summary>
/// Deterministic in-memory <see cref="NativeViewAdapter{TProps}"/> test double for
/// <see cref="BarcodeScannerPreview"/> backed by a fixed 16-slot <see cref="ScannerResultRingBuffer"/>.
/// </summary>
public sealed class InMemoryScannerPreviewAdapter : NativeViewAdapter<ScannerPreviewProps>, IScannerPreviewEventSource
{
    private static int s_nextHandle = 4000;

    private readonly ScannerResultRingBuffer _ring = new();
    private nint _handle;

    /// <summary>Number of times <see cref="TryEnsureNativeViewCreated"/> executed.</summary>
    public int CreateCount { get; private set; }

    /// <summary>Number of times <see cref="OnPropsUpdated"/> executed.</summary>
    public int PropsWriteCount { get; private set; }

    /// <summary>Number of times <see cref="DisposeNativeView"/> executed.</summary>
    public int DisposeCount { get; private set; }

    /// <summary>Latest <see cref="ScannerPreviewProps"/> applied to the adapter.</summary>
    public ScannerPreviewProps LastProps { get; private set; }

    /// <inheritdoc />
    public int DroppedResultCount => _ring.DroppedResultCount;

    /// <summary>
    /// Simulates a native camera frame barcode detection from any thread, queuing
    /// <paramref name="payload"/> and posting a coalesced wakeup via
    /// <see cref="NativeViewAdapter{TProps}.NotifyStateChanged"/>.
    /// </summary>
    public void SimulateNativeScan(string payload)
    {
        if (IsDisposed)
        {
            return;
        }

        _ring.Enqueue(payload);
        NotifyStateChanged();
    }

    /// <inheritdoc />
    public bool TryDequeueScanned([NotNullWhen(true)] out string? payload) =>
        _ring.TryDequeueScanned(out payload);

    /// <inheritdoc />
    protected override bool TryEnsureNativeViewCreated()
    {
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
    }
}

/// <summary>
/// Public parameterless-constructible <see cref="IRaviaPlugin"/> registering
/// <see cref="InMemoryBarcodeScannerService"/> and <see cref="InMemoryScannerPreviewAdapter"/>
/// for headless tests and preview development.
/// </summary>
public sealed class InMemoryBarcodeScannerPlugin : IRaviaPlugin
{
    private readonly InMemoryBarcodeScannerService? _service;
    private readonly Action<InMemoryScannerPreviewAdapter>? _onAdapterCreated;

    /// <summary>Initializes a new <see cref="InMemoryBarcodeScannerPlugin"/> with default settings.</summary>
    public InMemoryBarcodeScannerPlugin()
        : this(service: null, onAdapterCreated: null)
    {
    }

    /// <summary>Initializes a new <see cref="InMemoryBarcodeScannerPlugin"/> with optional service and adapter observer.</summary>
    public InMemoryBarcodeScannerPlugin(
        InMemoryBarcodeScannerService? service,
        Action<InMemoryScannerPreviewAdapter>? onAdapterCreated = null)
    {
        _service = service;
        _onAdapterCreated = onAdapterCreated;
    }

    /// <inheritdoc />
    public void Register(RaviaPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        InMemoryBarcodeScannerService service = _service ?? new InMemoryBarcodeScannerService();
        context.Bridge.RegisterOrUpdateDefault<IBarcodeScannerService>(service, ownsLifetime: false);
        context.Bridge.RegisterNativeView<ScannerPreviewProps>(
            AcmeScannerConstants.PreviewViewKey,
            context.HostContext,
            _ =>
            {
                var adapter = new InMemoryScannerPreviewAdapter();
                _onAdapterCreated?.Invoke(adapter);
                return adapter;
            });
    }
}

/// <summary>Fluent helpers registering the in-memory barcode scanner test double.</summary>
public static class InMemoryBarcodeScannerExtensions
{
    /// <summary>Registers <see cref="InMemoryBarcodeScannerPlugin"/> on <paramref name="builder"/>.</summary>
    public static RaviaAppBuilder UseInMemoryBarcodeScanner(
        this RaviaAppBuilder builder,
        InMemoryBarcodeScannerService? service = null,
        Action<InMemoryScannerPreviewAdapter>? onAdapterCreated = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.UsePlugin(new InMemoryBarcodeScannerPlugin(service, onAdapterCreated));
    }
}
