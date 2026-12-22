using System.Xml.Linq;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests.Mobile;

public sealed class MobileScrollPhysicsAndTouchTests
{
    [Fact]
    public void TouchRecognizer_TapFiresClick_DragCancelsPressAndLaunchesFling()
    {
        var root = new ScrollableListComponent();
        var scene = new ComponentScene<ScrollableListComponent>(root);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new LayoutRenderer(gpu);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(360f, 300f, 2f));
        using var overlayHost = new InMemoryTextInputOverlayHost();
        using var coordinator = new NativeTextInputOverlayCoordinator(controller, overlayHost);
        var recognizer = new TouchScrollGestureRecognizer(controller, coordinator);

        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        // 1. Tap below 8pt slop on button #0 (y=20) fires Click!
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, 60f, 20f, 1.00)));
        // Sub-slop move on the same hovered button must not force a spurious redraw.
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 62f, 23f, 1.02));
        Assert.False(recognizer.IsDragging);
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, 62f, 23f, 1.04)));
        Assert.Equal(1, root.ClickCount);

        // 2. Drag past 8pt slop starting on button #0 cancels press (NO spurious Click!) and launches scroll fling.
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 2, 60f, 200f, 2.00)));
        // Secondary finger ignored cleanly.
        Assert.False(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 99, 120f, 200f, 2.01)));
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 2, 60f, 170f, 2.016)));
        Assert.True(recognizer.IsDragging);
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 2, 60f, 120f, 2.032)));
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 2, 60f, 120f, 2.048)));
        Assert.Equal(1, root.ClickCount); // Still 1 — drag canceled click!
        Assert.True(controller.HasActiveAnimations);

        // Step fling animation until settled at 0.0% idle CPU.
        for (int i = 0; i < 300 && controller.HasActiveAnimations; i++)
        {
            _ = controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        Assert.False(controller.HasActiveAnimations);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(0, out _, out float offsetY, out _, out _, out _, out _));
        Assert.True(offsetY > 80f);

        // 3. Touch Cancel & Reset clear state cleanly.
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 3, 60f, 20f, 3.00)));
        Assert.True(recognizer.HasActivePointer);
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Cancel, 3, 60f, 20f, 3.01)));
        Assert.False(recognizer.HasActivePointer);
        Assert.Equal(1, root.ClickCount);
    }

    [Fact]
    public void ScrollPhysics_AndroidStrictlyClamps_AppleRubberBandsAndSnapsBackToIdle()
    {
        var root = new ScrollableListComponent();
        var scene = new ComponentScene<ScrollableListComponent>(root);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new LayoutRenderer(gpu);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(360f, 300f, 2f));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        // Android profile: pulling down past top (offset 0) MUST clamp strictly at 0 during drag and fling.
        scene.SetScrollPhysicsProfile(ScrollPhysicsProfile.AndroidSplineFling);
        Assert.Equal(ScrollPhysicsProfile.AndroidSplineFling, scene.Host.ScrollPhysicsProfile);

        var dragPastTop = new PointerInputEvent(PointerEventKind.Scroll, 60f, 100f, scrollDeltaY: 80f, scrollPhase: ScrollPhase.Began, precise: true);
        _ = controller.HandlePointerEvent(in dragPastTop);
        _ = scene.Host.ScrollStates.TryGetMetrics(0, out _, out float androidDragY, out _, out _, out _, out _);
        Assert.Equal(0f, androidDragY);

        // Android downward fling moves into content, then upward fling back past 0 clamps strictly >= 0.
        Assert.True(controller.HandleTouchFling(60f, 100f, 0f, 2500f));
        for (int i = 0; i < 180 && controller.HasActiveAnimations; i++)
        {
            _ = controller.TickAnimations(1f / 60f);
            _ = scene.Host.ScrollStates.TryGetMetrics(0, out _, out float curY, out _, out float vpH, out _, out float contentH);
            Assert.InRange(curY, 0f, MathF.Max(0f, contentH - vpH));
        }

        Assert.False(controller.HasActiveAnimations);

        // Apple profile: pulling down past top rubber-bands into negative overscroll, then springs cleanly back to 0.
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 1u, 0f, 0f, scene.Host);
        scene.SetScrollPhysicsProfile(ScrollPhysicsProfile.AppleRubberBand);
        var applePull = new PointerInputEvent(PointerEventKind.Scroll, 60f, 100f, scrollDeltaY: 80f, scrollPhase: ScrollPhase.Began, precise: true);
        Assert.True(controller.HandlePointerEvent(in applePull));
        _ = scene.Host.ScrollStates.TryGetMetrics(0, out _, out float rubberY, out _, out _, out _, out _);
        Assert.True(rubberY < -10f);

        var appleRelease = new PointerInputEvent(PointerEventKind.Scroll, 60f, 100f, scrollDeltaY: 0f, scrollPhase: ScrollPhase.Ended, precise: true);
        Assert.True(controller.HandlePointerEvent(in appleRelease));
        Assert.True(controller.HasActiveAnimations);

        for (int i = 0; i < 240 && controller.HasActiveAnimations; i++)
        {
            _ = controller.TickAnimations(1f / 60f);
        }

        Assert.False(controller.HasActiveAnimations);
        _ = scene.Host.ScrollStates.TryGetMetrics(0, out _, out float settledY, out _, out _, out _, out _);
        Assert.Equal(0f, settledY, precision: 2);
    }

    [Fact]
    public void MobileAccessibilityProjection_And_MobileBridgeMapping_CoverAllPaths()
    {
        var root = new ScrollableListComponent();
        var scene = new ComponentScene<ScrollableListComponent>(root);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new LayoutRenderer(gpu);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(360f, 300f, 2.5f));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        var proj = new MobileAccessibilityProjection();
        Assert.False(proj.IsActive);
        AccessibilityTree tree1 = proj.GetOrRefreshTree(controller);
        Assert.True(proj.IsActive);
        Assert.Same(tree1, proj.GetOrRefreshTree(controller)); // cached by AccessibilityVersion
        Assert.True(proj.MappedVirtualIdCount >= 1);

        int vid = proj.GetOrAssignVirtualId(tree1.Nodes[1].StableId);
        Assert.True(proj.TryFindNodeByVirtualId(tree1, vid, out int foundIdx));
        Assert.Equal(1, foundIdx);
        Assert.False(proj.TryFindNodeByVirtualId(tree1, 99999, out _));

        MobileAccessibilityPixelRect rect = MobileAccessibilityProjection.ToPhysicalScreenRect(in tree1.Nodes[1], 2.5f, 10, 20);
        Assert.True(rect.Right >= rect.Left && rect.Bottom >= rect.Top);
        Assert.True(MobileAccessibilityProjection.HitTestNode(tree1, 40f, 20f) >= 0);

        proj.Reset();
        Assert.False(proj.IsActive);
        Assert.Equal(0, proj.MappedVirtualIdCount);

        // MobileBridgeMapping: all 7 HapticFeedbackKind values
        foreach (HapticFeedbackKind kind in Enum.GetValues<HapticFeedbackKind>())
        {
            MobileHapticDescriptor desc = MobileBridgeMapping.MapHaptic(kind);
            Assert.True(Enum.IsDefined(desc.Channel));
        }

        Assert.Equal(MobileHapticChannel.Selection, MobileBridgeMapping.MapHaptic(HapticFeedbackKind.Selection).Channel);
        Assert.Equal(MobileHapticChannel.Notification, MobileBridgeMapping.MapHaptic(HapticFeedbackKind.Success).Channel);
        Assert.True(MobileBridgeMapping.MapHaptic(HapticFeedbackKind.Error).FallbackUseLongPress);

        // Collision-free composite SecureStore keys
        string k1 = MobileBridgeMapping.BuildSecureStoreKey("a:b", "c");
        string k2 = MobileBridgeMapping.BuildSecureStoreKey("a", "b:c");
        Assert.NotEqual(k1, k2);

        // File filter normalization
        string[] exts = MobileBridgeMapping.NormalizeFileExtensions([
            new FileFilter("Images", ["PNG", ".jpg", "png", "*"]),
            new FileFilter("Docs", ["txt"]),
        ]);
        Assert.Equal([".png", ".jpg", ".txt"], exts);
        Assert.Empty(MobileBridgeMapping.NormalizeFileExtensions(null));

        // Share request validation
        Assert.False(MobileBridgeMapping.ValidateShareRequest(default, out string? err1));
        Assert.NotNull(err1);
        Assert.False(MobileBridgeMapping.ValidateShareRequest(new ShareRequest(Url: new Uri("/rel", UriKind.Relative)), out string? err2));
        Assert.NotNull(err2);
        Assert.True(MobileBridgeMapping.ValidateShareRequest(new ShareRequest(Text: "Hello"), out string? err3));
        Assert.Null(err3);

        // Clipboard UTF-8 write helper
        Span<byte> buf = stackalloc byte[8];
        Assert.False(MobileBridgeMapping.TryWriteClipboardUtf8(null, buf, out int w0));
        Assert.Equal(0, w0);
        Assert.True(MobileBridgeMapping.TryWriteClipboardUtf8("hello", buf, out int w1));
        Assert.Equal(5, w1);
        Assert.False(MobileBridgeMapping.TryWriteClipboardUtf8("too-long-for-buffer", buf, out int w2));
        Assert.Equal(0, w2);
    }

    [Fact]
    public void MobileContracts_DefaultSceneMethods_SpecEquality_TouchEdgeCases_AndA11yPruning()
    {
        // 1. NativeTextInputOverlaySpec equality, GetHashCode, operators, and layout epsilon
        var textColor = ThemePalettes.Light.GetColor(ThemeColorId.TextPrimary);
        var phColor = ThemePalettes.Light.GetColor(ThemeColorId.TextMuted);
        var specA = new NativeTextInputOverlaySpec(true, 1u, 10u, 12f, 24f, 200f, 36f, 14f, 400, false, false, 0, 0, 1u, textColor, phColor);
        var specB = new NativeTextInputOverlaySpec(true, 1u, 10u, 12f, 24f, 200f, 36f, 14f, 400, false, false, 0, 0, 1u, textColor, phColor);
        var specC = new NativeTextInputOverlaySpec(true, 1u, 10u, 12.5f, 24f, 200f, 36f, 14f, 400, false, false, 0, 0, 2u, textColor, phColor);
        Assert.True(specA == specB);
        Assert.False(specA != specB);
        Assert.True(specA.Equals((object)specB));
        Assert.False(specA.Equals("not-a-spec"));
        Assert.Equal(specA.GetHashCode(), specB.GetHashCode());
        Assert.True(specA != specC);
        Assert.False(specA.MatchesTargetAndLayout(in specC));

        // 2. IRaviaScene default mobile & accessibility methods on a minimal scene implementation
        IRaviaScene minimal = new MinimalScene();
        using var arena = new FrameArena();
        SceneInvalidation inv = default;
        Assert.False(minimal.OnPointerCancel(ref inv));
        Assert.False(minimal.OnTouchFling(10f, 10f, 0f, 100f, arena, ref inv));
        minimal.OnLifecycleChanged(AppLifecycleState.Background, ref inv);
        minimal.OnMemoryPressure(MemoryPressureLevel.Critical, ref inv);
        minimal.TrimImageCache(aggressive: true);
        minimal.SetUseNativeTextInputOverlay(true);
        minimal.SetSuppressNativeOverlayActivation(true, ref inv);
        minimal.SetActiveNativeOverlayTarget(1u, 10u, ref inv);
        minimal.SetScrollPhysicsProfile(ScrollPhysicsProfile.AndroidSplineFling);
        ThemePalette lightPalette = ThemePalettes.Light;
        Assert.False(minimal.TryGetNativeTextInputOverlaySpec(in lightPalette, out _));
        Assert.False(minimal.TryGetFocusedTextInputTextAndPlaceholder(out string emptyText, out string? emptyPh));
        Assert.Equal(string.Empty, emptyText);
        Assert.Null(emptyPh);
        Assert.False(minimal.OnNativeOverlayEdit(1u, 10u, "hi"u8, 2, 0, out uint rev, ref inv));
        Assert.Equal(0u, rev);
        Assert.False(minimal.OnNativeOverlayBlur(1u, 10u, ref inv));
        Assert.False(minimal.OnNativeOverlaySubmit(1u, 10u, ref inv));
        Assert.Same(AccessibilityTree.Empty, minimal.BuildAccessibilityTree(arena, 1u));
        minimal.GetFocusedAccessibilityTarget(out uint fc, out uint fk);
        Assert.Equal(0u, fc);
        Assert.Equal(0u, fk);
        Assert.False(minimal.OnAccessibilityPress(1u, 1u, 1, arena, ref inv));
        Assert.False(minimal.OnAccessibilityFocus(1u, 1u, arena, ref inv));
        Assert.False(minimal.OnAccessibilitySetValue(1u, 1u, "x", arena, ref inv));
        Assert.False(minimal.OnAccessibilitySetSelectedTextRange(1u, 1u, 0, 0, arena, ref inv));
        Assert.False(minimal.TickAnimations(0.016f, ref inv));
        Assert.False(minimal.HasPendingPostLayoutSettle);
        minimal.OnAfterRender(arena);
        minimal.AttachWakeup(null);
        minimal.DetachWakeup();

        // 3. TouchScrollGestureRecognizer Reset (idle + active), Cancel mid-drag, mismatched pointer IDs
        var root = new ScrollableListComponent();
        var scene = new ComponentScene<ScrollableListComponent>(root);
        using var gpu = new RaviaGpuContext();
        var renderer = new LayoutRenderer(gpu);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(360f, 300f, 2f));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        var recognizer = new TouchScrollGestureRecognizer(controller);

        recognizer.Reset(); // idle no-op
        Assert.False(recognizer.ProcessTouch(new TouchInputEvent((TouchEventKind)99, 1, 0f, 0f, 0.0)));
        Assert.False(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 10f, 10f, 0.1)));
        Assert.False(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, 10f, 10f, 0.2)));
        Assert.False(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Cancel, 1, 10f, 10f, 0.3)));

        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 5, 60f, 150f, 1.0));
        Assert.False(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 99, 60f, 120f, 1.01)));
        Assert.False(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 99, 60f, 120f, 1.02)));
        Assert.False(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Cancel, 99, 60f, 120f, 1.03)));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 5, 60f, 110f, 1.04));
        Assert.True(recognizer.IsDragging);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Cancel, 5, 60f, 110f, 1.05));
        Assert.False(recognizer.HasActivePointer);
        Assert.False(recognizer.IsDragging);

        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 6, 60f, 150f, 2.0));
        Assert.True(recognizer.HasActivePointer);
        recognizer.Reset();
        Assert.False(recognizer.HasActivePointer);

        // 4. Apple rubber-band fling overshoot + NaN velocity rejection
        Assert.False(controller.HandleTouchFling(60f, 100f, float.NaN, float.PositiveInfinity));
        Assert.False(controller.HandleTouchFling(60f, 100f, 0f, 0f));
        scene.SetScrollPhysicsProfile(ScrollPhysicsProfile.AppleRubberBand);
        Assert.True(controller.HandleTouchFling(60f, 100f, 0f, -2000f));
        for (int i = 0; i < 240 && controller.HasActiveAnimations; i++)
        {
            _ = controller.TickAnimations(1f / 60f);
        }

        Assert.False(controller.HasActiveAnimations);

        // 5. MobileAccessibilityProjection edge cases (stableId 0, invalid dpiScale, stale ID pruning, empty tree)
        var proj = new MobileAccessibilityProjection();
        Assert.Equal(0, proj.GetOrAssignVirtualId(0UL));
        int extraVid = proj.GetOrAssignVirtualId(0xDEAD_BEEFUL);
        Assert.True(extraVid > 0);
        _ = proj.GetOrRefreshTree(controller); // prunes stale 0xDEAD_BEEF id
        Assert.False(proj.TryFindNodeByVirtualId(proj.GetOrRefreshTree(controller), extraVid, out _));
        MobileAccessibilityPixelRect fallbackRect = MobileAccessibilityProjection.ToPhysicalScreenRect(
            in proj.GetOrRefreshTree(controller).Nodes[0],
            dpiScale: -1f);
        Assert.True(fallbackRect.Right >= fallbackRect.Left);
    }

    [Fact]
    public void ScrollView_ScrollToEndKey_AutoScrollsToExactBottomOnNewMessage()
    {
        var root = new ScrollableListComponent();
        var scene = new ComponentScene<ScrollableListComponent>(root);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new LayoutRenderer(gpu);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(360f, 300f, 2f));

        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(0, out _, out float initialY, out _, out float vpH, out _, out float contentH));
        Assert.Equal(0f, initialY);
        Assert.True(contentH > vpH + 100f);

        // Append a new message and bump ScrollToEndKey -> single StepIfDirty converges to exact bottom!
        root.AppendItemAndScrollToEnd();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(0, out _, out float bottomY, out _, out float vpH2, out _, out float contentH2));
        Assert.Equal(MathF.Max(0f, contentH2 - vpH2), bottomY, precision: 2);
        Assert.False(scene.Host.ScrollStates.HasPendingScrollToEnd);
    }

    [Fact]
    public void ScrollView_FlexColReverse_StartsAnchoredAtBottom_AndPinsOnNewMessagesAndKeyboardResize()
    {
        var root = new ReverseChatComponent(initialCount: 20);
        var scene = new ComponentScene<ReverseChatComponent>(root);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new LayoutRenderer(gpu);
        ViewportMetrics baseMetrics = ViewportMetrics.FromLogical(360f, 320f, 2f);
        var controller = new FrameLoopController(scene, arena, renderer, baseMetrics);

        // 1. Initial mount: flex-col-reverse anchors directly at the bottom on Frame 1 without ScrollToEndKey.
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(
            scene.RootId,
            1u,
            out _,
            out float initialY,
            out _,
            out float vpH1,
            out _,
            out float contentH1));
        float expectedMax1 = MathF.Max(0f, contentH1 - vpH1);
        Assert.True(expectedMax1 > 100f);
        Assert.Equal(expectedMax1, initialY, precision: 2);

        // Child 0 (newest message) sits visibly near the bottom edge of the viewport.
        LayoutBox newestBox1 = arena.ActiveLayoutBoxes[(int)root.NewestItemNodeIndex];
        Assert.True(newestBox1.Y >= 0f && newestBox1.Y + newestBox1.Height <= vpH1 + 1f);

        // 2. New message inserted at index 0 while pinned at bottom -> auto-tracks new bottom on single frame.
        root.PrependNewMessage();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(
            scene.RootId,
            1u,
            out _,
            out float afterMsgY,
            out _,
            out float vpH2,
            out _,
            out float contentH2));
        Assert.True(contentH2 > contentH1 + 20f);
        Assert.Equal(MathF.Max(0f, contentH2 - vpH2), afterMsgY, precision: 2);

        // 3. Mobile keyboard opens (shrinks viewport by 120px) -> stays glued right above keyboard.
        FrameStepResult kbOpen = controller.HandleSafeAreaChanged(new SafeAreaInsets(0f, 0f, 0f, 0f, KeyboardBottom: 120f));
        Assert.Equal(FrameStepKind.FullRender, kbOpen.Kind);
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(
            scene.RootId,
            1u,
            out _,
            out float kbOpenY,
            out _,
            out float vpH3,
            out _,
            out float contentH3));
        Assert.Equal(vpH2 - 120f, vpH3, precision: 1);
        Assert.Equal(MathF.Max(0f, contentH3 - vpH3), kbOpenY, precision: 2);

        // 4. Mobile keyboard closes -> returns cleanly to full-viewport bottom.
        FrameStepResult kbClose = controller.HandleSafeAreaChanged(SafeAreaInsets.Zero);
        Assert.Equal(FrameStepKind.FullRender, kbClose.Kind);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(
            scene.RootId,
            1u,
            out _,
            out float kbCloseY,
            out _,
            out float vpH4,
            out _,
            out float contentH4));
        Assert.Equal(vpH2, vpH4, precision: 1);
        Assert.Equal(MathF.Max(0f, contentH4 - vpH4), kbCloseY, precision: 2);
    }

    [Fact]
    public void ScrollView_FlexColReverse_PreservesReadingPosition_WhenScrolledUpAndNewMessageArrives()
    {
        var root = new ReverseChatComponent(initialCount: 20);
        var scene = new ComponentScene<ReverseChatComponent>(root);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new LayoutRenderer(gpu);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(360f, 320f, 2f));

        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, 1u, out _, out float bottomY, out _, out float vpH, out _, out float contentH));
        Assert.Equal(contentH - vpH, bottomY, precision: 2);

        // Scroll UP into older history by 240px.
        float readingOffset = MathF.Max(0f, bottomY - 240f);
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 1u, 0f, readingOffset, scene.Host);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        float olderItemYBefore = arena.ActiveLayoutBoxes[(int)root.OldestItemNodeIndex].Y;

        // New message arrives at bottom (index 0) -> reading position must NOT jump!
        root.PrependNewMessage();
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, 1u, out _, out float offsetAfterMsg, out _, out _, out _, out float contentHAfter));
        Assert.True(contentHAfter > contentH + 20f);
        Assert.Equal(readingOffset, offsetAfterMsg, precision: 2);
        Assert.Equal(olderItemYBefore, arena.ActiveLayoutBoxes[(int)root.OldestItemNodeIndex].Y, precision: 2);

        // Keyboard opens while scrolled up -> shifts offset by +100px to keep bottom visible edge above keyboard.
        _ = controller.HandleSafeAreaChanged(new SafeAreaInsets(0f, 0f, 0f, 0f, KeyboardBottom: 100f));
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, 1u, out _, out float offsetKbOpen, out _, out _, out _, out _));
        Assert.Equal(readingOffset + 100f, offsetKbOpen, precision: 2);

        // Keyboard closes -> returns to exact prior reading offset.
        _ = controller.HandleSafeAreaChanged(SafeAreaInsets.Zero);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, 1u, out _, out float offsetKbClose, out _, out _, out _, out _));
        Assert.Equal(readingOffset, offsetKbClose, precision: 2);

        // Explicit ScrollToEndKey still snaps straight back to bottom when user sends a message from history.
        root.PrependNewMessage(bumpScrollToEnd: true);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, 1u, out _, out float snappedY, out _, out float vpHFinal, out _, out float contentHFinal));
        Assert.Equal(contentHFinal - vpHFinal, snappedY, precision: 2);
    }

    [Fact]
    public void ScrollView_FlexColReverse_AppleRubberBand_AndroidFling_DynamicToggle_AndZeroGc()
    {
        var root = new ReverseChatComponent(initialCount: 20);
        var scene = new ComponentScene<ReverseChatComponent>(root);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var renderer = new LayoutRenderer(gpu);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(360f, 320f, 2f));

        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, 1u, out _, out float maxY, out _, out _, out _, out _));

        // 1. AppleRubberBand: pulling past bottom overscrolls > maxY, then snaps back to maxY cleanly.
        scene.SetScrollPhysicsProfile(ScrollPhysicsProfile.AppleRubberBand);
        _ = scene.Host.ScrollStates.ApplyWheelDelta(scene.RootId.Value, 1u, 0f, -80f, ScrollPhase.Began, precise: true, scene.Host, out _);
        _ = scene.Host.ScrollStates.ApplyWheelDelta(scene.RootId.Value, 1u, 0f, -80f, ScrollPhase.Changed, precise: true, scene.Host, out _);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, 1u, out _, out float overscrolledY, out _, out _, out _, out _));
        Assert.True(overscrolledY > maxY + 5f);

        _ = scene.Host.ScrollStates.ApplyWheelDelta(scene.RootId.Value, 1u, 0f, 0f, ScrollPhase.Ended, precise: true, scene.Host, out _);
        Assert.True(controller.HasActiveAnimations);
        for (int i = 0; i < 180 && controller.HasActiveAnimations; i++)
        {
            _ = controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        Assert.False(controller.HasActiveAnimations);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, 1u, out _, out float snappedBackY, out _, out _, out _, out _));
        Assert.Equal(maxY, snappedBackY, precision: 1);

        // 2. AndroidSplineFling: flinging down past bottom clamps strictly at maxY without overscroll.
        scene.SetScrollPhysicsProfile(ScrollPhysicsProfile.AndroidSplineFling);
        _ = scene.Host.ScrollStates.ApplyWheelDelta(scene.RootId.Value, 1u, 0f, -120f, ScrollPhase.Changed, precise: true, scene.Host, out _);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, 1u, out _, out float clampedAndroidY, out _, out _, out _, out _));
        Assert.Equal(maxY, clampedAndroidY, precision: 2);
        _ = scene.Host.ScrollStates.ApplyWheelDelta(scene.RootId.Value, 1u, 0f, 0f, ScrollPhase.Ended, precise: true, scene.Host, out _);

        // Fling upward into history on Android -> decreases OffsetY cleanly and settles.
        Assert.True(controller.HandleTouchFling(100f, 160f, 0f, -1200f));
        for (int i = 0; i < 180 && controller.HasActiveAnimations; i++)
        {
            _ = controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        Assert.False(controller.HasActiveAnimations);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, 1u, out _, out float androidHistoryY, out _, out _, out _, out _));
        Assert.True(androidHistoryY < maxY - 50f);

        // 3. Dynamic toggle flex-col -> flex-col-reverse re-anchors cleanly at bottom.
        root.SetReverse(false);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 1u, 0f, 0f, scene.Host);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        root.SetReverse(true);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, 1u, out _, out float reAnchoredY, out _, out float vpHNow, out _, out float contentHNow));
        Assert.Equal(contentHNow - vpHNow, reAnchoredY, precision: 2);

        // 4. Steady-state zero-GC gate: wheel scroll + full layout/render step allocates 0 B on managed heap.
        _ = scene.Host.ScrollStates.ApplyWheelDelta(scene.RootId.Value, 1u, 0f, 12f, ScrollPhase.None, precise: true, scene.Host, out _);
        _ = controller.StepIfDirty();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            _ = scene.Host.ScrollStates.ApplyWheelDelta(scene.RootId.Value, 1u, 0f, 6f, ScrollPhase.None, precise: true, scene.Host, out _);
            _ = controller.StepIfDirty();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }

    [Fact]
    public void TouchDown_DuringActiveFling_StopsScrollImmediately_SuppressesClick_AndResumesDrag()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var root = new ScrollableListComponent();
        var scene = new ComponentScene<ScrollableListComponent>(root);
        var renderer = new LayoutRenderer(gpu);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(360f, 300f, 2f));
        var recognizer = new TouchScrollGestureRecognizer(controller);

        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        // 1. Launch an active fling and step a couple frames so it is visibly coasting.
        Assert.True(controller.HandleTouchFling(100f, 120f, 0f, 1800f));
        Assert.True(controller.HasActiveAnimations);
        _ = controller.TickAnimations(1f / 60f);
        _ = controller.StepIfDirty();
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, 1u, out _, out float coastingY, out _, out _, out _, out _));
        Assert.True(coastingY > 10f);

        // Compute a logical Y guaranteed to land on the center of a clickable row button (44pt height + 8pt gap = 52pt pitch).
        float buttonCenterY = (MathF.Floor((120f + coastingY) / 52f) * 52f) + 22f - coastingY;

        // 2. Touch down on the coasting ScrollView -> momentum arrests IMMEDIATELY under the finger.
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, pointerId: 1, x: 100f, y: buttonCenterY, timestampSeconds: 1.0)));
        Assert.False(controller.HasActiveAnimations);
        _ = controller.TickAnimations(1f / 60f);
        _ = controller.StepIfDirty();
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, 1u, out _, out float stoppedY, out _, out _, out _, out _));
        Assert.Equal(coastingY, stoppedY, precision: 3);

        // 3. Lifting finger without dragging stays stopped and suppresses accidental item click on the button underneath.
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, pointerId: 1, x: 100f, y: buttonCenterY, timestampSeconds: 1.05));
        _ = controller.StepIfDirty();
        Assert.False(controller.HasActiveAnimations);
        Assert.Equal(0, root.ClickCount);

        // 4. Tapping the exact same button while stationary still triggers a normal click.
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, pointerId: 2, x: 100f, y: buttonCenterY, timestampSeconds: 1.2)));
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, pointerId: 2, x: 100f, y: buttonCenterY, timestampSeconds: 1.25)));
        Assert.Equal(1, root.ClickCount);

        // 5. Catching an active fling and moving immediately resumes 1:1 finger drag.
        Assert.True(controller.HandleTouchFling(100f, 120f, 0f, 1600f));
        _ = controller.TickAnimations(1f / 60f);
        _ = controller.StepIfDirty();
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, 1u, out _, out float beforeCatchY, out _, out _, out _, out _));
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, pointerId: 3, x: 100f, y: 120f, timestampSeconds: 2.0)));
        Assert.False(controller.HasActiveAnimations);
        Assert.True(recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, pointerId: 3, x: 100f, y: 90f, timestampSeconds: 2.02)));
        Assert.True(recognizer.IsDragging);
        Assert.True(scene.Host.ScrollStates.TryGetMetrics(scene.RootId, 1u, out _, out float afterDragY, out _, out _, out _, out _));
        Assert.True(afterDragY > beforeCatchY + 20f);
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, pointerId: 3, x: 100f, y: 90f, timestampSeconds: 2.08));
        Assert.Equal(1, root.ClickCount);

        // 6. Zero-GC gate on touch-down momentum arrest + tap-to-stop release.
        Assert.True(controller.HandleTouchFling(100f, 120f, 0f, 1000f));
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, pointerId: 4, x: 100f, y: 120f, timestampSeconds: 3.0));
        _ = recognizer.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, pointerId: 4, x: 100f, y: 120f, timestampSeconds: 3.05));
        long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        Assert.Equal(0L, allocDelta);
    }

    private sealed class MinimalScene : IRaviaScene
    {
        public ThemePalette InitialPalette => ThemePalettes.Light;

        public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation) => false;

        public void Render(ref FrameBuilder b, ViewportMetrics viewport) =>
            b.Box(Style.Default with { Width = Dimension.Px(viewport.LogicalWidth), Height = Dimension.Px(viewport.LogicalHeight) });
    }

    [Fact]
    public void ArchitecturalGuard_ZeroMicrosoftMauiControls_AcrossEntireRepository()
    {
        string repoRoot = FindRepoRoot();
        string[] csprojFiles = Directory.GetFiles(repoRoot, "*.csproj", SearchOption.AllDirectories);
        Assert.NotEmpty(csprojFiles);

        foreach (string path in csprojFiles)
        {
            if (path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            XDocument doc = XDocument.Load(path);
            foreach (XElement el in doc.Descendants())
            {
                string localName = el.Name.LocalName;
                if (localName is "PackageReference" or "ProjectReference" or "Reference")
                {
                    string? include = el.Attribute("Include")?.Value;
                    Assert.False(
                        include is not null && include.Contains("Microsoft.Maui.Controls", StringComparison.OrdinalIgnoreCase),
                        $"Forbidden Microsoft.Maui.Controls reference in {path}: {include}");
                }
                else if (string.Equals(localName, "UseMaui", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.False(
                        string.Equals(el.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase),
                        $"Forbidden <UseMaui>true</UseMaui> in {path}");
                }
            }
        }
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }

    private sealed class ScrollableListComponent : RaviaComponent
    {
        private int _itemCount = 30;
        private int _scrollToEndKey;

        public int ClickCount { get; private set; }

        public void AppendItemAndScrollToEnd()
        {
            _itemCount++;
            _scrollToEndKey++;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenScrollView(
                Style.Default with { Width = Dimension.Px(360f), Height = Dimension.Px(300f), GapRow = 8f },
                ScrollDirection.Vertical,
                showScrollbar: true,
                componentId: selfId.Value,
                stableKey: 1u,
                scrollToEndKey: _scrollToEndKey);

            for (int i = 0; i < _itemCount; i++)
            {
                uint key = (uint)(100 + i);
                b.OpenButton(
                    FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(320f), Height = Dimension.Px(44f), FlexShrink = 0f },
                    selfId.Value,
                    key,
                    eventSlotId: 1);
                b.Text(Style.Default, $"Row {i}", selfId.Value, key + 1000u);
                b.CloseButton();
            }

            b.CloseScrollView();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                ClickCount++;
                StateHasChanged();
            }
        }
    }

    private sealed class ReverseChatComponent(int initialCount) : RaviaComponent
    {
        private int _itemCount = initialCount;
        private int _scrollToEndKey;
        private bool _reverse = true;

        public uint NewestItemNodeIndex { get; private set; } = ElementNode.NoneIndex;
        public uint OldestItemNodeIndex { get; private set; } = ElementNode.NoneIndex;

        public void PrependNewMessage(bool bumpScrollToEnd = false)
        {
            _itemCount++;
            if (bumpScrollToEnd)
            {
                _scrollToEndKey++;
            }

            StateHasChanged();
        }

        public void SetReverse(bool reverse)
        {
            _reverse = reverse;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = new Edges(0f, 0f, b.SafeAreaInsets.EffectiveBottom, 0f),
            };
            b.OpenCol(in rootStyle);

            b.OpenScrollView(
                Style.Default with
                {
                    Direction = _reverse ? FlexDirection.ColumnReverse : FlexDirection.Column,
                    FlexGrow = 1f,
                    Width = Dimension.Percent(100f),
                    GapRow = 8f,
                },
                ScrollDirection.Vertical,
                showScrollbar: true,
                componentId: selfId.Value,
                stableKey: 1u,
                scrollToEndKey: _scrollToEndKey);

            // Emit newest-first (index 0 at bottom in ColumnReverse, index N-1 at top).
            for (int i = 0; i < _itemCount; i++)
            {
                uint nodeIdx = b.Box(Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Px(40f),
                    FlexShrink = 0f,
                });
                if (i == 0)
                {
                    NewestItemNodeIndex = nodeIdx;
                }

                if (i == _itemCount - 1)
                {
                    OldestItemNodeIndex = nodeIdx;
                }
            }

            b.CloseScrollView();
            b.CloseCol();
        }
    }

    private sealed class LayoutRenderer(RaviaGpuContext gpu) : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public bool ComputeLayoutOnly(FrameArena arena) { gpu.ComputeLayout(arena); return true; }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            gpu.ComputeLayout(arena);
            return new RaviaRenderStats(1, arena.NodeCount, 1, 64);
        }

        public RaviaRenderStats RedrawCached() => new(1, 1, 1, 64);
    }
}
