using System.Collections;
using System.Globalization;
using Microsoft.Build.Framework;

namespace Ravia.App.Cng;

/// <summary>Base helper for lightweight <see cref="ITask"/> implementations with zero <c>Microsoft.Build.Utilities</c> dependency.</summary>
public abstract class RaviaCngTaskBase : ITask
{
    /// <inheritdoc />
    public IBuildEngine? BuildEngine { get; set; }

    /// <inheritdoc />
    public ITaskHost? HostObject { get; set; }

    /// <summary>Optional path to the consuming <c>.csproj</c> used as the file location in logged diagnostics.</summary>
    public string? ProjectFile { get; set; }

    /// <inheritdoc />
    public abstract bool Execute();

    /// <summary>Logs a structured MSBuild error.</summary>
    protected void LogError(string code, string message)
    {
        BuildEngine?.LogErrorEvent(new BuildErrorEventArgs(
            subcategory: "Ravia.Cng",
            code: code,
            file: ProjectFile ?? string.Empty,
            lineNumber: 0,
            columnNumber: 0,
            endLineNumber: 0,
            endColumnNumber: 0,
            message: message,
            helpKeyword: code,
            senderName: GetType().Name));
    }

    /// <summary>Logs a structured MSBuild warning.</summary>
    protected void LogWarning(string code, string message)
    {
        BuildEngine?.LogWarningEvent(new BuildWarningEventArgs(
            subcategory: "Ravia.Cng",
            code: code,
            file: ProjectFile ?? string.Empty,
            lineNumber: 0,
            columnNumber: 0,
            endLineNumber: 0,
            endColumnNumber: 0,
            message: message,
            helpKeyword: code,
            senderName: GetType().Name));
    }

    /// <summary>Logs all diagnostics from <paramref name="diagnostics"/> and returns true if no errors were emitted.</summary>
    protected bool LogDiagnostics(IReadOnlyList<RaviaCngDiagnostic> diagnostics)
    {
        bool hasError = false;
        for (int i = 0; i < diagnostics.Count; i++)
        {
            RaviaCngDiagnostic diag = diagnostics[i];
            if (diag.Severity == RaviaCngDiagnosticSeverity.Error)
            {
                hasError = true;
                LogError(diag.Code, diag.Message);
            }
            else
            {
                LogWarning(diag.Code, diag.Message);
            }
        }

        return !hasError;
    }

    /// <summary>Converts MSBuild <c>RaviaPermission</c> items into <see cref="RaviaPermissionSpec"/> records.</summary>
    internal static List<RaviaPermissionSpec> ParsePermissions(
        ITaskItem[]? items,
        List<RaviaCngDiagnostic>? diagnostics = null)
    {
        var list = new List<RaviaPermissionSpec>();
        if (items is null)
        {
            return list;
        }

        for (int i = 0; i < items.Length; i++)
        {
            ITaskItem item = items[i];
            string? rawMaxSdk = NullIfEmpty(item.GetMetadata("AndroidMaxSdkVersion"));
            int? maxSdk = null;
            if (rawMaxSdk is not null)
            {
                if (int.TryParse(rawMaxSdk, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedMax) && parsedMax > 0)
                {
                    maxSdk = parsedMax;
                }
                else
                {
                    diagnostics?.Add(new RaviaCngDiagnostic(
                        "RAV062",
                        RaviaCngDiagnosticSeverity.Error,
                        $"RaviaPermission '{item.ItemSpec}' specifies invalid AndroidMaxSdkVersion '{rawMaxSdk}'. Specify a positive integer (for example 32)."));
                }
            }

            list.Add(new RaviaPermissionSpec(
                Name: item.ItemSpec,
                UsageDescription: NullIfEmpty(item.GetMetadata("UsageDescription")),
                IosPlistKey: NullIfEmpty(item.GetMetadata("IosPlistKey")),
                AndroidPermission: NullIfEmpty(item.GetMetadata("AndroidPermission")),
                IosBackgroundMode: NullIfEmpty(item.GetMetadata("IosBackgroundMode")),
                AndroidMaxSdkVersion: maxSdk));
        }

        return list;
    }

    /// <summary>Converts MSBuild <c>RaviaRequiredPermission</c> items into <see cref="RaviaRequiredPermissionSpec"/> records.</summary>
    internal static List<RaviaRequiredPermissionSpec> ParseRequiredPermissions(ITaskItem[]? items)
    {
        var list = new List<RaviaRequiredPermissionSpec>();
        if (items is null)
        {
            return list;
        }

        for (int i = 0; i < items.Length; i++)
        {
            ITaskItem item = items[i];
            list.Add(new RaviaRequiredPermissionSpec(
                Name: item.ItemSpec,
                Source: NullIfEmpty(item.GetMetadata("Source"))));
        }

        return list;
    }

