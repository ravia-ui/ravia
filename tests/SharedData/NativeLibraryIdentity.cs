using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ravia.Gpu;

namespace Ravia.Tests;

/// <summary>
/// Shared OS dynamic-loader introspection, canonical path normalization, and SHA-256 identity
/// helpers for Ravia native library verification across test suites.
/// </summary>
/// <remarks>
/// Normal consumer loading helpers in this class NEVER register or replace
/// <see cref="NativeLibrary.SetDllImportResolver"/>; they inspect the image bound by CoreCLR's
/// default loader.
/// </remarks>
internal static unsafe partial class NativeLibraryIdentity
{
    internal const string LibraryName = "ravia_native";
    internal const string ExpectedNativeSha256Env = "RAVIA_EXPECTED_NATIVE_SHA256";
    internal const string ExpectedNativePathEnv = "RAVIA_EXPECTED_NATIVE_PATH";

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

    internal static string PlatformDynamicLibraryFileName =>
        OperatingSystem.IsMacOS()
            ? "libravia_native.dylib"
            : OperatingSystem.IsWindows()
                ? "ravia_native.dll"
                : "libravia_native.so";

    /// <summary>
    /// Resolves the <c>ravia_native</c> handle using CoreCLR's normal assembly-relative loader
    /// (without registering any custom <see cref="DllImportResolver"/>).
    /// </summary>
    internal static nint LoadNormalHandle() =>
        NativeLibrary.Load(LibraryName, typeof(RaviaGpuContext).Assembly, searchPath: null);

    /// <summary>
    /// Resolves the canonical filesystem path of the loaded library handle via OS loader
    /// introspection (<c>dladdr</c> on macOS/Linux, <c>GetModuleHandleExW</c> +
    /// <c>GetModuleFileNameW</c> on Windows).
    /// </summary>
    internal static string ResolveCanonicalPath(nint libraryHandle, string anchorExport = "ravia_context_create")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(anchorExport);
        nint symAddr = NativeLibrary.GetExport(libraryHandle, anchorExport);
        if (symAddr == nint.Zero)
        {
            throw new InvalidOperationException($"Export '{anchorExport}' was not found in loaded {LibraryName}.");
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

    /// <summary>
    /// Resolves the canonical filesystem path of the normally loaded <c>ravia_native</c> library
    /// without installing any custom <see cref="DllImportResolver"/>.
    /// </summary>
    internal static string ResolveNormalLoadedCanonicalPath(string anchorExport = "ravia_context_create") =>
        ResolveCanonicalPath(LoadNormalHandle(), anchorExport);

    /// <summary>
    /// Normalizes <paramref name="path"/> to a canonical absolute path, following final symlinks
    /// and macOS <c>/var</c> / <c>/tmp</c> firmlinks/symlinks.
    /// </summary>
    internal static string CanonicalizePath(string path)
    {
        string full = Path.GetFullPath(path);
        FileSystemInfo? resolved = File.Exists(full)
            ? File.ResolveLinkTarget(full, returnFinalTarget: true)
            : Directory.Exists(full)
                ? Directory.ResolveLinkTarget(full, returnFinalTarget: true)
                : null;
        if (resolved is not null)
        {
            full = Path.GetFullPath(resolved.FullName);
        }

        // Resolve parent symlink segments (e.g., /var -> /private/var and /tmp -> /private/tmp on macOS).
        if (OperatingSystem.IsMacOS() && full.StartsWith("/var/", StringComparison.Ordinal))
        {
            string priv = "/private" + full;
            if (File.Exists(priv) || Directory.Exists(priv))
            {
                return priv;
            }
        }

        if (OperatingSystem.IsMacOS() && full.StartsWith("/tmp/", StringComparison.Ordinal))
        {
            string priv = "/private" + full;
            if (File.Exists(priv) || Directory.Exists(priv))
            {
                return priv;
            }
        }

        return full;
    }

    /// <summary>Computes the lowercase hexadecimal SHA-256 digest of the file at <paramref name="filePath"/>.</summary>
    internal static string ComputeSha256Hex(string filePath)
    {
        byte[] bytes = File.ReadAllBytes(filePath);
        byte[] hash = SHA256.HashData(bytes);
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="libraryHandle"/> exports <paramref name="symbolName"/>.</summary>
    internal static bool HasExport(nint libraryHandle, string symbolName) =>
        NativeLibrary.TryGetExport(libraryHandle, symbolName, out nint _);

    /// <summary>Returns <see langword="true"/> when the normally loaded <c>ravia_native</c> exports <paramref name="symbolName"/>.</summary>
    internal static bool HasNormalExport(string symbolName) =>
        HasExport(LoadNormalHandle(), symbolName);

    /// <summary>Formats a structured <c>[native-identity]</c> JSON line using NativeAOT-safe UTF-8 writing.</summary>
    internal static string FormatIdentityLine(
        string loadedPath,
        string loadedSha256,
        string sourcePath,
        string sourceSha256)
    {
        using var ms = new MemoryStream(256);
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            writer.WriteString("loaded_path", loadedPath);
            writer.WriteString("loaded_sha256", loadedSha256);
            writer.WriteString("source_path", sourcePath);
            writer.WriteString("source_sha256", sourceSha256);
            writer.WriteEndObject();
        }

        return "[native-identity] " + Encoding.UTF8.GetString(ms.ToArray());
    }
}
