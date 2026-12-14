using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Ravia.Sqlite;

/// <summary>
/// Zero-GC table-scoped <see cref="IRaviaObservable"/> signaled whenever a committed transaction
/// modifies the associated SQLite table on its owning <see cref="SqliteDatabase"/>.
/// </summary>
public sealed class SqliteTableObservable : RaviaObservable
{
    private long _changeVersion;

    internal SqliteTableObservable(string tableName)
    {
        TableName = tableName;
    }

    /// <summary>SQLite table name (or <c>"*"</c> for the wildcard database-wide observable).</summary>
    public string TableName { get; }

    /// <summary>Monotonically increasing commit counter incremented on each observed write.</summary>
    public long ChangeVersion => Volatile.Read(ref _changeVersion);

    internal void IncrementVersionAndNotify()
    {
        _ = Interlocked.Increment(ref _changeVersion);
        NotifyChanged();
    }
}

/// <summary>
/// Composite <see cref="IRaviaObservable"/> aggregating multiple <see cref="SqliteTableObservable"/>s
/// so a component can observe a join query across multiple tables via a single <c>Observe(...)</c> call.
/// </summary>
public sealed class SqliteCompositeTableObservable : RaviaObservable, IRaviaObserver, IDisposable
{
    private readonly SqliteTableObservable[] _tables;
    private long _changeVersion;
    private long _lastHandledFlushId;
    private int _disposed;

    internal SqliteCompositeTableObservable(SqliteTableObservable[] tables)
    {
        _tables = tables;
        for (int i = 0; i < _tables.Length; i++)
        {
            _tables[i].Subscribe(this);
        }
    }

    /// <summary>Monotonically increasing version bumped whenever any observed table commits.</summary>
    public long ChangeVersion => Volatile.Read(ref _changeVersion);

    /// <inheritdoc />
    void IRaviaObserver.OnObservableChanged()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        long activeFlushId = SqliteFlushContext.CurrentFlushId;
        if (activeFlushId != 0 && Volatile.Read(ref _lastHandledFlushId) == activeFlushId)
        {
            return;
        }

        if (activeFlushId != 0)
        {
            Volatile.Write(ref _lastHandledFlushId, activeFlushId);
        }

        _ = Interlocked.Increment(ref _changeVersion);
        NotifyChanged();
    }

    /// <summary>Unsubscribes from all underlying table observables.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        for (int i = 0; i < _tables.Length; i++)
        {
            _tables[i].Unsubscribe(this);
        }
    }
}

/// <summary>
/// Atomic stack-only snapshot returned by <see cref="SqliteLiveQuery{T}.GetSnapshot"/> exposing
/// a zero-GC <see cref="ReadOnlySpan{T}"/> of rows, matching <see cref="Count"/>, and any refresh error.
/// </summary>
public readonly ref struct SqliteLiveSnapshot<T>
{
    /// <summary>Empty snapshot containing 0 rows and no error.</summary>
    public static SqliteLiveSnapshot<T> Empty => default;

    /// <summary>Creates a snapshot over <paramref name="rows"/> and optional <paramref name="lastError"/>.</summary>
    public SqliteLiveSnapshot(ReadOnlySpan<T> rows, SqliteException? lastError = null)
    {
        Rows = rows;
        LastError = lastError;
    }

    /// <summary>Zero-GC contiguous span of materialized rows.</summary>
    public ReadOnlySpan<T> Rows { get; }

    /// <summary>Row count matching <see cref="Rows"/>.</summary>
    public int Count => Rows.Length;

    /// <summary>Most recent <see cref="SqliteException"/> encountered during a render-path refresh, or <c>null</c>.</summary>
    public SqliteException? LastError { get; }
}

