namespace Ravia.Sqlite;

/// <summary>
/// Primary SQLite result codes returned by native <c>sqlite3_*</c> operations.
/// </summary>
public enum SqliteErrorCode
{
    /// <summary>Successful result (<c>SQLITE_OK</c>).</summary>
    Ok = 0,

    /// <summary>Generic SQL error (<c>SQLITE_ERROR</c>).</summary>
    Error = 1,

    /// <summary>Internal logic error (<c>SQLITE_INTERNAL</c>).</summary>
    Internal = 2,

    /// <summary>Access permission denied (<c>SQLITE_PERM</c>).</summary>
    Perm = 3,

    /// <summary>Callback routine requested an abort (<c>SQLITE_ABORT</c>).</summary>
    Abort = 4,

    /// <summary>The database file is locked (<c>SQLITE_BUSY</c>).</summary>
    Busy = 5,

    /// <summary>A table in the database is locked (<c>SQLITE_LOCKED</c>).</summary>
    Locked = 6,

    /// <summary>Memory allocation failed (<c>SQLITE_NOMEM</c>).</summary>
    NoMem = 7,

    /// <summary>Attempt to write a readonly database (<c>SQLITE_READONLY</c>).</summary>
    ReadOnly = 8,

    /// <summary>Operation terminated by interrupt (<c>SQLITE_INTERRUPT</c>).</summary>
    Interrupt = 9,

    /// <summary>Disk I/O error occurred (<c>SQLITE_IOERR</c>).</summary>
    IoErr = 10,

    /// <summary>The database disk image is malformed (<c>SQLITE_CORRUPT</c>).</summary>
    Corrupt = 11,

    /// <summary>Unknown opcode (<c>SQLITE_NOTFOUND</c>).</summary>
    NotFound = 12,

    /// <summary>Database or disk is full (<c>SQLITE_FULL</c>).</summary>
    Full = 13,

    /// <summary>Unable to open the database file (<c>SQLITE_CANTOPEN</c>).</summary>
    CantOpen = 14,

    /// <summary>Database lock protocol error (<c>SQLITE_PROTOCOL</c>).</summary>
    Protocol = 15,

    /// <summary>Database schema changed (<c>SQLITE_SCHEMA</c>).</summary>
    Schema = 17,

    /// <summary>String or BLOB exceeds size limit (<c>SQLITE_TOOBIG</c>).</summary>
    TooBig = 18,

    /// <summary>Abort due to constraint violation (<c>SQLITE_CONSTRAINT</c>).</summary>
    Constraint = 19,

    /// <summary>Data type mismatch (<c>SQLITE_MISMATCH</c>).</summary>
    Mismatch = 20,

    /// <summary>Library used incorrectly (<c>SQLITE_MISUSE</c>).</summary>
    Misuse = 21,

    /// <summary>Authorization denied (<c>SQLITE_AUTH</c>).</summary>
    Auth = 23,

    /// <summary>Parameter index out of range (<c>SQLITE_RANGE</c>).</summary>
    Range = 25,

    /// <summary>File opened that is not a database file (<c>SQLITE_NOTADB</c>).</summary>
    NotADb = 26,
}

/// <summary>
/// Exception thrown when a native SQLite operation, schema mapping, or column read fails.
/// </summary>
public sealed class SqliteException : Exception
{
    /// <summary>Creates a <see cref="SqliteException"/> with primary and extended SQLite result codes.</summary>
    public SqliteException(int errorCode, int extendedErrorCode, string message)
        : base(message)
    {
        ErrorCode = (SqliteErrorCode)(errorCode & 0xFF);
        RawErrorCode = errorCode;
        ExtendedErrorCode = extendedErrorCode;
    }

    /// <summary>Creates a <see cref="SqliteException"/> for a mapping or validation failure.</summary>
    public SqliteException(SqliteErrorCode errorCode, string message)
        : this((int)errorCode, (int)errorCode, message)
    {
    }

    /// <summary>Primary SQLite error code (masked to the lower 8 bits).</summary>
    public SqliteErrorCode ErrorCode { get; }

    /// <summary>Raw integer result code returned by SQLite.</summary>
    public int RawErrorCode { get; }

    /// <summary>Extended SQLite error code returned by <c>sqlite3_extended_errcode</c>.</summary>
    public int ExtendedErrorCode { get; }
}
