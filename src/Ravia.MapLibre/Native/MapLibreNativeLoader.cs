using System.Reflection;
using System.Runtime.InteropServices;

namespace Ravia.MapLibre.Native;

/// <summary>
/// Native loader and <c>DllImportResolver</c> for pinned <c>maplibre-native-c</c>
/// (<c>v0.202612.2</c>, <c>MLN_C_VERSION == 0</c>). Probes <see cref="AppContext.BaseDirectory"/>
/// first (solving macOS <c>@rpath</c> under <c>PublishAot=true</c>), then
/// <c>MAPLIBRE_NATIVE_C_DIR</c>, then the per-user Ravia cache directory.
/// </summary>
public static class MapLibreNativeLoader
{
    /// <summary>Pinned <c>maplibre-native-ffi</c> release tag expected by this package.</summary>
    public const string PinnedReleaseTag = "v0.202612.2";

    /// <summary>Expected <c>mln_c_version()</c> ABI version (<c>0</c>).</summary>
    public const uint ExpectedCAbiVersion = 0u;

    internal const string LibraryName = "maplibre-native-c";

    private static readonly Lock s_probeLock = new();
    private static bool s_resolverRegistered;
    private static bool s_probed;
    private static bool s_available;
    private static string s_unavailableReason = "maplibre-native-c has not been probed yet.";
    private static string? s_resolvedLibraryPath;

    /// <summary>
    /// True when the native <c>maplibre-native-c</c> shared library was located, loaded, and
    /// verified against <see cref="ExpectedCAbiVersion"/>.
    /// </summary>
    public static bool IsAvailable
    {
        get
        {
            EnsureProbed();
            return s_available;
        }
    }

    /// <summary>Full path to the loaded <c>maplibre-native-c</c> shared library, or <c>null</c> when unavailable.</summary>
    public static string? ResolvedLibraryPath
    {
        get
        {
            EnsureProbed();
            return s_resolvedLibraryPath;
        }
    }

    /// <summary>Human-readable diagnostic explaining why <see cref="IsAvailable"/> is <c>false</c>.</summary>
    public static string UnavailableReason
    {
        get
        {
            EnsureProbed();
            return s_unavailableReason;
        }
    }

    /// <summary>
    /// Registers the <c>maplibre-native-c</c> <see cref="DllImportResolver"/> once on first use
    /// (safe under NativeAOT <c>PublishAot=true</c>, zero <c>[ModuleInitializer]</c> suppression).
    /// </summary>
    internal static void EnsureResolverRegistered()
    {
        if (Volatile.Read(ref s_resolverRegistered))
        {
            return;
        }

        lock (s_probeLock)
        {
            if (s_resolverRegistered)
            {
                return;
            }

            NativeLibrary.SetDllImportResolver(typeof(MapLibreNativeLoader).Assembly, ResolveLibrary);
            Volatile.Write(ref s_resolverRegistered, true);
        }
    }

    /// <summary>
    /// Initializes Android platform bindings inside <c>maplibre-native-c</c> (<c>mln_android_init</c>).
    /// Call once from the Android host <c>Activity.OnCreate</c> before creating a <see cref="MapLibreController"/>.
    /// </summary>
    public static unsafe void InitAndroid(nint jniEnv, nint androidContext)
    {
        if (!OperatingSystem.IsAndroid())
        {
            return;
        }

        EnsureResolverRegistered();

        if (jniEnv == 0 || androidContext == 0)
        {
            throw new ArgumentException("Both jniEnv and androidContext must be non-zero on Android.");
        }

        MlnDiagnostic diag = MlnDiagnostic.Create();
        MlnStatus status = MapLibreNativeMethods.AndroidInit(jniEnv, androidContext, &diag);
        if (status != MlnStatus.Ok)
        {
            throw new InvalidOperationException($"mln_android_init failed ({status}): {diag.GetMessage()}");
        }
    }

    /// <summary>Returns the canonical platform-specific shared library filename for <c>maplibre-native-c</c>.</summary>
    internal static string GetPlatformLibraryFileName()
    {
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS())
        {
            return "libmaplibre-native-c.dylib";
        }

        if (OperatingSystem.IsWindows())
        {
            return "maplibre-native-c.dll";
        }

