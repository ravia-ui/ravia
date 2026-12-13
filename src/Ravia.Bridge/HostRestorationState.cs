using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Ravia.Bridge;

/// <summary>
/// Thread-safe, NativeAOT-clean <see cref="IRestorationState"/> coordinator backed by a host
/// <see cref="IRestorationHostSource"/>. Decodes the initial snapshot once, enforces live byte budgets
/// across all buckets during <see cref="CaptureSnapshot"/>, and isolates per-participant exceptions.
/// </summary>
public sealed class HostRestorationState : IRestorationState, IDisposable
{
    private sealed class ParticipantRegistration(HostRestorationState owner, ParticipantEntry entry) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.Unregister(entry);
            }
        }
    }

    private sealed class ParticipantEntry
    {
        public required string BucketId { get; init; }
        public Action<IRestorationWriter>? Delegate { get; init; }
        public IRestorationParticipant? Participant { get; init; }
    }

    private sealed class NoOpDisposable : IDisposable
    {
        internal static readonly NoOpDisposable Instance = new();
        public void Dispose() { }
    }

    private readonly Lock _lock = new();
    private readonly IRestorationHostSource _source;
    private readonly RestorationOptions _options;
    private readonly List<ParticipantEntry> _participants = new();
    private readonly IDisposable? _saveRegistration;
    private Dictionary<string, RaviaRestorationCodec.RestorationBucketReader> _restoredBuckets;
    private bool _disposed;

    /// <summary>
    /// Creates a <see cref="HostRestorationState"/> wired to <paramref name="source"/> and <paramref name="options"/>.
    /// </summary>
    public HostRestorationState(IRestorationHostSource source, RestorationOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;
        _options = options.Normalize();
        _restoredBuckets = DecodeInitial(source.TakeInitialSnapshot(), _options.MaxTotalBytes);
        if (source.IsSupported)
        {
            _saveRegistration = source.RegisterSaveHandler(CaptureSnapshotForHost);
        }
    }

    /// <inheritdoc />
    public bool IsSupported => _source.IsSupported;

    /// <inheritdoc />
    public bool HasRestoredState
    {
        get
        {
            lock (_lock)
            {
                return _restoredBuckets.Count > 0;
            }
        }
    }

    /// <inheritdoc />
    public int MaxTotalBytes => _options.MaxTotalBytes;

    /// <summary>Normalized options applied by this restoration coordinator.</summary>
    public RestorationOptions Options => _options;

    /// <inheritdoc />
    public event Action? StateSaved;

    /// <inheritdoc />
    public bool ContainsBucket(string bucketId)
    {
        if (string.IsNullOrWhiteSpace(bucketId))
        {
            return false;
        }

        lock (_lock)
        {
            return _restoredBuckets.ContainsKey(bucketId);
        }
    }

    /// <inheritdoc />
    public bool TryConsumeBucket(string bucketId, [MaybeNullWhen(false)] out IRestorationReader reader)
    {
        if (string.IsNullOrWhiteSpace(bucketId))
        {
            reader = null;
            return false;
        }

        lock (_lock)
        {
            if (_restoredBuckets.Remove(bucketId, out RaviaRestorationCodec.RestorationBucketReader? found))
            {
                reader = found;
                return true;
            }
        }

        reader = null;
        return false;
    }

    /// <inheritdoc />
    public bool TryGetBucket(string bucketId, [MaybeNullWhen(false)] out IRestorationReader reader)
    {
        if (string.IsNullOrWhiteSpace(bucketId))
        {
            reader = null;
            return false;
        }

        lock (_lock)
        {
            if (_restoredBuckets.TryGetValue(bucketId, out RaviaRestorationCodec.RestorationBucketReader? found))
            {
                reader = found;
                return true;
            }
        }

        reader = null;
        return false;
    }

    /// <inheritdoc />
    public IDisposable RegisterParticipant(string bucketId, Action<IRestorationWriter> onSave)
    {
        if (!RaviaRestorationCodec.IsValidKey(bucketId, out _))
        {
            throw new ArgumentException("Bucket ID must be non-whitespace and at most 256 UTF-8 bytes.", nameof(bucketId));
        }

        ArgumentNullException.ThrowIfNull(onSave);
        return RegisterEntry(new ParticipantEntry { BucketId = bucketId, Delegate = onSave });
    }

    /// <inheritdoc />
    public IDisposable RegisterParticipant(string bucketId, IRestorationParticipant participant)
    {
        if (!RaviaRestorationCodec.IsValidKey(bucketId, out _))
        {
            throw new ArgumentException("Bucket ID must be non-whitespace and at most 256 UTF-8 bytes.", nameof(bucketId));
        }

        ArgumentNullException.ThrowIfNull(participant);
        return RegisterEntry(new ParticipantEntry { BucketId = bucketId, Participant = participant });
    }

    /// <inheritdoc />
    public byte[] CaptureSnapshot()
    {
        ParticipantEntry[] snapshot;
        lock (_lock)
        {
            if (_disposed)
            {
                return RaviaRestorationCodec.EncodeBuckets(
                    Array.Empty<(string, Dictionary<string, RaviaRestorationCodec.DecodedEntry>)>(),
                    RaviaRestorationCodec.HeaderBytes);
            }

            snapshot = _participants.ToArray();
        }

        byte[] bytes = CaptureFromParticipants(snapshot, _options);
        StateSaved?.Invoke();
        return bytes;
    }

    /// <inheritdoc />
    public void Clear()
    {
        lock (_lock)
        {
            _restoredBuckets.Clear();
        }

        _source.ClearPersistedSnapshot();
    }

    /// <summary>
    /// Replaces the currently loaded restored buckets from <paramref name="snapshotBytes"/>
    /// (used internally by in-memory simulation and host reload paths).
    /// </summary>
    internal bool LoadSnapshotBytes(ReadOnlySpan<byte> snapshotBytes)
    {
        if (!RaviaRestorationCodec.TryDecodeBuckets(snapshotBytes, _options.MaxTotalBytes, out Dictionary<string, RaviaRestorationCodec.RestorationBucketReader>? decoded))
        {
            return false;
        }

        lock (_lock)
        {
            _restoredBuckets = decoded;
        }

        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _participants.Clear();
            _restoredBuckets.Clear();
        }

        _saveRegistration?.Dispose();
    }

    private byte[]? CaptureSnapshotForHost() => CaptureSnapshot();

    private IDisposable RegisterEntry(ParticipantEntry entry)
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return NoOpDisposable.Instance;
            }

            _participants.Add(entry);
        }

        return new ParticipantRegistration(this, entry);
    }

    private void Unregister(ParticipantEntry entry)
    {
        lock (_lock)
        {
            _ = _participants.Remove(entry);
        }
    }

    internal static Dictionary<string, RaviaRestorationCodec.RestorationBucketReader> DecodeInitial(
        byte[]? initialSnapshot,
        int maxTotalBytes)
    {
        if (initialSnapshot is { Length: > 0 } &&
            RaviaRestorationCodec.TryDecodeBuckets(initialSnapshot, maxTotalBytes, out Dictionary<string, RaviaRestorationCodec.RestorationBucketReader>? decoded))
        {
            return decoded;
        }

        return new Dictionary<string, RaviaRestorationCodec.RestorationBucketReader>(StringComparer.Ordinal);
    }

    private static byte[] CaptureFromParticipants(
        ParticipantEntry[] participants,
        RestorationOptions options)
    {
        var bucketMap = new Dictionary<string, Dictionary<string, RaviaRestorationCodec.DecodedEntry>>(StringComparer.Ordinal);
        var orderedBuckets = new List<(string BucketId, Dictionary<string, RaviaRestorationCodec.DecodedEntry> Entries)>(participants.Length);
        var budget = new SnapshotBudget(options.MaxTotalBytes, options.MaxEntryBytes);

        for (int i = 0; i < participants.Length; i++)
        {
            ParticipantEntry entry = participants[i];
            if (!RaviaRestorationCodec.IsValidKey(entry.BucketId, out int bucketIdBytes))
            {
                continue;
            }

            bool hasExisting = bucketMap.TryGetValue(entry.BucketId, out Dictionary<string, RaviaRestorationCodec.DecodedEntry>? entries);
            bool isNewBucket = !hasExisting || entries!.Count == 0;
            entries ??= new Dictionary<string, RaviaRestorationCodec.DecodedEntry>(StringComparer.Ordinal);

            var writer = new BucketWriter(entry.BucketId, bucketIdBytes, isNewBucket, entries, budget);
            try
            {
                if (entry.Delegate is not null)
                {
                    entry.Delegate(writer);
                }
                else
                {
                    entry.Participant?.SaveState(writer);
                }
            }
            catch
            {
                // Isolate faulty participant so remaining participants still persist cleanly.
            }

            if (!hasExisting && writer.HasCommittedBucket && entries.Count > 0)
            {
                bucketMap[entry.BucketId] = entries;
                orderedBuckets.Add((entry.BucketId, entries));
            }
            else if (hasExisting && entries.Count == 0)
            {
                _ = bucketMap.Remove(entry.BucketId);
                for (int b = orderedBuckets.Count - 1; b >= 0; b--)
                {
                    if (string.Equals(orderedBuckets[b].BucketId, entry.BucketId, StringComparison.Ordinal))
                    {
                        orderedBuckets.RemoveAt(b);
                        break;
                    }
                }
            }
        }

        for (int b = orderedBuckets.Count - 1; b >= 0; b--)
        {
            if (orderedBuckets[b].Entries.Count == 0)
            {
                orderedBuckets.RemoveAt(b);
            }
        }

        return RaviaRestorationCodec.EncodeBuckets(orderedBuckets, budget.UsedBytes);
    }

    private sealed class SnapshotBudget
    {
        public readonly int MaxTotalBytes;
        public readonly int MaxEntryBytes;
        public int UsedBytes = RaviaRestorationCodec.HeaderBytes;
        public int BucketCount;

        public SnapshotBudget(int maxTotalBytes, int maxEntryBytes)
        {
            MaxTotalBytes = maxTotalBytes;
            MaxEntryBytes = maxEntryBytes;
        }

        public int RemainingBytes => Math.Max(0, MaxTotalBytes - UsedBytes);
    }

    private sealed class BucketWriter : IRestorationWriter
    {
        private readonly string _bucketId;
        private readonly int _bucketOverhead;
        private readonly Dictionary<string, RaviaRestorationCodec.DecodedEntry> _entries;
        private readonly SnapshotBudget _budget;
        private bool _bucketHeaderCharged;

        public BucketWriter(
            string bucketId,
            int bucketIdUtf8Bytes,
            bool isNewBucket,
            Dictionary<string, RaviaRestorationCodec.DecodedEntry> entries,
            SnapshotBudget budget)
        {
            _bucketId = bucketId;
            _bucketOverhead = RaviaRestorationCodec.EstimateBucketOverhead(bucketIdUtf8Bytes);
            _entries = entries;
            _budget = budget;
            _bucketHeaderCharged = !isNewBucket;
        }

        public bool HasCommittedBucket => _bucketHeaderCharged;

        public int RemainingBytes => _bucketHeaderCharged
            ? _budget.RemainingBytes
            : _budget.BucketCount >= RaviaRestorationCodec.MaxBuckets
                ? 0
                : Math.Max(0, _budget.RemainingBytes - _bucketOverhead);

        public RestorationWriteStatus TrySetString(string key, string? value)
        {
            if (value is null)
            {
                return RemoveEntryIfPresent(key);
            }

            if (!RaviaRestorationCodec.IsValidKey(key, out int keyBytes))
            {
                return RestorationWriteStatus.InvalidKey;
            }

            int payloadLen = Encoding.UTF8.GetByteCount(value);
            if (payloadLen > _budget.MaxEntryBytes)
            {
                return RestorationWriteStatus.EntryTooLarge;
            }

            if (!TryReserve(key, keyBytes, payloadLen, out int delta))
            {
                return RestorationWriteStatus.QuotaExceeded;
            }

            byte[] payload = payloadLen == 0 ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(value);
            Commit(key, RaviaRestorationCodec.ValueTag.String, payload, delta);
            return RestorationWriteStatus.Ok;
        }

        public RestorationWriteStatus TrySetInt32(string key, int value) =>
            TrySetFixed(key, RaviaRestorationCodec.ValueTag.Int32, 4, () => RaviaRestorationCodec.EncodePayloadInt32(value));

        public RestorationWriteStatus TrySetInt64(string key, long value) =>
            TrySetFixed(key, RaviaRestorationCodec.ValueTag.Int64, 8, () => RaviaRestorationCodec.EncodePayloadInt64(value));

        public RestorationWriteStatus TrySetSingle(string key, float value) =>
            TrySetFixed(key, RaviaRestorationCodec.ValueTag.Single, 4, () => RaviaRestorationCodec.EncodePayloadSingle(value));

        public RestorationWriteStatus TrySetDouble(string key, double value) =>
            TrySetFixed(key, RaviaRestorationCodec.ValueTag.Double, 8, () => RaviaRestorationCodec.EncodePayloadDouble(value));

        public RestorationWriteStatus TrySetBoolean(string key, bool value) =>
            TrySetFixed(key, RaviaRestorationCodec.ValueTag.Boolean, 1, () => RaviaRestorationCodec.EncodePayloadBoolean(value));

        public RestorationWriteStatus TrySetBytes(string key, ReadOnlySpan<byte> value)
        {
            if (!RaviaRestorationCodec.IsValidKey(key, out int keyBytes))
            {
                return RestorationWriteStatus.InvalidKey;
            }

            if (value.Length > _budget.MaxEntryBytes)
            {
                return RestorationWriteStatus.EntryTooLarge;
            }

            if (!TryReserve(key, keyBytes, value.Length, out int delta))
            {
                return RestorationWriteStatus.QuotaExceeded;
            }

            byte[] payload = value.Length == 0 ? Array.Empty<byte>() : value.ToArray();
            Commit(key, RaviaRestorationCodec.ValueTag.Bytes, payload, delta);
            return RestorationWriteStatus.Ok;
        }

        public RestorationWriteStatus TrySetStringList(string key, IReadOnlyList<string> values)
        {
            ArgumentNullException.ThrowIfNull(values);
            if (!RaviaRestorationCodec.IsValidKey(key, out int keyBytes))
            {
                return RestorationWriteStatus.InvalidKey;
            }

            if (values.Count > RaviaRestorationCodec.MaxEntriesPerBucket)
            {
                return RestorationWriteStatus.EntryTooLarge;
            }

            int payloadLen = RaviaRestorationCodec.MeasureStringListPayload(values);
            if (payloadLen > _budget.MaxEntryBytes)
            {
                return RestorationWriteStatus.EntryTooLarge;
            }

            if (!TryReserve(key, keyBytes, payloadLen, out int delta))
            {
                return RestorationWriteStatus.QuotaExceeded;
            }

            byte[] payload = RaviaRestorationCodec.EncodePayloadStringList(values, payloadLen);
            Commit(key, RaviaRestorationCodec.ValueTag.StringList, payload, delta);
            return RestorationWriteStatus.Ok;
        }

        private RestorationWriteStatus TrySetFixed(
            string key,
            RaviaRestorationCodec.ValueTag tag,
            int payloadLen,
            Func<byte[]> encodePayload)
        {
            if (!RaviaRestorationCodec.IsValidKey(key, out int keyBytes))
            {
                return RestorationWriteStatus.InvalidKey;
            }

            if (payloadLen > _budget.MaxEntryBytes)
            {
                return RestorationWriteStatus.EntryTooLarge;
            }

            if (!TryReserve(key, keyBytes, payloadLen, out int delta))
            {
                return RestorationWriteStatus.QuotaExceeded;
            }

            Commit(key, tag, encodePayload(), delta);
            return RestorationWriteStatus.Ok;
        }

        private RestorationWriteStatus RemoveEntryIfPresent(string key)
        {
            if (!RaviaRestorationCodec.IsValidKey(key, out int keyBytes))
            {
                return RestorationWriteStatus.InvalidKey;
            }

            if (_entries.Remove(key, out RaviaRestorationCodec.DecodedEntry existing))
            {
                _budget.UsedBytes -= RaviaRestorationCodec.EstimateEntryOverhead(keyBytes, existing.Payload.Length);
                if (_entries.Count == 0 && _bucketHeaderCharged)
                {
                    _budget.UsedBytes -= _bucketOverhead;
                    _budget.BucketCount = Math.Max(0, _budget.BucketCount - 1);
                    _bucketHeaderCharged = false;
                }
            }

            return RestorationWriteStatus.Ok;
        }

        private bool TryReserve(string key, int keyBytes, int payloadLen, out int byteDelta)
        {
            int newEntryCost = RaviaRestorationCodec.EstimateEntryOverhead(keyBytes, payloadLen);
            int delta = newEntryCost;

            if (_entries.TryGetValue(key, out RaviaRestorationCodec.DecodedEntry existing))
            {
                int oldEntryCost = RaviaRestorationCodec.EstimateEntryOverhead(keyBytes, existing.Payload.Length);
                delta = newEntryCost - oldEntryCost;
            }
            else if (_entries.Count >= RaviaRestorationCodec.MaxEntriesPerBucket)
            {
                byteDelta = 0;
                return false;
            }

            if (!_bucketHeaderCharged)
            {
                if (_budget.BucketCount >= RaviaRestorationCodec.MaxBuckets)
                {
                    byteDelta = 0;
                    return false;
                }

                delta += _bucketOverhead;
            }

            if ((long)_budget.UsedBytes + delta > _budget.MaxTotalBytes)
            {
                byteDelta = 0;
                return false;
            }

            byteDelta = delta;
            return true;
        }

        private void Commit(string key, RaviaRestorationCodec.ValueTag tag, byte[] payload, int delta)
        {
            _ = _bucketId;
            _entries[key] = new RaviaRestorationCodec.DecodedEntry(tag, payload);
            if (!_bucketHeaderCharged)
            {
                _bucketHeaderCharged = true;
                _budget.BucketCount++;
            }

            _budget.UsedBytes += delta;
        }
    }
}