/// <summary>
/// Zero-GC-render reactive query bound to one or more SQLite tables.
/// Components bind via <c>Observe(liveQuery)</c>, call <see cref="Sync"/> once at the top of a
/// <c>.ravia</c> template (or read <see cref="GetSnapshot"/> in C#), and iterate latched
/// <see cref="Rows"/> (<see cref="ReadOnlySpan{T}"/>) with 0 B steady-state GC allocation and zero
/// mid-frame tearing.
/// </summary>
public sealed class SqliteLiveQuery<T> : RaviaObservable, IRaviaObserver, IDisposable
    where T : ISqlRowReader<T>
{
    private readonly SqliteDatabase _db;
    private readonly string _sql;
    private readonly SqliteTableObservable[] _tables;
    private List<T> _items = new();
    private List<T> _scratchItems = new();
    private readonly int _ownerThreadId;
    private SqliteParam[] _parameters;
    private long _dirtyVersion = 1;
    private long _loadedVersion;
    private long _lastHandledFlushId;
    private SqliteException? _lastError;
    private int _disposed;

    internal SqliteLiveQuery(
        SqliteDatabase db,
        string sql,
        SqliteTableObservable[] tables,
        SqliteParam[] parameters)
    {
        _db = db;
        _sql = sql;
        _tables = tables;
        _parameters = parameters;
        _ownerThreadId = Environment.CurrentManagedThreadId;

        for (int i = 0; i < _tables.Length; i++)
        {
            _tables[i].Subscribe(this);
        }
    }

    /// <summary>Latched zero-GC span of rows (does not re-query mid-frame).</summary>
    public ReadOnlySpan<T> Rows => CollectionsMarshal.AsSpan(_items);

    /// <summary>Latched row count matching <see cref="Rows"/> (does not re-query mid-frame).</summary>
    public int Count => _items.Count;

    /// <summary>True when a watched table committed since the last successful or attempted refresh.</summary>
    public bool IsStale => Volatile.Read(ref _dirtyVersion) != Volatile.Read(ref _loadedVersion);

    /// <summary>Most recent <see cref="SqliteException"/> captured by <see cref="Sync"/>/<see cref="RefreshIfStale"/>, or <c>null</c>.</summary>
    public SqliteException? LastError => Volatile.Read(ref _lastError);

    /// <summary>Indexed access into the latched rows without copying.</summary>
    public ref readonly T this[int index] => ref CollectionsMarshal.AsSpan(_items)[index];

    /// <summary>Duck-typed zero-GC enumerator over the latched <see cref="Rows"/>.</summary>
    public ReadOnlySpan<T>.Enumerator GetEnumerator() => Rows.GetEnumerator();

    /// <summary>
    /// Synchronizes the latched rows if stale (swallowing <see cref="SqliteException"/> into
    /// <see cref="LastError"/> while preserving last-known rows) and returns the latched row count.
    /// Allocates 0 B GC when clean.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Sync()
    {
        RefreshIfStale();
        return _items.Count;
    }

    /// <summary>
    /// Refreshes if stale and returns an atomic <see cref="SqliteLiveSnapshot{T}"/> for C# callers.
    /// </summary>
    public SqliteLiveSnapshot<T> GetSnapshot()
    {
        RefreshIfStale();
        return new SqliteLiveSnapshot<T>(CollectionsMarshal.AsSpan(_items), Volatile.Read(ref _lastError));
    }

    /// <summary>
    /// Unconditionally re-executes the query immediately, clearing <see cref="LastError"/> or
    /// throwing <see cref="SqliteException"/> on failure while leaving latched rows intact on error.
    /// </summary>
    public void Refresh()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        long targetVersion = Volatile.Read(ref _dirtyVersion);
        SqliteParam[] parameters = Volatile.Read(ref _parameters);
        _db.QueryInto(_sql, _scratchItems, parameters);
        (_items, _scratchItems) = (_scratchItems, _items);
        Volatile.Write(ref _lastError, null);
        Volatile.Write(ref _loadedVersion, targetVersion);
    }

    /// <summary>
    /// Refreshes the latched <see cref="Rows"/> only when <see cref="IsStale"/> is <c>true</c>.
    /// On <see cref="SqliteException"/> or <see cref="ObjectDisposedException"/>, retains last-known
    /// rows and records <see cref="LastError"/> so UI rendering never throws mid-frame.
    /// </summary>
    public bool RefreshIfStale()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return false;
        }

        long targetVersion = Volatile.Read(ref _dirtyVersion);
        if (targetVersion == Volatile.Read(ref _loadedVersion))
        {
            return false;
        }

        try
        {
            SqliteParam[] parameters = Volatile.Read(ref _parameters);
            _db.QueryInto(_sql, _scratchItems, parameters);
            (_items, _scratchItems) = (_scratchItems, _items);
            Volatile.Write(ref _lastError, null);
            Volatile.Write(ref _loadedVersion, targetVersion);
            return true;
        }
        catch (SqliteException ex)
        {
            Volatile.Write(ref _lastError, ex);
            Volatile.Write(ref _loadedVersion, targetVersion);
            return false;
        }
        catch (ObjectDisposedException ex)
        {
            Volatile.Write(ref _lastError, new SqliteException(SqliteErrorCode.Misuse, ex.Message));
            Volatile.Write(ref _loadedVersion, targetVersion);
            return false;
        }
    }

    /// <summary>Updates bound query parameters and marks the live query dirty.</summary>
    public void UpdateParameters(params ReadOnlySpan<SqliteParam> parameters)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        Volatile.Write(ref _parameters, parameters.IsEmpty ? Array.Empty<SqliteParam>() : parameters.ToArray());
        _ = Interlocked.Increment(ref _dirtyVersion);
        if (Environment.CurrentManagedThreadId == _ownerThreadId)
        {
            _ = RefreshIfStale();
        }

        NotifyChanged();
    }

    /// <inheritdoc />
    void IRaviaObserver.OnObservableChanged()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        long activeFlushId = SqliteFlushContext.CurrentFlushId;
        if (activeFlushId != 0 && Volatile.Read(ref _lastHandledFlushId) == activeFlushId)
        {
            return;
        }

        if (activeFlushId != 0)
        {
            Volatile.Write(ref _lastHandledFlushId, activeFlushId);
        }

        _ = Interlocked.Increment(ref _dirtyVersion);
        if (Environment.CurrentManagedThreadId == _ownerThreadId)
        {
            // Eager refresh on owner thread so synchronous UI writes update latched Rows before Render.
            _ = RefreshIfStale();
        }

        NotifyChanged();
    }

    /// <summary>Unsubscribes from all watched SQLite tables.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        for (int i = 0; i < _tables.Length; i++)
        {
            _tables[i].Unsubscribe(this);
        }
    }
}

