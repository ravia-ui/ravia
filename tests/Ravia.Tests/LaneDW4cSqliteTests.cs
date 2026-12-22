using Ravia.Bridge;
using Ravia.Sqlite;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

public enum LaneDW4cPriority : byte
{
    Low = 0,
    Normal = 1,
    High = 2,
}

public enum LaneDW4cSignedKind : short
{
    Unknown = -1,
    Active = 10,
}

[RaviaSqlRow]
public readonly partial record struct LaneDW4cScalarRow(
    long Id,
    int Count,
    bool Done,
    double Score);

[RaviaSqlRow]
public readonly partial record struct LaneDW4cTaskRow(
    long Id,
    string Title,
    bool Done,
    [RaviaSqlColumn("updated_ms")] long UpdatedMs,
    LaneDW4cPriority Priority,
    DateTimeOffset CreatedAt,
    Guid ExternalId);

[RaviaSqlRow]
public partial class LaneDW4cRichClassRow
{
    public required long Id { get; init; }
    public required string Name { get; init; }
    public string? Note { get; set; }
    public short SmallNum { get; init; }
    public byte ByteNum { get; init; }
    public float FloatNum { get; init; }
    public byte[]? Payload { get; init; }
    public DateTimeOffset? OptionalDate { get; init; }
    public Guid? OptionalGuid { get; init; }
    public LaneDW4cSignedKind? OptionalKind { get; init; }
    public long? OptionalLong { get; init; }
    public int? OptionalInt { get; init; }
    public short? OptionalShort { get; init; }
    public byte? OptionalByte { get; init; }
    public bool? OptionalBool { get; init; }
    public double? OptionalDouble { get; init; }
    public float? OptionalFloat { get; init; }

    [RaviaSqlIgnore]
    public string ComputedIgnored => $"{Id}:{Name}";
}

public partial class LaneDW4cNestedContainer
{
    [RaviaSqlRow]
    public readonly partial record struct NestedRow(long Id, string Label);
}

public sealed class LaneDW4cSqliteTests
{
    [Fact]
    public void MF1_ZeroGc_SteadyStateRender_LiveQuery_QueryInto_And_ParamBinds()
    {
        using SqliteDatabase db = SqliteDatabase.OpenInMemory();
        db.Execute("""
            CREATE TABLE metrics (
                id INTEGER PRIMARY KEY,
                count INTEGER NOT NULL,
                done INTEGER NOT NULL,
                score REAL NOT NULL
            );
            CREATE TABLE typed_binds (
                id INTEGER PRIMARY KEY,
                dt TEXT NOT NULL,
                gid TEXT NOT NULL,
                prio INTEGER NOT NULL
            );
            """);

        using (SqliteTransaction tx = db.BeginTransaction())
        {
            for (int i = 1; i <= 6; i++)
            {
                db.Execute("INSERT INTO metrics (id, count, done, score) VALUES (?, ?, ?, ?);", i, i * 10, i % 2 == 0, i * 1.5);
            }

            tx.Commit();
        }

        // 1. Verify 0 B GC for scalar QueryInto after List<T> capacity warm-up.
        var destination = new List<LaneDW4cScalarRow>(16);
        const string selectMetrics = "SELECT id, count, done, score FROM metrics ORDER BY id ASC;";
        db.QueryInto(selectMetrics, destination);
        Assert.Equal(6, destination.Count);

        long beforeQueryInto = GC.GetAllocatedBytesForCurrentThread();
        db.QueryInto(selectMetrics, destination);
        long queryIntoAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeQueryInto;
        Assert.Equal(0, queryIntoAlloc);
        Assert.Equal(6, destination.Count);

        // 2. Verify 0 B GC for prepared DateTimeOffset / Guid / enum / scalar binds + commit notify.
        SqliteTableObservable typedTable = db.ObserveTable("typed_binds");
        var counterObserver = new CountingObserver();
        typedTable.Subscribe(counterObserver);

        using SqliteStatement insertStmt = db.Prepare("INSERT INTO typed_binds (id, dt, gid, prio) VALUES (?, ?, ?, ?);");
        DateTimeOffset sampleDt = new(2026, 12, 14, 10, 30, 0, TimeSpan.Zero);
        Guid sampleGuid = Guid.Parse("12345678-9abc-def0-1234-56789abcdef0");

        // Warm up once.
        insertStmt.BindInt64(1, 1);
        insertStmt.BindDateTimeOffset(2, sampleDt);
        insertStmt.BindGuid(3, sampleGuid);
        insertStmt.BindParam(4, SqliteParam.FromEnum(LaneDW4cPriority.High));
        Assert.False(insertStmt.Step());
        insertStmt.Reset();
        insertStmt.ClearBindings();

        long beforeBindAndNotify = GC.GetAllocatedBytesForCurrentThread();
        insertStmt.BindInt64(1, 2);
        insertStmt.BindDateTimeOffset(2, sampleDt);
        insertStmt.BindGuid(3, sampleGuid);
        insertStmt.BindParam(4, SqliteParam.FromEnum(LaneDW4cPriority.Normal));
        Assert.False(insertStmt.Step());
        insertStmt.Reset();
        long bindAndNotifyAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeBindAndNotify;
        Assert.Equal(0, bindAndNotifyAlloc);
        Assert.Equal(2, counterObserver.Count);
        typedTable.Unsubscribe(counterObserver);

        // 3. Verify 0 B steady-state render GC in RaviaTestHost with Observe(liveQuery) + ReadOnlySpan<T>.
        using var host = RaviaTestHost.Create(
            new LiveMetricsComponent(db),
            new RaviaTestHostOptions { LogicalWidth = 640, LogicalHeight = 480 });
        host.PumpAndSettle();

        // Force-render 60 frames with no DB writes: Sync() + ReadOnlySpan<T> iteration must allocate 0 B GC.
        host.Root.MarkDirty();
        host.Pump();

        long beforeSteadyRender = GC.GetAllocatedBytesForCurrentThread();
        for (int f = 0; f < 60; f++)
        {
            host.Root.MarkDirty();
            host.Pump();
        }

        long steadyRenderAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeSteadyRender;
        Assert.Equal(0, steadyRenderAlloc);

        // Mutating metrics table notifies component via IRaviaObservable and re-renders cleanly.
        db.Execute("INSERT INTO metrics (id, count, done, score) VALUES (?, ?, ?, ?);", 7, 70, true, 10.5);
        host.PumpAndSettle();
        Assert.Contains("Metrics: 7", host.DumpLayoutJson(), StringComparison.Ordinal);
    }

