using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host.MacOS.Bridge;
using Ravia.RichText;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.LaneDW1MobileImeAndBridgeTestsSupport;

namespace Ravia.Host.MacOS.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW1MobileImeAndBridgeTests
{
    [Fact]
    public async Task MacOsHaptics_MapsAllFeedbackKinds_RespectsHostGuards_AndShowcaseLayoutPassesVisualLinter()
    {
        // 1. Verify all 7 HapticFeedbackKind -> AppKit NSHapticFeedbackPattern mappings.
        Assert.Equal(MacOsHaptics.NsHapticFeedbackPatternAlignment, MacOsHaptics.MapPattern(HapticFeedbackKind.Selection));
        Assert.Equal(MacOsHaptics.NsHapticFeedbackPatternAlignment, MacOsHaptics.MapPattern(HapticFeedbackKind.ImpactLight));
        Assert.Equal(MacOsHaptics.NsHapticFeedbackPatternGeneric, MacOsHaptics.MapPattern(HapticFeedbackKind.ImpactMedium));
        Assert.Equal(MacOsHaptics.NsHapticFeedbackPatternLevelChange, MacOsHaptics.MapPattern(HapticFeedbackKind.ImpactHeavy));
        Assert.Equal(MacOsHaptics.NsHapticFeedbackPatternGeneric, MacOsHaptics.MapPattern(HapticFeedbackKind.Success));
        Assert.Equal(MacOsHaptics.NsHapticFeedbackPatternLevelChange, MacOsHaptics.MapPattern(HapticFeedbackKind.Warning));
        Assert.Equal(MacOsHaptics.NsHapticFeedbackPatternLevelChange, MacOsHaptics.MapPattern(HapticFeedbackKind.Error));

        // 2. Host handle & main-thread guards + performerOverride dispatch.
        int calls = 0;
        nint lastPattern = -1;
        nuint lastTime = 99;
        bool CapturePerformer(nint pattern, nuint perfTime)
        {
            calls++;
            lastPattern = pattern;
            lastTime = perfTime;
            return true;
        }

        var zeroHandleHaptics = new MacOsHaptics(new TestBridgeHostContext(appHandle: 0, isMainThread: true), CapturePerformer);
        Assert.False(zeroHandleHaptics.IsSupported);
        Assert.False(zeroHandleHaptics.Trigger(HapticFeedbackKind.Selection));
        Assert.Equal(0, calls);

        var bgThreadHaptics = new MacOsHaptics(new TestBridgeHostContext(appHandle: 1, isMainThread: false), CapturePerformer);
        Assert.True(bgThreadHaptics.IsSupported);
        Assert.False(bgThreadHaptics.Trigger(HapticFeedbackKind.Selection));
        Assert.Equal(0, calls);

        var activeHaptics = new MacOsHaptics(new TestBridgeHostContext(appHandle: 1, isMainThread: true), CapturePerformer);
        Assert.True(activeHaptics.IsSupported);
        Assert.True(activeHaptics.Trigger(HapticFeedbackKind.ImpactHeavy));
        Assert.Equal(1, calls);
        Assert.Equal(MacOsHaptics.NsHapticFeedbackPatternLevelChange, lastPattern);
        Assert.Equal(MacOsHaptics.NsHapticFeedbackPerformanceTimeDefault, lastTime);

        // 3. MacOsBridge.CreateDefault wires MacOsHaptics into IRaviaBridge.Haptics.
        IRaviaBridge zeroBridge = MacOsBridge.CreateDefault(new TestBridgeHostContext(appHandle: 0, isMainThread: true));
        try
        {
            Assert.False(zeroBridge.Haptics.IsSupported);
            Assert.False(zeroBridge.Haptics.Trigger(HapticFeedbackKind.Success));
        }
        finally
        {
            (zeroBridge as IDisposable)?.Dispose();
        }

        if (OperatingSystem.IsMacOS())
        {
            IRaviaBridge macBridge = MacOsBridge.CreateDefault(new TestBridgeHostContext(appHandle: 1, isMainThread: true));
            try
            {
                Assert.True(macBridge.Haptics.IsSupported);
            }
            finally
            {
                (macBridge as IDisposable)?.Dispose();
            }
        }

        // 4. VisualLinter + interactive verification of a mobile showcase combining Haptics, Notifications, <TextArea>, and lazy <RichTextEditor>.
        var fakeBridge = new InMemoryRaviaBridge();
        var showcase = new MobileD1ShowcaseVerificationView();
        using RaviaTestHost<MobileD1ShowcaseVerificationView> host = RaviaTestHost.Create(
            showcase,
            new RaviaTestHostOptions
            {
                LogicalWidth = 430f,
                LogicalHeight = 844f,
                DpiScale = 2f,
                InputModality = InputModality.Touch,
                Bridge = fakeBridge,
            });

        host.AssertNoVisualIssues();
        Assert.Null(showcase.LazyRichNotes);

        await showcase.TriggerHapticsAndNotificationAsync();
        _ = host.Pump();
        Assert.Equal(3, fakeBridge.Haptics.TriggerCount);
        Assert.Equal(HapticFeedbackKind.Success, fakeBridge.Haptics.LastTriggered);
        Assert.Single(fakeBridge.Notifications.Delivered);
        Assert.Equal("Ravia UI Showcase", fakeBridge.Notifications.Delivered[0].Title);

        showcase.ToggleRichNotes();
        _ = host.Pump();
        Assert.NotNull(showcase.LazyRichNotes);
        host.AssertNoVisualIssues();
        uint richScrollHint = ElementNode.NoneIndex;
        Assert.True(host.ComponentHost.TryGetActiveLayoutBox(
            showcase.RichEditorId,
            RichTextEditor.EditorScrollKey,
            ref richScrollHint,
            out LayoutBox showcaseScrollBox));
        Assert.True(showcaseScrollBox.Height >= 150f);
    }