    /// <summary>Converts MSBuild <c>RaviaDeepLink</c> items into <see cref="RaviaDeepLinkSpec"/> records.</summary>
    internal static List<RaviaDeepLinkSpec> ParseDeepLinks(ITaskItem[]? items)
    {
        var list = new List<RaviaDeepLinkSpec>();
        if (items is null)
        {
            return list;
        }

        for (int i = 0; i < items.Length; i++)
        {
            ITaskItem item = items[i];
            bool autoVerify = string.Equals(item.GetMetadata("AutoVerify"), "true", StringComparison.OrdinalIgnoreCase);
            list.Add(new RaviaDeepLinkSpec(
                Identity: item.ItemSpec,
                Scheme: NullIfEmpty(item.GetMetadata("Scheme")),
                Host: NullIfEmpty(item.GetMetadata("Host")),
                PathPrefix: NullIfEmpty(item.GetMetadata("PathPrefix")),
                Path: NullIfEmpty(item.GetMetadata("Path")),
                AutoVerify: autoVerify));
        }

        return list;
    }

    /// <summary>Creates a lightweight <see cref="ITaskItem"/> for task outputs.</summary>
    protected static ITaskItem CreateItem(string itemSpec, string? metaKey = null, string? metaValue = null)
    {
        var item = new SimpleTaskItem(itemSpec);
        if (!string.IsNullOrEmpty(metaKey) && metaValue is not null)
        {
            item.SetMetadata(metaKey, metaValue);
        }

        return item;
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed class SimpleTaskItem : ITaskItem
    {
        private readonly Dictionary<string, string> _metadata = new(StringComparer.OrdinalIgnoreCase);

        public SimpleTaskItem(string itemSpec) => ItemSpec = itemSpec;

        public string ItemSpec { get; set; }

        public ICollection MetadataNames => _metadata.Keys;

        public int MetadataCount => _metadata.Count;

        public IDictionary CloneCustomMetadata() => new Dictionary<string, string>(_metadata, StringComparer.OrdinalIgnoreCase);

        public void CopyMetadataTo(ITaskItem destinationItem)
        {
            foreach (KeyValuePair<string, string> kv in _metadata)
            {
                destinationItem.SetMetadata(kv.Key, kv.Value);
            }
        }

        public string GetMetadata(string metadataName) =>
            _metadata.TryGetValue(metadataName, out string? val) ? val : string.Empty;

        public void RemoveMetadata(string metadataName) => _metadata.Remove(metadataName);

        public void SetMetadata(string metadataName, string metadataValue) => _metadata[metadataName] = metadataValue;
    }
}

/// <summary>
/// MSBuild task validating <c>&lt;RaviaPermission&gt;</c>, <c>&lt;RaviaRequiredPermission&gt;</c>,
/// <c>&lt;RaviaDeepLink&gt;</c>, and <c>ApplicationId</c>, failing fast with <c>RAV060</c>/<c>RAV062</c>.
/// </summary>
public sealed class ValidateRaviaPermissionsTask : RaviaCngTaskBase
{
    /// <summary>Declared <c>RaviaPermission</c> items from the application project.</summary>
    public ITaskItem[]? Permissions { get; set; }

    /// <summary>Required <c>RaviaRequiredPermission</c> items contributed by referenced plugins.</summary>
    public ITaskItem[]? RequiredPermissions { get; set; }

    /// <summary>Declared <c>RaviaDeepLink</c> items from the application project.</summary>
    public ITaskItem[]? DeepLinks { get; set; }

    /// <summary>Effective target platform (<c>ios</c>, <c>android</c>, <c>browser</c>, <c>macos</c>, or empty for desktop).</summary>
    public string? TargetPlatform { get; set; }

    /// <summary>Active MSBuild <c>RuntimeIdentifier</c> (for example <c>osx-arm64</c>, <c>browser-wasm</c>, <c>linux-x64</c>).</summary>
    public string? RuntimeIdentifier { get; set; }

    /// <summary>Whether Apple TCC <c>RAV060</c> validation is enabled (default <c>true</c>).</summary>
    public bool ValidateApplePermissions { get; set; } = true;