    [Fact]
    public void MF2_CommitHook_TxnCoalesce_RollbackZero_TruncateAndAbortSafe()
    {
        using SqliteDatabase db = SqliteDatabase.OpenInMemory();
        db.Execute("""
            CREATE TABLE tasks (id INTEGER PRIMARY KEY, title TEXT NOT NULL UNIQUE);
            CREATE TABLE audit (id INTEGER PRIMARY KEY, note TEXT NOT NULL);
            """);

        SqliteTableObservable tasksObs = db.ObserveTable("tasks");
        SqliteTableObservable auditObs = db.ObserveTable("audit");
        var tasksCounter = new CountingObserver();
        var auditCounter = new CountingObserver();
        tasksObs.Subscribe(tasksCounter);
        auditObs.Subscribe(auditCounter);

        // 1. Multi-row COMMIT coalesces to exactly 1 notification on tasks and 0 on unrelated audit.
        using (SqliteTransaction tx = db.BeginTransaction())
        {
            db.Execute("INSERT INTO tasks (id, title) VALUES (?, ?);", 1, "Alpha");
            db.Execute("INSERT INTO tasks (id, title) VALUES (?, ?);", 2, "Beta");
            db.Execute("INSERT INTO tasks (id, title) VALUES (?, ?);", 3, "Gamma");
            Assert.Equal(0, tasksCounter.Count);
            tx.Commit();
        }

        Assert.Equal(1, tasksCounter.Count);
        Assert.Equal(0, auditCounter.Count);

        // 2. ROLLBACK fires 0 notifications.
        using (SqliteTransaction tx = db.BeginTransaction())
        {
            db.Execute("INSERT INTO tasks (id, title) VALUES (?, ?);", 4, "RolledBack");
            tx.Rollback();
        }

        Assert.Equal(1, tasksCounter.Count);
        Assert.Equal(0, auditCounter.Count);

        // 3. Aborted autocommit SQLITE_CONSTRAINT (ON CONFLICT ABORT) must NOT leak tasks dirty bit into audit COMMIT.
        Assert.Throws<SqliteException>(() =>
            db.Execute("INSERT INTO tasks (id, title) VALUES (10, 'UniqueTmp'), (11, 'Alpha');"));

        db.Execute("INSERT INTO audit (id, note) VALUES (?, ?);", 1, "unrelated");
        Assert.Equal(1, tasksCounter.Count);
        Assert.Equal(1, auditCounter.Count);

        // 4. Unqualified DELETE FROM tasks; (SQLite truncate optimization skips update_hook) still notifies via unattributed commit.
        using SqliteLiveQuery<LaneDW4cNestedContainer.NestedRow> live = db.CreateLiveQuery<LaneDW4cNestedContainer.NestedRow>(
            "SELECT id, title AS label FROM tasks ORDER BY id;",
            ["tasks"]);
        live.Refresh();
        Assert.Equal(3, live.Count);

        db.Execute("DELETE FROM tasks;");
        Assert.True(tasksCounter.Count >= 2);
        Assert.Equal(0, live.Sync());
        Assert.Equal(0, live.Rows.Length);
    }

    [Fact]
    public void MF3_ReentrantObserver_And_StatementDisposal_Safe()
    {
        using SqliteDatabase db = SqliteDatabase.OpenInMemory();
        db.Execute("CREATE TABLE items (id INTEGER PRIMARY KEY, label TEXT NOT NULL);");

        long observedRowCount = -1;
        SqliteTableObservable itemsObs = db.ObserveTable("items");
        var reentrant = new ReentrantObserver(() =>
        {
            List<LaneDW4cNestedContainer.NestedRow> rows = db.Query<LaneDW4cNestedContainer.NestedRow>("SELECT id, label FROM items;");
            observedRowCount = rows.Count;
        });
        itemsObs.Subscribe(reentrant);

        db.Execute("INSERT INTO items (id, label) VALUES (?, ?);", 1, "reentrant-safe");
        Assert.Equal(1, observedRowCount);

        // Open statement left un-disposed when SqliteDatabase.Dispose() runs must finalize cleanly.
        SqliteStatement danglingStmt = db.Prepare("SELECT id, label FROM items;");
        Assert.True(danglingStmt.Step());
        db.Dispose();

        Assert.Throws<ObjectDisposedException>(() => danglingStmt.Step());
        danglingStmt.Dispose(); // Idempotent after DB disposal.
    }

