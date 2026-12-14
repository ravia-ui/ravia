namespace Ravia.Sqlite;

/// <summary>
/// Access mode used when opening a <see cref="SqliteDatabase"/>.
/// </summary>
public enum SqliteOpenMode : byte
{
    /// <summary>Opens the database for reading and writing, creating it if it does not exist.</summary>
    ReadWriteCreate = 0,

    /// <summary>Opens an existing database for reading and writing (fails if missing).</summary>
    ReadWrite = 1,

    /// <summary>Opens an existing database in read-only mode (skips write PRAGMAs).</summary>
    ReadOnly = 2,

    /// <summary>Opens an in-memory database.</summary>
    Memory = 3,
}

/// <summary>
/// SQLite fundamental storage class of a result column value.
/// </summary>
public enum SqliteColumnType : byte
{
    /// <summary>64-bit signed integer (<c>SQLITE_INTEGER</c>).</summary>
    Integer = 1,

    /// <summary>64-bit IEEE floating-point number (<c>SQLITE_FLOAT</c>).</summary>
    Float = 2,

    /// <summary>UTF-8 text string (<c>SQLITE_TEXT</c>).</summary>
    Text = 3,

    /// <summary>Raw binary blob (<c>SQLITE_BLOB</c>).</summary>
    Blob = 4,

    /// <summary>SQL <c>NULL</c> (<c>SQLITE_NULL</c>).</summary>
    Null = 5,
}

/// <summary>
/// Configuration options for <see cref="SqliteDatabase.Open(string, SqliteOpenOptions?)"/> and related factories.
/// Never configures <c>PRAGMA locking_mode=EXCLUSIVE</c> so iOS App-Group databases remain safe against
/// background watchdog termination (<c>0xdead10cc</c>).
/// </summary>
/// <param name="Mode">Database open mode (default <see cref="SqliteOpenMode.ReadWriteCreate"/>).</param>
/// <param name="EnableWal">Enables <c>PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;</c> on writable file-backed databases (default <c>true</c>).</param>
/// <param name="EnableForeignKeys">Enables <c>PRAGMA foreign_keys=ON;</c> (default <c>true</c>).</param>
/// <param name="BusyTimeoutMs">SQLite busy timeout in milliseconds via <c>sqlite3_busy_timeout</c> (default <c>5000</c>).</param>
/// <param name="ExcludeFromBackup">When <c>true</c>, calls <c>IAppDirectories.TrySetExcludeFromBackup(path, true)</c> in <c>OpenInAppData</c>/<c>OpenInSharedContainer</c> (default <c>false</c>).</param>
public readonly record struct SqliteOpenOptions(
    SqliteOpenMode Mode = SqliteOpenMode.ReadWriteCreate,
    bool EnableWal = true,
    bool EnableForeignKeys = true,
    int BusyTimeoutMs = 5_000,
    bool ExcludeFromBackup = false)
{
    /// <summary>Initializes <see cref="SqliteOpenOptions"/> with production defaults (WAL, FKs, 5 s busy timeout).</summary>
    public SqliteOpenOptions()
        : this(SqliteOpenMode.ReadWriteCreate)
    {
    }

    /// <summary>Default production options (ReadWriteCreate, WAL enabled, foreign keys enabled, 5 s busy timeout).</summary>
    public static SqliteOpenOptions Default => new(SqliteOpenMode.ReadWriteCreate);
}

/// <summary>
/// Single forward-only schema migration applied transactionally by <see cref="SqliteDatabase.Migrate"/>
/// using SQLite's built-in <c>PRAGMA user_version</c>.
/// </summary>
/// <param name="Version">Strictly positive, monotonically increasing integer schema version.</param>
/// <param name="Name">Human-readable migration name used in diagnostic error messages.</param>
/// <param name="Sql">One or more semicolon-separated SQL statements executed inside <c>BEGIN IMMEDIATE ... COMMIT</c>.</param>
public readonly record struct SqliteMigration(int Version, string Name, string Sql);
