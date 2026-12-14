using Ravia.Bridge;
using Ravia.Sqlite;

namespace Ravia.Samples.M2c.Shared;

/// <summary>Compile-time <c>[RaviaSqlRow]</c> model verified across iOS and Android Release builds.</summary>
[RaviaSqlRow]
public readonly partial record struct MobileSqliteNote(
    long Id,
    string Body,
    bool Pinned,
    [RaviaSqlColumn("updated_ms")] long UpdatedMs);

/// <summary>Mobile Media Lab Tab 6 exercising <c>Ravia.Sqlite</c> and shared App-Group / Glance containers.</summary>
public partial class MediaLabSqlite
{
    private const string SharedGroupId = "group.dev.ravia.m2c";

    private static readonly SqliteMigration[] s_migrations =
    [
        new(1, "mobile_notes", """
            CREATE TABLE IF NOT EXISTS mobile_notes (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                body TEXT NOT NULL,
                pinned INTEGER NOT NULL DEFAULT 0,
                updated_ms INTEGER NOT NULL
            );
            """),
    ];

    private SqliteDatabase? _db;
    private SqliteTableObservable? _notesTable;
    private SqliteLiveQuery<MobileSqliteNote>? _liveQuery;
    private string _version = "-";
    private string _containerStatus = "-";
    private int _counter;

    private long NotifyCount => _notesTable?.ChangeVersion ?? 0;

    private int SyncNoteCount() => _liveQuery is not null ? _liveQuery.Sync() : 0;

    private ReadOnlySpan<MobileSqliteNote> NoteRows => _liveQuery is not null ? _liveQuery.Rows : ReadOnlySpan<MobileSqliteNote>.Empty;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        _version = SqliteNativeLibrary.GetVersion();
        IAppDirectories dirs = Bridge.AppDirectories;
        string? sharedPath = dirs.GetSharedContainerPath(SharedGroupId);
        _containerStatus = sharedPath ?? "(AppData fallback)";

        var opts = new SqliteOpenOptions(EnableWal: true, EnableForeignKeys: true, BusyTimeoutMs: 5_000, ExcludeFromBackup: true);
        if (SqliteDatabase.TryOpenInSharedContainer(dirs, SharedGroupId, "m2c-notes.db", out SqliteDatabase? sharedDb, opts))
        {
            _db = sharedDb;
        }
        else if (dirs.IsSupported && !string.IsNullOrWhiteSpace(dirs.AppDataDirectory))
        {
            _db = SqliteDatabase.OpenInAppData(dirs, "m2c-notes.db", opts);
        }
        else
        {
            _db = SqliteDatabase.OpenInMemory();
        }

        _ = _db.Migrate(s_migrations);
        if (_db.ExecuteScalarInt64("SELECT COUNT(*) FROM mobile_notes;") == 0)
        {
            _db.Execute(
                "INSERT INTO mobile_notes (body, pinned, updated_ms) VALUES (?, ?, ?);",
                "Ready for WidgetKit & Glance WAL sharing",
                true,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }

        _notesTable = _db.ObserveTable("mobile_notes");
        _liveQuery = _db.CreateLiveQuery<MobileSqliteNote>(
            "SELECT id, body, pinned, updated_ms FROM mobile_notes ORDER BY id DESC LIMIT 10;",
            ["mobile_notes"]);
        Observe(_liveQuery);
        _liveQuery.Refresh();
    }

    /// <inheritdoc />
    protected override void OnLifecycleChanged(AppLifecycleState state)
    {
        base.OnLifecycleChanged(state);
        if (state == AppLifecycleState.Active)
        {
            // Refresh in case a WidgetKit or Jetpack Glance extension wrote to the shared WAL DB.
            _db?.NotifyAllTablesChanged();
        }
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _liveQuery?.Dispose();
        _liveQuery = null;
        _notesTable = null;
        _db?.Dispose();
        _db = null;
        base.OnUnmount();
    }

    private void AddNote()
    {
        if (_db is null)
        {
            return;
        }

        _counter++;
        _db.Execute(
            "INSERT INTO mobile_notes (body, pinned, updated_ms) VALUES (?, ?, ?);",
            $"Mobile note #{_counter}",
            _counter % 2 == 0,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    private void ClearNotes() => _db?.Execute("DELETE FROM mobile_notes;");

    private void SimulateExternalRefresh() => _db?.NotifyAllTablesChanged();
}
