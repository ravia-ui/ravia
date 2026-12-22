using Ravia.Bridge;
using Ravia.Web.Bridges;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class Wave3AWebEdgeCaseCoverageTests
{
    private sealed class AllWebPrimitivesComponent : RaviaComponent, IRaviaWebRenderable
    {
        public bool SwapOrder { get; set; }
        public bool ShowExtras { get; set; } = true;
        public string ImageUrl { get; set; } = "assets/a.png";
        public string TestId { get; set; } = "tid-a";
        public int Count { get; set; }

        public void TriggerRerender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default, selfId.Value, 1u);
            b.Text(Style.Default, "fallback"u8, selfId.Value, 2u);
            b.CloseCol();
        }

        public void RenderWeb(scoped ref WebTreeBuilder w, ComponentId selfId)
        {
            string dynCls = ShowExtras ? "gap-4 w-[120px] h-[48px]" : "gap-2";
            w.OpenElement(WebNodeKind.Col, selfId.Value, 1u, $"flex flex-col {dynCls}", testId: TestId);
            w.OpenElement(WebNodeKind.Row, selfId.Value, 2u, "flex flex-row gap-2", ariaLabel: "RowLabel");

            if (!SwapOrder)
            {
                w.Text(selfId.Value, 10u, "text-sm", $"First:{Count}");
                w.Text(selfId.Value, 11u, $"text-base {dynCls}", $"Second:{true}/{false}");
            }
            else
            {
                w.Text(selfId.Value, 11u, $"text-base {dynCls}", $"Second:{true}/{false}");
                w.Text(selfId.Value, 10u, "text-sm", $"First:{Count}");
            }

            w.Text(selfId.Value, 12u, "text-xs"u8, "LiteralUtf8"u8);
            w.Text(selfId.Value, 13u, "text-xs"u8, $"LiteralStr:{Count}");
            w.TextSpan(selfId.Value, 14u, "SpanUtf8"u8);
            w.TextSpan(selfId.Value, 15u, $"SpanInterp:{Count}");

            w.Image(selfId.Value, 16u, "w-[32px] h-[32px]"u8, ImageUrl, "AltA");
            w.Image(selfId.Value, 17u, $"rounded {dynCls}", ImageUrl, "AltB");
            w.Image(selfId.Value, 18u, "rounded", ImageUrl, "AltC");

            w.Icon(selfId.Value, 19u, "ravia-icon"u8, RaviaIcon.Check);
            w.Icon(selfId.Value, 20u, $"ravia-icon {dynCls}", RaviaIcon.Search);
            w.Icon(selfId.Value, 21u, "ravia-icon", RaviaIcon.Close);

            w.TextInput(selfId.Value, 22u, "p-1"u8, "val", "ph", isMultiLine: false, isPassword: true, isReadOnly: false, eventSlotId: 1, InteractionFlags.Focusable);
            w.TextInput(selfId.Value, 23u, $"p-1 {dynCls}", "area", "ph2", isMultiLine: true, isPassword: false, isReadOnly: true, eventSlotId: 2, InteractionFlags.Focusable);
            w.TextInput(selfId.Value, 24u, "p-1", "val3", "ph3", isMultiLine: false, isPassword: false, isReadOnly: false, eventSlotId: 3, InteractionFlags.Focusable);

            w.VideoSurface(selfId.Value, 25u, "w-full"u8, "vid.mp4", showControls: true, autoPlay: true, muted: true, loop: true);
            w.VideoSurface(selfId.Value, 26u, $"w-full {dynCls}", "vid2.mp4", showControls: false, autoPlay: false, muted: false, loop: false);
            w.VideoSurface(selfId.Value, 27u, "w-full", "vid3.mp4", showControls: true, autoPlay: false, muted: false, loop: true);

            w.GpuViewport(selfId.Value, 28u, "w-full"u8, "vp-1");
            w.GpuViewport(selfId.Value, 29u, $"w-full {dynCls}", "vp-2");
            w.GpuViewport(selfId.Value, 30u, "w-full", "vp-3");

            w.NativeHost(selfId.Value, 31u, "w-full"u8, "camera");
            w.NativeHost(selfId.Value, 32u, $"w-full {dynCls}", "webview");
            w.NativeHost(selfId.Value, 33u, "w-full", "drm");

            if (ShowExtras)
            {
                w.OpenOverlay(WebNodeKind.Popover, selfId.Value, 34u, "p-2"u8, OverlayPlacement.BottomEnd, 4, true, isTooltip: false);
                w.Text(selfId.Value, 35u, "text-xs"u8, "Pop1"u8);
                w.CloseOverlay();

                w.OpenOverlay(WebNodeKind.Tooltip, selfId.Value, 36u, $"p-1 {dynCls}", OverlayPlacement.TopCenter, 4, true, isTooltip: true);
                w.Text(selfId.Value, 37u, "text-xs"u8, "Tip1"u8);
                w.CloseOverlay();

                w.OpenOverlay(WebNodeKind.Popover, selfId.Value, 38u, "p-2", OverlayPlacement.LeftCenter, 4, true, isTooltip: false);
                w.Text(selfId.Value, 39u, "text-xs"u8, "Pop2"u8);
                w.CloseOverlay();
            }

            w.CloseElement();
            w.CloseElement();
        }
    }

    private sealed class RichFallbackComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style box = Style.Default with
            {
                Width = Dimension.Px(300f),
                Height = Dimension.Px(220f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderRadius = Corners.All(8f),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            };
            b.OpenCol(in box, selfId.Value, 1u);
            b.OpenRow(Style.Default with { GapColumn = 8f }, selfId.Value, 2u);
            b.OpenButton(Style.Default, selfId.Value, 3u, InteractionFlags.Clickable, 1);
            b.Text(Style.Default, "Click"u8, selfId.Value, 4u);
            b.CloseButton();
            b.Icon(in box, RaviaIcon.Check, selfId.Value, 5u);
            b.CloseRow();
            b.OpenScrollView(in box, ScrollDirection.Vertical, false, selfId.Value, 6u);
            b.Text(Style.Default, "Scrolled"u8, selfId.Value, 7u);
            b.CloseScrollView();
            CanvasDrawContext cctx = b.BeginCanvas(in box, out uint cn, out _, out _, selfId.Value, 10u);
            cctx.FillRect(4f, 4f, 40f, 20f, ColorToken.FromRgba(255, 0, 0, 255));
            cctx.DrawOval(50f, 4f, 20f, 20f, ColorToken.FromRgba(0, 255, 0, 255), ColorToken.FromRgba(255, 255, 255, 255), 2f);
            cctx.DrawLine(0f, 30f, 80f, 30f, 2f, ColorToken.FromRgba(0, 0, 255, 255));
            cctx.DrawDashedRect(4f, 40f, 50f, 20f, 4f, 1.5f, 4f, 2f, 0f, ColorToken.FromRgba(255, 255, 0, 255));
            cctx.PushClipRect(0f, 0f, 100f, 100f);
            cctx.PushClipRoundedRect(2f, 2f, 96f, 96f, 6f);
            cctx.FillRect(10f, 10f, 10f, 10f, ColorToken.FromRgba(255, 255, 255, 255));
            cctx.PopClip();
            cctx.PopClip();
            b.CommitCanvasCommands(cn, cctx);
            b.EndCanvas();
            b.CloseCol();
        }
    }

    [Fact]
    public void WebTreeBuilder_Differ_And_FrameArenaTranslator_ExerciseAllOverloadsAndReconciliation()
    {
        using var dom = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(dom);
        var root = new AllWebPrimitivesComponent();
        host.MountRoot(root, "root");
        string html1 = dom.RenderHtmlSnapshot();
        Assert.Contains("First:0", html1, StringComparison.Ordinal);
        Assert.Contains("data-ravia-icon", html1, StringComparison.Ordinal);
        Assert.Contains("assets/a.png", html1, StringComparison.Ordinal);

        // Trigger sibling reorder (MoveNode), Image src update, TestId update, and overlay removal
        root.SwapOrder = true;
        root.ShowExtras = false;
        root.ImageUrl = "assets/b.png";
        root.TestId = "tid-b";
        root.Count = 5;
        root.TriggerRerender();
        Assert.True(host.RenderFrame() > 0);

        string html2 = dom.RenderHtmlSnapshot();
        Assert.Contains("assets/b.png", html2, StringComparison.Ordinal);
        Assert.Contains("tid-b", html2, StringComparison.Ordinal);
        Assert.True(html2.IndexOf("Second:True/False", StringComparison.Ordinal) < html2.IndexOf("First:5", StringComparison.Ordinal));

        // Exercise Tier-3 WebFrameArenaTranslator across all ElementKinds
        using var dom2 = new InMemoryWebDomBackend();
        using var host2 = new RaviaWebHost(dom2);
        host2.MountRoot(new RichFallbackComponent(), "fb-root");
        string fbHtml = dom2.RenderHtmlSnapshot();
        Assert.Contains("Click", fbHtml, StringComparison.Ordinal);
        Assert.Contains("Scrolled", fbHtml, StringComparison.Ordinal);
        Assert.Contains("<canvas", fbHtml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BrowserCoreBridges_ExerciseAllUnsupportedAndEdgePaths()
    {
        var interop = new InMemoryBrowserInteropBridge
        {
            PickerResult = [],
            Online = false,
            WebAuthnAvailable = false,
            WebAuthnOutcome = "cancelled",
        };
        using var services = new RaviaBridgeServices();
        services.RegisterBrowserBridges(interop);

        Assert.False(await services.Launcher.CanOpenAsync(new Uri("javascript:alert(1)")));
        LauncherResult badLaunch = await services.Launcher.OpenAsync(new Uri("javascript:alert(1)"));
        Assert.False(badLaunch.IsOpened);

        ShareResult shareRes = await services.Share.ShareAsync(new ShareRequest(Text: "hi"));
        Assert.Equal(ShareStatus.Presented, shareRes.Status);

        PrintResult printRes = await services.Print.PrintAsync(new PrintRequest("Empty", PrintDocumentKind.PlainText, TextContent: "x"));
        Assert.Equal(PrintStatus.Completed, printRes.Status);

        BiometricCapability noBio = await services.Biometrics.GetCapabilityAsync();
        Assert.False(noBio.IsAvailable);
        BiometricAuthResult bioFail = await services.Biometrics.AuthenticateAsync(new BiometricAuthRequest("Auth"));
        Assert.False(bioFail.IsSucceeded);

        FileDialogResult cancelled = await services.FileDialog.OpenAsync(new OpenFileDialogOptions());
        Assert.True(cancelled.IsCancelled);
        FileDialogResult saveRes = await services.FileDialog.SaveAsync(new SaveFileDialogOptions(DefaultFileName: "doc.txt"));
        Assert.True(saveRes.IsCancelled);

        Assert.True(services.TryGetService<IWebPushService>(out IWebPushService? push));
        Assert.NotNull(push);
        Assert.True(push.IsSupported);
        WebPushSubscriptionResult subEmpty = await push.SubscribeAsync("");
        Assert.False(subEmpty.Succeeded);
    }

    [Fact]
    public async Task WebGpuHost_ExercisesAllPrimitiveKinds_CanvasCommands_ThemeSwap_And_Resize()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        await host.InitializeAsync("gpu-test", 480f, 320f, 2f);
        host.MountRoot(new RichFallbackComponent());

        Assert.True(backend.SubmittedFrameCount >= 1);
        Assert.True(backend.LastInstanceCount >= 5);
        Assert.Equal(960, backend.PhysicalWidth);
        Assert.Equal(640, backend.PhysicalHeight);

        ThemePalette light = ThemePalettes.Light;
        host.SetThemePalette(in light);
        Assert.True(host.RenderFrame());
        Assert.True(backend.ThemeOnlyUploadCount >= 1);

        host.Resize(600f, 400f, 1.5f);
        Assert.True(host.RenderFrame());
        Assert.Equal(900, backend.PhysicalWidth);
        Assert.Equal(600, backend.PhysicalHeight);
    }

    private sealed class DummySvc { }

    private sealed class ScopedLeafComponent : RaviaComponent
    {
        public string Label { get; set; } = "leaf";
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenBox(Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Px(20f) }, selfId.Value, 1u);
            b.Text(Style.Default, $"{Label}", selfId.Value, 2u);
            b.CloseBox();
        }
    }

    private sealed class FragmentAndDiWebComponent : RaviaComponent, IRaviaWebRenderable
    {
        public bool Phase2 { get; set; }
        public void MarkDirty() => StateHasChanged();

        private static void NativeUntypedFrag(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey)
        {
            b.Text(Style.Default, "NativeUntypedFallback"u8, ownerId.Value, RaviaKeys.Combine(scopeKey, 1u));
        }

        private static void WebUntypedFrag(object owner, scoped ref WebTreeBuilder w, ComponentId ownerId, uint scopeKey)
        {
            w.Text(ownerId.Value, RaviaKeys.Combine(scopeKey, 2u), "text-sm"u8, "WebUntyped"u8);
        }

        private static void NativeTypedFrag(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey, in string ctx)
        {
            b.Text(Style.Default, $"TypedFallback:{ctx}", ownerId.Value, RaviaKeys.Combine(scopeKey, 3u));
        }

        private static void WebTypedFrag(object owner, scoped ref WebTreeBuilder w, ComponentId ownerId, uint scopeKey, in string ctx)
        {
            ReadOnlySpan<char> chars = ctx.AsSpan();
            ReadOnlySpan<byte> bytes = "B"u8;
            w.Text(ownerId.Value, RaviaKeys.Combine(scopeKey, 4u), "text-xs"u8, $"Typed:{chars}/{bytes}/{123}/{1.5f:F1}/{true}");
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.Text(Style.Default, "root"u8, selfId.Value, 1u);
        }

        public void RenderWeb(scoped ref WebTreeBuilder w, ComponentId selfId)
        {
            // Bracket dimension tokens (w/h/min-w/min-h/max-w/max-h) + anchor-name + all OverlayPlacement values
            w.OpenElement(WebNodeKind.Col, selfId.Value, 1u,
                "flex flex-col w-[240px] h-[120px] min-w-[80px] min-h-[40px] max-w-[400px] max-h-[300px]"u8);

            // Scoped DI helpers + TryGetService / GetOptionalService / GetOptionalValueService / GetRequiredService
            RaviaServiceScopeHandle scope = w.BeginComponentScope(selfId);
            w.PushActiveScope(in scope);
            try
            {
                _ = w.GetRequiredService<DummySvc>(typeof(ScopedLeafComponent));
                _ = w.GetOptionalService<DummySvc>();
                _ = w.GetOptionalValueService<int>();
                _ = w.TryGetService<DummySvc>(out DummySvc? maybeSvc);
                _ = maybeSvc;
                if (!w.TryGetChild<ScopedLeafComponent>(selfId, 10u, 100u, out ScopedLeafComponent? leaf, out ComponentId leafId))
                {
                    leaf = new ScopedLeafComponent { Label = "ScopedLeaf" };
                    leafId = w.MountScopedChild(selfId, 10u, 100u, leaf, scope);
                }

                w.RenderChild(leaf, leafId, paramsChanged: Phase2);
            }
            finally
            {
                w.PopActiveScope();
            }

            // BindContextCommand
            w.BindContextCommand(selfId, 200u, 1, UiEventKind.Click, default);

            // Untyped fragment: registered web thunk + unregistered fallback + empty no-op
            var emptyFrag = default(RenderFragment);
            w.InvokeFragment(in emptyFrag);
            var registeredUntyped = new RenderFragment(this, selfId, NativeUntypedFrag, 300u);
            w.RegisterWebFragment(in registeredUntyped, WebUntypedFrag);
            w.RegisterWebFragment(in registeredUntyped, WebUntypedFrag); // update existing entry
            w.InvokeFragment(in registeredUntyped, itemKey: 1u);

            var fallbackUntyped = new RenderFragment(this, selfId, NativeUntypedFrag, 301u);
            w.InvokeFragment(in fallbackUntyped);
            w.RenderFragmentIntoScratch(in fallbackUntyped, out _, out _, out _);

            // Typed fragment: registered web thunk + unregistered fallback + empty no-op
            var emptyTyped = default(RenderFragment<string>);
            string val = Phase2 ? "P2" : "P1";
            w.InvokeFragment(in emptyTyped, in val);
            var registeredTyped = new RenderFragment<string>(this, selfId, NativeTypedFrag, 400u);
            w.RegisterWebFragment(in registeredTyped, WebTypedFrag);
            w.RegisterWebFragment(in registeredTyped, WebTypedFrag); // update existing entry
            w.InvokeFragment(in registeredTyped, in val, itemKey: 2u);

            var fallbackTyped = new RenderFragment<string>(this, selfId, NativeTypedFrag, 401u);
            w.InvokeFragment(in fallbackTyped, in val);

            // All 8 OverlayPlacement values + anchor styling
            OverlayPlacement[] placements =
            [
                OverlayPlacement.TopStart, OverlayPlacement.TopCenter, OverlayPlacement.TopEnd,
                OverlayPlacement.BottomStart, OverlayPlacement.BottomCenter, OverlayPlacement.BottomEnd,
                OverlayPlacement.LeftCenter, OverlayPlacement.RightCenter, OverlayPlacement.None,
            ];
            for (int i = 0; i < placements.Length; i++)
            {
                uint k = 500u + (uint)(i * 2);
                w.OpenElement(WebNodeKind.Box, selfId.Value, k, "w-[20px] h-[20px]"u8);
                w.OpenOverlay(WebNodeKind.Popover, selfId.Value, k + 1u, "p-1"u8, placements[i], 6, isOpen: true, isTooltip: false);
                w.Text(selfId.Value, k + 100u, "text-xs"u8, $"O{i}");
                w.CloseOverlay();
                w.CloseElement();
            }

            // Exercise slab growth (> 4 KB) + diff additions/removals
            int count = Phase2 ? 5 : 40;
            for (int i = 0; i < count; i++)
            {
                uint itemKey = 900u + (uint)i;
                w.Text(selfId.Value, itemKey, "text-xs"u8, $"RowNumber-{i}-PaddingTextForSlabGrowth-{Phase2}");
            }

            w.CloseElement();
        }
    }

    private sealed class RichWebGpuLayoutComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(400f),
                Height = Dimension.Px(300f),
                Padding = Edges.All(8f),
                GapRow = 4f,
                GapColumn = 4f,
                Background = ColorToken.FromRgba(24, 24, 32, 255),
            };
            b.OpenCol(in root, selfId.Value, 1u);

            JustifyContent[] justifies =
            [
                JustifyContent.FlexStart, JustifyContent.Center, JustifyContent.FlexEnd,
                JustifyContent.SpaceBetween, JustifyContent.SpaceAround, JustifyContent.SpaceEvenly,
            ];
            AlignItems[] aligns =
            [
                AlignItems.FlexStart, AlignItems.Center, AlignItems.FlexEnd, AlignItems.Stretch,
            ];

            for (int i = 0; i < justifies.Length; i++)
            {
                Style row = Style.Default with
                {
                    Direction = FlexDirection.Row,
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Px(36f),
                    JustifyContent = justifies[i],
                    AlignItems = aligns[i % aligns.Length],
                    FlexWrap = i % 2 == 0 ? FlexWrap.NoWrap : FlexWrap.Wrap,
                    BorderWidth = 1f,
                    BorderColor = ColorToken.FromRgba(80, 80, 100, 255),
                    BorderRadius = Corners.All(6f),
                    ShadowOffsetX = 0f,
                    ShadowOffsetY = 2f,
                    ShadowBlur = 4f,
                    ShadowColor = ColorToken.FromRgba(0, 0, 0, 80),
                };
                b.OpenRow(in row, selfId.Value, 10u + (uint)(i * 10));

                Style child1 = Style.Default with
                {
                    Width = Dimension.Px(50f),
                    MinWidth = Dimension.Px(30f),
                    MaxWidth = Dimension.Px(80f),
                    Height = Dimension.Px(20f),
                    Margin = Edges.All(2f),
                    FlexGrow = 1f,
                    FlexShrink = 1f,
                    Background = ColorToken.FromRgba(90, 130, 255, 230),
                };
                b.OpenBox(in child1, selfId.Value, 11u + (uint)(i * 10));
                b.Text(Style.Default, $"J{i}", selfId.Value, 12u + (uint)(i * 10));
                b.CloseBox();

                Style child2 = Style.Default with
                {
                    Width = Dimension.Px(40f),
                    Height = Dimension.Px(18f),
                    Background = ColorToken.FromRgba(40, 44, 56, 255),
                    Overflow = OverflowMode.Clip,
                };
                b.OpenBox(in child2, selfId.Value, 13u + (uint)(i * 10));
                b.CloseBox();

                b.CloseRow();
            }

            // Absolute positioned overlay box
            Style abs = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(12f, 0f, 0f, 16f),
                Width = Dimension.Px(64f),
                Height = Dimension.Px(32f),
                Background = ColorToken.FromRgba(255, 100, 50, 200),
            };
            b.OpenBox(in abs, selfId.Value, 200u);
            b.CloseBox();

            // Exercise all OverlayPlacement variants in WebGpuFlexLayout
            OverlayPlacement[] placements =
            [
                OverlayPlacement.TopStart, OverlayPlacement.TopCenter, OverlayPlacement.TopEnd,
                OverlayPlacement.BottomCenter, OverlayPlacement.BottomEnd, OverlayPlacement.LeftCenter,
                OverlayPlacement.RightCenter, OverlayPlacement.ViewportCenter, OverlayPlacement.BottomStart,
            ];
            for (int i = 0; i < placements.Length; i++)
            {
                Style ov = Style.Default with
                {
                    Flags = StyleFlags.OverlayPortal,
                    OverlayPlacement = placements[i],
                    OverlayOffsetPx = 4,
                    Width = Dimension.Px(40f),
                    Height = Dimension.Px(20f),
                    Background = ColorToken.FromRgba(60, 60, 80, 255),
                };
                b.OpenBox(in ov, selfId.Value, 220u + (uint)i);
                b.CloseBox();
            }

            // Exercise CanvasOp.ImageRect & PushClipRect in WebGpuInstanceEmitter
            CanvasDrawContext cctx = b.BeginCanvas(
                Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(32f) },
                out uint cNode,
                out _,
                out _,
                selfId.Value,
                250u);
            cctx.PushClipRect(0f, 0f, 64f, 32f);
            cctx.DrawImageRect(new ImageHandle(1u, 1u), 2f, 2f, 24f, 24f);
            cctx.PopClip();
            b.CommitCanvasCommands(cNode, cctx);
            b.EndCanvas();

            b.CloseCol();
        }
    }

    private static void DummyIntFrag(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey, in int ctx) { }

    private sealed class SimpleServiceProvider : IServiceProvider
    {
        private readonly DummySvc _dummy = new();
        public object? GetService(Type serviceType) => serviceType == typeof(DummySvc) ? _dummy : null;
    }

    [Fact]
    public void WebTreeBuilder_ScopedDi_Fragments_Overlays_And_DifferChurn()
    {
        var dom = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(dom);
        var sp = new SimpleServiceProvider();
        host.Components.ConfigureServices(sp, () => new RaviaServiceScopeHandle(sp, null));
        var root = new FragmentAndDiWebComponent();
        host.MountRoot(root);
        Assert.True(dom.TotalPatchesApplied > 40);

        // Trigger phase 2: shrinks list, updates fragments & scoped child
        root.Phase2 = true;
        root.MarkDirty();
        int patchCount = host.RenderFrame();
        Assert.True(patchCount > 0);
        Assert.True(dom.TotalPatchBatches >= 2);

        // Exercise WebFragmentTable growth > 16 entries directly
        var table = new WebFragmentTable();
        for (int i = 0; i < 20; i++)
        {
            var f = new RenderFragment(root, new ComponentId(1u), static (_, ref _, _, _) => { }, (uint)(i + 1));
            table.Register(in f, static (_, ref _, _, _) => { });
            Assert.True(table.TryGet(in f, out _));
        }

        var missing = new RenderFragment(root, new ComponentId(99u), static (_, ref _, _, _) => { }, 999u);
        Assert.False(table.TryGet(in missing, out _));
        var missingTyped = new RenderFragment<int>(root, new ComponentId(99u), DummyIntFrag, 999u);
        Assert.False(table.TryGet(in missingTyped, out _));
        table.Reset();
        Assert.False(table.TryGet(in missing, out _));
    }

    [Fact]
    public async Task BrowserCoreBridges_Clipboard_Preferences_Print_Share_EdgeCases()
    {
        var interop = new InMemoryBrowserInteropBridge();
        var clipboard = new BrowserClipboard(interop);
        Span<byte> buf = stackalloc byte[4];
        Assert.False(clipboard.TryReadUtf8(Span<byte>.Empty, out _));
        Assert.False(clipboard.TryReadUtf8(buf, out _));
        Assert.Null(clipboard.GetText());

        // Multi-byte UTF-8 boundary slicing + cache resize (> 512 bytes)
        string bigUtf8 = new string('é', 400);
        clipboard.SetText(bigUtf8);
        Assert.Equal(bigUtf8, clipboard.GetText());
        Assert.True(clipboard.TryReadUtf8(buf, out int written));
        Assert.True(written is > 0 and <= 4);

        byte[] largeBytes = new byte[1200];
        Array.Fill(largeBytes, (byte)'A');
        clipboard.WriteUtf8(largeBytes);
        Assert.Equal(1200, clipboard.GetText()!.Length);

        // Preferences with sharedName, numeric/bool/double parsing + removal + clear
        var prefs = new BrowserPreferences(interop);
        Assert.True(prefs.IsSupported);
        prefs.SetString("k_str", "hello", "ns");
        Assert.Equal("hello", prefs.GetString("k_str", "def", "ns"));
        prefs.SetInt("k_int", 42, "ns");
        Assert.Equal(42, prefs.GetInt("k_int", 0, "ns"));
        prefs.SetBool("k_bool", true, "ns");
        Assert.True(prefs.GetBool("k_bool", false, "ns"));
        prefs.SetDouble("k_dbl", 3.5, "ns");
        Assert.Equal(3.5, prefs.GetDouble("k_dbl", 0.0, "ns"));
        Assert.True(prefs.ContainsKey("k_str", "ns"));
        prefs.Remove("k_str", "ns");
        Assert.False(prefs.ContainsKey("k_str", "ns"));
        prefs.Clear("ns");

        // Print cancellation & invalid request paths
        var print = new BrowserPrintService(interop);
        Assert.True(print.IsSupported);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        PrintResult cancelled = await print.PrintAsync(new PrintRequest("Job", PrintDocumentKind.PlainText, TextContent: "x"), cts.Token);
        Assert.Equal(PrintStatus.Cancelled, cancelled.Status);

        PrintResult invalidPrint = await print.PrintAsync(new PrintRequest("", PrintDocumentKind.PlainText));
        Assert.Equal(PrintStatus.InvalidRequest, invalidPrint.Status);

        // Safe URI schemes on BrowserLauncher
        var launcher = new BrowserLauncher(interop);
        Assert.True(launcher.IsSupported);
        Assert.True(await launcher.CanOpenAsync(new Uri("https://ravia.dev")));
        Assert.True(await launcher.CanOpenAsync(new Uri("mailto:hi@ravia.dev")));
        Assert.True((await launcher.OpenAsync(new Uri("https://ravia.dev"))).IsOpened);
        Assert.Equal(LauncherStatus.Cancelled, (await launcher.OpenAsync(new Uri("https://ravia.dev"), cts.Token)).Status);
        Assert.Equal(LauncherStatus.Unavailable, (await launcher.OpenFileAsync("/tmp/a.txt")).Status);

        // BrowserConnectivity state transitions & dedup
        var conn = new BrowserConnectivity(interop);
        Assert.True(conn.IsSupported);
        int connEvents = 0;
        conn.ConnectivityChanged += _ => connEvents++;
        conn.NotifyOnlineChanged(true); // same as initial online -> no-op
        conn.NotifyOnlineChanged(false);
        conn.NotifyOnlineChanged(true);
        Assert.Equal(2, connEvents);

        // BrowserShare validation + cancel + presented
        var share = new BrowserShare(interop);
        Assert.True(share.IsSupported);
        Assert.Equal(ShareStatus.Cancelled, (await share.ShareAsync(new ShareRequest(Text: "a"), cts.Token)).Status);
        Assert.Equal(ShareStatus.InvalidRequest, (await share.ShareAsync(new ShareRequest())).Status);
        Assert.Equal(ShareStatus.Presented, (await share.ShareAsync(new ShareRequest(Text: "hi"))).Status);

        // BrowserFileDialog filters + cancel + CanSave
        var dialog = new BrowserFileDialog(interop);
        Assert.True(dialog.IsSupported);
        Assert.False(dialog.CanSave);
        Assert.True((await dialog.OpenAsync(default, cts.Token)).IsCancelled);
        interop.PickerResult = ["/picked.png"];
        var dlgOpts = new OpenFileDialogOptions(
            AllowMultiple: true,
            Filters: [new FileFilter("Images", ["png", ".jpg"])]);
        FileDialogResult picked = await dialog.OpenAsync(dlgOpts);
        Assert.False(picked.IsCancelled);
        Assert.Single(picked.Paths);

        // BrowserWebAuthnBiometrics all outcomes + cancel + invalid
        var bio = new BrowserWebAuthnBiometrics(interop);
        Assert.True(bio.IsSupported);
        Assert.Equal(BiometricAvailability.Unavailable, (await bio.GetCapabilityAsync(cts.Token)).Availability);
        Assert.Equal(BiometricAuthStatus.UserCancelled, (await bio.AuthenticateAsync(new BiometricAuthRequest("Auth"), cts.Token)).Status);
        Assert.Equal(BiometricAuthStatus.InvalidRequest, (await bio.AuthenticateAsync(new BiometricAuthRequest(""))).Status);
        foreach ((string outcome, BiometricAuthStatus expected) in new[]
        {
            ("succeeded", BiometricAuthStatus.Succeeded),
            ("unavailable", BiometricAuthStatus.Unavailable),
            ("failed", BiometricAuthStatus.Failed),
            ("err", BiometricAuthStatus.Error),
        })
        {
            interop.WebAuthnOutcome = outcome;
            Assert.Equal(expected, (await bio.AuthenticateAsync(new BiometricAuthRequest("Verify"))).Status);
        }
    }

    [Fact]
    public async Task WebGpu_FlexLayout_AllJustifyAlignWrapAndAbsoluteModes()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        int wakeups = 0;
        host.SetWakeupCallback(() => wakeups++);
        await host.InitializeAsync("gpu-flex", 400f, 300f, 1f);
        host.MountRoot(new RichWebGpuLayoutComponent());
        Assert.True(backend.SubmittedFrameCount >= 1);
        Assert.True(backend.LastInstanceCount >= 18);
        Assert.False(host.DispatchPointerClick(10f, 10f));
        Assert.False(host.DispatchPointerMove(10f, 10f));
        Assert.False(host.RenderFrame()); // idle
        _ = wakeups;
    }

    [Fact]
    public async Task M7dWebProgram_SelfCheck_And_ShutdownBrowserHosts()
    {
        int code = await Ravia.Samples.M7d.Web.Program.Main(["--self-check"]);
        Assert.Equal(0, code);
        int codeNoArgs = await Ravia.Samples.M7d.Web.Program.Main([]);
        Assert.Equal(0, codeNoArgs);
        Ravia.Samples.M7d.Web.Program.ShutdownBrowserHosts();
    }

    private sealed class AllArenaKindsComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Px(300f), Height = Dimension.Px(300f) };
            b.OpenCol(in root, selfId.Value, 1u);

            Style hidden = Style.Default with { Flags = StyleFlags.DisplayNone };
            b.OpenBox(in hidden, selfId.Value, 2u);
            b.Text(Style.Default, "Hidden"u8, selfId.Value, 3u);
            b.CloseBox();

            Style btn = Style.Default with { Flags = StyleFlags.RoleButton };
            b.OpenBox(in btn, selfId.Value, 4u, interaction: InteractionFlags.Clickable | InteractionFlags.Hoverable, eventSlotId: 1);
            b.Text(Style.Default, "Btn"u8, selfId.Value, 5u);
            b.CloseBox();

            Style scroll = Style.Default with { Flags = StyleFlags.RoleScrollArea };
            b.OpenBox(in scroll, selfId.Value, 6u);
            b.Icon(Style.Default, RaviaIcon.Info, selfId.Value, 7u);
            ImageSource emptySrc = default;
            b.Image(Style.Default, in emptySrc, componentId: selfId.Value, stableKey: 8u);
            VideoProps vp = default;
            b.OpenVideo(Style.Default, in vp, selfId.Value, 9u);
            b.CloseVideo();
            b.OpenGpuViewport(Style.Default, null, selfId.Value, 10u);
            b.CloseGpuViewport();
            b.OpenNativeHost(Style.Default, null, selfId.Value, 11u);
            b.CloseNativeHost();
            CanvasDrawContext cctx = b.BeginCanvas(Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Px(20f) }, out uint cNode, out _, out _, selfId.Value, 12u);
            cctx.FillRect(0f, 0f, 10f, 10f, ColorToken.FromRgba(255, 0, 0, 255));
            b.CommitCanvasCommands(cNode, cctx);
            b.EndCanvas();
            b.CloseBox();

            Style overlay = Style.Default with { Flags = StyleFlags.OverlayPortal, OverlayPlacement = OverlayPlacement.BottomCenter, OverlayOffsetPx = 4 };
            b.OpenBox(in overlay, selfId.Value, 13u);
            b.Text(Style.Default, "OverlayText"u8, selfId.Value, 14u);
            b.CloseBox();

            b.CloseCol();
        }
    }

    private sealed class CompactionStressWebComponent : RaviaComponent, IRaviaWebRenderable
    {
        public string Payload { get; set; } = new string('X', 2048);
        public void Bump() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.Text(Style.Default, "c"u8, selfId.Value, 1u);
        }

        public void RenderWeb(scoped ref WebTreeBuilder w, ComponentId selfId)
        {
            w.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "flex flex-col"u8);
            w.Text(selfId.Value, 2u, "text-sm"u8, $"{Payload}");
            w.TextInput(selfId.Value, 3u, "p-1"u8, Payload, "ph", false, false, false, eventSlotId: 1, InteractionFlags.Focusable);
            w.CloseElement();
        }
    }

    [Fact]
    public void WebFrameArenaTranslator_Compaction_Theme_And_WebTreeTypes_Coverage()
    {
        // 1. WebFrameArenaTranslator covering all ElementKind variants, DisplayNone, and OverlayPortal
        var dom = new InMemoryWebDomBackend();
        dom.SetViewport(800f, 600f);
        Assert.Equal("app", dom.RootElementId);
        using (var host = new RaviaWebHost(dom))
        {
            int wakeups = 0;
            host.SetWakeupCallback(() => wakeups++);
            host.MountRoot<AllArenaKindsComponent>("arena-root");
            Assert.Equal("arena-root", dom.RootElementId);
            string html = dom.RenderHtmlSnapshot();
            Assert.Contains("Btn", html, StringComparison.Ordinal);
            Assert.Contains("OverlayText", html, StringComparison.Ordinal);
            Assert.DoesNotContain("Hidden", html, StringComparison.Ordinal);

            // Toggle theme & verify
            bool prevDark = host.IsDarkTheme;
            host.SetDarkTheme(!prevDark);
            Assert.True(host.RenderFrame() > 0);
            Assert.Equal(!prevDark, dom.IsDarkTheme);
            _ = wakeups;
        }

        // 2. Dual-slab UTF-8 compaction in InMemoryWebDomBackend (> 64 KB cumulative mutations) + string DispatchTextInputEvent
        var dom2 = new InMemoryWebDomBackend();
        using (var host2 = new RaviaWebHost(dom2))
        {
            var comp = new CompactionStressWebComponent();
            ComponentId rootId = host2.MountRoot(comp, "compact-root");
            for (int i = 0; i < 40; i++)
            {
                comp.Payload = new string((char)('A' + (i % 26)), 2048);
                comp.Bump();
                _ = host2.RenderFrame();
            }

            Assert.True(dom2.CompactionCount >= 1);
            _ = host2.DispatchTextInputEvent(rootId.Value, 3u, 1, new string('Z', 700));
            Assert.True(dom2.SyncMapCount == 0);
            Assert.True(dom2.SyncVideoCount == 0);
        }

        // 3. WebTreeTypes equality / hash code coverage
        var s1 = new WebUtf8Slice(4, 10);
        var s2 = new WebUtf8Slice(4, 10);
        var s3 = new WebUtf8Slice(4, 12);
        Assert.True(s1.HasValue);
        Assert.False(WebUtf8Slice.Empty.HasValue);
        Assert.True(s1.Equals(s2));
        Assert.True(s1.Equals((object)s2));
        Assert.False(s1.Equals(s3));
        Assert.False(s1.Equals("x"));
        Assert.Equal(s1.GetHashCode(), s2.GetHashCode());
    }

    private sealed class InteractiveWebGpuOverlayComponent : RaviaComponent
    {
        public int Clicks { get; private set; }
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Px(200f), Height = Dimension.Px(200f) };
            b.OpenCol(in root, selfId.Value, 1u);
            Style btn = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(40f), Background = ColorToken.FromRgba(60, 120, 255, 255) };
            b.OpenBox(in btn, selfId.Value, 2u, interaction: InteractionFlags.Clickable | InteractionFlags.Hoverable, eventSlotId: 1);
            b.Text(Style.Default, "HitBtn"u8, selfId.Value, 3u);
            b.CloseBox();
            Style overlay = Style.Default with { Flags = StyleFlags.OverlayPortal, Position = PositionMode.Absolute, Inset = new Edges(10f, 0f, 0f, 10f), Width = Dimension.Px(50f), Height = Dimension.Px(30f) };
            b.OpenBox(in overlay, selfId.Value, 4u, interaction: InteractionFlags.Clickable | InteractionFlags.Hoverable, eventSlotId: 2);
            b.CloseBox();
            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId is 1 or 2 && e.Kind == UiEventKind.Click)
            {
                Clicks++;
                StateHasChanged();
            }
        }
    }

    [Fact]
    public async Task BrowserWebBridges_And_WebGpuInteractiveHitTest_EdgeCases()
    {
        var interop = new InMemoryBrowserInteropBridge();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var push = new BrowserWebPushService(interop);
        Assert.False((await push.SubscribeAsync("vapid", cts.Token)).Succeeded);
        Assert.False(await push.UnsubscribeAsync(cts.Token));
        Assert.True((await push.SubscribeAsync("BTestVapidKey")).Succeeded);
        Assert.True(await push.UnsubscribeAsync());

        var hist = new BrowserHistoryBridge(interop);
        string? lastLoc = null;
        hist.LocationChanged += u => lastLoc = u;
        hist.PushState("/page1", "P1");
        Assert.Equal(1, hist.CurrentIndex);
        hist.ReplaceState("/page1?clean=1");
        hist.Back();
        hist.SetCanLeavePredicate(() => false);
        Assert.False(hist.HandlePopState("/", 0));
        Assert.False(hist.HandlePopState("/page1?clean=1", 1)); // suppressed rebound
        hist.SetCanLeavePredicate(() => true);
        Assert.True(hist.HandlePopState("/", 0));
        Assert.Equal("/", lastLoc);

        using var ch = new BrowserBroadcastChannel(interop, "sync-test");
        Assert.Equal("sync-test", ch.ChannelName);
        string? received = null;
        ch.MessageReceived += m => received = m;
        ch.PostMessage("hello");
        ch.ReceiveFromPeer("world");
        Assert.Equal("world", received);
        ch.Dispose();
        ch.ReceiveFromPeer("ignored");
        Assert.Equal("world", received);

        var dl = new BrowserFileDownloadBridge(interop);
        Assert.False(await dl.DownloadAsync("report.bin", new byte[] { 1 }, cancellationToken: cts.Token));
        Assert.False(await dl.DownloadAsync("", new byte[] { 1 }));
        Assert.True(await dl.DownloadAsync("report.bin", new byte[] { 1, 2, 3 }));
        Assert.Single(interop.Downloads);

        using var backend = new MockWebGpuBackend();
        using var gpuHost = new RaviaWebGpuHost(backend);
        Assert.False(gpuHost.DispatchPointerClick(5f, 5f));
        Assert.False(gpuHost.DispatchPointerMove(5f, 5f));
        await gpuHost.InitializeAsync("gpu-hit", 200f, 200f, 1f);
        var root = new InteractiveWebGpuOverlayComponent();
        gpuHost.MountRoot(root);
        Assert.True(gpuHost.DispatchPointerMove(20f, 20f));
        Assert.False(gpuHost.DispatchPointerMove(20f, 20f)); // same hover -> no change
        Assert.True(gpuHost.DispatchPointerClick(20f, 20f)); // hits overlay
        Assert.True(gpuHost.DispatchPointerClick(80f, 20f)); // hits base btn
        Assert.True(gpuHost.DispatchPointerMove(190f, 190f)); // leave hover
        Assert.Equal(2, root.Clicks);

        // Exercise WebTreeDiffer.DecodePatches (empty + populated > 80 nodes) & scratch capacity growth
        Assert.Empty(WebTreeDiffer.DecodePatches(ReadOnlySpan<byte>.Empty));
        var rec = new RecordingDomBackend();
        using var recHost = new RaviaWebHost(rec);
        recHost.MountRoot<ManyItemsWebComponent>("rec-root");
        Assert.True(rec.DecodedPatches.Count >= 80);
    }

    private sealed class RecordingDomBackend : IRaviaWebDomBackend
    {
        public List<WebDomPatch> DecodedPatches { get; } = new();
        public void MountRootElement(string rootElementId) { }
        public void ApplyBinaryPatches(ReadOnlySpan<byte> commandBuffer) =>
            DecodedPatches.AddRange(WebTreeDiffer.DecodePatches(commandBuffer));
        public LayoutBox GetViewportBounds() => new(0f, 0f, 800f, 600f, 800f, 600f);
        public void Dispose() { }
    }

    private sealed class ManyItemsWebComponent : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.Text(Style.Default, "m"u8, selfId.Value, 1u);
        }

        public void RenderWeb(scoped ref WebTreeBuilder w, ComponentId selfId)
        {
            w.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "flex flex-col"u8);
            for (uint i = 0; i < 80; i++)
            {
                w.Text(selfId.Value, 100u + i, "text-xs"u8, $"Row-{i}");
            }

            w.CloseElement();
        }
    }
}
