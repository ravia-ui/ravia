using System.Text.Json;

namespace Ravia.Testing;

/// <summary>Configuration options for <see cref="RaviaPreviewRunner.RenderAllAsync"/>.</summary>
public sealed class PreviewRunOptions
{
    /// <summary>Output directory where PNG, redline PNG, Layout JSON, Lint JSON, and <c>index.json</c> are written.</summary>
    public required string OutputDirectory { get; init; }

    /// <summary>Optional wildcard/substring filter matched against preview <c>Name</c> or <c>Group</c>.</summary>
    public string? Filter { get; init; }

    /// <summary>
    /// Optional explicit viewport override list. When empty/null, each preview uses its own
    /// <see cref="RaviaPreviewDescriptor.Viewports"/> or falls back to <see cref="PreviewViewportSpec.DefaultMatrix"/>.
    /// </summary>
    public IReadOnlyList<PreviewViewportSpec>? ViewportsOverride { get; init; }

    /// <summary>
    /// Optional explicit theme override list. When empty/null, each preview uses its own
    /// <see cref="RaviaPreviewDescriptor.Themes"/> or falls back to <see cref="PreviewViewportSpec.DefaultThemes"/>.
    /// </summary>
    public IReadOnlyList<RaviaThemeMode>? ThemesOverride { get; init; }

    /// <summary>When <c>true</c> (default), writes annotated <c>.redline.png</c> overlays alongside clean PNGs.</summary>
    public bool EmitRedlines { get; init; } = true;

    /// <summary>When <c>true</c> (default), runs <see cref="VisualLinter"/> and writes <c>.lint.json</c>.</summary>
    public bool RunVisualLinter { get; init; } = true;

    /// <summary>Optional custom <see cref="VisualLintOptions"/> (defaults to <see cref="VisualLintOptions.Default"/>).</summary>
    public VisualLintOptions? LintOptions { get; init; }

    /// <summary>Optional <see cref="SettleOptions"/> used before capturing each preview frame.</summary>
    public SettleOptions? SettleOptions { get; init; }

    /// <summary>
    /// Optional custom Light <see cref="ThemePalette"/> (e.g. project-generated <c>RaviaThemeTokens.Light</c>)
    /// applied whenever rendering <see cref="RaviaThemeMode.Light"/> previews.
    /// </summary>
    public ThemePalette? LightPalette { get; init; }

    /// <summary>
    /// Optional custom Dark <see cref="ThemePalette"/> (e.g. project-generated <c>RaviaThemeTokens.Dark</c>)
    /// applied whenever rendering <see cref="RaviaThemeMode.Dark"/> previews.
    /// </summary>
    public ThemePalette? DarkPalette { get; init; }

    /// <summary>
    /// When <c>true</c> (default), renders previews using the bundled cross-platform deterministic
    /// <see cref="RaviaGoldenFont"/> (<c>"RaviaGoldenSans"</c>). Set <c>false</c> (or pass <c>--system-font</c>
    /// to <c>ravia preview</c>) to render with the host OS system sans-serif font.
    /// </summary>
    public bool UseDeterministicTestFont { get; init; } = true;

    /// <summary>
    /// Requested startup renderer policy for headless preview rendering (<see cref="RaviaRendererMode.Auto"/>
    /// by default; set <see cref="RaviaRendererMode.SoftwareOnly"/> to render via built-in CPU without initializing <c>wgpu</c>).
    /// </summary>
    public RaviaRendererMode RendererMode { get; init; } = RaviaRendererMode.Auto;

    /// <summary>
    /// When <c>true</c> under <see cref="RaviaRendererMode.Auto"/>, prefers a system software GPU adapter
    /// (e.g., WARP / Lavapipe) before falling back to the built-in CPU renderer.
    /// </summary>
    public bool ForceSystemSoftwareAdapter { get; init; }
}

/// <summary>Single rendered preview artifact entry recorded in <see cref="PreviewRunManifest"/>.</summary>
public sealed record PreviewArtifactEntry(
    string Name,
    string? Group,
    string SourceType,
    string? SourceMember,
    string Viewport,
    float LogicalWidth,
    float LogicalHeight,
    float DpiScale,
    InputModality InputModality,
    RaviaThemeMode Theme,
    string Slug,
    string PngFile,
    string? RedlinePngFile,
    string LayoutJsonFile,
    string? LintJsonFile,
    int LintViolationCount,
    int NodeCount,
    long LastFrameAllocatedBytes)
{
    /// <summary>Active rendering backend used to capture this preview artifact.</summary>
    public RaviaRendererBackendKind ActiveBackend { get; init; }

    /// <summary><c>true</c> when <c>wgpu</c> was initialized to render this preview artifact.</summary>
    public bool WgpuInitialized { get; init; }
}

