using System.Text;
using Ravia.Diagnostics;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Samples.M15.LaneE;
using Ravia.Testing;
using Ravia.Tests;
using Xunit;

namespace Ravia.Samples.M15.Tests;

[Collection("M4d1DiagnosticsNonParallel")]
public sealed class LaneEM15DiagnosticsAndTestingTests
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

    private sealed class PassiveUnkeyedChild : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style labelStyle = Style.Default with
            {
                FontSize = 13f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.OpenBox(Style.Default, selfId.Value, 0u);
            _ = b.Text(in labelStyle, "Cross-Boundary Child Text"u8);
            b.CloseBox();
        }
    }

    private sealed class OwnerResolutionComponent : RaviaComponent
    {
        public const uint NestedButtonKey = 31u;
        public const uint GeneratedButtonKey = 32u;
        public const uint CrossBoundaryButtonKey = 33u;

        private readonly PassiveUnkeyedChild _passiveChild = new();

        public string OwnerMarker { get; } = "parent-owner-state";

        public override void InspectState(IDiagnosticsStateSink sink)
        {
            sink.AddString(nameof(OwnerMarker), DiagnosticsMemberKind.Property, "string", OwnerMarker);
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                GapRow = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            Style btnStyle = Style.Default with
            {
                Width = Dimension.Px(180f),
                Height = Dimension.Px(36f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            Style labelStyle = Style.Default with
            {
                FontSize = 13f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };

            _ = b.OpenCol(in root, selfId.Value, 1u);
            try
            {
                // Passive <Text> nested inside an intermediate unkeyed (selfId, 0, 0) box inside a SimpleEventSlot button.
                _ = b.OpenButton(in btnStyle, selfId.Value, NestedButtonKey, InteractionPresets.Click, ElementNode.SimpleEventSlot);
                _ = b.OpenBox(Style.Default, selfId.Value, 0u);
                _ = b.Text(in labelStyle, "Nested Passive Text"u8);
                b.CloseBox();
                b.CloseButton();

                // Generated slot button (slot = 7).
                _ = b.OpenButton(in btnStyle, selfId.Value, GeneratedButtonKey, InteractionPresets.Click, eventSlotId: 7);
                _ = b.Text(in labelStyle, "Generated Slot Text"u8);
                b.CloseButton();

                // Passive child component with unkeyed root (childId, 0) nested inside parent-owned button (selfId, CrossBoundaryButtonKey).
                _ = b.OpenButton(in btnStyle, selfId.Value, CrossBoundaryButtonKey, InteractionPresets.Click, ElementNode.SimpleEventSlot);
                if (!b.TryGetChild(selfId, 100u, 1u, out PassiveUnkeyedChild? passiveChild, out ComponentId passiveChildId))
                {
                    passiveChild = _passiveChild;
                    passiveChildId = b.MountChild(selfId, 100u, 1u, passiveChild);
                }

                b.RenderChild(passiveChild, passiveChildId, paramsChanged: false, forceRender: true);
                b.CloseButton();
            }
            finally
            {
                b.CloseCol();
            }
        }
    }

    private sealed class LayoutOnlyFrameRenderer(RaviaGpuContext gpu) : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            gpu.ComputeLayout(arena);
            return default;
        }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            gpu.ComputeLayout(arena);
            return true;
        }

        public RaviaRenderStats RedrawCached() => default;
    }

    private sealed class HostlessButtonScene : IRaviaScene
    {
        public const uint RawOwnerId = 42u;
        public const uint RawButtonKey = 7u;

        public ThemePalette InitialPalette => ThemePalettes.Dark;

        public ComponentHost? DiagnosticsComponentHost => null;

        public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation) => false;

        public void Render(ref FrameBuilder b, ViewportMetrics viewport)
        {
            Style root = Style.Default with
            {
                Width = Dimension.Px(viewport.LogicalWidth),
                Height = Dimension.Px(viewport.LogicalHeight),
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            Style btn = Style.Default with
            {
                Width = Dimension.Px(160f),
                Height = Dimension.Px(36f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            Style txt = Style.Default with
            {
                FontSize = 13f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };

            _ = b.OpenCol(in root, RawOwnerId, 1u);
            _ = b.OpenButton(in btn, RawOwnerId, RawButtonKey, InteractionPresets.Click, ElementNode.SimpleEventSlot);
            _ = b.OpenBox(Style.Default, RawOwnerId, 0u);
            _ = b.Text(in txt, "Hostless Label"u8);
            b.CloseBox();
            b.CloseButton();
            b.CloseCol();
        }
    }

    [Fact]
    public async Task E8a_MF3_EventSlotIdLayoutJsonAndOwnerInspection_WorkAcrossFragmentsReorderAndHostlessScenes()
    {
        // 1. Mounted component: passive <Text> under intermediate (C, 0, 0) box inside SimpleEventSlot button + generated slot button.
        await using (DiagnosticsLoopbackRig<OwnerResolutionComponent> rig = await DiagnosticsLoopbackRig<OwnerResolutionComponent>.StartAsync(
            static () => new OwnerResolutionComponent()))
        await using (RaviaRemoteDriver remote = await RaviaRemoteDriver.ConnectAsync(rig.Endpoint))
        {
            uint rootCompId = await rig.InvokeOnUiAsync(static h => h.RootId.Value);

            UiElementRef? nestedText = await remote.FindByTextAsync("Nested Passive Text");
            Assert.NotNull(nestedText);
            Assert.Equal(0u, nestedText.ComponentId);
            Assert.Equal(0u, nestedText.StableKey);
            Assert.Equal(ElementNode.NoEventSlot, nestedText.EventSlotId);

            DiagnosticsElementInspection? nestedInspect = await remote.InspectElementAsync(nestedText);
            Assert.NotNull(nestedInspect);
            Assert.Equal(rootCompId, nestedInspect.OwnerComponentId);
            Assert.Equal(OwnerResolutionComponent.NestedButtonKey, nestedInspect.OwnerStableKey);
            Assert.Equal(ElementNode.SimpleEventSlot, nestedInspect.OwnerEventSlotId);

            UiElementRef? genText = await remote.FindByTextAsync("Generated Slot Text");
            Assert.NotNull(genText);
            DiagnosticsElementInspection? genInspect = await remote.InspectElementAsync(genText);
            Assert.NotNull(genInspect);
            Assert.Equal(rootCompId, genInspect.OwnerComponentId);
            Assert.Equal(OwnerResolutionComponent.GeneratedButtonKey, genInspect.OwnerStableKey);
            Assert.Equal((ushort)7, genInspect.OwnerEventSlotId);

            // Cross-component boundary: passive child with unkeyed root (B, 0) inside parent-owned button (A, CrossBoundaryButtonKey).
            // Both InspectElementAsync (including ComponentTypeName & ComponentState) and SetStyleOverrideAsync must resolve to (A, CrossBoundaryButtonKey, SimpleEventSlot).
            UiElementRef? crossText = await remote.FindByTextAsync("Cross-Boundary Child Text");
            Assert.NotNull(crossText);
            DiagnosticsElementInspection? crossInspect = await remote.InspectElementAsync(crossText);
            Assert.NotNull(crossInspect);
            Assert.Equal(rootCompId, crossInspect.OwnerComponentId);
            Assert.Equal(OwnerResolutionComponent.CrossBoundaryButtonKey, crossInspect.OwnerStableKey);
            Assert.Equal(ElementNode.SimpleEventSlot, crossInspect.OwnerEventSlotId);
            Assert.NotNull(crossInspect.ComponentTypeName);
            Assert.Contains(nameof(OwnerResolutionComponent), crossInspect.ComponentTypeName, StringComparison.Ordinal);
            Assert.DoesNotContain(nameof(PassiveUnkeyedChild), crossInspect.ComponentTypeName, StringComparison.Ordinal);
            Assert.Contains(crossInspect.ComponentState, e => e.Name == nameof(OwnerResolutionComponent.OwnerMarker) && e.StringValue == "parent-owner-state");

            await remote.SetStyleOverrideAsync(crossText, "opacity-50");
            DiagnosticsElementInspection? crossAfterOverride = await remote.InspectElementAsync(crossText);
            Assert.NotNull(crossAfterOverride);
            Assert.True(crossAfterOverride.HasStyleOverride);
            Assert.Equal(rootCompId, crossAfterOverride.OwnerComponentId);
            Assert.Equal(OwnerResolutionComponent.CrossBoundaryButtonKey, crossAfterOverride.OwnerStableKey);
            _ = await remote.ClearStyleOverridesAsync();

            // LayoutGeometryJson round-trip preserves EventSlotId cleanly under NativeAOT source-generated JSON.
            string json = await rig.InvokeOnUiAsync(static h => h.DumpLayoutJson(indented: false));
            UiTreeSnapshot roundTripped = LayoutGeometryJson.Deserialize(json);
            UiTreeNode? foundSimple = null;
            UiTreeNode? foundGen = null;
            RaviaTestHost.VisitAll(roundTripped, n =>
            {
                if (n.StableKey == OwnerResolutionComponent.NestedButtonKey) foundSimple = n;
                if (n.StableKey == OwnerResolutionComponent.GeneratedButtonKey) foundGen = n;
            });
            Assert.NotNull(foundSimple);
            Assert.NotNull(foundGen);
            Assert.Equal(ElementNode.SimpleEventSlot, foundSimple.EventSlotId);
            Assert.Equal((ushort)7, foundGen.EventSlotId);
        }

        // 2. Reorderable RenderFragment<T> inside LaneEShowcasePage preserves owner identity & EventSlotId across Swap Rows.
        await using (DiagnosticsLoopbackRig<LaneEShowcasePage> rig = await DiagnosticsLoopbackRig<LaneEShowcasePage>.StartAsync(
            static () => new LaneEShowcasePage(),
            new RaviaTestHostOptions { LogicalWidth = 960f, LogicalHeight = 620f }))
        await using (RaviaRemoteDriver remote = await RaviaRemoteDriver.ConnectAsync(rig.Endpoint))
        {
            uint pageId = await rig.InvokeOnUiAsync(static h => h.RootId.Value);

            DiagnosticsElementInspection? beforeSwap = await remote.InspectElementAsync(UiTarget.ByText("Ping #101"));
            Assert.NotNull(beforeSwap);
            Assert.Equal(pageId, beforeSwap.OwnerComponentId);
            Assert.Equal(LaneEShowcasePage.Item101ActionKey, beforeSwap.OwnerStableKey);
            Assert.Equal(ElementNode.SimpleEventSlot, beforeSwap.OwnerEventSlotId);

            await remote.TapAsync(UiTarget.ByIdentity(pageId, LaneEShowcasePage.SwapRowsKey));
            await remote.WaitForSettledAsync();

            uint firstAfterSwap = await rig.InvokeOnUiAsync(static h => h.Root.FirstItemId);
            Assert.Equal(102u, firstAfterSwap);

            DiagnosticsElementInspection? afterSwap = await remote.InspectElementAsync(UiTarget.ByText("Ping #101"));
            Assert.NotNull(afterSwap);
            Assert.Equal(pageId, afterSwap.OwnerComponentId);
            Assert.Equal(LaneEShowcasePage.Item101ActionKey, afterSwap.OwnerStableKey);
            Assert.Equal(ElementNode.SimpleEventSlot, afterSwap.OwnerEventSlotId);
        }

        // 3. Hostless standalone IRaviaScene still resolves OwnerComponentId/OwnerStableKey/OwnerEventSlotId.
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var hostlessScene = new HostlessButtonScene();
        var controller = new FrameLoopController(
            hostlessScene,
            arena,
            new LayoutOnlyFrameRenderer(gpu),
            ViewportMetrics.FromLogical(400f, 300f, 1f));
        _ = controller.StepIfDirty();

        using RaviaDiagnosticsAgent hostlessAgent = RaviaDiagnosticsAgent.Attach(
            controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions("Hostless", Port: 0));
        await using RaviaRemoteDriver hostlessRemote = await RaviaRemoteDriver.ConnectAsync(hostlessAgent.BoundEndpoint);

        DiagnosticsElementInspection? hostlessInfo = await hostlessRemote.InspectElementAsync(UiTarget.ByText("Hostless Label"));
        Assert.NotNull(hostlessInfo);
        Assert.Null(hostlessInfo.ComponentTypeName);
        Assert.Equal(HostlessButtonScene.RawOwnerId, hostlessInfo.OwnerComponentId);
        Assert.Equal(HostlessButtonScene.RawButtonKey, hostlessInfo.OwnerStableKey);
        Assert.Equal(ElementNode.SimpleEventSlot, hostlessInfo.OwnerEventSlotId);
    }

    [Fact]
    public async Task E8a_MF5_MF6_CanvasOverlayBadge_ShowcaseVisualLintZeroGcAndZeroIdleRenders()
    {
        using RaviaTestHost<LaneEShowcasePage> host = RaviaTestHost.Create(
            new LaneEShowcasePage(),
            new RaviaTestHostOptions { LogicalWidth = 960f, LogicalHeight = 620f, DpiScale = 1f });
        host.PumpAndSettle();

        Assert.False(host.Root.InjectDuplicateTarget);
        Assert.False(host.Root.LastHadDuplicateTarget);
        host.AssertNoDuplicateTargets();

        // 1. VisualLinter (All | DuplicateTarget) clean in both Dark and Light themes.
        var lintOptions = new VisualLintOptions { Rules = VisualLintRule.All | VisualLintRule.DuplicateTarget };
        host.AssertNoVisualIssues(lintOptions);

        await host.SetThemeAsync(RaviaThemeMode.Light);
        host.PumpAndSettle();
        host.AssertNoVisualIssues(lintOptions);

        await host.SetThemeAsync(RaviaThemeMode.Dark);
        host.PumpAndSettle();
        host.AssertNoVisualIssues(lintOptions);

        // 2. E8a-MF6: 0 idle renders / wakeups once settled.
        FrameMetricsSnapshot settledMetrics = host.GetFrameMetrics();
        for (int i = 0; i < 6; i++)
        {
            FrameStepResult idleStep = host.Pump();
            Assert.Equal(FrameStepKind.Idle, idleStep.Kind);
        }

        FrameMetricsSnapshot afterIdleMetrics = host.GetFrameMetrics();
        Assert.Equal(settledMetrics.FullRenderCount, afterIdleMetrics.FullRenderCount);
        Assert.Equal(settledMetrics.CachedRedrawCount, afterIdleMetrics.CachedRedrawCount);

        // 3. E8a-MF5: DiagnosticsOverlayRenderer formats ElementKind.Canvas as "<Canvas>".
        UiElementRef? passiveCanvas = host.FindByIdentity(host.RootId, LaneEShowcasePage.PassiveCanvasKey);
        Assert.NotNull(passiveCanvas);
        Assert.Equal(ElementKind.Canvas, passiveCanvas.Kind);

        using (var overlayArena = new FrameArena())
        {
            InteractionSnapshot emptySnap = default;
            FrameBuilder ob = overlayArena.BeginFrame(960f, 620f, 1f, in emptySnap);
            DiagnosticsOverlayRenderer.AppendOverlay(
                ref ob,
                host.Controller,
                host.Arena,
                new DiagnosticsOverlayOptions { ShowBoxModel = true },
                inspectedNodeIndex: passiveCanvas.NodeIndex,
                inspectedOwnerComponentId: passiveCanvas.ComponentId,
                inspectedOwnerStableKey: passiveCanvas.StableKey,
                preOverlayNodeCount: host.Arena.NodeCount,
                lastFrameAllocatedBytes: 0L);

            bool foundCanvasBadge = false;
            ReadOnlySpan<ElementNode> overlayNodes = overlayArena.ActiveNodes;
            for (int i = 0; i < overlayNodes.Length; i++)
            {
                if (overlayNodes[i].Kind == ElementKind.Text)
                {
                    string txt = Encoding.UTF8.GetString(overlayArena.GetNodeUtf8Text(in overlayNodes[i]));
                    if (txt.StartsWith("<Canvas>", StringComparison.Ordinal))
                    {
                        foundCanvasBadge = true;
                        break;
                    }
                }
            }

            Assert.True(foundCanvasBadge, "Expected DiagnosticsOverlayRenderer to emit a '<Canvas> WxH' badge.");
        }

        // 4. Functional LaneEShowcasePage interactions (dual steppers, interactive canvas, duplicate toggle).
        await host.TapAsync(UiTarget.ByIdentity(host.Root.StepperBId, LaneEShowcasePage.LaneEStepper.UpKey));
        await host.WaitForSettledAsync();
        Assert.Equal(0, host.Root.StepperAValue);
        Assert.Equal(1, host.Root.StepperBValue);

        await host.TapAsync(UiTarget.ByIdentity(host.RootId, LaneEShowcasePage.InteractiveCanvasKey));
        await host.WaitForSettledAsync();
        Assert.Equal(1, host.Root.InteractiveCanvasClicks);

        await host.TapAsync(UiTarget.ByIdentity(host.RootId, LaneEShowcasePage.ToggleDuplicateKey));
        await host.WaitForSettledAsync();
        Assert.True(host.Root.InjectDuplicateTarget);
        Assert.True(host.Root.LastHadDuplicateTarget);
        Assert.True(host.TryFindDuplicateTarget(out _));

        await host.TapAsync(UiTarget.ByIdentity(host.RootId, LaneEShowcasePage.ToggleDuplicateKey));
        await host.WaitForSettledAsync();
        Assert.False(host.Root.InjectDuplicateTarget);
        Assert.False(host.Root.LastHadDuplicateTarget);
        host.AssertNoDuplicateTargets();

        // 5. 0 B steady-state GC over warmed frames & dispatch (detached + active diagnostics overlay).
        UiElementRef? interactiveCanvas = host.FindByIdentity(host.RootId, LaneEShowcasePage.InteractiveCanvasKey);
        Assert.NotNull(interactiveCanvas);
        float cx = interactiveCanvas.ClippedBounds.CenterX;
        float cy = interactiveCanvas.ClippedBounds.CenterY;

        for (int w = 0; w < 4; w++)
        {
            _ = host.StepFrame();
        }

        long detachedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, cx, cy));
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, cx, cy, PointerButton.Primary, clickCount: 1));
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, cx, cy, PointerButton.Primary, clickCount: 1));
            _ = host.StepFrame();
        }

        long detachedDelta = GC.GetAllocatedBytesForCurrentThread() - detachedBefore;
        Assert.Equal(0L, detachedDelta);

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions("E8a-MF5", Port: 0));
        await using RaviaRemoteDriver remote = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);
        await remote.SetOverlayOptionsAsync(new DiagnosticsOverlayOptions
        {
            ShowBoxModel = true,
            ShowHud = true,
            InspectedTarget = UiTarget.ByIdentity(host.RootId, LaneEShowcasePage.PassiveCanvasKey),
        });

        for (int w = 0; w < 4; w++)
        {
            _ = host.StepFrame();
        }

        long overlayBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            _ = host.StepFrame();
        }

        long overlayDelta = GC.GetAllocatedBytesForCurrentThread() - overlayBefore;
        Assert.Equal(0L, overlayDelta);
    }
}