internal static class SqliteFlushContext
{
    private static long s_nextFlushId;

    [ThreadStatic]
    internal static long CurrentFlushId;

    internal static long NextFlushId() => Interlocked.Increment(ref s_nextFlushId);
}

internal struct SqliteCommitFlushSnapshot
{
    public ulong DirtyBitsLow;
    public bool NotifyAll;
    public bool NotifyWildcard;
    public SqliteTableObservable[]? OverflowTables;
}

internal sealed unsafe class SqliteHookCoordinator
{
    private struct TableSlot
    {
        public byte[] LowerUtf8;
        public SqliteTableObservable Observable;
    }

    private TableSlot[] _slots = Array.Empty<TableSlot>();
    private int _slotCount;
    private ulong _pendingBitsLow;
    private bool[]? _pendingOverflow;
    private bool _anyPendingDirty;
    private ulong _committedBitsLow;
    private bool[]? _committedOverflow;
    private bool _committedUnattributedWrite;
    private bool _committedAny;

    internal SqliteTableObservable WildcardObservable { get; } = new("*");

    internal SqliteTableObservable GetOrCreateTableObservableLocked(string tableName)
    {
        string trimmed = tableName.Trim();
        byte[] utf8 = EncodeAsciiLowerUtf8(trimmed);
        for (int i = 0; i < _slotCount; i++)
        {
            if (_slots[i].LowerUtf8.AsSpan().SequenceEqual(utf8))
            {
                return _slots[i].Observable;
            }
        }

        if (_slotCount == _slots.Length)
        {
            int nextCap = _slots.Length == 0 ? 8 : _slots.Length * 2;
            var resized = new TableSlot[nextCap];
            Array.Copy(_slots, resized, _slotCount);
            Volatile.Write(ref _slots, resized);
        }

        var obs = new SqliteTableObservable(trimmed);
        _slots[_slotCount] = new TableSlot { LowerUtf8 = utf8, Observable = obs };
        Volatile.Write(ref _slotCount, _slotCount + 1);
        if (_slotCount > 64)
        {
            int overflowLen = _slotCount - 64;
            if (_pendingOverflow is null || _pendingOverflow.Length < overflowLen)
            {
                Array.Resize(ref _pendingOverflow, Math.Max(16, overflowLen * 2));
                Array.Resize(ref _committedOverflow, _pendingOverflow.Length);
            }
        }

        return obs;
    }

