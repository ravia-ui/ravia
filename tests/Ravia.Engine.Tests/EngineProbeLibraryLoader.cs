using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Gpu;
using Ravia.Tests;

namespace Ravia.Engine.Tests;

/// <summary>
/// Opt-in staged native library loader and OS dynamic-loader introspection helper for
/// <c>tools/validation/engine_probe.py</c>.
/// </summary>
internal static class EngineProbeLibraryLoader
{
    private const string ProbeLibPathEnv = "RAVIA_ENGINE_PROBE_LIB_PATH";

    private static readonly Lock s_lock = new();
    private static string? s_configuredProbePath;
    private static nint s_loadedHandle;
    private static bool s_resolverRegistered;

    [ModuleInitializer]
    internal static void Initialize()
    {
        string? rawPath = Environment.GetEnvironmentVariable(ProbeLibPathEnv);
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return;
        }

        string fullPath = Path.GetFullPath(rawPath.Trim());
        lock (s_lock)
        {
            if (s_loadedHandle != nint.Zero || s_resolverRegistered)
            {
                return;
            }

            s_configuredProbePath = fullPath;
            NativeLibrary.SetDllImportResolver(typeof(RaviaGpuContext).Assembly, ResolveProbeLibrary);
            s_resolverRegistered = true;
        }
    }

    internal static string? ConfiguredProbePath => s_configuredProbePath;

    /// <summary>
    /// Attempts to configure a different probe path for the current process. Once a native library
    /// handle or DllImportResolver is already bound to this process, rebinding is rejected and the
    /// active handle and path remain unchanged (a fresh process is required).
    /// </summary>
    internal static bool TryConfigureProbePath(string newLibraryPath, out string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newLibraryPath);
        string fullPath = Path.GetFullPath(newLibraryPath.Trim());
        lock (s_lock)
        {
            if (s_loadedHandle != nint.Zero || s_resolverRegistered)
            {
                reason = "Refusing live-process native library swap: engine binary is already bound to this process; start a fresh process instead.";
                return false;
            }

            s_configuredProbePath = fullPath;
            NativeLibrary.SetDllImportResolver(typeof(RaviaGpuContext).Assembly, ResolveProbeLibrary);
            s_resolverRegistered = true;
            reason = string.Empty;
            return true;
        }
    }

    internal static nint GetLoadedLibraryHandle()
    {
        lock (s_lock)
        {
            if (s_loadedHandle != nint.Zero)
            {
                return s_loadedHandle;
            }

            if (!string.IsNullOrWhiteSpace(s_configuredProbePath))
            {
                s_loadedHandle = NativeLibrary.Load(s_configuredProbePath);
                return s_loadedHandle;
            }

            s_loadedHandle = NativeLibraryIdentity.LoadNormalHandle();
            return s_loadedHandle;
        }
    }

    internal static string ResolveLoadedLibraryCanonicalPath() =>
        NativeLibraryIdentity.ResolveCanonicalPath(GetLoadedLibraryHandle());

    internal static string CanonicalizePath(string path) =>
        NativeLibraryIdentity.CanonicalizePath(path);

    internal static string ComputeSha256Hex(string filePath) =>
        NativeLibraryIdentity.ComputeSha256Hex(filePath);

    internal static bool HasExport(string symbolName) =>
        NativeLibraryIdentity.HasExport(GetLoadedLibraryHandle(), symbolName);

    private static nint ResolveProbeLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, NativeLibraryIdentity.LibraryName, StringComparison.Ordinal))
        {
            return nint.Zero;
        }

        lock (s_lock)
        {
            if (s_loadedHandle != nint.Zero)
            {
                return s_loadedHandle;
            }

            if (string.IsNullOrWhiteSpace(s_configuredProbePath) || !File.Exists(s_configuredProbePath))
            {
                throw new FileNotFoundException(
                    $"Configured engine probe native library does not exist: '{s_configuredProbePath}'.",
                    s_configuredProbePath);
            }

            s_loadedHandle = NativeLibrary.Load(s_configuredProbePath);
            return s_loadedHandle;
        }
    }
}
