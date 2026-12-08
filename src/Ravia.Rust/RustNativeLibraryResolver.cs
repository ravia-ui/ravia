using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Ravia.Rust;

/// <summary>
/// Thread-safe, multi-crate <see cref="NativeLibrary.SetDllImportResolver"/> dispatcher supporting
/// macOS, iOS, Android, Linux, and Windows under both JIT and NativeAOT without duplicate-resolver collisions.
/// </summary>
public static class RustNativeLibraryResolver
{
    private static readonly ConcurrentDictionary<Assembly, AssemblyRegistration> s_registrations = new();

    /// <summary>
    /// Gets the current runtime <see cref="RustTargetPlatform"/> using <see cref="OperatingSystem"/> checks
    /// so iOS and macOS are always distinguished accurately.
    /// </summary>
    public static RustTargetPlatform CurrentPlatform
    {
        get
        {
            if (OperatingSystem.IsIOS())
            {
                return RustTargetPlatform.Ios;
            }

            if (OperatingSystem.IsMacOS())
            {
                return RustTargetPlatform.MacOs;
            }

            if (OperatingSystem.IsAndroid())
            {
                return RustTargetPlatform.Android;
            }

            if (OperatingSystem.IsWindows())
            {
                return RustTargetPlatform.Windows;
            }

            return RustTargetPlatform.Linux;
        }
    }

    /// <summary>
    /// Registers or updates native library probe metadata for <paramref name="libraryName"/> on
    /// <paramref name="assembly"/>. Safe to call multiple times for multiple Rust crates or dual-lane
    /// bindings within the same assembly.
    /// </summary>
    /// <param name="assembly">The managed assembly containing the P/Invoke declarations.</param>
    /// <param name="libraryName">Logical native library name (without <c>lib</c> prefix or extension).</param>
    /// <param name="frameworkName">Optional Apple <c>.framework</c> name used on iOS/macOS.</param>
    public static void Register(Assembly assembly, string libraryName, string? frameworkName = null)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentException.ThrowIfNullOrWhiteSpace(libraryName);

