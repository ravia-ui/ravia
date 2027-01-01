using Ravia.Controls;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Samples.M14.Tests;

public sealed class LaneCW7aControlsSoftwareParityTests
{
    private static readonly VisualLintOptions AllVisualLintRules = new() { Rules = VisualLintRule.All };

    private static async Task AssertLightAndDarkNoVisualIssuesAsync(RaviaTestHost host, VisualLintOptions? options = null)
    {
        VisualLintOptions effective = options ?? AllVisualLintRules;
        await host.SetThemeAsync(RaviaThemeMode.Dark);
        await host.WaitForSettledAsync();
        host.AssertNoVisualIssues(effective);

        await host.SetThemeAsync(RaviaThemeMode.Light);
        await host.WaitForSettledAsync();
        host.AssertNoVisualIssues(effective);
    }

    private sealed class CoreControlsScene : RaviaComponent
    {
        private static readonly TabItem[] s_tabs =
        [
            new("overview", "Overview"),
            new("metrics", "Metrics"),
            new("audit", "Audit"),
        ];

        private static readonly RaviaCallbackDelegate<bool> s_chk1Thunk = static (o, v) => { var s = (CoreControlsScene)o; s.StandaloneChecked = v; s.StateHasChanged(); };
        private static readonly RaviaCallbackDelegate<bool> s_chk2Thunk = static (o, v) => { var s = (CoreControlsScene)o; s.LabeledChecked = v; s.StateHasChanged(); };
        private static readonly RaviaCallbackDelegate<bool> s_swThunk = static (o, v) => { var s = (CoreControlsScene)o; s.SwitchOn = v; s.StateHasChanged(); };
        private static readonly RaviaCallbackDelegate<double> s_sliderThunk = static (o, v) => { var s = (CoreControlsScene)o; s.SliderVal = v; s.StateHasChanged(); };
        private static readonly RaviaCallbackDelegate<string?> s_tabThunk = static (o, v) => { var s = (CoreControlsScene)o; s.SelectedTab = v ?? "overview"; s.StateHasChanged(); };
        private static readonly RenderFragmentDelegate<TabItem> s_tabBodyThunk = static (object _, scoped ref FrameBuilder b, ComponentId _, uint _, in TabItem tab) =>
        {
            Style tStyle = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in tStyle, $"Tab panel: {tab.Label}");
        };

        private readonly RaviaCallback<bool> _chk1Cb;
        private readonly RaviaCallback<bool> _chk2Cb;
        private readonly RaviaCallback<bool> _swCb;
        private readonly RaviaCallback<double> _sliderCb;
        private readonly RaviaCallback<string?> _tabCb;

        public bool StandaloneChecked { get; set; } = true;
        public bool LabeledChecked { get; set; } = true;
        public bool SwitchOn { get; set; } = true;
        public double SliderVal { get; set; } = 45.0;
        public string SelectedTab { get; set; } = "overview";

        public CoreControlsScene()
        {
            _chk1Cb = new RaviaCallback<bool>(this, s_chk1Thunk);
            _chk2Cb = new RaviaCallback<bool>(this, s_chk2Thunk);
            _swCb = new RaviaCallback<bool>(this, s_swThunk);
            _sliderCb = new RaviaCallback<double>(this, s_sliderThunk);
            _tabCb = new RaviaCallback<string?>(this, s_tabThunk);
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.OpenBox(in rootStyle, selfId.Value, 1u);

            Style row = Style.Default with { Direction = FlexDirection.Row, AlignItems = AlignItems.Center, GapColumn = 12f, FlexWrap = FlexWrap.Wrap, Width = Dimension.Percent(100f) };
            _ = b.OpenBox(in row);

            if (!b.TryGetChild(selfId, 10u, 0u, out Checkbox? chk1, out ComponentId chk1Id))
            {
                chk1 = new Checkbox();
                chk1Id = b.MountChild(selfId, 10u, 0u, chk1);
            }

            chk1.Value = StandaloneChecked;
            chk1.ValueChanged = _chk1Cb;
            chk1.AriaLabel = "Standalone CPU checkbox";
            chk1.TestId = "standalone-chk";
            b.RenderChild(chk1, chk1Id, paramsChanged: true);

            if (!b.TryGetChild(selfId, 11u, 0u, out Checkbox? chk2, out ComponentId chk2Id))
            {
                chk2 = new Checkbox();
                chk2Id = b.MountChild(selfId, 11u, 0u, chk2);
            }

            chk2.Value = LabeledChecked;
            chk2.ValueChanged = _chk2Cb;
            chk2.Label = "CPU Verified";
            chk2.TestId = "labeled-chk";
            b.RenderChild(chk2, chk2Id, paramsChanged: true);

            if (!b.TryGetChild(selfId, 12u, 0u, out Switch? sw, out ComponentId swId))
            {
                sw = new Switch();
                swId = b.MountChild(selfId, 12u, 0u, sw);
            }

            sw.Value = SwitchOn;
            sw.ValueChanged = _swCb;
            sw.Label = "Reduced CPU";
            sw.TestId = "core-switch";
            b.RenderChild(sw, swId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 13u, 0u, out Spinner? spinner, out ComponentId spinnerId))
            {
                spinner = new Spinner();
                spinnerId = b.MountChild(selfId, 13u, 0u, spinner);
            }

