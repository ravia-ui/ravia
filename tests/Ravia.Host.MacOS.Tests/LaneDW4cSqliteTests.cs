using Ravia.Bridge;
using Ravia.Sqlite;
using Ravia.Testing;
using Xunit;

namespace Ravia.Host.MacOS.Tests;

public enum LaneDW4cPriority : byte
{
    Low = 0,
    Normal = 1,
    High = 2,
}

[RaviaSqlRow]
public readonly partial record struct LaneDW4cScalarRow(
    long Id,
    int Count,
    bool Done,
    double Score);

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

    private sealed class CountingObserver : IRaviaObserver
    {
        public int Count { get; private set; }
        public void OnObservableChanged() => Count++;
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
