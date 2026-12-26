using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using Ravia.Diagnostics;
using Ravia.Gpu;

namespace Ravia.Cli.Commands;

/// <summary>Outcome status of an individual <c>ravia doctor</c> environment check.</summary>
[JsonConverter(typeof(DoctorCheckStatusJsonConverter))]
internal enum DoctorCheckStatus
{
    Pass,
    Warn,
    Fail,
    Skipped,
}

/// <summary>
/// Injectable host OS, filesystem, environment-variable, and <c>PATH</c> abstraction for
/// <c>ravia doctor</c> so all probes execute 100% deterministically offline in parallel xUnit tests.
/// </summary>
internal interface IDoctorEnvironment
{
    bool IsMacOS { get; }
    bool IsLinux { get; }
    bool IsWindows { get; }
    string OsDisplayName { get; }
    Architecture ProcessArchitecture { get; }
    string HomeDirectory { get; }
    string? GetEnvironmentVariable(string name);
    bool FileExists(string path);
    bool DirectoryExists(string path);
    IReadOnlyList<string> EnumerateDirectories(string path);
    string? TryReadAllText(string path);
    string? FindExecutableOnPath(string toolName);

    /// <summary>True when the folder exists and holds nothing at all.</summary>
    bool IsEmptyDirectory(string path) => DirectoryExists(path) && EnumerateDirectories(path).Count == 0;

    /// <summary>
    /// Queries native renderer capabilities compiled into <c>ravia_native</c> (injectable for deterministic unit tests).
    /// </summary>
    bool TryQueryNativeRendererCapabilities(out RaviaNativeRendererCapabilities capabilities, out string? error)
    {
        try
        {
            capabilities = RaviaSoftwareRenderer.QueryNativeCapabilities();
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or RaviaNativeException)
        {
            capabilities = default;
            error = ex.Message;
            return false;
        }
    }
}

/// <summary>Live OS implementation of <see cref="IDoctorEnvironment"/>.</summary>
[ExcludeFromCodeCoverage]
internal sealed class SystemDoctorEnvironment : IDoctorEnvironment
{
    public static SystemDoctorEnvironment Instance { get; } = new();

    public bool IsMacOS => OperatingSystem.IsMacOS();
    public bool IsLinux => OperatingSystem.IsLinux();
    public bool IsWindows => OperatingSystem.IsWindows();

    public string OsDisplayName =>
        OperatingSystem.IsMacOS() ? "macOS"
        : OperatingSystem.IsLinux() ? "Linux"
        : OperatingSystem.IsWindows() ? "Windows"
        : RuntimeInformation.OSDescription.Trim();

    public Architecture ProcessArchitecture => RuntimeInformation.ProcessArchitecture;

    public string HomeDirectory => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public string? GetEnvironmentVariable(string name) => Environment.GetEnvironmentVariable(name);

    public bool FileExists(string path) => !string.IsNullOrWhiteSpace(path) && File.Exists(path);

    public bool DirectoryExists(string path) => !string.IsNullOrWhiteSpace(path) && Directory.Exists(path);

    public IReadOnlyList<string> EnumerateDirectories(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return Array.Empty<string>();
        }

        try
        {
            string[] dirs = Directory.GetDirectories(path);
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
            return dirs;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    public bool IsEmptyDirectory(string path)
    {
        try
        {
            return Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public string? TryReadAllText(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public string? FindExecutableOnPath(string toolName)
    {
        if (string.IsNullOrWhiteSpace(toolName))
        {
            return null;
        }

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return null;
        }

        string[] extensions = OperatingSystem.IsWindows()
            ? GetWindowsPathExtensions()
            : [string.Empty];

        string[] dirs = pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < dirs.Length; i++)
        {
            string dir = dirs[i].Trim('"');
            if (string.IsNullOrWhiteSpace(dir))
            {
                continue;
            }

            for (int e = 0; e < extensions.Length; e++)
            {
                string candidate = Path.Combine(dir, toolName + extensions[e]);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static string[] GetWindowsPathExtensions()
    {
        string? raw = Environment.GetEnvironmentVariable("PATHEXT");
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [string.Empty, ".exe", ".cmd", ".bat", ".com"];
        }

        string[] parts = raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var result = new string[parts.Length + 1];
        result[0] = string.Empty;
        Array.Copy(parts, 0, result, 1, parts.Length);
        return result;
    }
}

/// <summary>Discriminated outcome kind for a bounded subprocess probe.</summary>
internal enum ProbeOutcomeKind
{
    Exited,
    NotFound,
    TimedOut,
}

/// <summary>Typed result returned by <see cref="DoctorProbeRunner.RunProbeAsync"/>.</summary>
internal readonly record struct ProbeOutcome(ProbeOutcomeKind Kind, ProcessCommandResult Result)
{
    public static ProbeOutcome Exited(ProcessCommandResult result) => new(ProbeOutcomeKind.Exited, result);
    public static ProbeOutcome NotFound => new(ProbeOutcomeKind.NotFound, default);
    public static ProbeOutcome TimedOut => new(ProbeOutcomeKind.TimedOut, default);
}

/// <summary>
/// Bounded-timeout subprocess helper for <c>ravia doctor</c> probes that cleanly distinguishes
/// missing binaries, per-probe timeouts, and outer <c>Ctrl+C</c> cancellation.
/// </summary>
internal static class DoctorProbeRunner
{
    public static async Task<ProbeOutcome> RunProbeAsync(
        IProcessCommandRunner runner,
        string fileName,
        IReadOnlyList<string> args,
        TimeSpan timeout,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        try
        {
            ProcessCommandResult result = await runner.RunAsync(fileName, args, timeoutCts.Token).ConfigureAwait(false);
            return ProbeOutcome.Exited(result);
        }
        catch (OperationCanceledException)
        {
            // Propagate outer Ctrl+C / caller cancellation rather than reporting a fake probe timeout.
            if (ct.IsCancellationRequested)
            {
                throw;
            }

            return ProbeOutcome.TimedOut;
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException)
        {
            return ProbeOutcome.NotFound;
        }
    }
}
