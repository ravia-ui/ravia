namespace Ravia.Sqlite;

public sealed unsafe partial class SqliteDatabase
{
    /// <summary>Returns the cached table-scoped <see cref="SqliteTableObservable"/> for <paramref name="tableName"/>.</summary>
    public SqliteTableObservable ObserveTable(string tableName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);
        lock (_opLock)
        {
            ThrowIfDisposedLocked();
            return _hooks.GetOrCreateTableObservableLocked(tableName);
        }
    }

    /// <summary>Creates a composite <see cref="IRaviaObservable"/> that notifies when any table in <paramref name="tableNames"/> commits a change.</summary>
    public SqliteCompositeTableObservable ObserveTables(params ReadOnlySpan<string> tableNames)
    {
        if (tableNames.IsEmpty)
        {
            throw new ArgumentException("At least one table name is required.", nameof(tableNames));
        }

        var seen = new HashSet<SqliteTableObservable>();
        var list = new List<SqliteTableObservable>(tableNames.Length);
        lock (_opLock)
        {
            ThrowIfDisposedLocked();
            for (int i = 0; i < tableNames.Length; i++)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(tableNames[i]);
                SqliteTableObservable obs = _hooks.GetOrCreateTableObservableLocked(tableNames[i]);
                if (seen.Add(obs))
                {
                    list.Add(obs);
                }
            }
        }

        return new SqliteCompositeTableObservable(list.ToArray());
    }

    /// <summary>
    /// Creates a UI-thread-friendly <see cref="SqliteLiveQuery{T}"/> that observes <paramref name="watchedTables"/>
    /// and exposes zero-GC latched <see cref="ReadOnlySpan{T}"/> rows for <c>.ravia</c> rendering.
    /// </summary>
    public SqliteLiveQuery<T> CreateLiveQuery<T>(
        string sql,
        ReadOnlySpan<string> watchedTables,
        params ReadOnlySpan<SqliteParam> parameters)
        where T : ISqlRowReader<T>
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        SqliteTableObservable[] observables;
        lock (_opLock)
        {
            ThrowIfDisposedLocked();
            if (watchedTables.IsEmpty)
            {
                observables = [_hooks.WildcardObservable];
            }
            else
            {
                var seen = new HashSet<SqliteTableObservable>();
                var list = new List<SqliteTableObservable>(watchedTables.Length);
                for (int i = 0; i < watchedTables.Length; i++)
                {
                    ArgumentException.ThrowIfNullOrWhiteSpace(watchedTables[i]);
                    SqliteTableObservable obs = _hooks.GetOrCreateTableObservableLocked(watchedTables[i]);
                    if (seen.Add(obs))
                    {
                        list.Add(obs);
                    }
                }

                observables = list.ToArray();
            }
        }

        return new SqliteLiveQuery<T>(this, sql, observables, parameters.IsEmpty ? Array.Empty<SqliteParam>() : parameters.ToArray());
    }

    /// <summary>
    /// Explicitly notifies observers of <paramref name="tableName"/> (useful for <c>WITHOUT ROWID</c>
    /// mutations or external writes from companion <c>WidgetKit</c>/<c>Glance</c> processes).
    /// </summary>
    public void NotifyTableChanged(string tableName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);
        SqliteTableObservable? target;
        lock (_opLock)
        {
            if (_disposed)
            {
                return;
            }

            target = _hooks.TryFindTableObservableLocked(tableName);
        }

        long previousFlushId = SqliteFlushContext.CurrentFlushId;
        SqliteFlushContext.CurrentFlushId = SqliteFlushContext.NextFlushId();
        try
        {
            target?.IncrementVersionAndNotify();
            _hooks.WildcardObservable.IncrementVersionAndNotify();
        }
        finally
        {
            SqliteFlushContext.CurrentFlushId = previousFlushId;
        }
    }

    /// <summary>
    /// Explicitly notifies all registered table observers (recommended inside
    /// <c>OnLifecycleChanged(AppLifecycleState.Active)</c> when sharing a WAL database with a companion widget).
    /// </summary>
    public void NotifyAllTablesChanged()
    {
        SqliteCommitFlushSnapshot flush;
        lock (_opLock)
        {
            if (_disposed)
            {
                return;
            }

            flush = _hooks.CaptureNotifyAllSnapshotLocked();
        }

        FlushCommittedNotificationsOutsideLock(in flush);
    }
}
