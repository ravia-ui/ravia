using Ravia.Controls;
using Ravia.Diagnostics;
using Ravia.Host;
using Ravia.Testing;
using Ravia.Tests;
using Ravia.Tools.Tests.Components;
using Xunit;

namespace Ravia.Tools.Tests;

[Collection("M4d1DiagnosticsNonParallel")]
public sealed class M4d1InspectorOverlayAndZeroGcTests
{
    private sealed class InlineSyncDispatcher : IDiagnosticsHostDispatcher
    {
        public bool IsLiveClockHost => false;

        public bool IsUiThread => true;

        public bool CanResizeWindow => true;

        public bool TryPost(Action callback)
        {
            callback();
            return true;
        }
    }

    private sealed class AdaptiveRootComponent : RaviaComponent
    {
        private static readonly AdaptiveDestination[] s_destinations =
        [
            new("home", "Home", RaviaIcon.Home),
            new("settings", "Settings", RaviaIcon.Settings),
        ];

        private static readonly RenderFragmentDelegate s_bodyThunk = static (_, ref inner, ownerId, _) =>
        {
            Style s = Style.Default with
            {
                Width = Dimension.Px(180f),
                Height = Dimension.Px(40f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            uint box = inner.OpenBox(in s, ownerId.Value, 10u);
            inner.SetTestId(box, ownerId.Value, 10u, "adaptive-body");
            _ = inner.Text(in s, "Body"u8);
            inner.CloseBox();
        };

        public int Counter { get; set; }

        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out AdaptiveScaffold? scaffold, out ComponentId childId))
            {
                scaffold = new AdaptiveScaffold();
                childId = b.MountChild(selfId, 1u, 0u, scaffold);
            }

