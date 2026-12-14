---
title: "SQLite & Shared App-Group Storage"
description: "Opt-in NativeAOT Ravia.Sqlite with compile-time [RaviaSqlRow] readers, commit-consistent IRaviaObservable table invalidation, and shared containers for iOS WidgetKit and Android Jetpack Glance."
---

`Ravia.Sqlite` is an **opt-in**, `IsAotCompatible=true`, zero-reflection SQLite persistence library for Ravia UI. Apps that do not reference `Ravia.Sqlite` pay **0 B** in binary size and RAM.

Install it into any Ravia project in one command:

```bash
ravia add sqlite
```

## Native SQLite Engine by Platform

`Ravia.Sqlite` uses pure C# 15 `[LibraryImport("ravia_sqlite3")]` P/Invokes with `[assembly: DisableRuntimeMarshalling]` and a lazy `NativeLibrary.SetDllImportResolver`:

| Platform | Native Library | Bundle Overhead |
|---|---|---|
| **macOS & iOS** | System `/usr/lib/libsqlite3.dylib` (dyld shared cache, WAL + FTS5 + JSON1) | `0 B` |
| **Android** | Bundled `SourceGear.sqlite3` (`3.55.0`, zero managed DLLs, `arm64-v8a` 16 KB ELF aligned) | Auto-embedded `libe_sqlite3.so` |
| **Windows / Linux** | `"e_sqlite3"` fallback to system `"sqlite3"` / `"libsqlite3.so.0"` | Opt-in |

Advanced apps needing SQLCipher or a custom SQLite build can install a one-shot resolver before opening any database via `SqliteNativeLibrary.SetCustomResolver(...)`.

## 1. Define a Compile-Time `[RaviaSqlRow]` Model

Declare your row type as `partial` in a `.cs` or `.ravia.cs` file (never inside a `.ravia` `@code` block — Roslyn generators do not chain across `Ravia.Compiler`, which triggers diagnostic `RSQL006`):

```csharp snippet="LaneDW4cSnippets.cs#sqlite-row-model"
```

`Ravia.Sqlite.Generators` (packed inside `Ravia.Sqlite` under `analyzers/dotnet/cs`) implements `ISqlRowReader<T>` at compile time:

- **Supported types:** `long`, `int`, `short`, `byte`, `bool`, `double`, `float`, `string`, `byte[]`, `DateTimeOffset`, `Guid`, any `enum`, and nullable variants (`T?`).
- **Canonical cross-language encodings:** `DateTimeOffset` binds at `0 B` GC as UTC ISO-8601 `"O"` `TEXT` (reads ISO-8601 `TEXT` and Unix-ms `INTEGER`); `Guid` binds at `0 B` GC as lowercase 36-char `"D"` `TEXT` (matching Swift `UUID` and Kotlin `java.util.UUID`; reads 36-char `TEXT` and 16-byte `BLOB`); `enum` binds via zero-boxing `SqliteParam.FromEnum<TEnum>(value)` as `INTEGER`.
- **Column matching:** Exact ASCII case-insensitive match first, plus a compile-time `snake_case` fallback when `[RaviaSqlColumn("...")]` is not explicitly specified.
- **Diagnostics:** `RSQL001` (non-partial/abstract/generic target), `RSQL002` (unconstructible or ignored `required` member), `RSQL003` (unsupported column type), `RSQL004` (duplicate column name), `RSQL005` (zero mapped columns), `RSQL006` (`[RaviaSqlRow]` inside `.ravia` `@code`).

## 2. Open, Migrate & Share Across Companion Extensions

`IAppDirectories.GetSharedContainerPath(string groupId)` resolves a companion-extension storage root:

- **macOS & iOS:** Calls `NSFileManager.containerURLForSecurityApplicationGroupIdentifier:` (`GetContainerUrl`). Returns `null` honestly if the binary lacks the `com.apple.security.application-groups` entitlement, letting `TryOpenInSharedContainer` fall back cleanly to `AppDataDirectory`.
- **Android:** Resolves `<NoBackupFilesDir>/ravia-shared/<groupId>` (shared directly with same-UID Jetpack `Glance` / `AppWidgetProvider` components and excluded from Android Auto Backup so WAL/SHM files are never partially snapshotted).

```csharp snippet="LaneDW4cSnippets.cs#sqlite-open-and-migrate"
```

## 3. Parameterized Writes & Transactions

`SqliteParam` is an inline non-boxing tagged union passed via `params ReadOnlySpan<SqliteParam>` (zero `object?[]` allocations):

```csharp snippet="LaneDW4cSnippets.cs#sqlite-crud-and-transaction"
```

## 4. Commit-Consistent `Observe(...)` & `0 B` Steady-State Render GC