    [Fact]
    public void ZeroGcGate_MobileMultilineTextArea_RichTextEditorSteadyStateImeSync_AndMacOsHaptics_AllocateZeroBytes()
    {
        // 1. Steady-state focused <RichTextEditor> render + OnAfterRender + NativeTextInputOverlayCoordinator.Sync() == 0 B GC.
        RichDocument richDoc = RichDocument.FromMarkdown("**Zero-GC** mobile *IME* steady-state sync");
        var richRoot = new MobileRichEditorRoot(richDoc);
        var richScene = new ComponentScene<MobileRichEditorRoot>(richRoot, ThemePalettes.Dark);
        using var richArena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new GpuLayoutRenderer(gpu);
        var richController = new FrameLoopController(richScene, richArena, renderer, ViewportMetrics.FromLogical(420f, 640f, 2f, initialModality: InputModality.Touch));
        using var richOverlayHost = new InMemoryTextInputOverlayHost();
        using var richCoordinator = new NativeTextInputOverlayCoordinator(richController, richOverlayHost);

        _ = richController.StepIfDirty();
        LayoutBox editorBodyBox = FindNodeBox(richArena, richRoot.EditorId.Value, RichTextEditor.EditorBodyKey);
        Click(richController, editorBodyBox.X + 20f, editorBodyBox.Y + 16f);
        for (int i = 0; i < 5; i++)
        {
            richRoot.ForceDirty();
            _ = richController.StepIfDirty();
            richCoordinator.Sync();
        }

        Assert.True(richOverlayHost.IsVisible);
        Assert.True(richCoordinator.IsImeProxy);

        long richBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            richRoot.ForceDirty();
            _ = richController.StepIfDirty();
            richCoordinator.Sync();
        }

        long richDelta = GC.GetAllocatedBytesForCurrentThread() - richBefore;
        Assert.Equal(0L, richDelta);