    /// <summary>Optional explicit override for host OS Apple detection (defaults to <see cref="OperatingSystem.IsMacOS"/>).</summary>
    public string? IsAppleHostOverride { get; set; }

    /// <summary>Project <c>ApplicationId</c> property value.</summary>
    public string? ApplicationId { get; set; }

    /// <summary>Project <c>AssemblyName</c> fallback for synthesized <c>ApplicationId</c>.</summary>
    public string? AssemblyName { get; set; }

    /// <summary>Optional path to an ejected user <c>Info.plist</c> whose root dict can satisfy <c>RAV060</c>.</summary>
    public string? ExistingUserInfoPlist { get; set; }

    /// <summary>Output resolved Apple bundle identifier.</summary>
    [Output]
    public string ResolvedAppleBundleId { get; private set; } = string.Empty;

    /// <summary>Output normalized Java/Android package identifier.</summary>
    [Output]
    public string ResolvedAndroidPackageName { get; private set; } = string.Empty;

    /// <inheritdoc />
    public override bool Execute()
    {
        bool isAppleHost = string.IsNullOrWhiteSpace(IsAppleHostOverride)
            ? OperatingSystem.IsMacOS()
            : string.Equals(IsAppleHostOverride, "true", StringComparison.OrdinalIgnoreCase);

        var parseDiagnostics = new List<RaviaCngDiagnostic>();
        List<RaviaPermissionSpec> declared = ParsePermissions(Permissions, parseDiagnostics);

        RaviaResolvedConfig config = RaviaPermissionValidator.ValidateAndResolve(
            declared: declared,
            required: ParseRequiredPermissions(RequiredPermissions),
            deepLinks: ParseDeepLinks(DeepLinks),
            targetPlatform: TargetPlatform,
            runtimeIdentifier: RuntimeIdentifier,
            isAppleHost: isAppleHost,
            validateApplePermissions: ValidateApplePermissions,
            applicationId: ApplicationId,
            assemblyName: AssemblyName,
            existingUserInfoPlistPath: ExistingUserInfoPlist);

        ResolvedAppleBundleId = config.AppleBundleIdentifier;
        ResolvedAndroidPackageName = config.AndroidPackageName;

        bool parseOk = LogDiagnostics(parseDiagnostics);
        bool configOk = LogDiagnostics(config.Diagnostics);
        return parseOk && configOk;
    }
}

/// <summary>
/// MSBuild task synthesizing per-platform C# entrypoints under <c>$(IntermediateOutputPath)ravia-cng/</c>
/// with per-file eject gating and stale-file pruning.
/// </summary>
public sealed class GenerateRaviaEntrypointsTask : RaviaCngTaskBase
{
    private static readonly string[] s_managedEntrypointFiles =
    [
        "Program.g.cs",
        "Main.g.cs",
        "AppDelegate.g.cs",
        "MainActivity.g.cs",
        "WebDiagnosticsBridge.g.cs",
    ];

    /// <summary>Output directory (<c>$(IntermediateOutputPath)ravia-cng</c>).</summary>
    [Required]
    public string OutputDirectory { get; set; } = string.Empty;

    /// <summary>Effective target platform (<c>ios</c>, <c>android</c>, <c>browser</c>, or empty for desktop).</summary>
    public string? TargetPlatform { get; set; }

    /// <summary>Project <c>RootNamespace</c>.</summary>
    public string? RootNamespace { get; set; }

    /// <summary>Fully qualified type containing <c>public static void Configure(RaviaAppBuilder)</c>.</summary>
    public string? AppEntryType { get; set; }

    /// <summary>Project <c>ApplicationTitle</c>.</summary>
    public string? ApplicationTitle { get; set; }

    /// <summary>Project <c>ApplicationId</c>.</summary>
    public string? ApplicationId { get; set; }

    /// <summary>Project <c>AssemblyName</c>.</summary>
    public string? AssemblyName { get; set; }

    /// <summary>Whether Desktop <c>Program.g.cs</c> should be emitted.</summary>
    public bool GenerateDesktopEntrypoint { get; set; }

    /// <summary>Whether iOS <c>Main.g.cs</c> should be emitted.</summary>
    public bool GenerateIosMain { get; set; }

    /// <summary>Whether iOS <c>AppDelegate.g.cs</c> should be emitted.</summary>
    public bool GenerateIosAppDelegate { get; set; }

    /// <summary>Whether Android <c>MainActivity.g.cs</c> should be emitted.</summary>
    public bool GenerateAndroidMainActivity { get; set; }

    /// <summary>Whether Browser WASM <c>Program.g.cs</c> should be emitted.</summary>
    public bool GenerateWebEntrypoint { get; set; }

