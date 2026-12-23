using System.Reflection;
using Acme.Controls;
using Ravia.Controls;
using Ravia.Samples.M16;
using Ravia.Samples.M16.Shared;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// <c>M16.0</c> serial coordinator sync must-fail verification covering runtime contracts,
/// <c>Ravia.Controls</c> <c>Variant</c> preservation (<c>MF5</c>), modularity LOC gates (<c>MF6</c>),
/// and <c>Ravia.Samples.M16</c> smoke verifier positive + negative checks (<c>MF8</c>).
/// </summary>
public sealed class PreWave9M16SyncTests
{
    [Fact]
    public void MF1_FixtureLibManifestAttributesAndZeroFriendAccess()
    {
        Assembly fixtureAsm = typeof(Meter).Assembly;
        RaviaStyleLibraryAliasAttribute? alias = fixtureAsm.GetCustomAttribute<RaviaStyleLibraryAliasAttribute>();
        Assert.NotNull(alias);
        Assert.Equal("Acme", alias.Alias);

        RaviaStyleManifestAttribute[] manifests = fixtureAsm.GetCustomAttributes<RaviaStyleManifestAttribute>().ToArray();
        Assert.Contains(manifests, m => m.TargetKey == "Acme/Button");
        Assert.Contains(manifests, m => m.TargetKey == "Acme/Meter" && m.Parts == "fill");
        Assert.Contains(manifests, m => m.TargetKey == "Acme/Panel");
        Assert.Contains(manifests, m => m.TargetKey == "Acme/Toolbar");

        // Verify Ravia.csproj and Ravia.Controls.csproj grant ZERO InternalsVisibleTo to Ravia.M16.FixtureLib.
        string repoRoot = FindRepoRoot();
        string raviaCsproj = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia", "Ravia.csproj"));
        string controlsCsproj = File.ReadAllText(Path.Combine(repoRoot, "src", "Ravia.Controls", "Ravia.Controls.csproj"));
        Assert.DoesNotContain("Ravia.M16.FixtureLib", raviaCsproj, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Ravia.M16.FixtureLib", controlsCsproj, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MF5_ExistingControlsPreserveDomainVariantParameters()
    {
        // Compile-time & default-value proof that all 4 Ravia.Controls Variant parameters remain intact.
        var chip = new Chip();
        ChipVariant chipVariant = chip.Variant;
        Assert.Equal(ChipVariant.Tonal, chipVariant);
        chip.Variant = ChipVariant.Outlined;
        Assert.Equal(ChipVariant.Outlined, chip.Variant);

        var picker = new ColorPicker();
        ColorPickerVariant pickerVariant = picker.Variant;
        Assert.Equal(ColorPickerVariant.Inline, pickerVariant);
        picker.Variant = ColorPickerVariant.Compact;
        Assert.Equal(ColorPickerVariant.Compact, picker.Variant);

        var tabs = new Tabs();
        TabBarVariant tabsVariant = tabs.Variant;
        Assert.Equal(TabBarVariant.Underline, tabsVariant);
        tabs.Variant = TabBarVariant.Pill;
        Assert.Equal(TabBarVariant.Pill, tabs.Variant);

        var tabBar = new TabBar();
        TabBarVariant barVariant = tabBar.Variant;
        Assert.Equal(TabBarVariant.Underline, barVariant);
        tabBar.Variant = TabBarVariant.Pill;
        Assert.Equal(TabBarVariant.Pill, tabBar.Variant);
    }

    [Fact]
    public void MF6_AllM16TouchedNonTestFilesStayWithin1000Loc()
    {
        string repoRoot = FindRepoRoot();
        string[] filesToCheck =
        [
            "src/Ravia/Styling/StyleIdentity.cs",
            "src/Ravia/Styling/StyleProvider.cs",
            "src/Ravia/Styling/ComponentStyleContext.cs",
            "src/Ravia/Styling/Appearance.cs",
            "src/Ravia/Styling/StyleScope.cs",
            "src/Ravia/Components/RaviaComponent.Styles.cs",
            "src/Ravia/Components/ComponentHost.Styles.cs",
            "src/Ravia/Components/IComponentHost.cs",
            "src/Ravia/Arena/FrameArena.cs",
            "src/Ravia/Arena/FrameArena.Styles.cs",
            "src/Ravia/Arena/FrameBuilder.Styles.cs",
            "src/Ravia/Arena/FrameBuilderState.cs",
            "src/Ravia/Arena/FrameBuilderState.Styles.cs",
            "src/Ravia/Arena/FrameBuilder.Ownership.cs",
            "src/Ravia.Compiler/Styling/StyleIdentityHash.cs",
            "src/Ravia.Compiler/Styling/StylePropertySchema.cs",
            "src/Ravia.Compiler/Styling/CustomThemeModel.cs",
            "src/Ravia.Compiler/Styling/CustomThemeParser.cs",
            "src/Ravia.Compiler/Styling/CustomThemeParser.NonColorTokens.cs",
            "src/Ravia.Compiler/RaviaRazorGenerator.cs",
            "src/Ravia.Compiler/Diagnostics/RaviaDiagnostics.cs",
            "src/Ravia.Compiler/WebCss/WebCssStylesheetEmitter.cs",
            "samples/Ravia.Samples.M16/Program.cs",
            "samples/Ravia.Samples.M16/Shared/M16ShowcaseScene.cs",
            "samples/Ravia.Samples.M16/Shared/M16ShowcaseShell.cs",
            "samples/Ravia.Samples.M16/Shared/M16SharedOverviewScene.cs",
            "samples/Ravia.Samples.M16/LaneA/LaneAShowcasePage.cs",
            "samples/Ravia.Samples.M16/LaneB/LaneBShowcasePage.cs",
            "samples/Ravia.Samples.M16/LaneC/LaneCShowcasePage.cs",
            "samples/Ravia.Samples.M16/LaneD/LaneDShowcasePage.cs",
            "samples/Ravia.Samples.M16/LaneE/LaneEShowcasePage.cs",
        ];

        foreach (string rel in filesToCheck)
        {
            string fullPath = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), $"Missing expected M16.0 file '{rel}'.");
            int loc = File.ReadLines(fullPath).Count();
            Assert.True(loc <= 1000, $"Non-test file '{rel}' has {loc} lines (exceeds 1,000 LOC gate).");
        }
    }