            // On subsequent frames when only AdaptiveRootComponent is marked dirty with paramsChanged: false,
            // AdaptiveScaffold (whose root node sits at nodeIndex == 0!) replays from PreviousNodes!
            bool firstMount = scaffold.Destinations is null;
            scaffold.Destinations = s_destinations;
            scaffold.SelectedIndex = 0;
            scaffold.Body = new RenderFragment(this, selfId, s_bodyThunk, 1u);
            b.RenderChild(scaffold, childId, paramsChanged: firstMount);
            _ = Counter;
        }
    }

    private sealed class BareLeafTextRootComponent : RaviaComponent
    {
        public int Tick { get; set; }

        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style txt = Style.Default with
            {
                FontSize = 16f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            uint idx = b.Text(in txt, $"Leaf #{Tick}", componentId: selfId.Value, stableKey: 1u);
            b.SetTestId(idx, selfId.Value, 1u, "leaf-root-text");
        }
    }

    [Fact]
    public async Task DetachedPickMoveAndActiveOverlayFrames_AllocateZeroManagedBytes()
    {
        using RaviaTestHost<M4d1DiagnosticsShowcase> host = RaviaTestHost.Create(
            new M4d1DiagnosticsShowcase(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 480f,
                LogicalHeight = 640f,
                DpiScale = 1f,
                SafeArea = new SafeAreaInsets(24f, 16f, 20f, 16f),
                EnableGpuRendering = true,
            });

        // 1. Detached steady-state GPU frames MUST allocate 0 B on the managed heap!
        Assert.False(host.ComponentHost.IsDiagnosticsAttached);
        Assert.False(host.ComponentHost.HasDiagnosticsOverrides);

        for (int w = 0; w < 3; w++)
        {
            host.Root.TickCount++;
            host.Root.NotifyExternalChange();
            _ = host.StepFrame();
        }

        long detachedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 30; i++)
        {
            host.Root.TickCount++;
            host.Root.NotifyExternalChange();
            _ = host.StepFrame();
        }

        long detachedDelta = GC.GetAllocatedBytesForCurrentThread() - detachedBefore;
        Assert.Equal(0L, detachedDelta);

        // 2. Attach RaviaDiagnosticsAgent on loopback ephemeral port and toggle F12 (Box-Model + HUD + PickMode).
        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions("ZeroGcOverlayApp", Port: 0));

        Assert.True(host.Controller.HandleKeyDown(KeyCode.F12, KeyModifiers.None));
        Assert.True(agent.IsOverlayActive);
        Assert.True(agent.IsPickModeActive);
        Assert.True(host.ComponentHost.IsDiagnosticsAttached);
        // Shift+F12 also enables ShowMemoizationFlash!
        Assert.True(host.Controller.HandleKeyDown(KeyCode.F12, KeyModifiers.Shift));
        _ = host.StepFrame();

        // 3. 30 Tap-to-Pick PointerMove events across interactive AND non-interactive (<Box TestId="plain-box">) nodes -> 0 B GC!
        UiElementRef plainBox = (await host.FindByKeyAsync("plain-box"))!;
        UiElementRef saveBtn = (await host.FindByKeyAsync("save-btn"))!;

        // Warmup hover pass.
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, plainBox.Bounds.CenterX, plainBox.Bounds.CenterY));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, saveBtn.Bounds.CenterX, saveBtn.Bounds.CenterY));

        long pickMoveBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 30; i++)
        {
            float x = (i & 1) == 0 ? plainBox.Bounds.CenterX : saveBtn.Bounds.CenterX;
            float y = (i & 1) == 0 ? plainBox.Bounds.CenterY : saveBtn.Bounds.CenterY;
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, x, y));
            _ = HitTester.HitTestAnyVisibleNode(host.Arena, x, y);
        }

        long pickMoveDelta = GC.GetAllocatedBytesForCurrentThread() - pickMoveBefore;
        Assert.Equal(0L, pickMoveDelta);

        // Lock selection onto non-interactive plain-box with primary click (exits PickMode while keeping Box-Model + HUD + SafeArea + MemoFlash active!).
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, plainBox.Bounds.CenterX, plainBox.Bounds.CenterY));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, plainBox.Bounds.CenterX, plainBox.Bounds.CenterY, PointerButton.Primary, clickCount: 1));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, plainBox.Bounds.CenterX, plainBox.Bounds.CenterY, PointerButton.Primary, clickCount: 1));
        Assert.False(agent.IsPickModeActive);
        Assert.True(agent.IsOverlayActive);

        // 4. 30 steady-state GPU frames with Box-Model + Memoization-Flash + Safe-Area + HUD Overlay active -> 0 B GC!
        for (int w = 0; w < 3; w++)
        {
            host.Root.TickCount++;
            host.Root.NotifyExternalChange();
            _ = host.StepFrame();
        }

        long overlayBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 30; i++)
        {
            host.Root.TickCount++;
            host.Root.NotifyExternalChange();
            _ = host.StepFrame();
        }

        long overlayDelta = GC.GetAllocatedBytesForCurrentThread() - overlayBefore;
        Assert.Equal(0L, overlayDelta);

        // 5. Regression check: setting explicit InspectedTarget via RaviaRemoteDriver.SetOverlayOptionsAsync
        // MUST ALSO allocate 0 B across 30 steady-state GPU frames (never calling UiTreeProjector per frame)
        // AND survive sibling mount/unmount NodeIndex shifts cleanly!
        await using (RaviaRemoteDriver localDriver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint))
        {
            await localDriver.SetOverlayOptionsAsync(new DiagnosticsOverlayOptions
            {
                ShowBoxModel = true,
                ShowHud = true,
                ShowSafeAreas = true,
                ShowMemoizationFlash = true,
                InspectedTarget = UiTarget.ByKey("items-scroll"),
            });

            // Toggle ShowMemoBadge above items-scroll to shift items-scroll's NodeIndex, then warm up 3 frames!
            host.Root.ShowMemoBadge = false;
            host.Root.NotifyExternalChange();
            _ = host.StepFrame();
            host.Root.ShowMemoBadge = true;
            host.Root.NotifyExternalChange();
            _ = host.StepFrame();

            for (int w = 0; w < 3; w++)
            {
                host.Root.TickCount++;
                host.Root.NotifyExternalChange();
                _ = host.StepFrame();
            }

            long targetOverlayBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 30; i++)
            {
                host.Root.TickCount++;
                host.Root.NotifyExternalChange();
                _ = host.StepFrame();
            }

            long targetOverlayDelta = GC.GetAllocatedBytesForCurrentThread() - targetOverlayBefore;
            Assert.Equal(0L, targetOverlayDelta);
        }

        // Second F12 press turns off the overlay completely and returns to 0 idle renders!
        Assert.True(host.Controller.HandleKeyDown(KeyCode.F12, KeyModifiers.None));
        Assert.False(agent.IsOverlayActive);
        _ = host.StepFrame();
        host.AssertIdleZeroRenders(idleChecks: 5);
    }

    [Fact]
    public async Task ActiveOverlayCheckpointRestore_PreservesMemoizedRootAndLeafRootWithoutInvalidPacket()
    {
        // Case A: Child-owned root at nodeIndex == 0 (<AdaptiveScaffold>) with ping-pong subtree memoization!
        using (RaviaTestHost<AdaptiveRootComponent> adaptiveHost = RaviaTestHost.Create(
            new AdaptiveRootComponent(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 480f,
                LogicalHeight = 360f,
                DpiScale = 1f,
                EnableGpuRendering = true,
            }))
        {
            using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
                adaptiveHost.Controller,
                new InlineSyncDispatcher(),
                new RaviaDiagnosticsHostOptions("AdaptiveCheckpointApp", Port: 0));

            Assert.True(adaptiveHost.Controller.HandleKeyDown(KeyCode.F12, KeyModifiers.Shift));

            // Render multiple GPU frames where AdaptiveScaffold at nodeIndex == 0 replays via PreviousNodes!
            for (int f = 0; f < 6; f++)
            {
                adaptiveHost.Root.Counter++;
                adaptiveHost.Root.NotifyChanged();
                FrameStepResult step = adaptiveHost.StepFrame();
                Assert.Equal(FrameStepKind.FullRender, step.Kind);
            }

            // Verify zero SentinelComponentId leakage into projected UI tree, VisualLinter, and AccessibilityTreeBuilder!
            UiTreeSnapshot tree = await adaptiveHost.GetTreeAsync();
            AssertNoOverlaySentinelLeak(tree.Roots);

            VisualLintReport lint = VisualLinter.Analyze(
                tree,
                adaptiveHost.Arena,
                adaptiveHost.ComponentHost,
                adaptiveHost.GpuContext,
                adaptiveHost.Controller.ActivePalette,
                new VisualLintOptions { Rules = VisualLintRule.InteractiveOverlap | VisualLintRule.ChildOverflow });
            Assert.DoesNotContain(lint.Violations, v => v.Message.Contains("Sentinel", StringComparison.OrdinalIgnoreCase));

            InteractionSnapshot interactionSnap = default;
            AccessibilityTree a11y = AccessibilityTreeBuilder.Build(adaptiveHost.Arena, adaptiveHost.ComponentHost, in interactionSnap);
            foreach (ref readonly AccessibilityNode a11yNode in a11y.Nodes)
            {
                Assert.True(
                    a11yNode.ArenaNodeIndex == ElementNode.NoneIndex ||
                    a11yNode.ArenaNodeIndex < adaptiveHost.Arena.NodeCount);
            }
        }

        // Case B: Bare leaf <Text> root component -> wrapper container uses AlignItems.FlexStart and restores original bounds cleanly!
        using (RaviaTestHost<BareLeafTextRootComponent> leafHost = RaviaTestHost.Create(
            new BareLeafTextRootComponent(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 400f,
                LogicalHeight = 240f,
                DpiScale = 1f,
                EnableGpuRendering = true,
            }))
        {
            UiElementRef baselineLeaf = (await leafHost.FindByKeyAsync("leaf-root-text"))!;
            Assert.True(baselineLeaf.Bounds.Width < 350f, $"Leaf <Text> root should measure intrinsic width (< 350pt), got {baselineLeaf.Bounds.Width}pt.");

            using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
                leafHost.Controller,
                new InlineSyncDispatcher(),
                new RaviaDiagnosticsHostOptions("LeafRootOverlayApp", Port: 0));

            Assert.True(leafHost.Controller.HandleKeyDown(KeyCode.F12, KeyModifiers.None));
            for (int f = 0; f < 4; f++)
            {
                leafHost.Root.Tick++;
                leafHost.Root.NotifyChanged();
                _ = leafHost.StepFrame();
            }

            UiElementRef afterOverlayLeaf = (await leafHost.FindByKeyAsync("leaf-root-text"))!;
            Assert.True(afterOverlayLeaf.Bounds.Width < 350f, $"Leaf <Text> root must not be stretched to 400pt by overlay wrapper, got {afterOverlayLeaf.Bounds.Width}pt.");
            Assert.Equal(1u, leafHost.Arena.NodeCount);
        }
    }

    [Fact]
    public async Task SourceMapAndInspectState_ResolveLoopsControlCallSitesThrowingGettersAndSecrets()
    {
        M4d1DiagnosticsShowcase.SecretGetterEvalCount = 0;

        await using DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase> rig =
            await DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase>.StartAsync(
                static () => new M4d1DiagnosticsShowcase());

        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(rig.Endpoint);

        // 1. Static primitive SourceMap (<Button TestId="save-btn">) + InspectState!
        DiagnosticsElementInspection? saveInfo = await driver.InspectElementAsync(UiTarget.ByKey("save-btn"));
        Assert.NotNull(saveInfo);
        Assert.NotNull(saveInfo.Source);
        Assert.EndsWith("M4d1DiagnosticsShowcase.ravia", saveInfo.Source.FilePath.Replace('\\', '/'), StringComparison.Ordinal);
        Assert.Equal("Button", saveInfo.Source.TagName);
        Assert.True(saveInfo.Source.Line > 0);
        Assert.True(saveInfo.BoxModel.PaddingLeft > 0f);

        // Verify reflection-free InspectState: parameters, collection count, throwing getter, and secret masking!
        Assert.Contains(saveInfo.ComponentState, s => s.Name == "Title" && s.Kind == DiagnosticsMemberKind.Parameter && s.StringValue == "Diagnostics Showcase");
        Assert.Contains(saveInfo.ComponentState, s => s.Name == "_rows" && s.CollectionCount == 16);
        Assert.Contains(saveInfo.ComponentState, s => s.Name == "BrokenComputed" && s.DisplayValue == "<!InvalidOperationException>");

        DiagnosticsStateEntry apiTokenState = Assert.Single(saveInfo.ComponentState, s => s.Name == "_apiToken");
        Assert.True(apiTokenState.IsMasked);
        Assert.Equal("••••••••", apiTokenState.StringValue);
        Assert.Equal("••••••••", apiTokenState.DisplayValue);

        DiagnosticsStateEntry secretPropState = Assert.Single(saveInfo.ComponentState, s => s.Name == "SecretPassword");
        Assert.True(secretPropState.IsMasked);
        Assert.Equal("••••••••", secretPropState.StringValue);
        // Secret getter MUST NEVER be evaluated!
        Assert.Equal(0, M4d1DiagnosticsShowcase.SecretGetterEvalCount);

        // 2. @foreach keyed loop element ("row-5") resolves back to the template <Row> in M4d1DiagnosticsShowcase.ravia!
        DiagnosticsElementInspection? rowInfo = await driver.InspectElementAsync(UiTarget.ByKey("row-1"));
        Assert.NotNull(rowInfo);
        Assert.NotNull(rowInfo.Source);
        Assert.EndsWith("M4d1DiagnosticsShowcase.ravia", rowInfo.Source.FilePath.Replace('\\', '/'), StringComparison.Ordinal);
        Assert.Equal("Row", rowInfo.Source.TagName);

        // 3. C#-authored Ravia.Controls (<Switch> & <Select>) resolve parent .ravia instantiation call-site fallback!
        DiagnosticsElementInspection? switchInfo = await driver.InspectElementAsync(UiTarget.ByKey("notify-switch"));
        Assert.NotNull(switchInfo);
        Assert.NotNull(switchInfo.Source);
        Assert.EndsWith("M4d1DiagnosticsShowcase.ravia", switchInfo.Source.FilePath.Replace('\\', '/'), StringComparison.Ordinal);
        Assert.Equal("Switch", switchInfo.Source.TagName);

        DiagnosticsElementInspection? selectInfo = await driver.InspectElementAsync(UiTarget.ByKey("role-select"));
        Assert.NotNull(selectInfo);
        Assert.NotNull(selectInfo.Source);
        Assert.EndsWith("M4d1DiagnosticsShowcase.ravia", selectInfo.Source.FilePath.Replace('\\', '/'), StringComparison.Ordinal);
        Assert.Equal("Select", selectInfo.Source.TagName);

        // 4. Child .ravia component (<M4d1MemoizedBadge>) resolves BOTH leaf Source AND parent CallSiteSource,
        // and unmounting it evicts both DiagnosticsKeyMap and StyleOverride entries cleanly!
        DiagnosticsElementInspection? badgeInfo = await driver.InspectElementAsync(UiTarget.ByKey("memo-badge"));
        Assert.NotNull(badgeInfo);
        Assert.NotNull(badgeInfo.Source);
        Assert.EndsWith("M4d1MemoizedBadge.ravia", badgeInfo.Source.FilePath.Replace('\\', '/'), StringComparison.Ordinal);
        Assert.NotNull(badgeInfo.CallSiteSource);
        Assert.EndsWith("M4d1DiagnosticsShowcase.ravia", badgeInfo.CallSiteSource.FilePath.Replace('\\', '/'), StringComparison.Ordinal);
        Assert.Equal("M4d1MemoizedBadge", badgeInfo.CallSiteSource.TagName);

        await driver.SetStyleOverrideAsync(UiTarget.ByKey("memo-badge"), "w-[200px] px-6");
        Assert.True(await rig.InvokeOnUiAsync(static h => h.ComponentHost.HasDiagnosticsOverrides));

        // Unmount M4d1MemoizedBadge -> override entry owned by that child ComponentId MUST be purged automatically!
        await rig.InvokeOnUiAsync(static h =>
        {
            h.Root.ShowMemoBadge = false;
            h.Root.NotifyExternalChange();
            _ = h.StepFrame();
        });

        Assert.Null(await driver.FindByKeyAsync("memo-badge"));
        Assert.False(await rig.InvokeOnUiAsync(static h => h.ComponentHost.HasDiagnosticsOverrides));
    }

    [Fact]
    public async Task LiveTailwindStyleOverride_PatchesScrollViewAndTextInputAndClearsMemoizedSlices()
    {
        await using DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase> rig =
            await DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase>.StartAsync(
                static () => new M4d1DiagnosticsShowcase());

        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(rig.Endpoint);

        // 1. <ScrollView> composite inner content container: tweaking p-6 gap-y-4 shifts child row geometry immediately!
        UiElementRef row0Before = (await driver.FindByKeyAsync("row-0"))!;
        UiElementRef row1Before = (await driver.FindByKeyAsync("row-1"))!;
        float initialGap = row1Before.Bounds.Y - row0Before.Bounds.Bottom;

        await driver.SetStyleOverrideAsync(UiTarget.ByKey("items-scroll"), "p-6 gap-y-5");
        UiElementRef row0After = (await driver.FindByKeyAsync("row-0"))!;
        UiElementRef row1After = (await driver.FindByKeyAsync("row-1"))!;
        Assert.True(row0After.Bounds.X >= row0Before.Bounds.X + 14f, "Expected ScrollView inner padding override to shift child X.");
        Assert.True((row1After.Bounds.Y - row0After.Bounds.Bottom) >= initialGap + 14f, "Expected ScrollView inner gap-y-5 override to increase row spacing.");

        // 2. <TextInput> and <TextArea> live Tailwind tweaks update dimensions and typography!
        await driver.SetStyleOverrideAsync(UiTarget.ByKey("name-input"), "w-[240px] h-[52px] text-lg text-[#ff5500]");
        UiElementRef tweakedInput = (await driver.FindByKeyAsync("name-input"))!;
        Assert.Equal(240f, tweakedInput.Bounds.Width, precision: 1);
        Assert.Equal(52f, tweakedInput.Bounds.Height, precision: 1);

        await driver.SetStyleOverrideAsync(UiTarget.ByKey("bio-area"), "h-[84px] p-4 rounded-xl");
        UiElementRef tweakedBio = (await driver.FindByKeyAsync("bio-area"))!;
        Assert.Equal(84f, tweakedBio.Bounds.Height, precision: 1);

        // 3. Memoized child component (<M4d1MemoizedBadge>) live override + ClearStyleOverridesAsync() invalidates memoized slice!
        UiElementRef badgeBefore = (await driver.FindByKeyAsync("memo-badge"))!;
        Assert.Equal(140f, badgeBefore.Bounds.Width, precision: 1);

        await driver.SetStyleOverrideAsync(UiTarget.ByKey("memo-badge"), "w-[220px] h-[48px] bg-[#224488ff] shadow-lg");
        UiElementRef badgeTweaked = (await driver.FindByKeyAsync("memo-badge"))!;
        Assert.Equal(220f, badgeTweaked.Bounds.Width, precision: 1);
        Assert.Equal(48f, badgeTweaked.Bounds.Height, precision: 1);

        // Clear ALL overrides -> even though M4d1MemoizedBadge's [Parameter]s did NOT change,
        // ClearAllDiagnosticsStyleOverrides marks its ComponentId dirty so it snaps right back to 140x36!
        int cleared = await driver.ClearStyleOverridesAsync();
        Assert.Equal(4, cleared);

        UiElementRef badgeRestored = (await driver.FindByKeyAsync("memo-badge"))!;
        Assert.Equal(140f, badgeRestored.Bounds.Width, precision: 1);
        Assert.Equal(36f, badgeRestored.Bounds.Height, precision: 1);

        UiElementRef row0Restored = (await driver.FindByKeyAsync("row-0"))!;
        Assert.Equal(row0Before.Bounds.X, row0Restored.Bounds.X, precision: 1);

        // 4. Direct TailwindStylePatchParser coverage (grid, flex, hex #RGB/#RRGGBB/#RRGGBBAA, effects, invalid token error).
        Assert.True(TailwindStylePatchParser.TryParse(
            new StyleOverridePatch
            {
                TailwindClasses = "grid grid-cols-3 gap-3 p-4 m-2 w-1/2 max-w-[320px] bg-[#abc] text-[#112233] border-2 border-[#445566cc] rounded-lg shadow-lg opacity-75 scale-95 translate-x-2",
            },
            out StyleOverride parsed,
            out string? parseErr));
        Assert.Null(parseErr);
        Assert.True((parsed.Mask & StyleOverrideMask.GridLayout) != 0);
        Assert.True(parsed.Values.IsGrid);
        Assert.Equal(3, parsed.Values.GridColumns);
        Assert.Equal(16f, parsed.Values.ShadowBlur, precision: 2);
        Assert.Equal(0.75f, parsed.VisualEffect.Opacity, precision: 2);
        Assert.True((parsed.Mask & StyleOverrideMask.VisualEffectAll) != 0);

        Assert.False(TailwindStylePatchParser.TryParse(
            new StyleOverridePatch { TailwindClasses = "not-a-valid-ravia-token-xyz" },
            out _,
            out string? invalidErr));
        Assert.NotNull(invalidErr);

        // Single-target ClearStyleOverrideAsync, point-based InspectElementAsync, and remote overlay toggle!
        await driver.SetStyleOverrideAsync(UiTarget.ByKey("save-btn"), new StyleOverridePatch
        {
            PaddingAll = 10f,
            PaddingX = 12f,
            PaddingY = 8f,
            MarginAll = 2f,
            Gap = 6f,
            Width = 148f,
            Height = 48f,
            BorderRadius = 10f,
            BorderWidth = 2f,
            FontSize = 15f,
            FontWeight = 600,
            Opacity = 0.9f,
            DisplayNone = false,
            Background = "accent-hover",
            TextColor = "primary",
            BorderColor = "strong",
        });

        UiElementRef saveTweaked = (await driver.FindByKeyAsync("save-btn"))!;
        Assert.Equal(148f, saveTweaked.Bounds.Width, precision: 1);
        DiagnosticsElementInspection? saveInspected = await driver.InspectElementAsync(UiTarget.ByKey("save-btn"));
        Assert.NotNull(saveInspected);
        Assert.True(saveInspected.HasStyleOverride);

        DiagnosticsElementInspection? byPoint = await driver.InspectElementAsync(
            UiTarget.At(saveTweaked.Bounds.X + 2f, saveTweaked.Bounds.Y + 2f));
        Assert.NotNull(byPoint);
        Assert.True(byPoint.HasStyleOverride);

        await driver.SetOverlayOptionsAsync(new DiagnosticsOverlayOptions
        {
            ShowBoxModel = true,
            ShowHud = true,
            ShowSafeAreas = true,
            ShowMemoizationFlash = true,
            InspectedTarget = UiTarget.ByKey("save-btn"),
        });
        _ = await driver.CaptureScreenshotAsync();
        await driver.ClearOverlayAsync();
        await driver.ClearStyleOverrideAsync(UiTarget.ByKey("save-btn"));
        UiElementRef saveRestored = (await driver.FindByKeyAsync("save-btn"))!;
        Assert.Equal(116f, saveRestored.Bounds.Width, precision: 1);
    }

    [Fact]
    public async Task DiagnosticsStateWriter_AndOverlayPortalHitTest_CoverAllTypeOverloadsAndPortalLayers()
    {
        // 1. Exercise all non-boxing DiagnosticsStateWriter overloads (sbyte..ulong, float/double/decimal, null/ICollection/generic).
        var sink = new RecordingStateSink();
        DiagnosticsStateWriter.Write(sink, "flag", DiagnosticsMemberKind.Field, "bool", true);
        DiagnosticsStateWriter.Write(sink, "i8", DiagnosticsMemberKind.Field, "sbyte", (sbyte)-4);
        DiagnosticsStateWriter.Write(sink, "u8", DiagnosticsMemberKind.Field, "byte", (byte)8);
        DiagnosticsStateWriter.Write(sink, "i16", DiagnosticsMemberKind.Field, "short", (short)-16);
        DiagnosticsStateWriter.Write(sink, "u16", DiagnosticsMemberKind.Field, "ushort", (ushort)16);
        DiagnosticsStateWriter.Write(sink, "i32", DiagnosticsMemberKind.Field, "int", -32);
        DiagnosticsStateWriter.Write(sink, "u32", DiagnosticsMemberKind.Field, "uint", 32u);
        DiagnosticsStateWriter.Write(sink, "i64", DiagnosticsMemberKind.Field, "long", -64L);
        DiagnosticsStateWriter.Write(sink, "u64Small", DiagnosticsMemberKind.Field, "ulong", 64UL);
        DiagnosticsStateWriter.Write(sink, "u64Huge", DiagnosticsMemberKind.Field, "ulong", ulong.MaxValue);
        DiagnosticsStateWriter.Write(sink, "f32", DiagnosticsMemberKind.Property, "float", 1.5f);
        DiagnosticsStateWriter.Write(sink, "f64", DiagnosticsMemberKind.Property, "double", 2.5);
        DiagnosticsStateWriter.Write(sink, "dec", DiagnosticsMemberKind.Property, "decimal", 3.5m);
        DiagnosticsStateWriter.Write(sink, "str", DiagnosticsMemberKind.Parameter, "string", "hello");
        DiagnosticsStateWriter.WriteCollectionCount(sink, "nullCol", DiagnosticsMemberKind.Field, "List<int>", -1);
        DiagnosticsStateWriter.WriteCollectionCount(sink, "col", DiagnosticsMemberKind.Field, "List<int>", 5);
        DiagnosticsStateWriter.Write<object?>(sink, "nullObj", DiagnosticsMemberKind.Field, "object?", null);
        DiagnosticsStateWriter.Write<System.Collections.ICollection>(sink, "boxedCol", DiagnosticsMemberKind.Field, "ICollection", new[] { 1, 2, 3 });
        DiagnosticsStateWriter.Write(sink, "enumVal", DiagnosticsMemberKind.Property, "InputModality", InputModality.Touch);
        DiagnosticsStateWriter.WriteMasked(sink, "secret", DiagnosticsMemberKind.Field, "string");
        Assert.Equal(20, sink.Count);

        // 2. HitTestAnyVisibleNode hits an open <Select> OverlayPortal dropdown (Pass 1 portal layer) before background nodes!
        using RaviaTestHost<M4d1DiagnosticsShowcase> host = RaviaTestHost.Create(
            new M4d1DiagnosticsShowcase(),
            new RaviaTestHostOptions { LogicalWidth = 700f, LogicalHeight = 640f, DpiScale = 1f });

        await host.TapAsync(UiTarget.ByKey("role-select"));
        _ = await host.WaitForSettledAsync();
        UiElementRef? adminOpt = await host.FindByTextAsync("Viewer");
        Assert.NotNull(adminOpt);

        DiagnosticsHitMatch portalHit = HitTester.HitTestAnyVisibleNode(
            host.Arena,
            adminOpt.Bounds.CenterX,
            adminOpt.Bounds.CenterY);
        Assert.True(portalHit.IsMatch);

        // Out-of-viewport coordinates return NoMatch cleanly.
        Assert.False(HitTester.HitTestAnyVisibleNode(host.Arena, -10f, -10f).IsMatch);
    }

    private sealed class RecordingStateSink : IDiagnosticsStateSink
    {
        public int Count { get; private set; }

        public void AddBool(string name, DiagnosticsMemberKind kind, string typeName, bool value) => Count++;

        public void AddInt64(string name, DiagnosticsMemberKind kind, string typeName, long value) => Count++;

        public void AddDouble(string name, DiagnosticsMemberKind kind, string typeName, double value) => Count++;

        public void AddString(string name, DiagnosticsMemberKind kind, string typeName, string? value, bool isMasked) => Count++;

        public void AddCollection(string name, DiagnosticsMemberKind kind, string typeName, int count) => Count++;

        public void AddSummary(string name, DiagnosticsMemberKind kind, string typeName, string? displayValue) => Count++;
    }

    [Fact]
    public void TailwindStylePatchParser_CoversLayoutTypographyShadowsColorsAndValidationErrors()
    {
        string[] validBatches =
        [
            "flex flex-row flex-wrap items-start justify-between relative grow shrink border rounded-none font-normal whitespace-nowrap",
            "flex-col flex-nowrap items-end justify-end absolute grow-0 shrink-0 border-0 rounded-sm font-medium whitespace-normal",
            "flex-row-reverse items-center justify-center flex-1 overflow-hidden border-4 rounded font-semibold truncate",
            "flex-col-reverse items-stretch justify-around overflow-visible rounded-md font-bold shadow-none shadow-sm shadow",
            "justify-evenly overflow-scroll rounded-xl rounded-2xl rounded-3xl rounded-full shadow-md shadow-xl shadow-2xl",
            "px-4 py-2 pt-1 pr-2 pb-3 pl-4 mx-2 my-1 mt-1 mr-2 mb-3 ml-4 gap-x-2 gap-y-3 p-px",
            "w-auto w-full w-[50%] h-[40pt] size-8 min-w-4 min-h-4 max-h-[200px] border-[3px] rounded-[10px]",
            "text-xs text-sm text-base text-xl text-2xl text-3xl text-[15px] leading-[22px] col-span-full col-span-2 row-span-2 translate-y-2",
            "bg-transparent bg-app bg-surface bg-surface-elevated bg-surface-hover bg-muted bg-accent bg-accent-muted bg-accent-pressed",
            "bg-success bg-danger bg-warning bg-badge text-badge border-badge border-subtle text-secondary text-muted bg-focus-ring",
            "bg-white bg-black bg-slate-500 bg-slate-700 bg-slate-800 bg-slate-900 bg-blue-500 bg-blue-600 bg-emerald-500 bg-emerald-600 bg-red-500 bg-red-600 bg-amber-500 bg-violet-500",
            "hidden block",
        ];

        foreach (string batch in validBatches)
        {
            Assert.True(
                TailwindStylePatchParser.TryParseClasses(batch, out StyleOverride ov, out string? err),
                $"Expected batch '{batch}' to parse cleanly, but failed with: {err}");
            Assert.NotEqual(StyleOverrideMask.None, ov.Mask);
        }

        Assert.False(TailwindStylePatchParser.TryParse(null, out _, out string? nullErr));
        Assert.NotNull(nullErr);
        Assert.False(TailwindStylePatchParser.TryParse(new StyleOverridePatch { Background = "invalid-color" }, out _, out _));
        Assert.False(TailwindStylePatchParser.TryParse(new StyleOverridePatch { TextColor = "invalid-color" }, out _, out _));
        Assert.False(TailwindStylePatchParser.TryParse(new StyleOverridePatch { BorderColor = "invalid-color" }, out _, out _));
    }

    private static void AssertNoOverlaySentinelLeak(IReadOnlyList<UiTreeNode> nodes)
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            UiTreeNode n = nodes[i];
            Assert.NotEqual(DiagnosticsOverlayIds.SentinelComponentId, n.ComponentId);
            if (n.Children.Count > 0)
            {
                AssertNoOverlaySentinelLeak(n.Children);
            }
        }
    }
}