    /// <summary>True when <c>Ravia.Bridge.MauiEssentials</c> is referenced and <c>RaviaAutoWireMauiEssentials</c> is enabled.</summary>
    public bool WireMauiEssentials { get; set; }

    /// <summary>True when <c>Ravia.Web</c> is referenced (required for Browser WASM codegen).</summary>
    public bool HasRaviaWebReference { get; set; }

    /// <summary>True when <c>Ravia.WebGpu</c> is referenced (required when <see cref="WebRenderer"/> is <c>webgpu</c> or <c>both</c>).</summary>
    public bool HasRaviaWebGpuReference { get; set; }

    /// <summary>Browser DOM mount element ID (default <c>app</c>).</summary>
    public string? WebRootElementId { get; set; }

    /// <summary>Browser renderer mode (<c>html</c>, <c>webgpu</c>, or <c>both</c>; default <c>html</c>).</summary>
    public string? WebRenderer { get; set; }

    /// <summary>Browser WebGPU canvas element ID (default <c>ravia-webgpu-canvas</c>).</summary>
    public string? WebCanvasElementId { get; set; }

    /// <summary>Whether <c>webgpu</c> renderer falls back to semantic HTML when WebGPU adapter init fails (default <c>true</c>).</summary>
    public bool WebGpuFallbackToHtml { get; set; } = true;

    /// <summary>True to emit Debug-only <c>WebDiagnosticsBridge.g.cs</c> (always <c>false</c> in Release).</summary>
    public bool EnableWebDiagnostics { get; set; }

    /// <summary>True on <c>browser-wasm</c> targets to emit fixed-namespace <c>Ravia.Web.Generated.RaviaWebExports</c> <c>[JSExport]</c> bindings.</summary>
    public bool EmitWebJsExports { get; set; }

    /// <summary>Declared <c>RaviaDeepLink</c> items.</summary>
    public ITaskItem[]? DeepLinks { get; set; }

    /// <summary>Output generated C# source files to add to <c>@(Compile)</c>.</summary>
    [Output]
    public ITaskItem[] GeneratedCompileItems { get; private set; } = [];

    /// <summary>Output generated files to register in <c>@(FileWrites)</c>.</summary>
    [Output]
    public ITaskItem[] GeneratedFileWrites { get; private set; } = [];

