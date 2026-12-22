using Ravia.Controls;
using Ravia.Host;
using Ravia.RichText;
using Ravia.Samples.M14;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Wave 7B Slice C7a (<c>M14c</c>) blocking tests (Must-Fail #1–#3):
/// CPU-capability hardening for shared forms, core controls, overlays, menus, dialogs,
/// bottom sheets, navigation drawer, snackbars, picker sheet modals, <see cref="ProgressBar"/>
/// reduced-motion, <c>&lt;SelectionArea&gt;</c>, <see cref="RichTextEditor"/>, and RTL mirroring.
/// </summary>
public sealed class LaneCW7aControlsSoftwareParityTests
{
    private static readonly VisualLintOptions AllVisualLintRules = new() { Rules = VisualLintRule.All };

    // OverlayHost renders a full-screen clickable backdrop scrim as a sibling of the modal panel in the
    // same overlay layer; check all contrast, overflow, truncation, and touch-target rules on open modals.
    private static readonly VisualLintOptions ModalVisualLintRules = new()
    {
        Rules = VisualLintRule.All & ~VisualLintRule.InteractiveOverlap,
    };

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

    // ───────────────────────────── Must-Fail #1 ─────────────────────────────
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

    // ───────────────────────────── Must-Fail #2 ─────────────────────────────
    private sealed class OverlaysAndChromeScene : RaviaComponent
    {
        private static readonly RaviaMenuItem[] s_subItems =
        [
            new("sub-a", "Export JSON", RaviaIcon.Download, "⇧⌘E"),
            new("sub-b", "Purge Subcache", RaviaIcon.Trash, "⇧⌫", IsDestructive: true),
        ];

        private static readonly RaviaMenuItem[] s_menuItems =
        [
            new("dup", "Duplicate", RaviaIcon.Copy, "⌘D"),
            new RaviaMenuItem("more", "Export Options", RaviaIcon.Download) { SubItems = s_subItems },
            new("sep", string.Empty, IsSeparator: true),
            new("del", "Delete Item", RaviaIcon.Trash, "⌫", IsDestructive: true),
        ];

        private static readonly RenderFragmentDelegate s_hostChildThunk = static (o, ref b, id, _) =>
            ((OverlaysAndChromeScene)o).RenderInner(ref b, id);

        private static readonly RenderFragmentDelegate s_menuTriggerThunk = static (o, ref b, id, _) =>
        {
            Style btn = Style.Default with
            {
                MinHeight = Dimension.Px(44f),
                Padding = new Edges(6f, 12f, 6f, 12f),
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                BorderRadius = Corners.All(8f),
                Flags = StyleFlags.RoleButton,
            };
            uint idx = b.OpenBox(in btn, id.Value, 901u, InteractionFlags.Clickable | InteractionFlags.Focusable);
            b.SetTestId(idx, id.Value, 901u, "menu-trigger");
            Style t = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in t, "Open Menu"u8);
            b.CloseBox();
        };

        private static readonly RenderFragmentDelegate s_sheetBodyThunk = static (_, ref b, _, _) =>
        {
            Style t = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in t, "Persistent sheet content"u8);
        };

        private static readonly RenderFragmentDelegate s_drawerBodyThunk = static (_, ref b, _, _) =>
        {
            Style t = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in t, "Navigation drawer body"u8);
        };

        public OverlayController Overlays { get; } = new();
        public TextDirection Direction { get; set; } = TextDirection.Ltr;
        public bool MenuOpen { get; set; }
        public bool BottomSheetVisible { get; set; }
        public bool DrawerOpen { get; set; }
        public bool IndeterminateProgress { get; set; }

        public void Refresh() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 2u, 0u, out Directionality? dir, out ComponentId dirId))
            {
                dir = new Directionality();
                dirId = b.MountChild(selfId, 2u, 0u, dir);
            }

            dir.Direction = Direction;
            dir.ChildContent = new RenderFragment(this, selfId, s_dirChildThunk);
            b.RenderChild(dir, dirId, paramsChanged: true, forceRender: true);
        }

        private static readonly RenderFragmentDelegate s_dirChildThunk = static (o, ref b, id, _) =>
        {
            var s = (OverlaysAndChromeScene)o;
            if (!b.TryGetChild(id, 1u, 0u, out OverlayHost? host, out ComponentId hostId))
            {
                host = new OverlayHost();
                hostId = b.MountChild(id, 1u, 0u, host);
            }

            host.Controller = s.Overlays;
            host.ChildContent = new RenderFragment(s, id, s_hostChildThunk);
            b.RenderChild(host, hostId, paramsChanged: true, forceRender: true);
        };

        private void RenderInner(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 10u, 0u, out Menu? menu, out ComponentId menuId))
            {
                menu = new Menu();
                menuId = b.MountChild(selfId, 10u, 0u, menu);
            }

            menu.IsOpen = MenuOpen;
            menu.Items = s_menuItems;
            menu.TestId = "c7a-menu";
            menu.Trigger = new RenderFragment(this, selfId, s_menuTriggerThunk);
            b.RenderChild(menu, menuId, paramsChanged: true, forceRender: true);

            if (!b.TryGetChild(selfId, 11u, 0u, out ProgressBar? bar, out ComponentId barId))
            {
                bar = new ProgressBar();
                barId = b.MountChild(selfId, 11u, 0u, bar);
            }

            bar.Value = 50.0;
            bar.Indeterminate = IndeterminateProgress;
            bar.Animated = false;
            bar.AriaLabel = "CPU progress";
            bar.TestId = "c7a-progress";
            b.RenderChild(bar, barId, paramsChanged: true, forceRender: true);

            if (!b.TryGetChild(selfId, 12u, 0u, out BottomSheet? sheet, out ComponentId sheetId))
            {
                sheet = new BottomSheet();
                sheetId = b.MountChild(selfId, 12u, 0u, sheet);
            }

            sheet.IsVisible = BottomSheetVisible;
            sheet.TestId = "c7a-sheet";
            sheet.ChildContent = new RenderFragment(this, selfId, s_sheetBodyThunk);
            b.RenderChild(sheet, sheetId, paramsChanged: true, forceRender: true);

            if (!b.TryGetChild(selfId, 13u, 0u, out NavigationDrawer? drawer, out ComponentId drawerId))
            {
                drawer = new NavigationDrawer();
                drawerId = b.MountChild(selfId, 13u, 0u, drawer);
            }

            drawer.IsOpen = DrawerOpen;
            drawer.TestId = "c7a-drawer";
            drawer.ChildContent = new RenderFragment(this, selfId, s_drawerBodyThunk);
            b.RenderChild(drawer, drawerId, paramsChanged: true, forceRender: true);

            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e) { _ = slotId; _ = e; }
    }

    [Fact]
    public async Task MustFail2_OverlaysMenusDialogsSheetsSnackbars_ContrastFocusRingsScrimsAndReducedMotion()
    {
        var scene = new OverlaysAndChromeScene();
        using RaviaTestHost<OverlaysAndChromeScene> host = RaviaTestHost.CreateSoftwareOnly(scene, 960f, 620f);
        host.AssertNoWgpuInitialized();

        // 1. ConfirmDialog (standard + destructive): WCAG AA in Light & Dark, focus ring, High Contrast border & scrim.
        Task<bool> stdTask = scene.Overlays.ShowConfirmAsync(new ConfirmDialogOptions(
            "Save Changes?", "Apply configuration updates.", "Save", "Cancel", IsDestructive: false));
        await host.WaitForSettledAsync();
        await AssertLightAndDarkNoVisualIssuesAsync(host, ModalVisualLintRules);

        // Normal-contrast dialog panel preserves 1 pt BorderSubtle (SW3 parity).
        bool foundNormalDialogBorder = false;
        foreach (ref readonly ElementNode node in host.Arena.ActiveNodes)
        {
            if (node.Style.BorderWidth == 1f &&
                node.Style.BorderColor == ColorToken.FromTheme(ThemeColorId.BorderSubtle) &&
                node.Style.Background == ColorToken.FromTheme(ThemeColorId.Surface))
            {
                foundNormalDialogBorder = true;
                break;
            }
        }

        Assert.True(foundNormalDialogBorder, "Normal-contrast dialog panel must preserve 1 pt BorderSubtle.");

        // Reduced Transparency + High Contrast deepens scrim to 0x000000CCu and upgrades panel border to 2 pt BorderStrong.
        _ = host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersReducedTransparency: true, prefersHighContrast: true));
        await host.WaitForSettledAsync();
        bool foundDeepScrim = false;
        bool foundHcPanelBorder = false;
        foreach (ref readonly ElementNode node in host.Arena.ActiveNodes)
        {
            if (node.Style.Background == ColorToken.FromHexRgba(0x000000CCu))
            {
                foundDeepScrim = true;
            }

            if (node.Style.BorderWidth >= 2f &&
                node.Style.BorderColor == ColorToken.FromTheme(ThemeColorId.BorderStrong) &&
                node.Style.Background == ColorToken.FromTheme(ThemeColorId.Surface))
            {
                foundHcPanelBorder = true;
            }
        }

        Assert.True(foundDeepScrim, "Modal scrim must deepen to 0x000000CCu under ReducedTransparency/HighContrast.");
        Assert.True(foundHcPanelBorder, "Modal panel must upgrade to >= 2 pt BorderStrong under HighContrast.");

        // Keyboard Tab shows FocusRing border on dialog button.
        await host.SendKeyAsync(KeyCode.Tab, KeyModifiers.None, isRepeat: false);
        bool foundDialogFocusRing = HasAnyFocusRingBorder(host.Arena);
        Assert.True(foundDialogFocusRing, "Tab inside ConfirmDialog must render FocusRing border.");

        scene.Overlays.CancelAllPending();
        await host.WaitForSettledAsync();
        Assert.False(await stdTask);

        // Destructive ConfirmDialog in Light & Dark.
        _ = host.SetAccessibilityPreferences(AccessibilityPreferences.Default);
        Task<bool> destTask = scene.Overlays.ShowConfirmAsync(new ConfirmDialogOptions(
            "Delete Project?", "This action cannot be undone.", "Delete", "Cancel", IsDestructive: true));
        await host.WaitForSettledAsync();
        await AssertLightAndDarkNoVisualIssuesAsync(host, ModalVisualLintRules);
        scene.Overlays.CancelAllPending();
        await host.WaitForSettledAsync();
        Assert.False(await destTask);

        // 2. Menu (shortcuts + resting & hovered destructive + High Contrast).
        scene.MenuOpen = true;
        scene.Refresh();
        await host.WaitForSettledAsync();
        await AssertLightAndDarkNoVisualIssuesAsync(host);

        // Hover destructive item ("Delete Item") in Light mode: must pass WCAG AA (stays on Surface + Danger border, NOT SurfaceHover).
        UiElementRef? deleteItem = await host.FindByAriaLabelAsync("Delete Item");
        Assert.NotNull(deleteItem);
        await host.MovePointerAsync(deleteItem.Bounds.X + (deleteItem.Bounds.Width * 0.5f), deleteItem.Bounds.Y + (deleteItem.Bounds.Height * 0.5f));
        await host.WaitForSettledAsync();
        await AssertLightAndDarkNoVisualIssuesAsync(host);

        _ = host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersHighContrast: true));
        await host.WaitForSettledAsync();
        Assert.True(HasBorderStrongAtLeast2Pt(host.Arena), "High-Contrast Menu surface must apply >= 2 pt BorderStrong.");
        scene.MenuOpen = false;
        scene.Refresh();
        _ = host.SetAccessibilityPreferences(AccessibilityPreferences.Default);
        await host.WaitForSettledAsync();

        // 3. Snackbar (resting & hovered Action + Dismiss + specific keyboard Tab focus ring on Action & Dismiss + Touch short-label "OK" >= 44x44).
        _ = scene.Overlays.ShowSnackbar(new SnackbarOptions(
            Message: "Item archived",
            Severity: SnackbarSeverity.Info,
            ActionLabel: "Undo"));
        await host.WaitForSettledAsync();
        await AssertLightAndDarkNoVisualIssuesAsync(host);

        UiElementRef? undoBtn = await host.FindByAriaLabelAsync("Undo");
        Assert.NotNull(undoBtn);
        await host.MovePointerAsync(undoBtn.Bounds.X + (undoBtn.Bounds.Width * 0.5f), undoBtn.Bounds.Y + (undoBtn.Bounds.Height * 0.5f));
        await host.WaitForSettledAsync();
        await AssertLightAndDarkNoVisualIssuesAsync(host);

        Assert.True(
            await TabUntilNodeHasFocusRingAsync(host, () => host.FindByAriaLabelAsync("Undo")),
            "Snackbar Action button must show >= 2 pt FocusRing border on keyboard Tab.");
        Assert.True(
            await TabUntilNodeHasFocusRingAsync(host, () => host.FindByAriaLabelAsync("Dismiss notification")),
            "Snackbar Dismiss button must show >= 2 pt FocusRing border on keyboard Tab.");
        scene.Overlays.CancelAllPending();
        await host.WaitForSettledAsync();

        // Touch modality short-label Snackbar Action ("OK") must meet >= 44x44 pt minimum hit target.
        await host.SetViewportAsync(390f, 844f, dpiScale: 1f, modality: InputModality.Touch);
        _ = scene.Overlays.ShowSnackbar(new SnackbarOptions(
            Message: "Saved",
            Severity: SnackbarSeverity.Success,
            ActionLabel: "OK"));
        await host.WaitForSettledAsync();
        await AssertLightAndDarkNoVisualIssuesAsync(host);
        UiElementRef? okBtn = await host.FindByAriaLabelAsync("OK");
        Assert.NotNull(okBtn);
        Assert.True(
            okBtn.Bounds.Width >= 44f && okBtn.Bounds.Height >= 44f,
            $"Touch Snackbar short-label 'OK' action must be >= 44x44 pt, got {okBtn.Bounds.Width:F1}x{okBtn.Bounds.Height:F1}.");
        scene.Overlays.CancelAllPending();
        await host.WaitForSettledAsync();
        await host.SetViewportAsync(960f, 620f, dpiScale: 1f, modality: InputModality.Pointer);

        // 4. BottomSheet & NavigationDrawer (normal BorderSubtle vs High-Contrast 2 pt BorderStrong + deepened scrim).
        scene.BottomSheetVisible = true;
        scene.Refresh();
        await host.WaitForSettledAsync();
        _ = host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersHighContrast: true));
        await host.WaitForSettledAsync();
        Assert.True(HasBorderStrongAtLeast2Pt(host.Arena), "BottomSheet must upgrade to >= 2 pt BorderStrong in High Contrast.");
        scene.BottomSheetVisible = false;

        scene.DrawerOpen = true;
        scene.Refresh();
        await host.WaitForSettledAsync();
        bool drawerDeepScrim = false;
        foreach (ref readonly ElementNode node in host.Arena.ActiveNodes)
        {
            if (node.Style.Background == ColorToken.FromHexRgba(0x000000CCu))
            {
                drawerDeepScrim = true;
                break;
            }
        }

        Assert.True(drawerDeepScrim, "NavigationDrawer scrim must deepen to 0x000000CCu under High Contrast / Reduced Transparency.");
        Assert.True(HasBorderStrongAtLeast2Pt(host.Arena), "NavigationDrawer panel must upgrade to >= 2 pt BorderStrong in High Contrast.");
        scene.DrawerOpen = false;
        scene.Refresh();
        _ = host.SetAccessibilityPreferences(AccessibilityPreferences.Default);
        await host.WaitForSettledAsync();

        // 5. All 5 Picker Sheet Modals: contrast in Light & Dark + specific FocusRing on target footer buttons + Select empty state.
        await host.SetViewportAsync(390f, 844f, dpiScale: 1f, modality: InputModality.Touch);

        // 5a. DatePickerSheetModal (disabled Today + Clear).
        Task<OverlayResult<DatePickerSheetResult>> dateTask = scene.Overlays.ShowSheetAsync<DatePickerSheetResult>(
            new SheetOptions(Title: "Select Date", Presentation: SheetPresentationMode.AlwaysSheet),
            static () => new DatePickerSheetModal
            {
                SelectedDate = new DateOnly(2026, 6, 15),
                MinDate = new DateOnly(2026, 6, 10),
                MaxDate = new DateOnly(2026, 6, 20),
                Today = new DateOnly(2026, 6, 1), // < MinDate -> disabled Today button!
                Clearable = true,
            });
        await host.WaitForSettledAsync();
        await AssertLightAndDarkNoVisualIssuesAsync(host, ModalVisualLintRules);
        Assert.True(
            await TabUntilButtonWithTextHasFocusRingAsync(host, "Clear"),
            "DatePickerSheetModal Clear button must render >= 2 pt FocusRing border on Tab.");
        scene.Overlays.CancelAllPending();
        await host.WaitForSettledAsync();
        _ = await dateTask;

        // 5b. DatePickerSheetModal (enabled Today).
        Task<OverlayResult<DatePickerSheetResult>> dateEnabledTask = scene.Overlays.ShowSheetAsync<DatePickerSheetResult>(
            new SheetOptions(Title: "Select Date", Presentation: SheetPresentationMode.AlwaysSheet),
            static () => new DatePickerSheetModal
            {
                SelectedDate = new DateOnly(2026, 6, 15),
                Today = new DateOnly(2026, 6, 15),
                Clearable = true,
            });
        await host.WaitForSettledAsync();
        await AssertLightAndDarkNoVisualIssuesAsync(host, ModalVisualLintRules);
        Assert.True(
            await TabUntilButtonWithTextHasFocusRingAsync(host, "Today"),
            "DatePickerSheetModal enabled Today button must render >= 2 pt FocusRing border on Tab.");
        scene.Overlays.CancelAllPending();
        await host.WaitForSettledAsync();
        _ = await dateEnabledTask;

        // 5c. DateRangePickerSheetModal.
        Task<OverlayResult<DateRangePickerSheetResult>> rangeTask = scene.Overlays.ShowSheetAsync<DateRangePickerSheetResult>(
            new SheetOptions(Title: "Select Range", Presentation: SheetPresentationMode.AlwaysSheet),
            static () => new DateRangePickerSheetModal
            {
                SelectedRange = new DateRange(new DateOnly(2026, 6, 10), new DateOnly(2026, 6, 14)),
                Today = new DateOnly(2026, 6, 15),
                Clearable = true,
            });
        await host.WaitForSettledAsync();
        await AssertLightAndDarkNoVisualIssuesAsync(host, ModalVisualLintRules);
        Assert.True(
            await TabUntilButtonWithTextHasFocusRingAsync(host, "Clear"),
            "DateRangePickerSheetModal Clear button must render >= 2 pt FocusRing border on Tab.");
        scene.Overlays.CancelAllPending();
        await host.WaitForSettledAsync();
        _ = await rangeTask;

        // 5d. DateTimePickerSheetModal.
        Task<OverlayResult<DateTimePickerSheetResult>> dtTask = scene.Overlays.ShowSheetAsync<DateTimePickerSheetResult>(
            new SheetOptions(Title: "Select Date & Time", Presentation: SheetPresentationMode.AlwaysSheet),
            static () => new DateTimePickerSheetModal
            {
                SelectedDateTime = new DateTime(2026, 6, 15, 10, 30, 0),
                Today = new DateOnly(2026, 6, 15),
                Clearable = true,
            });
        await host.WaitForSettledAsync();
        await AssertLightAndDarkNoVisualIssuesAsync(host, ModalVisualLintRules);
        Assert.True(
            await TabUntilButtonWithTextHasFocusRingAsync(host, "Done"),
            "DateTimePickerSheetModal Done button must render >= 2 pt FocusRing border on Tab.");
        Assert.True(
            await TabUntilButtonWithTextHasFocusRingAsync(host, "Clear"),
            "DateTimePickerSheetModal Clear button must render >= 2 pt FocusRing border on Tab.");
        scene.Overlays.CancelAllPending();
        await host.WaitForSettledAsync();
        _ = await dtTask;

        // 5e. TimePickerSheetModal.
        Task<OverlayResult<TimePickerSheetResult>> timeTask = scene.Overlays.ShowSheetAsync<TimePickerSheetResult>(
            new SheetOptions(Title: "Select Time", Presentation: SheetPresentationMode.AlwaysSheet),
            static () => new TimePickerSheetModal
            {
                SelectedTime = new TimeOnly(10, 30),
                Clearable = true,
            });
        await host.WaitForSettledAsync();
        await AssertLightAndDarkNoVisualIssuesAsync(host, ModalVisualLintRules);
        Assert.True(
            await TabUntilButtonWithTextHasFocusRingAsync(host, "Done"),
            "TimePickerSheetModal Done button must render >= 2 pt FocusRing border on Tab.");
        Assert.True(
            await TabUntilButtonWithTextHasFocusRingAsync(host, "Clear"),
            "TimePickerSheetModal Clear button must render >= 2 pt FocusRing border on Tab.");
        scene.Overlays.CancelAllPending();
        await host.WaitForSettledAsync();
        _ = await timeTask;

        // 5f. SelectSheetModal (descriptions, Done, Clear All) + empty state ("No matching options").
        SelectOption[] selectOptions =
        [
            new("a", "Alpha Option", Description: "Primary description text"),
            new("b", "Beta Option", Description: "Secondary description text"),
        ];
        Task<OverlayResult<SelectSheetResult>> selectTask = scene.Overlays.ShowSheetAsync<SelectSheetResult>(
            new SheetOptions(Title: "Select Items", Presentation: SheetPresentationMode.AlwaysSheet),
            () => new SelectSheetModal
            {
                Options = selectOptions,
                MultiSelect = true,
                SelectedValues = ["a"],
                Searchable = true,
                Clearable = true,
            });
        await host.WaitForSettledAsync();
        await AssertLightAndDarkNoVisualIssuesAsync(host, ModalVisualLintRules);
        Assert.True(
            await TabUntilButtonWithTextHasFocusRingAsync(host, "Clear All"),
            "SelectSheetModal Clear All button must render >= 2 pt FocusRing border on Tab.");
        Assert.True(
            await TabUntilButtonWithTextHasFocusRingAsync(host, "Done"),
            "SelectSheetModal Done button must render >= 2 pt FocusRing border on Tab.");
        scene.Overlays.CancelAllPending();
        await host.WaitForSettledAsync();
        _ = await selectTask;

        Task<OverlayResult<SelectSheetResult>> emptySelectTask = scene.Overlays.ShowSheetAsync<SelectSheetResult>(
            new SheetOptions(Title: "Empty Select", Presentation: SheetPresentationMode.AlwaysSheet),
            static () => new SelectSheetModal
            {
                Options = Array.Empty<SelectOption>(),
                MultiSelect = false,
                Searchable = true,
            });
        await host.WaitForSettledAsync();
        Assert.NotNull(await host.FindByTextAsync("No matching options"));
        await AssertLightAndDarkNoVisualIssuesAsync(host, ModalVisualLintRules);
        scene.Overlays.CancelAllPending();
        await host.WaitForSettledAsync();
        _ = await emptySelectTask;

        // 6. ProgressBar Indeterminate under PrefersReducedMotion & LowPowerMode (both LTR and RTL): centered visible indicator + 0 active animations.
        await host.SetViewportAsync(960f, 620f, dpiScale: 1f, modality: InputModality.Pointer);
        scene.IndeterminateProgress = true;
        scene.Direction = TextDirection.Ltr;
        scene.Refresh();
        _ = host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersReducedMotion: true));
        await host.WaitForSettledAsync();
        Assert.Equal(0, host.ComponentHost.Animations.ActiveCount);
        AssertStaticCenteredIndeterminateBar(host.Arena, isRtl: false);

        _ = host.SetAccessibilityPreferences(new AccessibilityPreferences(lowPowerMode: true));
        await host.WaitForSettledAsync();
        Assert.Equal(0, host.ComponentHost.Animations.ActiveCount);
        AssertStaticCenteredIndeterminateBar(host.Arena, isRtl: false);

        scene.Direction = TextDirection.Rtl;
        scene.Refresh();
        _ = host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersReducedMotion: true));
        await host.WaitForSettledAsync();
        Assert.Equal(0, host.ComponentHost.Animations.ActiveCount);
        AssertStaticCenteredIndeterminateBar(host.Arena, isRtl: true);
    }

    private static async Task<bool> TabUntilNodeHasFocusRingAsync(
        RaviaTestHost host,
        Func<Task<UiElementRef?>> findTargetAsync,
        int maxTabs = 24)
    {
        for (int i = 0; i < maxTabs; i++)
        {
            await host.SendKeyAsync(KeyCode.Tab, KeyModifiers.None, isRepeat: false);
            UiElementRef? el = await findTargetAsync();
            if (el is not null &&
                el.NodeIndex < (uint)host.Arena.NodeCount &&
                host.Arena.ActiveNodes[(int)el.NodeIndex].Style.BorderWidth >= 2f &&
                host.Arena.ActiveNodes[(int)el.NodeIndex].Style.BorderColor == ColorToken.FromTheme(ThemeColorId.FocusRing))
            {
                return true;
            }
        }

        return false;
    }

    private static async Task<bool> TabUntilButtonWithTextHasFocusRingAsync(
        RaviaTestHost host,
        string buttonText,
        int maxTabs = 96)
    {
        for (int i = 0; i < maxTabs; i++)
        {
            await host.SendKeyAsync(KeyCode.Tab, KeyModifiers.None, isRepeat: false);
            UiElementRef? textEl = await host.FindByTextAsync(buttonText);
            if (textEl is not null && textEl.NodeIndex < (uint)host.Arena.NodeCount)
            {
                uint targetChild = textEl.NodeIndex;
                ReadOnlySpan<ElementNode> nodes = host.Arena.ActiveNodes;
                for (int idx = 0; idx < nodes.Length; idx++)
                {
                    uint child = nodes[idx].FirstChildIndex;
                    while (child != ElementNode.NoneIndex && child < (uint)nodes.Length)
                    {
                        if (child == targetChild)
                        {
                            if (nodes[idx].Style.BorderWidth >= 2f &&
                                nodes[idx].Style.BorderColor == ColorToken.FromTheme(ThemeColorId.FocusRing))
                            {
                                return true;
                            }

                            break;
                        }

                        child = nodes[(int)child].NextSiblingIndex;
                    }
                }
            }
        }

        return false;
    }

    private static bool HasAnyFocusRingBorder(FrameArena arena)
    {
        foreach (ref readonly ElementNode node in arena.ActiveNodes)
        {
            if (node.Style.BorderWidth >= 1.5f &&
                node.Style.BorderColor == ColorToken.FromTheme(ThemeColorId.FocusRing))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasBorderStrongAtLeast2Pt(FrameArena arena)
    {
        foreach (ref readonly ElementNode node in arena.ActiveNodes)
        {
            if (node.Style.BorderWidth >= 2f &&
                node.Style.BorderColor == ColorToken.FromTheme(ThemeColorId.BorderStrong))
            {
                return true;
            }
        }

        return false;
    }

    private static void AssertStaticCenteredIndeterminateBar(FrameArena arena, bool isRtl)
    {
        bool foundCentered = false;
        foreach (ref readonly ElementNode node in arena.ActiveNodes)
        {
            if (node.Style.Background == ColorToken.FromTheme(ThemeColorId.Accent) &&
                node.Style.Width.Unit == DimensionUnit.Percent &&
                MathF.Abs(node.Style.Width.Value - 35f) < 0.1f &&
                node.Style.VisualEffectIndex != 0)
            {
                VisualEffect fx = arena.ActiveVisualEffects[(int)(node.Style.VisualEffectIndex - 1)];
                if (isRtl)
                {
                    Assert.True(fx.TranslateX < 0f, $"RTL static indeterminate indicator must center leftward (TranslateX < 0), got {fx.TranslateX}.");
                }
                else
                {
                    Assert.True(fx.TranslateX > 0f, $"LTR static indeterminate indicator must stay visible inside track (TranslateX > 0), got {fx.TranslateX}.");
                }

                foundCentered = true;
                break;
            }
        }

        Assert.True(foundCentered, "Expected centered 35% indeterminate ProgressBar indicator under ReducedMotion / LowPowerMode.");
    }

    // ───────────────────────────── Must-Fail #3 ─────────────────────────────
    private sealed class RichTextAndRtlScene : RaviaComponent
    {
        private static readonly RaviaMenuItem[] s_subItems = [new("sub", "Sub Action")];
        private static readonly RaviaMenuItem[] s_menuItems = [new RaviaMenuItem("parent", "Parent") { SubItems = s_subItems }];

        private static readonly RenderFragmentDelegate s_dirChildThunk = static (o, ref b, id, _) =>
            ((RichTextAndRtlScene)o).RenderBody(ref b, id);
        private static readonly RenderFragmentDelegate s_radioChildrenThunk = static (o, ref b, id, _) =>
        {
            var s = (RichTextAndRtlScene)o;
            for (int i = 0; i < 2; i++)
            {
                if (!b.TryGetChild(id, 40u, (uint)i, out RadioButton<string>? rb, out ComponentId rbId))
                {
                    rb = new RadioButton<string>();
                    rbId = b.MountChild(id, 40u, (uint)i, rb);
                }

                rb.Value = i == 0 ? "first" : "second";
                rb.Label = i == 0 ? "First" : "Second";
                rb.TestId = i == 0 ? "rtl-radio-0" : "rtl-radio-1";
                b.RenderChild(rb, rbId, paramsChanged: false);
            }
        };
        private static readonly RaviaCallbackDelegate<string> s_radioChangedThunk = static (o, v) =>
        {
            var s = (RichTextAndRtlScene)o;
            s.SelectedRadio = v;
            s.StateHasChanged();
        };
        private static readonly RenderFragmentDelegate s_menuTriggerThunk = static (_, ref b, id, _) =>
        {
            Style btn = Style.Default with
            {
                MinHeight = Dimension.Px(34f),
                Padding = new Edges(6f, 10f, 6f, 10f),
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                BorderRadius = Corners.All(6f),
                Flags = StyleFlags.RoleButton,
            };
            _ = b.OpenBox(in btn, id.Value, 501u, InteractionFlags.Clickable | InteractionFlags.Focusable);
            Style t = Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in t, "RTL Menu"u8);
            b.CloseBox();
        };

        private readonly RaviaCallback<string> _radioCb;

        public TextDirection Direction { get; set; } = TextDirection.Ltr;
        public RichDocument Document { get; }
        public RichTextEditor? EditorInstance { get; private set; }
        public Menu? MenuInstance { get; private set; }
        public bool MenuOpen { get; set; }
        public string SelectedRadio { get; set; } = "first";

        public RichTextAndRtlScene()
        {
            _radioCb = new RaviaCallback<string>(this, s_radioChangedThunk);
            Document = new RichDocument();
            Document.InsertText("Hello code and link");
            Document.ToggleMark(RichInlineMarks.Code, new RichDocumentSelection(new RichDocumentPosition(0, 6), new RichDocumentPosition(0, 10)));
            Document.SetLink("https://ravia.dev", new RichDocumentSelection(new RichDocumentPosition(0, 15), new RichDocumentPosition(0, 19)));
            Document.SplitBlock();
            Document.InsertText("Quoted RTL block مرحبا");
            Document.SetBlockKind(RichBlockKind.BlockQuote, new RichDocumentSelection(new RichDocumentPosition(1, 0), new RichDocumentPosition(1, 5)));
        }

        public void Refresh() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out Directionality? dir, out ComponentId dirId))
            {
                dir = new Directionality();
                dirId = b.MountChild(selfId, 1u, 0u, dir);
            }

            dir.Direction = Direction;
            dir.ChildContent = new RenderFragment(this, selfId, s_dirChildThunk);
            b.RenderChild(dir, dirId, paramsChanged: true, forceRender: true);
        }

        private void RenderBody(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 10f,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.OpenBox(in root);

            Style selStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Padding = Edges.All(8f),
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                BorderRadius = Corners.All(6f),
            };
            uint selIdx = b.BeginSelectionArea(in selStyle, selfId.Value, 10u);
            b.SetTestId(selIdx, selfId.Value, 10u, "c7a-selection");
            Style selTextStyle = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in selTextStyle, "Selectable CPU text · مرحبا بالعالم"u8);
            b.EndSelectionArea();

            if (!b.TryGetChild(selfId, 11u, 0u, out RichTextEditor? editor, out ComponentId edId))
            {
                editor = new RichTextEditor();
                edId = b.MountChild(selfId, 11u, 0u, editor);
            }

            EditorInstance = editor;
            editor.Document = Document;
            editor.ToolbarMode = RichTextToolbarMode.Standard;
            editor.TestId = "c7a-richtext";
            editor.Style = StyleOverride.Empty.WithWidth(Dimension.Percent(100f)).WithHeight(Dimension.Px(240f));
            b.RenderChild(editor, edId, paramsChanged: true, forceRender: true);

            if (!b.TryGetChild(selfId, 12u, 0u, out RadioGroup<string>? rg, out ComponentId rgId))
            {
                rg = new RadioGroup<string>();
                rgId = b.MountChild(selfId, 12u, 0u, rg);
            }

            rg.Orientation = Orientation.Horizontal;
            rg.Value = SelectedRadio;
            rg.ValueChanged = _radioCb;
            rg.TestId = "rtl-radio-group";
            rg.ChildContent = new RenderFragment(this, selfId, s_radioChildrenThunk);
            b.RenderChild(rg, rgId, paramsChanged: true, forceRender: true);

            if (!b.TryGetChild(selfId, 13u, 0u, out Menu? menu, out ComponentId menuId))
            {
                menu = new Menu();
                menuId = b.MountChild(selfId, 13u, 0u, menu);
            }

            MenuInstance = menu;
            menu.IsOpen = MenuOpen;
            menu.Items = s_menuItems;
            menu.TestId = "rtl-menu";
            menu.Trigger = new RenderFragment(this, selfId, s_menuTriggerThunk);
            b.RenderChild(menu, menuId, paramsChanged: true, forceRender: true);

            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e) { _ = slotId; _ = e; }
    }

    [Fact]
    public async Task MustFail3_SelectionAreaRichTextEditorAndRtl_CpuCapabilities_EditingFocusSpanContrastAndLinkBar()
    {
        var scene = new RichTextAndRtlScene();
        using RaviaTestHost<RichTextAndRtlScene> host = RaviaTestHost.CreateSoftwareOnly(scene, 960f, 620f);
        host.AssertNoWgpuInitialized();

        await AssertLightAndDarkNoVisualIssuesAsync(host);

        // 1. Direct ActiveRichTextSpans inspection: inline Code & Link resolve to BadgeText with >= 4.5:1 in Light & Dark!
        ThemePalette dark = ThemePalettes.Dark;
        ThemePalette light = ThemePalettes.Light;
        ThemeColorRgba darkSurface = dark.GetColor(ThemeColorId.Surface);
        ThemeColorRgba lightSurface = light.GetColor(ThemeColorId.Surface);

        int badgeSpanCount = 0;
        foreach (ref readonly RichTextSpan span in host.Arena.ActiveRichTextSpans)
        {
            if (span.Color == ColorToken.FromTheme(ThemeColorId.BadgeText))
            {
                badgeSpanCount++;
                double darkRatio = VisualLinter.ComputeContrastRatio(dark.Resolve(span.Color), darkSurface);
                double lightRatio = VisualLinter.ComputeContrastRatio(light.Resolve(span.Color), lightSurface);
                Assert.True(darkRatio >= 4.5, $"Dark span contrast {darkRatio:F2} < 4.5");
                Assert.True(lightRatio >= 4.5, $"Light span contrast {lightRatio:F2} < 4.5");
            }
        }

        Assert.True(badgeSpanCount >= 2, $"Expected >= 2 BadgeText spans (Code + Link), found {badgeSpanCount}.");

        // 2. SelectionArea select-all (Cmd/Ctrl+A) in CPU mode selects the expected copy.
        await host.TapAsync(UiTarget.ByKey("c7a-selection"));
        await host.SendKeyAsync(KeyCode.A, KeyModifiers.Control, isRepeat: false);
        await host.WaitForSettledAsync();
        Assert.Contains("Selectable CPU text", host.ComponentHost.GetSelectedText(host.Arena), StringComparison.Ordinal);

        // 3. Unfocused High Contrast root border is 2 pt BorderStrong; focused root border is 2 pt FocusRing.
        _ = host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersHighContrast: true));
        await host.WaitForSettledAsync();
        Assert.True(HasBorderStrongAtLeast2Pt(host.Arena), "Unfocused High-Contrast RichTextEditor must have >= 2 pt BorderStrong.");

        _ = host.SetAccessibilityPreferences(AccessibilityPreferences.Default);
        await host.TapAsync(UiTarget.ByKey("c7a-richtext"));
        await host.WaitForSettledAsync();
        Assert.True(HasAnyFocusRingBorder(host.Arena), "Focused RichTextEditor must render 2 pt FocusRing border.");

        // 3b. Interactive typing & toolbar formatting toggle mutate scene.Document cleanly in CPU mode.
        scene.Document.Selection = RichDocumentSelection.Collapsed(0, 0);
        uint versionBeforeEdit = scene.Document.Version;
        Assert.True(scene.EditorInstance!.HandleTextInput(RichTextEditor.EditorSurfaceKey, "Edit "u8));
        await host.WaitForSettledAsync();
        Assert.True(scene.Document.Version > versionBeforeEdit);
        Assert.StartsWith("Edit ", System.Text.Encoding.UTF8.GetString(scene.Document.GetBlock(0).Utf8Span), StringComparison.Ordinal);

        scene.Document.Selection = new RichDocumentSelection(new RichDocumentPosition(0, 0), new RichDocumentPosition(0, 4));
        UiElementRef? boldBtn = await host.FindByAriaLabelAsync("Bold");
        Assert.NotNull(boldBtn);
        await host.TapAsync(UiTarget.FromElement(boldBtn));
        await host.WaitForSettledAsync();
        Assert.True(scene.Document.HasMark(RichInlineMarks.Bold, new RichDocumentSelection(new RichDocumentPosition(0, 0), new RichDocumentPosition(0, 4))));

        // 4. Link editor bar: Apply/Unlink/Cancel carry Focusable | KeyInput, Tab -> specific 2 pt FocusRing, Escape closes + restores typing, Tab -> Enter commits.
        UiElementRef? linkBtn = await host.FindByAriaLabelAsync("Insert or edit link");
        Assert.NotNull(linkBtn);
        await host.TapAsync(UiTarget.FromElement(linkBtn));
        await host.WaitForSettledAsync();
        Assert.True(scene.EditorInstance!.IsLinkEditorOpen);

        uint applyKey = RichTextEditor.GetToolbarStableKey(RichTextEditor.EventSlotLinkApply);
        uint removeKey = RichTextEditor.GetToolbarStableKey(RichTextEditor.EventSlotLinkRemove);
        uint cancelKey = RichTextEditor.GetToolbarStableKey(RichTextEditor.EventSlotLinkCancel);
        int focusableLinkButtons = 0;
        foreach (ref readonly ElementNode node in host.Arena.ActiveNodes)
        {
            if (node.StableKey == applyKey || node.StableKey == removeKey || node.StableKey == cancelKey)
            {
                Assert.True((node.InteractionFlags & InteractionFlags.Focusable) != 0);
                Assert.True((node.InteractionFlags & InteractionFlags.KeyInput) != 0);
                focusableLinkButtons++;
            }
        }

        Assert.Equal(3, focusableLinkButtons);

        // Tab specifically onto the Apply link-bar button and verify its exact 2 pt FocusRing border.
        bool applyFocused = false;
        for (int t = 0; t < 16; t++)
        {
            await host.SendKeyAsync(KeyCode.Tab, KeyModifiers.None, isRepeat: false);
            foreach (ref readonly ElementNode node in host.Arena.ActiveNodes)
            {
                if (node.StableKey == applyKey &&
                    node.Style.BorderWidth >= 2f &&
                    node.Style.BorderColor == ColorToken.FromTheme(ThemeColorId.FocusRing))
                {
                    applyFocused = true;
                    break;
                }
            }

            if (applyFocused)
            {
                break;
            }
        }

        Assert.True(applyFocused, "Tab onto Apply link-bar button must render >= 2 pt FocusRing border on that exact button.");

        // Press Escape on focused link-bar button -> closes link editor bar cleanly and restores editor typing.
        await host.SendKeyAsync(KeyCode.Escape, KeyModifiers.None, isRepeat: false);
        await host.WaitForSettledAsync();
        Assert.False(scene.EditorInstance!.IsLinkEditorOpen, "Escape on focused link-bar button must close link editor.");
        scene.Document.Selection = RichDocumentSelection.Collapsed(0, 0);
        Assert.True(scene.EditorInstance!.HandleTextInput(RichTextEditor.EditorSurfaceKey, "Ok "u8));
        Assert.StartsWith("Ok Edit ", System.Text.Encoding.UTF8.GetString(scene.Document.GetBlock(0).Utf8Span), StringComparison.Ordinal);

        // Reopen link bar on "Ok" range, enter URL, Tab to Apply, press Enter to commit link via keyboard.
        scene.Document.Selection = new RichDocumentSelection(new RichDocumentPosition(0, 0), new RichDocumentPosition(0, 2));
        await host.TapAsync(UiTarget.FromElement(linkBtn));
        await host.WaitForSettledAsync();
        Assert.True(scene.EditorInstance!.IsLinkEditorOpen);
        UiElementRef? linkUrlInput = await host.FindByAriaLabelAsync("Link URL");
        Assert.NotNull(linkUrlInput);
        await host.EnterTextAsync(UiTarget.FromElement(linkUrlInput), "ravia.dev/keyboard");
        bool tabbedToApply = false;
        for (int t = 0; t < 8; t++)
        {
            await host.SendKeyAsync(KeyCode.Tab, KeyModifiers.None, isRepeat: false);
            foreach (ref readonly ElementNode node in host.Arena.ActiveNodes)
            {
                if (node.StableKey == applyKey &&
                    node.Style.BorderWidth >= 2f &&
                    node.Style.BorderColor == ColorToken.FromTheme(ThemeColorId.FocusRing))
                {
                    tabbedToApply = true;
                    break;
                }
            }

            if (tabbedToApply)
            {
                break;
            }
        }

        Assert.True(tabbedToApply, "Expected Tab to reach Apply link-bar button before Enter commit.");
        await host.SendKeyAsync(KeyCode.Enter, KeyModifiers.None, isRepeat: false);
        await host.WaitForSettledAsync();
        Assert.False(scene.EditorInstance!.IsLinkEditorOpen);
        Assert.Equal("https://ravia.dev/keyboard", scene.Document.GetCommonLinkUrl(new RichDocumentSelection(new RichDocumentPosition(0, 0), new RichDocumentPosition(0, 2))));

        // 5. RTL Mirroring: BlockQuote padding mirrored (Right == 10, Left == 8) + RTL caret left-origin & hit-test symmetry + RTL RadioGroup + RTL Menu + 0 visual issues.
        // Verify LTR BlockQuote first: Left == 10, Right == 8.
        AssertBlockQuotePadding(host.Arena, expectedLeft: 10f, expectedRight: 8f);

        scene.Direction = TextDirection.Rtl;
        scene.MenuOpen = true;
        scene.Refresh();
        await host.WaitForSettledAsync();

        AssertBlockQuotePadding(host.Arena, expectedLeft: 8f, expectedRight: 10f);

        // RTL Menu arrow navigation: Left opens submenu, Right closes submenu.
        await host.SendKeyAsync(KeyCode.Tab, KeyModifiers.None, isRepeat: false);
        await host.SendKeyAsync(KeyCode.Left, KeyModifiers.None, isRepeat: false);
        await host.WaitForSettledAsync();
        Assert.Equal(1, scene.MenuInstance!.ActiveDepth);
        await host.SendKeyAsync(KeyCode.Right, KeyModifiers.None, isRepeat: false);
        await host.WaitForSettledAsync();
        Assert.Equal(0, scene.MenuInstance!.ActiveDepth);

        scene.MenuOpen = false;
        scene.Refresh();
        await host.WaitForSettledAsync();

        // RTL RichTextEditor caret uses visual left-origin Inset.Left >= 0 (consistent with HitTestRichBlock).
        scene.Document.Selection = RichDocumentSelection.Collapsed(1, 0);
        UiElementRef? editorRect = await host.FindByKeyAsync("c7a-richtext");
        Assert.NotNull(editorRect);
        await host.TapAsync(UiTarget.At(editorRect.Bounds.X + 24f, editorRect.Bounds.Y + 60f));
        await host.WaitForSettledAsync();
        bool foundLeftOriginCaret = false;
        foreach (ref readonly ElementNode node in host.Arena.ActiveNodes)
        {
            if (node.Style.Position == PositionMode.Absolute &&
                node.Style.Width.Unit == DimensionUnit.Pixels &&
                MathF.Abs(node.Style.Width.Value - 2f) < 0.01f &&
                node.Style.Background == ColorToken.FromTheme(ThemeColorId.Accent))
            {
                Assert.True(!float.IsNaN(node.Style.Inset.Left) && node.Style.Inset.Left >= 0f, "RTL caret must preserve visual left-origin Inset.Left >= 0.");
                Assert.True(float.IsNaN(node.Style.Inset.Right), "RTL caret must leave Inset.Right unset (NaN) for visual left-origin alignment.");
                foundLeftOriginCaret = true;
                break;
            }
        }

        Assert.True(foundLeftOriginCaret, "Expected focused RTL RichTextEditor to render visual left-origin caret.");

        // RTL RadioGroup keyboard arrow navigation (Left moves to next in horizontal RTL).
        await host.TapAsync(UiTarget.ByKey("rtl-radio-0"));
        await host.SendKeyAsync(KeyCode.Left, KeyModifiers.None, isRepeat: false);
        await host.WaitForSettledAsync();
        Assert.Equal("second", scene.SelectedRadio);

        await AssertLightAndDarkNoVisualIssuesAsync(host);
    }

    private static void AssertBlockQuotePadding(FrameArena arena, float expectedLeft, float expectedRight)
    {
        bool foundQuote = false;
        foreach (ref readonly ElementNode node in arena.ActiveNodes)
        {
            if (node.Style.BorderWidth == 2f &&
                node.Style.BorderColor == ColorToken.FromTheme(ThemeColorId.Accent) &&
                node.Style.Background == ColorToken.FromTheme(ThemeColorId.SurfaceElevated))
            {
                Assert.Equal(expectedLeft, node.Style.Padding.Left);
                Assert.Equal(expectedRight, node.Style.Padding.Right);
                foundQuote = true;
                break;
            }
        }

        Assert.True(foundQuote, "Expected BlockQuote container node in RichTextEditor.");
    }

    [Fact]
    public async Task ConfirmDialog_MultilineMessage_PreservesSymmetricBottomPadding()
    {
        var scene = new OverlaysAndChromeScene();
        using RaviaTestHost<OverlaysAndChromeScene> host = RaviaTestHost.CreateSoftwareOnly(scene, 960f, 620f);
        host.AssertNoWgpuInitialized();

        Task<bool> dialogTask = scene.Overlays.ShowConfirmAsync(new ConfirmDialogOptions(
            Title: "Clear Software Cache?",
            Message: "This clears cached CPU raster surfaces and keeps all form input intact.",
            ConfirmLabel: "Clear Cache",
            CancelLabel: "Cancel",
            IsDestructive: true));
        await host.WaitForSettledAsync();

        ReadOnlySpan<ElementNode> nodes = host.Arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = host.Arena.ActiveLayoutBoxes;
        LayoutBox panelBox = default;
        LayoutBox bodyBox = default;
        LayoutBox msgBox = default;
        LayoutBox cancelBox = default;
        LayoutBox confirmBox = default;
        bool foundPanel = false;
        bool foundBody = false;
        bool foundMsg = false;
        bool foundCancel = false;
        bool foundConfirm = false;

        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Style.BorderWidth == 1f &&
                nodes[i].Style.BorderColor == ColorToken.FromTheme(ThemeColorId.BorderSubtle) &&
                nodes[i].Style.Background == ColorToken.FromTheme(ThemeColorId.Surface) &&
                MathF.Abs(nodes[i].Style.Padding.Bottom - 20f) < 0.01f)
            {
                panelBox = boxes[i];
                foundPanel = true;
            }
            else if (nodes[i].StableKey == 0x4346_4244u) // ConfirmDialog BodyKey
            {
                bodyBox = boxes[i];
                foundBody = true;
            }
            else if (nodes[i].Kind == ElementKind.Text && nodes[i].Style.FontSize == 14f && foundBody && !foundMsg)
            {
                msgBox = boxes[i];
                foundMsg = true;
            }
            else if (nodes[i].StableKey == 0x4346_434Eu) // CancelKey
            {
                cancelBox = boxes[i];
                foundCancel = true;
            }
            else if (nodes[i].StableKey == 0x4346_4F4Bu) // ConfirmKey
            {
                confirmBox = boxes[i];
                foundConfirm = true;
            }
        }

        Assert.True(foundPanel, "Dialog panel box not found.");
        Assert.True(foundBody, "ConfirmDialog body box not found.");
        Assert.True(foundMsg, "ConfirmDialog message box not found.");
        Assert.True(foundCancel, "ConfirmDialog cancel button box not found.");
        Assert.True(foundConfirm, "ConfirmDialog confirm button box not found.");

        float panelBottom = panelBox.Y + panelBox.Height;
        float cancelBottom = cancelBox.Y + cancelBox.Height;
        float confirmBottom = confirmBox.Y + confirmBox.Height;
        float bottomInset = panelBottom - MathF.Max(cancelBottom, confirmBottom);

        Assert.True(
            bottomInset >= 19f,
            $"ConfirmDialog bottom inset collapsed to {bottomInset:F2}px " +
            $"(panel={panelBox.X:F1},{panelBox.Y:F1},{panelBox.Width:F1}x{panelBox.Height:F1}; " +
            $"body={bodyBox.X:F1},{bodyBox.Y:F1},{bodyBox.Width:F1}x{bodyBox.Height:F1}; " +
            $"msg={msgBox.X:F1},{msgBox.Y:F1},{msgBox.Width:F1}x{msgBox.Height:F1}; " +
            $"cancel={cancelBox.X:F1},{cancelBox.Y:F1},{cancelBox.Width:F1}x{cancelBox.Height:F1}; " +
            $"confirm={confirmBox.X:F1},{confirmBox.Y:F1},{confirmBox.Width:F1}x{confirmBox.Height:F1}).");

        scene.Overlays.CancelAllPending();
        await host.WaitForSettledAsync();
        Assert.False(await dialogTask);

        // Also verify narrow viewport (360x620) where the message wraps to 3+ lines.
        using RaviaTestHost<OverlaysAndChromeScene> narrowHost = RaviaTestHost.CreateSoftwareOnly(new OverlaysAndChromeScene(), 360f, 620f);
        Task<bool> narrowTask = narrowHost.Root.Overlays.ShowConfirmAsync(new ConfirmDialogOptions(
            Title: "Clear Software Cache?",
            Message: "This clears cached CPU raster surfaces and keeps all form input intact.",
            ConfirmLabel: "Clear Cache",
            CancelLabel: "Cancel",
            IsDestructive: true));
        await narrowHost.WaitForSettledAsync();

        ReadOnlySpan<ElementNode> narrowNodes = narrowHost.Arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> narrowBoxes = narrowHost.Arena.ActiveLayoutBoxes;
        LayoutBox nPanel = default;
        LayoutBox nCancel = default;
        LayoutBox nConfirm = default;
        bool nFoundPanel = false;
        bool nFoundCancel = false;
        bool nFoundConfirm = false;
        for (int i = 0; i < narrowNodes.Length; i++)
        {
            if (narrowNodes[i].Style.BorderWidth == 1f &&
                narrowNodes[i].Style.BorderColor == ColorToken.FromTheme(ThemeColorId.BorderSubtle) &&
                narrowNodes[i].Style.Background == ColorToken.FromTheme(ThemeColorId.Surface) &&
                MathF.Abs(narrowNodes[i].Style.Padding.Bottom - 20f) < 0.01f)
            {
                nPanel = narrowBoxes[i];
                nFoundPanel = true;
            }
            else if (narrowNodes[i].StableKey == 0x4346_434Eu)
            {
                nCancel = narrowBoxes[i];
                nFoundCancel = true;
            }
            else if (narrowNodes[i].StableKey == 0x4346_4F4Bu)
            {
                nConfirm = narrowBoxes[i];
                nFoundConfirm = true;
            }
        }

        Assert.True(nFoundPanel && nFoundCancel && nFoundConfirm);
        float narrowBottomInset = (nPanel.Y + nPanel.Height) - MathF.Max(nCancel.Y + nCancel.Height, nConfirm.Y + nConfirm.Height);
        Assert.True(narrowBottomInset >= 19f, $"Narrow ConfirmDialog bottom inset collapsed to {narrowBottomInset:F2}px.");

        narrowHost.Root.Overlays.CancelAllPending();
        await narrowHost.WaitForSettledAsync();
        Assert.False(await narrowTask);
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
