using Ravia.Controls;
using Ravia.Navigation;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class M4cDriverAndTestHostTests
{
    private sealed class InteractiveTestApp : RaviaComponent, IBackHandler
    {
        public int ClickCount { get; private set; }
        public int ContextMenuCount { get; private set; }
        public int LongPressDurationChecks { get; private set; }
        public int BackCount { get; private set; }
        public bool AsyncDone { get; private set; }
        public string InputValue { get; set; } = "initial";
        public bool ShowModal { get; set; }
        public bool ThrowOnClick { get; set; }
        public bool ShowSpinner { get; set; }
        public bool SwitchVal { get; set; }
        public double NumericVal { get; set; } = 10;
        public bool ShowError { get; set; }
        public void NotifyChanged() => StateHasChanged();

        private readonly FormContext _form = new();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (ShowError)
            {
                _form.SetError("email", "Invalid email");
                _form.MarkTouched("email");
            }
            else
            {
                _form.ClearError("email");
            }

            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            // Row of action buttons
            Style btnRow = Style.Default with { Direction = FlexDirection.Row, GapColumn = 8f };
            _ = b.OpenBox(in btnRow, selfId.Value, 2u);

            Style btnStyle = FrameBuilder.ButtonDefaultStyle with
            {
                Width = Dimension.Px(110f),
                Height = Dimension.Px(44f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            uint primaryBtn = b.OpenButton(in btnStyle, selfId.Value, 10u, InteractionFlags.Clickable | InteractionFlags.Focusable, 1);
            b.SetTestId(primaryBtn, selfId.Value, 10u, "action-btn");
            b.SetAccessibilityLabel(primaryBtn, selfId.Value, 10u, "Run Action");
            Style txtStyle = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in txtStyle, $"Clicks: {ClickCount}");
            b.CloseButton();

            uint asyncBtn = b.OpenButton(in btnStyle, selfId.Value, 11u, InteractionFlags.Clickable | InteractionFlags.Focusable, 2);
            b.SetTestId(asyncBtn, selfId.Value, 11u, "async-btn");
            _ = b.Text(in txtStyle, AsyncDone ? "Async Ready"u8 : "Run Async"u8);
            b.CloseButton();

            b.CloseBox();

            // Writable TextInput
            Style inputStyle = Style.Default with
            {
                Width = Dimension.Px(220f),
                Height = Dimension.Px(44f),
                Padding = Edges.All(8f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            uint inputIdx = b.TextInput(
                in inputStyle,
                InputValue,
                hasControlledValue: true,
                placeholderUtf8: "Enter name"u8,
                isPassword: false,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: 20u,
                interaction: InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput,
                eventSlotId: 3);
            b.SetTestId(inputIdx, selfId.Value, 20u, "name-input");

            // Read-only TextInput
            uint roIdx = b.TextInput(
                in inputStyle,
                "locked",
                hasControlledValue: true,
                placeholderUtf8: default,
                isPassword: false,
                isReadOnly: true,
                componentId: selfId.Value,
                stableKey: 21u,
                interaction: InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput,
                eventSlotId: 0);
            b.SetTestId(roIdx, selfId.Value, 21u, "readonly-input");

            // Controls dogfooding: Switch + NumericField + ValidationMessage
            if (!b.TryGetChild(selfId, 1u, 0u, out Switch? sw, out ComponentId swId))
            {
                sw = new Switch();
                swId = b.MountChild(selfId, 1u, 0u, sw);
            }

            sw.TestId = "alerts-switch";
            sw.Label = "Alerts";
            sw.Value = SwitchVal;
            sw.ValueChanged = new RaviaCallback<bool>(this, static (o, v) =>
            {
                var app = (InteractiveTestApp)o;
                app.SwitchVal = v;
                app.StateHasChanged();
            });
            b.RenderChild(sw, swId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 0u, out NumericField? num, out ComponentId numId))
            {
                num = new NumericField();
                numId = b.MountChild(selfId, 2u, 0u, num);
            }

            num.TestId = "qty-field";
            num.Value = NumericVal;
            num.ValueChanged = new RaviaCallback<double>(this, static (o, v) =>
            {
                var app = (InteractiveTestApp)o;
                app.NumericVal = v;
                app.StateHasChanged();
            });
            b.RenderChild(num, numId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 0u, out ValidationMessage? vm, out ComponentId vmId))
            {
                vm = new ValidationMessage();
                vmId = b.MountChild(selfId, 3u, 0u, vm);
            }

            vm.Context = _form;
            vm.Field = "email";
            vm.TestId = "email-error";
            b.RenderChild(vm, vmId, paramsChanged: true);

            if (ShowSpinner)
            {
                if (!b.TryGetChild(selfId, 4u, 0u, out Spinner? sp, out ComponentId spId))
                {
                    sp = new Spinner();
                    spId = b.MountChild(selfId, 4u, 0u, sp);
                }

                sp.TestId = "busy-spinner";
                sp.Active = true;
                b.RenderChild(sp, spId, paramsChanged: true);
            }

            // ScrollView with 20 tall rows so item-18 starts clipped below the viewport
            Style scrollStyle = Style.Default with
            {
                Width = Dimension.Px(260f),
                Height = Dimension.Px(140f),
                Overflow = OverflowMode.Scroll,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            uint scrollIdx = b.OpenScrollView(in scrollStyle, ScrollDirection.Vertical, showScrollbar: true, selfId.Value, 30u, InteractionFlags.Scrollable, 0);
            b.SetTestId(scrollIdx, selfId.Value, 30u, "items-scroll");
            for (int i = 0; i < 20; i++)
            {
                Style rowStyle = Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Px(44f),
                    Padding = Edges.All(8f),
                };
                uint rIdx = b.OpenBox(in rowStyle, selfId.Value, RaviaKeys.Combine(300u, i), InteractionFlags.Clickable, 0);
                b.SetTestId(rIdx, selfId.Value, RaviaKeys.Combine(300u, i), $"row-{i}");
                _ = b.Text(in txtStyle, $"Row {i}");
                b.CloseBox();
            }

            b.CloseScrollView();

            if (ShowModal)
            {
                Style modalStyle = Style.Default with
                {
                    Width = Dimension.Px(240f),
                    Height = Dimension.Px(120f),
                    Padding = Edges.All(16f),
                    Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                };
                uint ovIdx = b.OpenOverlay(
                    in modalStyle,
                    OverlayPlacement.ViewportCenter,
                    offsetPx: 0,
                    dismissOnOutsideClick: false,
                    trapFocus: true,
                    occludesPointer: true,
                    componentId: selfId.Value,
                    stableKey: 40u,
                    interaction: InteractionFlags.None,
                    eventSlotId: 0);
                b.SetTestId(ovIdx, selfId.Value, 40u, "confirm-modal");

                uint closeBtn = b.OpenButton(in btnStyle, selfId.Value, 41u, InteractionFlags.Clickable | InteractionFlags.Focusable, 4);
                b.SetTestId(closeBtn, selfId.Value, 41u, "modal-ok");
                _ = b.Text(in txtStyle, "Confirm Modal"u8);
                b.CloseButton();
                b.CloseOverlay();
            }

            b.CloseBox();
        }

        protected override void OnInitialized() => RegisterBackHandler(this);

        public override bool AcceptsContextMenu(int slotId) => slotId == 1;

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1)
            {
                if (e.Kind == UiEventKind.Click)
                {
                    if (ThrowOnClick)
                    {
                        throw new InvalidOperationException("Boom from click");
                    }

                    ClickCount++;
                    StateHasChanged();
                }
                else if (e.Kind == UiEventKind.ContextMenu)
                {
                    ContextMenuCount++;
                    StateHasChanged();
                }
                else if (e.Kind == UiEventKind.PointerUp)
                {
                    LongPressDurationChecks++;
                }
            }
            else if (slotId == 2 && e.Kind == UiEventKind.Click)
            {
                RunAsync(async () =>
                {
                    await Task.Yield();
                    AsyncDone = true;
                    StateHasChanged();
                });
            }
            else if (slotId == 3 && (e.Kind == UiEventKind.Input || e.Kind == UiEventKind.Change))
            {
                InputValue = GetInputText(in e);
                StateHasChanged();
            }
            else if (slotId == 4 && e.Kind == UiEventKind.Click)
            {
                ShowModal = false;
                StateHasChanged();
            }
        }

        public bool CanHandleBack => true;

        public bool HandleBack()
        {
            BackCount++;
            StateHasChanged();
            return true;
        }
    }

    [Fact]
    public async Task SharedIRaviaDriver_ExecutesQueriesGesturesScrollEnterTextBackModalityThemeAndSettle()
    {
        using RaviaTestHost<InteractiveTestApp> host = RaviaTestHost.Create(
            new InteractiveTestApp(),
            new RaviaTestHostOptions { LogicalWidth = 480f, LogicalHeight = 640f, DpiScale = 1f });

        IRaviaDriver driver = host;

        // 1. Queries: Key, Text, AriaLabel, Role, StableKey.
        UiElementRef? btn = await driver.FindByKeyAsync("action-btn");
        Assert.NotNull(btn);
        Assert.NotNull(await driver.FindByAriaLabelAsync("Run Action"));
        Assert.NotNull(await driver.FindByRoleAsync(AccessibilityRole.Button, "Run Action"));
        Assert.NotNull(await driver.FindByTextAsync("Clicks: 0"));
        Assert.NotNull(await driver.FindByTextAsync("clicks: 0", TextMatchMode.IgnoreCase));
        Assert.NotNull(await driver.FindByTextAsync("Clicks", TextMatchMode.Contains));
        Assert.NotNull(await driver.FindByTextAsync("clicks", TextMatchMode.ContainsIgnoreCase));
        Assert.Single(await driver.FindAllByKeyAsync("action-btn"));
        Assert.NotEmpty(await driver.FindAllByTextAsync("Row", TextMatchMode.Contains));
        Assert.NotNull(host.FindByStableKey(10u));

        // 2. Tap, DoubleTap, LongPress, ContextMenu.
        await driver.TapAsync(btn);
        Assert.Equal(1, host.Root.ClickCount);
        await driver.DoubleTapAsync(UiTarget.ByKey("action-btn"));
        Assert.Equal(3, host.Root.ClickCount);
        await driver.LongPressAsync(UiTarget.ByKey("action-btn"), TimeSpan.FromMilliseconds(600));
        Assert.Equal(4, host.Root.ClickCount);
        await driver.ContextMenuAsync(UiTarget.ByKey("action-btn"));
        Assert.Equal(1, host.Root.ContextMenuCount);

        // 3. Pinch completes cleanly in M5b.1 and rejects non-positive scaleDelta.
        await driver.PinchAsync(new UiPoint(100f, 100f), scaleDelta: 1.5f);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            driver.PinchAsync(new UiPoint(100f, 100f), scaleDelta: 0f));

        // 4. EnterText (clear + type + empty clear), NumericField single-owner TestId, Switch, ValidationMessage.
        await driver.EnterTextAsync(UiTarget.ByKey("name-input"), "Ada", clearExisting: true);
        Assert.Equal("Ada", host.Root.InputValue);
        await driver.EnterTextAsync(UiTarget.ByKey("name-input"), string.Empty, clearExisting: true);
        Assert.Equal(string.Empty, host.Root.InputValue);
        await driver.EnterTextAsync(UiTarget.ByKey("name-input"), "Ada", clearExisting: false);
        Assert.Equal("Ada", host.Root.InputValue);

        // Read-only and non-input targets MUST throw RaviaAssertionException.
        await Assert.ThrowsAsync<RaviaAssertionException>(() =>
            driver.EnterTextAsync(UiTarget.ByKey("readonly-input"), "nope"));
        await Assert.ThrowsAsync<RaviaAssertionException>(() =>
            driver.EnterTextAsync(UiTarget.ByKey("action-btn"), "nope"));

        // NumericField attaches TestId strictly to its editable inputIdx so EnterTextAsync works cleanly!
        await driver.EnterTextAsync(UiTarget.ByKey("qty-field"), "42", clearExisting: true);
        await driver.SendKeyAsync(KeyCode.Enter);
        Assert.Equal(42.0, host.Root.NumericVal);

        await driver.TapAsync(UiTarget.ByKey("alerts-switch"));
        Assert.True(host.Root.SwitchVal);

        // Pointer-mode DragAsync across the viewport (exercises DispatchPointerDrag).
        UiElementRef? scrollEl = await driver.FindByKeyAsync("items-scroll");
        Assert.NotNull(scrollEl);
        await driver.DragAsync(
            new UiPoint(scrollEl.Bounds.CenterX, scrollEl.Bounds.CenterY + 30f),
            new UiPoint(scrollEl.Bounds.CenterX, scrollEl.Bounds.CenterY - 30f),
            steps: 5,
            duration: TimeSpan.FromMilliseconds(80));

        host.Root.ShowError = true;
        host.Root.NotifyChanged();
        _ = host.Pump();
        Assert.NotNull(await driver.FindByKeyAsync("email-error"));

        // 5. RunAsync continuation drains deterministically inside WaitForSettledAsync!
        await driver.TapAsync(UiTarget.ByKey("async-btn"));
        SettleResult settled = await driver.WaitForSettledAsync();
        Assert.True(settled.Settled);
        Assert.True(host.Root.AsyncDone);
        Assert.NotNull(await driver.FindByTextAsync("Async Ready"));

        // 6. ScrollUntilVisibleAsync (Pointer wheel & Touch drag) + stall failure.
        await Assert.ThrowsAsync<RaviaAssertionException>(() => driver.TapAsync(UiTarget.ByKey("row-18")));
        UiElementRef foundRow = await driver.ScrollUntilVisibleAsync(
            UiTarget.ByKey("items-scroll"),
            UiTarget.ByKey("row-18"),
            ScrollSearchDirection.Down,
            stepDistancePt: 180f,
            maxScrolls: 20);
        Assert.Equal("row-18", foundRow.TestId);

        // Non-existent item hits scroll boundary and fails fast instead of hanging.
        await Assert.ThrowsAsync<RaviaAssertionException>(() =>
            driver.ScrollUntilVisibleAsync(
                UiTarget.ByKey("items-scroll"),
                UiTarget.ByKey("row-999"),
                ScrollSearchDirection.Down,
                stepDistancePt: 200f,
                maxScrolls: 15));

        // 7. Same-size SetViewportAsync modality flip (Pointer -> Touch) + SafeAreaInsets + Touch Drag!
        await driver.SetViewportAsync(480f, 640f, dpiScale: 1f, modality: InputModality.Touch, safeArea: new SafeAreaInsets(44f, 0f, 34f, 0f));
        UiTreeSnapshot touchTree = await driver.GetTreeAsync();
        Assert.Equal(InputModality.Touch, touchTree.InputModality);
        UiElementRef backToTop = await driver.ScrollUntilVisibleAsync(
            UiTarget.ByKey("items-scroll"),
            UiTarget.ByKey("row-0"),
            ScrollSearchDirection.Up,
            stepDistancePt: 120f,
            maxScrolls: 25);
        Assert.Equal("row-0", backToTop.TestId);

        // 8. BackAsync, SetThemeAsync, GetFrameMetricsAsync.
        Assert.True(await driver.BackAsync());
        Assert.Equal(1, host.Root.BackCount);
        await driver.SetThemeAsync(RaviaThemeMode.Light);
        FrameMetricsSnapshot metrics = await driver.GetFrameMetricsAsync();
        Assert.True(metrics.FullRenderCount >= 1);
        Assert.True(metrics.NodeCount > 0);
    }

    [Fact]
    public async Task ModalFocusTrap_OccludesBackgroundTargets_AndAllowsModalInteraction()
    {
        using RaviaTestHost<InteractiveTestApp> host = RaviaTestHost.Create(new InteractiveTestApp());
        IRaviaDriver driver = host;

        host.Root.ShowModal = true;
        host.Root.NotifyChanged();
        _ = host.Pump();

        // Background button is occluded by active OverlayFocusTrap.
        Assert.Null(await driver.FindByKeyAsync("action-btn"));
        RaviaAssertionException ex = await Assert.ThrowsAsync<RaviaAssertionException>(() =>
            driver.TapAsync(UiTarget.ByKey("action-btn")));
        Assert.Contains("occluded", ex.Message, StringComparison.OrdinalIgnoreCase);

        // Modal button is accessible and closes the modal.
        UiElementRef? okBtn = await driver.FindByKeyAsync("modal-ok");
        Assert.NotNull(okBtn);
        await driver.TapAsync(okBtn);
        Assert.False(host.Root.ShowModal);
        Assert.NotNull(await driver.FindByKeyAsync("action-btn"));
    }

    [Fact]
    public async Task RuntimeErrorCapture_AndSpinnerSettleBounds_BehaveDeterministically()
    {
        using RaviaTestHost<InteractiveTestApp> host = RaviaTestHost.Create(
            new InteractiveTestApp { ThrowOnClick = true, ShowSpinner = true },
            new RaviaTestHostOptions { CaptureExceptions = true });

        IRaviaDriver driver = host;

        await driver.TapAsync(UiTarget.ByKey("action-btn"));
        IReadOnlyList<RuntimeErrorRecord> errors = await driver.GetRuntimeErrorsAsync();
        Assert.Single(errors);
        Assert.Contains("Boom from click", errors[0].Message, StringComparison.Ordinal);

        host.ClearRuntimeErrors();
        Assert.Empty(await driver.GetRuntimeErrorsAsync());

        // Continuous <Spinner> does not hang WaitForSettledAsync: ThrowOnTimeout=true throws, false returns Settled=false.
        await Assert.ThrowsAsync<RaviaAssertionException>(() =>
            driver.WaitForSettledAsync(new SettleOptions { MaxFrames = 10, ThrowOnTimeout = true }));

        SettleResult bounded = await driver.WaitForSettledAsync(new SettleOptions { MaxFrames = 10, ThrowOnTimeout = false });
        Assert.False(bounded.Settled);
        Assert.Equal(10, bounded.FramesAdvanced);
    }

    [Fact]
    public async Task RaviaControls_TestIdForwarding_WorksOnAllRemainingControls()
    {
        using RaviaTestHost<ControlsTestIdShowcase> host = RaviaTestHost.Create(
            new ControlsTestIdShowcase(),
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 900f });

        foreach (string key in new[]
        {
            "cb-id", "slider-id", "seg-id", "prog-id", "sel-id", "dp-id", "cal-id", "car-id", "sheet-id", "dlg-id",
        })
        {
            Assert.NotNull(await host.FindByKeyAsync(key));
        }

        // Open menu portal -> menu-id resolves cleanly.
        host.Root.MenuOpen = true;
        host.Root.NotifyChanged();
        _ = host.Pump();
        Assert.NotNull(await host.FindByKeyAsync("menu-id"));
    }

    private sealed class ControlsTestIdShowcase : RaviaComponent
    {
        private static readonly SegmentOption[] s_segs = [new("a", "A"), new("b", "B")];
        private static readonly SelectOption[] s_opts = [new("1", "One"), new("2", "Two")];
        private static readonly RaviaMenuItem[] s_menu = [new("x", "Action X")];

        public bool MenuOpen { get; set; }
        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                GapRow = 6f,
                Padding = Edges.All(8f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            MountAndRender<Checkbox>(ref b, selfId, 1u, c => { c.TestId = "cb-id"; c.Label = "Check"; });
            MountAndRender<Slider>(ref b, selfId, 2u, c => { c.TestId = "slider-id"; c.Value = 50; });
            MountAndRender<SegmentedControl>(ref b, selfId, 3u, c => { c.TestId = "seg-id"; c.Options = s_segs; });
            MountAndRender<ProgressBar>(ref b, selfId, 4u, c => { c.TestId = "prog-id"; c.Value = 0.5; });
            MountAndRender<Select>(ref b, selfId, 5u, c => { c.TestId = "sel-id"; c.Options = s_opts; });
            MountAndRender<DatePicker>(ref b, selfId, 6u, c => { c.TestId = "dp-id"; });
            MountAndRender<Calendar>(ref b, selfId, 7u, c => { c.TestId = "cal-id"; });
            MountAndRender<Carousel>(ref b, selfId, 8u, c => { c.TestId = "car-id"; c.ItemCount = 2; });
            MountAndRender<BottomSheet>(ref b, selfId, 9u, c => { c.TestId = "sheet-id"; c.IsVisible = true; });
            MountAndRender<ConfirmDialog>(ref b, selfId, 10u, c => { c.TestId = "dlg-id"; });
            MountAndRender<Menu>(ref b, selfId, 11u, c =>
            {
                c.TestId = "menu-id";
                c.IsOpen = MenuOpen;
                c.Items = s_menu;
                c.AnchorX = 100f;
                c.AnchorY = 100f;
            });

            b.CloseBox();
        }

        private static void MountAndRender<T>(scoped ref FrameBuilder b, ComponentId selfId, uint slot, Action<T> configure)
            where T : RaviaComponent, new()
        {
            if (!b.TryGetChild(selfId, slot, 0u, out T? child, out ComponentId childId))
            {
                child = new T();
                childId = b.MountChild(selfId, slot, 0u, child);
            }

            configure(child);
            b.RenderChild(child, childId, paramsChanged: true);
        }
    }

    private sealed class NavDogfoodPage(string testId, string label, bool guarded) : RaviaComponent, ICanDeactivate
    {
        public bool IsDirty { get; set; } = guarded;
        public bool ConfirmLeave { get; set; }
        public int GuardInvocations { get; private set; }

        public bool CanDeactivateNow => !IsDirty;

        public async ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default)
        {
            GuardInvocations++;
            await Task.Yield();
            return !IsDirty || ConfirmLeave;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            uint rootIdx = b.OpenBox(in root, selfId.Value, 1u);
            b.SetTestId(rootIdx, selfId.Value, 1u, testId);
            Style txt = Style.Default with { FontSize = 16f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in txt, $"{label}");
            b.CloseBox();
        }
    }

    private sealed class NavDogfoodRoot(NavigationController nav) : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out NavHost? navHost, out ComponentId hid))
            {
                navHost = new NavHost();
                hid = b.MountChild(selfId, 1u, 0u, navHost);
            }

            bool changed = !ReferenceEquals(navHost.Controller, nav);
            navHost.Controller = nav;
            b.RenderChild(navHost, hid, changed);
        }
    }

    [Fact]
    public async Task NavHost_AsyncCanDeactivateGuard_DogfoodsThroughIRaviaDriver()
    {
        NavDogfoodPage home = new("nav-home", "Home Screen", guarded: false);
        NavDogfoodPage editor = new("nav-editor", "Editor Screen", guarded: true);

        var routes = new RouteRegistry()
            .Map("/", _ => home)
            .Map("/edit", _ => editor);
        using var nav = new NavigationController(routes, "/");

        using RaviaTestHost<NavDogfoodRoot> host = RaviaTestHost.Create(new NavDogfoodRoot(nav));
        IRaviaDriver driver = host;

        Assert.NotNull(await driver.FindByKeyAsync("nav-home"));
        nav.Push("/edit", NavTransitionKind.None);
        _ = await driver.WaitForSettledAsync();
        Assert.NotNull(await driver.FindByKeyAsync("nav-editor"));

        // Dirty page blocks BackAsync via async ICanDeactivate.
        bool handled = await driver.BackAsync();
        Assert.True(handled);
        _ = await driver.WaitForSettledAsync();
        Assert.Equal(1, editor.GuardInvocations);
        Assert.NotNull(await driver.FindByKeyAsync("nav-editor"));

        // Confirming leave allows BackAsync to pop back to Home.
        editor.ConfirmLeave = true;
        Assert.True(await driver.BackAsync());
        _ = await driver.WaitForSettledAsync();
        Assert.Equal(2, editor.GuardInvocations);
        Assert.NotNull(await driver.FindByKeyAsync("nav-home"));
    }

    private sealed class RegressionFixtureRoot : RaviaComponent
    {
        public int FirstDuplicateClicks { get; private set; }
        public int SecondDuplicateClicks { get; private set; }
        public string? SwitchTestId { get; set; } = "dyn-switch";
        public bool ThrowInRender { get; set; }
        public void NotifyChanged() => StateHasChanged();

        public void ScheduleSelfRepostingLoop()
        {
            SynchronizationContext? ctx = SynchronizationContext.Current;
            if (ctx is not null)
            {
                ctx.Post(static state => ((RegressionFixtureRoot)state!).ScheduleSelfRepostingLoop(), this);
            }
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (ThrowInRender)
            {
                throw new InvalidOperationException("Simulated render failure during screenshot");
            }

            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                GapRow = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            // Duplicate sibling buttons with identical text in the same layer.
            Style btn = FrameBuilder.ButtonDefaultStyle with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(40f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            Style txt = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };

            uint b1 = b.OpenButton(in btn, selfId.Value, 10u, InteractionFlags.Clickable | InteractionFlags.Focusable, 1);
            b.SetTestId(b1, selfId.Value, 10u, "dup-first");
            _ = b.Text(in txt, "Duplicate"u8);
            b.CloseButton();

            uint b2 = b.OpenButton(in btn, selfId.Value, 11u, InteractionFlags.Clickable | InteractionFlags.Focusable, 2);
            b.SetTestId(b2, selfId.Value, 11u, "dup-second");
            _ = b.Text(in txt, "Duplicate"u8);
            b.CloseButton();

            // Button that triggers a self-reposting UI continuation loop.
            uint bLoop = b.OpenButton(in btn, selfId.Value, 12u, InteractionFlags.Clickable | InteractionFlags.Focusable, 3);
            b.SetTestId(bLoop, selfId.Value, 12u, "loop-btn");
            _ = b.Text(in txt, "Start Loop"u8);
            b.CloseButton();

            // Dynamic Switch TestId clearing check.
            if (!b.TryGetChild(selfId, 1u, 0u, out Switch? sw, out ComponentId swId))
            {
                sw = new Switch();
                swId = b.MountChild(selfId, 1u, 0u, sw);
            }

            sw.TestId = SwitchTestId;
            sw.Label = "Dynamic";
            b.RenderChild(sw, swId, paramsChanged: true);

            // Tall 20-row ScrollView (short 120px viewport) to require 4+ deterministic scroll steps.
            Style scrollStyle = Style.Default with
            {
                Width = Dimension.Px(260f),
                Height = Dimension.Px(120f),
                Direction = FlexDirection.Column,
                Overflow = OverflowMode.Clip,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            uint scrollIdx = b.OpenScrollView(in scrollStyle, ScrollDirection.Vertical, showScrollbar: false, componentId: selfId.Value, stableKey: 20u);
            b.SetTestId(scrollIdx, selfId.Value, 20u, "tall-scroll");
            for (int i = 0; i < 20; i++)
            {
                Style row = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(40f), FlexShrink = 0f };
                uint rIdx = b.OpenBox(in row, selfId.Value, (uint)(100 + i));
                b.SetTestId(rIdx, selfId.Value, (uint)(100 + i), $"tall-row-{i}");
                _ = b.Text(in txt, $"TallRow {i}");
                b.CloseBox();
            }

            b.CloseScrollView();
            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click)
            {
                return;
            }

            if (slotId == 1)
            {
                FirstDuplicateClicks++;
            }
            else if (slotId == 2)
            {
                SecondDuplicateClicks++;
            }
            else if (slotId == 3)
            {
                ScheduleSelfRepostingLoop();
            }
        }
    }

    [Fact]
    public async Task ReviewRegressions_MultiStepScrollTieBreakerSettleBoundsClearTestIdAndScreenshotError()
    {
        using RaviaTestHost<RegressionFixtureRoot> host = RaviaTestHost.Create(
            new RegressionFixtureRoot(),
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 520f, CaptureExceptions = true });
        IRaviaDriver driver = host;

        // 1. Tie-breaker consistency: FindByTextAsync and TapAsync(ByText) resolve the exact same first match.
        UiElementRef? foundDup = await driver.FindByTextAsync("Duplicate");
        Assert.NotNull(foundDup);
        await driver.TapAsync(UiTarget.ByText("Duplicate"));
        Assert.Equal(1, host.Root.FirstDuplicateClicks);
        Assert.Equal(0, host.Root.SecondDuplicateClicks);

        // 2. Multi-step deterministic ScrollUntilVisibleAsync (4+ steps @ 80pt) to mid-list row-12 without stalling!
        UiElementRef midRow = await driver.ScrollUntilVisibleAsync(
            UiTarget.ByKey("tall-scroll"),
            UiTarget.ByKey("tall-row-12"),
            ScrollSearchDirection.Down,
            stepDistancePt: 80f,
            maxScrolls: 15);
        Assert.Equal("tall-row-12", midRow.TestId);

        // Outer ScrollView node exposes inner content child's non-zero ScrollOffsetY.
        UiTreeSnapshot scrolledTree = host.GetTree();
        UiTreeNode? scrollNode = FindTreeNodeByKey(scrolledTree.Roots, "tall-scroll");
        Assert.NotNull(scrollNode);
        Assert.True(scrollNode.ScrollOffsetY > 100f, $"Expected inner scroll offset > 100, got {scrollNode.ScrollOffsetY}.");

        // 3. Clearing Switch.TestId removes stale metadata cleanly.
        Assert.NotNull(await driver.FindByKeyAsync("dyn-switch"));
        host.Root.SwitchTestId = null;
        host.Root.NotifyChanged();
        _ = host.Pump();
        Assert.Null(await driver.FindByKeyAsync("dyn-switch"));

        // 4. Self-reposting UI continuation hits MaxFrames cleanly without hanging, and respects CancellationToken.
        await driver.TapAsync(UiTarget.ByKey("loop-btn"));
        SettleResult timedOut = await driver.WaitForSettledAsync(new SettleOptions { MaxFrames = 5, ThrowOnTimeout = false });
        Assert.False(timedOut.Settled);
        Assert.Equal(5, timedOut.FramesAdvanced);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => driver.WaitForSettledAsync(null, cts.Token));

        // 5. CaptureScreenshotAsync throws RaviaAssertionException (never returns null) when Render throws under CaptureExceptions=true.
        host.Root.ThrowInRender = true;
        host.Root.NotifyChanged();
        await Assert.ThrowsAsync<RaviaAssertionException>(() => driver.CaptureScreenshotAsync());
        Assert.NotEmpty(await driver.GetRuntimeErrorsAsync());
    }

    private sealed class StaleIdentitySwapRoot : RaviaComponent
    {
        public bool ShowReplacement { get; set; }
        public int FirstClicks { get; private set; }
        public int ReplacementClicks { get; private set; }
        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                GapRow = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            Style btn = FrameBuilder.ButtonDefaultStyle with
            {
                Width = Dimension.Px(180f),
                Height = Dimension.Px(44f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            Style txt = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };

            if (!ShowReplacement)
            {
                uint firstIdx = b.OpenButton(in btn, selfId.Value, 10u, InteractionFlags.Clickable | InteractionFlags.Focusable, 1);
                b.SetTestId(firstIdx, selfId.Value, 10u, "btn-first");
                _ = b.Text(in txt, "First Action"u8);
                b.CloseButton();
            }
            else
            {
                // Occupies the EXACT same arena NodeIndex as "btn-first", but with a different StableKey.
                uint replIdx = b.OpenButton(in btn, selfId.Value, 20u, InteractionFlags.Clickable | InteractionFlags.Focusable, 2);
                b.SetTestId(replIdx, selfId.Value, 20u, "btn-replacement");
                _ = b.Text(in txt, "Replacement Action"u8);
                b.CloseButton();
            }

            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click)
            {
                return;
            }

            if (slotId == 1) FirstClicks++;
            else if (slotId == 2) ReplacementClicks++;
        }
    }

    [Fact]
    public async Task StaleElementTarget_WithStableIdentity_RejectsReusedNodeIndex_WhileUnkeyedFallsBackToNodeIndex()
    {
        using RaviaTestHost<StaleIdentitySwapRoot> host = RaviaTestHost.Create(new StaleIdentitySwapRoot());
        IRaviaDriver driver = host;

        UiElementRef? staleRef = await driver.FindByKeyAsync("btn-first");
        Assert.NotNull(staleRef);
        Assert.True(staleRef.ComponentId != 0 && staleRef.StableKey == 10u);

        // Swap "btn-first" out for "btn-replacement" at the exact same arena NodeIndex.
        host.Root.ShowReplacement = true;
        host.Root.NotifyChanged();
        _ = host.Pump();

        UiElementRef? replacementRef = await driver.FindByKeyAsync("btn-replacement");
        Assert.NotNull(replacementRef);
        Assert.Equal(staleRef.NodeIndex, replacementRef.NodeIndex);

        // Tapping the stale element ref MUST throw (not fall back to the reused NodeIndex and click the replacement!).
        RaviaAssertionException staleEx = await Assert.ThrowsAsync<RaviaAssertionException>(() => driver.TapAsync(staleRef));
        Assert.Contains("no matching element", staleEx.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, host.Root.FirstClicks);
        Assert.Equal(0, host.Root.ReplacementClicks);

        // Unkeyed element target (ComponentId == 0, StableKey == 0 on inner <Text>) still resolves via NodeIndex fallback.
        UiElementRef? unkeyedTextRef = await driver.FindByTextAsync("Replacement Action");
        Assert.NotNull(unkeyedTextRef);
        Assert.Equal(0u, unkeyedTextRef.StableKey);
        await driver.TapAsync(unkeyedTextRef);
        Assert.Equal(1, host.Root.ReplacementClicks);
    }

    private static UiTreeNode? FindTreeNodeByKey(IReadOnlyList<UiTreeNode> nodes, string key)
    {
        foreach (UiTreeNode n in nodes)
        {
            if (string.Equals(n.TestId, key, StringComparison.Ordinal))
            {
                return n;
            }

            UiTreeNode? child = FindTreeNodeByKey(n.Children, key);
            if (child is not null)
            {
                return child;
            }
        }

        return null;
    }
}
