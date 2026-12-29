using System.Reflection;
using Ravia.Navigation;
using Ravia.Testing;
using Ravia.Tests.Fixtures;
using Xunit;

namespace Ravia.Integration.Tests;

[Trait("Group", "apps-m4b")]
[Trait("Requires", "M4b")]
public sealed class LaneCW6aFxControlsAndLightSceneTests
{

    // ───────────────────────────── Must-Fail #8 ─────────────────────────────
    [Fact]
    public async Task MustFail8_M4bGalleryLightLabPreview22ItemShell_ZeroVisualLinterIssuesOptInIsolationAndAotSelfCheck()
    {
        // 1. Verify opt-in isolation: neither Ravia nor Ravia.Controls references Ravia.Fx.
        AssemblyName[] raviaRefs = typeof(FrameArena).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(raviaRefs, static r => string.Equals(r.Name, "Ravia.Fx", StringComparison.Ordinal));
        AssemblyName[] controlsRefs = typeof(Ravia.Controls.AdaptiveScaffold).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(controlsRefs, static r => string.Equals(r.Name, "Ravia.Fx", StringComparison.Ordinal));

        // 2. Load compiled M4b assembly, run NativeAOT self-check, and lint /fx-gallery, /light-lab, preview, & 22-item shell.
        Assembly m4bAsm = Assembly.LoadFrom(BuiltFixtures.Get("M4b").AssemblyPath);
        Type selfCheckType = m4bAsm.GetType("Ravia.Samples.M4b.M13FxAndLightGallerySelfCheck", throwOnError: true)!;
        selfCheckType.GetMethod("RunAotSelfCheck", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);

        VisualLintOptions allRules = new() { Rules = VisualLintRule.All };
        (float W, float H, InputModality Mod)[] viewports =
        [
            (390f, 844f, InputModality.Touch),
            (768f, 1024f, InputModality.Touch),
            (1280f, 800f, InputModality.Pointer),
        ];
        RaviaThemeMode[] themes = [RaviaThemeMode.Light, RaviaThemeMode.Dark];

        Type previewsType = m4bAsm.GetType("Ravia.Samples.M4b.M4bPreviews", throwOnError: true)!;
        var previewRoot = (RaviaComponent)previewsType
            .GetMethod("CreateM13FxAndLightGalleryPreview", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, null)!;
        using (RaviaTestHost<RaviaComponent> previewHost = RaviaTestHost.Create(previewRoot, new RaviaTestHostOptions { LogicalWidth = 1280f, LogicalHeight = 800f }))
        {
            _ = previewHost.PumpAndSettle();
            await LintAcrossAsync(previewHost, "M13FxAndLightGalleryPreview", viewports, themes, allRules, settle: null);
        }

        Type lightLabType = m4bAsm.GetType("Ravia.Samples.M4b.M13LightLabPage", throwOnError: true)!;
        var lightLabRoot = (RaviaComponent)Activator.CreateInstance(lightLabType)!;
        using (RaviaTestHost<RaviaComponent> lightHost = RaviaTestHost.Create(lightLabRoot, new RaviaTestHostOptions { LogicalWidth = 1280f, LogicalHeight = 800f }))
        {
            _ = lightHost.PumpAndSettle();
            await LintAcrossAsync(lightHost, "M13LightLabPage", viewports, themes, allRules, settle: null);
        }

        var shellRoot = (RaviaComponent)previewsType
            .GetMethod("CreateWiredShell", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, null)!;
        var shellController = (ShellNavigationController)shellRoot.GetType().GetProperty("Shell")!.GetValue(shellRoot)!;
        Assert.Equal(22, shellController.BranchCount);
        Assert.True(shellController.FindBranchIndex("fx-gallery") >= 0);
        int lightLabBranchIdx = shellController.FindBranchIndex("light-lab");
        Assert.True(lightLabBranchIdx >= 0);
        Assert.True(shellController.TrySelectBranchSync(lightLabBranchIdx));
        var localization = (ILocalization)m4bAsm
            .GetType("Ravia.Samples.M4b.DemoLocalization", throwOnError: true)!
            .GetMethod("Create", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, null)!;
        object appInfo = Activator.CreateInstance(m4bAsm.GetType("Ravia.Samples.M4b.AppInfoService", throwOnError: true)!)!;
        object auditTracker = Activator.CreateInstance(m4bAsm.GetType("Ravia.Samples.M4b.ScopedAuditTracker", throwOnError: true)!)!;
        object showcaseStrings = Activator.CreateInstance(
            m4bAsm.GetType("Ravia.Samples.M4b.ShowcaseStrings", throwOnError: true)!,
            localization)!;
        Type scopedSessionInterface = m4bAsm.GetType("Ravia.Samples.M4b.IScopedSessionService", throwOnError: true)!;
        Type scopedSessionImpl = m4bAsm.GetType("Ravia.Samples.M4b.ScopedSessionService", throwOnError: true)!;
        var shellServices = new MapServiceProvider(new Dictionary<Type, object>
        {
            [m4bAsm.GetType("Ravia.Samples.M4b.IAppInfoService", throwOnError: true)!] = appInfo,
            [m4bAsm.GetType("Ravia.Samples.M4b.IScopedAuditTracker", throwOnError: true)!] = auditTracker,
            [m4bAsm.GetType("Ravia.Samples.M4b.ScopedAuditTracker", throwOnError: true)!] = auditTracker,
            [typeof(ILocalization)] = localization,
            [m4bAsm.GetType("Ravia.Samples.M4b.ShowcaseStrings", throwOnError: true)!] = showcaseStrings,
        });
        Func<RaviaServiceScopeHandle> scopeFactory = () =>
        {
            object session = Activator.CreateInstance(scopedSessionImpl, auditTracker)!;
            var scopedProvider = new MapServiceProvider(new Dictionary<Type, object>
            {
                [scopedSessionInterface] = session,
            }, shellServices);
            return RaviaServiceScopeHandle.From(
                new DisposableScope(scopedProvider, session as IDisposable),
                static s => s.Provider);
        };
        using (RaviaTestHost<RaviaComponent> shellHost = RaviaTestHost.Create(
            shellRoot,
            new RaviaTestHostOptions
            {
                LogicalWidth = 1024f,
                LogicalHeight = 680f,
                Services = shellServices,
                ServiceScopeFactory = scopeFactory,
                Localization = localization,
            }))
        {
            // Pre-existing M4bDemoShell branches (e.g. ControlsShowcaseView spinner/marquee) keep looping
            // animations active under ShellNavHost keep-alive; pump bounded frames like RaviaPreviewRunner.
            SettleOptions shellSettle = new() { MaxFrames = 10, ThrowOnTimeout = false };
            _ = shellHost.PumpAndSettle(shellSettle);
            await LintAcrossAsync(shellHost, "M4bDemoShell(22-item)", viewports, themes, allRules, shellSettle);
        }
    }

    private sealed class MapServiceProvider(Dictionary<Type, object> services, IServiceProvider? fallback = null) : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            services.TryGetValue(serviceType, out object? instance) ? instance : fallback?.GetService(serviceType);
    }

    private sealed class DisposableScope(IServiceProvider provider, IDisposable? inner) : IDisposable
    {
        public IServiceProvider Provider { get; } = provider;

        public void Dispose() => inner?.Dispose();
    }

    private static async Task LintAcrossAsync<TScene>(
        RaviaTestHost<TScene> host,
        string name,
        (float W, float H, InputModality Mod)[] viewports,
        RaviaThemeMode[] themes,
        VisualLintOptions rules,
        SettleOptions? settle)
        where TScene : RaviaComponent
    {
        foreach ((float w, float h, InputModality mod) in viewports)
        {
            await host.SetViewportAsync(w, h, modality: mod);
            foreach (RaviaThemeMode theme in themes)
            {
                await host.SetThemeAsync(theme);
                _ = host.PumpAndSettle(settle);
                VisualLintReport report = host.RunVisualLint(rules);
                Assert.False(report.HasViolations, $"{name} failed VisualLinter at {w}x{h} ({mod}, {theme}):\n{report.FormatSummary()}");
            }
        }
    }
}
