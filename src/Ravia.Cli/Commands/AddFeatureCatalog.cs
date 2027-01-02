using System.Diagnostics.CodeAnalysis;

namespace Ravia.Cli.Commands;

/// <summary>
/// Declarative <c>&lt;RaviaPermission&gt;</c> metadata automatically injected by <c>ravia add &lt;feature&gt;</c>.
/// </summary>
internal sealed record AddFeaturePermission(
    string Name,
    string? DefaultUsageDescriptionTemplate);

/// <summary>
/// Curated, <c>tools/pack-nuget.sh</c>-aligned specification for an optional Ravia UI capability installed via <c>ravia add</c>.
/// </summary>
internal sealed record AddFeatureSpec(
    string Key,
    IReadOnlyList<string> Aliases,
    string Description,
    string CorePackageId,
    string? ApplePackageId,
    string? AndroidPackageId,
    string? CoreNamespace,
    string? AppleNamespace,
    string? AndroidNamespace,
    string? UseMethod,
    string? AppleUseMethod,
    string? AndroidUseMethod,
    IReadOnlyList<AddFeaturePermission> Permissions,
    bool IsTestOnly = false,
    bool WireCoreOnHeads = false,
    string? RepoAnalyzerProjectId = null,
    string? WebPackageId = null,
    string? WebNamespace = null,
    string? WebUseMethod = null,
    bool IsWebHeadFeature = false,
    bool SupportsWeb = true)
{
    /// <summary>True when this feature ships separate Apple and Android native adapter packages.</summary>
    public bool IsFederatedHardware => ApplePackageId is not null || AndroidPackageId is not null;

    /// <summary>True when this feature wires a <c>builder.Use*()</c> call in <c>App.cs</c>.</summary>
    public bool HasAppBuilderWiring =>
        UseMethod is not null || AppleUseMethod is not null || AndroidUseMethod is not null || WebUseMethod is not null;
}

