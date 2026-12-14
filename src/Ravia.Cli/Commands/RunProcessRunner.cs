using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>Specification for launching a streaming subprocess with zero shell interpolation.</summary>
internal sealed record StreamingProcessStartInfo(
    string FileName,
    IReadOnlyList<string> Arguments,
    string? WorkingDirectory = null,
    IReadOnlyDictionary<string, string>? Environment = null,
    bool RedirectStandardInput = true);

/// <summary>Live handle to a running streaming subprocess (e.g., <c>dotnet watch</c>, <c>simctl launch</c>, <c>adb logcat</c>).</summary>
internal interface IStreamingProcessHandle : IAsyncDisposable
{
    int ProcessId { get; }
    bool HasExited { get; }
    Task<int> WaitForExitAsync(CancellationToken ct = default);
    void Terminate();
}

/// <summary>Injectable subprocess launcher for streaming build, run, and logcat processes.</summary>
internal interface IStreamingProcessRunner
{
    IStreamingProcessHandle Start(
        StreamingProcessStartInfo startInfo,
        Action<string>? onStdOut = null,
        Action<string>? onStdErr = null);
}

/// <summary>
/// Optional internal extension of <see cref="IProcessCommandRunner"/> allowing child-process environment overrides
/// (e.g., <c>API_PRIVATE_KEYS_DIR</c> for <c>altool</c>) without modifying the public <see cref="IProcessCommandRunner"/> contract.
/// </summary>
internal interface IEnvProcessCommandRunner
{
    Task<ProcessCommandResult> RunWithEnvironmentAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environment,
        CancellationToken ct = default);
}

/// <summary>
/// Optional internal extension allowing zero-argv secret piping over standard input
/// (e.g., <c>adb shell run-as &lt;pkg&gt; sh -c "umask 077 &amp;&amp; cat &gt; files/.ravia-diagnostics-lan"</c>).
/// </summary>
internal interface IStdinProcessCommandRunner
{
    Task<ProcessCommandResult> RunWithStdinAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string stdinContent,
        CancellationToken ct = default);
}

/// <summary>Shared zero-shell helpers for environment-scoped and stdin-piped subprocess execution.</summary>
internal static class ProcessCommandExtensions
{
    public static Task<ProcessCommandResult> RunWithEnvironmentAsync(
        IProcessCommandRunner runner,
        string fileName,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environment,
        CancellationToken ct = default)
    {
        if (runner is IEnvProcessCommandRunner envRunner)
        {
            return envRunner.RunWithEnvironmentAsync(fileName, arguments, environment, ct);
        }

        if (environment is null || environment.Count == 0 || !ReferenceEquals(runner, MobileDiagnosticsHelper.DefaultRunner))
        {
            return runner.RunAsync(fileName, arguments, ct);
        }

        return ExecuteDirectAsync(fileName, arguments, environment, stdinContent: null, ct);
    }

    public static Task<ProcessCommandResult> RunWithStdinAsync(
        IProcessCommandRunner runner,
        IStreamingProcessRunner? streamingRunner,
        string fileName,
        IReadOnlyList<string> arguments,
        string stdinContent,
        CancellationToken ct = default)
    {
        if (streamingRunner is IStdinProcessCommandRunner streamStdin)
        {
            return streamStdin.RunWithStdinAsync(fileName, arguments, stdinContent, ct);
        }

        if (runner is IStdinProcessCommandRunner cmdStdin)
        {
            return cmdStdin.RunWithStdinAsync(fileName, arguments, stdinContent, ct);
        }

        if (!ReferenceEquals(runner, MobileDiagnosticsHelper.DefaultRunner))
        {
            return runner.RunAsync(fileName, arguments, ct);
        }

        return ExecuteDirectAsync(fileName, arguments, environment: null, stdinContent, ct);
    }

    [ExcludeFromCodeCoverage]
    private static async Task<ProcessCommandResult> ExecuteDirectAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environment,
        string? stdinContent,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = stdinContent is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        for (int i = 0; i < arguments.Count; i++)
        {
            psi.ArgumentList.Add(arguments[i]);
        }

        if (environment is not null)
        {
            foreach (KeyValuePair<string, string> kv in environment)
            {
                psi.Environment[kv.Key] = kv.Value;
            }
        }

        using var proc = new Process { StartInfo = psi };
        try
        {
            if (!proc.Start())
            {
                return new ProcessCommandResult(-1, string.Empty, $"Failed to start '{fileName}'.");
            }
        }
        catch (Win32Exception ex)
        {
            return new ProcessCommandResult(-1, string.Empty, ex.Message);
        }

        if (stdinContent is not null)
        {
            await proc.StandardInput.WriteAsync(stdinContent.AsMemory(), ct).ConfigureAwait(false);
            await proc.StandardInput.FlushAsync(ct).ConfigureAwait(false);
            proc.StandardInput.Close();
        }

