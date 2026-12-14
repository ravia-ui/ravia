using Ravia.Bridge;
using Ravia.Sqlite;

namespace Ravia.Samples.M8c2a;

/// <summary>
/// Compile-time <c>[RaviaSqlRow]</c> model materialized zero-reflection by <c>Ravia.Sqlite.Generators</c>.
/// </summary>
[RaviaSqlRow]
public readonly partial record struct SqliteLabTask(
    long Id,
    string Title,
    bool Done,
    [RaviaSqlColumn("updated_ms")] long UpdatedMs);

/// <summary>
/// Tab 7 interactive showcase for <c>Ravia.Sqlite</c> and <see cref="IAppDirectories.GetSharedContainerPath"/>.
/// </summary>
public partial class SqliteLab
{
    private const string DemoGroupId = "group.dev.ravia.m8c2a";

    private static readonly SqliteMigration[] s_migrations =
    [
        new(1, "create_tasks", """
            CREATE TABLE IF NOT EXISTS tasks (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                title TEXT NOT NULL,
                done INTEGER NOT NULL DEFAULT 0,
                updated_ms INTEGER NOT NULL
            );
            """),
    ];

    private SqliteDatabase? _db;
    private SqliteTableObservable? _tasksTable;
    private SqliteLiveQuery<SqliteLabTask>? _liveQuery;
    private string _sqliteVersion = "-";
    private string _storageMode = "uninitialized";
    private string _sharedContainerStatus = "-";
    private string _lastAction = "ready";
    private int _counter;

    private long NotifyCount => _tasksTable?.ChangeVersion ?? 0;

    private int SyncTaskCount() => _liveQuery is not null ? _liveQuery.Sync() : 0;

    private ReadOnlySpan<SqliteLabTask> TaskRows => _liveQuery is not null ? _liveQuery.Rows : ReadOnlySpan<SqliteLabTask>.Empty;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        _sqliteVersion = SqliteNativeLibrary.GetVersion();
        IAppDirectories dirs = Bridge.AppDirectories;
        string? sharedPath = dirs.GetSharedContainerPath(DemoGroupId);
        _sharedContainerStatus = sharedPath ?? "(null — unsigned / unentitled on this host; fallback active)";

        if (dirs.IsSupported && !string.IsNullOrWhiteSpace(dirs.AppDataDirectory))
        {
            _db = SqliteDatabase.OpenInAppData(
                dirs,
                "m8c2a-sqlite-lab.db",
                new SqliteOpenOptions(EnableWal: true, EnableForeignKeys: true, BusyTimeoutMs: 5_000));
            _storageMode = "AppData WAL";
        }
        else
        {
            _db = SqliteDatabase.OpenInMemory();
            _storageMode = "InMemory (smoke-check)";
        }

        _ = _db.Migrate(s_migrations);
        if (_db.ExecuteScalarInt64("SELECT COUNT(*) FROM tasks;") == 0)
        {
            SeedDemoRows(_db);
        }

        _tasksTable = _db.ObserveTable("tasks");
        _liveQuery = _db.CreateLiveQuery<SqliteLabTask>(
            "SELECT id, title, done, updated_ms FROM tasks ORDER BY id DESC LIMIT 12;",
            ["tasks"]);
        Observe(_liveQuery);
        _liveQuery.Refresh();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _liveQuery?.Dispose();
        _liveQuery = null;
        _tasksTable = null;
        _db?.Dispose();
        _db = null;
        base.OnUnmount();
    }

    private void AddTask()
    {
        if (_db is null)
        {
            return;
        }

        _counter++;
        _db.Execute(
            "INSERT INTO tasks (title, done, updated_ms) VALUES (?, ?, ?);",
            $"Offline note #{_counter}",
            false,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _lastAction = $"inserted #{_counter}";
        StateHasChanged();
    }

    private void ToggleFirst()
    {
        if (_db is null || _liveQuery is null || _liveQuery.Count == 0)
        {
            return;
        }

        SqliteLabTask first = _liveQuery[0];
        _db.Execute(
            "UPDATE tasks SET done = ?, updated_ms = ? WHERE id = ?;",
            !first.Done,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            first.Id);
        _lastAction = $"toggled #{first.Id}";
        StateHasChanged();
    }

    private void CommitBatch()
    {
        if (_db is null)
        {
            return;
        }

        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        using SqliteTransaction tx = _db.BeginTransaction();
        for (int i = 0; i < 3; i++)
        {
            _counter++;
            _db.Execute(
                "INSERT INTO tasks (title, done, updated_ms) VALUES (?, ?, ?);",
                $"Batch task #{_counter}",
                false,
                now + i);
        }

        tx.Commit();
        _lastAction = "committed +3 rows (1 coalesced notify)";
        StateHasChanged();
    }

    private void RollbackBatch()
    {
        if (_db is null)
        {
            return;
        }

        long before = NotifyCount;
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        using (SqliteTransaction tx = _db.BeginTransaction())
        {
            _db.Execute("INSERT INTO tasks (title, done, updated_ms) VALUES (?, ?, ?);", "Rolled-back A", false, now);
            _db.Execute("INSERT INTO tasks (title, done, updated_ms) VALUES (?, ?, ?);", "Rolled-back B", false, now + 1);
            tx.Rollback();
        }

        _lastAction = $"rolled back +2 rows (notifies delta={NotifyCount - before})";
        StateHasChanged();
    }

    private void TruncateTasks()
    {
        if (_db is null)
        {
            return;
        }

        _db.Execute("DELETE FROM tasks;");
        _lastAction = "truncated tasks via DELETE FROM tasks;";
        StateHasChanged();
    }

    private void ReseedTasks()
    {
        if (_db is null)
        {
            return;
        }

        SeedDemoRows(_db);
        _lastAction = "reseeded 3 demo tasks";
        StateHasChanged();
    }

    private static void SeedDemoRows(SqliteDatabase db)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        using SqliteTransaction tx = db.BeginTransaction();
        db.Execute("INSERT INTO tasks (title, done, updated_ms) VALUES (?, ?, ?);", "Verify 0 B steady-state render GC", true, now);
        db.Execute("INSERT INTO tasks (title, done, updated_ms) VALUES (?, ?, ?);", "Share WAL DB with WidgetKit / Glance", false, now + 1);
        db.Execute("INSERT INTO tasks (title, done, updated_ms) VALUES (?, ?, ?);", "Commit-consistent IRaviaObservable hooks", false, now + 2);
        tx.Commit();
    }
}