        string? normalizedFramework = string.IsNullOrWhiteSpace(frameworkName) ? null : frameworkName.Trim();
        AssemblyRegistration registration = GetOrCreateRegistration(assembly);
        registration.Upsert(libraryName.Trim(), normalizedFramework);
    }

    /// <summary>
    /// Registers an additional <see cref="DllImportResolver"/> fallback on <paramref name="assembly"/>
    /// for non-Rust native libraries (for example, a Swift or C++ plugin residing in the same assembly as a
    /// <c>&lt;RaviaRustCrate&gt;</c>). Fallback resolvers are invoked in registration order when a library name
    /// is not handled by a registered Rust crate.
    /// </summary>
    /// <param name="assembly">The managed assembly containing the P/Invoke declarations.</param>
    /// <param name="resolver">The fallback resolver delegate.</param>
    public static void RegisterFallbackResolver(Assembly assembly, DllImportResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(resolver);

        AssemblyRegistration registration = GetOrCreateRegistration(assembly);
        registration.AddFallback(resolver);
    }

    /// <summary>
    /// Returns the deterministic ordered probe paths for <paramref name="libraryName"/> on
    /// <paramref name="platform"/>.
    /// </summary>
    public static string[] GetProbeCandidates(
        string libraryName,
        string? frameworkName,
        string baseDirectory,
        RustTargetPlatform platform)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(libraryName);
        string baseDir = string.IsNullOrEmpty(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        string lib = libraryName.Trim();
        string? fw = string.IsNullOrWhiteSpace(frameworkName) ? null : frameworkName.Trim();

        return platform switch
        {
            RustTargetPlatform.MacOs => fw is not null
                ? [
                    $"@rpath/{fw}.framework/{fw}",
                    Path.Combine(baseDir, $"{fw}.framework", fw),
                    Path.Combine(baseDir, $"lib{lib}.dylib"),
                    $"@rpath/lib{lib}.dylib",
                    $"lib{lib}.dylib",
                ]
                : [
                    Path.Combine(baseDir, $"lib{lib}.dylib"),
                    $"@rpath/lib{lib}.dylib",
                    $"lib{lib}.dylib",
                ],
            RustTargetPlatform.Ios => BuildIosCandidates(lib, fw ?? lib, baseDir),
            RustTargetPlatform.Android =>
            [
                $"lib{lib}.so",
                Path.Combine(baseDir, $"lib{lib}.so"),
            ],
            RustTargetPlatform.Windows =>
            [
                Path.Combine(baseDir, $"{lib}.dll"),
                $"{lib}.dll",
            ],
            _ =>
            [
                Path.Combine(baseDir, $"lib{lib}.so"),
                $"lib{lib}.so",
            ],
        };
    }

    internal static bool TryGetRegistration(
        Assembly assembly,
        string libraryName,
        [NotNullWhen(true)] out string? frameworkName)
    {
        if (s_registrations.TryGetValue(assembly, out AssemblyRegistration? reg) &&
            reg.TryFind(libraryName, out LibraryEntry entry))
        {
            frameworkName = entry.FrameworkName ?? string.Empty;
            return true;
        }

        frameworkName = null;
        return false;
    }

    internal static int GetRegisteredCount(Assembly assembly) =>
        s_registrations.TryGetValue(assembly, out AssemblyRegistration? reg) ? reg.Count : 0;

    private static string[] BuildIosCandidates(string lib, string fw, string baseDir) =>
    [
        $"@rpath/{fw}.framework/{fw}",
        Path.Combine(baseDir, "Frameworks", $"{fw}.framework", fw),
        Path.Combine(baseDir, $"{fw}.framework", fw),
        $"lib{lib}.dylib",
    ];

    private static AssemblyRegistration GetOrCreateRegistration(Assembly assembly)
    {
        AssemblyRegistration registration = s_registrations.GetOrAdd(assembly, static _ => new AssemblyRegistration());
        registration.EnsureInstalled(assembly);
        return registration;
    }

    private readonly record struct LibraryEntry(string LibraryName, string? FrameworkName);

    private sealed class AssemblyRegistration
    {
        private readonly Lock _gate = new();
        private LibraryEntry[] _entries = [];
        private DllImportResolver[] _fallbacks = [];
        private int _installed;

        public int Count => Volatile.Read(ref _entries).Length;

        public void EnsureInstalled(Assembly assembly)
        {
            if (Volatile.Read(ref _installed) != 0)
            {
                return;
            }

            lock (_gate)
            {
                if (_installed != 0)
                {
                    return;
                }

                NativeLibrary.SetDllImportResolver(assembly, Resolve);
                Volatile.Write(ref _installed, 1);
            }
        }

        public void AddFallback(DllImportResolver resolver)
        {
            lock (_gate)
            {
                DllImportResolver[] current = _fallbacks;
                for (int i = 0; i < current.Length; i++)
                {
                    if (current[i] == resolver)
                    {
                        return;
                    }
                }

                var next = new DllImportResolver[current.Length + 1];
                Array.Copy(current, next, current.Length);
                next[current.Length] = resolver;
                Volatile.Write(ref _fallbacks, next);
            }
        }

        public void Upsert(string libraryName, string? frameworkName)
        {
            lock (_gate)
            {
                LibraryEntry[] current = _entries;
                for (int i = 0; i < current.Length; i++)
                {
                    if (string.Equals(current[i].LibraryName, libraryName, StringComparison.Ordinal))
                    {
                        string? effectiveFramework = frameworkName ?? current[i].FrameworkName;
                        if (string.Equals(current[i].FrameworkName, effectiveFramework, StringComparison.Ordinal))
                        {
                            return;
                        }

                        var updated = (LibraryEntry[])current.Clone();
                        updated[i] = new LibraryEntry(libraryName, effectiveFramework);
                        Volatile.Write(ref _entries, updated);
                        return;
                    }
                }

                var next = new LibraryEntry[current.Length + 1];
                Array.Copy(current, next, current.Length);
                next[current.Length] = new LibraryEntry(libraryName, frameworkName);
                Volatile.Write(ref _entries, next);
            }
        }

        public bool TryFind(string libraryName, out LibraryEntry entry)
        {
            LibraryEntry[] snapshot = Volatile.Read(ref _entries);
            for (int i = 0; i < snapshot.Length; i++)
            {
                if (string.Equals(snapshot[i].LibraryName, libraryName, StringComparison.Ordinal))
                {
                    entry = snapshot[i];
                    return true;
                }
            }

            entry = default;
            return false;
        }

        [ExcludeFromCodeCoverage]
        public nint Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
        {
            if (TryFind(libraryName, out LibraryEntry entry))
            {
                string[] candidates = GetProbeCandidates(
                    entry.LibraryName,
                    entry.FrameworkName,
                    AppContext.BaseDirectory,
                    CurrentPlatform);

                for (int i = 0; i < candidates.Length; i++)
                {
                    if (NativeLibrary.TryLoad(candidates[i], assembly, searchPath, out nint handle))
                    {
                        return handle;
                    }
                }
            }

            DllImportResolver[] fallbacks = Volatile.Read(ref _fallbacks);
            for (int i = 0; i < fallbacks.Length; i++)
            {
                nint fallbackHandle = fallbacks[i](libraryName, assembly, searchPath);
                if (fallbackHandle != 0)
                {
                    return fallbackHandle;
                }
            }

            return 0;
        }
    }
}