        Task<string> outTask = proc.StandardOutput.ReadToEndAsync(ct);
        Task<string> errTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        return new ProcessCommandResult(proc.ExitCode, await outTask.ConfigureAwait(false), await errTask.ConfigureAwait(false));
    }
}

/// <summary>Injectable loopback TCP port availability probe preventing <c>RAVIA_DIAGNOSTICS_PORT</c> collisions.</summary>
internal interface ILoopbackPortProbe
{
    bool IsPortAvailable(int port);
    int? FindAvailablePort(int startPort = RaviaDiagnosticsAgent.DefaultPort, int endPort = RaviaDiagnosticsAgent.DefaultPort + 9);
}

/// <summary>Production OS implementation of <see cref="IStreamingProcessRunner"/> using <see cref="ProcessStartInfo.ArgumentList"/>.</summary>
[ExcludeFromCodeCoverage]
internal sealed class SystemStreamingProcessRunner : IStreamingProcessRunner
{
    public static SystemStreamingProcessRunner Instance { get; } = new();

    public IStreamingProcessHandle Start(
        StreamingProcessStartInfo startInfo,
        Action<string>? onStdOut = null,
        Action<string>? onStdErr = null)
    {
        ArgumentNullException.ThrowIfNull(startInfo);
        var psi = new ProcessStartInfo(startInfo.FileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = startInfo.RedirectStandardInput,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        if (!string.IsNullOrWhiteSpace(startInfo.WorkingDirectory))
        {
            psi.WorkingDirectory = startInfo.WorkingDirectory;
        }

        for (int i = 0; i < startInfo.Arguments.Count; i++)
        {
            psi.ArgumentList.Add(startInfo.Arguments[i]);
        }

        if (startInfo.Environment is not null)
        {
            foreach (KeyValuePair<string, string> kv in startInfo.Environment)
            {
                psi.Environment[kv.Key] = kv.Value;
            }
        }

        var proc = new Process
        {
            StartInfo = psi,
            EnableRaisingEvents = true,
        };

        proc.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                onStdOut?.Invoke(e.Data);
            }
        };

        proc.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                onStdErr?.Invoke(e.Data);
            }
        };

        try
        {
            if (!proc.Start())
            {
                proc.Dispose();
                throw new InvalidOperationException($"Failed to start process '{startInfo.FileName}'.");
            }

            if (startInfo.RedirectStandardInput)
            {
                // Close child stdin immediately so dotnet watch / launched tools never steal interactive TTY keys.
                try
                {
                    proc.StandardInput.Close();
                }
                catch (IOException)
                {
                    // Child already exited.
                }
            }

            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            return new SystemStreamingProcessHandle(proc);
        }
        catch
        {
            proc.Dispose();
            throw;
        }
    }

    private sealed class SystemStreamingProcessHandle(Process process) : IStreamingProcessHandle
    {
        private int _disposed;

        public int ProcessId
        {
            get
            {
                try
                {
                    return process.Id;
                }
                catch (InvalidOperationException)
                {
                    return 0;
                }
            }
        }

        public bool HasExited
        {
            get
            {
                try
                {
                    return process.HasExited;
                }
                catch (InvalidOperationException)
                {
                    return true;
                }
            }
        }

        public async Task<int> WaitForExitAsync(CancellationToken ct = default)
        {
            try
            {
                await process.WaitForExitAsync(ct).ConfigureAwait(false);
                return process.ExitCode;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                Terminate();
                throw;
            }
        }

        public void Terminate()
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }

                _ = process.WaitForExit(1500);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                // Process already exited concurrently.
            }
        }

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return ValueTask.CompletedTask;
            }

            Terminate();
            process.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>Production loopback TCP port probe using short-lived <see cref="TcpListener"/> binds on <c>127.0.0.1</c>.</summary>
[ExcludeFromCodeCoverage]
internal sealed class SystemLoopbackPortProbe : ILoopbackPortProbe
{
    public static SystemLoopbackPortProbe Instance { get; } = new();

    public bool IsPortAvailable(int port)
    {
        if (port is < 1 or > 65535)
        {
            return false;
        }

        TcpListener? listener = null;
        try
        {
            listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
        finally
        {
            try
            {
                listener?.Stop();
            }
            catch
            {
                // Ignore cleanup failure.
            }
        }
    }

    public int? FindAvailablePort(
        int startPort = RaviaDiagnosticsAgent.DefaultPort,
        int endPort = RaviaDiagnosticsAgent.DefaultPort + 9)
    {
        for (int port = startPort; port <= endPort; port++)
        {
            if (IsPortAvailable(port))
            {
                return port;
            }
        }

        return null;
    }
}