        return "libmaplibre-native-c.so";
    }

    /// <summary>Returns the canonical <c>maplibre-native-ffi</c> archive RID string for the current OS/architecture.</summary>
    internal static string GetCurrentRid()
    {
        Architecture arch = RuntimeInformation.ProcessArchitecture;
        if (OperatingSystem.IsMacOS())
        {
            return arch == Architecture.Arm64 ? "macos-arm64" : "macos-x64";
        }

        if (OperatingSystem.IsIOS())
        {
            return "ios-arm64";
        }

        if (OperatingSystem.IsAndroid())
        {
            return arch == Architecture.Arm64 ? "android-arm64" : "android-x64";
        }

        if (OperatingSystem.IsWindows())
        {
            return arch == Architecture.Arm64 ? "windows-arm64" : "windows-x64";
        }

        return arch == Architecture.Arm64 ? "linux-gnu-arm64" : "linux-gnu-x64";
    }

    /// <summary>Enumerates ordered probe paths for <c>maplibre-native-c</c>.</summary>
    internal static string[] GetCandidatePaths(string? baseDir, string? envDir, string? homeDir, string rid, string fileName)
    {
        var list = new List<string>(5);
        if (!string.IsNullOrWhiteSpace(baseDir))
        {
            list.Add(Path.Combine(baseDir, fileName));
            list.Add(Path.Combine(baseDir, "lib", fileName));
        }

        if (!string.IsNullOrWhiteSpace(envDir))
        {
            list.Add(Path.Combine(envDir, fileName));
            list.Add(Path.Combine(envDir, "lib", fileName));
        }

        if (!string.IsNullOrWhiteSpace(homeDir))
        {
            list.Add(Path.Combine(homeDir, ".cache", "ravia", "maplibre-native-c", PinnedReleaseTag, rid, "lib", fileName));
        }

        return list.ToArray();
    }

    internal static void ResetProbeCacheForTesting()
    {
        lock (s_probeLock)
        {
            s_probed = false;
            s_available = false;
            s_resolvedLibraryPath = null;
            s_unavailableReason = "Reset for test.";
        }
    }

    private static void EnsureProbed()
    {
        EnsureResolverRegistered();
        if (Volatile.Read(ref s_probed))
        {
            return;
        }

        lock (s_probeLock)
        {
            if (s_probed)
            {
                return;
            }

            try
            {
                if (TryFindLibrary(out nint handle, out string? path))
                {
                    // Keep the resolved handle loaded for subsequent LibraryImport calls.
                    _ = handle;
                    uint abi = MapLibreNativeMethods.CVersion();
                    if (abi == ExpectedCAbiVersion)
                    {
                        s_resolvedLibraryPath = path;
                        s_available = true;
                        s_unavailableReason = string.Empty;
                    }
                    else
                    {
                        s_available = false;
                        s_unavailableReason =
                            $"Loaded maplibre-native-c from '{path ?? LibraryName}', but mln_c_version() returned {abi} (expected {ExpectedCAbiVersion} for {PinnedReleaseTag}).";
                    }
                }
                else
                {
                    s_available = false;
                    s_unavailableReason =
                        $"Native library '{GetPlatformLibraryFileName()}' ({PinnedReleaseTag}) was not found. " +
                        $"Run 'make fetch-maplibre' (or './tools/fetch-maplibre-native.sh') or inject MockMapLibreEngine for headless tests.";
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                s_available = false;
                s_unavailableReason =
                    $"Failed to load maplibre-native-c ({PinnedReleaseTag}): {ex.Message}. " +
                    $"Run 'make fetch-maplibre' or inject MockMapLibreEngine for headless tests.";
            }
            finally
            {
                Volatile.Write(ref s_probed, true);
            }
        }
    }

    private static nint ResolveLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, LibraryName, StringComparison.Ordinal))
        {
            return 0;
        }

        if (TryFindLibrary(out nint handle, out _))
        {
            return handle;
        }

        return NativeLibrary.TryLoad(libraryName, assembly, searchPath, out nint fallback) ? fallback : 0;
    }

    private static bool TryFindLibrary(out nint handle, out string? resolvedPath)
    {
        string fileName = GetPlatformLibraryFileName();
        string rid = GetCurrentRid();
        string? envDir = Environment.GetEnvironmentVariable("MAPLIBRE_NATIVE_C_DIR");
        string? homeDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] candidates = GetCandidatePaths(AppContext.BaseDirectory, envDir, homeDir, rid, fileName);

        for (int i = 0; i < candidates.Length; i++)
        {
            string candidate = candidates[i];
            if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out handle))
            {
                resolvedPath = candidate;
                return true;
            }
        }

        if (NativeLibrary.TryLoad(fileName, typeof(MapLibreNativeLoader).Assembly, DllImportSearchPath.SafeDirectories, out handle))
        {
            resolvedPath = fileName;
            return true;
        }

        handle = 0;
        resolvedPath = null;
        return false;
    }
}
