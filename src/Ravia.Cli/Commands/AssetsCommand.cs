using System.Globalization;
using System.Text.Json;

namespace Ravia.Cli.Commands;

/// <summary>
/// Implements <c>ravia assets [generate|--check]</c>: parses <c>&lt;RaviaIcon&gt;</c> and
/// <c>&lt;RaviaSplashScreen&gt;</c> metadata from single-project, <c>--split</c>, or standalone desktop
/// <c>.csproj</c>/<c>.slnx</c> layouts, rasterizes a single SVG into complete iOS, Android, and macOS
/// platform assets via <see cref="AssetsGenerator"/>, and provides a zero-GPU <c>--check</c> CI drift gate.
/// </summary>
internal static partial class AssetsCommand
{
    public static Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken ct) =>
        RunAsync(args, stdout, stderr, ct, rasterizerFactory: null);

    internal static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken ct,
        Func<ISvgAssetRasterizer>? rasterizerFactory)
    {
        ct.ThrowIfCancellationRequested();

        string? projectArg = null;
        string? iconArg = null;
        string? splashArg = null;
        string? bgArg = null;
        string? splashBgArg = null;
        string? iconPaddingArg = null;
        string? splashScaleArg = null;
        string? targetsArg = null;
        string? layoutArg = null;
        string? outDirArg = null;
        bool emitIconset = false;
        bool checkOnly = false;
        bool jsonOutput = false;
        for (int j = 0; j < args.Count; j++)
        {
            if (string.Equals(args[j], "--json", StringComparison.Ordinal))
            {
                jsonOutput = true;
            }
            else if (string.Equals(args[j], "--check", StringComparison.Ordinal) ||
                     (j == 0 && string.Equals(args[j], "check", StringComparison.OrdinalIgnoreCase)))
            {
                checkOnly = true;
            }
        }

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            if (i == 0 && string.Equals(arg, "generate", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (i == 0 && string.Equals(arg, "check", StringComparison.OrdinalIgnoreCase))
            {
                checkOnly = true;
                continue;
            }

            string? missingValueOption = null;
            switch (arg)
            {
                case "-h":
                case "--help":
                    WriteHelp(stdout);
                    return 0;
                case "-p":
                case "--project":
                    if (!TryReadValue(args, ref i, out projectArg)) missingValueOption = arg;
                    break;
                case "--icon":
                    if (!TryReadValue(args, ref i, out iconArg)) missingValueOption = arg;
                    break;
                case "--splash":
                    if (!TryReadValue(args, ref i, out splashArg)) missingValueOption = arg;
                    break;
                case "--background":
                    if (!TryReadValue(args, ref i, out bgArg)) missingValueOption = arg;
                    break;
                case "--splash-background":
                    if (!TryReadValue(args, ref i, out splashBgArg)) missingValueOption = arg;
                    break;
                case "--icon-padding":
                    if (!TryReadValue(args, ref i, out iconPaddingArg)) missingValueOption = arg;
                    break;
                case "--splash-scale":
                    if (!TryReadValue(args, ref i, out splashScaleArg)) missingValueOption = arg;
                    break;
                case "--targets":
                    if (!TryReadValue(args, ref i, out targetsArg)) missingValueOption = arg;
                    break;
                case "--layout":
                    if (!TryReadValue(args, ref i, out layoutArg)) missingValueOption = arg;
                    break;
                case "-o":
                case "--out":
                    if (!TryReadValue(args, ref i, out outDirArg)) missingValueOption = arg;
                    break;
                case "--emit-iconset":
                    emitIconset = true;
                    break;
                case "--check":
                    checkOnly = true;
                    break;
                case "--json":
                    jsonOutput = true;
                    break;
                default:
                    if (arg.StartsWith("-", StringComparison.Ordinal))
                    {
                        await WriteFailureAsync(
                            mode: checkOnly ? "check" : "generate",
                            projectOrRootPath: projectArg ?? outDirArg ?? Environment.CurrentDirectory,
                            layout: layoutArg ?? "auto",
                            targets: Array.Empty<string>(),
                            iconSvgPath: iconArg,
                            splashSvgPath: splashArg,
                            iconBgHex: "#0A0D12",
                            splashBgHex: "#0A0D12",
                            failureTarget: "cli",
                            relativePath: arg,
                            message: $"Unknown option '{arg}' for 'ravia assets'.",
                            jsonOutput: jsonOutput,
                            stdout: stdout,
                            stderr: stderr).ConfigureAwait(false);
                        return 2;
                    }

                    projectArg ??= arg;
                    break;
            }

            if (missingValueOption is not null)
            {
                await WriteFailureAsync(
                    mode: checkOnly ? "check" : "generate",
                    projectOrRootPath: projectArg ?? outDirArg ?? Environment.CurrentDirectory,
                    layout: layoutArg ?? "auto",
                    targets: Array.Empty<string>(),
                    iconSvgPath: iconArg,
                    splashSvgPath: splashArg,
                    iconBgHex: "#0A0D12",
                    splashBgHex: "#0A0D12",
                    failureTarget: "cli",
                    relativePath: missingValueOption,
                    message: $"Option '{missingValueOption}' requires a value.",
                    jsonOutput: jsonOutput,
                    stdout: stdout,
                    stderr: stderr).ConfigureAwait(false);
                return 2;
            }
        }

        if (!TryBuildPlan(
                projectArg,
                iconArg,
                splashArg,
                bgArg,
                splashBgArg,
                iconPaddingArg,
                splashScaleArg,
                targetsArg,
                layoutArg,
                outDirArg,
                emitIconset,
                out AssetsGenerationPlan? plan,
                out IReadOnlyList<string> enabledTargets,
                out string? configError))
        {
            await WriteFailureAsync(
                mode: checkOnly ? "check" : "generate",
                projectOrRootPath: projectArg ?? outDirArg ?? Environment.CurrentDirectory,
                layout: layoutArg ?? "auto",
                targets: enabledTargets,
                iconSvgPath: iconArg,
                splashSvgPath: splashArg,
                iconBgHex: "#0A0D12",
                splashBgHex: "#0A0D12",
                failureTarget: "config",
                relativePath: projectArg ?? string.Empty,
                message: configError ?? "Invalid asset generation configuration.",
                jsonOutput: jsonOutput,
                stdout: stdout,
                stderr: stderr).ConfigureAwait(false);
            return 2;
        }

        if (checkOnly)
        {
            (List<string> checkedFiles, List<AssetCheckFailure> failures) = AssetsGenerator.VerifyAssets(plan!);
            bool ok = failures.Count == 0;
            var report = new AssetsGenerateReport(
                Mode: "check",
                Success: ok,
                ProjectOrRootPath: plan!.DisplayRootPath,
                Layout: plan.LayoutName,
                Targets: enabledTargets,
                IconSvgPath: plan.IconSvgPath,
                SplashSvgPath: plan.SplashSvgPath,
                IconBackgroundHex: plan.IconBackgroundHex,
                SplashBackgroundHex: plan.SplashBackgroundHex,
                GeneratedFiles: Array.Empty<string>(),
                CheckedFiles: ToRelativeList(plan.DisplayRootPath, checkedFiles),
                Failures: failures);

            if (jsonOutput)
            {
                await stdout.WriteLineAsync(JsonSerializer.Serialize(report, RaviaCliJsonContext.Default.AssetsGenerateReport)).ConfigureAwait(false);
            }
            else if (ok)
            {
                await stdout.WriteLineAsync(
                    $"Verified {checkedFiles.Count} platform asset file(s) for '{plan.DisplayRootPath}' (targets: {string.Join(", ", enabledTargets)}).").ConfigureAwait(false);
            }
            else
            {
                await stderr.WriteLineAsync(
                    $"Asset check failed with {failures.Count} issue(s) across {checkedFiles.Count} checked file(s):").ConfigureAwait(false);
                for (int i = 0; i < failures.Count; i++)
                {
                    AssetCheckFailure f = failures[i];
                    await stderr.WriteLineAsync($"  [{f.Target}] {f.RelativePath}: {f.Reason}").ConfigureAwait(false);
                }
            }

            return ok ? 0 : 1;
        }

        if (!File.Exists(plan!.IconSvgPath))
        {
            await WriteFailureAsync(
                mode: "generate",
                projectOrRootPath: plan.DisplayRootPath,
                layout: plan.LayoutName,
                targets: enabledTargets,
                iconSvgPath: plan.IconSvgPath,
                splashSvgPath: plan.SplashSvgPath,
                iconBgHex: plan.IconBackgroundHex,
                splashBgHex: plan.SplashBackgroundHex,
                failureTarget: "source",
                relativePath: plan.IconSvgPath,
                message: $"Icon SVG file not found: '{plan.IconSvgPath}'.",
                jsonOutput: jsonOutput,
                stdout: stdout,
                stderr: stderr).ConfigureAwait(false);
            return 1;
        }

        if (!File.Exists(plan.SplashSvgPath))
        {
            await WriteFailureAsync(
                mode: "generate",
                projectOrRootPath: plan.DisplayRootPath,
                layout: plan.LayoutName,
                targets: enabledTargets,
                iconSvgPath: plan.IconSvgPath,
                splashSvgPath: plan.SplashSvgPath,
                iconBgHex: plan.IconBackgroundHex,
                splashBgHex: plan.SplashBackgroundHex,
                failureTarget: "source",
                relativePath: plan.SplashSvgPath,
                message: $"Splash SVG file not found: '{plan.SplashSvgPath}'.",
                jsonOutput: jsonOutput,
                stdout: stdout,
                stderr: stderr).ConfigureAwait(false);
            return 1;
        }

        List<string> generatedFiles;
        try
        {
            using ISvgAssetRasterizer rasterizer = rasterizerFactory is not null
                ? rasterizerFactory()
                : new GpuOffscreenSvgAssetRasterizer();
            generatedFiles = AssetsGenerator.GenerateAll(plan, rasterizer);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await WriteFailureAsync(
                mode: "generate",
                projectOrRootPath: plan.DisplayRootPath,
                layout: plan.LayoutName,
                targets: enabledTargets,
                iconSvgPath: plan.IconSvgPath,
                splashSvgPath: plan.SplashSvgPath,
                iconBgHex: plan.IconBackgroundHex,
                splashBgHex: plan.SplashBackgroundHex,
                failureTarget: "rasterizer",
                relativePath: plan.IconSvgPath,
                message: $"Failed to generate platform assets: {ex.GetType().Name}: {ex.Message}",
                jsonOutput: jsonOutput,
                stdout: stdout,
                stderr: stderr).ConfigureAwait(false);
            return 1;
        }

        var genReport = new AssetsGenerateReport(
            Mode: "generate",
            Success: true,
            ProjectOrRootPath: plan.DisplayRootPath,
            Layout: plan.LayoutName,
            Targets: enabledTargets,
            IconSvgPath: plan.IconSvgPath,
            SplashSvgPath: plan.SplashSvgPath,
            IconBackgroundHex: plan.IconBackgroundHex,
            SplashBackgroundHex: plan.SplashBackgroundHex,
            GeneratedFiles: ToRelativeList(plan.DisplayRootPath, generatedFiles),
            CheckedFiles: Array.Empty<string>(),
            Failures: Array.Empty<AssetCheckFailure>());

        if (jsonOutput)
        {
            await stdout.WriteLineAsync(JsonSerializer.Serialize(genReport, RaviaCliJsonContext.Default.AssetsGenerateReport)).ConfigureAwait(false);
        }
        else
        {
            await stdout.WriteLineAsync(
                $"Generated {generatedFiles.Count} platform asset file(s) for '{plan.DisplayRootPath}' (layout: {plan.LayoutName}, targets: {string.Join(", ", enabledTargets)}).").ConfigureAwait(false);
        }

        return 0;
    }

    private static bool TryBuildPlan(
        string? projectArg,
        string? iconArg,
        string? splashArg,
        string? bgArg,
        string? splashBgArg,
        string? iconPaddingArg,
        string? splashScaleArg,
        string? targetsArg,
        string? layoutArg,
        string? outDirArg,
        bool emitIconset,
        out AssetsGenerationPlan? plan,
        out IReadOnlyList<string> enabledTargets,
        out string? error)
    {
        plan = null;
        enabledTargets = Array.Empty<string>();
        error = null;

        if (!TryParseRequestedLayout(layoutArg, out string requestedLayout, out error))
        {
            return false;
        }

        if (!TryParseRequestedTargets(targetsArg, out HashSet<string>? explicitTargets, out error))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(outDirArg) && string.IsNullOrWhiteSpace(projectArg))
        {
            if (string.IsNullOrWhiteSpace(iconArg))
            {
                error = "Specify --icon <path.svg> (or --project <path.csproj> containing <RaviaIcon>).";
                return false;
            }

            string outFull = Path.GetFullPath(outDirArg);
            string resolvedLayout = requestedLayout == "auto" ? "single" : requestedLayout;
            HashSet<string> targets = explicitTargets ?? (resolvedLayout == "desktop"
                ? new HashSet<string>(["macos"], StringComparer.Ordinal)
                : new HashSet<string>(["ios", "android", "macos"], StringComparer.Ordinal));

            return FinalizePlan(
                displayRootPath: outFull,
                metadataBaseDir: Environment.CurrentDirectory,
                iconBoundaryRootDir: null,
                splashBoundaryRootDir: null,
                layoutName: resolvedLayout,
                targets: targets,
                rawIconPath: iconArg,
                rawSplashPath: splashArg,
                rawBg: bgArg,
                rawSplashBg: splashBgArg,
                rawPadding: iconPaddingArg,
                rawScale: splashScaleArg,
                iosRootDir: targets.Contains("ios") ? Path.Combine(outFull, "Platforms", "iOS") : null,
                androidRootDir: targets.Contains("android") ? Path.Combine(outFull, "Platforms", "Android") : null,
                macOsIcnsPath: targets.Contains("macos")
                    ? (resolvedLayout == "desktop"
                        ? Path.Combine(outFull, "AppIcon.icns")
                        : Path.Combine(outFull, "Platforms", "Desktop", "AppIcon.icns"))
                    : null,
                emitIconset: emitIconset,
                out plan,
                out enabledTargets,
                out error);
        }

        if (!TryResolveWorkspaceProjects(projectArg, out WorkspaceLayout? workspace, out error))
        {
            return false;
        }

        WorkspaceLayout ws = workspace!;
        CsprojAssetMetadata meta = ws.Metadata;
        if (!string.IsNullOrEmpty(meta.ParseError))
        {
            error = meta.ParseError;
            return false;
        }

        string? effectiveRawIcon = iconArg ?? meta.IconInclude;
        if (string.IsNullOrWhiteSpace(effectiveRawIcon))
        {
            error = $"No <RaviaIcon Include=\"...\" /> item found in '{ws.MetadataProjectPath}' (and --icon was not supplied).";
            return false;
        }

        string effectiveLayout = requestedLayout == "auto" ? ws.DetectedLayout : requestedLayout;
        HashSet<string> resolvedTargets = explicitTargets ?? ws.DefaultTargets;

        string? iosDir;
        string? androidDir;
        string? macIcns;

        if (!string.IsNullOrWhiteSpace(outDirArg))
        {
            string outFull = Path.GetFullPath(outDirArg);
            iosDir = resolvedTargets.Contains("ios") ? Path.Combine(outFull, "Platforms", "iOS") : null;
            androidDir = resolvedTargets.Contains("android") ? Path.Combine(outFull, "Platforms", "Android") : null;
            macIcns = resolvedTargets.Contains("macos")
                ? (effectiveLayout == "desktop"
                    ? Path.Combine(outFull, "AppIcon.icns")
                    : Path.Combine(outFull, "Platforms", "Desktop", "AppIcon.icns"))
                : null;
        }
        else if (effectiveLayout == "split")
        {
            iosDir = resolvedTargets.Contains("ios") ? ws.SplitIosDir : null;
            androidDir = resolvedTargets.Contains("android") ? ws.SplitAndroidDir : null;
            macIcns = resolvedTargets.Contains("macos") && ws.SplitDesktopDir is not null
                ? Path.Combine(ws.SplitDesktopDir, "AppIcon.icns")
                : null;

            if (resolvedTargets.Contains("ios") && iosDir is null)
            {
                error = $"Target 'ios' requested for split layout '{ws.DisplayRootPath}', but no iOS head project was found.";
                return false;
            }

            if (resolvedTargets.Contains("android") && androidDir is null)
            {
                error = $"Target 'android' requested for split layout '{ws.DisplayRootPath}', but no Android head project was found.";
                return false;
            }

            if (resolvedTargets.Contains("macos") && macIcns is null)
            {
                error = $"Target 'macos' requested for split layout '{ws.DisplayRootPath}', but no Desktop head project was found.";
                return false;
            }
        }
        else if (effectiveLayout == "desktop")
        {
            iosDir = resolvedTargets.Contains("ios") ? Path.Combine(ws.PrimaryProjectDir, "Platforms", "iOS") : null;
            androidDir = resolvedTargets.Contains("android") ? Path.Combine(ws.PrimaryProjectDir, "Platforms", "Android") : null;
            macIcns = resolvedTargets.Contains("macos") ? Path.Combine(ws.PrimaryProjectDir, "AppIcon.icns") : null;
        }
        else
        {
            iosDir = resolvedTargets.Contains("ios") ? Path.Combine(ws.PrimaryProjectDir, "Platforms", "iOS") : null;
            androidDir = resolvedTargets.Contains("android") ? Path.Combine(ws.PrimaryProjectDir, "Platforms", "Android") : null;
            macIcns = resolvedTargets.Contains("macos")
                ? Path.Combine(ws.PrimaryProjectDir, "Platforms", "Desktop", "AppIcon.icns")
                : null;
        }

        string metadataDir = Path.GetDirectoryName(ws.MetadataProjectPath) ?? ws.PrimaryProjectDir;
        bool iconFromMetadata = iconArg is null;
        bool splashFromMetadata = splashArg is null && meta.SplashInclude is not null;

        return FinalizePlan(
            displayRootPath: ws.DisplayRootPath,
            metadataBaseDir: iconFromMetadata ? metadataDir : Environment.CurrentDirectory,
            iconBoundaryRootDir: iconFromMetadata ? ws.BoundaryRootDir : null,
            splashBoundaryRootDir: splashFromMetadata ? ws.BoundaryRootDir : null,
            layoutName: effectiveLayout,
            targets: resolvedTargets,
            rawIconPath: effectiveRawIcon,
            rawSplashPath: splashArg ?? meta.SplashInclude,
            rawBg: bgArg ?? meta.IconBackground,
            rawSplashBg: splashBgArg ?? meta.SplashBackground,
            rawPadding: iconPaddingArg ?? meta.IconPadding,
            rawScale: splashScaleArg ?? meta.SplashScale,
            iosRootDir: iosDir,
            androidRootDir: androidDir,
            macOsIcnsPath: macIcns,
            emitIconset: emitIconset,
            out plan,
            out enabledTargets,
            out error,
            splashBaseDirOverride: splashArg is not null ? Environment.CurrentDirectory : metadataDir);
    }

    private static bool FinalizePlan(
        string displayRootPath,
        string metadataBaseDir,
        string? iconBoundaryRootDir,
        string? splashBoundaryRootDir,
        string layoutName,
        HashSet<string> targets,
        string rawIconPath,
        string? rawSplashPath,
        string? rawBg,
        string? rawSplashBg,
        string? rawPadding,
        string? rawScale,
        string? iosRootDir,
        string? androidRootDir,
        string? macOsIcnsPath,
        bool emitIconset,
        out AssetsGenerationPlan? plan,
        out IReadOnlyList<string> enabledTargets,
        out string? error,
        string? splashBaseDirOverride = null)
    {
        plan = null;
        enabledTargets = Array.Empty<string>();
        error = null;

        if (ContainsUnresolvedMsBuildToken(rawIconPath) ||
            ContainsUnresolvedMsBuildToken(rawSplashPath) ||
            ContainsUnresolvedMsBuildToken(rawBg) ||
            ContainsUnresolvedMsBuildToken(rawSplashBg) ||
            ContainsUnresolvedMsBuildToken(rawPadding) ||
            ContainsUnresolvedMsBuildToken(rawScale))
        {
            error = "Unresolved MSBuild '$(...)' property token detected in <RaviaIcon> or <RaviaSplashScreen>; use literal paths/values or pass explicit CLI flags.";
            return false;
        }

        string iconFull = Path.GetFullPath(
            Path.IsPathRooted(rawIconPath)
                ? rawIconPath
                : Path.Combine(metadataBaseDir, rawIconPath.Replace('\\', Path.DirectorySeparatorChar)));

        string splashFull;
        if (string.IsNullOrWhiteSpace(rawSplashPath))
        {
            splashFull = iconFull;
        }
        else
        {
            string splashBase = splashBaseDirOverride ?? metadataBaseDir;
            splashFull = Path.GetFullPath(
                Path.IsPathRooted(rawSplashPath)
                    ? rawSplashPath
                    : Path.Combine(splashBase, rawSplashPath.Replace('\\', Path.DirectorySeparatorChar)));
        }

        if (iconBoundaryRootDir is not null && !IsPathWithinBoundary(iconFull, iconBoundaryRootDir))
        {
            error = $"<RaviaIcon> path '{rawIconPath}' resolves outside project workspace boundary '{iconBoundaryRootDir}'.";
            return false;
        }

        if (splashBoundaryRootDir is not null && rawSplashPath is not null && !IsPathWithinBoundary(splashFull, splashBoundaryRootDir))
        {
            error = $"<RaviaSplashScreen> path '{rawSplashPath}' resolves outside project workspace boundary '{splashBoundaryRootDir}'.";
            return false;
        }

        if (!AssetsGenerator.TryParseOpaqueHexColor(rawBg, out byte bgR, out byte bgG, out byte bgB, out string normBg, out error))
        {
            return false;
        }

        string effectiveSplashBgRaw = string.IsNullOrWhiteSpace(rawSplashBg) ? normBg : rawSplashBg;
        if (!AssetsGenerator.TryParseOpaqueHexColor(effectiveSplashBgRaw, out byte spR, out byte spG, out byte spB, out string normSpBg, out error))
        {
            return false;
        }

        float padding = 0.08f;
        if (!string.IsNullOrWhiteSpace(rawPadding))
        {
            if (!float.TryParse(rawPadding, NumberStyles.Float, CultureInfo.InvariantCulture, out padding) ||
                !float.IsFinite(padding) ||
                padding < 0f ||
                padding > 0.40f)
            {
                error = $"Invalid icon padding '{rawPadding}' (expected finite number in [0.0, 0.40]).";
                return false;
            }
        }

        float splashScale = 0.66f;
        if (!string.IsNullOrWhiteSpace(rawScale))
        {
            if (!float.TryParse(rawScale, NumberStyles.Float, CultureInfo.InvariantCulture, out splashScale) ||
                !float.IsFinite(splashScale) ||
                splashScale < 0.20f ||
                splashScale > 1.0f)
            {
                error = $"Invalid splash scale '{rawScale}' (expected finite number in [0.20, 1.0]).";
                return false;
            }
        }

        var ordered = new List<string>(3);
        if (targets.Contains("ios")) ordered.Add("ios");
        if (targets.Contains("android")) ordered.Add("android");
        if (targets.Contains("macos")) ordered.Add("macos");
        if (ordered.Count == 0)
        {
            error = "No target platforms enabled (expected one or more of: ios, android, macos).";
            return false;
        }

        enabledTargets = ordered;
        plan = new AssetsGenerationPlan(
            DisplayRootPath: displayRootPath,
            LayoutName: layoutName,
            IconSvgPath: iconFull,
            SplashSvgPath: splashFull,
            IconBackgroundHex: normBg,
            IconBgR: bgR,
            IconBgG: bgG,
            IconBgB: bgB,
            SplashBackgroundHex: normSpBg,
            SplashBgR: spR,
            SplashBgG: spG,
            SplashBgB: spB,
            IconPaddingRatio: padding,
            SplashScaleRatio: splashScale,
            IosRootDir: iosRootDir,
            AndroidRootDir: androidRootDir,
            MacOsIcnsPath: macOsIcnsPath,
            EmitIconset: emitIconset);
        return true;
    }

    private static async Task WriteFailureAsync(
        string mode,
        string projectOrRootPath,
        string layout,
        IReadOnlyList<string> targets,
        string? iconSvgPath,
        string? splashSvgPath,
        string iconBgHex,
        string splashBgHex,
        string failureTarget,
        string relativePath,
        string message,
        bool jsonOutput,
        TextWriter stdout,
        TextWriter stderr)
    {
        if (jsonOutput)
        {
            var errReport = new AssetsGenerateReport(
                Mode: mode,
                Success: false,
                ProjectOrRootPath: projectOrRootPath,
                Layout: layout,
                Targets: targets,
                IconSvgPath: iconSvgPath,
                SplashSvgPath: splashSvgPath,
                IconBackgroundHex: iconBgHex,
                SplashBackgroundHex: splashBgHex,
                GeneratedFiles: Array.Empty<string>(),
                CheckedFiles: Array.Empty<string>(),
                Failures: [new AssetCheckFailure(failureTarget, relativePath, message)]);
            await stdout.WriteLineAsync(JsonSerializer.Serialize(errReport, RaviaCliJsonContext.Default.AssetsGenerateReport)).ConfigureAwait(false);
        }
        else
        {
            await stderr.WriteLineAsync(message).ConfigureAwait(false);
        }
    }

    private static List<string> ToRelativeList(string rootPath, List<string> paths)
    {
        string baseDir = Directory.Exists(rootPath)
            ? rootPath
            : Path.GetDirectoryName(rootPath) ?? Environment.CurrentDirectory;
        var list = new List<string>(paths.Count);
        for (int i = 0; i < paths.Count; i++)
        {
            list.Add(Path.GetRelativePath(baseDir, paths[i]).Replace('\\', '/'));
        }

        return list;
    }

    private static bool TryReadValue(IReadOnlyList<string> args, ref int index, out string? value)
    {
        if (index + 1 >= args.Count)
        {
            value = null;
            return false;
        }

        string next = args[index + 1];
        if (next.StartsWith("--", StringComparison.Ordinal) ||
            next is "-p" or "-o" or "-h")
        {
            value = null;
            return false;
        }

        index++;
        value = next;
        return true;
    }

    private static void WriteHelp(TextWriter stdout)
    {
        stdout.WriteLine("Usage: ravia assets [generate] [options]");
        stdout.WriteLine("  -p, --project <path>            Target .csproj, .slnx, or project directory");
        stdout.WriteLine("      --icon <path.svg>           Source app icon SVG (overrides <RaviaIcon Include=\"...\" />)");
        stdout.WriteLine("      --splash <path.svg>         Source splash SVG (overrides <RaviaSplashScreen />; defaults to --icon)");
        stdout.WriteLine("      --background <hex>          Opaque icon background hex color (default: #0A0D12)");
        stdout.WriteLine("      --splash-background <hex>   Opaque splash background hex color (defaults to --background)");
        stdout.WriteLine("      --icon-padding <0..0.40>    Safe-zone artwork inset ratio (default: 0.08)");
        stdout.WriteLine("      --splash-scale <0.20..1.0>  Splash artwork scale ratio (default: 0.66)");
        stdout.WriteLine("      --targets <list>            Comma-separated targets: ios,android,macos,all (default: auto from project)");
        stdout.WriteLine("      --layout <mode>             Output layout: auto, single, split, or desktop");
        stdout.WriteLine("  -o, --out <dir>                 Explicit output root directory");
        stdout.WriteLine("      --emit-iconset              Also emit AppIcon.iconset/*.png alongside AppIcon.icns");
        stdout.WriteLine("      --check                     CPU-only CI verification (zero GPU required; exits 1 on missing/corrupt assets)");
        stdout.WriteLine("      --json                      Emit machine-readable JSON report to stdout");
    }
}
