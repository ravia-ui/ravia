using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.InteropServices;
using Ravia.Cli.Commands;
using Ravia.Diagnostics;
using Ravia.Gpu;

namespace Ravia.Cli;

internal static class Program
{
    [ExcludeFromCodeCoverage]
    private static async Task<int> Main(string[] args)
    {
        RaviaCliApp.EnsureNativeResolverInstalled();
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        return await RaviaCliApp.RunAsync(
            args,
            Console.Out,
            Console.Error,
            Console.OpenStandardInput(),
            Console.OpenStandardOutput(),
            MobileDiagnosticsHelper.DefaultRunner,
            cts.Token).ConfigureAwait(false);
    }
}

/// <summary>
/// Testable entrypoint router for the unified <c>ravia</c> CLI tool (<c>doctor</c>, <c>setup</c>, <c>run</c>, <c>package</c>,
/// <c>preview</c>, <c>assets</c>, <c>schema</c>, <c>mcp</c>, and <c>devices</c>).
/// </summary>
internal static class RaviaCliApp
{
    private static readonly Lock NativeLock = new();
    private static readonly List<string> NativeHintDirs = new();
    private static bool _nativeResolverInstalled;

    /// <summary>Installs a one-time <see cref="NativeLibrary.SetDllImportResolver"/> fallback on <c>Ravia.Gpu</c>.</summary>
    public static void EnsureNativeResolverInstalled()
    {
        lock (NativeLock)
        {
            if (_nativeResolverInstalled)
            {
                return;
            }

            _nativeResolverInstalled = true;
            try
            {
                NativeLibrary.SetDllImportResolver(typeof(RaviaGpuContext).Assembly, ResolveRaviaNative);
            }
            catch (InvalidOperationException)
            {
                // Resolver already registered by host or test runner.
            }
        }
    }

    /// <summary>Adds an additional directory (such as a preview target's <c>bin/</c> folder) to search for <c>ravia_native</c>.</summary>
    public static void RegisterNativeResolverHintDirectory(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        string full = Path.GetFullPath(directory);
        lock (NativeLock)
        {
            if (!NativeHintDirs.Contains(full, StringComparer.OrdinalIgnoreCase))
            {
                NativeHintDirs.Add(full);
            }
        }
    }

