using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Ravia.Sqlite;

public sealed unsafe partial class SqliteDatabase
{
    /// <summary>Executes a scalar query returning the first column of the first row as <see cref="long"/> (or <c>0</c> if no rows).</summary>
    public long ExecuteScalarInt64(string sql, params ReadOnlySpan<SqliteParam> parameters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        SqliteCommitFlushSnapshot flush = default;
        long result = 0;
        bool faulted = false;

        try
        {
            lock (_opLock)
            {
                ThrowIfDisposedLocked();
                nint stmt = PrepareSingleFromStringLocked(sql);
                bool failedUnderLock = false;
                try
                {
                    if (parameters.Length > 0)
                    {
                        SqliteStatement.BindParametersLocked(stmt, _db, parameters);
                    }

                    int rc = SqliteNative.Step(stmt);
                    if (rc == SqliteNative.SQLITE_ROW)
                    {
                        var reader = new SqliteRowReader(stmt);
                        if (reader.ColumnCount > 0 && !reader.IsNull(0))
                        {
                            result = reader.GetInt64(0);
                        }
                    }
                    else if (rc != SqliteNative.SQLITE_DONE)
                    {
                        throw SqliteNative.CreateException(_db, rc, "sqlite3_step failed");
                    }
                }
                catch
                {
                    failedUnderLock = true;
                    throw;
                }
                finally
                {
                    int finRc = SqliteNative.Finalize(stmt);
                    flush = CompleteStepAndCaptureFlushLocked(clearPendingOnAutocommit: failedUnderLock || finRc != SqliteNative.SQLITE_OK);
                }
            }
        }
        catch
        {
            faulted = true;
            throw;
        }
        finally
        {
            FlushCommittedNotificationsOutsideLock(in flush, suppressExceptions: faulted);
        }

        return result;
    }

    /// <summary>Executes a query and materializes all rows into a new <see cref="List{T}"/> via <see cref="ISqlRowReader{TSelf}"/>.</summary>
    public List<T> Query<T>(string sql, params ReadOnlySpan<SqliteParam> parameters)
        where T : ISqlRowReader<T>
    {
        var list = new List<T>();
        QueryInto(sql, list, parameters);
        return list;
    }

    /// <summary>
    /// Clears <paramref name="destination"/> and populates it with rows materialized via
    /// <see cref="ISqlRowReader{TSelf}"/>. After list capacity warm-up, scalar value-type rows
    /// allocate 0 B on the managed GC heap.
    /// </summary>
    public void QueryInto<T>(string sql, List<T> destination, params ReadOnlySpan<SqliteParam> parameters)
        where T : ISqlRowReader<T>
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        ArgumentNullException.ThrowIfNull(destination);

        int colCount = T.ColumnCount;
        int[]? heapOrdinals = colCount > 64 ? ArrayPool<int>.Shared.Rent(colCount) : null;
        Span<int> ordinals = heapOrdinals is not null
            ? heapOrdinals.AsSpan(0, colCount)
            : stackalloc int[colCount];

