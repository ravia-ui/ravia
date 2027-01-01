using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class M4b2bPickersMediaAndFormTests
{
    private static void WaitUntilSheetResult(Func<bool> predicate, FrameLoopController controller)
    {
        // OverlayEntry<TResult> completes via TaskCreationOptions.RunContinuationsAsynchronously,
        // so in synchronous xUnit tests without a UI SynchronizationContext the ShowSheetAsync
        // continuation runs on the ThreadPool. Drain it deterministically before asserting.
        bool settled = SpinWait.SpinUntil(
            () =>
            {
                _ = controller.StepIfDirty();
                return predicate();
            },
            TimeSpan.FromSeconds(2));
        _ = controller.StepIfDirty();
        Assert.True(settled, "Timed out waiting for async sheet continuation to commit result.");
    }

    private sealed class LayoutMockRenderer(RaviaGpuContext ctx) : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RedrawCached() => default;

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            ctx.ComputeLayout(arena);
            return new RaviaRenderStats(1u, arena.NodeCount, 0u, 0u);
        }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            ctx.ComputeLayout(arena);
            return true;
        }
    }

    private sealed class PickerHarness : RaviaComponent
    {
        private static readonly SelectOption[] s_options =
        [
            new("alpha", "Alpha", Description: "First item"),
            new("beta", "Beta", IsDisabled: true, Description: "Second item"),
            new("gamma", "Gamma", Description: "Third item"),
            new("delta", "Delta", Description: "Fourth item"),
        ];

        private static readonly RenderFragmentDelegate s_hostChild = static (owner, ref b, ownerId, _) =>
            ((PickerHarness)owner).RenderInsideHost(ref b, ownerId);

        private static readonly RaviaCallbackDelegate<string?> s_onSelect = static (o, v) =>
        {
            var h = (PickerHarness)o;
            h.SelectChangeCount++;
            h.SelectedValue = v;
            h.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<DateOnly?> s_onDate = static (o, v) =>
        {
            var h = (PickerHarness)o;
            h.SelectedDate = v;
            h.StateHasChanged();
        };

        public OverlayController Overlays { get; } = new();
        public bool ShowSelect { get; set; } = true;
        public bool SelectDisabled { get; set; }
        public bool DatePickerDisabled { get; set; }
        public int SelectChangeCount { get; private set; }
        public string? SelectedValue { get; set; } = "alpha";
        public DateOnly? SelectedDate { get; set; } = new DateOnly(2024, 2, 29);
        public string DateFormat { get; set; } = "yyyy-MM-dd";
        public PickerPresentationMode Presentation { get; set; } = PickerPresentationMode.Auto;

        public ComponentId SelectId { get; private set; }
        public ComponentId DatePickerId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out OverlayHost? host, out ComponentId hostId))
            {
                host = new OverlayHost();
                hostId = b.MountChild(selfId, 1u, 0u, host);
            }

            host.Controller = Overlays;
            host.ChildContent = new RenderFragment(this, selfId, s_hostChild);
            b.RenderChild(host, hostId, paramsChanged: false, forceRender: true);
        }

        private void RenderInsideHost(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                GapRow = 12f,
                Padding = new Edges(12f, 12f, 12f, 12f),
            };
            _ = b.OpenBox(in root);

            if (ShowSelect)
            {
                if (!b.TryGetChild(selfId, 2u, 0u, out Select? sel, out ComponentId selId))
                {
                    sel = new Select();
                    selId = b.MountChild(selfId, 2u, 0u, sel);
                }

                SelectId = selId;
                sel.Options = s_options;
                sel.Value = SelectedValue;
                sel.ValueChanged = new RaviaCallback<string?>(this, s_onSelect);
                sel.Searchable = true;
                sel.Clearable = true;
                sel.Disabled = SelectDisabled;
                sel.Presentation = Presentation;
                sel.AriaLabel = "Region";
                b.RenderChild(sel, selId, paramsChanged: true);
            }

            if (!b.TryGetChild(selfId, 3u, 0u, out DatePicker? dp, out ComponentId dpId))
            {
                dp = new DatePicker();
                dpId = b.MountChild(selfId, 3u, 0u, dp);
            }

            DatePickerId = dpId;
            dp.Value = SelectedDate;
            dp.ValueChanged = new RaviaCallback<DateOnly?>(this, s_onDate);
            dp.Clearable = true;
            dp.Disabled = DatePickerDisabled;
            dp.DateFormat = DateFormat;
            dp.Presentation = Presentation;
            dp.AriaLabel = "Launch Date";
            b.RenderChild(dp, dpId, paramsChanged: true);

            b.CloseBox();
        }
    }

    private sealed class CalendarHarness : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<DateOnly?> s_onDate = static (o, v) =>
        {
            var h = (CalendarHarness)o;
            h.Value = v;
            h.StateHasChanged();
        };

        public DateOnly? Value { get; set; } = new DateOnly(2024, 2, 29);
        public DateOnly? MinDate { get; set; }
        public DateOnly? MaxDate { get; set; }
        public DayOfWeek FirstDay { get; set; } = DayOfWeek.Monday;
        public ComponentId CalendarId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Px(340f), Height = Dimension.Px(420f), Padding = new Edges(8f, 8f, 8f, 8f) };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 1u, 0u, out Calendar? cal, out ComponentId calId))
            {
                cal = new Calendar();
                calId = b.MountChild(selfId, 1u, 0u, cal);
            }

            CalendarId = calId;
            cal.Value = Value;
            cal.ValueChanged = new RaviaCallback<DateOnly?>(this, s_onDate);
            cal.MinDate = MinDate;
            cal.MaxDate = MaxDate;
            cal.FirstDayOfWeek = FirstDay;
            b.RenderChild(cal, calId, paramsChanged: true);

            b.CloseBox();
        }
    }

    private sealed class MediaHarness : RaviaComponent
    {
        private static void RenderSlide(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey, in int idx)
        {
            var h = (MediaHarness)owner;
            h.RenderedSlideIndices.Add(idx);
            Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.Box(in s);
        }

        private static readonly RenderFragmentDelegate<int> s_slideThunk = RenderSlide;

        private static readonly RaviaCallbackDelegate<int> s_onIndex = static (o, idx) =>
        {
            var h = (MediaHarness)o;
            h.ActiveIndex = idx;
            h.StateHasChanged();
        };

        public int ItemCount { get; set; } = 100;
        public int ActiveIndex { get; set; }
        public bool Loop { get; set; }
        public List<int> RenderedSlideIndices { get; } = new();
        public ComponentId CarouselId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderedSlideIndices.Clear();
            Style root = Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(260f), Direction = FlexDirection.Column };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 1u, 0u, out Carousel? carousel, out ComponentId cId))
            {
                carousel = new Carousel();
                cId = b.MountChild(selfId, 1u, 0u, carousel);
            }

            CarouselId = cId;
            carousel.ItemCount = ItemCount;
            carousel.ActiveIndex = ActiveIndex;
            carousel.ActiveIndexChanged = new RaviaCallback<int>(this, s_onIndex);
            carousel.Loop = Loop;
            carousel.ShowIndicators = true;
            carousel.ShowArrows = true;
            carousel.ItemTemplate = new RenderFragment<int>(this, selfId, s_slideThunk);
            carousel.Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithHeight(Dimension.Px(220f));
            b.RenderChild(carousel, cId, paramsChanged: true);

            b.CloseBox();
        }
    }

    private sealed class FormHarness : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_formBody = static (owner, ref b, ownerId, _) =>
            ((FormHarness)owner).RenderBody(ref b, ownerId);

        private static readonly RaviaCallbackDelegate s_onValid = static o => ((FormHarness)o).ValidCount++;
        private static readonly RaviaCallbackDelegate s_onInvalid = static o => ((FormHarness)o).InvalidCount++;

        public FormContext? Context { get; set; }
        public bool ShowForm { get; set; } = true;
        public bool OnlyWhenTouchedOrSubmitted { get; set; } = true;
        public int ValidCount { get; private set; }
        public int InvalidCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Px(360f), Height = Dimension.Px(200f), Direction = FlexDirection.Column };
            _ = b.OpenBox(in root);

            if (ShowForm)
            {
                if (!b.TryGetChild(selfId, 1u, 0u, out Form? form, out ComponentId formId))
                {
                    form = new Form();
                    formId = b.MountChild(selfId, 1u, 0u, form);
                }

                form.Context = Context;
                form.OnValidSubmit = new RaviaCallback(this, s_onValid);
                form.OnInvalidSubmit = new RaviaCallback(this, s_onInvalid);
                form.ChildContent = new RenderFragment(this, selfId, s_formBody);
                b.RenderChild(form, formId, paramsChanged: true, forceRender: true);
            }

            b.CloseBox();
        }

        private void RenderBody(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild(selfId, 2u, 0u, out ValidationMessage? msg, out ComponentId msgId))
            {
                msg = new ValidationMessage();
                msgId = b.MountChild(selfId, 2u, 0u, msg);
            }

            msg.Field = "Email";
            msg.OnlyWhenTouchedOrSubmitted = OnlyWhenTouchedOrSubmitted;
            b.RenderChild(msg, msgId, paramsChanged: true, forceRender: true);
        }
    }

    [Fact]
    public void Select_ExpandedPopover_SearchAndKeyboard_AndCompactAdaptiveSheet_AndClearSiblingA11y()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new PickerHarness();
        var scene = new ComponentScene<PickerHarness>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(960f, 640f, 1f));
        _ = controller.StepIfDirty();

        AccessibilityNode[] nodes0 = AccessibilityTreeBuilder.Build(arena, scene.Host, scene.Interaction).Nodes.ToArray();
        Assert.Contains(nodes0, n => n.Role == AccessibilityRole.ComboBox && n.Value == "Alpha");
        Assert.Contains(nodes0, n => n.Role == AccessibilityRole.Button && n.Label == "Clear selection");

        LayoutBox triggerBox = M4b2bInputsAndFeedbackTests.FindBox(arena, root.SelectId.Value, 0x5345_4C54u);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, triggerBox.X + 10f, triggerBox.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, triggerBox.X + 10f, triggerBox.Y + 10f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.False(root.Overlays.HasOpenModal);

        LayoutBox searchBox = M4b2bInputsAndFeedbackTests.FindBox(arena, root.SelectId.Value, 0x5345_4C53u);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, searchBox.X + 10f, searchBox.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, searchBox.X + 10f, searchBox.Y + 10f, PointerButton.Primary));
        _ = controller.StepIfDirty();

        // Type non-matching filter to render empty-state branch, then backspace and select "gamma".
        _ = controller.HandleTextInput("zzzz"u8);
        _ = controller.StepIfDirty();
        _ = controller.HandleKeyDown(KeyCode.A, KeyModifiers.Control);
        _ = controller.HandleTextInput("gam"u8);
        // Space inside search box must insert space into filter text (not commit selection!).
        _ = controller.HandleTextInput(" "u8);
        _ = controller.StepIfDirty();
        Assert.Equal("alpha", root.SelectedValue);
        // Home/End stay inside TextInput cursor, while Backspace restores "gam", then Enter fires ValueChanged ONCE!
        _ = controller.HandleKeyDown(KeyCode.Home, KeyModifiers.None);
        _ = controller.HandleKeyDown(KeyCode.End, KeyModifiers.None);
        _ = controller.HandleKeyDown(KeyCode.Backspace, KeyModifiers.None);
        _ = controller.StepIfDirty();
        int beforeEnterCount = root.SelectChangeCount;
        _ = controller.HandleKeyDown(KeyCode.Enter, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal("gamma", root.SelectedValue);
        Assert.Equal(beforeEnterCount + 1, root.SelectChangeCount);

        // Immediately while popover is exiting, closing portal MUST NOT trap focus or occlude hits!
        Assert.False(HitTester.TryFindTopmostOverlay(arena, StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap, out _));

        // Reopen Select popover -> search buffer MUST have reset to empty!
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, triggerBox.X + 10f, triggerBox.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, triggerBox.X + 10f, triggerBox.Y + 10f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        if (scene.Host.TextInputStates.TryGetTextUtf8(root.SelectId.Value, 0x5345_4C53u, out ReadOnlySpan<byte> reopenedSearch))
        {
            Assert.Empty(reopenedSearch.ToArray());
        }

        // Flipping Disabled=true while popover is open must close the portal cleanly (never trap focus!).
        root.SelectDisabled = true;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        Assert.False(HitTester.TryFindTopmostOverlay(arena, StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap, out _));
        root.SelectDisabled = false;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();

        // Click Clear sibling button -> resets SelectedValue to null.
        LayoutBox clearBox = M4b2bInputsAndFeedbackTests.FindBox(arena, root.SelectId.Value, 0x5345_4C43u);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, clearBox.X + 6f, clearBox.Y + 6f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, clearBox.X + 6f, clearBox.Y + 6f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.Null(root.SelectedValue);

        // Open Select via keyboard Down/Up/Home/End/Click option on trigger & popover!
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, triggerBox.X + 10f, triggerBox.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, triggerBox.X + 10f, triggerBox.Y + 10f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        _ = controller.HandleKeyDown(KeyCode.Down, KeyModifiers.None);
        _ = controller.HandleKeyDown(KeyCode.Up, KeyModifiers.None);
        _ = controller.HandleKeyDown(KeyCode.Home, KeyModifiers.None);
        _ = controller.HandleKeyDown(KeyCode.End, KeyModifiers.None);
        _ = controller.StepIfDirty();
        // Click "delta" option row directly in the popover (index 3 -> key 0x534C_4F50u ^ 4u).
        LayoutBox deltaOpt = M4b2bInputsAndFeedbackTests.FindBox(arena, root.SelectId.Value, 0x534C_4F50u ^ 4u);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, deltaOpt.X + 10f, deltaOpt.Y + 10f, PointerButton.None));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, deltaOpt.X + 10f, deltaOpt.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, deltaOpt.X + 10f, deltaOpt.Y + 10f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.Equal("delta", root.SelectedValue);

        // Resize to Compact (390pt) -> Select opens an adaptive bottom sheet via IOverlayService!
        _ = controller.HandleResize(ViewportMetrics.FromLogical(390f, 700f, 1f));
        _ = controller.StepIfDirty();
        LayoutBox compactTrigger = M4b2bInputsAndFeedbackTests.FindBox(arena, root.SelectId.Value, 0x5345_4C54u);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, compactTrigger.X + 10f, compactTrigger.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, compactTrigger.X + 10f, compactTrigger.Y + 10f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.True(root.Overlays.HasOpenModal);

        // Filter inside SelectSheetModal search input, then select "gamma"!
        ReadOnlySpan<ElementNode> sheetNodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> sheetBoxes = arena.ActiveLayoutBoxes;
        LayoutBox sheetSearchBox = default;
        LayoutBox gammaSheetBox = default;
        bool foundSearch = false;
        bool foundGamma = false;
        for (int i = 0; i < sheetNodes.Length; i++)
        {
            if (sheetNodes[i].StableKey == 0x5353_4D53u)
            {
                sheetSearchBox = sheetBoxes[i];
                foundSearch = true;
            }
            else if (sheetNodes[i].StableKey == (0x5353_4F50u ^ 3u))
            {
                gammaSheetBox = sheetBoxes[i];
                foundGamma = true;
            }
        }

        Assert.True(foundSearch);
        Assert.True(foundGamma);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, sheetSearchBox.X + 10f, sheetSearchBox.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, sheetSearchBox.X + 10f, sheetSearchBox.Y + 10f, PointerButton.Primary));
        _ = controller.HandleTextInput("gam"u8);
        _ = controller.StepIfDirty();
        // Re-locate filtered gamma option row and click it.
        sheetNodes = arena.ActiveNodes;
        sheetBoxes = arena.ActiveLayoutBoxes;
        for (int i = 0; i < sheetNodes.Length; i++)
        {
            if (sheetNodes[i].StableKey == (0x5353_4F50u ^ 3u))
            {
                gammaSheetBox = sheetBoxes[i];
                break;
            }
        }

        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, gammaSheetBox.X + 10f, gammaSheetBox.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, gammaSheetBox.X + 10f, gammaSheetBox.Y + 10f, PointerButton.Primary));
        WaitUntilSheetResult(() => root.SelectedValue == "gamma", controller);
        Assert.Equal("gamma", root.SelectedValue);
        Assert.False(root.Overlays.HasOpenModal);

        // Let Sheet 1 finish its exit animation cleanly before reopening Sheet 2.
        for (int f = 0; f < 30 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        // Reopen sheet and click Clear button inside SelectSheetModal!
        compactTrigger = M4b2bInputsAndFeedbackTests.FindBox(arena, root.SelectId.Value, 0x5345_4C54u);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, compactTrigger.X + 10f, compactTrigger.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, compactTrigger.X + 10f, compactTrigger.Y + 10f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.True(root.Overlays.HasOpenModal);
        LayoutBox sheetClearBox = default;
        bool foundClear = false;
        sheetNodes = arena.ActiveNodes;
        sheetBoxes = arena.ActiveLayoutBoxes;
        for (int i = sheetNodes.Length - 1; i >= 0; i--)
        {
            if (sheetNodes[i].StableKey == 0x5353_4D43u)
            {
                sheetClearBox = sheetBoxes[i];
                foundClear = true;
                break;
            }
        }

        Assert.True(foundClear);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, sheetClearBox.X + 8f, sheetClearBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, sheetClearBox.X + 8f, sheetClearBox.Y + 8f, PointerButton.Primary));
        WaitUntilSheetResult(() => root.SelectedValue is null, controller);
        Assert.Null(root.SelectedValue);
        Assert.False(root.Overlays.HasOpenModal);

        // Let Sheet 2 exit, reopen Sheet 3, unmount Select while open, and dismiss sheet -> must NOT throw!
        for (int f = 0; f < 30 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        compactTrigger = M4b2bInputsAndFeedbackTests.FindBox(arena, root.SelectId.Value, 0x5345_4C54u);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, compactTrigger.X + 10f, compactTrigger.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, compactTrigger.X + 10f, compactTrigger.Y + 10f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.True(root.Overlays.HasOpenModal);

        root.ShowSelect = false;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        _ = root.Overlays.DismissTopModal();
        _ = controller.StepIfDirty();
        Assert.False(root.Overlays.HasOpenModal);
    }

    [Fact]
    public void Calendar_And_DatePicker_HandleLeapYear_FirstDay_RangeClamping_MonthView_PopoverAndSheet()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var calRoot = new CalendarHarness
        {
            Value = new DateOnly(2024, 2, 29),
            MinDate = new DateOnly(2024, 2, 10),
            MaxDate = new DateOnly(2025, 3, 15),
            FirstDay = DayOfWeek.Sunday,
        };
        var calScene = new ComponentScene<CalendarHarness>(calRoot);
        var renderer = new LayoutMockRenderer(ctx);
        var calCtrl = new FrameLoopController(calScene, arena, renderer, ViewportMetrics.FromLogical(340f, 420f, 1f));
        _ = calCtrl.StepIfDirty();

        // With FirstDayOfWeek = Sunday, Feb 1 2024 (Thursday) has leadDays=4, so Feb 29 is cell index 4+28=32!
        LayoutBox feb29Box = M4b2bInputsAndFeedbackTests.FindBox(arena, calRoot.CalendarId.Value, 0x434C_4459u ^ 33u);
        // Clicking an out-of-range cell (Feb 5 -> cell index 4+4=8) MUST NOT change Value!
        LayoutBox feb5Box = M4b2bInputsAndFeedbackTests.FindBox(arena, calRoot.CalendarId.Value, 0x434C_4459u ^ 9u);
        _ = calCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, feb5Box.X + 4f, feb5Box.Y + 4f, PointerButton.Primary));
        _ = calCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, feb5Box.X + 4f, feb5Box.Y + 4f, PointerButton.Primary));
        _ = calCtrl.StepIfDirty();
        Assert.Equal(new DateOnly(2024, 2, 29), calRoot.Value);

        // Focus Feb 29 cell, navigate Left/Right/Up/Down/Home/End/Shift+PageDown -> 2025-02-28 (non-leap clamp)!
        _ = calCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, feb29Box.X + 4f, feb29Box.Y + 4f, PointerButton.Primary));
        _ = calCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, feb29Box.X + 4f, feb29Box.Y + 4f, PointerButton.Primary));
        _ = calCtrl.StepIfDirty();

        _ = calCtrl.HandleKeyDown(KeyCode.Left, KeyModifiers.None);
        _ = calCtrl.HandleKeyDown(KeyCode.Right, KeyModifiers.None);
        _ = calCtrl.HandleKeyDown(KeyCode.Up, KeyModifiers.None);
        _ = calCtrl.HandleKeyDown(KeyCode.Down, KeyModifiers.None);
        _ = calCtrl.HandleKeyDown(KeyCode.Home, KeyModifiers.None);
        _ = calCtrl.HandleKeyDown(KeyCode.End, KeyModifiers.None);
        _ = calCtrl.HandleKeyDown(KeyCode.PageDown, KeyModifiers.Shift);
        _ = calCtrl.HandleKeyDown(KeyCode.Enter, KeyModifiers.None);
        _ = calCtrl.StepIfDirty();
        Assert.Equal(new DateOnly(2025, 2, 28), calRoot.Value);

        // Toggle 12-month quick-picker via header mode button, step year via Prev/Next, and pick January!
        LayoutBox modeBtn = M4b2bInputsAndFeedbackTests.FindBox(arena, calRoot.CalendarId.Value, 0x4341_4C4Du);
        _ = calCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, modeBtn.X + 8f, modeBtn.Y + 8f, PointerButton.Primary));
        _ = calCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, modeBtn.X + 8f, modeBtn.Y + 8f, PointerButton.Primary));
        _ = calCtrl.StepIfDirty();
        LayoutBox prevBtn = M4b2bInputsAndFeedbackTests.FindBox(arena, calRoot.CalendarId.Value, 0x4341_4C50u);
        _ = calCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, prevBtn.X + 8f, prevBtn.Y + 8f, PointerButton.Primary));
        _ = calCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, prevBtn.X + 8f, prevBtn.Y + 8f, PointerButton.Primary));
        _ = calCtrl.StepIfDirty();
        LayoutBox nextBtn = M4b2bInputsAndFeedbackTests.FindBox(arena, calRoot.CalendarId.Value, 0x4341_4C4Eu);
        _ = calCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, nextBtn.X + 8f, nextBtn.Y + 8f, PointerButton.Primary));
        _ = calCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, nextBtn.X + 8f, nextBtn.Y + 8f, PointerButton.Primary));
        _ = calCtrl.StepIfDirty();
        LayoutBox janBtn = M4b2bInputsAndFeedbackTests.FindBox(arena, calRoot.CalendarId.Value, 0x434C_4D4Eu ^ 1u);
        _ = calCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, janBtn.X + 8f, janBtn.Y + 8f, PointerButton.Primary));
        _ = calCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, janBtn.X + 8f, janBtn.Y + 8f, PointerButton.Primary));
        _ = calCtrl.StepIfDirty();

        // Boundary safety: Year 0001 and 9999 do not throw!
        calRoot.MinDate = null;
        calRoot.MaxDate = null;
        calRoot.Value = new DateOnly(1, 1, 1);
        calScene.Host.MarkComponentDirty(calScene.RootId);
        _ = calCtrl.StepIfDirty();
        _ = calCtrl.HandleKeyDown(KeyCode.PageUp, KeyModifiers.Shift);
        _ = calCtrl.StepIfDirty();

        calRoot.Value = new DateOnly(9999, 12, 31);
        calScene.Host.MarkComponentDirty(calScene.RootId);
        _ = calCtrl.StepIfDirty();
        _ = calCtrl.HandleKeyDown(KeyCode.PageDown, KeyModifiers.Shift);
        _ = calCtrl.StepIfDirty();

        // Out-of-range FirstDayOfWeek enum values must normalize cleanly to Monday without throwing.
        calRoot.FirstDay = (DayOfWeek)(-1);
        calScene.Host.MarkComponentDirty(calScene.RootId);
        _ = calCtrl.StepIfDirty();
        calRoot.FirstDay = (DayOfWeek)99;
        calScene.Host.MarkComponentDirty(calScene.RootId);
        _ = calCtrl.StepIfDirty();

        // DatePicker: Expanded viewport opens anchored Popover (not sheet), flipping Disabled closes it, and Compact opens modal Sheet!
        var dpRoot = new PickerHarness { DateFormat = "INVALID_FMT_ZZ" };
        var dpScene = new ComponentScene<PickerHarness>(dpRoot);
        var dpCtrl = new FrameLoopController(dpScene, arena, renderer, ViewportMetrics.FromLogical(960f, 640f, 1f));
        _ = dpCtrl.StepIfDirty();

        AccessibilityNode[] nodes = AccessibilityTreeBuilder.Build(arena, dpScene.Host, dpScene.Interaction).Nodes.ToArray();
        Assert.Contains(nodes, n => n.Role == AccessibilityRole.ComboBox && n.Value == "2024-02-29");

        LayoutBox dpExpandedTrigger = M4b2bInputsAndFeedbackTests.FindBox(arena, dpRoot.DatePickerId.Value, 0x4454_5054u);
        _ = dpCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, dpExpandedTrigger.X + 10f, dpExpandedTrigger.Y + 10f, PointerButton.Primary));
        _ = dpCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, dpExpandedTrigger.X + 10f, dpExpandedTrigger.Y + 10f, PointerButton.Primary));
        _ = dpCtrl.StepIfDirty();
        Assert.False(dpRoot.Overlays.HasOpenModal); // Anchored popover!
        Assert.True(HitTester.TryFindTopmostOverlay(arena, StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap, out _));

        // Flipping Disabled=true while popover is open releases focus trap cleanly.
        dpRoot.DatePickerDisabled = true;
        dpScene.Host.MarkComponentDirty(dpScene.RootId);
        _ = dpCtrl.StepIfDirty();
        Assert.False(HitTester.TryFindTopmostOverlay(arena, StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap, out _));
        dpRoot.DatePickerDisabled = false;
        dpScene.Host.MarkComponentDirty(dpScene.RootId);
        _ = dpCtrl.StepIfDirty();

        // Click Clear sibling button on DatePicker -> SelectedDate becomes null.
        LayoutBox dpClear = M4b2bInputsAndFeedbackTests.FindBox(arena, dpRoot.DatePickerId.Value, 0x4454_5043u);
        _ = dpCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, dpClear.X + 6f, dpClear.Y + 6f, PointerButton.Primary));
        _ = dpCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, dpClear.X + 6f, dpClear.Y + 6f, PointerButton.Primary));
        _ = dpCtrl.StepIfDirty();
        Assert.Null(dpRoot.SelectedDate);

        // Resize to Compact -> DatePicker opens adaptive modal sheet and clicking Today commits today's date!
        _ = dpCtrl.HandleResize(ViewportMetrics.FromLogical(390f, 700f, 1f));
        _ = dpCtrl.StepIfDirty();
        LayoutBox dpCompactTrigger = M4b2bInputsAndFeedbackTests.FindBox(arena, dpRoot.DatePickerId.Value, 0x4454_5054u);
        _ = dpCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, dpCompactTrigger.X + 10f, dpCompactTrigger.Y + 10f, PointerButton.Primary));
        _ = dpCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, dpCompactTrigger.X + 10f, dpCompactTrigger.Y + 10f, PointerButton.Primary));
        _ = dpCtrl.StepIfDirty();
        Assert.True(dpRoot.Overlays.HasOpenModal);

        ReadOnlySpan<ElementNode> dpNodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> dpBoxes = arena.ActiveLayoutBoxes;
        LayoutBox todayBtnBox = default;
        bool foundTodayBtn = false;
        for (int i = 0; i < dpNodes.Length; i++)
        {
            if (dpNodes[i].StableKey == 0x4453_4D54u)
            {
                todayBtnBox = dpBoxes[i];
                foundTodayBtn = true;
                break;
            }
        }

        Assert.True(foundTodayBtn);
        _ = dpCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, todayBtnBox.X + 8f, todayBtnBox.Y + 8f, PointerButton.Primary));
        _ = dpCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, todayBtnBox.X + 8f, todayBtnBox.Y + 8f, PointerButton.Primary));
        WaitUntilSheetResult(() => dpRoot.SelectedDate.HasValue, dpCtrl);
        Assert.True(dpRoot.SelectedDate.HasValue);
        Assert.False(dpRoot.Overlays.HasOpenModal);

        // Let Sheet 1 finish exiting before reopening Sheet 2.
        for (int f = 0; f < 30 && dpCtrl.HasActiveAnimations; f++)
        {
            dpCtrl.TickAnimations(1f / 60f);
            _ = dpCtrl.StepIfDirty();
        }

        // Reopen DatePicker sheet and click Clear button inside DatePickerSheetModal!
        dpCompactTrigger = M4b2bInputsAndFeedbackTests.FindBox(arena, dpRoot.DatePickerId.Value, 0x4454_5054u);
        _ = dpCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, dpCompactTrigger.X + 10f, dpCompactTrigger.Y + 10f, PointerButton.Primary));
        _ = dpCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, dpCompactTrigger.X + 10f, dpCompactTrigger.Y + 10f, PointerButton.Primary));
        _ = dpCtrl.StepIfDirty();
        Assert.True(dpRoot.Overlays.HasOpenModal);

        dpNodes = arena.ActiveNodes;
        dpBoxes = arena.ActiveLayoutBoxes;
        LayoutBox dpSheetClearBox = default;
        bool foundDpSheetClear = false;
        for (int i = dpNodes.Length - 1; i >= 0; i--)
        {
            if (dpNodes[i].StableKey == 0x4453_4D43u)
            {
                dpSheetClearBox = dpBoxes[i];
                foundDpSheetClear = true;
                break;
            }
        }

        Assert.True(foundDpSheetClear);
        _ = dpCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, dpSheetClearBox.X + 8f, dpSheetClearBox.Y + 8f, PointerButton.Primary));
        _ = dpCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, dpSheetClearBox.X + 8f, dpSheetClearBox.Y + 8f, PointerButton.Primary));
        WaitUntilSheetResult(() => !dpRoot.SelectedDate.HasValue, dpCtrl);
        Assert.Null(dpRoot.SelectedDate);
        Assert.False(dpRoot.Overlays.HasOpenModal);
    }

    [Fact]
    public void PagerView_And_Carousel_Virtualize100Pages_VelocityFlickHandoff_WheelAnd2PageLoop()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new MediaHarness { ItemCount = 100, ActiveIndex = 50, Loop = false };
        var scene = new ComponentScene<MediaHarness>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(400f, 260f, 1f));
        _ = controller.StepIfDirty();
        _ = controller.StepIfDirty();

        Assert.Equal(3, root.RenderedSlideIndices.Count);
        Assert.Contains(49, root.RenderedSlideIndices);
        Assert.Contains(50, root.RenderedSlideIndices);
        Assert.Contains(51, root.RenderedSlideIndices);

        // Horizontal pan + fast flick left advances page 50 -> 51 with continuous spring handoff!
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 260f, 100f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 180f, 100f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 80f, 100f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 80f, 100f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.Equal(51, root.ActiveIndex);
        Assert.True(scene.Host.Animations.ActiveCount > 0); // Continuous KickSpring handoff active!

        for (int f = 0; f < 90 && controller.HasActiveAnimations; f++)
        {
            controller.TickAnimations(1f / 60f);
            _ = controller.StepIfDirty();
        }

        // Horizontal wheel advances page 51 -> 52; vertical scroll resets accumulator without advancing.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Scroll, 200f, 100f, PointerButton.None, scrollDeltaX: -30f, scrollDeltaY: 0f));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Scroll, 200f, 100f, PointerButton.None, scrollDeltaX: 0f, scrollDeltaY: -40f));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Scroll, 200f, 100f, PointerButton.None, scrollDeltaX: -30f, scrollDeltaY: 0f));
        _ = controller.StepIfDirty();
        Assert.Equal(51, root.ActiveIndex); // Vertical scroll cleared the partial -30 accum!

        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Scroll, 200f, 100f, PointerButton.None, scrollDeltaX: -60f, scrollDeltaY: 0f));
        _ = controller.StepIfDirty();
        Assert.Equal(52, root.ActiveIndex);

        // Focus PagerView viewport and navigate with Left / Right / Home / End keyboard keys!
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 200f, 100f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 200f, 100f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        _ = controller.HandleKeyDown(KeyCode.Right, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(53, root.ActiveIndex);
        _ = controller.HandleKeyDown(KeyCode.Left, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(52, root.ActiveIndex);
        _ = controller.HandleKeyDown(KeyCode.Home, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(0, root.ActiveIndex);
        _ = controller.HandleKeyDown(KeyCode.End, KeyModifiers.None);
        _ = controller.StepIfDirty();
        Assert.Equal(99, root.ActiveIndex);

        // PageCount == 2 && Loop == true MUST NEVER mount duplicate slide key!
        root.ItemCount = 2;
        root.ActiveIndex = 0;
        root.Loop = true;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        Assert.Equal(2, root.RenderedSlideIndices.Count);
        Assert.Equal(root.RenderedSlideIndices.Distinct().Count(), root.RenderedSlideIndices.Count);

        LayoutBox nextBtn = M4b2bInputsAndFeedbackTests.FindBox(arena, root.CarouselId.Value, 0x4352_534Eu);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, nextBtn.X + 10f, nextBtn.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, nextBtn.X + 10f, nextBtn.Y + 10f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.Equal(1, root.ActiveIndex);

        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, nextBtn.X + 10f, nextBtn.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, nextBtn.X + 10f, nextBtn.Y + 10f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.Equal(0, root.ActiveIndex);

        // Large ItemCount (> 12) sliding indicator window: dot for active=15 is active and dot 18 jumps to 18!
        root.ItemCount = 20;
        root.ActiveIndex = 15;
        root.Loop = false;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();

        uint dot15Key = 0x4352_4454u ^ 16u;
        uint dot18Key = 0x4352_4454u ^ 19u;
        AccessibilityNode[] carouselNodes = AccessibilityTreeBuilder.Build(arena, scene.Host, scene.Interaction).Nodes.ToArray();
        Assert.Contains(carouselNodes, n => n.StableKey == dot15Key && n.Label == "Current slide");
        LayoutBox dot18Box = M4b2bInputsAndFeedbackTests.FindBox(arena, root.CarouselId.Value, dot18Key);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, dot18Box.X + 4f, dot18Box.Y + 4f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, dot18Box.X + 4f, dot18Box.Y + 4f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.Equal(18, root.ActiveIndex);
    }

    private sealed class FaultingOnceOverlayService : IOverlayService
    {
        public int Calls { get; private set; }
        public bool HasOpenModal => false;

        public Task<OverlayResult<TResult>> ShowDialogAsync<TResult>(DialogOptions options, Func<RaviaComponent> contentFactory) =>
            Task.FromResult(OverlayResult<TResult>.Cancelled);

        public Task<OverlayResult<TResult>> ShowSheetAsync<TResult>(SheetOptions options, Func<RaviaComponent> contentFactory)
        {
            Calls++;
            if (Calls == 1)
            {
                return Task.FromException<OverlayResult<TResult>>(new InvalidOperationException("Simulated sheet failure"));
            }

            return Task.FromResult(OverlayResult<TResult>.Cancelled);
        }

        public bool HasOpenContextMenu => false;
        public Task<bool> ShowConfirmAsync(ConfirmDialogOptions options) => Task.FromResult(false);
        public Task<string?> ShowContextMenuAsync(IReadOnlyList<RaviaMenuItem> items, float x, float y) => Task.FromResult<string?>(null);
        public bool DismissContextMenu() => false;
        public uint ShowSnackbar(SnackbarOptions options) => 0u;
        public bool DismissSnackbar(uint snackbarId) => false;
        public bool DismissTopModal(bool force = false) => false;
    }

    private sealed class FaultingSheetPickerHarness(IOverlayService overlayService) : RaviaComponent
    {
        private static readonly SelectOption[] s_opts = [new("a", "Alpha")];
        public ComponentId SelectId { get; private set; }
        public ComponentId DatePickerId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Px(390f), Height = Dimension.Px(400f), Direction = FlexDirection.Column, GapRow = 8f };
            _ = b.OpenBox(in root);
            IOverlayService svc = overlayService;
            using (b.PushCascadingValue(selfId, 1u, 0u, in svc, name: null, isFixed: true))
            {
                if (!b.TryGetChild(selfId, 2u, 0u, out Select? sel, out ComponentId selId))
                {
                    sel = new Select();
                    selId = b.MountChild(selfId, 2u, 0u, sel);
                }

                SelectId = selId;
                sel.Options = s_opts;
                sel.Presentation = PickerPresentationMode.Sheet;
                b.RenderChild(sel, selId, paramsChanged: true);

                if (!b.TryGetChild(selfId, 3u, 0u, out DatePicker? dp, out ComponentId dpId))
                {
                    dp = new DatePicker();
                    dpId = b.MountChild(selfId, 3u, 0u, dp);
                }

                DatePickerId = dpId;
                dp.Presentation = PickerPresentationMode.Sheet;
                b.RenderChild(dp, dpId, paramsChanged: true);
            }

            b.CloseBox();
        }
    }

    [Fact]
    public void Select_And_DatePicker_ResetSheetGuard_WhenShowSheetFaults()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var renderer = new LayoutMockRenderer(ctx);

        // Select: attempt 1 faults -> finally resets _sheetOpen -> attempt 2 succeeds (Calls == 2)!
        var selSvc = new FaultingOnceOverlayService();
        var selRoot = new FaultingSheetPickerHarness(selSvc);
        var selScene = new ComponentScene<FaultingSheetPickerHarness>(selRoot);
        var selCtrl = new FrameLoopController(selScene, arena, renderer, ViewportMetrics.FromLogical(390f, 400f, 1f));
        _ = selCtrl.StepIfDirty();
        LayoutBox selTrigger = M4b2bInputsAndFeedbackTests.FindBox(arena, selRoot.SelectId.Value, 0x5345_4C54u);
        _ = selCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, selTrigger.X + 8f, selTrigger.Y + 8f, PointerButton.Primary));
        _ = selCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, selTrigger.X + 8f, selTrigger.Y + 8f, PointerButton.Primary));
        _ = selCtrl.StepIfDirty();
        Assert.Equal(1, selSvc.Calls);
        _ = selCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, selTrigger.X + 8f, selTrigger.Y + 8f, PointerButton.Primary));
        _ = selCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, selTrigger.X + 8f, selTrigger.Y + 8f, PointerButton.Primary));
        _ = selCtrl.StepIfDirty();
        Assert.Equal(2, selSvc.Calls);

        // DatePicker: attempt 1 faults -> finally resets _sheetOpen -> attempt 2 succeeds (Calls == 2)!
        var dpSvc = new FaultingOnceOverlayService();
        var dpRoot = new FaultingSheetPickerHarness(dpSvc);
        var dpScene = new ComponentScene<FaultingSheetPickerHarness>(dpRoot);
        var dpCtrl = new FrameLoopController(dpScene, arena, renderer, ViewportMetrics.FromLogical(390f, 400f, 1f));
        _ = dpCtrl.StepIfDirty();
        LayoutBox dpTrigger = M4b2bInputsAndFeedbackTests.FindBox(arena, dpRoot.DatePickerId.Value, 0x4454_5054u);
        _ = dpCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, dpTrigger.X + 8f, dpTrigger.Y + 8f, PointerButton.Primary));
        _ = dpCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, dpTrigger.X + 8f, dpTrigger.Y + 8f, PointerButton.Primary));
        _ = dpCtrl.StepIfDirty();
        Assert.Equal(1, dpSvc.Calls);
        _ = dpCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, dpTrigger.X + 8f, dpTrigger.Y + 8f, PointerButton.Primary));
        _ = dpCtrl.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, dpTrigger.X + 8f, dpTrigger.Y + 8f, PointerButton.Primary));
        _ = dpCtrl.StepIfDirty();
        Assert.Equal(2, dpSvc.Calls);
    }

    private sealed class CountingObserver : IRaviaObserver
    {
        public int Count { get; set; }
        public void OnObservableChanged() => Count++;
    }

    [Fact]
    public void FormContext_Form_And_ValidationMessage_SingleNotify_StaleClear_SwapAndUnmountDetach()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var formCtx = new FormContext();
        var observer = new CountingObserver();
        bool emailValid = false;
        formCtx.SetValidator(c =>
        {
            if (!emailValid)
            {
                c.SetError("Email", "Email is required.");
            }
        });

        var root = new FormHarness { Context = formCtx };
        var scene = new ComponentScene<FormHarness>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(360f, 200f, 1f));
        _ = controller.StepIfDirty();

        AccessibilityNode[] initialNodes = AccessibilityTreeBuilder.Build(arena, scene.Host, scene.Interaction).Nodes.ToArray();
        Assert.DoesNotContain(initialNodes, n => n.Role == AccessibilityRole.Status);

        formCtx.Subscribe(observer);
        formCtx.RequestSubmit();
        Assert.False(formCtx.IsValid);
        Assert.Equal(1, root.InvalidCount);
        Assert.Equal(0, root.ValidCount);
        Assert.Equal(1, observer.Count);

        _ = controller.StepIfDirty();
        AccessibilityNode[] errNodes = AccessibilityTreeBuilder.Build(arena, scene.Host, scene.Interaction).Nodes.ToArray();
        AccessibilityNode status = Assert.Single(errNodes, n => n.Role == AccessibilityRole.Status);
        Assert.Equal("Email is required.", status.Label);

        emailValid = true;
        formCtx.MarkDirty("Email");
        formCtx.MarkTouched("Email");
        Assert.True(formCtx.IsDirty);
        Assert.True(formCtx.IsTouched("Email"));

        observer.Count = 0;
        formCtx.RequestSubmit();
        Assert.True(formCtx.IsValid);
        Assert.Equal(1, root.ValidCount);
        Assert.Equal(1, observer.Count);
        Assert.Null(formCtx.GetError("Email"));

        var nextCtx = new FormContext();
        root.Context = nextCtx;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();

        int beforeValid = root.ValidCount;
        formCtx.RequestSubmit();
        Assert.Equal(beforeValid, root.ValidCount);

        root.ShowForm = false;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();

        nextCtx.RequestSubmit();
        Assert.Equal(beforeValid, root.ValidCount);

        // Exercise per-field validator, ValidateField, ClearError, ClearErrors, and Reset.
        formCtx.SetFieldValidator("Name", () => "Name required");
        Assert.False(formCtx.TryValidateField("Name"));
        Assert.True(formCtx.HasError("Name"));
        Assert.Equal(1, formCtx.ErrorCount);
        formCtx.ClearError("Name");
        Assert.False(formCtx.HasError("Name"));
        formCtx.SetError("Name", "Bad");
        formCtx.ClearErrors();
        Assert.False(formCtx.HasErrors);

        formCtx.Reset();
        Assert.False(formCtx.IsDirty);
        Assert.False(formCtx.IsSubmitted);
        Assert.False(formCtx.IsTouched("Email"));
    }
}