/// <summary>Per-preview failure recorded in <see cref="PreviewRunManifest"/> without aborting the batch.</summary>
public sealed record PreviewErrorEntry(
    string Name,
    string SourceType,
    string? Viewport,
    RaviaThemeMode? Theme,
    string ErrorType,
    string Message);

/// <summary>
/// Top-level NativeAOT-serializable manifest written to <c>index.json</c> by <see cref="RaviaPreviewRunner"/>.
/// </summary>
public sealed class PreviewRunManifest
{
    /// <summary>UTC timestamp when the preview batch completed.</summary>
    public DateTimeOffset GeneratedAtUtc { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>Total number of rendered preview artifacts.</summary>
    public int TotalArtifacts { get; init; }

    /// <summary>Total number of <see cref="VisualLinter"/> violations across all rendered artifacts.</summary>
    public int TotalLintViolations { get; init; }

    /// <summary>Total number of preview/viewport failures recorded during the run.</summary>
    public int TotalErrors { get; init; }

    /// <summary>Rendered artifact metadata list.</summary>
    public IReadOnlyList<PreviewArtifactEntry> Artifacts { get; init; } = Array.Empty<PreviewArtifactEntry>();

    /// <summary>Errors captured while constructing or rendering individual previews.</summary>
    public IReadOnlyList<PreviewErrorEntry> Errors { get; init; } = Array.Empty<PreviewErrorEntry>();

    /// <summary>Requested renderer policy for this preview run.</summary>
    public RaviaRendererMode RequestedRendererMode { get; init; }

    /// <summary>Active rendering backend observed on the rendered preview artifacts (or <see cref="RaviaRendererBackendKind.Unknown"/> if none rendered).</summary>
    public RaviaRendererBackendKind ActiveBackend { get; init; }

    /// <summary><c>true</c> if any preview host initialized <c>wgpu</c> during this run.</summary>
    public bool WgpuInitialized { get; init; }
}

/// <summary>
/// NativeAOT-compatible headless preview execution engine rendering <see cref="RaviaPreviewDescriptor"/>
/// collections across viewports and themes into paired PNG, annotated redline PNG, Layout Geometry JSON,
/// Visual Linter JSON, and <c>index.json</c> manifests.
/// </summary>
public static class RaviaPreviewRunner
{
    /// <summary>Renders all currently registered <see cref="RaviaPreviewRegistry"/> entries.</summary>
    public static Task<PreviewRunManifest> RenderRegisteredAsync(
        PreviewRunOptions options,
        CancellationToken ct = default) =>
        RenderAllAsync(RaviaPreviewRegistry.GetAll(), options, ct);

    /// <summary>
    /// Renders <paramref name="descriptors"/> matching <paramref name="options"/> across viewports and themes,
    /// reusing one <see cref="RaviaTestHost"/> across Light/Dark themes per <c>(preview, viewport)</c> for O(1)
    /// theme swaps while isolating per-preview exceptions into <see cref="PreviewRunManifest.Errors"/>.
    /// </summary>
    public static async Task<PreviewRunManifest> RenderAllAsync(
        IReadOnlyList<RaviaPreviewDescriptor> descriptors,
        PreviewRunOptions options,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(descriptors);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.OutputDirectory);

        Directory.CreateDirectory(options.OutputDirectory);
        var artifacts = new List<PreviewArtifactEntry>();
        var errors = new List<PreviewErrorEntry>();
        var usedSlugs = new HashSet<string>(StringComparer.Ordinal);
        int totalLintViolations = 0;
        RaviaRendererBackendKind observedBackend = RaviaRendererBackendKind.Unknown;
        bool anyWgpuInitialized = false;

        SettleOptions settle = options.SettleOptions ?? new SettleOptions { ThrowOnTimeout = false };

