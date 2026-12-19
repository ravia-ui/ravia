using System.Reflection;
using System.Runtime.CompilerServices;
using Ravia.Diagnostics;
using Ravia.Testing;

namespace Ravia.Cli.Commands;

/// <summary>
/// Implements <c>ravia preview</c>: builds the target project with <c>-p:EnableRaviaPreview=true</c>,
/// discovers <c>[assembly: RaviaPreviewProviderAttribute]</c> across target &amp; referenced local project assemblies
/// in a collectible <see cref="PreviewAssemblyLoadContext"/>, and renders PNG, redline PNG, Layout JSON,
/// Lint JSON, and <c>index.json</c>.
/// </summary>
internal static class PreviewCommand
{
    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        string? projectOrAssembly = null;
        string? filter = null;
        string? viewportsArg = null;
        string? themesArg = null;
        string? themeTypeArg = null;
        string outputDir = Path.Combine(Environment.CurrentDirectory, "artifacts", "previews");
        string configuration = "Debug";
        bool emitRedlines = true;
        bool runLint = true;
        bool failOnLint = false;
        bool noBuild = false;
        bool useDeterministicTestFont = true;
        RaviaRendererMode rendererMode = RaviaRendererMode.Auto;
        bool forceSystemSoftwareAdapter = false;

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "-h":
                case "--help":
                    WriteHelp(stdout);
                    return 0;
                case "-p":
                case "--project":
                    if (!TryReadOptionValue(args, ref i, arg, stderr, out projectOrAssembly)) return 2;
                    break;
                case "--assembly":
                    if (!TryReadOptionValue(args, ref i, arg, stderr, out projectOrAssembly)) return 2;
                    noBuild = true;
                    break;
                case "-f":
                case "--filter":
                    if (!TryReadOptionValue(args, ref i, arg, stderr, out filter)) return 2;
                    break;
                case "--viewports":
                    if (!TryReadOptionValue(args, ref i, arg, stderr, out viewportsArg)) return 2;
                    break;
                case "--themes":
                    if (!TryReadOptionValue(args, ref i, arg, stderr, out themesArg)) return 2;
                    break;
                case "--theme-type":
                    if (!TryReadOptionValue(args, ref i, arg, stderr, out themeTypeArg)) return 2;
                    break;
                case "-o":
                case "--out":
                    if (!TryReadOptionValue(args, ref i, arg, stderr, out string? outVal)) return 2;
                    outputDir = outVal!;
                    break;
                case "-c":
                case "--configuration":
                    if (!TryReadOptionValue(args, ref i, arg, stderr, out string? cfgVal)) return 2;
                    configuration = cfgVal!;
                    break;
                case "--no-redline":
                    emitRedlines = false;
                    break;
                case "--no-lint":
                    runLint = false;
                    break;
                case "--fail-on-lint":
                    failOnLint = true;
                    break;
                case "--no-build":
                    noBuild = true;
                    break;
                case "--system-font":
                    useDeterministicTestFont = false;
                    break;
                case "--renderer":
                    if (!TryReadOptionValue(args, ref i, arg, stderr, out string? rawRendererVal)) return 2;
                    if (!TryParseRendererOption(rawRendererVal!, stderr, out rendererMode, out forceSystemSoftwareAdapter)) return 2;
                    break;
                default:
                    if (arg.StartsWith("--renderer=", StringComparison.Ordinal))
                    {
                        string inlineRendererVal = arg["--renderer=".Length..];
                        if (!TryParseRendererOption(inlineRendererVal, stderr, out rendererMode, out forceSystemSoftwareAdapter)) return 2;
                        break;
                    }

                    if (arg.StartsWith("-", StringComparison.Ordinal))
                    {
                        await stderr.WriteLineAsync($"Unknown option '{arg}' for 'ravia preview'.").ConfigureAwait(false);
                        return 2;
                    }