    [Fact]
    public void MF4_RaviaSqlRow_AllTypes_EmptySpans_And_SnakeCase()
    {
        using SqliteDatabase db = SqliteDatabase.OpenInMemory();
        db.Execute("""
            CREATE TABLE full_tasks (
                id INTEGER PRIMARY KEY,
                title TEXT NOT NULL,
                done INTEGER NOT NULL,
                updated_ms INTEGER NOT NULL,
                priority INTEGER NOT NULL,
                created_at TEXT NOT NULL,
                external_id TEXT NOT NULL
            );
            CREATE TABLE rich_rows (
                id INTEGER PRIMARY KEY,
                name TEXT NOT NULL,
                note TEXT,
                small_num INTEGER NOT NULL,
                byte_num INTEGER NOT NULL,
                float_num REAL NOT NULL,
                payload BLOB,
                optional_date INTEGER,
                optional_guid BLOB,
                optional_kind INTEGER,
                optional_long INTEGER,
                optional_int INTEGER,
                optional_short INTEGER,
                optional_byte INTEGER,
                optional_bool INTEGER,
                optional_double REAL,
                optional_float REAL
            );
            """);

        DateTimeOffset created = new(2026, 12, 14, 9, 15, 30, TimeSpan.Zero);
        Guid externalId = Guid.Parse("aabbccdd-1122-3344-5566-77889900aabb");

        // Bind empty string "" and empty blob byte[0] and verify they stay non-NULL!
        db.Execute(
            "INSERT INTO full_tasks (id, title, done, updated_ms, priority, created_at, external_id) VALUES (@id, @title, @done, @ms, @prio, @dt, @gid);",
            SqliteParam.Named("@id", 1L),
            SqliteParam.Named("@title", string.Empty),
            SqliteParam.Named("@done", true),
            SqliteParam.Named("@ms", 1700000000123L),
            SqliteParam.FromEnum(LaneDW4cPriority.High, "@prio"),
            SqliteParam.Named("@dt", created),
            SqliteParam.Named("@gid", externalId));

        Assert.True(db.TryQueryFirst<LaneDW4cTaskRow>(
            "SELECT id, title, done, updated_ms, priority, created_at, external_id FROM full_tasks WHERE id = ?;",
            out LaneDW4cTaskRow task,
            1));
        Assert.Equal(1L, task.Id);
        Assert.Equal(string.Empty, task.Title);
        Assert.True(task.Done);
        Assert.Equal(1700000000123L, task.UpdatedMs);
        Assert.Equal(LaneDW4cPriority.High, task.Priority);
        Assert.Equal(created, task.CreatedAt);
        Assert.Equal(externalId, task.ExternalId);

        // Verify canonical wire format in SQLite: UTC ISO-8601 "O" TEXT and lowercase "D" TEXT.
        string rawDt = string.Empty;
        string rawGuid = string.Empty;
        db.QueryEach("SELECT created_at, external_id FROM full_tasks WHERE id = 1;", (in SqliteRowReader r) =>
        {
            Assert.Equal(SqliteColumnType.Text, r.GetColumnType(0));
            Assert.Equal(SqliteColumnType.Text, r.GetColumnType(1));
            rawDt = r.GetString(0);
            rawGuid = r.GetString(1);
        });
        Assert.EndsWith("+00:00", rawDt, StringComparison.Ordinal);
        Assert.Equal("aabbccdd-1122-3344-5566-77889900aabb", rawGuid);

        // Rich class row with non-null empty BLOB, Unix-ms DateTimeOffset, 16-byte BLOB Guid, and all nullable fields.
        long unixMs = created.ToUnixTimeMilliseconds();
        byte[] guidBytes = externalId.ToByteArray();
        db.Execute(
            """
            INSERT INTO rich_rows (
                id, name, note, small_num, byte_num, float_num, payload,
                optional_date, optional_guid, optional_kind,
                optional_long, optional_int, optional_short, optional_byte,
                optional_bool, optional_double, optional_float
            ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?);
            """,
            10L, "RowA", (string?)null, (int)(short)7, (int)(byte)200, 3.25f, Array.Empty<byte>(),
            unixMs, guidBytes, SqliteParam.FromEnum<LaneDW4cSignedKind>(LaneDW4cSignedKind.Active),
            (long?)99L, (int?)42, (int?)5, (int?)3,
            (bool?)true, (double?)2.5, (float?)1.25f);

        db.Execute(
            """
            INSERT INTO rich_rows (
                id, name, note, small_num, byte_num, float_num, payload,
                optional_date, optional_guid, optional_kind,
                optional_long, optional_int, optional_short, optional_byte,
                optional_bool, optional_double, optional_float
            ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?);
            """,
            11L, "RowB", "hello", 1, 2, 0.5f, (byte[]?)null,
            (DateTimeOffset?)null, (Guid?)null, SqliteParam.FromEnum<LaneDW4cSignedKind>((LaneDW4cSignedKind?)null),
            (long?)null, (int?)null, (int?)null, (int?)null,
            (bool?)null, (double?)null, (float?)null);

        List<LaneDW4cRichClassRow> rich = db.Query<LaneDW4cRichClassRow>("SELECT * FROM rich_rows ORDER BY id;");
        Assert.Equal(2, rich.Count);
        Assert.Equal("RowA", rich[0].Name);
        Assert.Null(rich[0].Note);
        Assert.NotNull(rich[0].Payload);
        Assert.Empty(rich[0].Payload!);
        Assert.Equal(created, rich[0].OptionalDate);
        Assert.Equal(externalId, rich[0].OptionalGuid);
        Assert.Equal(LaneDW4cSignedKind.Active, rich[0].OptionalKind);
        Assert.Equal(99L, rich[0].OptionalLong);
        Assert.Equal(42, rich[0].OptionalInt);
        Assert.Equal((short)5, rich[0].OptionalShort);
        Assert.Equal((byte)3, rich[0].OptionalByte);
        Assert.True(rich[0].OptionalBool);
        Assert.Equal(2.5, rich[0].OptionalDouble);
        Assert.Equal(1.25f, rich[0].OptionalFloat);
        Assert.Equal("10:RowA", rich[0].ComputedIgnored);

        Assert.Null(rich[1].Payload);
        Assert.Null(rich[1].OptionalDate);
        Assert.Null(rich[1].OptionalGuid);
        Assert.Null(rich[1].OptionalKind);
        Assert.Null(rich[1].OptionalBool);

        // Nested partial [RaviaSqlRow] type works cleanly.
        Assert.True(db.TryQueryFirst<LaneDW4cNestedContainer.NestedRow>(
            "SELECT id, name AS label FROM rich_rows WHERE id = 10;",
            out LaneDW4cNestedContainer.NestedRow nested));
        Assert.Equal("RowA", nested.Label);

        // Missing column throws SqliteException(NotFound).
        SqliteException missingEx = Assert.Throws<SqliteException>(() =>
            db.Query<LaneDW4cTaskRow>("SELECT id, title FROM full_tasks;"));
        Assert.Equal(SqliteErrorCode.NotFound, missingEx.ErrorCode);

        // Unexpected NULL into non-nullable column throws SqliteException(Mismatch).
        SqliteException nullEx = Assert.Throws<SqliteException>(() =>
            db.Query<LaneDW4cNestedContainer.NestedRow>("SELECT id, note AS label FROM rich_rows WHERE id = 10;"));
        Assert.Equal(SqliteErrorCode.Mismatch, nullEx.ErrorCode);
    }

