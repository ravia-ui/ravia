using System.Text;
using Ravia.Bridge;
using Ravia.Maps;
using Ravia.Navigation;
using Ravia.Samples.M7d.Web;
using Ravia.Samples.M7d.Web.Showcases;
using Ravia.Web.Bridges;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class Wave5BShowcaseAndCoverageTests
{
    private sealed class StubNavPage : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b) =>
            b.Text(Style.Default, "stub"u8, b.OwnerId.Value, 1u);
    }

    private sealed class StyleAndAriaMutationFixture : RaviaComponent
    {
        public int Phase { get; set; }

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = Phase == 0 ? FlexDirection.RowReverse : FlexDirection.ColumnReverse,
                FlexWrap = Phase == 0 ? FlexWrap.Wrap : FlexWrap.WrapReverse,
                JustifyContent = Phase == 0 ? JustifyContent.SpaceBetween : JustifyContent.SpaceEvenly,
                AlignItems = Phase == 0 ? AlignItems.FlexEnd : AlignItems.Center,
                GapRow = Phase == 0 ? 8f : 12f,
                GapColumn = Phase == 0 ? 8f : 4f,
                BorderWidth = 1f,
                BorderColor = Phase == 0 ? ColorToken.Transparent : ColorToken.FromHexRgba(0x11223380u),
                Background = ColorToken.FromThemeSlot((ushort)ThemeColorId.Accent, alphaScale: 128),
                Width = Dimension.Px(480f),
                Height = Dimension.Px(320f),
                MinWidth = Dimension.Px(100f),
                MaxWidth = Dimension.Px(800f),
                FlexGrow = 1f,
                FlexShrink = 0f,
                FlexBasis = Dimension.Px(200f),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            // Grid container + JustifyContent variants + Absolute inset.
            Style gridStyle = Style.Default with
            {
                Flags = StyleFlags.DisplayGrid,
                JustifyContent = Phase == 0 ? JustifyContent.FlexEnd : JustifyContent.SpaceAround,
                AlignItems = AlignItems.FlexStart,
                Position = PositionMode.Absolute,
                Inset = new Edges(4f, 6f, 8f, 10f),
                Padding = new Edges(2f, 4f, 6f, 8f),
                Margin = new Edges(1f, 2f, 3f, 4f),
                BorderRadius = new Corners(2f, 4f, 6f, 8f),
                Overflow = OverflowMode.Clip,
                FontSize = 18f,
            };
            uint gridIdx = b.OpenBox(in gridStyle, selfId.Value, 2u);
            b.SetAccessibilityRole(gridIdx, selfId.Value, 2u, AccessibilityRole.Slider);
            b.SetAccessibilityState(
                gridIdx,
                selfId.Value,
                2u,
                Phase == 0 ? AccessibilityStates.Selected | AccessibilityStates.Expanded : AccessibilityStates.Disabled);
            if (Phase == 0)
            {
                b.SetAccessibilityValue(gridIdx, selfId.Value, 2u, "42"u8);
            }
            else if (Phase == 1)
            {
                b.SetAccessibilityValue(gridIdx, selfId.Value, 2u, "custom"u8);
            }
            else
            {
                b.SetAccessibilityValue(gridIdx, selfId.Value, 2u, ReadOnlySpan<byte>.Empty);
            }

            // RichText spans exercising letter-spacing, italic/normal, underline+strikethrough, strikethrough, tabular-nums, alpha color.
            Style rtStyle = Style.Default with { FontSize = 15f };
            b.BeginRichText(in rtStyle, componentId: selfId.Value, stableKey: 3u);
            RichTextSpan spanAll = RichTextSpan.Inherit;
            spanAll.Color = ColorToken.FromHexRgba(0x336699AAu);
            spanAll.FontSize = 16f;
            spanAll.FontWeight = 600;
            spanAll.LetterSpacingPx = 1.5f;
            spanAll.Flags = RichTextSpanFlags.Italic | RichTextSpanFlags.Underline |
                            RichTextSpanFlags.Strikethrough | RichTextSpanFlags.TabularNums;
            _ = b.AddRichTextSpan("Styled"u8, in spanAll);

            RichTextSpan spanNormalStrike = RichTextSpan.Inherit;
            spanNormalStrike.Color = ColorToken.FromThemeSlot((ushort)ThemeColorId.TextPrimary, alphaScale: 180);
            spanNormalStrike.Flags = RichTextSpanFlags.NotItalic | RichTextSpanFlags.Strikethrough;
            _ = b.AddRichTextSpan("Strike"u8, in spanNormalStrike);

            RichTextSpan spanUnderline = RichTextSpan.Inherit;
            spanUnderline.Color = ColorToken.FromHexRgba(0x224466FFu);
            spanUnderline.Flags = RichTextSpanFlags.Underline;
            _ = b.AddRichTextSpan("Under"u8, in spanUnderline);
            _ = b.EndRichText();

            b.CloseBox();
            b.CloseBox();
        }
    }

    private sealed class WebAriaDiffMutationFixture : RaviaComponent, IRaviaWebRenderable
    {
        public int Phase { get; set; }

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b) =>
            b.Text(Style.Default, "aria-diff"u8, b.OwnerId.Value, 1u);

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "gap-2"u8);

            // Range + extra ARIA attrs transitioning across phases (create -> update -> NaN/remove).
            int sliderIdx = b.OpenElement(WebNodeKind.Box, selfId.Value, 10u, "p-2"u8, testId: "aria-slider");
            b.SetNodeSemantics(sliderIdx, AccessibilityRole.Slider, Phase == 0 ? AccessibilityStates.Expanded : AccessibilityStates.None, tabIndex: 0);
            if (Phase == 0)
            {
                b.SetNodeAriaRange(sliderIdx, 0f, 100f, 25f);
                b.SetNodeAriaExtras(sliderIdx, orientation: 1, hasPopupUtf8: "listbox"u8, controlsUtf8: "list-1"u8);
            }
            else if (Phase == 1)
            {
                b.SetNodeAriaRange(sliderIdx, 10f, 200f, float.NaN);
                b.SetNodeAriaExtras(sliderIdx, orientation: 2, hasPopupUtf8: "menu"u8, controlsUtf8: "menu-2"u8);
            }
            else
            {
                b.SetNodeAriaExtras(sliderIdx, orientation: 0, hasPopupUtf8: ReadOnlySpan<byte>.Empty, controlsUtf8: ReadOnlySpan<byte>.Empty);
            }

            b.TextSpan(selfId.Value, 11u, "slider"u8);
            b.CloseElement();

            // Numeric -> non-numeric -> empty aria-valuetext transitions without explicit AriaRange.
            int valueIdx = b.OpenElement(WebNodeKind.Box, selfId.Value, 20u, "p-2"u8, testId: "aria-val");
            b.SetNodeSemantics(
                valueIdx,
                AccessibilityRole.ProgressBar,
                AccessibilityStates.None,
                valueUtf8: Phase == 0 ? "50%"u8 : (Phase == 1 ? "loading"u8 : ReadOnlySpan<byte>.Empty));
            b.TextSpan(selfId.Value, 21u, "val"u8);
            b.CloseElement();

            b.CloseElement();
        }
    }

    private sealed class FullCanvas2DOpsFixture : RaviaComponent
    {
        private readonly CanvasPath _strokeGradPath = BuildStrokeGradPath();

        private static CanvasPath BuildStrokeGradPath()
        {
            var path = new CanvasPath();
            path.MoveTo(0f, 24f);
            path.CubicTo(20f, 0f, 40f, 48f, 60f, 24f);
            path.Close();
            return path;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style canvasStyle = Style.Default with
            {
                Width = Dimension.Px(320f),
                Height = Dimension.Px(200f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            CanvasDrawContext ctx = b.BeginCanvas(in canvasStyle, out uint nodeIdx, out float w, out float h, selfId.Value, 1u);
            float safeW = w > 1f ? w : 320f;
            float safeH = h > 1f ? h : 200f;
            GradientSpec lin = GradientSpec.Linear(
                45f,
                ColorToken.FromTheme(ThemeColorId.Accent),
                ColorToken.FromHexRgba(0x22C55EFFu));
            GradientSpec rad = GradientSpec.Radial(
                ColorToken.FromHexRgba(0x38BDF8FFu),
                ColorToken.FromHexRgba(0x1E3A8A80u),
                0.5f,
                0.5f,
                0.6f,
                0.4f);

            ctx.PushClipRect(2f, 2f, safeW - 4f, safeH - 4f);
            ctx.FillRoundedRectGradient(8f, 8f, 80f, 40f, Corners.All(6f), in lin, ColorToken.FromTheme(ThemeColorId.BorderSubtle), 1.5f);
            ctx.FillRect(100f, 8f, 60f, 40f, ColorToken.FromHexRgba(0xEF4444CCu), radius: 4f);
            ctx.DrawRoundedRect(170f, 8f, 60f, 40f, radius: 4f, ColorToken.FromHexRgba(0x10B981FFu), ColorToken.FromTheme(ThemeColorId.TextPrimary), 2f);
            ctx.FillOvalGradient(8f, 60f, 80f, 48f, in rad, ColorToken.FromHexRgba(0x93C5FDFFu), 1f);
            ctx.DrawLine(100f, 60f, 220f, 95f, 2f, ColorToken.FromTheme(ThemeColorId.Accent));
            ctx.DrawDashedLine(100f, 110f, 220f, 110f, 2f, 6f, 4f, 0f, ColorToken.FromHexRgba(0xF59E0BFFu), roundCaps: true, haloColor: ColorToken.FromHexRgba(0x00000080u), haloWidth: 1f);
            ctx.DrawDashedRect(230f, 8f, 70f, 40f, radius: 6f, strokeWidth: 1.5f, dashLength: 5f, gapLength: 3f, phase: 1f, color: ColorToken.FromTheme(ThemeColorId.Accent), haloColor: ColorToken.FromHexRgba(0x00000050u));
            ReadOnlySpan<CanvasPoint> poly =
            [
                new CanvasPoint(12f, 125f),
                new CanvasPoint(62f, 115f),
                new CanvasPoint(112f, 130f),
            ];
            ctx.DrawPolyline(poly, strokeWidth: 2f, color: ColorToken.FromHexRgba(0x34D399FFu), roundCapsAndJoins: true);

            ctx.PushClipRoundedRect(120f, 118f, 180f, 64f, 8f);
            ctx.PushTransform(CanvasTransform.Translate(130f, 126f));
            ctx.DrawPath(_strokeGradPath, in lin, in rad, stroke: ColorToken.Transparent, strokeWidth: 2f);
            ctx.PopTransform();
            ctx.PopClip();

            ctx.DrawText(12f, 145f, 240f, 14f, ColorToken.FromTheme(ThemeColorId.TextPrimary), "Canvas2D"u8, fontWeight: 600);
            ctx.PopClip();
            b.CommitCanvasCommands(nodeIdx, ctx);
            b.EndCanvas();
        }
    }

    [Fact]
    public async Task WebBridgesShowcase_ExercisesAllBridgeActions_Restoration_AndUnavailableFallbacks()
    {
        var interop = new InMemoryBrowserInteropBridge();
        using var services = new RaviaBridgeServices();
        services.RegisterBrowserBridges(interop);

        // Seed preferences + restoration bucket before mounting WebBridgesShowcase.
        IPreferences prefs = services.GetService<IPreferences>()!;
        prefs.SetString("last_status", "RestoredStatus", "bridges");
        IRestorationState restoration = services.GetService<IRestorationState>()!;
        using (restoration.RegisterParticipant("bridges.showcase", static w => _ = w.TrySetString("draft", "saved-note")))
        {
            interop.SimulatePageHide();
        }

        // Simulate reload so TryConsumeBucket reads the persisted restoration payload.
        using var servicesReloaded = new RaviaBridgeServices();
        servicesReloaded.RegisterBrowserBridges(interop);
        using var dom = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(dom, servicesReloaded);
        var showcase = new WebBridgesShowcase();
        ComponentId rootId = host.MountRoot(showcase, "bridges-root");
        Assert.Equal("RestoredStatus", showcase.Status);
        Assert.Equal("saved-note", showcase.Draft);

        // Save restoration snapshot through registered participant.
        _ = servicesReloaded.GetService<IRestorationState>()!.CaptureSnapshot();

        // SignIn success -> stores code in SecureStore and updates status.
        interop.OAuthPopupOutcome = "ok:https://app.ravia.example/auth/callback?code=demo-code&state=demo-state";
        await showcase.SignInAsync();
        Assert.Equal("Signed in", showcase.Status);

        // SignIn cancelled fallback.
        interop.OAuthPopupOutcome = "cancelled";
        await showcase.SignInAsync();
        Assert.Contains("cancel", showcase.Status, StringComparison.OrdinalIgnoreCase);

        // PickFile success with readable virtual handle bytes, then cancelled.
        const string virtualPath = "ravia-file://open/1/notes.txt";
        interop.PickerResult = [virtualPath];
        interop.SeedVirtualFile(virtualPath, Encoding.UTF8.GetBytes("hello ravia"));
        await showcase.PickFileAsync();
        Assert.Equal("File loaded", showcase.Status);

        interop.PickerResult = Array.Empty<string>();
        await showcase.PickFileAsync();
        Assert.Equal("File picker cancelled", showcase.Status);

        // Geolocation success then failure.
        interop.CurrentPositionOutcome = "ok:52.2297|21.0122|100|12.5|45|1.2|1700000000000|0";
        await showcase.LocateAsync();
        Assert.Equal("Location acquired", showcase.Status);

        interop.CurrentPositionOutcome = "error:2";
        await showcase.LocateAsync();
        Assert.Equal("Location unavailable", showcase.Status);

        // Notifications delivered then denied.
        interop.NotificationPermission = "default";
        interop.NotificationRequestOutcome = "granted";
        await showcase.NotifyAsync();
        Assert.Equal("Notification delivered", showcase.Status);

        interop.NotificationPermission = "default";
        interop.NotificationRequestOutcome = "denied";
        await showcase.NotifyAsync();
        Assert.Equal("Notification permission denied", showcase.Status);

        // Trigger ToggleWakelock button click (acquire + release).
        host.Components.MarkComponentDirty(rootId);
        Assert.True(host.RenderFrame() >= 0);
        Assert.True(dom.TryFindNodeByText(WebNodeKind.Button, "Keep Screen On", out uint wlComp, out uint wlKey, out ushort wlSlot));
        Assert.True(host.DispatchWebEvent(new WebInputEvent(wlComp, wlKey, wlSlot, UiEventKind.Click)));
        Assert.Equal("Wakelock active", showcase.Status);
        Assert.True(host.RenderFrame() > 0);
        Assert.True(host.DispatchWebEvent(new WebInputEvent(wlComp, wlKey, wlSlot, UiEventKind.Click)));
        Assert.Equal("Wakelock released", showcase.Status);

        showcase.Dispose();

        // Unavailable bridges fallback paths (host mounted with no bridge services).
        using var bareDom = new InMemoryWebDomBackend();
        using var bareHost = new RaviaWebHost(bareDom);
        var bareShowcase = new WebBridgesShowcase();
        _ = bareHost.MountRoot(bareShowcase, "bare-root");
        await bareShowcase.SignInAsync();
        Assert.Equal("WebAuthenticator unavailable", bareShowcase.Status);
        await bareShowcase.PickFileAsync();
        Assert.Equal("FileDialog unavailable", bareShowcase.Status);
        await bareShowcase.LocateAsync();
        Assert.Equal("Geolocation unavailable", bareShowcase.Status);
        await bareShowcase.NotifyAsync();
        Assert.Equal("Notifications unavailable", bareShowcase.Status);
        bareShowcase.Dispose();
    }

    [Fact]
    public void WebDomParityShowcase_ViewportClasses_Popover_Events_And_DragDropLifecycle()
    {
        using var dom = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(dom);
        var showcase = new WebDomParityShowcase();
        _ = host.MountRoot(showcase, "parity-root");

        // Exercise Compact/Portrait/Touch + Light, Medium, and Expanded/Landscape/Pointer + Dark.
        _ = host.UpdateViewport(new WebViewportSnapshot(375f, 812f, 2f, InputModality.Touch));
        _ = host.UpdateMediaPreferences(new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Light));
        Assert.True(host.RenderFrame() > 0);
        Assert.Contains("Compact / Portrait / Touch", dom.RenderHtmlSnapshot(), StringComparison.Ordinal);

        _ = host.UpdateViewport(new WebViewportSnapshot(768f, 1024f, 2f, InputModality.Pointer));
        Assert.True(host.RenderFrame() > 0);
        Assert.Contains("Medium", dom.RenderHtmlSnapshot(), StringComparison.Ordinal);

        _ = host.UpdateViewport(new WebViewportSnapshot(1280f, 800f, 1f, InputModality.Pointer));
        _ = host.UpdateMediaPreferences(new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Dark));
        Assert.True(host.RenderFrame() > 0);
        Assert.Contains("Expanded / Landscape / Pointer", dom.RenderHtmlSnapshot(), StringComparison.Ordinal);

        // Toggle popover open & close via outside-click dismiss.
        Assert.True(dom.TryFindNodeByTestId("b6b-popover-trigger", out uint trigComp, out uint trigKey, out ushort trigSlot));
        Assert.True(host.DispatchWebEvent(new WebInputEvent(trigComp, trigKey, trigSlot, UiEventKind.Click)));
        Assert.True(showcase.IsPopoverOpen);
        Assert.True(host.RenderFrame() > 0);

        Assert.True(dom.TryFindNodeByTestId("b6b-popover", out uint popComp, out uint popKey, out ushort popSlot));
        Assert.True(host.DispatchOverlayClose(popComp, popKey, popSlot));
        Assert.False(showcase.IsPopoverOpen);

        // Wheel + ContextMenu on root.
        Assert.True(dom.TryFindNodeByTestId("b6b-root", out uint rootComp, out uint rootKey, out ushort rootSlot));
        Assert.True(host.DispatchWebEvent(new WebInputEvent(
            rootComp,
            rootKey,
            rootSlot,
            UiEventKind.Wheel,
            scrollDeltaX: 0f,
            scrollDeltaY: 48f)));
        Assert.True(host.DispatchWebEvent(new WebInputEvent(
            rootComp,
            rootKey,
            rootSlot,
            UiEventKind.ContextMenu,
            pointerX: 20f,
            pointerY: 20f)));
        Assert.Equal(1, showcase.WheelCount);
        Assert.Equal(1, showcase.ContextMenuCount);

        // RequestEnsureVisible + drag lifecycle: DragStart -> DragOver -> DragLeave -> DragOver -> Drop, plus DragCancel.
        showcase.RequestEnsureVisible(250);
        Assert.True(host.RenderFrame() >= 0);

        Assert.True(dom.TryFindNodeByTestId("b6b-draggable", out uint dragComp, out uint dragKey, out _));
        Assert.True(dom.TryFindNodeByTestId("b6b-droptarget", out uint dropComp, out uint dropKey, out _));

        // DragLeave / Drop when not dragging return false cleanly.
        Assert.False(host.DispatchDragEvent(WebDragEventKind.DragLeave, dropComp, dropKey, 10f, 10f));
        Assert.False(host.DispatchDragEvent(WebDragEventKind.Drop, dropComp, dropKey, 10f, 10f));

        Assert.True(host.DispatchDragEvent(WebDragEventKind.DragStart, dragComp, dragKey, 10f, 10f, 0f, 0f, 100f, 40f));
        Assert.True(host.DispatchDragEvent(WebDragEventKind.DragOver, dropComp, dropKey, 150f, 10f, 120f, 0f, 120f, 40f));
        Assert.True(host.DispatchDragEvent(WebDragEventKind.DragLeave, dropComp, dropKey, 300f, 10f));
        Assert.True(host.DispatchDragEvent(WebDragEventKind.DragOver, dropComp, dropKey, 150f, 10f, 120f, 0f, 120f, 40f));
        Assert.True(host.DispatchDragEvent(WebDragEventKind.Drop, dropComp, dropKey, 150f, 10f, 120f, 0f, 120f, 40f));
        Assert.Equal("Dropped: task-1", showcase.DropStatus);

        // Second drag cancelled via DragCancel.
        Assert.True(host.DispatchDragEvent(WebDragEventKind.DragStart, dragComp, dragKey, 10f, 10f, 0f, 0f, 100f, 40f));
        Assert.True(host.DispatchDragEvent(WebDragEventKind.DragCancel, dragComp, dragKey, 10f, 10f));
        Assert.False(host.Components.DragSession.IsDragging);
    }

    [Fact]
    public async Task WebGpuInteractiveShowcase_FullCanvas2DOps_And_WebControlsNavShowcase()
    {
        // 1. WebGpuInteractiveShowcase + extra input/IME/blur paths.
        using var backend = new MockWebGpuBackend();
        using var gpuHost = new RaviaWebGpuHost(backend);
        Assert.True(await gpuHost.InitializeAsync("gpu-canvas", 960f, 640f, 2f));

        var gpuShowcase = new WebGpuInteractiveShowcase();
        _ = gpuHost.MountRoot(gpuShowcase);
        Assert.False(gpuShowcase.DashedStroke);
        Assert.False(gpuShowcase.PopoverOpen);
        Assert.Equal(-1, gpuShowcase.SelectedRow);
        Assert.Equal(string.Empty, gpuShowcase.Query);
        Assert.Equal(string.Empty, gpuShowcase.Secret);
        Assert.Equal(string.Empty, gpuShowcase.Notes);

        // Click "Solid Path" button, toggle popover, dismiss with Escape, exercise KeyUp/Modifiers/TextInput/WindowBlur.
        LayoutBox strokeBtn = FindClickableBoxByLabel(gpuHost, "Solid Path");
        Assert.True(strokeBtn.Width > 0f);
        Assert.True(gpuHost.DispatchPointerDown(strokeBtn.X + 4f, strokeBtn.Y + 4f));
        Assert.True(gpuHost.DispatchPointerUp(strokeBtn.X + 4f, strokeBtn.Y + 4f));
        Assert.True(gpuShowcase.DashedStroke);
        Assert.True(gpuHost.RenderFrame());

        LayoutBox popBtn = FindClickableBoxByLabel(gpuHost, "Inspect Overlay");
        Assert.True(popBtn.Width > 0f);
        Assert.True(gpuHost.DispatchPointerDown(popBtn.X + 4f, popBtn.Y + 4f));
        Assert.True(gpuHost.DispatchPointerUp(popBtn.X + 4f, popBtn.Y + 4f));
        Assert.True(gpuShowcase.PopoverOpen);
        Assert.True(gpuHost.RenderFrame());

        _ = gpuHost.DispatchKeyDown(KeyCode.Escape);
        Assert.False(gpuShowcase.PopoverOpen);
        _ = gpuHost.DispatchKeyUp(KeyCode.Escape);
        _ = gpuHost.DispatchModifiersChanged(KeyModifiers.Shift);
        _ = gpuHost.DispatchModifiersChanged(KeyModifiers.None);
        _ = gpuHost.DispatchTextInput("x"u8);
        _ = gpuHost.DispatchWindowBlur();

        // 2. FullCanvas2DOpsFixture exercises Rect/Oval/Line/DashedLine/ClipRect/Text encoding branches in WebGpuCanvas2DEncoder.
        using var canvasBackend = new MockWebGpuBackend();
        using var canvasHost = new RaviaWebGpuHost(canvasBackend);
        Assert.True(await canvasHost.InitializeAsync("canvas2d-ops", 360f, 240f, 1f));
        _ = canvasHost.MountRoot(new FullCanvas2DOpsFixture());
        Assert.True(canvasBackend.CanvasSurfaceRasterizationCount >= 1);
        Assert.True(canvasHost.Emitter.HasThemeDependentRasterizedCanvas);
        canvasHost.SetThemePalette(ThemePalettes.Light);
        Assert.True(canvasHost.RenderFrame());
        Assert.True(canvasBackend.CanvasSurfaceRasterizationCount >= 2);

        // 3. WebControlsNavShowcase on RaviaWebHost with NavigationController.
        var registry = new RouteRegistry();
        registry.Map("/", static _ => new StubNavPage());
        registry.Map("/docs", static _ => new StubNavPage());
        registry.Map("/settings", static _ => new StubNavPage());
        using var nav = new NavigationController(registry, "/");
        using var dom = new InMemoryWebDomBackend();
        using var webHost = new RaviaWebHost(dom, navigationController: nav);
        var controlsShowcase = new WebControlsNavShowcase();
        _ = webHost.MountRoot(controlsShowcase, "c5a-root");

        Assert.True(dom.TryFindNodeByTestId("c5a-tabbar", out _, out _, out _));
        Assert.True(dom.TryFindNodeByTestId("c5a-switch", out _, out _, out _));
        Assert.True(dom.TryFindNodeByTestId("c5a-checkbox", out _, out _, out _));
        Assert.True(dom.TryFindNodeByTestId("c5a-slider", out _, out _, out _));
        Assert.True(dom.TryFindNodeByTestId("c5a-progress", out _, out _, out _));

        // Navigate TabBar to the second tab ("Progress") via Right arrow key on a tab to exercise OnTabChanged and tab ARIA updates.
        Assert.True(dom.TryFindNodeByRole("tab", out uint tbComp, out uint tbKey, out ushort tbSlot));
        Assert.True(webHost.DispatchWebEvent(new WebInputEvent(
            tbComp,
            tbKey,
            tbSlot,
            UiEventKind.KeyDown,
            keyCode: (ushort)KeyCode.Right)));
        Assert.True(webHost.RenderFrame() > 0);
        Assert.Contains("role=\"tab\"", dom.RenderHtmlSnapshot(), StringComparison.Ordinal);
        Assert.Contains("aria-selected=\"true\"", dom.RenderHtmlSnapshot(), StringComparison.Ordinal);
    }

    [Fact]
    public void WebFrameArenaStyleEmitter_And_WebTreeDiffer_CoverDynamicStyleAndAriaDiffPaths()
    {
        // 1. FrameArena -> Web style emitter branches (grid, reverse flex, wraps, justifies, alpha colors, RichText spans).
        using var dom1 = new InMemoryWebDomBackend();
        using var host1 = new RaviaWebHost(dom1);
        var styleFixture = new StyleAndAriaMutationFixture { Phase = 0 };
        _ = host1.MountRoot(styleFixture, "style-root");
        string html0 = dom1.RenderHtmlSnapshot();
        Assert.Contains("display:grid;", html0, StringComparison.Ordinal);
        Assert.Contains("flex-direction:row-reverse;", html0, StringComparison.Ordinal);
        Assert.Contains("letter-spacing:", html0, StringComparison.Ordinal);
        Assert.Contains("text-decoration:underline line-through;", html0, StringComparison.Ordinal);
        Assert.Contains("font-variant-numeric:tabular-nums;", html0, StringComparison.Ordinal);

        styleFixture.Phase = 1;
        styleFixture.TriggerRender();
        Assert.True(host1.RenderFrame() > 0);
        string html1 = dom1.RenderHtmlSnapshot();
        Assert.Contains("flex-direction:column-reverse;", html1, StringComparison.Ordinal);
        Assert.Contains("rgba(", html1, StringComparison.Ordinal);

        styleFixture.Phase = 2;
        styleFixture.TriggerRender();
        Assert.True(host1.RenderFrame() > 0);

        // 2. WebTreeDiffer SemanticsAndOverlays update & removal branches (aria-valuemin/max/now, orientation, haspopup, controls, valuetext).
        using var dom2 = new InMemoryWebDomBackend();
        using var host2 = new RaviaWebHost(dom2);
        var ariaFixture = new WebAriaDiffMutationFixture { Phase = 0 };
        _ = host2.MountRoot(ariaFixture, "aria-root");

        Assert.True(dom2.TryFindNodeByTestId("aria-slider", out uint sComp, out uint sKey, out _));
        Assert.True(dom2.TryFindNodeByTestId("aria-val", out uint vComp, out uint vKey, out _));
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-valuemin", out string vMin0));
        Assert.Equal("0", vMin0);
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-valuemax", out string vMax0));
        Assert.Equal("100", vMax0);
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-valuenow", out string vNow0));
        Assert.Equal("25", vNow0);
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-orientation", out string ori0));
        Assert.Equal("horizontal", ori0);
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-haspopup", out string pop0));
        Assert.Equal("listbox", pop0);
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-controls", out string ctrl0));
        Assert.Equal("list-1", ctrl0);
        Assert.True(dom2.TryGetNodeAttribute(vComp, vKey, "aria-valuetext", out string vt0));
        Assert.Equal("50%", vt0);
        Assert.True(dom2.TryGetNodeAttribute(vComp, vKey, "aria-valuenow", out string vn0));
        Assert.Equal("50", vn0);

        // Phase 1: range bounds updated, valuenow -> NaN (removed), orientation -> vertical, valuetext -> non-numeric (valuenow removed).
        ariaFixture.Phase = 1;
        ariaFixture.TriggerRender();
        Assert.True(host2.RenderFrame() > 0);
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-valuemin", out string vMin1));
        Assert.Equal("10", vMin1);
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-valuemax", out string vMax1));
        Assert.Equal("200", vMax1);
        Assert.False(dom2.TryGetNodeAttribute(sComp, sKey, "aria-valuenow", out string _));
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-orientation", out string ori1));
        Assert.Equal("vertical", ori1);
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-haspopup", out string pop1));
        Assert.Equal("menu", pop1);
        Assert.True(dom2.TryGetNodeAttribute(sComp, sKey, "aria-controls", out string ctrl1));
        Assert.Equal("menu-2", ctrl1);
        Assert.True(dom2.TryGetNodeAttribute(vComp, vKey, "aria-valuetext", out string vt1));
        Assert.Equal("loading", vt1);
        Assert.False(dom2.TryGetNodeAttribute(vComp, vKey, "aria-valuenow", out string _));

        // Phase 2: range removed completely, extra ARIA attributes removed, valuetext cleared.
        ariaFixture.Phase = 2;
        ariaFixture.TriggerRender();
        Assert.True(host2.RenderFrame() > 0);
        Assert.False(dom2.TryGetNodeAttribute(sComp, sKey, "aria-valuemin", out string _));
        Assert.False(dom2.TryGetNodeAttribute(sComp, sKey, "aria-valuemax", out string _));
        Assert.False(dom2.TryGetNodeAttribute(sComp, sKey, "aria-orientation", out string _));
        Assert.False(dom2.TryGetNodeAttribute(sComp, sKey, "aria-haspopup", out string _));
        Assert.False(dom2.TryGetNodeAttribute(sComp, sKey, "aria-controls", out string _));
        Assert.False(dom2.TryGetNodeAttribute(vComp, vKey, "aria-valuetext", out string _));
    }

    [Fact]
    public void SemanticHtml_Canvas2DReplay_ThemeSwap_ZeroGc_And_MapViewAdapterHeight()
    {
        // 1. WebGpuInteractiveShowcase on RaviaWebHost (Pane A Semantic HTML) replays OnPaint 2D Canvas commands.
        using var dom = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(dom);
        var showcase = new WebGpuInteractiveShowcase();
        ComponentId rootId = host.MountRoot(showcase, "html-canvas-root");

        Assert.Equal(1, dom.SyncCanvasCount);
        string html = dom.RenderHtmlSnapshot();
        Assert.Contains("<canvas ", html, StringComparison.Ordinal);
        Assert.Contains("composition & clipboard", html, StringComparison.Ordinal);
        Assert.DoesNotContain("composition &amp;", html, StringComparison.Ordinal);

        // Steady-state re-render with unchanged draw commands emits 0 extra SyncCanvas patches and allocates 0 B GC.
        host.Components.MarkComponentDirty(rootId);
        Assert.Equal(0, host.RenderFrame());
        Assert.Equal(1, dom.SyncCanvasCount);

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 8; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
        }

        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, allocAfter - allocBefore);
        Assert.Equal(1, dom.SyncCanvasCount);

        // Theme swap triggers re-encode because DrawVectorScene uses ThemeColorId tokens.
        host.SetDarkTheme(false);
        Assert.True(host.RenderFrame() >= 2);
        Assert.Equal(2, dom.SyncCanvasCount);

        // Clicking "Solid Path" toggles DashedStroke and re-encodes updated canvas command stream.
        Assert.True(dom.TryFindNodeByText(WebNodeKind.Button, "Solid Path", out uint btnComp, out uint btnKey, out ushort btnSlot));
        Assert.True(host.DispatchWebEvent(new WebInputEvent(btnComp, btnKey, btnSlot, UiEventKind.Click)));
        Assert.True(showcase.DashedStroke);
        Assert.True(host.RenderFrame() > 0);
        Assert.Equal(3, dom.SyncCanvasCount);

        // 2. FullCanvas2DOpsFixture via FrameArena translation covers all WebCanvas2DEncoder ops + theme re-encode.
        using var opsDom = new InMemoryWebDomBackend();
        using var opsHost = new RaviaWebHost(opsDom);
        _ = opsHost.MountRoot(new FullCanvas2DOpsFixture(), "ops-canvas-root");
        Assert.Equal(1, opsDom.SyncCanvasCount);
        opsHost.SetDarkTheme(false);
        Assert.True(opsHost.RenderFrame() >= 2);
        Assert.Equal(2, opsDom.SyncCanvasCount);

        // 3. MapView semantic HTML adapter emits h-[220px] matching BrowserShowcaseApp tree-shaken CSS.
        using var mapDom = new InMemoryWebDomBackend();
        using var mapHost = new RaviaWebHost(mapDom);
        RaviaWebMediaAdapters.Register(mapHost);
        var mapController = new MapController(new GeoPoint(52.2297, 21.0122), zoom: 11.5);
        _ = mapHost.MountRoot(new MapView { Controller = mapController }, "map-root");
        string mapHtml = mapDom.RenderHtmlSnapshot();
        Assert.Contains("data-ravia-map=\"1\"", mapHtml, StringComparison.Ordinal);
        Assert.Contains("h-[220px]", mapHtml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LiveBrowserParityFixes_SliderMeasureAndDrag_VirtualizeJump_And_WebGpuDropDashedHighlight()
    {
        // 1. Controls & Nav <Slider>: position:relative, transform-origin, data-ravia-measure, DOM measure -> thumb offset + pointer drag.
        var registry = new RouteRegistry();
        registry.Map("/", static _ => new StubNavPage());
        registry.Map("/docs", static _ => new StubNavPage());
        registry.Map("/settings", static _ => new StubNavPage());
        using var nav = new NavigationController(registry, "/");
        using var cDom = new InMemoryWebDomBackend();
        using var cHost = new RaviaWebHost(cDom, navigationController: nav);
        _ = cHost.MountRoot(new WebControlsNavShowcase(), "c5a-live-root");

        string initialControlsHtml = cDom.RenderHtmlSnapshot();
        Assert.Contains("data-ravia-measure=\"1\"", initialControlsHtml, StringComparison.Ordinal);
        Assert.Contains("position:relative;", initialControlsHtml, StringComparison.Ordinal);
        Assert.Contains("transform-origin:0% 50%;", initialControlsHtml, StringComparison.Ordinal);
        Assert.Contains("touch-action:none;user-select:none;cursor:pointer;", initialControlsHtml, StringComparison.Ordinal);

        Assert.True(cDom.TryFindNodeByTestId("c5a-slider", out uint slComp, out uint slKey, out ushort slSlot));
        Assert.True(cHost.DispatchLayoutMeasure(slComp, slKey, x: 20f, y: 180f, width: 420f, height: 32f));
        Assert.True(cHost.RenderFrame() > 0);
        string measuredControlsHtml = cDom.RenderHtmlSnapshot();
        Assert.Contains("translate(", measuredControlsHtml, StringComparison.Ordinal);

        // Drag slider near 90% of usable track (left=20, thumbHalf=10, usable=400 -> x=390 => ~90%).
        Assert.True(cHost.DispatchWebEvent(new WebInputEvent(slComp, slKey, slSlot, UiEventKind.PointerDown, pointerX: 390f, pointerY: 196f)));
        Assert.True(cHost.DispatchWebEvent(new WebInputEvent(slComp, slKey, slSlot, UiEventKind.PointerMove, pointerX: 390f, pointerY: 196f)));
        Assert.True(cHost.DispatchWebEvent(new WebInputEvent(slComp, slKey, slSlot, UiEventKind.PointerUp, pointerX: 390f, pointerY: 196f)));
        Assert.True(cHost.RenderFrame() > 0);
        Assert.Contains("Quality threshold: 90%", cDom.RenderHtmlSnapshot(), StringComparison.Ordinal);

        // 2. Ravia.Web <ScrollView><Virtualize>: large scrollbar drag jump renders matching rows.
        using var vDom = new InMemoryWebDomBackend();
        using var vHost = new RaviaWebHost(vDom);
        _ = vHost.MountRoot(new WebDomParityShowcase(), "v-root");
        Assert.True(vDom.TryFindNodeByTestId("b6b-virtual-scroll", out uint scComp, out uint scKey, out _));
        Assert.True(vHost.DispatchScrollSync(scComp, scKey, 0f, 160_000f, 520f, 240f, 520f, 399_996f));
        Assert.True(vHost.RenderFrame() > 0);
        string jumpedHtml = vDom.RenderHtmlSnapshot();
        Assert.Contains("Row #4000", jumpedHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("Row #0<", jumpedHtml, StringComparison.Ordinal);

        // 3. Ravia.WebGpu <Draggable> over <DropTarget> emits dashed outline + drag ghost instances with 0 relayouts.
        using var gpuBackend = new MockWebGpuBackend();
        using var gpuHost = new RaviaWebGpuHost(gpuBackend);
        Assert.True(await gpuHost.InitializeAsync("b6b-gpu", 960f, 680f, 2f));
        var gpuShowcase = new WebDomParityShowcase();
        _ = gpuHost.MountRoot(gpuShowcase);

        LayoutBox dragBox = FindBoxContainingText(gpuHost, "Drag Task #1");
        LayoutBox dropBox = FindBoxContainingText(gpuHost, "Drop here");
        Assert.True(dragBox.Width > 0f && dropBox.Width > 0f);

        float startX = dragBox.X + (dragBox.Width * 0.5f);
        float startY = dragBox.Y + (dragBox.Height * 0.5f);
        float targetX = dropBox.X + (dropBox.Width * 0.5f);
        float targetY = dropBox.Y + (dropBox.Height * 0.5f);

        _ = gpuHost.DispatchPointerDown(startX, startY);
        _ = gpuHost.DispatchPointerMove(startX + 16f, startY);
        _ = gpuHost.DispatchPointerMove(targetX, targetY);
        Assert.True(gpuHost.Components.DragSession.IsDragging);
        Assert.True(gpuHost.NeedsFrame);
        Assert.True(gpuHost.RenderFrame());
        Assert.True(gpuHost.Emitter.DragOverlayInstanceCount > 4);

        // Subsequent drag move inside <DropTarget> updates drag ghost + dashed outline cleanly.
        _ = gpuHost.DispatchPointerMove(targetX + 2f, targetY);
        Assert.True(gpuHost.NeedsFrame);
        Assert.True(gpuHost.RenderFrame());
        Assert.True(gpuHost.Emitter.DragOverlayInstanceCount > 4);

        // Dropping completes transfer and clears drag overlay visuals.
        _ = gpuHost.DispatchPointerUp(targetX, targetY);
        Assert.Equal("Dropped: task-1", gpuShowcase.DropStatus);
        Assert.True(gpuHost.RenderFrame());
        Assert.Equal(0, gpuHost.Emitter.DragOverlayInstanceCount);
    }

    private static LayoutBox FindBoxContainingText(RaviaWebGpuHost host, string label)
    {
        ReadOnlySpan<ElementNode> nodes = host.Arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = host.Arena.ActiveLayoutBoxes;
        byte[] needle = Encoding.UTF8.GetBytes(label);
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Text && host.Arena.GetNodeUtf8Text(in nodes[i]).IndexOf(needle) >= 0)
            {
                return boxes[i];
            }
        }

        return default;
    }

    private static LayoutBox FindClickableBoxByLabel(RaviaWebGpuHost host, string label)
    {
        ReadOnlySpan<ElementNode> nodes = host.Arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = host.Arena.ActiveLayoutBoxes;
        byte[] needle = Encoding.UTF8.GetBytes(label);
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Text)
            {
                ReadOnlySpan<byte> text = host.Arena.GetNodeUtf8Text(in nodes[i]);
                if (text.IndexOf(needle) >= 0)
                {
                    LayoutBox textBox = boxes[i];
                    for (int j = 0; j < nodes.Length; j++)
                    {
                        if ((nodes[j].InteractionFlags & InteractionFlags.Clickable) != 0 &&
                            boxes[j].Width > 0f && boxes[j].Height > 0f &&
                            textBox.X >= boxes[j].X - 1f && textBox.Y >= boxes[j].Y - 1f &&
                            textBox.X + textBox.Width <= boxes[j].X + boxes[j].Width + 1f &&
                            textBox.Y + textBox.Height <= boxes[j].Y + boxes[j].Height + 1f)
                        {
                            return boxes[j];
                        }
                    }
                }
            }
        }

        return default;
    }
}
