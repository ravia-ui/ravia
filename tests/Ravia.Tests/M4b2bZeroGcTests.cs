using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class M4b2bZeroGcTests
{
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

    private sealed class ZeroGcM4b2bScene : RaviaComponent
    {
        private static readonly SegmentOption[] s_segments =
        [
            new("s", "Starter"),
            new("p", "Pro"),
            new("e", "Enterprise"),
        ];

        private static readonly SelectOption[] s_regions =
        [
            new("us", "US East"),
            new("eu", "EU Central"),
        ];

        private static readonly RenderFragmentDelegate s_formBody = static (owner, ref b, ownerId, _) =>
            ((ZeroGcM4b2bScene)owner).RenderControls(ref b, ownerId);

        private static void RenderSlide(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey, in int index)
        {
            Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.Box(in s);
        }

        private static readonly RenderFragmentDelegate<int> s_slide = RenderSlide;

        private static readonly RaviaCallbackDelegate<bool> s_onBool = static (o, v) => ((ZeroGcM4b2bScene)o).SwitchVal = v;
        private static readonly RaviaCallbackDelegate<double> s_onSlider = static (o, v) => ((ZeroGcM4b2bScene)o).SliderVal = v;
        private static readonly RaviaCallbackDelegate<double> s_onNumeric = static (o, v) => ((ZeroGcM4b2bScene)o).NumericVal = v;
        private static readonly RaviaCallbackDelegate<int> s_onInt = static (o, v) => ((ZeroGcM4b2bScene)o).SegmentIdx = v;
        private static readonly RaviaCallbackDelegate<string?> s_onStr = static (o, v) => ((ZeroGcM4b2bScene)o).Region = v;
        private static readonly RaviaCallbackDelegate<DateOnly?> s_onDate = static (o, v) => ((ZeroGcM4b2bScene)o).Date = v;
        private static readonly RaviaCallbackDelegate<int> s_onPage = static (o, v) => ((ZeroGcM4b2bScene)o).PageIdx = v;

        public FormContext Form { get; } = new();
        public bool SwitchVal { get; set; } = true;
        public double SliderVal { get; set; } = 60.0;
        public double NumericVal { get; set; } = 12.0;
        public int SegmentIdx { get; set; } = 1;
        public string? Region { get; set; } = "eu";
        public DateOnly? Date { get; set; } = new DateOnly(2026, 6, 15);
        public int PageIdx { get; set; }
        public ComponentId SwitchId { get; private set; }
        public ComponentId SliderId { get; private set; }
        public ComponentId NumericId { get; private set; }
        public ComponentId SegmentId { get; private set; }
        public ComponentId CalendarId { get; private set; }
        public ComponentId CarouselId { get; private set; }

        public ZeroGcM4b2bScene()
        {
            Form.SetValidator(static ctx => ctx.SetError("Email", "Required"));
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out Form? form, out ComponentId formId))
            {
                form = new Form();
                formId = b.MountChild(selfId, 1u, 0u, form);
            }

            form.Context = Form;
            form.ChildContent = new RenderFragment(this, selfId, s_formBody);
            b.RenderChild(form, formId, paramsChanged: false, forceRender: true);
        }

        private void RenderControls(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style root = Style.Default with
            {
                Width = Dimension.Px(600f),
                Height = Dimension.Px(1100f),
                Direction = FlexDirection.Column,
                GapRow = 6f,
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 2u, 0u, out Switch? sw, out ComponentId swId))
            {
                sw = new Switch();
                swId = b.MountChild(selfId, 2u, 0u, sw);
            }

            SwitchId = swId;
            sw.Value = SwitchVal;
            sw.ValueChanged = new RaviaCallback<bool>(this, s_onBool);
            sw.Label = "Sync";
            b.RenderChild(sw, swId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 3u, 0u, out Checkbox? cb, out ComponentId cbId))
            {
                cb = new Checkbox();
                cbId = b.MountChild(selfId, 3u, 0u, cb);
            }

            cb.Value = SwitchVal;
            cb.ValueChanged = new RaviaCallback<bool>(this, s_onBool);
            cb.Label = "Terms";
            b.RenderChild(cb, cbId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 4u, 0u, out Slider? sl, out ComponentId slId))
            {
                sl = new Slider();
                slId = b.MountChild(selfId, 4u, 0u, sl);
            }

            SliderId = slId;
            sl.Value = SliderVal;
            sl.ValueChanged = new RaviaCallback<double>(this, s_onSlider);
            sl.Min = 0.0;
            sl.Max = 100.0;
            sl.Step = 1.0;
            sl.ShowValueLabel = true;
            sl.ValueFormat = "F0";
            b.RenderChild(sl, slId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 5u, 0u, out NumericField? nf, out ComponentId nfId))
            {
                nf = new NumericField();
                nfId = b.MountChild(selfId, 5u, 0u, nf);
            }

            NumericId = nfId;
            nf.Value = NumericVal;
            nf.ValueChanged = new RaviaCallback<double>(this, s_onNumeric);
            nf.Min = 0.0;
            nf.Max = 100.0;
            nf.Step = 1.0;
            b.RenderChild(nf, nfId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 6u, 0u, out SegmentedControl? seg, out ComponentId segId))
            {
                seg = new SegmentedControl();
                segId = b.MountChild(selfId, 6u, 0u, seg);
            }

            SegmentId = segId;

            seg.Options = s_segments;
            seg.SelectedIndex = SegmentIdx;
            seg.SelectedIndexChanged = new RaviaCallback<int>(this, s_onInt);
            b.RenderChild(seg, segId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 7u, 0u, out ProgressBar? pb, out ComponentId pbId))
            {
                pb = new ProgressBar();
                pbId = b.MountChild(selfId, 7u, 0u, pb);
            }

            pb.Indeterminate = true;
            b.RenderChild(pb, pbId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 8u, 0u, out Spinner? sp, out ComponentId spId))
            {
                sp = new Spinner();
                spId = b.MountChild(selfId, 8u, 0u, sp);
            }

            sp.Active = true;
            b.RenderChild(sp, spId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 9u, 0u, out Select? sel, out ComponentId selId))
            {
                sel = new Select();
                selId = b.MountChild(selfId, 9u, 0u, sel);
            }

            sel.Options = s_regions;
            sel.Value = Region;
            sel.ValueChanged = new RaviaCallback<string?>(this, s_onStr);
            b.RenderChild(sel, selId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 10u, 0u, out DatePicker? dp, out ComponentId dpId))
            {
                dp = new DatePicker();
                dpId = b.MountChild(selfId, 10u, 0u, dp);
            }

            dp.Value = Date;
            dp.ValueChanged = new RaviaCallback<DateOnly?>(this, s_onDate);
            b.RenderChild(dp, dpId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 11u, 0u, out Carousel? car, out ComponentId carId))
            {
                car = new Carousel();
                carId = b.MountChild(selfId, 11u, 0u, car);
            }

            CarouselId = carId;
            car.ItemCount = 3;
            car.ActiveIndex = PageIdx;
            car.ActiveIndexChanged = new RaviaCallback<int>(this, s_onPage);
            car.Loop = true;
            car.ItemTemplate = new RenderFragment<int>(this, selfId, s_slide);
            car.Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithHeight(Dimension.Px(120f));
            b.RenderChild(car, carId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 13u, 0u, out Calendar? cal, out ComponentId calId))
            {
                cal = new Calendar();
                calId = b.MountChild(selfId, 13u, 0u, cal);
            }

            CalendarId = calId;
            cal.Value = Date;
            cal.Today = new DateOnly(2026, 6, 15);
            cal.ValueChanged = new RaviaCallback<DateOnly?>(this, s_onDate);
            b.RenderChild(cal, calId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 12u, 0u, out ValidationMessage? vm, out ComponentId vmId))
            {
                vm = new ValidationMessage();
                vmId = b.MountChild(selfId, 12u, 0u, vm);
            }

            vm.Field = "Email";
            b.RenderChild(vm, vmId, paramsChanged: false, forceRender: true);

            b.CloseBox();
        }
    }

    [Fact]
    public void M4b2bControls_SteadyStateRenderAnimationDragAndValidation_AllocateZeroBytes()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new ZeroGcM4b2bScene();
        var scene = new ComponentScene<ZeroGcM4b2bScene>(root);
        var renderer = new LayoutMockRenderer(ctx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(600f, 1100f, 1f));

        _ = root.Form.TryValidate();
        for (int i = 0; i < 10; i++)
        {
            controller.TickAnimations(1f / 60f);
            scene.Host.MarkComponentDirty(scene.RootId);
            _ = controller.StepIfDirty();
        }

        LayoutBox switchBox = M4b2bInputsAndFeedbackTests.FindBox(arena, root.SwitchId.Value, 0x5357_5443u);
        LayoutBox sliderBox = M4b2bInputsAndFeedbackTests.FindBox(arena, root.SliderId.Value, 0x534C_4452u);
        LayoutBox numIncBox = M4b2bInputsAndFeedbackTests.FindBox(arena, root.NumericId.Value, 0x4E55_4D50u);
        LayoutBox seg2Box = M4b2bInputsAndFeedbackTests.FindBox(arena, root.SegmentId.Value, 0x5345_4749u ^ 3u);
        LayoutBox calNextBox = M4b2bInputsAndFeedbackTests.FindBox(arena, root.CalendarId.Value, 0x4341_4C4Eu);
        LayoutBox carouselNextBox = M4b2bInputsAndFeedbackTests.FindBox(arena, root.CarouselId.Value, 0x4352_534Eu);

        // Warm up every interactive path with a frame step so all pools/buffers/dirty queues are fully settled.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, switchBox.X + 8f, switchBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, switchBox.X + 8f, switchBox.Y + 8f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, sliderBox.X + 20f, sliderBox.Y + 12f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, sliderBox.X + 80f, sliderBox.Y + 12f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, sliderBox.X + 80f, sliderBox.Y + 12f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, numIncBox.X + 8f, numIncBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, numIncBox.X + 8f, numIncBox.Y + 8f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, seg2Box.X + 8f, seg2Box.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, seg2Box.X + 8f, seg2Box.Y + 8f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, calNextBox.X + 8f, calNextBox.Y + 8f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, calNextBox.X + 8f, calNextBox.Y + 8f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, carouselNextBox.X - 60f, carouselNextBox.Y, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, carouselNextBox.X - 180f, carouselNextBox.Y, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, carouselNextBox.X - 180f, carouselNextBox.Y, PointerButton.Primary));
        for (int w = 0; w < 6; w++)
        {
            controller.TickAnimations(1f / 60f);
            scene.Host.MarkComponentDirty(scene.RootId);
            _ = controller.StepIfDirty();
        }

        // Measure 30 steady-state frames covering ALL M4b.2b controls:
        // Switch + SegmentedControl springs, Spinner + ProgressBar loops, Slider drag, NumericField step,
        // Calendar month nav, PagerView horizontal pan/snap, and warm FormContext validation!
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 30; i++)
        {
            controller.TickAnimations(1f / 60f);
            if (i == 2)
            {
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, switchBox.X + 8f, switchBox.Y + 8f, PointerButton.Primary));
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, switchBox.X + 8f, switchBox.Y + 8f, PointerButton.Primary));
            }
            else if (i == 4)
            {
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, seg2Box.X + 8f, seg2Box.Y + 8f, PointerButton.Primary));
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, seg2Box.X + 8f, seg2Box.Y + 8f, PointerButton.Primary));
            }
            else if (i == 5)
            {
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, sliderBox.X + 30f, sliderBox.Y + 12f, PointerButton.Primary));
            }
            else if (i is >= 6 and <= 12)
            {
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, sliderBox.X + 30f + i * 5f, sliderBox.Y + 12f, PointerButton.Primary));
            }
            else if (i == 13)
            {
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, sliderBox.X + 95f, sliderBox.Y + 12f, PointerButton.Primary));
            }
            else if (i == 15)
            {
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, numIncBox.X + 8f, numIncBox.Y + 8f, PointerButton.Primary));
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, numIncBox.X + 8f, numIncBox.Y + 8f, PointerButton.Primary));
            }
            else if (i == 17)
            {
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, calNextBox.X + 8f, calNextBox.Y + 8f, PointerButton.Primary));
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, calNextBox.X + 8f, calNextBox.Y + 8f, PointerButton.Primary));
            }
            else if (i == 19)
            {
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, carouselNextBox.X - 60f, carouselNextBox.Y, PointerButton.Primary));
            }
            else if (i is 20 or 21)
            {
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, carouselNextBox.X - 60f - ((i - 18) * 50f), carouselNextBox.Y, PointerButton.Primary));
            }
            else if (i == 22)
            {
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, carouselNextBox.X - 210f, carouselNextBox.Y, PointerButton.Primary));
            }
            else if (i == 25)
            {
                _ = root.Form.TryValidate();
            }

            scene.Host.MarkComponentDirty(scene.RootId);
            _ = controller.StepIfDirty();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }

    [Fact]
    public void PickerSearchMatcher_LongFilterOver256Bytes_MatchesExactFullQueryWithZeroGc()
    {
        byte[] longFilter = System.Text.Encoding.UTF8.GetBytes(" " + new string('a', 319) + "z ");
        var tooShort = new SelectOption("v1", new string('a', 300), Description: "desc");
        var wrongTail = new SelectOption("v2", new string('a', 319) + "x", Description: "desc");
        var exactMatch = new SelectOption("v3", "prefix-" + new string('A', 319) + "Z-suffix", Description: "desc");
        Span<char> scratch = stackalloc char[PickerSearchMatcher.MaxFilterChars];

        // Warm up JIT.
        ReadOnlySpan<char> warmQuery = PickerSearchMatcher.DecodeFilter(longFilter, scratch, out bool warmTrunc);
        Assert.True(warmTrunc);
        Assert.False(PickerSearchMatcher.MatchesDecoded(in tooShort, warmQuery, longFilter, warmTrunc));
        Assert.False(PickerSearchMatcher.MatchesDecoded(in wrongTail, warmQuery, longFilter, warmTrunc));
        Assert.True(PickerSearchMatcher.MatchesDecoded(in exactMatch, warmQuery, longFilter, warmTrunc));
        Assert.True(PickerSearchMatcher.Matches(in exactMatch, longFilter));

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            ReadOnlySpan<char> query = PickerSearchMatcher.DecodeFilter(longFilter, scratch, out bool truncated);
            Assert.False(PickerSearchMatcher.MatchesDecoded(in tooShort, query, longFilter, truncated));
            Assert.False(PickerSearchMatcher.MatchesDecoded(in wrongTail, query, longFilter, truncated));
            Assert.True(PickerSearchMatcher.MatchesDecoded(in exactMatch, query, longFilter, truncated));
            Assert.False(PickerSearchMatcher.Matches(in tooShort, longFilter));
            Assert.True(PickerSearchMatcher.Matches(in exactMatch, longFilter));
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }
}
