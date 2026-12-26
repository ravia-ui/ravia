using Microsoft.Extensions.DependencyInjection;
using Ravia;
using Ravia.Controls;
using Ravia.Host;
using Ravia.Navigation;
using Ravia.Samples.M4b;

bool warmupOnly = Array.Exists(args, static a => string.Equals(a, "--warmup-shader-cache", StringComparison.Ordinal));
if (warmupOnly)
{
    return RaviaApp.WarmupShaderCache();
}

bool smokeCheck = Array.Exists(args, static a => string.Equals(a, "--smoke-check", StringComparison.Ordinal));
var routes = new RouteRegistry()
    .MapModule(new DemoRouteModule())
    .UseGeneratedRoutes();

using var shell = new ShellNavigationController(routes, DemoRouteModule.CreateBranches());
using var overlays = new OverlayController();

RaviaLocalization localization = DemoLocalization.Create();

// Standard Microsoft.Extensions.DependencyInjection container (NativeAOT-compatible).
var serviceCollection = new ServiceCollection();
serviceCollection.AddSingleton<IAppInfoService, AppInfoService>();
serviceCollection.AddSingleton<ScopedAuditTracker>();
serviceCollection.AddSingleton<IScopedAuditTracker>(static sp => sp.GetRequiredService<ScopedAuditTracker>());
serviceCollection.AddSingleton<ILocalization>(localization);
serviceCollection.AddSingleton<ShowcaseStrings>(static sp => new ShowcaseStrings(sp.GetRequiredService<ILocalization>()));
serviceCollection.AddScoped<IScopedSessionService, ScopedSessionService>();
using ServiceProvider serviceProvider = serviceCollection.BuildServiceProvider();
IServiceScopeFactory scopeFactory = serviceProvider.GetRequiredService<IServiceScopeFactory>();

var options = new WindowOptions(
    Title: "Ravia UI — M4b Navigation, Shells, Overlays & Controls",
    LogicalWidth: 1024f,
    LogicalHeight: 680f,
    SmokeCheckMode: smokeCheck,
    SmokeCheckOptions: smokeCheck
        ? new SmokeCheckOptions(
            AwaitInitialImages: false,
            MaxExpectedDrawCalls: 4,
            MaxIdleFootprintMiB: 70.0,
            MaxActiveFootprintMiB: 82.0,
            VerifyAggressiveImageTrim: false)
        : null,
    FocusRingMode: FocusRingMode.ExplicitOnly);

var root = new M4bDemoShell
{
    Shell = shell,
    Overlays = overlays,
};
var scene = new ComponentScene<M4bDemoShell>(
    root,
    initialPalette: RaviaThemeTokens.Dark,
    services: serviceProvider,
    serviceScopeFactory: () => RaviaServiceScopeHandle.From(scopeFactory.CreateScope(), static s => s.ServiceProvider),
    localization: localization,
    lightPalette: RaviaThemeTokens.Light,
    darkPalette: RaviaThemeTokens.Dark,
    initialDarkTheme: true);
int exitCode = RaviaApp.Run(options, scene);
if (smokeCheck && exitCode == 0)
{
    M5dFlightStatusCard.RunAotSelfCheck();
    M6a1AppBuilderSelfCheck.RunAotSelfCheck();
    M6a2NativePluginsSelfCheck.RunAotSelfCheck();
    M7b1LocalizationSelfCheck.RunAotSelfCheck();
    M7b2GenericsRtlSelfCheck.RunAotSelfCheck();
    M8a1SliversAndControlsSelfCheck.RunAotSelfCheck();
    M8a2aPickersTreesMenusSelfCheck.RunAotSelfCheck();
    M8a2bInteractiveListsGridSelfCheck.RunAotSelfCheck();
    M11a1TypedRoutesSelfCheck.RunAotSelfCheck();
    M11a2LinksAndUniversalLinksSelfCheck.RunAotSelfCheck();
    M13FxAndLightGallerySelfCheck.RunAotSelfCheck();
}

return exitCode;