    /// <summary>Executes the CLI command line with injectable writers, streams, and subprocess runner.</summary>
    public static Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        Stream? mcpInput = null,
        Stream? mcpOutput = null,
        IProcessCommandRunner? runner = null,
        CancellationToken ct = default) =>
        RunAsync(args, stdout, stderr, mcpInput, mcpOutput, runner, doctorEnvironment: null, rasterizerFactory: null, ct);

    /// <summary>Executes the CLI command line with full test dependency injection.</summary>
    internal static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        Stream? mcpInput,
        Stream? mcpOutput,
        IProcessCommandRunner? runner,
        IDoctorEnvironment? doctorEnvironment,
        Func<ISvgAssetRasterizer>? rasterizerFactory,
        CancellationToken ct = default,
        RunCommandDependencies? runDependencies = null)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        EnsureNativeResolverInstalled();

        if (args.Count == 0 || args[0] is "-h" or "--help" or "help")
        {
            WriteRootHelp(stdout);
            return 0;
        }

        if (args[0] is "-v" or "--version" or "version")
        {
            string version = typeof(RaviaCliApp).Assembly.GetName().Version?.ToString() ?? "0.0.1";
            await stdout.WriteLineAsync("ravia " + version).ConfigureAwait(false);
            return 0;
        }

        string command = args[0].ToLowerInvariant();
        string[] rest = args.Count > 1 ? args.Skip(1).ToArray() : Array.Empty<string>();
        IProcessCommandRunner effectiveRunner = runner ?? MobileDiagnosticsHelper.DefaultRunner;

        return command switch
        {
            "add" => await AddCommand.RunAsync(rest, stdout, stderr, runDependencies?.WorkingDirectory, ct).ConfigureAwait(false),
            "doctor" => await DoctorCommand.RunAsync(rest, stdout, stderr, effectiveRunner, doctorEnvironment, ct).ConfigureAwait(false),
            "setup" => await SetupCommand.RunAsync(rest, stdout, stderr, effectiveRunner, doctorEnvironment, runDependencies, ct).ConfigureAwait(false),
            "run" => await RunCommand.RunAsync(rest, stdout, stderr, effectiveRunner, doctorEnvironment, runDependencies, ct).ConfigureAwait(false),
            "package" => await PackageCommand.RunAsync(rest, stdout, stderr, effectiveRunner, doctorEnvironment, rasterizerFactory, ct).ConfigureAwait(false),
            "routes" => await RoutesCommand.RunAsync(rest, stdout, stderr, effectiveRunner, doctorEnvironment, runDependencies?.WorkingDirectory, ct).ConfigureAwait(false),
            "plugin" => await PluginCommand.RunAsync(rest, stdout, stderr, runDependencies?.WorkingDirectory, ct).ConfigureAwait(false),
            "preview" => await PreviewCommand.RunAsync(rest, stdout, stderr, effectiveRunner, ct).ConfigureAwait(false),
            "assets" => await AssetsCommand.RunAsync(rest, stdout, stderr, ct).ConfigureAwait(false),
            "schema" => await SchemaCommand.RunAsync(rest, stdout, stderr, ct).ConfigureAwait(false),
            "styles" => await StylesCommand.RunAsync(rest, stdout, stderr, runDependencies?.WorkingDirectory, ct).ConfigureAwait(false),
            "mcp" => await McpCommand.RunAsync(rest, mcpInput ?? Stream.Null, mcpOutput ?? Stream.Null, stdout, stderr, ct).ConfigureAwait(false),
            "devices" => await DevicesCommand.RunAsync(rest, stdout, stderr, effectiveRunner, ct).ConfigureAwait(false),
            "analyze-size" => await AnalyzeSizeCommand.RunAsync(rest, stdout, stderr, effectiveRunner, ct).ConfigureAwait(false),
            _ => await WriteUnknownCommandAsync(command, stderr).ConfigureAwait(false),
        };
    }

    private static nint ResolveRaviaNative(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, "ravia_native", StringComparison.OrdinalIgnoreCase))
        {
            return nint.Zero;
        }

        if (NativeLibrary.TryLoad(libraryName, assembly, searchPath, out nint defaultHandle))
        {
            return defaultHandle;
        }

        string fileName = OperatingSystem.IsMacOS()
            ? "libravia_native.dylib"
            : OperatingSystem.IsWindows()
                ? "ravia_native.dll"
                : "libravia_native.so";

        string? explicitEnv = Environment.GetEnvironmentVariable("RAVIA_NATIVE_LIB");
        if (!string.IsNullOrWhiteSpace(explicitEnv) && File.Exists(explicitEnv) && NativeLibrary.TryLoad(explicitEnv, out nint envHandle))
        {
            return envHandle;
        }

        var candidates = new List<string> { AppContext.BaseDirectory };
        lock (NativeLock)
        {
            candidates.AddRange(NativeHintDirs);
        }

        string? repoRoot = Environment.GetEnvironmentVariable("RAVIA_REPO_ROOT");
        if (!string.IsNullOrWhiteSpace(repoRoot))
        {
            candidates.Add(Path.Combine(repoRoot, "native", "target", "debug"));
            candidates.Add(Path.Combine(repoRoot, "native", "target", "release"));
        }

        string? rid = GetCurrentNativeRid();
        for (int i = 0; i < candidates.Count; i++)
        {
            string dir = candidates[i];
            if (string.IsNullOrWhiteSpace(dir))
            {
                continue;
            }

            string direct = Path.Combine(dir, fileName);
            if (File.Exists(direct) && NativeLibrary.TryLoad(direct, out nint handle))
            {
                return handle;
            }

            if (rid is not null)
            {
                string ridProbe = Path.Combine(dir, "runtimes", rid, "native", fileName);
                if (File.Exists(ridProbe) && NativeLibrary.TryLoad(ridProbe, out nint ridHandle))
                {
                    return ridHandle;
                }
            }
        }

        return nint.Zero;
    }

    internal static string? FindNativeLibraryPath(
        IReadOnlyList<string> candidateDirs,
        string fileName,
        string? rid)
    {
        for (int i = 0; i < candidateDirs.Count; i++)
        {
            string dir = candidateDirs[i];
            if (string.IsNullOrWhiteSpace(dir))
            {
                continue;
            }

            string direct = Path.Combine(dir, fileName);
            if (File.Exists(direct))
            {
                return direct;
            }

            if (!string.IsNullOrWhiteSpace(rid))
            {
                string ridProbe = Path.Combine(dir, "runtimes", rid, "native", fileName);
                if (File.Exists(ridProbe))
                {
                    return ridProbe;
                }
            }
        }

        return null;
    }

    internal static string? GetCurrentNativeRid()
    {
        Architecture arch = RuntimeInformation.ProcessArchitecture;
        if (OperatingSystem.IsMacOS())
        {
            return arch == Architecture.Arm64 ? "osx-arm64" : arch == Architecture.X64 ? "osx-x64" : null;
        }

        if (OperatingSystem.IsLinux())
        {
            return arch == Architecture.Arm64 ? "linux-arm64" : arch == Architecture.X64 ? "linux-x64" : null;
        }

        if (OperatingSystem.IsWindows())
        {
            return arch == Architecture.Arm64 ? "win-arm64" : arch == Architecture.X64 ? "win-x64" : null;
        }

        return null;
    }

    private static async Task<int> WriteUnknownCommandAsync(string command, TextWriter stderr)
    {
        await stderr.WriteLineAsync($"Unknown command '{command}'. Run 'ravia --help' for usage.").ConfigureAwait(false);
        return 2;
    }

    private static void WriteRootHelp(TextWriter stdout)
    {
        stdout.WriteLine("Ravia UI CLI (ravia)");
        stdout.WriteLine();
        stdout.WriteLine("Usage: ravia <command> [options]");
        stdout.WriteLine();
        stdout.WriteLine("Commands:");
        stdout.WriteLine("  add           Add optional Ravia.* packages, platform adapters, <RaviaPermission> items, and App.cs wiring");
        stdout.WriteLine("  doctor        Validate .NET 11, Xcode/iOS/macOS, Android SDK/NDK/JDK/Vulkan AVD, and Rust/UniFFI prerequisites");
        stdout.WriteLine("  setup         Install what is missing to build for Android, iPhone, desktop or web, after asking");
        stdout.WriteLine("  run           Build, deploy, tunnel diagnostics, stream logs, LAN QR pair, and Hot Reload across targets");
        stdout.WriteLine("  package       Bundle apps into platform packages (ravia package macos|ios|android|web)");
        stdout.WriteLine("  routes        Inspect @page routes and export Apple AASA & Android assetlinks.json well-known manifests");
        stdout.WriteLine("  plugin        Generate or verify Swift 6, Kotlin, and ProGuard stubs from [RaviaNativeModule] (ravia plugin codegen)");
        stdout.WriteLine("  preview       Render [RaviaPreview] components across viewports & themes (PNG, redline, Layout JSON, Lint JSON)");
        stdout.WriteLine("  assets        Generate or verify iOS, Android, and macOS app icons & launch splash screens from a single SVG");
        stdout.WriteLine("  schema        Dump machine-readable Tailwind tokens, primitives, built-in controls, and project components");
        stdout.WriteLine("  styles        Scaffold M16 global styling (ravia.theme.css, Styles/*.ravia.css, and App.cs wiring)");
        stdout.WriteLine("  mcp           Start the BOM-free stdio MCP server bridged to a live Ravia.Diagnostics endpoint");
        stdout.WriteLine("  devices       List desktop/iOS/Android targets and manage adb/simctl port forwarding, permissions & OS dialogs");
        stdout.WriteLine("  analyze-size  Inspect NativeAOT Mach-O or WebAssembly (--web) bundle footprints, compression & budget gates");
    }
}