    [Fact]
    public void MF8_DesignSystemPlaygroundSmokeVerifierPositiveAndNegativeAndCli()
    {
        Assert.True(M16SyncSmokeVerifier.TryVerify(out string? okReason), $"Expected smoke verifier to pass: {okReason}");
        Assert.Null(okReason);

        Assert.False(M16SyncSmokeVerifier.TryVerify(out string? failReason, injectBrokenExpectation: true));
        Assert.False(string.IsNullOrWhiteSpace(failReason));

        Assert.True(M16ShowcaseCli.IsWarmupOnly(["--warmup-shader-cache"]));
        Assert.True(M16ShowcaseCli.IsSmokeCheck(["--smoke-check"]));
        Assert.Equal(RaviaRendererMode.Auto, M16ShowcaseCli.ParseRendererModeArg([]));
        Assert.Equal(RaviaRendererMode.Auto, M16ShowcaseCli.ParseRendererModeArg(["--renderer=auto"]));
        Assert.Equal(RaviaRendererMode.SoftwareOnly, M16ShowcaseCli.ParseRendererModeArg(["--renderer=software"]));
        Assert.Equal(RaviaRendererMode.HardwareOnly, M16ShowcaseCli.ParseRendererModeArg(["--renderer=hardware"]));
        Assert.True(M16ShowcaseCli.ShouldSkipShaderWarmup(RaviaRendererMode.SoftwareOnly, envOverride: string.Empty));
        Assert.False(M16ShowcaseCli.ShouldSkipShaderWarmup(RaviaRendererMode.HardwareOnly, envOverride: string.Empty));
        Assert.Equal(0, M16ShowcaseCli.ParseTabArg([]));
        Assert.Equal(0, M16ShowcaseCli.ParseTabArg(["--tab=shared"]));
        Assert.Equal(1, M16ShowcaseCli.ParseTabArg(["--tab=a"]));
        Assert.Equal(2, M16ShowcaseCli.ParseTabArg(["--tab=b"]));
        Assert.Equal(3, M16ShowcaseCli.ParseTabArg(["--tab=c"]));
        Assert.Equal(4, M16ShowcaseCli.ParseTabArg(["--tab=d"]));
        Assert.Equal(5, M16ShowcaseCli.ParseTabArg(["--tab=lane-e"]));

        Ravia.Host.WindowOptions smokeOpts = M16ShowcaseCli.CreateWindowOptions(["--smoke-check"], RaviaRendererMode.SoftwareOnly);
        Assert.True(smokeOpts.SmokeCheckMode);
        Assert.NotNull(smokeOpts.SmokeCheckOptions);
        Ravia.Host.WindowOptions interactiveOpts = M16ShowcaseCli.CreateWindowOptions([], RaviaRendererMode.Auto);
        Assert.False(interactiveOpts.SmokeCheckMode);
        Assert.Null(interactiveOpts.SmokeCheckOptions);

        // Render all 6 tabs + revisit Overview (0 -> 1 -> 0 -> 2 -> 3 -> 4 -> 5 -> 0) WITH BeginRenderFrame + PruneUnvisitedChildren
        // and live system + scheme switching to prove zero remount crashes and live child updates.
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(M16FakeStyleProviders.Glass);
        var shell = new M16ShowcaseShell(initialTab: 0);
        shell.AttachHost(host);
        ComponentId rootId = host.MountRoot(shell);
        InteractionSnapshot snap = default;

        // Non-click events are ignored cleanly.
        var nonClickEvt = new UiEvent(UiEventKind.Focus, stableKey: 101u);
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in nonClickEvt);
        Assert.Equal(0, shell.ActiveTab);