    [Fact]
    public void MF6_Migrator_MultiStatementTrailingComments_Rollback_And_ReadOnly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ravia-sqlite-m11g-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "mig.db");
        try
        {
            SqliteMigration[] migrations =
            [
                new(1, "init", """
                    CREATE TABLE kv (k TEXT PRIMARY KEY, v TEXT NOT NULL);
                    INSERT INTO kv (k, v) VALUES ('a', '1');
                    -- trailing comment after semicolon exercises stmt == 0 handling
                    """),
                new(2, "add_second", """
                    INSERT INTO kv (k, v) VALUES ('b', '2');
                    /* trailing block comment */
                    """),
            ];

            using (SqliteDatabase db = SqliteDatabase.Open(dbPath))
            {
                Assert.Equal(2, db.Migrate(migrations));
                // Idempotent second run must not re-apply.
                Assert.Equal(2, db.Migrate(migrations));
                Assert.Equal(2, db.ExecuteScalarInt64("SELECT COUNT(*) FROM kv;"));

                // Non-monotonic migrations rejected.
                Assert.Throws<ArgumentException>(() => db.Migrate(
                [
                    new(2, "dup", "SELECT 1;"),
                    new(2, "dup2", "SELECT 1;"),
                ]));

                // Failed v3 migration must roll back partial DDL and keep user_version == 2.
                SqliteMigration[] failing =
                [
                    migrations[0],
                    migrations[1],
                    new(3, "broken", """
                        CREATE TABLE should_rollback (id INTEGER PRIMARY KEY);
                        THIS IS INVALID SQL;
                        """),
                ];
                Assert.Throws<SqliteException>(() => db.Migrate(failing));
                Assert.Equal(2, db.ExecuteScalarInt64("PRAGMA user_version;"));
                Assert.Equal(0, db.ExecuteScalarInt64("SELECT COUNT(*) FROM sqlite_master WHERE name = 'should_rollback';"));

                // Multi-statement parameterized Execute is rejected cleanly.
                Assert.Throws<ArgumentException>(() =>
                    db.Execute("INSERT INTO kv (k, v) VALUES (?, 'x'); INSERT INTO kv (k, v) VALUES ('y', 'z');", "k1"));
            }

            // ReadOnly open skips write PRAGMAs cleanly and reads persisted WAL rows.
            using (SqliteDatabase ro = SqliteDatabase.Open(dbPath, new SqliteOpenOptions(Mode: SqliteOpenMode.ReadOnly, EnableWal: true)))
            {
                Assert.Equal(2, ro.ExecuteScalarInt64("SELECT COUNT(*) FROM kv;"));
                Assert.Throws<SqliteException>(() => ro.Execute("INSERT INTO kv (k, v) VALUES ('c', '3');"));
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void MF7_AppDirectories_GetSharedContainerPath_And_RegisterDefaultIfMissing()
    {
        // GroupId validation rejects empty, ".", "..", separators, leading/trailing dots/hyphens, and > 128 chars.
        Assert.False(AppDirectoryGroupId.TryValidate(null, out _));
        Assert.False(AppDirectoryGroupId.TryValidate("", out _));
        Assert.False(AppDirectoryGroupId.TryValidate("   ", out _));
        Assert.False(AppDirectoryGroupId.TryValidate(".", out _));
        Assert.False(AppDirectoryGroupId.TryValidate("..", out _));
        Assert.False(AppDirectoryGroupId.TryValidate("../evil", out _));
        Assert.False(AppDirectoryGroupId.TryValidate("a/b", out _));
        Assert.False(AppDirectoryGroupId.TryValidate("a\\b", out _));
        Assert.False(AppDirectoryGroupId.TryValidate(".leading", out _));
        Assert.False(AppDirectoryGroupId.TryValidate("trailing.", out _));
        Assert.False(AppDirectoryGroupId.TryValidate("-dash", out _));
        Assert.False(AppDirectoryGroupId.TryValidate("group..double", out _));
        Assert.False(AppDirectoryGroupId.TryValidate(new string('a', 129), out _));
        Assert.True(AppDirectoryGroupId.TryValidate(" group.dev.ravia.app_1-beta ", out string norm));
        Assert.Equal("group.dev.ravia.app_1-beta", norm);

        // UnsupportedAppDirectories always returns null and rejects OpenInAppData/OpenInSharedContainer.
        Assert.Null(UnsupportedAppDirectories.Instance.GetSharedContainerPath("group.dev.ravia.app"));
        Assert.Throws<InvalidOperationException>(() => SqliteDatabase.OpenInAppData(UnsupportedAppDirectories.Instance, "test.db"));
        Assert.Throws<InvalidOperationException>(() => SqliteDatabase.OpenInSharedContainer(UnsupportedAppDirectories.Instance, "group.dev.ravia.app", "test.db"));
        Assert.False(SqliteDatabase.TryOpenInSharedContainer(UnsupportedAppDirectories.Instance, "group.dev.ravia.app", "test.db", out SqliteDatabase? unavail));
        Assert.Null(unavail);

        // InMemoryAppDirectories deterministic auto-resolve + explicit override + negative null simulation.
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ravia-appgroup-{Guid.NewGuid():N}");
        try
        {
            var inMem = new InMemoryAppDirectories(appDataDirectory: Path.Combine(tempRoot, "data"));
            string? autoShared = inMem.GetSharedContainerPath("group.dev.ravia.app");
            Assert.NotNull(autoShared);
            Assert.EndsWith(Path.Combine("shared", "group.dev.ravia.app"), autoShared, StringComparison.Ordinal);

            string customShared = Path.Combine(tempRoot, "custom-group");
            inMem.SetSharedContainerPath("group.dev.ravia.app", customShared);
            Assert.Equal(customShared, inMem.GetSharedContainerPath("group.dev.ravia.app"));

            using (SqliteDatabase sharedDb = SqliteDatabase.OpenInSharedContainer(
                inMem,
                "group.dev.ravia.app",
                "shared.db",
                new SqliteOpenOptions(ExcludeFromBackup: true)))
            {
                Assert.True(File.Exists(Path.Combine(customShared, "shared.db")));
                Assert.True(inMem.IsExcludedFromBackup(Path.Combine(customShared, "shared.db")));
            }

            // Explicitly simulate unentitled App Group returning null.
            inMem.SetSharedContainerPath("group.dev.ravia.unentitled", null);
            Assert.Null(inMem.GetSharedContainerPath("group.dev.ravia.unentitled"));
            Assert.False(SqliteDatabase.TryOpenInSharedContainer(inMem, "group.dev.ravia.unentitled", "x.db", out _));

            // Path traversal file names rejected.
            Assert.Throws<ArgumentException>(() => SqliteDatabase.OpenInAppData(inMem, "../escape.db"));
            Assert.Throws<ArgumentException>(() => SqliteDatabase.OpenInAppData(inMem, "sub/file.db"));

            // RegisterDefaultIfMissing must NOT clobber existing defaults (e.g., MauiEssentialsAppDirectories).
            using var services = new RaviaBridgeServices();
            var primary = new InMemoryAppDirectories(appDataDirectory: "/primary");
            var fallback = new InMemoryAppDirectories(appDataDirectory: "/fallback");
            services.RegisterOrUpdateDefault<IAppDirectories>(primary, ownsLifetime: false);
            services.RegisterDefaultIfMissing<IAppDirectories>(() => fallback, ownsLifetime: false);
            Assert.Same(primary, services.AppDirectories);

            // RegisterDefaultIfMissing DOES register when missing.
            using var emptyServices = new RaviaBridgeServices();
            emptyServices.RegisterDefaultIfMissing<IAppDirectories>(() => fallback, ownsLifetime: false);
            Assert.Same(fallback, emptyServices.AppDirectories);

            // macOS host honesty check: unentitled group ID returns null even on macOS 15+ where NSFileManager returns a TCC-blocked path.
            if (OperatingSystem.IsMacOS())
            {
                string? macPath = Ravia.Host.MacOS.MacOsWindowBackend.TryGetSharedContainerPathCore("group.dev.ravia.unentitled.nonexistent");
                Assert.Null(macPath);
            }

            // TryOpenInSharedContainer falls back cleanly (returns false, never throws) when the shared path is an unwritable file.
            string blockingFile = Path.Combine(tempRoot, "not-a-directory");
            File.WriteAllText(blockingFile, "block");
            inMem.SetSharedContainerPath("group.dev.ravia.blocked", blockingFile);
            Assert.False(SqliteDatabase.TryOpenInSharedContainer(inMem, "group.dev.ravia.blocked", "x.db", out SqliteDatabase? blockedDb));
            Assert.Null(blockedDb);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task AsyncHelpers_CompositeTables_LiveQueryErrorRetention_And_LibVersion()
    {
        Assert.False(string.IsNullOrWhiteSpace(SqliteNativeLibrary.GetVersion()));

        using SqliteDatabase db = SqliteDatabase.OpenInMemory();
        await db.ExecuteAsync("CREATE TABLE a (id INTEGER PRIMARY KEY, label TEXT NOT NULL); CREATE TABLE b (id INTEGER PRIMARY KEY, label TEXT NOT NULL);");

        using SqliteCompositeTableObservable composite = db.ObserveTables("a", "b");
        var compositeCounter = new CountingObserver();
        composite.Subscribe(compositeCounter);

        await db.RunInTransactionAsync(conn =>
        {
            conn.Execute("INSERT INTO a (id, label) VALUES (?, ?);", 1, "from-a");
            conn.Execute("INSERT INTO b (id, label) VALUES (?, ?);", 1, "from-b");
        });
        Assert.True(compositeCounter.Count >= 1);

        List<LaneDW4cNestedContainer.NestedRow> asyncRows = await db.QueryAsync<LaneDW4cNestedContainer.NestedRow>(
            "SELECT id, label FROM a WHERE id = ?;",
            [1]);
        Assert.Single(asyncRows);
        Assert.Equal("from-a", asyncRows[0].Label);

        // LiveQuery retains last-known rows and records LastError when underlying DB is disposed mid-flight.
        using SqliteLiveQuery<LaneDW4cNestedContainer.NestedRow> live = db.CreateLiveQuery<LaneDW4cNestedContainer.NestedRow>(
            "SELECT id, label FROM a WHERE id >= ?;",
            ["a"],
            1);
        live.Refresh();
        Assert.Equal(1, live.Count);
        Assert.Equal("from-a", live[0].Label);

        int iterated = 0;
        foreach (LaneDW4cNestedContainer.NestedRow row in live)
        {
            iterated++;
            Assert.Equal("from-a", row.Label);
        }

        Assert.Equal(1, iterated);

        live.UpdateParameters(1);
        SqliteLiveSnapshot<LaneDW4cNestedContainer.NestedRow> snap = live.GetSnapshot();
        Assert.Equal(1, snap.Count);
        Assert.Null(snap.LastError);

        // Explicit NotifyTableChanged and NotifyAllTablesChanged bump version cleanly.
        long beforeExplicit = db.TableChanges.ChangeVersion;
        db.NotifyTableChanged("a");
        db.NotifyAllTablesChanged();
        Assert.True(db.TableChanges.ChangeVersion >= beforeExplicit + 2);

        // Disposing DB while liveQuery is still alive causes Sync() to retain last-known rows + set LastError without throwing.
        db.Dispose();
        live.UpdateParameters(1);
        Assert.NotNull(live.LastError);
        Assert.Equal(1, live.Count);
    }

    [Fact]
    public void Round1_Regressions_CommitRecovery_Returning_Changes_Coalescing_And_ScalarFirstRow()
    {
        using SqliteDatabase db = SqliteDatabase.OpenInMemory(options: new SqliteOpenOptions(EnableForeignKeys: true));
        db.Execute("""
            CREATE TABLE parent (id INTEGER PRIMARY KEY);
            CREATE TABLE child (
                id INTEGER PRIMARY KEY,
                pid INTEGER NOT NULL REFERENCES parent(id) DEFERRABLE INITIALLY DEFERRED
            );
            CREATE TABLE tasks (id INTEGER PRIMARY KEY AUTOINCREMENT, title TEXT NOT NULL);
            CREATE TABLE audit (id INTEGER PRIMARY KEY AUTOINCREMENT, note TEXT NOT NULL);
            """);

        // 1. Failed deferred-FK COMMIT must allow Dispose() to ROLLBACK so connection is never wedged.
        using (SqliteTransaction tx = db.BeginTransaction())
        {
            db.Execute("INSERT INTO child (id, pid) VALUES (1, 999);");
            Assert.Throws<SqliteException>(() => tx.Commit());
        }

        // Connection must cleanly accept a new transaction immediately after failed Commit + Dispose.
        using (SqliteTransaction tx2 = db.BeginTransaction())
        {
            db.Execute("INSERT INTO parent (id) VALUES (42);");
            db.Execute("INSERT INTO child (id, pid) VALUES (1, 42);");
            tx2.Commit();
        }

        Assert.Equal(1, db.ExecuteScalarInt64("SELECT COUNT(*) FROM child;"));

        // 2. Execute() non-DML statements must NOT repeat stale sqlite3_changes() counts.
        Assert.Equal(2, db.Execute("INSERT INTO tasks (title) VALUES ('a'); INSERT INTO tasks (title) VALUES ('b');"));
        Assert.Equal(0, db.Execute("PRAGMA user_version = 1;"));
        Assert.Equal(1, db.Execute("INSERT INTO tasks (title) VALUES ('c'); CREATE TABLE scratch (x INTEGER); SELECT 1;"));

        // 3. ExecuteScalarInt64 returns FIRST row, not last row.
        Assert.Equal(1, db.ExecuteScalarInt64("SELECT id FROM tasks ORDER BY id ASC;"));
        Assert.Equal(3, db.ExecuteScalarInt64("SELECT id FROM tasks ORDER BY id DESC;"));

        // 4. Exception in multi-statement Execute() still flushes prior committed statement's notification.
        SqliteTableObservable tasksObs = db.ObserveTable("tasks");
        SqliteTableObservable auditObs = db.ObserveTable("audit");
        var tasksCounter = new CountingObserver();
        var auditCounter = new CountingObserver();
        tasksObs.Subscribe(tasksCounter);
        auditObs.Subscribe(auditCounter);

        Assert.Throws<SqliteException>(() =>
            db.Execute("INSERT INTO tasks (title) VALUES ('committed_before_err'); THIS IS INVALID SQL;"));
        Assert.Equal(1, tasksCounter.Count);
        Assert.Equal(0, auditCounter.Count);

        // 5. INSERT ... RETURNING keeps targeted table bits intact across SQLITE_ROW -> SQLITE_DONE, Reset(), and Dispose().
        using (SqliteStatement retStmt = db.Prepare("INSERT INTO tasks (title) VALUES (?) RETURNING id;"))
        {
            retStmt.BindText(1, "ret-done");
            Assert.True(retStmt.Step());
            Assert.True(retStmt.GetRowReader().GetInt64(0) > 0);
            Assert.False(retStmt.Step());
            Assert.Equal(2, tasksCounter.Count);
            Assert.Equal(0, auditCounter.Count);

            // Reset after SQLITE_ROW commits and flushes only tasks.
            retStmt.Reset();
            retStmt.BindText(1, "ret-reset");
            Assert.True(retStmt.Step());
            retStmt.Reset();
            Assert.Equal(3, tasksCounter.Count);
            Assert.Equal(0, auditCounter.Count);
        }

        // Dispose after SQLITE_ROW commits and flushes only tasks.
        using (SqliteStatement retDispose = db.Prepare("INSERT INTO tasks (title) VALUES ('ret-dispose') RETURNING id;"))
        {
            Assert.True(retDispose.Step());
            // Interleaved read while RETURNING is paused on SQLITE_ROW must NOT wipe targeted table bits.
            Assert.True(db.ExecuteScalarInt64("SELECT COUNT(*) FROM audit;") >= 0);
        }

        Assert.Equal(4, tasksCounter.Count);
        Assert.Equal(0, auditCounter.Count);

        // Post-commit observer that opens a new transaction and throws must NOT cause outer tx.Dispose() to roll back the new transaction.
        SqliteTransaction? innerTx = null;
        var throwingPostCommit = new ReentrantObserver(() =>
        {
            if (innerTx is null)
            {
                innerTx = db.BeginTransaction();
                throw new InvalidOperationException("post-commit-observer-failure");
            }
        });
        auditObs.Subscribe(throwingPostCommit);
        try
        {
            using (SqliteTransaction outerTx = db.BeginTransaction())
            {
                db.Execute("INSERT INTO audit (note) VALUES ('commit-then-throw');");
                Assert.Throws<InvalidOperationException>(() => outerTx.Commit());
            }

            // Inner transaction started inside observer must still be active and committable!
            Assert.NotNull(innerTx);
            db.Execute("INSERT INTO tasks (title) VALUES ('inner-still-alive');");
            innerTx!.Commit();
            innerTx.Dispose();
        }
        finally
        {
            auditObs.Unsubscribe(throwingPostCommit);
        }

        Assert.Equal(5, tasksCounter.Count);
        Assert.Equal(1, auditCounter.Count);

        // 6. Multi-table commit & NotifyAllTablesChanged coalesce to exactly 1 notify per composite / live query.
        using SqliteCompositeTableObservable composite = db.ObserveTables("tasks", "audit", "TASKS");
        var compositeCounter = new CountingObserver();
        composite.Subscribe(compositeCounter);

        using SqliteLiveQuery<LaneDW4cNestedContainer.NestedRow> multiLive = db.CreateLiveQuery<LaneDW4cNestedContainer.NestedRow>(
            "SELECT id, title AS label FROM tasks ORDER BY id ASC;",
            ["tasks", "audit"]);
        multiLive.Refresh();
        var liveCounter = new CountingObserver();
        multiLive.Subscribe(liveCounter);

        using (SqliteTransaction tx3 = db.BeginTransaction())
        {
            db.Execute("INSERT INTO tasks (title) VALUES ('join-t');");
            db.Execute("INSERT INTO audit (note) VALUES ('join-a');");
            tx3.Commit();
        }

        Assert.Equal(1, compositeCounter.Count);
        Assert.Equal(1, liveCounter.Count);

        db.NotifyAllTablesChanged();
        Assert.Equal(2, compositeCounter.Count);
        Assert.Equal(2, liveCounter.Count);

        // 7. Refresh() preserves previous latched rows if query subsequently throws (atomic scratch swap).
        int countBeforeDrop = multiLive.Count;
        Assert.True(countBeforeDrop > 0);
        db.Execute("DROP TABLE tasks;");
        Assert.Throws<SqliteException>(() => multiLive.Refresh());
        Assert.Equal(countBeforeDrop, multiLive.Count);

        // 8. OpenInSharedContainer / TryOpenInSharedContainer check IsSupported BEFORE calling GetSharedContainerPath.
        var throwingUnsupported = new ThrowingUnsupportedDirectories();
        Assert.Throws<InvalidOperationException>(() =>
            SqliteDatabase.OpenInSharedContainer(throwingUnsupported, "group.dev.ravia.app", "x.db"));
        Assert.False(SqliteDatabase.TryOpenInSharedContainer(
            throwingUnsupported,
            "group.dev.ravia.app",
            "x.db",
            out SqliteDatabase? neverOpened));
        Assert.Null(neverOpened);
        Assert.Equal(0, throwingUnsupported.SharedCalls);
    }

    private sealed class ThrowingUnsupportedDirectories : IAppDirectories
    {
        public int SharedCalls { get; private set; }
        public bool IsSupported => false;
        public string AppDataDirectory => string.Empty;
        public string CacheDirectory => string.Empty;
        public string TempDirectory => string.Empty;
        public string DocumentsDirectory => string.Empty;
        public bool TrySetExcludeFromBackup(string path, bool exclude) => false;
        public string? GetSharedContainerPath(string groupId)
        {
            SharedCalls++;
            throw new InvalidOperationException("Must not be invoked when IsSupported is false.");
        }
    }

    private enum SByteKind : sbyte { Neg = -5 }
    private enum UShortKind : ushort { Val = 60000 }
    private enum IntKind : int { Val = -1000 }
    private enum UIntKind : uint { Val = 3000000000u }
    private enum LongKind : long { Val = 5000000000L }

    [Fact]
    public async Task EdgeCases_Params_Reader_Statements_OverflowTables_AsyncCancel_And_Options()
    {
        // 1. SqliteOpenOptions default ctor + SqliteNativeLibrary.SetCustomResolver rejection after load.
        SqliteOpenOptions defaultOpts = new();
        Assert.Equal(SqliteOpenMode.ReadWriteCreate, defaultOpts.Mode);
        Assert.True(defaultOpts.EnableWal);
        Assert.True(defaultOpts.EnableForeignKeys);
        Assert.Throws<InvalidOperationException>(() => SqliteNativeLibrary.SetCustomResolver(static (_, _, _) => nint.Zero));

        // 2. All SqliteParam named/implicit/enum factories (non-null & null).
        DateTimeOffset dto = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        Guid gid = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
        Assert.Equal(SqliteParamKind.Null, SqliteParam.NamedNull("@n").Kind);
        Assert.Equal(SqliteParamKind.Int64, SqliteParam.Named("@b", (bool?)true).Kind);
        Assert.Equal(SqliteParamKind.Null, SqliteParam.Named("@b", (bool?)null).Kind);
        Assert.Equal(SqliteParamKind.Int64, SqliteParam.Named("@i", (int?)7).Kind);
        Assert.Equal(SqliteParamKind.Null, SqliteParam.Named("@i", (int?)null).Kind);
        Assert.Equal(SqliteParamKind.Int64, SqliteParam.Named("@l", (long?)7L).Kind);
        Assert.Equal(SqliteParamKind.Null, SqliteParam.Named("@l", (long?)null).Kind);
        Assert.Equal(SqliteParamKind.Double, SqliteParam.Named("@f", (float?)1.5f).Kind);
        Assert.Equal(SqliteParamKind.Null, SqliteParam.Named("@f", (float?)null).Kind);
        Assert.Equal(SqliteParamKind.Double, SqliteParam.Named("@d", (double?)2.5).Kind);
        Assert.Equal(SqliteParamKind.Null, SqliteParam.Named("@d", (double?)null).Kind);
        Assert.Equal(SqliteParamKind.Null, SqliteParam.Named("@s", (string?)null).Kind);
        Assert.Equal(SqliteParamKind.Blob, SqliteParam.Named("@ba", new byte[] { 1, 2 }).Kind);
        Assert.Equal(SqliteParamKind.Null, SqliteParam.Named("@ba", (byte[]?)null).Kind);
        Assert.Equal(SqliteParamKind.Blob, SqliteParam.Named("@mem", (ReadOnlyMemory<byte>)new byte[] { 3 }).Kind);
        Assert.Equal(SqliteParamKind.DateTimeOffset, SqliteParam.Named("@dt", (DateTimeOffset?)dto).Kind);
        Assert.Equal(SqliteParamKind.Null, SqliteParam.Named("@dt", (DateTimeOffset?)null).Kind);
        Assert.Equal(SqliteParamKind.Guid, SqliteParam.Named("@g", (Guid?)gid).Kind);
        Assert.Equal(SqliteParamKind.Null, SqliteParam.Named("@g", (Guid?)null).Kind);
        Assert.Equal(SqliteParamKind.Utf8Text, SqliteParam.Utf8("hi"u8.ToArray(), "@u").Kind);
        SqliteParam pMem = (ReadOnlyMemory<byte>)new byte[] { 9 };
        SqliteParam pDto = (DateTimeOffset?)dto;
        SqliteParam pGuid = (Guid?)gid;
        Assert.Equal(SqliteParamKind.Blob, pMem.Kind);
        Assert.Equal(SqliteParamKind.DateTimeOffset, pDto.Kind);
        Assert.Equal(SqliteParamKind.Guid, pGuid.Kind);
        Assert.Equal(-5L, SqliteParam.FromEnum(SByteKind.Neg).Int64Value);
        Assert.Equal(60000L, SqliteParam.FromEnum(UShortKind.Val).Int64Value);
        Assert.Equal(-1000L, SqliteParam.FromEnum(IntKind.Val).Int64Value);
        Assert.Equal(3000000000L, SqliteParam.FromEnum(UIntKind.Val).Int64Value);
        Assert.Equal(5000000000L, SqliteParam.FromEnum(LongKind.Val).Int64Value);

        // 3. Named shared-cache in-memory DB + Statement typed binds (incl. >512B rented UTF-8 & >256B named param).
        using SqliteDatabase db = SqliteDatabase.OpenInMemory(sharedCacheName: $"m11g_{Guid.NewGuid():N}");
        db.Execute("CREATE TABLE edge_t (id INTEGER PRIMARY KEY, b INTEGER, d REAL, t TEXT, u TEXT, bl BLOB, nu TEXT);");

        string longText = new('x', 700);
        string longParamName = "@" + new string('p', 280);
        using (SqliteStatement stmt = db.Prepare($"INSERT INTO edge_t (id, b, d, t, u, bl, nu) VALUES (?, ?, ?, ?, ?, ?, {longParamName});"))
        {
            stmt.BindInt64(1, 1);
            stmt.BindBoolean(2, true);
            stmt.BindDouble(3, 3.14);
            stmt.BindText(4, longText);
            stmt.BindUtf8(5, "utf8-val"u8);
            stmt.BindBlob(6, new byte[] { 10, 20 });
            stmt.BindParam(7, SqliteParam.NamedNull(longParamName));
            Assert.False(stmt.Step());
            stmt.Reset();
            stmt.ClearBindings();

            // Empty UTF-8 & empty BLOB bind as non-NULL via empty sentinel.
            stmt.BindInt64(1, 2);
            stmt.BindBoolean(2, false);
            stmt.BindDouble(3, 0.0);
            stmt.BindText(4, ReadOnlySpan<char>.Empty);
            stmt.BindUtf8(5, ReadOnlySpan<byte>.Empty);
            stmt.BindBlob(6, ReadOnlySpan<byte>.Empty);
            stmt.BindNull(7);
            Assert.False(stmt.Step());
            stmt.Reset();

            // Missing named parameter & out-of-range index throw SqliteException.
            Assert.Throws<SqliteException>(() => stmt.BindParam(1, SqliteParam.Named("@does_not_exist", 1)));
            Assert.Throws<SqliteException>(() => stmt.BindInt64(99, 1));
            stmt.BindParameters([3, true, 1.0, "s", SqliteParam.Utf8("u"u8.ToArray()), new byte[] { 1 }, SqliteParam.Null]);
            Assert.False(stmt.Step());
        }

        // Verify SqliteRowReader span accessors, GetOrdinal, and NULL/invalid-format exceptions.
        db.QueryEach("SELECT id, b, d, t, u, bl, nu FROM edge_t ORDER BY id ASC;", (in SqliteRowReader r) =>
        {
            Assert.Equal(0, r.GetOrdinal("id"u8));
            Assert.Equal(-1, r.GetOrdinal("missing_col"u8));
            long id = r.GetInt64(0);
            if (id == 1)
            {
                Assert.Equal(700, r.GetUtf8Span(3).Length);
                Assert.Equal(2, r.GetBlobSpan(5).Length);
                AssertThrowsSqlite(in r, static (in SqliteRowReader x) => _ = x.GetUtf8Span(6));
                AssertThrowsSqlite(in r, static (in SqliteRowReader x) => _ = x.GetBlobSpan(6));
                AssertThrowsSqlite(in r, static (in SqliteRowReader x) => _ = x.GetInt64(6));
                AssertThrowsSqlite(in r, static (in SqliteRowReader x) => _ = x.GetInt32(6));
                AssertThrowsSqlite(in r, static (in SqliteRowReader x) => _ = x.GetInt16(6));
                AssertThrowsSqlite(in r, static (in SqliteRowReader x) => _ = x.GetByte(6));
                AssertThrowsSqlite(in r, static (in SqliteRowReader x) => _ = x.GetBoolean(6));
                AssertThrowsSqlite(in r, static (in SqliteRowReader x) => _ = x.GetDouble(6));
                AssertThrowsSqlite(in r, static (in SqliteRowReader x) => _ = x.GetSingle(6));
                AssertThrowsSqlite(in r, static (in SqliteRowReader x) => _ = x.GetString(6));
                AssertThrowsSqlite(in r, static (in SqliteRowReader x) => _ = x.GetBlob(6));
                AssertThrowsSqlite(in r, static (in SqliteRowReader x) => _ = x.GetDateTimeOffset(6));
                AssertThrowsSqlite(in r, static (in SqliteRowReader x) => _ = x.GetGuid(6));
                AssertThrowsSqlite(in r, static (in SqliteRowReader x) => _ = x.GetDateTimeOffset(4));
                AssertThrowsSqlite(in r, static (in SqliteRowReader x) => _ = x.GetGuid(4));
                AssertThrowsSqlite(in r, static (in SqliteRowReader x) => _ = x.GetGuid(5));
            }
            else if (id == 2)
            {
                Assert.False(r.IsNull(3));
                Assert.False(r.IsNull(4));
                Assert.False(r.IsNull(5));
                Assert.True(r.GetUtf8Span(4).IsEmpty);
                Assert.True(r.GetBlobSpan(5).IsEmpty);
            }
        });

        // 4. Overflow >64 table slots in SqliteHookCoordinator + wildcard live query + empty snapshot + nested txn guard.
        for (int i = 0; i < 68; i++)
        {
            _ = db.ObserveTable($"overflow_tbl_{i}");
        }

        db.Execute("CREATE TABLE overflow_tbl_66 (id INTEGER PRIMARY KEY);");
        SqliteTableObservable obs66 = db.ObserveTable("overflow_tbl_66");
        var obs66Counter = new CountingObserver();
        obs66.Subscribe(obs66Counter);
        db.Execute("INSERT INTO overflow_tbl_66 (id) VALUES (1);");
        Assert.Equal(1, obs66Counter.Count);
        obs66.Unsubscribe(obs66Counter);

        using SqliteLiveQuery<LaneDW4cNestedContainer.NestedRow> wildcardLive = db.CreateLiveQuery<LaneDW4cNestedContainer.NestedRow>(
            "SELECT id, t AS label FROM edge_t WHERE id = 3;",
            ReadOnlySpan<string>.Empty);
        Assert.True(wildcardLive.IsStale);
        Assert.Equal(1, wildcardLive.Sync());
        Assert.False(wildcardLive.IsStale);
        Assert.Equal(0, SqliteLiveSnapshot<LaneDW4cNestedContainer.NestedRow>.Empty.Count);
        wildcardLive.UpdateParameters();
        wildcardLive.Dispose();
        wildcardLive.Dispose();

        using (SqliteTransaction tx = db.BeginTransaction(immediate: false))
        {
            Assert.Throws<InvalidOperationException>(() => db.BeginTransaction());
            tx.Rollback();
            tx.Rollback();
        }

        // 5. Async helpers pre-canceled CancellationToken + OpenInAppData happy path.
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => db.ExecuteAsync("SELECT 1;", cancellationToken: cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => db.QueryAsync<LaneDW4cNestedContainer.NestedRow>("SELECT 1 AS id, 'a' AS label;", cancellationToken: cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => db.RunInTransactionAsync(_ => { }, cancellationToken: cts.Token));

        string tempDir = Path.Combine(Path.GetTempPath(), $"ravia-appdata-{Guid.NewGuid():N}");
        try
        {
            var appDirs = new InMemoryAppDirectories(appDataDirectory: tempDir);
            using SqliteDatabase appDb = SqliteDatabase.OpenInAppData(appDirs, "local.db", new SqliteOpenOptions(ExcludeFromBackup: true));
            Assert.True(File.Exists(Path.Combine(tempDir, "local.db")));
            Assert.True(appDirs.IsExcludedFromBackup(Path.Combine(tempDir, "local.db")));
            Assert.True(appDb.LastInsertRowId >= 0);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static void AssertThrowsSqlite(in SqliteRowReader reader, SqliteRowAction action)
    {
        try
        {
            action(in reader);
            Assert.Fail("Expected SqliteException.");
        }
        catch (SqliteException)
        {
            // Expected.
        }
    }

    private sealed class CountingObserver : IRaviaObserver
    {
        public int Count { get; private set; }
        public void OnObservableChanged() => Count++;
    }

    private sealed class ReentrantObserver(Action onChanged) : IRaviaObserver
    {
        public void OnObservableChanged() => onChanged();
    }

    private sealed class LiveMetricsComponent(SqliteDatabase db) : RaviaComponent
    {
        private SqliteLiveQuery<LaneDW4cScalarRow>? _query;

        public void MarkDirty() => StateHasChanged();

        protected override void OnInitialized()
        {
            _query = db.CreateLiveQuery<LaneDW4cScalarRow>(
                "SELECT id, count, done, score FROM metrics ORDER BY id ASC;",
                ["metrics"]);
            Observe(_query);
            _query.Refresh();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            int count = _query is not null ? _query.Sync() : 0;
            ReadOnlySpan<LaneDW4cScalarRow> rows = _query is not null ? _query.Rows : ReadOnlySpan<LaneDW4cScalarRow>.Empty;

            b.OpenCol(Style.Default, selfId.Value, 1u);
            b.Text(Style.Default, $"Metrics: {count}", selfId.Value, 2u);
            foreach (LaneDW4cScalarRow row in rows)
            {
                b.Text(Style.Default, $"#{row.Id}:{row.Count}", selfId.Value, (uint)(100 + row.Id));
            }

            b.CloseCol();
        }

        public override void OnUnmount()
        {
            _query?.Dispose();
            _query = null;
            base.OnUnmount();
        }
    }
}