    /// <inheritdoc />
    public override bool Execute()
    {
        string tp = (TargetPlatform ?? string.Empty).Trim().ToLowerInvariant();
        string rawNs = string.IsNullOrWhiteSpace(RootNamespace)
            ? (string.IsNullOrWhiteSpace(AssemblyName) ? "RaviaApp" : AssemblyName.Trim())
            : RootNamespace.Trim();
        string ns = RaviaWebEntrypointGenerator.SanitizeNamespace(rawNs);
        string entryType = string.IsNullOrWhiteSpace(AppEntryType) ? ns + ".App" : AppEntryType.Trim();

        if (!RaviaPermissionCatalog.IsValidCSharpTypeName(entryType))
        {
            LogError("RAV062", $"Invalid RaviaAppEntryType '{entryType}'. Specify a valid dotted C# type name (for example '{ns}.App').");
            return false;
        }

        List<RaviaDeepLinkSpec> rawDeepLinks = ParseDeepLinks(DeepLinks);
        RaviaResolvedConfig resolved = RaviaPermissionValidator.ValidateAndResolve(
            declared: [],
            required: [],
            deepLinks: rawDeepLinks,
            targetPlatform: tp,
            runtimeIdentifier: null,
            isAppleHost: false,
            validateApplePermissions: false,
            applicationId: ApplicationId,
            assemblyName: AssemblyName);

        if (!LogDiagnostics(resolved.Diagnostics))
        {
            return false;
        }

        string normalizedWebRenderer = RaviaWebEntrypointGenerator.RendererHtml;
        if (tp == "browser" && GenerateWebEntrypoint)
        {
            if (!RaviaWebEntrypointGenerator.TryNormalizeRenderer(WebRenderer, out normalizedWebRenderer))
            {
                LogError("RAV065", $"Invalid RaviaWebRenderer '{WebRenderer}'. Specify 'html', 'webgpu', or 'both'.");
                return false;
            }

            if ((normalizedWebRenderer is RaviaWebEntrypointGenerator.RendererWebGpu or RaviaWebEntrypointGenerator.RendererBoth) &&
                !HasRaviaWebReference)
            {
                LogError("RAV065", $"RaviaWebRenderer '{normalizedWebRenderer}' requires a reference to Ravia.Web. Add <PackageReference Include=\"Ravia.Web\" /> or run 'ravia add web'.");
                return false;
            }

            if ((normalizedWebRenderer is RaviaWebEntrypointGenerator.RendererWebGpu or RaviaWebEntrypointGenerator.RendererBoth) &&
                !HasRaviaWebGpuReference)
            {
                LogError("RAV065", $"RaviaWebRenderer '{normalizedWebRenderer}' requires a reference to Ravia.WebGpu. Add <PackageReference Include=\"Ravia.WebGpu\" /> or run 'ravia add webgpu'.");
                return false;
            }
        }

        var options = new RaviaEntrypointOptions(
            RootNamespace: ns,
            AppEntryType: entryType,
            ApplicationTitle: string.IsNullOrWhiteSpace(ApplicationTitle) ? ns : ApplicationTitle.Trim(),
            AndroidPackageName: resolved.AndroidPackageName,
            WireMauiEssentials: WireMauiEssentials,
            HasDeepLinks: resolved.DeepLinks.Count > 0,
            WebRootElementId: string.IsNullOrWhiteSpace(WebRootElementId) ? "app" : WebRootElementId.Trim(),
            WebRenderer: normalizedWebRenderer,
            WebCanvasElementId: string.IsNullOrWhiteSpace(WebCanvasElementId) ? "ravia-webgpu-canvas" : WebCanvasElementId.Trim(),
            WebGpuFallbackToHtml: WebGpuFallbackToHtml,
            EnableWebDiagnostics: EnableWebDiagnostics,
            EmitWebJsExports: EmitWebJsExports);

        var activePaths = new List<string>(2);
        var compileItems = new List<ITaskItem>(2);

        void Emit(string fileName, string source)
        {
            string fullPath = Path.GetFullPath(Path.Combine(OutputDirectory, fileName));
            _ = CngFileWriter.WriteIfChanged(fullPath, source);
            activePaths.Add(fullPath);
            compileItems.Add(CreateItem(fullPath, "Visible", "false"));
        }

        switch (tp)
        {
            case "":
                if (GenerateDesktopEntrypoint)
                {
                    Emit("Program.g.cs", RaviaEntrypointGenerator.GenerateDesktopProgram(options));
                }

                break;

            case "ios":
                if (GenerateIosMain)
                {
                    Emit("Main.g.cs", RaviaEntrypointGenerator.GenerateIosMain(options));
                }

                if (GenerateIosAppDelegate)
                {
                    Emit("AppDelegate.g.cs", RaviaEntrypointGenerator.GenerateIosAppDelegate(options));
                }

                break;

            case "android":
                if (GenerateAndroidMainActivity)
                {
                    Emit("MainActivity.g.cs", RaviaEntrypointGenerator.GenerateAndroidMainActivity(options, resolved.DeepLinks));
                }

                break;

            case "browser":
                if (GenerateWebEntrypoint && HasRaviaWebReference)
                {
                    Emit("Program.g.cs", RaviaWebEntrypointGenerator.GenerateWebProgram(options));
                    if (EnableWebDiagnostics)
                    {
                        Emit("WebDiagnosticsBridge.g.cs", RaviaWebEntrypointGenerator.GenerateWebDiagnosticsBridge(options));
                    }
                }

                break;
        }

        CngFileWriter.PruneStaleFiles(OutputDirectory, s_managedEntrypointFiles, activePaths);

        GeneratedCompileItems = compileItems.ToArray();
        GeneratedFileWrites = activePaths.Select(static p => CreateItem(p)).ToArray();
        return true;
    }
}

/// <summary>
/// MSBuild task synthesizing iOS (<c>Info.plist</c>, split partial plists, entitlements) and Android
/// (<c>AndroidManifest.xml</c> / overlay) manifests under <c>$(IntermediateOutputPath)ravia-cng/</c>.
/// </summary>
public sealed class GenerateRaviaManifestsTask : RaviaCngTaskBase
{
    private static readonly string[] s_iosManagedFiles =
    [
        "Info.plist",
        "Ravia.Config.Partial.plist",
        "Ravia.Config.Partial.Arrays.plist",
        "Ravia.Config.Entitlements.plist",
    ];

    private static readonly string[] s_androidManagedFiles =
    [
        "AndroidManifest.xml",
        "Ravia.Config.Overlay.xml",
    ];