        int[] tabSequence = [0, 1, 0, 2, 3, 4, 5, 0];
        foreach (int tab in tabSequence)
        {
            var click = new UiEvent(UiEventKind.Click, stableKey: 100u + (uint)tab);
            host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in click);
            Assert.Equal(tab, shell.ActiveTab);

            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(960f, 620f, 1f, in snap, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
            Assert.True(fb.NodeCount > 0u);
            Assert.False(fb.Truncated);
        }

        // Click Compact system selector (key 202) and Dark scheme selector (key 302) and re-render Overview.
        var switchToCompact = new UiEvent(UiEventKind.Click, stableKey: 202u);
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in switchToCompact);
        Assert.Equal(2, shell.ActiveSystemIndex);
        Assert.Same(M16FakeStyleProviders.Compact, host.ActiveStyleProvider);
        var switchToDark = new UiEvent(UiEventKind.Click, stableKey: 302u);
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, in switchToDark);
        Assert.Equal(2, shell.ActiveSchemeIndex);
        host.BeginRenderFrame();
        FrameBuilder fbAfterSwitch = arena.BeginFrame(960f, 620f, 1f, in snap, host);
        host.RenderRoot(ref fbAfterSwitch, rootId);
        host.PruneUnvisitedChildren();
        Assert.True(fbAfterSwitch.NodeCount > 0u);
        Assert.Equal(0u, arena.FxDescriptorCount); // Glass backdrop cleared after switching to Compact

        // Verify M16ShowcaseScene wires Light/Dark/System clicks to real SceneInvalidation.SwapThemePalette
        // independently of Default/Glass/Compact system switching.
        var liveShell = new M16ShowcaseShell(initialTab: 0);
        var liveScene = new M16ShowcaseScene(liveShell);
        liveScene.Host.AttachStyleProvider(M16FakeStyleProviders.Default);
        Assert.True(liveScene.IsEffectiveDark);

        // Render initial frame via IRaviaScene.
        FrameBuilder sceneFb = arena.BeginFrame(960f, 620f, 1f, in snap, liveScene.Host);
        liveScene.Render(ref sceneFb, new Ravia.Host.ViewportMetrics(960f, 620f, 1f, 960u, 620u));

        // Select Light (key 301) -> real palette swap to ThemePalettes.Light while design system stays Default.
        var lightClick = new UiEvent(UiEventKind.Click, stableKey: 301u);
        liveScene.Host.DispatchEvent(liveScene.Host.RootId, ElementNode.SimpleEventSlot, in lightClick);
        Ravia.Host.SceneInvalidation invLight = default;
        liveScene.SyncPendingScheme(ref invLight);
        Assert.Equal(ColorScheme.Light, liveScene.RequestedScheme);
        Assert.False(liveScene.IsEffectiveDark);
        Assert.True(invLight.ThemeDirty);
        Assert.Equal(ThemePalettes.Light, invLight.PendingPalette);
        Assert.Same(M16FakeStyleProviders.Default, liveScene.Host.ActiveStyleProvider);

        // Switch design system to Compact (key 202) -> Light palette stays unchanged.
        var compactClick = new UiEvent(UiEventKind.Click, stableKey: 202u);
        liveScene.Host.DispatchEvent(liveScene.Host.RootId, ElementNode.SimpleEventSlot, in compactClick);
        Assert.Same(M16FakeStyleProviders.Compact, liveScene.Host.ActiveStyleProvider);
        Assert.False(liveScene.IsEffectiveDark);

        // Select System (key 300) and simulate OS Dark change -> follows OS Dark while staying Compact.
        var sysClick = new UiEvent(UiEventKind.Click, stableKey: 300u);
        liveScene.Host.DispatchEvent(liveScene.Host.RootId, ElementNode.SimpleEventSlot, in sysClick);
        Ravia.Host.SceneInvalidation invSys = default;
        liveScene.SyncPendingScheme(ref invSys);
        Assert.Equal(ColorScheme.System, liveScene.RequestedScheme);
        Assert.True(liveScene.IsEffectiveDark);
        Assert.True(invSys.ThemeDirty);
        Assert.Equal(ThemePalettes.Dark, invSys.PendingPalette);

        Ravia.Host.SceneInvalidation invOsLight = default;
        liveScene.OnAccessibilityPreferencesChanged(
            new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Light),
            ref invOsLight);
        Assert.False(liveScene.IsEffectiveDark);
        Assert.True(invOsLight.ThemeDirty);
        Assert.Equal(ThemePalettes.Light, invOsLight.PendingPalette);
        Assert.Same(M16FakeStyleProviders.Compact, liveScene.Host.ActiveStyleProvider);

        // [P2 #2 R2, P2 #1 R3 & P3 #2 R4] Render clean before pressing KeyCode.T so HasPendingUpdates proves
        // the shortcut itself schedules a header refresh (and EnableThemeToggleKey=false keeps smoke O(1) programmatic).
        FrameBuilder preTFb = arena.BeginFrame(960f, 620f, 1f, in snap, liveScene.Host);
        liveScene.Render(ref preTFb, new Ravia.Host.ViewportMetrics(960f, 620f, 1f, 960u, 620u));
        Assert.False(liveScene.HasPendingUpdates);
        Assert.False(liveScene.EnableThemeToggleKey);
        Ravia.Host.SceneInvalidation invToggleDark = default;
        Assert.True(liveScene.OnKeyDown(KeyCode.T, ref invToggleDark));
        Assert.True(liveScene.IsEffectiveDark);
        Assert.Equal(ColorScheme.Dark, liveScene.RequestedScheme);
        Assert.Equal(2, liveShell.ActiveSchemeIndex);
        Assert.True(liveScene.HasPendingUpdates);
        Assert.True(invToggleDark.ThemeDirty);
        Assert.Equal(ThemePalettes.Dark, invToggleDark.PendingPalette);

        // Re-render and verify the emitted header UTF-8 text actually displays "Dark".
        FrameBuilder afterTFb = arena.BeginFrame(960f, 620f, 1f, in snap, liveScene.Host);
        liveScene.Render(ref afterTFb, new Ravia.Host.ViewportMetrics(960f, 620f, 1f, 960u, 620u));
        string renderedUtf8 = System.Text.Encoding.UTF8.GetString(arena.ActiveUtf8Bytes);
        Assert.Contains("/ Dark /", renderedUtf8, StringComparison.Ordinal);

        // Clicking Light after KeyCode.T switched to Dark swaps back to Light cleanly (no state desync).
        liveScene.Host.DispatchEvent(liveScene.Host.RootId, ElementNode.SimpleEventSlot, in lightClick);
        Ravia.Host.SceneInvalidation invLightAfterT = default;
        liveScene.SyncPendingScheme(ref invLightAfterT);
        Assert.False(liveScene.IsEffectiveDark);
        Assert.True(invLightAfterT.ThemeDirty);
        Assert.Equal(ThemePalettes.Light, invLightAfterT.PendingPalette);

        // [P2 #3 R2] Accessibility tree & OnAccessibilityPress forward cleanly and flush scheme swaps.
        FrameBuilder a11yFb = arena.BeginFrame(960f, 620f, 1f, in snap, liveScene.Host);
        liveScene.Render(ref a11yFb, new Ravia.Host.ViewportMetrics(960f, 620f, 1f, 960u, 620u));
        AccessibilityTree a11yTree = liveScene.BuildAccessibilityTree(arena, 1u);
        Assert.True(a11yTree.Nodes.Length > 0);
        Ravia.Host.SceneInvalidation invA11yDark = default;
        Assert.True(liveScene.OnAccessibilityPress(liveScene.Host.RootId.Value, 302u, ElementNode.SimpleEventSlot, arena, ref invA11yDark));
        Assert.True(liveScene.IsEffectiveDark);
        Assert.True(invA11yDark.ThemeDirty);
        Assert.Equal(ThemePalettes.Dark, invA11yDark.PendingPalette);

        // [P2 #4 R2] OnPointerCancel and OnWindowResignKey forward cleanly without leaving stale interaction state.
        Ravia.Host.SceneInvalidation invCancel = default;
        _ = liveScene.OnPointerCancel(ref invCancel);
        liveScene.OnWindowResignKey(ref invCancel);

        // Verify companion Fixtures/ stylesheets exist verbatim on disk.
        string repoRoot = FindRepoRoot();
        Assert.True(File.Exists(Path.Combine(repoRoot, "samples", "Ravia.Samples.M16", "Fixtures", "ravia.theme.css")));
        Assert.True(File.Exists(Path.Combine(repoRoot, "samples", "Ravia.Samples.M16", "Fixtures", "Styles", "Default.ravia.css")));
        Assert.True(File.Exists(Path.Combine(repoRoot, "samples", "Ravia.Samples.M16", "Fixtures", "Styles", "Glass.ravia.css")));
        Assert.True(File.Exists(Path.Combine(repoRoot, "samples", "Ravia.Samples.M16", "Fixtures", "Styles", "Compact.ravia.css")));
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }
}