    internal SqliteTableObservable? TryFindTableObservableLocked(string tableName)
    {
        byte[] utf8 = EncodeAsciiLowerUtf8(tableName.Trim());
        for (int i = 0; i < _slotCount; i++)
        {
            if (_slots[i].LowerUtf8.AsSpan().SequenceEqual(utf8))
            {
                return _slots[i].Observable;
            }
        }

        return null;
    }

    internal void ClearPendingLocked()
    {
        _pendingBitsLow = 0;
        _anyPendingDirty = false;
        if (_pendingOverflow is not null)
        {
            Array.Clear(_pendingOverflow);
        }
    }

    internal SqliteCommitFlushSnapshot DrainCommittedSnapshotLocked()
    {
        if (!_committedAny && !_committedUnattributedWrite)
        {
            return default;
        }

        var snapshot = new SqliteCommitFlushSnapshot
        {
            DirtyBitsLow = _committedBitsLow,
            NotifyAll = _committedUnattributedWrite,
            NotifyWildcard = true,
        };

        if (!_committedUnattributedWrite && _committedOverflow is not null && _slotCount > 64)
        {
            int overflowCount = 0;
            int limit = Math.Min(_slotCount - 64, _committedOverflow.Length);
            for (int i = 0; i < limit; i++)
            {
                if (_committedOverflow[i])
                {
                    overflowCount++;
                }
            }

            if (overflowCount > 0)
            {
                var overflowList = new SqliteTableObservable[overflowCount];
                int write = 0;
                for (int i = 0; i < limit; i++)
                {
                    if (_committedOverflow[i])
                    {
                        overflowList[write++] = _slots[64 + i].Observable;
                    }
                }

                snapshot.OverflowTables = overflowList;
            }
        }

        _committedBitsLow = 0;
        _committedUnattributedWrite = false;
        _committedAny = false;
        if (_committedOverflow is not null)
        {
            Array.Clear(_committedOverflow);
        }

        return snapshot;
    }

    internal SqliteCommitFlushSnapshot CaptureNotifyAllSnapshotLocked() =>
        new()
        {
            NotifyAll = true,
            NotifyWildcard = true,
        };

