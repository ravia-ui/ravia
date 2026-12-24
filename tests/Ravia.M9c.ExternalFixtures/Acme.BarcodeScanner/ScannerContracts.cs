using System.Diagnostics.CodeAnalysis;

namespace Acme.Scanner;

/// <summary>Operational state of an <see cref="IBarcodeScannerService"/>.</summary>
public enum ScannerState
{
    /// <summary>Scanner hardware or OS adapter is not available on this host.</summary>
    Unsupported = 0,

    /// <summary>Runtime camera permission must be granted before scanning.</summary>
    PermissionRequired = 1,

    /// <summary>Runtime camera permission was explicitly denied; do not re-prompt automatically.</summary>
    Denied = 2,

    /// <summary>The bound host window or scanner hardware disconnected or closed.</summary>
    Disconnected = 3,

    /// <summary>Scanner is bound and ready to accept scan requests.</summary>
    Ready = 4,
}

/// <summary>
/// Portable outside-framework barcode scanner service contract consumed by application code.
/// </summary>
public interface IBarcodeScannerService
{
    /// <summary>Current operational readiness of the scanner.</summary>
    ScannerState State { get; }

    /// <summary>Monotonic window generation bound to this service, or <c>0</c> when unbound.</summary>
    long BoundWindowGeneration { get; }

    /// <summary>
    /// Performs an asynchronous barcode scan, marshaling host-bound completions onto the owning UI
    /// thread and honoring <paramref name="cancellationToken"/> cleanly.
    /// </summary>
    ValueTask<string> ScanAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Exception thrown by <see cref="IBarcodeScannerService.ScanAsync"/> when scanning fails due to
/// permission denial, device disconnection, or unsupported host state (distinct from
/// <see cref="OperationCanceledException"/>).
/// </summary>
public sealed class ScannerOperationException : InvalidOperationException
{
    /// <summary>Creates a new <see cref="ScannerOperationException"/> for <paramref name="state"/>.</summary>
    public ScannerOperationException(ScannerState state, string message)
        : base(message)
    {
        State = state;
    }

    /// <summary>Creates a new <see cref="ScannerOperationException"/> with an inner exception.</summary>
    public ScannerOperationException(ScannerState state, string message, Exception? innerException)
        : base(message, innerException)
    {
        State = state;
    }

    /// <summary>Scanner state that caused the operation failure.</summary>
    public ScannerState State { get; }
}

/// <summary>
/// Value-equatable native preview configuration diffed at <c>0 B</c> steady-state GC by
/// <see cref="Ravia.NativeViewAdapter{TProps}"/>.
/// </summary>
/// <param name="DeviceIndex">Zero-based camera/scanner index.</param>
/// <param name="TorchEnabled">True when the torch/flashlight is enabled.</param>
/// <param name="OverlayLabel">Status label passed to the native preview overlay.</param>
public readonly record struct ScannerPreviewProps(int DeviceIndex, bool TorchEnabled, string OverlayLabel);

/// <summary>Shared constants for <c>Acme.BarcodeScanner</c>.</summary>
public static class AcmeScannerConstants
{
    /// <summary>Registered <see cref="Ravia.INativeViewRegistry"/> view key for the native scanner preview.</summary>
    public const string PreviewViewKey = "Acme.Scanner.Preview";
}

/// <summary>
/// Zero-GC scan payload transport implemented by native scanner preview adapters so
/// <see cref="BarcodeScannerPreview"/> can drain coalesced background scan wakeups on the UI thread.
/// </summary>
public interface IScannerPreviewEventSource
{
    /// <summary>Number of oldest unread payloads evicted because the fixed ring buffer reached capacity.</summary>
    int DroppedResultCount { get; }

    /// <summary>
    /// Dequeues the next pending barcode payload into <paramref name="payload"/> (0 B steady-state GC).
    /// </summary>
    bool TryDequeueScanned([NotNullWhen(true)] out string? payload);
}

/// <summary>
/// Fixed 16-slot circular drop-oldest ring buffer backing <see cref="IScannerPreviewEventSource"/>
/// with <c>0 B</c> steady-state GC on dequeue and thread-safe background enqueue.
/// </summary>
public sealed class ScannerResultRingBuffer : IScannerPreviewEventSource
{
    /// <summary>Fixed capacity of buffered unread scan payloads.</summary>
    public const int Capacity = 16;

    private readonly Lock _lock = new();
    private readonly string?[] _slots = new string?[Capacity];
    private int _head;
    private int _tail;
    private int _count;
    private int _droppedCount;

    /// <inheritdoc />
    public int DroppedResultCount
    {
        get
        {
            lock (_lock)
            {
                return _droppedCount;
            }
        }
    }

    /// <summary>Enqueues <paramref name="payload"/>, evicting the oldest entry if the buffer is full.</summary>
    public void Enqueue(string payload)
    {
        ArgumentException.ThrowIfNullOrEmpty(payload);
        lock (_lock)
        {
            if (_count == Capacity)
            {
                _slots[_head] = null;
                _head = (_head + 1) % Capacity;
                _count--;
                _droppedCount++;
            }

            _slots[_tail] = payload;
            _tail = (_tail + 1) % Capacity;
            _count++;
        }
    }

    /// <inheritdoc />
    public bool TryDequeueScanned([NotNullWhen(true)] out string? payload)
    {
        lock (_lock)
        {
            if (_count == 0)
            {
                payload = null;
                return false;
            }

            payload = _slots[_head]!;
            _slots[_head] = null;
            _head = (_head + 1) % Capacity;
            _count--;
            return true;
        }
    }

    /// <summary>Clears all unread payloads from the buffer.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            Array.Clear(_slots, 0, _slots.Length);
            _head = 0;
            _tail = 0;
            _count = 0;
        }
    }
}