`SqliteDatabase` registers native `[UnmanagedCallersOnly]` `sqlite3_update_hook`, `sqlite3_commit_hook`, and `sqlite3_rollback_hook` callbacks:

- **Transactions coalesce:** Inserting 100 rows inside `BEGIN ... COMMIT` triggers **1** notification to `ObserveTable("tasks")`.
- **Rollbacks stay silent:** `tx.Rollback()` clears pending dirty bits and fires **0** notifications.
- **Truncate & `WITHOUT ROWID` safe:** Unqualified `DELETE FROM tasks;` commits without firing `update_hook`; `Ravia.Sqlite` detects unattributed write commits and conservatively invalidates registered table observables.
- **Zero-GC `@foreach` rendering:** `SqliteLiveQuery<T>` exposes single-sync `Sync()` and a latched `ReadOnlySpan<T> Rows` so `.ravia` `@foreach` loops allocate **0 B** on steady-state frames without mid-frame tearing.

```csharp snippet="LaneDW4cSnippets.cs#sqlite-live-query"
```

## 5. Companion Widget Recipes (iOS `WidgetKit` & Android `Glance`)

### iOS `WidgetKit` (Swift 6, Read-Only WAL)

Add the same App Group (`group.com.example.myapp`) to both your Ravia iOS app and your `WidgetKit` extension target in Xcode, then read the shared WAL database in read-only mode:

```swift
import Foundation
import SQLite3

struct WidgetTask {
    let id: Int64
    let title: String
    let done: Bool
}

func loadWidgetTasks(groupId: String = "group.com.example.myapp") -> [WidgetTask] {
    guard let container = FileManager.default
        .containerURL(forSecurityApplicationGroupIdentifier: groupId) else {
        return []
    }
    let dbPath = container.appendingPathComponent("tasks.db").path
    var db: OpaquePointer?
    guard sqlite3_open_v2(dbPath, &db, SQLITE_OPEN_READONLY, nil) == SQLITE_OK else {
        sqlite3_close_v2(db)
        return []
    }
    defer { sqlite3_close_v2(db) }
    sqlite3_busy_timeout(db, 1000)

    var stmt: OpaquePointer?
    let sql = "SELECT id, title, done FROM tasks ORDER BY id DESC LIMIT 5;"
    guard sqlite3_prepare_v2(db, sql, -1, &stmt, nil) == SQLITE_OK else { return [] }
    defer { sqlite3_finalize(stmt) }

    var rows: [WidgetTask] = []
    while sqlite3_step(stmt) == SQLITE_ROW {
        let id = sqlite3_column_int64(stmt, 0)
        let title = sqlite3_column_text(stmt, 1).map { String(cString: $0) } ?? ""
        let done = sqlite3_column_int64(stmt, 2) != 0
        rows.append(WidgetTask(id: id, title: title, done: done))
    }
    return rows
}
```

> **iOS `0xdead10cc` backgrounding hygiene:** Never hold an open `SqliteTransaction` or un-reset `SqliteStatement` on an App-Group database across `DidEnterBackground`. `Ravia.Sqlite` never sets `PRAGMA locking_mode=EXCLUSIVE`, and automatically finalizes/resets query statements immediately inside `Execute`/`Query`/`QueryInto`. Call `_db.NotifyAllTablesChanged()` in `OnLifecycleChanged(AppLifecycleState.Active)` to observe any writes performed by a widget while the main app was backgrounded.

### Android Jetpack `Glance` (Kotlin, Same-UID Shared Folder)

Because Android widgets run under your app's package UID, your `GlanceAppWidget` reads the exact database file written via `IAppDirectories.GetSharedContainerPath("group.com.example.myapp")`:

```kotlin
import android.content.Context
import android.database.sqlite.SQLiteDatabase
import java.io.File

data class GlanceTask(val id: Long, val title: String, val done: Boolean)

fun loadGlanceTasks(context: Context, groupId: String = "group.com.example.myapp"): List<GlanceTask> {
    val baseDir = context.noBackupFilesDir ?: context.filesDir
    val dbFile = File(File(File(baseDir, "ravia-shared"), groupId), "tasks.db")
    if (!dbFile.exists()) return emptyList()

    SQLiteDatabase.openDatabase(dbFile.absolutePath, null, SQLiteDatabase.OPEN_READONLY).use { db ->
        db.rawQuery("SELECT id, title, done FROM tasks ORDER BY id DESC LIMIT 5", null).use { c ->
            val result = ArrayList<GlanceTask>(c.count)
            while (c.moveToNext()) {
                result.add(GlanceTask(c.getLong(0), c.getString(1), c.getInt(2) != 0))
            }
            return result
        }
    }
}
```