        for (int i = 0; i < descriptors.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            RaviaPreviewDescriptor desc = descriptors[i];
            if (!MatchesFilter(desc, options.Filter))
            {
                continue;
            }

            if (!TryResolveViewports(desc, options.ViewportsOverride, out List<PreviewViewportSpec> viewports, out string? vpError))
            {
                errors.Add(new PreviewErrorEntry(desc.Name, desc.SourceTypeName, null, null, nameof(FormatException), vpError!));
                continue;
            }

            if (!TryResolveThemes(desc, options.ThemesOverride, out List<RaviaThemeMode> themes, out string? themeError))
            {
                errors.Add(new PreviewErrorEntry(desc.Name, desc.SourceTypeName, null, null, nameof(FormatException), themeError!));
                continue;
            }

            for (int v = 0; v < viewports.Count; v++)
            {
                ct.ThrowIfCancellationRequested();
                PreviewViewportSpec vp = viewports[v];
                RaviaComponent? root = null;
                RaviaTestHost? host = null;
                try
                {
                    root = desc.Factory() ?? throw new InvalidOperationException($"Preview factory for '{desc.Name}' returned null.");
                    RaviaThemeMode firstTheme = themes[0];
                    ThemePalette lightPalette = options.LightPalette ?? ThemePalettes.Light;
                    ThemePalette darkPalette = options.DarkPalette ?? ThemePalettes.Dark;
                    var hostOptions = new RaviaTestHostOptions
                    {
                        LogicalWidth = vp.LogicalWidth,
                        LogicalHeight = vp.LogicalHeight,
                        DpiScale = vp.DpiScale,
                        InputModality = vp.InputModality,
                        InitialPalette = firstTheme == RaviaThemeMode.Light ? lightPalette : darkPalette,
                        LightPalette = options.LightPalette,
                        DarkPalette = options.DarkPalette,
                        EnableGpuRendering = true,
                        CaptureExceptions = true,
                        UseDeterministicTestFont = options.UseDeterministicTestFont,
                        RendererMode = options.RendererMode,
                        ForceSystemSoftwareAdapter = options.ForceSystemSoftwareAdapter,
                    };

                    host = RaviaTestHost.Create<RaviaComponent>(root, hostOptions);
                    _ = await host.WaitForSettledAsync(settle, ct).ConfigureAwait(false);
                    RaviaRendererInfo hostRendererInfo = host.RendererInfo;
                    if (observedBackend == RaviaRendererBackendKind.Unknown && hostRendererInfo.ActiveBackend != RaviaRendererBackendKind.Unknown)
                    {
                        observedBackend = hostRendererInfo.ActiveBackend;
                    }

                    anyWgpuInitialized |= hostRendererInfo.WgpuInitialized;

                    for (int t = 0; t < themes.Count; t++)
                    {
                        ct.ThrowIfCancellationRequested();
                        RaviaThemeMode theme = themes[t];
                        try
                        {
                            if (t > 0)
                            {
                                await host.SetThemeAsync(theme, ct).ConfigureAwait(false);
                                _ = await host.WaitForSettledAsync(settle, ct).ConfigureAwait(false);
                            }

                            string baseSlug = PreviewViewportSpec.Slugify(desc.Name) + "-" +
                                PreviewViewportSpec.Slugify(vp.Name) + "-" +
                                (theme == RaviaThemeMode.Light ? "light" : "dark");
                            string slug = AllocateUniqueSlug(baseSlug, usedSlugs);

                            RgbaImage screenshot = await host.CaptureScreenshotAsync(ct).ConfigureAwait(false);
                            UiTreeSnapshot tree = await host.GetTreeAsync(ct).ConfigureAwait(false);
                            VisualLintReport? lintReport = options.RunVisualLinter
                                ? host.RunVisualLint(options.LintOptions)
                                : null;

                            string pngFile = slug + ".png";
                            string layoutFile = slug + ".layout.json";
                            screenshot.SavePng(Path.Combine(options.OutputDirectory, pngFile));
                            LayoutGeometryJson.SaveToFile(tree, Path.Combine(options.OutputDirectory, layoutFile), indented: true);

                            string? redlineFile = null;
                            if (options.EmitRedlines)
                            {
                                redlineFile = slug + ".redline.png";
                                RgbaImage redline = PreviewRedlineRenderer.Render(screenshot, tree, lintReport);
                                redline.SavePng(Path.Combine(options.OutputDirectory, redlineFile));
                            }

                            string? lintFile = null;
                            int lintCount = 0;
                            if (lintReport is not null)
                            {
                                lintFile = slug + ".lint.json";
                                lintCount = lintReport.Violations.Count;
                                totalLintViolations += lintCount;
                                string lintJson = JsonSerializer.Serialize(lintReport, RaviaTestingJsonContext.Default.VisualLintReport);
                                File.WriteAllText(Path.Combine(options.OutputDirectory, lintFile), lintJson);
                            }

                            artifacts.Add(new PreviewArtifactEntry(
                                Name: desc.Name,
                                Group: desc.Group,
                                SourceType: desc.SourceTypeName,
                                SourceMember: desc.SourceMemberName,
                                Viewport: vp.Name,
                                LogicalWidth: vp.LogicalWidth,
                                LogicalHeight: vp.LogicalHeight,
                                DpiScale: vp.DpiScale,
                                InputModality: vp.InputModality,
                                Theme: theme,
                                Slug: slug,
                                PngFile: pngFile,
                                RedlinePngFile: redlineFile,
                                LayoutJsonFile: layoutFile,
                                LintJsonFile: lintFile,
                                LintViolationCount: lintCount,
                                NodeCount: tree.TotalNodeCount,
                                LastFrameAllocatedBytes: tree.Metrics.LastFrameAllocatedBytes)
                            {
                                ActiveBackend = host.RendererInfo.ActiveBackend,
                                WgpuInitialized = host.RendererInfo.WgpuInitialized,
                            });
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            errors.Add(new PreviewErrorEntry(desc.Name, desc.SourceTypeName, vp.Name, theme, ex.GetType().Name, ex.Message));
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    errors.Add(new PreviewErrorEntry(desc.Name, desc.SourceTypeName, vp.Name, null, ex.GetType().Name, ex.Message));
                }
                finally
                {
                    host?.Dispose();
                    if (root is IDisposable disposableRoot)
                    {
                        disposableRoot.Dispose();
                    }
                }
            }
        }

        var manifest = new PreviewRunManifest
        {
            GeneratedAtUtc = DateTimeOffset.UtcNow,
            TotalArtifacts = artifacts.Count,
            TotalLintViolations = totalLintViolations,
            TotalErrors = errors.Count,
            Artifacts = artifacts,
            Errors = errors,
            RequestedRendererMode = options.RendererMode,
            ActiveBackend = observedBackend,
            WgpuInitialized = anyWgpuInitialized,
        };

        string indexPath = Path.Combine(options.OutputDirectory, "index.json");
        string indexJson = JsonSerializer.Serialize(manifest, RaviaTestingJsonContext.Default.PreviewRunManifest);
        File.WriteAllText(indexPath, indexJson);
        return manifest;
    }

    internal static bool MatchesFilter(RaviaPreviewDescriptor desc, string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return true;
        }

        string f = filter.Trim();
        return MatchesPattern(desc.Name, f) ||
            (desc.Group is not null && MatchesPattern(desc.Group, f)) ||
            MatchesPattern(desc.SourceTypeName, f);
    }