/// <summary>
/// Curated 17-feature catalog matching packaged <c>tools/pack-nuget.sh</c> capabilities plus
/// M12 Production Web heads (<c>web</c>, <c>webgpu</c>), <c>W4-A</c> Web adapter metadata, and M13 <c>Ravia.Fx</c>.
/// </summary>
internal static class AddFeatureCatalog
{
    private static readonly AddFeatureSpec[] s_features =
    [
        new(
            Key: "camera",
            Aliases: [],
            Description: "Native camera capture, barcode/QR scanning, and photo library services (AVFoundation / CameraX).",
            CorePackageId: "Ravia.Camera",
            ApplePackageId: "Ravia.Camera.Apple",
            AndroidPackageId: "Ravia.Camera.Android",
            CoreNamespace: "Ravia.Camera",
            AppleNamespace: "Ravia.Camera.Apple",
            AndroidNamespace: "Ravia.Camera.Android",
            UseMethod: "UseCamera",
            AppleUseMethod: "UseAppleCamera",
            AndroidUseMethod: "UseAndroidCamera",
            Permissions:
            [
                new("Camera", "{AppTitle} uses the camera to capture photos and scan codes."),
            ],
            WebPackageId: "Ravia.Camera.Web"),
        new(
            Key: "audio",
            Aliases: [],
            Description: "Low-latency SFX pools, music streaming, and microphone recording (AVAudioEngine / Android Media).",
            CorePackageId: "Ravia.Audio",
            ApplePackageId: "Ravia.Audio.Apple",
            AndroidPackageId: "Ravia.Audio.Android",
            CoreNamespace: "Ravia.Audio",
            AppleNamespace: "Ravia.Audio.Apple",
            AndroidNamespace: "Ravia.Audio.Android",
            UseMethod: "UseAudio",
            AppleUseMethod: "UseAppleAudio",
            AndroidUseMethod: "UseAndroidAudio",
            Permissions:
            [
                new("Microphone", "{AppTitle} uses the microphone to record audio."),
            ],
            WebPackageId: "Ravia.Audio.Web"),
        new(
            Key: "webview",
            Aliases: [],
            Description: "Native OS WebView overlay hosting (WKWebView / Android WebView) with typed JS messaging.",
            CorePackageId: "Ravia.WebView",
            ApplePackageId: "Ravia.WebView.Apple",
            AndroidPackageId: "Ravia.WebView.Android",
            CoreNamespace: "Ravia.WebView",
            AppleNamespace: "Ravia.WebView.Apple",
            AndroidNamespace: "Ravia.WebView.Android",
            UseMethod: "UseWebView",
            AppleUseMethod: "UseAppleWebView",
            AndroidUseMethod: "UseAndroidWebView",
            Permissions: []),
        new(
            Key: "billing",
            Aliases: ["iap"],
            Description: "In-app purchases and subscriptions (StoreKit 2 / Google Play Billing).",
            CorePackageId: "Ravia.Billing",
            ApplePackageId: "Ravia.Billing.Apple",
            AndroidPackageId: "Ravia.Billing.Android",
            CoreNamespace: "Ravia.Billing",
            AppleNamespace: "Ravia.Billing.Apple",
            AndroidNamespace: "Ravia.Billing.Android",
            UseMethod: "UseBilling",
            AppleUseMethod: "UseAppleBilling",
            AndroidUseMethod: "UseAndroidBilling",
            Permissions: []),
        new(
            Key: "push",
            Aliases: ["push-notifications"],
            Description: "Remote push notifications and device token registration (APNs / FCM).",
            CorePackageId: "Ravia.PushNotifications",
            ApplePackageId: "Ravia.PushNotifications.Apple",
            AndroidPackageId: "Ravia.PushNotifications.Android",
            CoreNamespace: "Ravia.PushNotifications",
            AppleNamespace: "Ravia.PushNotifications.Apple",
            AndroidNamespace: "Ravia.PushNotifications.Android",
            UseMethod: "UsePushNotifications",
            AppleUseMethod: "UseApplePushNotifications",
            AndroidUseMethod: "UseAndroidPushNotifications",
            Permissions:
            [
                new("Notifications", null),
            ]),
        new(
            Key: "video",
            Aliases: [],
            Description: "Zero-copy hardware-decoded <Video> playback over <GpuViewport>.",
            CorePackageId: "Ravia.Video",
            ApplePackageId: "Ravia.Video.Apple",
            AndroidPackageId: null,
            CoreNamespace: "Ravia.Video",
            AppleNamespace: "Ravia.Video.Apple",
            AndroidNamespace: null,
            UseMethod: "UseVideo",
            AppleUseMethod: "UseAppleVideo",
            AndroidUseMethod: null,
            Permissions: [],
            WebPackageId: "Ravia.Video.Web"),
        new(
            Key: "maps",
            Aliases: [],
            Description: "Declarative <MapView> component and cross-platform map viewport abstractions.",
            CorePackageId: "Ravia.Maps",
            ApplePackageId: null,
            AndroidPackageId: null,
            CoreNamespace: "Ravia.Maps",
            AppleNamespace: null,
            AndroidNamespace: null,
            UseMethod: null,
            AppleUseMethod: null,
            AndroidUseMethod: null,
            Permissions: []),
        new(
            Key: "maplibre",
            Aliases: [],
            Description: "GPU-accelerated MapLibre Native vector tile renderer for <MapView>.",
            CorePackageId: "Ravia.MapLibre",
            ApplePackageId: null,
            AndroidPackageId: null,
            CoreNamespace: "Ravia.MapLibre",
            AppleNamespace: null,
            AndroidNamespace: null,
            UseMethod: null,
            AppleUseMethod: null,
            AndroidUseMethod: null,
            Permissions: [],
            WebPackageId: "Ravia.MapLibre.Web"),
        new(
            Key: "richtext",
            Aliases: ["rich-text"],
            Description: "Structured rich text and Markdown rendering components.",
            CorePackageId: "Ravia.RichText",
            ApplePackageId: null,
            AndroidPackageId: null,
            CoreNamespace: "Ravia.RichText",
            AppleNamespace: null,
            AndroidNamespace: null,
            UseMethod: "UseRichText",
            AppleUseMethod: null,
            AndroidUseMethod: null,
            Permissions: []),
        new(
            Key: "a2ui",
            Aliases: [],
            Description: "Agent-to-UI (A2UI) declarative streaming protocol renderer and compile-time catalog generator.",
            CorePackageId: "Ravia.A2Ui",
            ApplePackageId: null,
            AndroidPackageId: null,
            CoreNamespace: "Ravia.A2Ui",
            AppleNamespace: null,
            AndroidNamespace: null,
            UseMethod: null,
            AppleUseMethod: null,
            AndroidUseMethod: null,
            Permissions: []),
        new(
            Key: "sqlite",
            Aliases: ["db"],
            Description: "Opt-in NativeAOT SQLite persistence with [RaviaSqlRow] source generation and commit-consistent IRaviaObservable table invalidation.",
            CorePackageId: "Ravia.Sqlite",
            ApplePackageId: null,
            AndroidPackageId: null,
            CoreNamespace: "Ravia.Sqlite",
            AppleNamespace: null,
            AndroidNamespace: null,
            UseMethod: null,
            AppleUseMethod: null,
            AndroidUseMethod: null,
            Permissions: [],
            RepoAnalyzerProjectId: "Ravia.Sqlite.Generators"),
        new(
            Key: "rust",
            Aliases: [],
            Description: "Zero-copy Rust FFI / UniFFI native library integration helpers.",
            CorePackageId: "Ravia.Rust",
            ApplePackageId: null,
            AndroidPackageId: null,
            CoreNamespace: "Ravia.Rust",
            AppleNamespace: null,
            AndroidNamespace: null,
            UseMethod: null,
            AppleUseMethod: null,
            AndroidUseMethod: null,
            Permissions: [],
            SupportsWeb: false),
        new(
            Key: "fx",
            Aliases: ["effects"],
            Description: "Opt-in zero-GC procedural GPU shaders (<FxFill>/<FxLayer>), Liquid Glass cards (<GlassCard>), shimmer, and scoped 2.5D SDF <LightScene>.",
            CorePackageId: "Ravia.Fx",
            ApplePackageId: null,
            AndroidPackageId: null,
            CoreNamespace: "Ravia.Fx",
            AppleNamespace: null,
            AndroidNamespace: null,
            UseMethod: null,
            AppleUseMethod: null,
            AndroidUseMethod: null,
            Permissions: [],
            SupportsWeb: true),
        new(
            Key: "three",
            Aliases: ["3d"],
            Description: "Real-time wgpu 3D PBR scene graph and <ThreeViewport> component (optional managed 3D package over the unified native engine).",
            CorePackageId: "Ravia.Three",
            ApplePackageId: null,
            AndroidPackageId: null,
            CoreNamespace: "Ravia.Three",
            AppleNamespace: null,
            AndroidNamespace: null,
            UseMethod: null,
            AppleUseMethod: null,
            AndroidUseMethod: null,
            Permissions: [],
            IsTestOnly: false,
            WireCoreOnHeads: true,
            SupportsWeb: false),
        new(
            Key: "testing",
            Aliases: [],
            Description: "Headless widget testing driver, visual snapshot assertions, and 0 B GC test harness (test projects only).",
            CorePackageId: "Ravia.Testing",
            ApplePackageId: null,
            AndroidPackageId: null,
            CoreNamespace: "Ravia.Testing",
            AppleNamespace: null,
            AndroidNamespace: null,
            UseMethod: null,
            AppleUseMethod: null,
            AndroidUseMethod: null,
            Permissions: [],
            IsTestOnly: true,
            SupportsWeb: false),
        new(
            Key: "web",
            Aliases: ["wasm", "browser"],
            Description: "Companion browser WebAssembly head (<App>.Web) powered by Ravia.Web (Semantic HTML + ARIA + zero-Node DevHost).",
            CorePackageId: "Ravia.Web",
            ApplePackageId: null,
            AndroidPackageId: null,
            CoreNamespace: "Ravia.Web",
            AppleNamespace: null,
            AndroidNamespace: null,
            UseMethod: null,
            AppleUseMethod: null,
            AndroidUseMethod: null,
            Permissions: [],
            IsWebHeadFeature: true),
        new(
            Key: "webgpu",
            Aliases: ["web-gpu"],
            Description: "Companion browser WebAssembly WebGPU canvas renderer (<App>.Web) powered by Ravia.WebGpu with automatic HTML fallback.",
            CorePackageId: "Ravia.WebGpu",
            ApplePackageId: null,
            AndroidPackageId: null,
            CoreNamespace: "Ravia.WebGpu",
            AppleNamespace: null,
            AndroidNamespace: null,
            UseMethod: null,
            AppleUseMethod: null,
            AndroidUseMethod: null,
            Permissions: [],
            IsWebHeadFeature: true),
    ];

    private static readonly Dictionary<string, AddFeatureSpec> s_lookup = BuildLookup();

    /// <summary>Gets all 17 packaged optional features supported by <c>ravia add</c>.</summary>
    public static IReadOnlyList<AddFeatureSpec> All => s_features;

    /// <summary>Looks up a feature by canonical key or alias (case-insensitive).</summary>
    public static bool TryGet(string? name, [NotNullWhen(true)] out AddFeatureSpec? spec)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            spec = null;
            return false;
        }

        return s_lookup.TryGetValue(name.Trim(), out spec);
    }

    /// <summary>Formats all canonical feature keys as a comma-separated list for CLI diagnostics.</summary>
    public static string FormatSupportedKeys() => string.Join(", ", s_features.Select(static f => f.Key));

    private static Dictionary<string, AddFeatureSpec> BuildLookup()
    {
        var map = new Dictionary<string, AddFeatureSpec>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < s_features.Length; i++)
        {
            AddFeatureSpec f = s_features[i];
            map[f.Key] = f;
            for (int a = 0; a < f.Aliases.Count; a++)
            {
                map[f.Aliases[a]] = f;
            }
        }

        return map;
    }
}