            spinner.Active = false;
            spinner.TestId = "idle-spinner";
            b.RenderChild(spinner, spinnerId, paramsChanged: false);

            b.CloseBox();

            if (!b.TryGetChild(selfId, 14u, 0u, out Slider? slider, out ComponentId sliderId))
            {
                slider = new Slider();
                sliderId = b.MountChild(selfId, 14u, 0u, slider);
            }

            slider.Min = 0.0;
            slider.Max = 100.0;
            slider.Step = 5.0;
            slider.Value = SliderVal;
            slider.ValueChanged = _sliderCb;
            slider.ShowValueLabel = true;
            slider.AriaLabel = "Core slider";
            slider.TestId = "core-slider";
            slider.Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f));
            b.RenderChild(slider, sliderId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 15u, 0u, out Tabs? tabs, out ComponentId tabsId))
            {
                tabs = new Tabs();
                tabsId = b.MountChild(selfId, 15u, 0u, tabs);
            }

            tabs.Items = s_tabs;
            tabs.SelectedId = SelectedTab;
            tabs.SelectedIdChanged = _tabCb;
            tabs.TabTemplate = new RenderFragment<TabItem>(this, selfId, s_tabBodyThunk);
            tabs.TestId = "core-tabs";
            tabs.Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithFlexGrow(1f);
            b.RenderChild(tabs, tabsId, paramsChanged: true);

            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e) { _ = slotId; _ = e; }
    }

    [Fact]
    public async Task MustFail1_SharedFormAndCoreControls_CpuCapabilities_LayoutInputAndZeroVisualIssues()
    {
        // 1. M14SharedFormScene inside M14ShowcaseShell(tab 0) under SoftwareOnly (RenderCapabilities.None, zero wgpu).
        using (RaviaTestHost<M14ShowcaseShell> formHost = RaviaTestHost.CreateSoftwareOnly(
            new M14ShowcaseShell(initialTab: 0, requestedMode: RaviaRendererMode.SoftwareOnly),
            logicalWidth: 960f,
            logicalHeight: 620f))
        {
            formHost.AssertNoWgpuInitialized();
            Assert.Equal(RenderCapabilities.None, formHost.ActiveCapabilities);

            await AssertLightAndDarkNoVisualIssuesAsync(formHost);

            await formHost.EnterTextAsync(UiTarget.ByKey("m14-note-input"), "CPU parity typing");
            await formHost.TapAsync(UiTarget.ByKey("m14-submit-btn"));
            Assert.Equal("Submitted", (await formHost.FindByKeyAsync("m14-shared-status"))?.Text);

            // Tab & Shift+Tab focus traversal.
            await formHost.SendKeyAsync(KeyCode.Tab, KeyModifiers.None, isRepeat: false);
            await formHost.SendKeyAsync(KeyCode.Tab, KeyModifiers.Shift, isRepeat: false);

            // Virtualized scroll works under SoftwareOnly.
            UiElementRef? scrollEl = await formHost.FindByKeyAsync("m14-virtual-scroll");
            Assert.NotNull(scrollEl);
            _ = await formHost.ScrollUntilVisibleAsync(UiTarget.ByKey("m14-virtual-scroll"), UiTarget.ByText("Item #15"));
            await formHost.WaitForSettledAsync();

            await formHost.TapAsync(UiTarget.ByKey("m14-reset-btn"));
            Assert.Equal("Ready", (await formHost.FindByKeyAsync("m14-shared-status"))?.Text);
            var scrolledLintRules = new VisualLintOptions { Rules = VisualLintRule.All & ~VisualLintRule.ChildOverflow };
            await AssertLightAndDarkNoVisualIssuesAsync(formHost, scrolledLintRules);
        }

        // 2. Core controls: Slider, Switch, Checkbox (standalone Touch >= 44x44 pt + Surface checkmark), Tabs, Spinner Active=false.
        using (RaviaTestHost<CoreControlsScene> ctrlHost = RaviaTestHost.CreateSoftwareOnly(
            new CoreControlsScene(),
            logicalWidth: 960f,
            logicalHeight: 620f))
        {
            ctrlHost.AssertNoWgpuInitialized();
            await AssertLightAndDarkNoVisualIssuesAsync(ctrlHost);

            // Spinner Active=false releases all leases (0 active animations).
            Assert.Equal(0, ctrlHost.ComponentHost.Animations.ActiveCount);
            ctrlHost.AssertIdleZeroRenders();

            // Verify checked Checkbox icon uses ThemeColorId.Surface (WCAG non-text contrast fix A2).
            bool foundSurfaceCheckIcon = false;
            foreach (ref readonly ElementNode node in ctrlHost.Arena.ActiveNodes)
            {
                if (node.Kind == ElementKind.Icon &&
                    node.Style.TextColor == ColorToken.FromTheme(ThemeColorId.Surface))
                {
                    foundSurfaceCheckIcon = true;
                    break;
                }
            }

            Assert.True(foundSurfaceCheckIcon, "Checked Checkbox must render check glyph in ThemeColorId.Surface.");

            // Switch to Touch modality (390x844) and assert standalone label-less Checkbox >= 44x44 pt + 0 visual issues.
            await ctrlHost.SetViewportAsync(390f, 844f, dpiScale: 1f, modality: InputModality.Touch);
            await AssertLightAndDarkNoVisualIssuesAsync(ctrlHost);

            UiElementRef? standaloneChk = await ctrlHost.FindByKeyAsync("standalone-chk");
            Assert.NotNull(standaloneChk);
            Assert.True(
                standaloneChk.Bounds.Width >= 44f && standaloneChk.Bounds.Height >= 44f,
                $"Standalone Touch Checkbox must be >= 44x44 pt, got {standaloneChk.Bounds.Width:F1}x{standaloneChk.Bounds.Height:F1}.");
        }
    }

    [Fact]
    public async Task SelectionArea_ImmediateRenderOnDragDoubleClickSelectAllAndClear_ZeroGc()
    {
        using RaviaTestHost<M14ShowcaseShell> host = RaviaTestHost.CreateSoftwareOnly(
            new M14ShowcaseShell(initialTab: 2, requestedMode: RaviaRendererMode.SoftwareOnly),
            logicalWidth: 960f,
            logicalHeight: 620f);
        host.AssertNoWgpuInitialized();
        await host.WaitForSettledAsync();
        host.AssertIdleZeroRenders();

        UiElementRef? areaRef = await host.FindByKeyAsync("lane-c-selection");
        Assert.NotNull(areaRef);
        int baselineHighlights = host.Arena.ActiveSelectionHighlights.Length;
        float y = areaRef.Bounds.Y + (areaRef.Bounds.Height * 0.5f);
        float xStart = areaRef.Bounds.X + 14f;
        float xEnd = areaRef.Bounds.X + 160f;

        // 1. Pointer drag across SelectionArea must immediately mark dirty & trigger FullRender (no delay!) and emit highlights.
        long rendersBeforeDown = host.Controller.FullRenderCount;
        var downEvt = new PointerInputEvent(PointerEventKind.Down, xStart, y, PointerButton.Primary, KeyModifiers.None, clickCount: 1);
        _ = host.Controller.HandlePointerEvent(in downEvt);
        _ = host.Controller.StepIfDirty();

        long rendersBeforeDrag = host.Controller.FullRenderCount;
        var moveEvt = new PointerInputEvent(PointerEventKind.Move, xEnd, y, PointerButton.Primary, KeyModifiers.None);
        Assert.True(host.Controller.HandlePointerEvent(in moveEvt));
        FrameStepResult dragStep = host.Controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, dragStep.Kind);
        Assert.True(host.Controller.FullRenderCount > rendersBeforeDrag, "Pointer drag inside SelectionArea must trigger an immediate render.");
        Assert.Equal(baselineHighlights + 1, host.Arena.ActiveSelectionHighlights.Length);
        Assert.False(string.IsNullOrEmpty(host.GetSelectedText()));

        var upEvt = new PointerInputEvent(PointerEventKind.Up, xEnd, y, PointerButton.Primary, KeyModifiers.None);
        _ = host.Controller.HandlePointerEvent(in upEvt);
        _ = host.Controller.StepIfDirty();

        // 2. Escape must immediately clear selection and render.
        long rendersBeforeEsc = host.Controller.FullRenderCount;
        Assert.True(host.Controller.HandleKeyDown(KeyCode.Escape, KeyModifiers.None));
        FrameStepResult escStep = host.Controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, escStep.Kind);
        Assert.True(host.Controller.FullRenderCount > rendersBeforeEsc);
        Assert.Equal(baselineHighlights, host.Arena.ActiveSelectionHighlights.Length);
        Assert.False(host.ComponentHost.SelectionAreas.HasAnySelection);
        Assert.Equal(string.Empty, host.GetSelectedText());

        // 3. Double-click must immediately select word and render.
        long rendersBeforeDbl = host.Controller.FullRenderCount;
        var dblDown = new PointerInputEvent(PointerEventKind.Down, xStart + 18f, y, PointerButton.Primary, KeyModifiers.None, clickCount: 2);
        Assert.True(host.Controller.HandlePointerEvent(in dblDown));
        FrameStepResult dblStep = host.Controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, dblStep.Kind);
        Assert.True(host.Controller.FullRenderCount > rendersBeforeDbl);
        Assert.Equal(baselineHighlights + 1, host.Arena.ActiveSelectionHighlights.Length);
        var dblUp = new PointerInputEvent(PointerEventKind.Up, xStart + 18f, y, PointerButton.Primary, KeyModifiers.None);
        _ = host.Controller.HandlePointerEvent(in dblUp);
        _ = host.Controller.StepIfDirty();

        // 4. Cmd+A must immediately select all text in the active SelectionArea and render.
        long rendersBeforeSelectAll = host.Controller.FullRenderCount;
        Assert.True(host.Controller.HandleKeyDown(KeyCode.A, KeyModifiers.Meta));
        FrameStepResult selectAllStep = host.Controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, selectAllStep.Kind);
        Assert.True(host.Controller.FullRenderCount > rendersBeforeSelectAll);
        Assert.Equal(baselineHighlights + 1, host.Arena.ActiveSelectionHighlights.Length);
        Assert.Contains("Selectable CPU text", host.GetSelectedText(), StringComparison.Ordinal);

        // 5. Clicking outside clears selection immediately and renders.
        long rendersBeforeOutside = host.Controller.FullRenderCount;
        var outsideDown = new PointerInputEvent(PointerEventKind.Down, areaRef.Bounds.X, areaRef.Bounds.Y - 8f, PointerButton.Primary, KeyModifiers.None, clickCount: 1);
        Assert.True(host.Controller.HandlePointerEvent(in outsideDown));
        FrameStepResult outsideStep = host.Controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, outsideStep.Kind);
        Assert.True(host.Controller.FullRenderCount > rendersBeforeOutside);
        Assert.Equal(baselineHighlights, host.Arena.ActiveSelectionHighlights.Length);
        Assert.False(host.ComponentHost.SelectionAreas.HasAnySelection);

        var outsideUp = new PointerInputEvent(PointerEventKind.Up, areaRef.Bounds.X, areaRef.Bounds.Y - 8f, PointerButton.Primary, KeyModifiers.None);
        _ = host.Controller.HandlePointerEvent(in outsideUp);
        _ = host.Controller.StepIfDirty();

        // 6. Steady-state 0 B GC on repeated drag updates & idle 0 renders afterwards.
        var warmDown = new PointerInputEvent(PointerEventKind.Down, xStart, y, PointerButton.Primary, KeyModifiers.None, clickCount: 1);
        _ = host.Controller.HandlePointerEvent(in warmDown);
        _ = host.Controller.StepIfDirty();
        for (int i = 0; i < 4; i++)
        {
            var m = new PointerInputEvent(PointerEventKind.Move, xStart + 30f + (i * 20f), y, PointerButton.Primary, KeyModifiers.None);
            _ = host.Controller.HandlePointerEvent(in m);
            _ = host.Controller.StepIfDirty();
        }

        bool allFullRender = true;
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            float px = xStart + 20f + ((i % 5) * 28f);
            var m = new PointerInputEvent(PointerEventKind.Move, px, y, PointerButton.Primary, KeyModifiers.None);
            _ = host.Controller.HandlePointerEvent(in m);
            FrameStepResult s = host.Controller.StepIfDirty();
            if (s.Kind != FrameStepKind.FullRender)
            {
                allFullRender = false;
            }
        }

        long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        Assert.True(allFullRender, "Every SelectionArea drag update must produce FrameStepKind.FullRender.");
        Assert.Equal(0L, allocDelta);

        var warmUp = new PointerInputEvent(PointerEventKind.Up, xEnd, y, PointerButton.Primary, KeyModifiers.None);
        _ = host.Controller.HandlePointerEvent(in warmUp);
        _ = host.Controller.StepIfDirty();
        Assert.True(rendersBeforeDown >= 1);
        host.AssertIdleZeroRenders();
    }
}