                    projectOrAssembly ??= arg;
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(configuration) || !IsSafeConfigurationName(configuration))
        {
            await stderr.WriteLineAsync($"Invalid --configuration value '{configuration}'.").ConfigureAwait(false);
            return 2;
        }

        List<PreviewViewportSpec>? viewportsOverride = null;
        if (!string.IsNullOrWhiteSpace(viewportsArg))
        {
            viewportsOverride = new List<PreviewViewportSpec>();
            foreach (string part in viewportsArg.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!PreviewViewportSpec.TryParse(part, out PreviewViewportSpec vp, out string? err))
                {
                    await stderr.WriteLineAsync(err).ConfigureAwait(false);
                    return 2;
                }

                viewportsOverride.Add(vp);
            }
        }

        List<RaviaThemeMode>? themesOverride = null;
        if (!string.IsNullOrWhiteSpace(themesArg))
        {
            themesOverride = new List<RaviaThemeMode>();
            foreach (string part in themesArg.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!PreviewViewportSpec.TryParseTheme(part, out RaviaThemeMode mode, out string? err))
                {
                    await stderr.WriteLineAsync(err).ConfigureAwait(false);
                    return 2;
                }

                if (!themesOverride.Contains(mode))
                {
                    themesOverride.Add(mode);
                }
            }
        }

        string? resolvedProject = ResolveProjectOrAssemblyPath(projectOrAssembly, stderr);
        if (resolvedProject is null)
        {
            return 2;
        }

        string? targetAssemblyPath;
        if (resolvedProject.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            targetAssemblyPath = Path.GetFullPath(resolvedProject);
        }
        else
        {
            targetAssemblyPath = await BuildAndResolveTargetAssemblyAsync(resolvedProject, configuration, noBuild, stderr, runner, ct).ConfigureAwait(false);
            if (targetAssemblyPath is null)
            {
                return 1;
            }
        }

        if (!File.Exists(targetAssemblyPath))
        {
            await stderr.WriteLineAsync($"Preview target assembly not found: '{targetAssemblyPath}'.").ConfigureAwait(false);
            return 1;
        }

        RaviaCliApp.RegisterNativeResolverHintDirectory(Path.GetDirectoryName(targetAssemblyPath));

        var runOptions = new PreviewRunOptions
        {
            OutputDirectory = Path.GetFullPath(outputDir),
            Filter = filter,
            ViewportsOverride = viewportsOverride,
            ThemesOverride = themesOverride,
            EmitRedlines = emitRedlines,
            RunVisualLinter = runLint,
            UseDeterministicTestFont = useDeterministicTestFont,
            RendererMode = rendererMode,
            ForceSystemSoftwareAdapter = forceSystemSoftwareAdapter,
        };

        PreviewRunManifest? manifest;
        int discoveredCount;
        string? resolvedThemeType;
        string? themeError;
        WeakReference alcRef;
        try
        {
            (manifest, discoveredCount, resolvedThemeType, themeError, alcRef) =
                await ExecuteInCollectibleAlcAsync(targetAssemblyPath, runOptions, themeTypeArg, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await stderr.WriteLineAsync($"Failed to load preview assembly '{targetAssemblyPath}': {ex.GetType().Name}: {ex.Message}").ConfigureAwait(false);
            return 1;
        }

        // Give collectible ALC an opportunity to unload cleanly.
        for (int g = 0; g < 2 && alcRef.IsAlive; g++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        if (!string.IsNullOrEmpty(themeError))
        {
            await stderr.WriteLineAsync(themeError).ConfigureAwait(false);
            return 2;
        }

        if (discoveredCount == 0 || manifest is null)
        {
            await stdout.WriteLineAsync($"No [RaviaPreview] entries found in '{Path.GetFileName(targetAssemblyPath)}' (build with Debug or -p:EnableRaviaPreview=true).").ConfigureAwait(false);
            return 0;
        }

        string themeLabel = string.IsNullOrEmpty(resolvedThemeType) ? "Ravia default" : resolvedThemeType;
        await stdout.WriteLineAsync(
            $"Rendered {manifest.TotalArtifacts} preview artifact(s) to '{runOptions.OutputDirectory}' " +
            $"(theme: {themeLabel}, lint violations: {manifest.TotalLintViolations}, errors: {manifest.TotalErrors}).").ConfigureAwait(false);

        if (manifest.TotalErrors > 0)
        {
            foreach (PreviewErrorEntry err in manifest.Errors)
            {
                await stderr.WriteLineAsync($"  ERROR [{err.Name}]: {err.ErrorType}: {err.Message}").ConfigureAwait(false);
            }

            return 1;
        }

        if (failOnLint && manifest.TotalLintViolations > 0)
        {
            await stderr.WriteLineAsync($"Failing because --fail-on-lint is set and {manifest.TotalLintViolations} visual lint violation(s) were detected.").ConfigureAwait(false);
            return 1;
        }

        return 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static async Task<(PreviewRunManifest? Manifest, int DiscoveredCount, WeakReference AlcRef)> ExecuteInCollectibleAlcAsync(
        string targetAssemblyPath,
        PreviewRunOptions options,
        CancellationToken ct)
    {
        (PreviewRunManifest? manifest, int count, _, _, WeakReference alcRef) =
            await ExecuteInCollectibleAlcAsync(targetAssemblyPath, options, themeTypeOverride: null, ct).ConfigureAwait(false);
        return (manifest, count, alcRef);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static async Task<(PreviewRunManifest? Manifest, int DiscoveredCount, string? ResolvedThemeType, string? ThemeError, WeakReference AlcRef)> ExecuteInCollectibleAlcAsync(
        string targetAssemblyPath,
        PreviewRunOptions options,
        string? themeTypeOverride,
        CancellationToken ct)
    {
        var alc = new PreviewAssemblyLoadContext(targetAssemblyPath);
        var weakRef = new WeakReference(alc, trackResurrection: true);
        try
        {
            Assembly asm = alc.LoadFromAssemblyPath(targetAssemblyPath);
            var visitedAssemblies = new List<Assembly>();
            List<RaviaPreviewDescriptor> descriptors = alc.CollectProviders(asm, visitedAssemblies);

            if (!PreviewAssemblyLoadContext.TryResolveThemeTokens(
                    visitedAssemblies,
                    themeTypeOverride,
                    out ThemePalette? lightPalette,
                    out ThemePalette? darkPalette,
                    out string? resolvedThemeType,
                    out string? themeError))
            {
                return (null, descriptors.Count, null, themeError, weakRef);
            }

            if (descriptors.Count == 0)
            {
                return (null, 0, resolvedThemeType, null, weakRef);
            }

            PreviewRunOptions effectiveOptions = (lightPalette.HasValue || darkPalette.HasValue) &&
                !options.LightPalette.HasValue &&
                !options.DarkPalette.HasValue
                ? new PreviewRunOptions
                {
                    OutputDirectory = options.OutputDirectory,
                    Filter = options.Filter,
                    ViewportsOverride = options.ViewportsOverride,
                    ThemesOverride = options.ThemesOverride,
                    EmitRedlines = options.EmitRedlines,
                    RunVisualLinter = options.RunVisualLinter,
                    LintOptions = options.LintOptions,
                    SettleOptions = options.SettleOptions,
                    LightPalette = lightPalette,
                    DarkPalette = darkPalette,
                    UseDeterministicTestFont = options.UseDeterministicTestFont,
                    RendererMode = options.RendererMode,
                    ForceSystemSoftwareAdapter = options.ForceSystemSoftwareAdapter,
                }
                : options;

            PreviewRunManifest manifest = await RaviaPreviewRunner.RenderAllAsync(descriptors, effectiveOptions, ct).ConfigureAwait(false);
            return (manifest, descriptors.Count, resolvedThemeType, null, weakRef);
        }
        finally
        {
            // Generated [ModuleInitializer]s register descriptors into RaviaPreviewRegistry in the Default ALC when
            // Activator.CreateInstance triggers module initialization; unregister every loaded assembly before unloading
            // so the collectible ALC has zero remaining strong roots.
            foreach (Assembly loaded in alc.Assemblies)
            {
                _ = RaviaPreviewRegistry.UnregisterAssembly(loaded);
            }

            alc.Unload();
        }
    }

    private static bool IsSafeConfigurationName(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 64 || value[0] == '-')
        {
            return false;
        }

        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (!(char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    private static string? ResolveProjectOrAssemblyPath(string? input, TextWriter stderr)
    {
        if (!string.IsNullOrWhiteSpace(input))
        {
            string full = Path.GetFullPath(input);
            if (File.Exists(full))
            {
                return full;
            }

            if (Directory.Exists(full))
            {
                string[] csprojs = Directory.GetFiles(full, "*.csproj", SearchOption.TopDirectoryOnly);
                if (csprojs.Length == 1)
                {
                    return csprojs[0];
                }
            }

            stderr.WriteLine($"Project or assembly path not found: '{input}'.");
            return null;
        }

        string[] cwdProjects = Directory.GetFiles(Environment.CurrentDirectory, "*.csproj", SearchOption.TopDirectoryOnly);
        if (cwdProjects.Length == 1)
        {
            return cwdProjects[0];
        }

        stderr.WriteLine("Specify --project <path.csproj> or --assembly <path.dll>.");
        return null;
    }

    private static async Task<string?> BuildAndResolveTargetAssemblyAsync(
        string projectPath,
        string configuration,
        bool noBuild,
        TextWriter stderr,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        if (!noBuild)
        {
            string[] buildArgs =
            [
                "build",
                projectPath,
                "-f", "net11.0",
                "-c", configuration,
                "-p:EnableRaviaPreview=true",
                "-p:PublishAot=false",
                "-p:CopyLocalLockFileAssemblies=true",
                "-nologo",
            ];
            ProcessCommandResult buildRes = await runner.RunAsync("dotnet", buildArgs, ct).ConfigureAwait(false);
            if (buildRes.ExitCode != 0)
            {
                await stderr.WriteLineAsync("dotnet build failed for preview target:").ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(buildRes.StandardOutput))
                {
                    await stderr.WriteLineAsync(buildRes.StandardOutput.Trim()).ConfigureAwait(false);
                }

                if (!string.IsNullOrWhiteSpace(buildRes.StandardError))
                {
                    await stderr.WriteLineAsync(buildRes.StandardError.Trim()).ConfigureAwait(false);
                }

                return null;
            }
        }

        string[] propArgs =
        [
            "msbuild",
            projectPath,
            "-nologo",
            "-p:TargetFramework=net11.0",
            "-p:Configuration=" + configuration,
            "-getProperty:TargetPath",
        ];
        ProcessCommandResult propRes = await runner.RunAsync("dotnet", propArgs, ct).ConfigureAwait(false);
        if (propRes.ExitCode != 0)
        {
            await stderr.WriteLineAsync("Failed to resolve TargetPath via dotnet msbuild: " + propRes.StandardError.Trim()).ConfigureAwait(false);
            return null;
        }

        string targetPath = propRes.StandardOutput.Trim();
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            await stderr.WriteLineAsync("dotnet msbuild returned an empty TargetPath.").ConfigureAwait(false);
            return null;
        }

        return targetPath;
    }

    private static bool TryReadOptionValue(IReadOnlyList<string> args, ref int index, string option, TextWriter stderr, out string? value)
    {
        if (index + 1 >= args.Count)
        {
            stderr.WriteLine($"Option '{option}' requires a value.");
            value = null;
            return false;
        }

        value = args[++index];
        return true;
    }

    private static void WriteHelp(TextWriter stdout)
    {
        stdout.WriteLine("Usage: ravia preview [options]");
        stdout.WriteLine("  -p, --project <path>        Target .csproj (Exe or Library) to build and preview");
        stdout.WriteLine("      --assembly <path.dll>   Pre-built assembly path (implies --no-build)");
        stdout.WriteLine("  -f, --filter <pattern>      Wildcard/substring filter on preview name/group");
        stdout.WriteLine("      --viewports <list>      Comma-separated presets (phone,tablet,desktop) or WxH[@scale][:touch|pointer]");
        stdout.WriteLine("      --themes <list>         Comma-separated themes (light,dark)");
        stdout.WriteLine("      --theme-type <type>     Explicit RaviaThemeTokens type name (default: auto-discover from project)");
        stdout.WriteLine("  -o, --out <dir>             Output directory (default: ./artifacts/previews)");
        stdout.WriteLine("  -c, --configuration <cfg>   Build configuration (default: Debug)");
        stdout.WriteLine("      --no-redline            Skip annotated .redline.png output");
        stdout.WriteLine("      --no-lint               Skip VisualLinter .lint.json output");
        stdout.WriteLine("      --fail-on-lint          Return exit code 1 when any visual lint violation occurs");
        stdout.WriteLine("      --no-build              Skip dotnet build before loading the assembly");
        stdout.WriteLine("      --system-font           Opt out of bundled deterministic RaviaGoldenSans and use OS system sans-serif");
        stdout.WriteLine("      --renderer <mode>       Renderer policy: auto, hardware, software, or system-software (default: auto)");
    }

    private static bool TryParseRendererOption(
        string rawValue,
        TextWriter stderr,
        out RaviaRendererMode rendererMode,
        out bool forceSystemSoftwareAdapter)
    {
        rendererMode = RaviaRendererMode.Auto;
        forceSystemSoftwareAdapter = false;
        string normalized = rawValue.Trim().ToLowerInvariant();
        switch (normalized)
        {
            case "auto":
                rendererMode = RaviaRendererMode.Auto;
                return true;
            case "hardware":
                rendererMode = RaviaRendererMode.HardwareOnly;
                return true;
            case "software":
                rendererMode = RaviaRendererMode.SoftwareOnly;
                return true;
            case "system-software":
                rendererMode = RaviaRendererMode.Auto;
                forceSystemSoftwareAdapter = true;
                return true;
            default:
                stderr.WriteLine($"Unsupported --renderer '{rawValue}'. Expected auto, hardware, software, or system-software.");
                return false;
        }
    }
}
