using Ravia.Bridge;
using Ravia.Sqlite;

namespace Ravia.Learn.Snippets.LaneDW4c;

// #region sqlite-row-model
[RaviaSqlRow]
public readonly partial record struct OfflineTaskRow(
    long Id,
    string Title,
    bool Done,
    [RaviaSqlColumn("updated_ms")] long UpdatedMs);
// #endregion sqlite-row-model

public static class SqliteGuideExamples
{
    // #region sqlite-open-and-migrate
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

    public static SqliteDatabase OpenDatabase(IAppDirectories dirs, string appGroupId)
    {
        var options = new SqliteOpenOptions(
            EnableWal: true,
            EnableForeignKeys: true,
            BusyTimeoutMs: 5_000,
            ExcludeFromBackup: false);

        SqliteDatabase db = SqliteDatabase.TryOpenInSharedContainer(
            dirs,
            appGroupId,
            "tasks.db",
            out SqliteDatabase? shared,
            options)
            ? shared
            : SqliteDatabase.OpenInAppData(dirs, "tasks.db", options);

        _ = db.Migrate(s_migrations);
        return db;
    }
    // #endregion sqlite-open-and-migrate

    // #region sqlite-crud-and-transaction
    public static void InsertAndQuery(SqliteDatabase db)
    {
        using (SqliteTransaction tx = db.BeginTransaction())
        {
            db.Execute(
                "INSERT INTO tasks (title, done, updated_ms) VALUES (?, ?, ?);",
                "Ship NativeAOT SQLite",
                false,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            tx.Commit();
        }

        List<OfflineTaskRow> tasks = db.Query<OfflineTaskRow>(
            "SELECT id, title, done, updated_ms FROM tasks WHERE done = ? ORDER BY id DESC;",
            false);
        _ = tasks.Count;
    }
    // #endregion sqlite-crud-and-transaction

    // #region sqlite-live-query
    public sealed class TaskBoardComponent : RaviaComponent
    {
        private readonly SqliteDatabase _db;
        private SqliteLiveQuery<OfflineTaskRow>? _liveTasks;

        public TaskBoardComponent(SqliteDatabase db) => _db = db;

        protected override void OnInitialized()
        {
            _liveTasks = _db.CreateLiveQuery<OfflineTaskRow>(
                "SELECT id, title, done, updated_ms FROM tasks ORDER BY id DESC;",
                ["tasks"]);
            Observe(_liveTasks);
            _liveTasks.Refresh();
        }

        protected override void OnLifecycleChanged(AppLifecycleState state)
        {
            base.OnLifecycleChanged(state);
            if (state == AppLifecycleState.Active)
            {
                _db.NotifyAllTablesChanged();
            }
        }

        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            int count = _liveTasks is not null ? _liveTasks.Sync() : 0;
            ReadOnlySpan<OfflineTaskRow> rows = _liveTasks is not null
                ? _liveTasks.Rows
                : ReadOnlySpan<OfflineTaskRow>.Empty;
            _ = count;
            _ = rows.Length;
        }

        public override void OnUnmount()
        {
            _liveTasks?.Dispose();
            _liveTasks = null;
            base.OnUnmount();
        }
    }
    // #endregion sqlite-live-query
}