        SqliteCommitFlushSnapshot flush = default;
        bool faulted = false;
        try
        {
            lock (_opLock)
            {
                ThrowIfDisposedLocked();
                nint stmt = PrepareSingleFromStringLocked(sql);
                bool failedUnderLock = false;
                try
                {
                    if (parameters.Length > 0)
                    {
                        SqliteStatement.BindParametersLocked(stmt, _db, parameters);
                    }

                    destination.Clear();

                    bool ordinalsResolved = false;
                    while (true)
                    {
                        int rc = SqliteNative.Step(stmt);
                        if (rc == SqliteNative.SQLITE_DONE)
                        {
                            break;
                        }

                        if (rc != SqliteNative.SQLITE_ROW)
                        {
                            throw SqliteNative.CreateException(_db, rc, "sqlite3_step failed");
                        }

                        var reader = new SqliteRowReader(stmt);
                        if (!ordinalsResolved)
                        {
                            T.ResolveOrdinals(in reader, ordinals);
                            ordinalsResolved = true;
                        }

                        destination.Add(T.ReadRow(in reader, ordinals));
                    }
                }
                catch
                {
                    failedUnderLock = true;
                    throw;
                }
                finally
                {
                    int finRc = SqliteNative.Finalize(stmt);
                    flush = CompleteStepAndCaptureFlushLocked(clearPendingOnAutocommit: failedUnderLock || finRc != SqliteNative.SQLITE_OK);
                }
            }
        }
        catch
        {
            faulted = true;
            throw;
        }
        finally
        {
            if (heapOrdinals is not null)
            {
                ArrayPool<int>.Shared.Return(heapOrdinals);
            }

            FlushCommittedNotificationsOutsideLock(in flush, suppressExceptions: faulted);
        }
    }

    /// <summary>Executes a query and returns the first row via <paramref name="row"/>, or <c>false</c> when empty.</summary>
    public bool TryQueryFirst<T>(string sql, [MaybeNullWhen(false)] out T row, params ReadOnlySpan<SqliteParam> parameters)
        where T : ISqlRowReader<T>
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        int colCount = T.ColumnCount;
        int[]? heapOrdinals = colCount > 64 ? ArrayPool<int>.Shared.Rent(colCount) : null;
        Span<int> ordinals = heapOrdinals is not null
            ? heapOrdinals.AsSpan(0, colCount)
            : stackalloc int[colCount];

        SqliteCommitFlushSnapshot flush = default;
        bool found = false;
        bool faulted = false;
        row = default;

        try
        {
            lock (_opLock)
            {
                ThrowIfDisposedLocked();
                nint stmt = PrepareSingleFromStringLocked(sql);
                bool failedUnderLock = false;
                try
                {
                    if (parameters.Length > 0)
                    {
                        SqliteStatement.BindParametersLocked(stmt, _db, parameters);
                    }

                    int rc = SqliteNative.Step(stmt);
                    if (rc == SqliteNative.SQLITE_ROW)
                    {
                        var reader = new SqliteRowReader(stmt);
                        T.ResolveOrdinals(in reader, ordinals);
                        row = T.ReadRow(in reader, ordinals);
                        found = true;
                    }
                    else if (rc != SqliteNative.SQLITE_DONE)
                    {
                        throw SqliteNative.CreateException(_db, rc, "sqlite3_step failed");
                    }
                }
                catch
                {
                    failedUnderLock = true;
                    throw;
                }
                finally
                {
                    int finRc = SqliteNative.Finalize(stmt);
                    flush = CompleteStepAndCaptureFlushLocked(clearPendingOnAutocommit: failedUnderLock || finRc != SqliteNative.SQLITE_OK);
                }
            }
        }
        catch
        {
            faulted = true;
            throw;
        }
        finally
        {
            if (heapOrdinals is not null)
            {
                ArrayPool<int>.Shared.Return(heapOrdinals);
            }

            FlushCommittedNotificationsOutsideLock(in flush, suppressExceptions: faulted);
        }

        return found;
    }

    /// <summary>Executes a query and invokes <paramref name="visitor"/> for each stepped row.</summary>
    public void QueryEach(string sql, SqliteRowAction visitor, params ReadOnlySpan<SqliteParam> parameters)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        QueryEach(sql, ref visitor, static (ref SqliteRowAction fn, in SqliteRowReader r) => fn(in r), parameters);
    }

    /// <summary>Executes a query and invokes a zero-closure <paramref name="visitor"/> with caller <paramref name="state"/>.</summary>
    public void QueryEach<TState>(
        string sql,
        ref TState state,
        SqliteRowAction<TState> visitor,
        params ReadOnlySpan<SqliteParam> parameters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        ArgumentNullException.ThrowIfNull(visitor);

        SqliteCommitFlushSnapshot flush = default;
        bool faulted = false;
        try
        {
            lock (_opLock)
            {
                ThrowIfDisposedLocked();
                nint stmt = PrepareSingleFromStringLocked(sql);
                bool failedUnderLock = false;
                try
                {
                    if (parameters.Length > 0)
                    {
                        SqliteStatement.BindParametersLocked(stmt, _db, parameters);
                    }

                    while (true)
                    {
                        int rc = SqliteNative.Step(stmt);
                        if (rc == SqliteNative.SQLITE_DONE)
                        {
                            break;
                        }

                        if (rc != SqliteNative.SQLITE_ROW)
                        {
                            throw SqliteNative.CreateException(_db, rc, "sqlite3_step failed");
                        }

                        var reader = new SqliteRowReader(stmt);
                        visitor(ref state, in reader);
                    }
                }
                catch
                {
                    failedUnderLock = true;
                    throw;
                }
                finally
                {
                    int finRc = SqliteNative.Finalize(stmt);
                    flush = CompleteStepAndCaptureFlushLocked(clearPendingOnAutocommit: failedUnderLock || finRc != SqliteNative.SQLITE_OK);
                }
            }
        }
        catch
        {
            faulted = true;
            throw;
        }
        finally
        {
            FlushCommittedNotificationsOutsideLock(in flush, suppressExceptions: faulted);
        }
    }

    /// <summary>Begins a transaction (<c>BEGIN IMMEDIATE</c> or <c>BEGIN DEFERRED</c>).</summary>
    public SqliteTransaction BeginTransaction(bool immediate = true)
    {
        lock (_opLock)
        {
            ThrowIfDisposedLocked();
            if (_inTransaction)
            {
                throw new InvalidOperationException("Nested transactions are not supported on the same SqliteDatabase connection.");
            }

            ExecutePragmaLocked(immediate ? "BEGIN IMMEDIATE;"u8 : "BEGIN DEFERRED;"u8);
            _inTransaction = true;
            return new SqliteTransaction(this);
        }
    }

    /// <summary>
    /// Applies pending forward-only <paramref name="migrations"/> transactionally using
    /// <c>PRAGMA user_version</c>, returning the resulting schema version.
    /// </summary>
    public int Migrate(ReadOnlySpan<SqliteMigration> migrations)
    {
        int previousVersion = 0;
        for (int i = 0; i < migrations.Length; i++)
        {
            SqliteMigration m = migrations[i];
            if (m.Version <= 0 || m.Version <= previousVersion)
            {
                throw new ArgumentException(
                    $"Migrations must have strictly increasing positive Version numbers (got {m.Version} after {previousVersion}).",
                    nameof(migrations));
            }

            if (string.IsNullOrWhiteSpace(m.Sql))
            {
                throw new ArgumentException($"Migration v{m.Version} ('{m.Name}') has empty SQL.", nameof(migrations));
            }

            previousVersion = m.Version;
        }

        int currentVersion = checked((int)ExecuteScalarInt64("PRAGMA user_version;"));
        for (int i = 0; i < migrations.Length; i++)
        {
            SqliteMigration m = migrations[i];
            if (m.Version <= currentVersion)
            {
                continue;
            }

            using SqliteTransaction tx = BeginTransaction(immediate: true);
            try
            {
                _ = Execute(m.Sql);
                _ = Execute($"PRAGMA user_version = {m.Version.ToString(CultureInfo.InvariantCulture)};");
                tx.Commit();
                currentVersion = m.Version;
            }
            catch (Exception ex) when (ex is not SqliteException)
            {
                tx.Rollback();
                throw new SqliteException(SqliteErrorCode.Error, $"Migration v{m.Version} ('{m.Name}') failed: {ex.Message}");
            }
        }

        return currentVersion;
    }

    /// <summary>Executes <see cref="Execute"/> on the thread pool without blocking the UI thread.</summary>
    public Task<int> ExecuteAsync(string sql, SqliteParam[]? parameters = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<int>(cancellationToken);
        }

        return Task.Run(() => Execute(sql, parameters is null ? ReadOnlySpan<SqliteParam>.Empty : parameters), cancellationToken);
    }

    /// <summary>Executes <see cref="Query{T}"/> on the thread pool without blocking the UI thread.</summary>
    public Task<List<T>> QueryAsync<T>(string sql, SqliteParam[]? parameters = null, CancellationToken cancellationToken = default)
        where T : ISqlRowReader<T>
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<List<T>>(cancellationToken);
        }

        return Task.Run(() => Query<T>(sql, parameters is null ? ReadOnlySpan<SqliteParam>.Empty : parameters), cancellationToken);
    }

    /// <summary>Runs <paramref name="work"/> inside a transaction on the thread pool, committing on success and rolling back on exception.</summary>
    public Task RunInTransactionAsync(Action<SqliteDatabase> work, bool immediate = true, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        return Task.Run(() =>
        {
            using SqliteTransaction tx = BeginTransaction(immediate);
            work(this);
            tx.Commit();
        }, cancellationToken);
    }
}