        // 2. Steady-state focused multi-line <TextArea> render + Sync() + UTF-8 HandleNativeTextChanged == 0 B GC.
        var areaRoot = new ZeroGcMultilineTextAreaComponent();
        var areaScene = new ComponentScene<ZeroGcMultilineTextAreaComponent>(areaRoot, ThemePalettes.Dark);
        using var areaArena = new FrameArena();
        var areaController = new FrameLoopController(areaScene, areaArena, renderer, ViewportMetrics.FromLogical(400f, 400f, 2f));
        using var areaOverlayHost = new InMemoryTextInputOverlayHost();
        using var areaCoordinator = new NativeTextInputOverlayCoordinator(areaController, areaOverlayHost);

        _ = areaController.StepIfDirty();
        Click(areaController, 80f, 40f);
        for (int i = 0; i < 5; i++)
        {
            _ = areaCoordinator.HandleNativeTextChanged((i & 1) == 0 ? "Alpha\nBeta"u8 : "Alpha\nGamma"u8, 10, 0);
            _ = areaController.StepIfDirty();
            areaCoordinator.Sync();
        }

        Assert.True(areaOverlayHost.IsVisible);
        Assert.True(areaOverlayHost.CurrentSpec.IsMultiline);

        long areaBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            _ = areaCoordinator.HandleNativeTextChanged((i & 1) == 0 ? "Alpha\nBeta"u8 : "Alpha\nGamma"u8, 10, 0);
            _ = areaController.StepIfDirty();
            areaCoordinator.Sync();
        }

        long areaDelta = GC.GetAllocatedBytesForCurrentThread() - areaBefore;
        Assert.Equal(0L, areaDelta);

        // 3. Zero-GC MacOsHaptics.Trigger hot path == 0 B GC.
        var haptics = new MacOsHaptics(
            new TestBridgeHostContext(appHandle: 1, isMainThread: true),
            static (pattern, perfTime) => pattern >= 0 && perfTime == 0);
        for (int i = 0; i < 5; i++)
        {
            _ = haptics.Trigger(HapticFeedbackKind.Selection);
        }

        long hapticsBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50; i++)
        {
            _ = haptics.Trigger(HapticFeedbackKind.Selection);
            _ = haptics.Trigger(HapticFeedbackKind.ImpactLight);
            _ = haptics.Trigger(HapticFeedbackKind.Success);
        }

        long hapticsDelta = GC.GetAllocatedBytesForCurrentThread() - hapticsBefore;
        Assert.Equal(0L, hapticsDelta);
    }

    private sealed class ZeroGcMultilineTextAreaComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(400f), Padding = Edges.All(12f) }, selfId.Value, 1u);
            _ = b.TextArea(
                Style.Default with { Width = Dimension.Px(320f), Padding = Edges.All(8f), BorderWidth = 1f },
                placeholderUtf8: "Zero-GC multiline..."u8,
                rows: 4,
                componentId: selfId.Value,
                stableKey: 10u,
                eventSlotId: 1);
            b.CloseCol();
        }
    }

    private sealed class MobileD1ShowcaseVerificationView : RaviaComponent
    {
        private bool _showRich;

        public RichDocument? LazyRichNotes { get; private set; }
        public ComponentId RichEditorId { get; private set; }

        public async Task TriggerHapticsAndNotificationAsync()
        {
            _ = Bridge.Haptics.Trigger(HapticFeedbackKind.Selection);
            _ = Bridge.Haptics.Trigger(HapticFeedbackKind.ImpactLight);
            _ = Bridge.Haptics.Trigger(HapticFeedbackKind.Success);
            _ = await Bridge.Notifications.RequestPermissionAsync();
            _ = await Bridge.Notifications.ShowAsync(new NotificationRequest(
                Id: "m2c-1",
                Title: "Ravia UI Showcase",
                Body: "Local notification from D1 test."));
            StateHasChanged();
        }

        public void ToggleRichNotes()
        {
            _showRich = !_showRich;
            LazyRichNotes ??= RichDocument.FromMarkdown("**Rich Notes** — mobile soft-keyboard IME ready.");
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(
                Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Percent(100f),
                    Padding = Edges.All(16f),
                    GapRow = 12f,
                    Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
                },
                selfId.Value,
                1u);

            b.OpenRow(Style.Default with { FlexWrap = FlexWrap.Wrap, GapColumn = 8f, GapRow = 8f }, selfId.Value, 2u);
            EmitTouchButton(ref b, selfId.Value, 10u, 1, "Tick"u8, "Tick");
            EmitTouchButton(ref b, selfId.Value, 12u, 2, "Light"u8, "Light");
            EmitTouchButton(ref b, selfId.Value, 14u, 3, "Success"u8, "Success");
            EmitTouchButton(ref b, selfId.Value, 16u, 4, "Notify"u8, "Notify");
            EmitTouchButton(ref b, selfId.Value, 18u, 5, "Rich Notes"u8, "Rich Notes");
            b.CloseRow();

            uint areaNode = b.TextArea(
                Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    Padding = Edges.All(8f),
                    BorderWidth = 1f,
                    Background = ColorToken.FromTheme(ThemeColorId.Surface),
                },
                placeholderUtf8: "Multi-line notes..."u8,
                rows: 3,
                componentId: selfId.Value,
                stableKey: 20u,
                eventSlotId: 6);
            b.SetAccessibilityLabel(areaNode, selfId.Value, 20u, "Multi-line notes");

            if (_showRich && LazyRichNotes is not null)
            {
                if (!b.TryGetChild(selfId, 30u, 0u, out RichTextEditor? editor, out ComponentId editorId))
                {
                    editor = new RichTextEditor
                    {
                        Document = LazyRichNotes,
                        ToolbarMode = RichTextToolbarMode.Minimal,
                        Style = StyleOverride.Empty
                            .WithWidth(Dimension.Percent(100f))
                            .WithHeight(Dimension.Px(224f)),
                    };
                    editorId = b.MountChild(selfId, 30u, 0u, editor);
                }

                RichEditorId = editorId;
                b.RenderChild(editor, editorId, paramsChanged: false, forceRender: true);
            }

            b.Box(
                Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    FlexGrow = 1f,
                    FlexShrink = 1f,
                    FlexBasis = Dimension.Px(0f),
                    Background = ColorToken.FromTheme(ThemeColorId.Surface),
                },
                selfId.Value,
                40u);

            b.CloseCol();
        }

        private static void EmitTouchButton(
            scoped ref FrameBuilder b,
            uint compId,
            uint key,
            ushort slotId,
            ReadOnlySpan<byte> labelUtf8,
            string ariaLabel)
        {
            uint btnIdx = b.OpenButton(
                FrameBuilder.ButtonDefaultStyle with
                {
                    MinWidth = Dimension.Px(56f),
                    Height = Dimension.Px(44f),
                    Padding = Edges.Symmetric(vertical: 10f, horizontal: 12f),
                    BorderRadius = Corners.All(8f),
                    Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                },
                compId,
                key,
                eventSlotId: slotId);
            b.SetAccessibilityLabel(btnIdx, compId, key, ariaLabel);
            b.Text(
                Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) },
                labelUtf8,
                compId,
                key + 1u);
            b.CloseButton();
        }
    }

    private sealed class TestBridgeHostContext(nint appHandle, bool isMainThread) : IBridgeHostContext
    {
        public bool IsMainThread => isMainThread;
        public nint ApplicationHandle => appHandle;
        public nint WindowHandle => appHandle;
        public nint ViewHandle => appHandle;
        public string ApplicationTitle => "LaneDW1Test";
        public CancellationToken ShutdownToken => CancellationToken.None;
        public void GetLogicalContentSize(out float width, out float height) { width = 430f; height = 844f; }
        public void PostMainThreadAction(Action action) => action();
        public bool TryPostMainThreadAction(Action action) { action(); return true; }
        public void RequestClose() { }
    }
}