    /// <summary>Output directory (<c>$(IntermediateOutputPath)ravia-cng</c>).</summary>
    [Required]
    public string OutputDirectory { get; set; } = string.Empty;

    /// <summary>Target platform (<c>ios</c> or <c>android</c>).</summary>
    [Required]
    public string TargetPlatform { get; set; } = string.Empty;

    /// <summary>Declared <c>RaviaPermission</c> items.</summary>
    public ITaskItem[]? Permissions { get; set; }

    /// <summary>Required <c>RaviaRequiredPermission</c> items.</summary>
    public ITaskItem[]? RequiredPermissions { get; set; }

    /// <summary>Declared <c>RaviaDeepLink</c> items.</summary>
    public ITaskItem[]? DeepLinks { get; set; }

    /// <summary>Project <c>ApplicationTitle</c>.</summary>
    public string? ApplicationTitle { get; set; }

    /// <summary>Project <c>ApplicationId</c>.</summary>
    public string? ApplicationId { get; set; }

    /// <summary>Project <c>AssemblyName</c>.</summary>
    public string? AssemblyName { get; set; }

    /// <summary>Project <c>ApplicationDisplayVersion</c>.</summary>
    public string? DisplayVersion { get; set; }

    /// <summary>Project <c>ApplicationVersion</c>.</summary>
    public string? BuildVersion { get; set; }

    /// <summary>Whether to synthesize full <c>Info.plist</c> (false when user ejected <c>Info.plist</c> or opted out).</summary>
    public bool GenerateFullInfoPlist { get; set; }

    /// <summary>Path to existing user-ejected <c>Info.plist</c>, if any.</summary>
    public string? ExistingUserInfoPlist { get; set; }

    /// <summary>True when iOS <c>Assets.xcassets/AppIcon.appiconset</c> exists.</summary>
    public bool HasIosAssetCatalog { get; set; }

    /// <summary>True when iOS <c>LaunchScreen.storyboard</c> exists.</summary>
    public bool HasIosLaunchStoryboard { get; set; }

    /// <summary>Whether to synthesize full <c>AndroidManifest.xml</c> (false when user ejected <c>AndroidManifest.xml</c>).</summary>
    public bool GenerateFullAndroidManifest { get; set; }

    /// <summary>True when Android launcher icon resources (<c>mipmap-anydpi-v26/ic_launcher.xml</c> or <c>mipmap-mdpi/ic_launcher.png</c>) exist.</summary>
    public bool HasAndroidIconResources { get; set; }

    /// <summary>True when Android splash theme resources (<c>values/styles.xml</c>) exist.</summary>
    public bool HasAndroidSplashTheme { get; set; }

    /// <summary>True when Android <c>MainActivity.cs</c> is user-ejected (not CNG-generated).</summary>
    public bool IsAndroidMainActivityEjected { get; set; }

    /// <summary>Optional Android activity class name for overlay deep-link filters when <c>MainActivity.cs</c> is ejected.</summary>
    public string? DeepLinkActivityName { get; set; }

    /// <summary>True on non-Simulator iOS Device builds with <c>EnableCodeSigning=true</c> and no signing provision/key configured.</summary>
    public bool IsUnprovisionedIosDevice { get; set; }

    /// <summary>Optional explicit <c>RaviaGenerateAssociatedDomainsEntitlement</c> override (<c>true</c>, <c>false</c>, or empty for auto).</summary>
    public string? GenerateAssociatedDomainsEntitlement { get; set; }

    /// <summary>Output path to synthesized full <c>Info.plist</c>, or empty.</summary>
    [Output]
    public string GeneratedInfoPlist { get; private set; } = string.Empty;

    /// <summary>Output path to scalar partial plist (<c>Overwrite="false"</c>), or empty.</summary>
    [Output]
    public string GeneratedPartialPlist { get; private set; } = string.Empty;

    /// <summary>Output path to unioned-array partial plist (<c>Overwrite="true"</c>), or empty.</summary>
    [Output]
    public string GeneratedPartialArraysPlist { get; private set; } = string.Empty;

    /// <summary>Output path to inspectable entitlements plist, or empty.</summary>
    [Output]
    public string GeneratedEntitlementsPlist { get; private set; } = string.Empty;

    /// <summary>Semicolon-separated <c>com.apple.developer.associated-domains</c> values for <c>CustomEntitlements</c>.</summary>
    [Output]
    public string AssociatedDomainsValue { get; private set; } = string.Empty;

