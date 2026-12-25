using Acme.Controls;
using Ravia.Diagnostics;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Samples.M16.LaneE;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Wave 9C Lane E (<c>E9a</c> / <c>M16i</c>) blocking tests for live JSON-RPC inspection
/// (<c>diagnostics.inspectEffectiveStyle</c> + <see cref="RaviaRemoteDriver.InspectEffectiveStyleAsync(DiagnosticsInspectEffectiveStyleParams, CancellationToken)"/>),
/// <c>T7</c> zero-overhead &amp; <c>0 B</c> steady-state GC guarantees, and <see cref="LaneEShowcasePage"/>.
/// </summary>
[Collection("M4d1DiagnosticsNonParallel")]
public sealed class LaneEM16RpcAndZeroOverheadTests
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

    private sealed unsafe class MockFrameRenderer : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            LayoutBox* boxes = arena.GetActiveLayoutBoxesPointer();
            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            for (int i = 0; i < nodes.Length; i++)
            {
                float w = nodes[i].Style.Width.Unit == DimensionUnit.Pixels && nodes[i].Style.Width.Value > 0f
                    ? nodes[i].Style.Width.Value
                    : 800f;
                float h = nodes[i].Style.Height.Unit == DimensionUnit.Pixels && nodes[i].Style.Height.Value > 0f
                    ? nodes[i].Style.Height.Value
                    : 48f;
                boxes[i] = new LayoutBox(0f, i * 52f, w, h, w, h);
            }

            return new(1u, arena.NodeCount, 0u, 0u);
        }

        public RaviaRenderStats RedrawCached() => new(1u, 1u, 0u, 0u);
    }

    private sealed class CountingDebugProvider : IStyleProvider
    {
        private readonly IStyleProvider _inner;
        public int DebugMetadataCallCount { get; private set; }

        public CountingDebugProvider(IStyleProvider inner) => _inner = inner;

        public DesignSystemId Id => _inner.Id;
        public string Name => _inner.Name;
        public uint Version => _inner.Version;
        public bool HasTarget(StyleTargetId target) => _inner.HasTarget(target);
        public bool HasPublicClass(StyleClassId classId) => _inner.HasPublicClass(classId);
        public bool TryApplyRule(in StyleRuleLookupKey key, ref StyleOverride target, ref StyleImpact impact) =>
            _inner.TryApplyRule(in key, ref target, ref impact);
        public bool TryApplyPublicClass(StyleClassId classId, StyleConditionBucket state, StyleBreakpointBucket breakpoint, ref StyleOverride target, ref StyleImpact impact) =>
            _inner.TryApplyPublicClass(classId, state, breakpoint, ref target, ref impact);

        public bool TryGetDebugMetadata(in StyleRuleLookupKey key, out StyleRuleDebugInfo info)
        {
            DebugMetadataCallCount++;
            return _inner.TryGetDebugMetadata(in key, out info);
        }
    }

    private sealed class LiveInspectablePage : RaviaComponent
    {
        public const uint ApplyBtnKey = 10u;
        public const uint DisabledBtnKey = 11u;

        public override bool TryResolveSourceLocation(uint stableKey, out RaviaSourceLocation location)
        {
            if (stableKey == ApplyBtnKey)
            {
                location = new RaviaSourceLocation("Pages/InspectDemo.razor", 14, 5, "Button", "px-5 hover:bg-accent unknown-custom-token");
                return true;
            }

            return base.TryResolveSourceLocation(stableKey, out location);
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(12f),
                GapRow = 8f,
            };
            _ = b.OpenCol(in root, componentId: b.OwnerId.Value, stableKey: 1u);

            using (b.PushStyleScope(M16FakeStyleProviders.EditorScope))
            {
                ComponentStyleContext ctx = b.GetComponentStyle(M16FakeStyleProviders.ButtonTarget, M16FakeStyleProviders.PrimaryVariant);
                StyleOverride resolved = ctx.ResolveRoot(StyleOverride.None, M16FakeStyleProviders.PaddingX(20f));
                Style btnStyle = b.BuildStyle(FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(96f), Height = Dimension.Px(34f) }, in resolved);
                uint idx = b.OpenButton(
                    in btnStyle,
                    componentId: b.OwnerId.Value,
                    stableKey: ApplyBtnKey,
                    interaction: InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.Hoverable,
                    eventSlotId: ElementNode.SimpleEventSlot);
                b.ApplyStyleChannels(idx, in resolved);
                b.SetTestId(idx, b.OwnerId.Value, ApplyBtnKey, "apply-btn");
                Style txt = Style.Default with { FontSize = 13f, TextColor = btnStyle.TextColor };
                _ = b.Text(in txt, "Apply"u8, stableKey: 100u);
                b.CloseButton();
            }

            Style disabledStyle = FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(100f), Height = Dimension.Px(44f) };
            uint disIdx = b.OpenButton(
                in disabledStyle,
                componentId: b.OwnerId.Value,
                stableKey: DisabledBtnKey,
                interaction: InteractionFlags.None,
                eventSlotId: ElementNode.NoEventSlot);
            b.SetTestId(disIdx, b.OwnerId.Value, DisabledBtnKey, "disabled-btn");
            b.SetAccessibilityState(disIdx, b.OwnerId.Value, DisabledBtnKey, AccessibilityStates.Disabled);
            _ = b.Text(Style.Default with { FontSize = 13f }, "Disabled"u8, stableKey: 101u);
            b.CloseButton();

            b.CloseCol();
        }
    }

    // -------------------------------------------------------------------------
    // E9a-MF4: Live JSON-RPC + RaviaRemoteDriver + RawClass + Validation
    // -------------------------------------------------------------------------

    [Fact]
    public async Task E9a_MF4_RpcInspectEffectiveStyle_LiveNodeRawClassValidationAndOverrides()
    {
        using var arena = new FrameArena();
        var page = new LiveInspectablePage();
        var scene = new ComponentScene<LiveInspectablePage>(page);
        scene.Host.AttachStyleProvider(M16FakeStyleProviders.Glass);
        scene.Host.FocusRingMode = FocusRingMode.KeyboardOnly;

        var renderer = new MockFrameRenderer();
        var metrics = new ViewportMetrics(800f, 600f, 1f, 800u, 600u);
        var controller = new FrameLoopController(scene, arena, renderer, metrics);
        _ = controller.StepIfDirty();

        // Simulate keyboard focus + hover on apply-btn
        scene.SetInteraction(new InteractionSnapshot(
            hoveredComponentId: scene.Host.RootId.Value,
            hoveredStableKey: LiveInspectablePage.ApplyBtnKey,
            focusedComponentId: scene.Host.RootId.Value,
            focusedStableKey: LiveInspectablePage.ApplyBtnKey,
            isKeyboardFocus: true));
        controller.MarkDirty();
        _ = controller.StepIfDirty();

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions(Port: 0, ApplicationTitle: "E9aTest"));

        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);

        // Apply a transient live style override so inspector surfaces it too!
        await driver.SetStyleOverrideAsync(UiTarget.ByKey("apply-btn"), "rounded-2xl");

        // 1. Live node inspection (Appearance is null -> fallback EffectiveColorScheme; RawClass hover: parsed + unknown token surfaced)
        DiagnosticsEffectiveStyleInspection? live = await driver.InspectEffectiveStyleAsync(
            UiTarget.ByKey("apply-btn"),
            scopeNames: ["editor"],
            variantName: "primary");

        Assert.NotNull(live);
        Assert.True(live!.HasLiveNode);
        Assert.Equal("Glass", live.DesignSystem.DesignSystemName);
        Assert.True(live.DesignSystem.InheritsSystem);
        Assert.True(live.DesignSystem.InheritsColorScheme);
        Assert.Equal(SystemColorScheme.Dark, live.DesignSystem.EffectiveColorScheme);
        Assert.Equal("Button", live.TargetName);
        Assert.True(live.ActiveConditions.HasFlag(StyleConditionFlags.Hover));
        Assert.True(live.ActiveConditions.HasFlag(StyleConditionFlags.Focus));
        Assert.NotNull(live.UnparsedRawClassTokens);
        Assert.Contains("unknown-custom-token", live.UnparsedRawClassTokens!);

        // LocalClass px-5 from RawClass wins padding-left; hover:bg-accent from RawClass wins background over GlobalBase hover!
        Assert.True(live.TryGetProperty("padding-left", out DiagnosticsStylePropertyEntry? pl));
        Assert.Equal(StyleOrigin.LocalClass, pl!.Winner!.Origin);
        Assert.Equal("20px", pl.Winner.FormattedValue);
        Assert.True(live.TryGetProperty("background", out DiagnosticsStylePropertyEntry? bg));
        Assert.Equal(StyleOrigin.LocalClass, bg!.Winner!.Origin);
        Assert.Equal(StyleConditionBucket.Hover, bg.Winner.State);

        // Live diagnostics.setStyleOverride rounded-2xl (20px) is surfaced
        Assert.True(live.TryGetProperty("border-top-left-radius", out DiagnosticsStylePropertyEntry? rad));
        Assert.Equal("20px", rad!.Winner!.FormattedValue);
        Assert.Equal("diagnostics.setStyleOverride", rad.Winner.SelectorText);

        // Keyboard focus under KeyboardOnly emits FocusRing safety adjustment
        Assert.Contains(live.SafetyAdjustments, static a => a.Kind == StyleSafetyAdjustmentKind.FocusRing);

        // 2. Disabled built-in primitive Button must NOT seed StyleConditionFlags.Disabled (runtime primitive code never passes Disabled, R4).
        DiagnosticsEffectiveStyleInspection? disabledReport = await driver.InspectEffectiveStyleAsync(UiTarget.ByKey("disabled-btn"));
        Assert.NotNull(disabledReport);
        Assert.Equal("Button", disabledReport!.TargetName);
        Assert.False(disabledReport.ActiveConditions.HasFlag(StyleConditionFlags.Disabled));

        // 3. Explicit query for missing target returns null
        DiagnosticsEffectiveStyleInspection? missing = await driver.InspectEffectiveStyleAsync(UiTarget.ByKey("does-not-exist"));
        Assert.Null(missing);

        // 4. Strict InvalidParams validation: mismatched Name+Id, Part+PublicClasses, unknown system, invalid Tailwind
        await Assert.ThrowsAsync<ArgumentException>(() => driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            TargetName = "Button",
            TargetId = 12345UL, // mismatch!
        }));

        await Assert.ThrowsAsync<ArgumentException>(() => driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            TargetName = "Acme/Meter",
            PartName = "fill",
            PublicClassNames = ["surface"], // invalid on part!
        }));

        await Assert.ThrowsAsync<ArgumentException>(() => driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            TargetName = "Button",
            DesignSystemName = "DoesNotExist",
        }));

        await Assert.ThrowsAsync<ArgumentException>(() => driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            TargetName = "Button",
            LocalClassTailwind = "not-a-valid-tailwind-token-xyz",
        }));

        // 5. Explicit qualified target + part query, explicit patches, and additional validation errors
        DiagnosticsEffectiveStyleInspection? meterFill = await driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            TargetName = "Acme/Meter",
            PartName = "fill",
            LocalStylePatch = new StyleOverridePatch { PaddingX = 12f },
            VisualDefaultsPatch = new StyleOverridePatch { BorderRadius = 4f },
        });
        Assert.NotNull(meterFill);
        Assert.Equal("Acme/Meter", meterFill!.TargetName);
        Assert.Equal("fill", meterFill.PartName);
        Assert.Equal(M16FakeStyleProviders.AcmeMeterTarget.Value, meterFill.TargetId);
        Assert.True(meterFill.TryGetProperty("padding-left", out DiagnosticsStylePropertyEntry? meterPl));
        Assert.Equal("12px", meterPl!.Winner!.FormattedValue);

        await Assert.ThrowsAsync<ArgumentException>(() => driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams()));
        await Assert.ThrowsAsync<ArgumentException>(() => driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            TargetName = "   ",
        }));
        await Assert.ThrowsAsync<ArgumentException>(() => driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            TargetName = "Button",
            ScopeNames = ["editor"],
            ScopeIds = [1UL, 2UL], // length mismatch
        }));
        await Assert.ThrowsAsync<ArgumentException>(() => driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            TargetName = "Button",
            DesignSystemName = "Glass",
            DesignSystemId = 999UL, // mismatch
        }));

        // 6. R1 regressions: bucket-grouped multi-token gradients, malformed/duplicate prefixes, bounds, and JsonException -> -32602
        DiagnosticsEffectiveStyleInspection? gradReport = await driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            TargetName = "Button",
            ActiveConditions = StyleConditionFlags.Hover,
            LocalClassTailwind = "bg-gradient-to-r from-accent to-surface hover:bg-gradient-to-l hover:from-surface hover:to-accent",
        });
        Assert.NotNull(gradReport);
        Assert.True(gradReport!.TryGetProperty("background-gradient", out DiagnosticsStylePropertyEntry? gradProp));
        Assert.Equal(StyleConditionBucket.Hover, gradProp!.Winner!.State);
        Assert.Contains("linear-gradient", gradProp.EffectiveValue, StringComparison.Ordinal);
        Assert.Single(gradProp.Discarded);

        await Assert.ThrowsAsync<ArgumentException>(() => driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            TargetName = "Button",
            LocalClassTailwind = ":px-5",
        }));
        await Assert.ThrowsAsync<ArgumentException>(() => driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            TargetName = "Button",
            LocalClassTailwind = "hover:",
        }));
        await Assert.ThrowsAsync<ArgumentException>(() => driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            TargetName = "Button",
            LocalClassTailwind = "hover:focus:px-5",
        }));
        await Assert.ThrowsAsync<ArgumentException>(() => driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            TargetName = "Button",
            LocalClassTailwind = "sm:lg:px-5",
        }));
        await Assert.ThrowsAsync<ArgumentException>(() => driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            TargetName = "Button",
            ScopeNames = Enumerable.Range(0, 65).Select(i => $"s{i}").ToArray(),
        }));
        await Assert.ThrowsAsync<ArgumentException>(() => driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            TargetName = "Button",
            PublicClassNames = Enumerable.Range(0, 65).Select(i => $"c{i}").ToArray(),
        }));
        await Assert.ThrowsAsync<ArgumentException>(() => driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            TargetName = "Button",
            LocalClassTailwind = string.Join(' ', Enumerable.Repeat("px-5", 257)),
        }));
        await Assert.ThrowsAsync<ArgumentException>(() => driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            TargetName = "Button",
            LocalClassTailwind = new string(' ', 8_193),
        }));
        await Assert.ThrowsAsync<ArgumentException>(() => driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            TargetName = "Button",
            LocalStylePatch = new StyleOverridePatch { TailwindClasses = new string(' ', 8_193) },
        }));
        await Assert.ThrowsAsync<ArgumentException>(() => driver.InspectEffectiveStyleAsync(new DiagnosticsInspectEffectiveStyleParams
        {
            TargetName = "Button",
            LocalStylePatch = new StyleOverridePatch { TailwindClasses = string.Join(' ', Enumerable.Repeat("px-5", 257)) },
        }));

        // Raw WebSocket JSON type mismatch returns JSON-RPC InvalidParams (-32602), not InternalError (-32603)
        using var ws = new System.Net.WebSockets.ClientWebSocket();
        await ws.ConnectAsync(agent.BoundEndpoint, CancellationToken.None);
        byte[] badReq = System.Text.Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":77,\"method\":\"diagnostics.inspectEffectiveStyle\",\"params\":{\"targetId\":\"not-a-ulong\"}}");
        await ws.SendAsync(badReq, System.Net.WebSockets.WebSocketMessageType.Text, true, CancellationToken.None);
        byte[] recvBuf = new byte[4096];
        System.Net.WebSockets.WebSocketReceiveResult wsRes = await ws.ReceiveAsync(recvBuf, CancellationToken.None);
        string rawResp = System.Text.Encoding.UTF8.GetString(recvBuf, 0, wsRes.Count);
        Assert.Contains("-32602", rawResp, StringComparison.Ordinal);
    }

    // -------------------------------------------------------------------------
    // E9a-MF5: T7 Zero-Overhead & 0 B Steady-State GC
    // -------------------------------------------------------------------------

    [Fact]
    public void E9a_MF5_DisabledAndIdleDiagnostics_ZeroInspectorWorkAndZeroBytesGc()
    {
        var countingDefault = new CountingDebugProvider(M16FakeStyleProviders.Default);
        var countingGlass = new CountingDebugProvider(M16FakeStyleProviders.Glass);
        IStyleProvider[] providers = [countingDefault, countingGlass];

        using var arena = new FrameArena();
        var page = new LiveInspectablePage();
        var scene = new ComponentScene<LiveInspectablePage>(page);
        scene.Host.AttachStyleProvider(countingDefault);

        var renderer = new MockFrameRenderer();
        var metrics = new ViewportMetrics(800f, 600f, 1f, 800u, 600u);
        var controller = new FrameLoopController(scene, arena, renderer, metrics);

        // Warm-up render & switches without diagnostics attached
        for (int i = 0; i < 6; i++)
        {
            scene.Host.SwitchStyleProvider(providers[i & 1]);
            controller.MarkDirty();
            _ = controller.StepIfDirty();
            ThemePalette pal = (i & 1) == 0 ? ThemePalettes.Light : ThemePalettes.Dark;
            controller.SwapThemePalette(in pal);
            _ = controller.StepIfDirty();
        }

        // 1. Diagnostics disabled (detached): 120 frames + system & palette switches -> 0 B GC & 0 debug metadata lookups
        long beforeDisabled = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            if ((i % 20) == 0)
            {
                scene.Host.SwitchStyleProvider(providers[(i / 20) & 1]);
                controller.MarkDirty();
            }
            else if ((i % 10) == 0)
            {
                ThemePalette pal = ((i / 10) & 1) == 0 ? ThemePalettes.Light : ThemePalettes.Dark;
                controller.SwapThemePalette(in pal);
            }

            _ = controller.StepIfDirty();
        }

        long disabledDelta = GC.GetAllocatedBytesForCurrentThread() - beforeDisabled;
        Assert.Equal(0L, disabledDelta);
        Assert.Equal(0, countingDefault.DebugMetadataCallCount);
        Assert.Equal(0, countingGlass.DebugMetadataCallCount);

        // 2. Diagnostics attached, idle (no inspector RPC issued): 120 frames -> 0 B GC & 0 debug metadata lookups
        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions(Port: 0, ApplicationTitle: "E9aZeroOverhead"));

        // Warm one frame after attach
        controller.MarkDirty();
        _ = controller.StepIfDirty();

        long beforeAttachedIdle = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            if ((i % 30) == 0)
            {
                scene.Host.SwitchStyleProvider(providers[(i / 30) & 1]);
                controller.MarkDirty();
            }

            _ = controller.StepIfDirty();
        }

        long attachedIdleDelta = GC.GetAllocatedBytesForCurrentThread() - beforeAttachedIdle;
        Assert.Equal(0L, attachedIdleDelta);
        Assert.Equal(0, countingDefault.DebugMetadataCallCount);
        Assert.Equal(0, countingGlass.DebugMetadataCallCount);
    }

    // -------------------------------------------------------------------------
    // E9a-MF6: LaneEShowcasePage Interactive Toggles & 0 B Steady-State GC
    // -------------------------------------------------------------------------

    [Fact]
    public void E9a_MF6_LaneEShowcasePage_InteractiveTogglesSyncAndZeroGcRender()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(M16FakeStyleProviders.Default);

        var page = new LaneEShowcasePage();
        ComponentId rootId = host.MountRoot(page);
        InteractionSnapshot empty = default;

        void RenderOnce()
        {
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(904f, 470f, 1f, in empty, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
            Assert.False(fb.Truncated);
            Assert.True(fb.NodeCount > 0u);
        }

        RenderOnce();
        Assert.Equal(0, page.SelectedSystemIndex); // Synced with host Default

        // Shell switches host to Glass -> LaneEShowcasePage syncs once to Glass
        host.AttachStyleProvider(M16FakeStyleProviders.Glass);
        RenderOnce();
        Assert.Equal(1, page.SelectedSystemIndex);

        // Local click selects Compact -> stays Compact on subsequent frames (host still Glass, must NOT clobber!)
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.SystemCompactKey));
        RenderOnce();
        Assert.Equal(2, page.SelectedSystemIndex);
        RenderOnce();
        Assert.Equal(2, page.SelectedSystemIndex);

        // Toggle Glass + editor + primary + px-5 + border-0+glass-none + Unstyled + StripDebug
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.SystemGlassKey));
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleEditorScopeKey));
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.TogglePrimaryVariantKey));
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.TogglePx5Key));
        RenderOnce();
        Assert.True(page.UseEditorScope);
        Assert.True(page.UsePrimaryVariant);
        Assert.True(page.UseLocalPx5);
        Assert.True(page.CachedLineCount > 0);

        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleClearInnerShadowKey));
        RenderOnce();
        Assert.True(page.UseClearInnerShadow);
        Assert.False(page.UseClearGlassAndBorder);

        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleClearGlassBorderKey));
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleUnstyledKey));
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleStripDebugKey));
        host.DispatchEvent(rootId, ElementNode.SimpleEventSlot, new UiEvent(UiEventKind.Click, stableKey: LaneEShowcasePage.ToggleReducedTranspCpuKey));
        RenderOnce();
        Assert.True(page.UseClearGlassAndBorder);
        Assert.True(page.UseUnstyled);
        Assert.True(page.StripDebugMetadata);

        // Warm steady-state render -> strictly 0 B GC!
        for (int i = 0; i < 4; i++)
        {
            host.MarkComponentDirty(rootId);
            RenderOnce();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            host.MarkComponentDirty(rootId);
            RenderOnce();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }
}
