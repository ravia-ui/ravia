using Ravia;
using Ravia.Audio.Apple;
using Ravia.Billing.Apple;
using Ravia.Bridge;
using Ravia.Camera.Apple;
using Ravia.Host;
using Ravia.PushNotifications.Apple;
using Ravia.Samples.M8c2a;
using Ravia.WebView.Apple;

bool warmupOnly = Array.Exists(args, static a => string.Equals(a, "--warmup-shader-cache", StringComparison.Ordinal));
if (warmupOnly)
{
    return RaviaApp.WarmupShaderCache();
}

bool embeddedDemo = Array.Exists(args, static a => string.Equals(a, "--embedded-view", StringComparison.Ordinal));
if (embeddedDemo)
{
    return EmbeddedMacDemo.Run();
}

bool smokeCheck = Array.Exists(args, static a => string.Equals(a, "--smoke-check", StringComparison.Ordinal));
string? startUrl = Array.Find(args, static a => a.StartsWith("http", StringComparison.Ordinal));

// --tab=camera / --tab=audio / --tab=billing / --tab=push / --tab=lifecycle / --tab=nativeview / --tab=sqlite / --tab=material opens that tab first.
int startTab = Array.Exists(args, static a => string.Equals(a, "--tab=camera", StringComparison.Ordinal)) ? 1
    : Array.Exists(args, static a => string.Equals(a, "--tab=audio", StringComparison.Ordinal)) ? 2
    : Array.Exists(args, static a => string.Equals(a, "--tab=billing", StringComparison.Ordinal)) ? 3
    : Array.Exists(args, static a => string.Equals(a, "--tab=push", StringComparison.Ordinal)) ? 4
    : Array.Exists(args, static a => string.Equals(a, "--tab=lifecycle", StringComparison.Ordinal)) ? 5
    : Array.Exists(args, static a => string.Equals(a, "--tab=nativeview", StringComparison.Ordinal)) ? 6
    : Array.Exists(args, static a => string.Equals(a, "--tab=sqlite", StringComparison.Ordinal)) ? 7
    : Array.Exists(args, static a => string.Equals(a, "--tab=material", StringComparison.Ordinal)) ? 8
    : 0;
bool enableEdr = Array.Exists(args, static a => string.Equals(a, "--edr", StringComparison.Ordinal));
WindowMaterial initialMaterial = ParseWindowMaterialArg(args);

var options = new WindowOptions(
    Title: "Ravia UI — M8c2 Media, Store & Lifecycle Lab",
    LogicalWidth: 960f,
    LogicalHeight: 720f,
    SmokeCheckMode: smokeCheck,
    SmokeCheckOptions: smokeCheck && startTab == 8
        ? new SmokeCheckOptions(
            AwaitInitialImages: false,
            MaxExpectedDrawCalls: 12,
            MaxIdleFootprintMiB: 54.0,
            MaxActiveFootprintMiB: 58.0,
            VerifyAggressiveImageTrim: false)
        : smokeCheck && (startTab == 6 || startTab == 7)
            ? new SmokeCheckOptions(
                AwaitInitialImages: false,
                MaxExpectedDrawCalls: 3,
                MaxIdleFootprintMiB: 52.0,
                MaxActiveFootprintMiB: 56.0,
                VerifyAggressiveImageTrim: false)
            : null,
    BridgeFactory: smokeCheck
        ? (startTab == 6 ? ComposeNativeViewSmokeBridge : null)
        : ComposeBridge,
    Material: initialMaterial,
    EnableEdr: enableEdr);

var scene = new ComponentScene<App>(new App(startUrl, startTab, initialMaterial));
return RaviaApp.Run(options, scene);

static WindowMaterial ParseWindowMaterialArg(string[] cliArgs)
{
    string? raw = Array.Find(cliArgs, static a => a.StartsWith("--material=", StringComparison.OrdinalIgnoreCase));
    if (raw is null)
    {
        return WindowMaterial.None;
    }

    return raw["--material=".Length..].ToLowerInvariant() switch
    {
        "glass" => WindowMaterial.Glass,
        "sidebar" => WindowMaterial.Sidebar,
        "header" => WindowMaterial.Header,
        "popover" => WindowMaterial.Popover,
        "hud" or "hudwindow" => WindowMaterial.HudWindow,
        "underwindow" or "underwindowbackground" => WindowMaterial.UnderWindowBackground,
        _ => WindowMaterial.None,
    };
}

// RaviaApp.Run has no plugin pipeline on desktop: compose the macOS bridge with the WKWebView, camera and audio adapters
// (lazy factories: the native frameworks load on first use).
static IRaviaBridge ComposeBridge(IBridgeHostContext context)
{
    IRaviaBridge bridge = MacOsBridge.CreateDefault(context);
    if (bridge is RaviaBridgeServices services)
    {
        _ = services.RegisterAppleWebView();
        _ = services.RegisterAppleCamera();
        _ = services.RegisterAppleAudio(context);
        _ = services.RegisterAppleBilling(context);
        _ = services.RegisterApplePushNotifications(context);
        _ = services.RegisterNativeView<NativeControlProps>(
            MacOsNativeControlAdapter.ViewKey,
            static () => new MacOsNativeControlAdapter());
        services.RegisterOrUpdateDefault<IRaviaCrashReporter>(new InMemoryCrashReporter(), ownsLifetime: false);
    }

    return bridge;
}

// D6: Minimal smoke-check bridge registering ONLY MacOsNativeControlAdapter when --tab=nativeview --smoke-check runs
// (leaving Tab 0 WebLab smoke checks with BridgeFactory=null so WKWebView is never spawned during smoke checks).
static IRaviaBridge ComposeNativeViewSmokeBridge(IBridgeHostContext context)
{
    _ = context;
    var services = RaviaBridgeServices.WithClipboard(new InMemoryClipboard());
    _ = services.RegisterNativeView<NativeControlProps>(
        MacOsNativeControlAdapter.ViewKey,
        static () => new MacOsNativeControlAdapter());
    return services;
}