    /// <summary>True when <c>com.apple.developer.associated-domains</c> should be injected into <c>@(CustomEntitlements)</c>.</summary>
    [Output]
    public bool ShouldInjectAssociatedDomainsEntitlement { get; private set; }

    /// <summary>Output path to synthesized full <c>AndroidManifest.xml</c>, or empty.</summary>
    [Output]
    public string GeneratedAndroidManifest { get; private set; } = string.Empty;

    /// <summary>Output path to Android manifest overlay XML, or empty.</summary>
    [Output]
    public string GeneratedAndroidOverlay { get; private set; } = string.Empty;

    /// <summary>Output generated files to register in <c>@(FileWrites)</c>.</summary>
    [Output]
    public ITaskItem[] GeneratedFileWrites { get; private set; } = [];

    /// <inheritdoc />
    public override bool Execute()
    {
        string tp = (TargetPlatform ?? string.Empty).Trim().ToLowerInvariant();
        ParsedUserInfoPlist userPlist = tp == "ios"
            ? UserInfoPlistReader.ReadRootDict(ExistingUserInfoPlist)
            : ParsedUserInfoPlist.Empty;

        var parseDiagnostics = new List<RaviaCngDiagnostic>();
        List<RaviaPermissionSpec> declared = ParsePermissions(Permissions, parseDiagnostics);

        RaviaResolvedConfig config = RaviaPermissionValidator.ValidateAndResolve(
            declared: declared,
            required: ParseRequiredPermissions(RequiredPermissions),
            deepLinks: ParseDeepLinks(DeepLinks),
            targetPlatform: tp,
            runtimeIdentifier: null,
            isAppleHost: false,
            validateApplePermissions: false,
            applicationId: ApplicationId,
            assemblyName: AssemblyName,
            preParsedUserPlist: userPlist);

        bool parseOk = LogDiagnostics(parseDiagnostics);
        bool configOk = LogDiagnostics(config.Diagnostics);
        if (!parseOk || !configOk)
        {
            return false;
        }

        var options = new RaviaManifestOptions(
            ApplicationTitle: string.IsNullOrWhiteSpace(ApplicationTitle) ? (AssemblyName ?? "Ravia App") : ApplicationTitle.Trim(),
            DisplayVersion: string.IsNullOrWhiteSpace(DisplayVersion) ? "1.0.0" : DisplayVersion.Trim(),
            BuildVersion: string.IsNullOrWhiteSpace(BuildVersion) ? "1" : BuildVersion.Trim(),
            HasIosAssetCatalog: HasIosAssetCatalog,
            HasIosLaunchStoryboard: HasIosLaunchStoryboard,
            HasAndroidIconResources: HasAndroidIconResources,
            HasAndroidSplashTheme: HasAndroidSplashTheme,
            DeepLinkActivityName: string.IsNullOrWhiteSpace(DeepLinkActivityName) ? null : DeepLinkActivityName.Trim());

        var activeFiles = new List<string>(4);

        if (tp == "ios")
        {
            ExecuteIos(options, config, userPlist, activeFiles);
            CngFileWriter.PruneStaleFiles(OutputDirectory, s_iosManagedFiles, activeFiles);
        }
        else if (tp == "android")
        {
            ExecuteAndroid(options, config, activeFiles);
            CngFileWriter.PruneStaleFiles(OutputDirectory, s_androidManagedFiles, activeFiles);
        }

        GeneratedFileWrites = activeFiles.Select(static p => CreateItem(p)).ToArray();
        return true;
    }