    private static bool MatchesPattern(string text, string pattern)
    {
        if (pattern.IndexOf('*') < 0 && pattern.IndexOf('?') < 0)
        {
            return text.Contains(pattern, StringComparison.OrdinalIgnoreCase);
        }

        return WildcardMatch(text, pattern);
    }

    private static bool WildcardMatch(string text, string pattern)
    {
        int ti = 0;
        int pi = 0;
        int starPi = -1;
        int starTi = 0;

        while (ti < text.Length)
        {
            if (pi < pattern.Length && (pattern[pi] == '?' || char.ToUpperInvariant(pattern[pi]) == char.ToUpperInvariant(text[ti])))
            {
                ti++;
                pi++;
            }
            else if (pi < pattern.Length && pattern[pi] == '*')
            {
                starPi = pi++;
                starTi = ti;
            }
            else if (starPi >= 0)
            {
                pi = starPi + 1;
                ti = ++starTi;
            }
            else
            {
                return false;
            }
        }

        while (pi < pattern.Length && pattern[pi] == '*')
        {
            pi++;
        }

        return pi == pattern.Length;
    }

    private static bool TryResolveViewports(
        RaviaPreviewDescriptor desc,
        IReadOnlyList<PreviewViewportSpec>? overrideList,
        out List<PreviewViewportSpec> viewports,
        out string? error)
    {
        viewports = new List<PreviewViewportSpec>();
        error = null;
        if (overrideList is not null && overrideList.Count > 0)
        {
            viewports.AddRange(overrideList);
            return true;
        }

        if (desc.Viewports.Count == 0)
        {
            viewports.AddRange(PreviewViewportSpec.DefaultMatrix);
            return true;
        }

        for (int i = 0; i < desc.Viewports.Count; i++)
        {
            if (!PreviewViewportSpec.TryParse(desc.Viewports[i], out PreviewViewportSpec parsed, out error))
            {
                return false;
            }

            viewports.Add(parsed);
        }

        return true;
    }

    private static bool TryResolveThemes(
        RaviaPreviewDescriptor desc,
        IReadOnlyList<RaviaThemeMode>? overrideList,
        out List<RaviaThemeMode> themes,
        out string? error)
    {
        themes = new List<RaviaThemeMode>();
        error = null;
        if (overrideList is not null && overrideList.Count > 0)
        {
            themes.AddRange(overrideList);
            return true;
        }

        if (desc.Themes.Count == 0)
        {
            themes.AddRange(PreviewViewportSpec.DefaultThemes);
            return true;
        }

        for (int i = 0; i < desc.Themes.Count; i++)
        {
            if (!PreviewViewportSpec.TryParseTheme(desc.Themes[i], out RaviaThemeMode parsed, out error))
            {
                return false;
            }

            if (!themes.Contains(parsed))
            {
                themes.Add(parsed);
            }
        }

        return true;
    }

    private static string AllocateUniqueSlug(string baseSlug, HashSet<string> used)
    {
        if (used.Add(baseSlug))
        {
            return baseSlug;
        }

        int suffix = 2;
        while (true)
        {
            string candidate = baseSlug + "-" + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (used.Add(candidate))
            {
                return candidate;
            }

            suffix++;
        }
    }
}
