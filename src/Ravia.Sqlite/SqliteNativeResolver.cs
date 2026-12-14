using System.Reflection;
using System.Runtime.InteropServices;

namespace Ravia.Sqlite;

/// <summary>
/// Native SQLite library resolution hooks for <c>Ravia.Sqlite</c>.
/// </summary>
public static class SqliteNativeLibrary
{
    /// <summary>
    /// Installs a custom <see cref="DllImportResolver"/> for the logical <c>"ravia_sqlite3"</c>
    /// native library (for example, to supply SQLCipher or a custom SQLite build).
    /// Must be called once before the first <see cref="SqliteDatabase"/> operation; throws
    /// <see cref="InvalidOperationException"/> if the native resolver has already been initialized
    /// or a custom resolver was already configured.
    /// </summary>
    public static void SetCustomResolver(DllImportResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        SqliteNativeResolver.SetCustomResolver(resolver);
    }

    /// <summary>
    /// Returns the runtime SQLite library version string reported by <c>sqlite3_libversion()</c>.
    /// </summary>
    public static unsafe string GetVersion()
    {
        byte* ptr = SqliteNative.LibVersion();
        return ptr is null ? string.Empty : Marshal.PtrToStringUTF8((nint)ptr) ?? string.Empty;
    }
}

internal static class SqliteNativeResolver
{
    internal const string LogicalLibraryName = "ravia_sqlite3";

    private static readonly Lock s_lock = new();
    private static DllImportResolver? s_customResolver;
    private static bool s_registered;
    private static bool s_handleResolved;

    internal static void SetCustomResolver(DllImportResolver resolver)
    {
        lock (s_lock)
        {
            if (s_handleResolved)
            {
                throw new InvalidOperationException(
                    "Cannot configure a custom SQLite native resolver after the SQLite native library has already been loaded.");
            }

            if (s_customResolver is not null)
            {
                throw new InvalidOperationException(
                    "A custom SQLite native resolver has already been configured.");
            }

            s_customResolver = resolver;
        }
    }

    internal static void EnsureRegistered()
    {
        lock (s_lock)
        {
            if (s_registered)
            {
                return;
            }

            NativeLibrary.SetDllImportResolver(typeof(SqliteNative).Assembly, Resolve);
            s_registered = true;
        }
    }

    private static nint Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, LogicalLibraryName, StringComparison.Ordinal))
        {
            return nint.Zero;
        }

        DllImportResolver? custom;
        lock (s_lock)
        {
            s_handleResolved = true;
            custom = s_customResolver;
        }

        if (custom is not null)
        {
            nint customHandle = custom(libraryName, assembly, searchPath);
            if (customHandle != nint.Zero)
            {
                return customHandle;
            }
        }

        // Apple OS (macOS 11+ / iOS 16+): /usr/lib/libsqlite3.dylib lives in the dyld shared cache
        // (File.Exists returns false on disk), so invoke NativeLibrary.TryLoad directly without checking File.Exists.
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst())
        {
            if (NativeLibrary.TryLoad("/usr/lib/libsqlite3.dylib", out nint appleSystem))
            {
                return appleSystem;
            }

            if (NativeLibrary.TryLoad("libsqlite3.dylib", assembly, searchPath, out nint appleDylib))
            {
                return appleDylib;
            }

            if (NativeLibrary.TryLoad("sqlite3", assembly, searchPath, out nint appleShort))
            {
                return appleShort;
            }

            return nint.Zero;
        }

        if (OperatingSystem.IsAndroid())
        {
            if (NativeLibrary.TryLoad("e_sqlite3", assembly, searchPath, out nint androidLib))
            {
                return androidLib;
            }

            if (NativeLibrary.TryLoad("libe_sqlite3.so", assembly, searchPath, out nint androidSo))
            {
                return androidSo;
            }

            return nint.Zero;
        }

        if (NativeLibrary.TryLoad("e_sqlite3", assembly, searchPath, out nint embedded))
        {
            return embedded;
        }

        if (NativeLibrary.TryLoad("sqlite3", assembly, searchPath, out nint sys))
        {
            return sys;
        }

        if (NativeLibrary.TryLoad("libsqlite3.so.0", assembly, searchPath, out nint linuxSo))
        {
            return linuxSo;
        }

        return nint.Zero;
    }
}