    private void ExecuteIos(
        RaviaManifestOptions options,
        RaviaResolvedConfig config,
        ParsedUserInfoPlist userPlist,
        List<string> activeFiles)
    {
        if (GenerateFullInfoPlist)
        {
            string infoPath = Path.GetFullPath(Path.Combine(OutputDirectory, "Info.plist"));
            _ = CngFileWriter.WriteIfChanged(infoPath, RaviaManifestGenerator.GenerateIosFullInfoPlist(options, config));
            GeneratedInfoPlist = infoPath;
            activeFiles.Add(infoPath);
        }
        else
        {
            (string? scalarXml, string? arraysXml) = RaviaManifestGenerator.GenerateIosPartialPlists(options, config, userPlist);
            if (scalarXml is not null)
            {
                string scalarPath = Path.GetFullPath(Path.Combine(OutputDirectory, "Ravia.Config.Partial.plist"));
                _ = CngFileWriter.WriteIfChanged(scalarPath, scalarXml);
                GeneratedPartialPlist = scalarPath;
                activeFiles.Add(scalarPath);
            }

            if (arraysXml is not null)
            {
                string arraysPath = Path.GetFullPath(Path.Combine(OutputDirectory, "Ravia.Config.Partial.Arrays.plist"));
                _ = CngFileWriter.WriteIfChanged(arraysPath, arraysXml);
                GeneratedPartialArraysPlist = arraysPath;
                activeFiles.Add(arraysPath);
            }
        }

        string? entitlementsXml = RaviaManifestGenerator.GenerateIosEntitlementsPlist(config);
        if (entitlementsXml is not null)
        {
            string entPath = Path.GetFullPath(Path.Combine(OutputDirectory, "Ravia.Config.Entitlements.plist"));
            _ = CngFileWriter.WriteIfChanged(entPath, entitlementsXml);
            GeneratedEntitlementsPlist = entPath;
            activeFiles.Add(entPath);

            AssociatedDomainsValue = string.Join(';', config.AppleAssociatedDomains);
            string explicitMode = (GenerateAssociatedDomainsEntitlement ?? string.Empty).Trim();
            if (string.Equals(explicitMode, "false", StringComparison.OrdinalIgnoreCase))
            {
                ShouldInjectAssociatedDomainsEntitlement = false;
            }
            else if (string.Equals(explicitMode, "true", StringComparison.OrdinalIgnoreCase))
            {
                ShouldInjectAssociatedDomainsEntitlement = true;
            }
            else if (IsUnprovisionedIosDevice)
            {
                ShouldInjectAssociatedDomainsEntitlement = false;
                LogWarning(
                    "RAV064",
                    $"Skipping iOS CustomEntitlements injection for 'com.apple.developer.associated-domains' ({AssociatedDomainsValue}) on unprovisioned iOS Device build (neither CodesignProvision nor CodesignKey is set). Inspect '{entPath}', configure provisioning, or set <RaviaGenerateAssociatedDomainsEntitlement>true</RaviaGenerateAssociatedDomainsEntitlement> to force injection.");
            }
            else
            {
                ShouldInjectAssociatedDomainsEntitlement = true;
            }
        }
    }

    private void ExecuteAndroid(
        RaviaManifestOptions options,
        RaviaResolvedConfig config,
        List<string> activeFiles)
    {
        if (IsAndroidMainActivityEjected &&
            config.DeepLinks.Count > 0 &&
            string.IsNullOrWhiteSpace(options.DeepLinkActivityName))
        {
            LogWarning(
                "RAV063",
                "Android MainActivity.cs is ejected while <RaviaDeepLink> items are declared. Add [IntentFilter] attributes to your ejected MainActivity.cs or set <RaviaDeepLinkActivityName> to inject them via Ravia.Config.Overlay.xml.");
        }

        if (GenerateFullAndroidManifest)
        {
            string manifestPath = Path.GetFullPath(Path.Combine(OutputDirectory, "AndroidManifest.xml"));
            _ = CngFileWriter.WriteIfChanged(manifestPath, RaviaManifestGenerator.GenerateAndroidFullManifest(options, config));
            GeneratedAndroidManifest = manifestPath;
            activeFiles.Add(manifestPath);

            if (IsAndroidMainActivityEjected &&
                config.DeepLinks.Count > 0 &&
                !string.IsNullOrWhiteSpace(options.DeepLinkActivityName))
            {
                string? deepLinkOverlayXml = RaviaManifestGenerator.GenerateAndroidOverlayManifest(
                    options,
                    config,
                    emitDeepLinkIntentFilters: true,
                    includePermissions: false);
                if (deepLinkOverlayXml is not null)
                {
                    string overlayPath = Path.GetFullPath(Path.Combine(OutputDirectory, "Ravia.Config.Overlay.xml"));
                    _ = CngFileWriter.WriteIfChanged(overlayPath, deepLinkOverlayXml);
                    GeneratedAndroidOverlay = overlayPath;
                    activeFiles.Add(overlayPath);
                }
            }
        }
        else
        {
            string? overlayXml = RaviaManifestGenerator.GenerateAndroidOverlayManifest(
                options,
                config,
                emitDeepLinkIntentFilters: IsAndroidMainActivityEjected,
                includePermissions: true);
            if (overlayXml is not null)
            {
                string overlayPath = Path.GetFullPath(Path.Combine(OutputDirectory, "Ravia.Config.Overlay.xml"));
                _ = CngFileWriter.WriteIfChanged(overlayPath, overlayXml);
                GeneratedAndroidOverlay = overlayPath;
                activeFiles.Add(overlayPath);
            }
        }
    }
}