    internal void FlushOutsideLock(in SqliteCommitFlushSnapshot snapshot)
    {
        if (!snapshot.NotifyWildcard && snapshot.DirtyBitsLow == 0 && !snapshot.NotifyAll && snapshot.OverflowTables is null)
        {
            return;
        }

        int slotCount = Volatile.Read(ref _slotCount);
        TableSlot[] slots = Volatile.Read(ref _slots);
        int safeCount = Math.Min(slotCount, slots.Length);

        long previousFlushId = SqliteFlushContext.CurrentFlushId;
        SqliteFlushContext.CurrentFlushId = SqliteFlushContext.NextFlushId();
        try
        {
            if (snapshot.NotifyAll)
            {
                for (int i = 0; i < safeCount; i++)
                {
                    slots[i].Observable?.IncrementVersionAndNotify();
                }
            }
            else
            {
                ulong bits = snapshot.DirtyBitsLow;
                int lowLimit = Math.Min(safeCount, 64);
                while (bits != 0)
                {
                    int bitIndex = System.Numerics.BitOperations.TrailingZeroCount(bits);
                    bits &= bits - 1;
                    if (bitIndex < lowLimit)
                    {
                        slots[bitIndex].Observable?.IncrementVersionAndNotify();
                    }
                }

                if (snapshot.OverflowTables is not null)
                {
                    for (int i = 0; i < snapshot.OverflowTables.Length; i++)
                    {
                        snapshot.OverflowTables[i].IncrementVersionAndNotify();
                    }
                }
            }

            if (snapshot.NotifyWildcard)
            {
                WildcardObservable.IncrementVersionAndNotify();
            }
        }
        finally
        {
            SqliteFlushContext.CurrentFlushId = previousFlushId;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static void OnNativeUpdate(nint userData, int op, byte* dbName, byte* tableName, long rowId)
    {
        _ = op;
        _ = dbName;
        _ = rowId;
        try
        {
            if (userData == nint.Zero || tableName is null)
            {
                return;
            }

            GCHandle handle = GCHandle.FromIntPtr(userData);
            if (handle.Target is not SqliteHookCoordinator coordinator)
            {
                return;
            }

            coordinator.RecordUpdateLocked(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(tableName));
        }
        catch
        {
            // Never unwind managed exceptions across native SQLite C ABI frames.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static int OnNativeCommit(nint userData)
    {
        try
        {
            if (userData == nint.Zero)
            {
                return 0;
            }

            GCHandle handle = GCHandle.FromIntPtr(userData);
            if (handle.Target is SqliteHookCoordinator coordinator)
            {
                coordinator.RecordCommitLocked();
            }
        }
        catch
        {
            // Never unwind managed exceptions across native SQLite C ABI frames.
        }

        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static void OnNativeRollback(nint userData)
    {
        try
        {
            if (userData == nint.Zero)
            {
                return;
            }

            GCHandle handle = GCHandle.FromIntPtr(userData);
            if (handle.Target is SqliteHookCoordinator coordinator)
            {
                coordinator.ClearPendingLocked();
            }
        }
        catch
        {
            // Never unwind managed exceptions across native SQLite C ABI frames.
        }
    }

    private void RecordUpdateLocked(ReadOnlySpan<byte> tableUtf8)
    {
        _anyPendingDirty = true;
        for (int i = 0; i < _slotCount; i++)
        {
            if (SqliteRowReader.AsciiEqualsIgnoreCase(_slots[i].LowerUtf8, tableUtf8))
            {
                if (i < 64)
                {
                    _pendingBitsLow |= 1UL << i;
                }
                else if (_pendingOverflow is not null && (i - 64) < _pendingOverflow.Length)
                {
                    _pendingOverflow[i - 64] = true;
                }

                break;
            }
        }
    }

    private void RecordCommitLocked()
    {
        _committedAny = true;
        if (!_anyPendingDirty)
        {
            // Unattributed write commit (e.g., unqualified DELETE FROM table; truncate optimization,
            // WITHOUT ROWID write, or DDL): conservatively invalidate all registered table observables.
            _committedUnattributedWrite = true;
            return;
        }

        _committedBitsLow |= _pendingBitsLow;
        if (_pendingOverflow is not null && _committedOverflow is not null)
        {
            int len = Math.Min(_pendingOverflow.Length, _committedOverflow.Length);
            for (int i = 0; i < len; i++)
            {
                if (_pendingOverflow[i])
                {
                    _committedOverflow[i] = true;
                }
            }
        }

        ClearPendingLocked();
    }

    private static byte[] EncodeAsciiLowerUtf8(string name)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(name);
        for (int i = 0; i < bytes.Length; i++)
        {
            byte b = bytes[i];
            if (b is >= (byte)'A' and <= (byte)'Z')
            {
                bytes[i] = (byte)(b + 32);
            }
        }

        return bytes;
    }
}
