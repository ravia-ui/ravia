using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Ravia.Gpu;

namespace Ravia.Engine.Tests;

/// <summary>
/// Opt-in staged native library loader and OS dynamic-loader introspection helper for
/// <c>tools/validation/engine_probe.py</c>.
/// </summary>
internal static unsafe partial class EngineProbeLibraryLoader
{
    private const string LibraryName = "ravia_native";
    private const string ProbeLibPathEnv = "RAVIA_ENGINE_PROBE_LIB_PATH";

    private static readonly Lock s_lock = new();
    private static string? s_configuredProbePath;
    private static nint s_loadedHandle;
    private static bool s_resolverRegistered;

    [StructLayout(LayoutKind.Sequential)]
    private struct DlInfo
    {
        public nint DliFname;
        public nint DliFbase;
        public nint DliSname;
        public nint DliSaddr;
    }

    [LibraryImport("libSystem.B.dylib", EntryPoint = "dladdr")]
    private static partial int DlAddrMacOs(nint addr, DlInfo* info);

    [LibraryImport("libc.so.6", EntryPoint = "dladdr")]
    private static partial int DlAddrLinux(nint addr, DlInfo* info);

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleExW", SetLastError = true)]
    private static partial int GetModuleHandleExW(uint dwFlags, nint lpModuleName, nint* phModule);

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleFileNameW", SetLastError = true)]
    private static partial uint GetModuleFileNameW(nint hModule, char* lpFilename, uint nSize);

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

            s_loadedHandle = NativeLibrary.Load(LibraryName, typeof(RaviaGpuContext).Assembly, searchPath: null);
            return s_loadedHandle;
        }
    }

    internal static string ResolveLoadedLibraryCanonicalPath()
    {
        nint handle = GetLoadedLibraryHandle();
        nint symAddr = NativeLibrary.GetExport(handle, "ravia_context_create");
        if (symAddr == nint.Zero)
        {
            throw new InvalidOperationException("Export 'ravia_context_create' was not found in loaded ravia_native.");
        }

        string rawPath;
        if (OperatingSystem.IsMacOS())
        {
            DlInfo info = default;
            if (DlAddrMacOs(symAddr, &info) == 0 || info.DliFname == nint.Zero)
            {
                throw new InvalidOperationException("macOS dladdr failed to resolve loaded ravia_native path.");
            }

            rawPath = Marshal.PtrToStringUTF8(info.DliFname)
                ?? throw new InvalidOperationException("macOS dladdr returned null filename.");
        }
        else if (OperatingSystem.IsLinux())
        {
            DlInfo info = default;
            if (DlAddrLinux(symAddr, &info) == 0 || info.DliFname == nint.Zero)
            {
                throw new InvalidOperationException("Linux dladdr failed to resolve loaded ravia_native path.");
            }

            rawPath = Marshal.PtrToStringUTF8(info.DliFname)
                ?? throw new InvalidOperationException("Linux dladdr returned null filename.");
        }
        else if (OperatingSystem.IsWindows())
        {
            const uint GetModuleHandleExFlagFromAddress = 0x00000004;
            const uint GetModuleHandleExFlagUnchangedRefcount = 0x00000002;
            nint module = nint.Zero;
            if (GetModuleHandleExW(GetModuleHandleExFlagFromAddress | GetModuleHandleExFlagUnchangedRefcount, symAddr, &module) == 0 || module == nint.Zero)
            {
                throw new InvalidOperationException("Windows GetModuleHandleExW failed to resolve loaded ravia_native handle.");
            }

            char* buf = stackalloc char[4096];
            uint len = GetModuleFileNameW(module, buf, 4096);
            if (len == 0)
            {
                throw new InvalidOperationException("Windows GetModuleFileNameW failed to resolve loaded ravia_native path.");
            }

            rawPath = new string(buf, 0, (int)len);
        }
        else
        {
            throw new PlatformNotSupportedException("Unsupported OS for native library path introspection.");
        }

        return CanonicalizePath(rawPath);
    }

    internal static string CanonicalizePath(string path)
    {
        string full = Path.GetFullPath(path);
        FileSystemInfo? resolved = File.ResolveLinkTarget(full, returnFinalTarget: true);
        if (resolved is not null)
        {
            full = Path.GetFullPath(resolved.FullName);
        }

        // Resolve parent symlink segments (e.g., /var -> /private/var on macOS).
        if (OperatingSystem.IsMacOS() && full.StartsWith("/var/", StringComparison.Ordinal))
        {
            string priv = "/private" + full;
            if (File.Exists(priv))
            {
                return priv;
            }
        }

        if (OperatingSystem.IsMacOS() && full.StartsWith("/tmp/", StringComparison.Ordinal))
        {
            string priv = "/private" + full;
            if (File.Exists(priv))
            {
                return priv;
            }
        }

        return full;
    }

    internal static string ComputeSha256Hex(string filePath)
    {
        byte[] bytes = File.ReadAllBytes(filePath);
        byte[] hash = SHA256.HashData(bytes);
        return Convert.ToHexStringLower(hash);
    }

    internal static bool HasExport(string symbolName)
    {
        nint handle = GetLoadedLibraryHandle();
        return NativeLibrary.TryGetExport(handle, symbolName, out _);
    }

    private static nint ResolveProbeLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, LibraryName, StringComparison.Ordinal))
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
