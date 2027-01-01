using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class M4b3ContextMenuAndAutofillTests
{
    private sealed class SimpleLayoutRenderer(RaviaGpuContext ctx) : IFrameRenderer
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

    private sealed class ContextMenuBubblingHarness : RaviaComponent
    {
        public const uint RowAKey = 0x434D_0001u;
        public const uint ButtonAKey = 0x434D_0002u;
        public const uint RowBKey = 0x434D_0003u;
        public const uint SuppressedRowKey = 0x434D_0004u;
        public const uint TrapBoxKey = 0x434D_0005u;
        public const uint TrapRowKey = 0x434D_0006u;
        public const uint DismissOverlayKey = 0x434D_0007u;

        public int LeftClicks { get; private set; }
        public List<(int Slot, float X, float Y)> ContextMenuEvents { get; } = new();
        public int DismissOverlayCloses { get; private set; }
        public bool ShowSuppressedOverlay { get; set; }
        public bool ShowNonDismissibleTrap { get; set; }
        public bool ShowDismissibleMenuOverlay { get; set; }
        public bool OpenMenuOnRowB { get; set; }

        public override bool AcceptsContextMenu(int slotId) => slotId is 1 or 3 or 4 or 6;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                GapRow = 8f,
                Padding = new Edges(16f, 16f, 16f, 16f),
            };
            _ = b.OpenBox(in root);

            // Row A (y: 16..76) with child Button A (x: 16..136, y: 16..76)
            Style rowStyle = Style.Default with
            {
                Width = Dimension.Px(300f),
                Height = Dimension.Px(60f),
                Direction = FlexDirection.Row,
            };
            _ = b.OpenBox(in rowStyle, selfId.Value, RowAKey, InteractionFlags.None, 1);
            Style btnStyle = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(60f),
            };
            _ = b.Box(in btnStyle, selfId.Value, ButtonAKey, InteractionFlags.Clickable | InteractionFlags.Focusable, 2);
            b.CloseBox();

            // Row B (y: 84..144)
            _ = b.Box(in rowStyle, selfId.Value, RowBKey, InteractionFlags.None, 3);

            // Optional interaction-suppressed overlay covering Row A (simulating exiting AnimatedPresence / NavHost).
            if (ShowSuppressedOverlay)
            {
                using InteractionSuppressionScope suppress = b.PushSuppressInteraction();
                Style cover = Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(0f, 0f, 0f, 0f),
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Percent(100f),
                };
                _ = b.Box(in cover, selfId.Value, SuppressedRowKey, InteractionFlags.None, 4);
            }

            // Optional small non-dismissible OverlayFocusTrap at (200..360, 200..320)
            if (ShowNonDismissibleTrap)
            {
                Style trap = Style.Default with
                {
                    Width = Dimension.Px(160f),
                    Height = Dimension.Px(120f),
                    Inset = new Edges(200f, float.NaN, float.NaN, 200f),
                };
                _ = b.OpenOverlay(
                    in trap,
                    OverlayPlacement.ViewportPoint,
                    offsetPx: 0,
                    dismissOnOutsideClick: false,
                    trapFocus: true,
                    componentId: selfId.Value,
                    stableKey: TrapBoxKey,
                    eventSlotId: 5);

                Style insideTrap = Style.Default with { Width = Dimension.Px(140f), Height = Dimension.Px(80f) };
                _ = b.Box(in insideTrap, selfId.Value, TrapRowKey, InteractionFlags.None, 6);
                b.CloseOverlay();
            }

            // Optional dismissible menu overlay at (400..520, 40..120)
            if (ShowDismissibleMenuOverlay)
            {
                Style menu = Style.Default with
                {
                    Width = Dimension.Px(120f),
                    Height = Dimension.Px(80f),
                    Inset = new Edges(40f, float.NaN, float.NaN, 400f),
                };
                _ = b.OpenOverlay(
                    in menu,
                    OverlayPlacement.ViewportPoint,
                    offsetPx: 0,
                    dismissOnOutsideClick: true,
                    trapFocus: true,
                    componentId: selfId.Value,
                    stableKey: DismissOverlayKey,
                    eventSlotId: 7);
                b.CloseOverlay();
            }

            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 2 && e.Kind == UiEventKind.Click)
            {
                LeftClicks++;
            }
            else if (e.Kind == UiEventKind.ContextMenu)
            {
                ContextMenuEvents.Add((slotId, e.PointerX, e.PointerY));
                if (slotId == 3 && OpenMenuOnRowB)
                {
                    ShowDismissibleMenuOverlay = true;
                    StateHasChanged();
                }
            }
            else if (slotId == 7 && e.Kind == UiEventKind.Close)
            {
                DismissOverlayCloses++;
                ShowDismissibleMenuOverlay = false;
                StateHasChanged();
            }
        }
    }

    private sealed class OverlayContextMenuHarness(OverlayController overlays) : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_hostChild = static (owner, ref b, ownerId, _) =>
            ((OverlayContextMenuHarness)owner).RenderBody(ref b, ownerId);

        public bool ShowDeclarativeMenu { get; set; }
        public float DeclX { get; set; }
        public float DeclY { get; set; }
        public int DeclDismissCount { get; private set; }
        public int DeclExitCount { get; private set; }
        public string? DeclSelectedId { get; private set; }
        public uint BodyChildCountMeasured { get; private set; }

        private static readonly RaviaMenuItem[] s_declItems =
        [
            new("copy", "Copy", RaviaIcon.Copy),
            new("delete", "Delete", RaviaIcon.Trash, IsDestructive: true),
        ];

        private static readonly RaviaCallbackDelegate<string> s_onDeclSelect = static (o, id) =>
        {
            var self = (OverlayContextMenuHarness)o;
            self.DeclSelectedId = id;
        };

        private static readonly RaviaCallbackDelegate s_onDeclDismiss = static o =>
        {
            var self = (OverlayContextMenuHarness)o;
            self.DeclDismissCount++;
            self.ShowDeclarativeMenu = false;
            self.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate s_onDeclExit = static o =>
        {
            var self = (OverlayContextMenuHarness)o;
            self.DeclExitCount++;
        };

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out OverlayHost? host, out ComponentId hid))
            {
                host = new OverlayHost();
                hid = b.MountChild(selfId, 1u, 0u, host);
            }

            host.Controller = overlays;
            host.ChildContent = new RenderFragment(this, selfId, s_hostChild);
            b.RenderChild(host, hid, paramsChanged: false, forceRender: true);
        }

        private void RenderBody(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style row = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Row,
                GapColumn = 20f,
            };
            uint rowNode = b.OpenBox(in row);

            Style itemA = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(40f) };
            _ = b.Box(in itemA);

            // Pointer-anchored <Menu> with no Trigger/ChildContent must inject ZERO flex children!
            if (!b.TryGetChild(selfId, 2u, 0u, out Menu? menu, out ComponentId mid))
            {
                menu = new Menu();
                mid = b.MountChild(selfId, 2u, 0u, menu);
            }

            menu.IsOpen = ShowDeclarativeMenu;
            menu.AnchorX = DeclX;
            menu.AnchorY = DeclY;
            menu.Items = s_declItems;
            menu.OnSelect = new RaviaCallback<string>(this, s_onDeclSelect);
            menu.OnDismiss = new RaviaCallback(this, s_onDeclDismiss);
            menu.OnExitComplete = new RaviaCallback(this, s_onDeclExit);
            b.RenderChild(menu, mid, paramsChanged: true);

            Style itemB = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(40f) };
            _ = b.Box(in itemB);

            b.CloseBox();
            BodyChildCountMeasured = rowNode;
        }
    }

    private sealed class EmptyModal : RaviaModalComponent<int>
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            Style s = Style.Default with { Width = Dimension.Px(160f), Height = Dimension.Px(80f) };
            _ = b.Box(in s);
        }
    }

    private sealed class AutofillInputsComponent : RaviaComponent
    {
        public const uint OtpKey = 10u;
        public const uint EmailKey = 20u;
        public const uint SyncKey = 30u;

        public string OtpValue { get; set; } = string.Empty;
        public string EmailValue { get; set; } = string.Empty;
        public string SyncValue { get; set; } = "1234";
        public AutofillContentType DynamicAutofill { get; set; } = AutofillContentType.OneTimeCode;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                GapRow = 8f,
                Padding = new Edges(12f, 12f, 12f, 12f),
            };
            _ = b.OpenBox(in root);

            Style box = Style.Default with
            {
                Width = Dimension.Px(260f),
                Height = Dimension.Px(40f),
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };

            _ = b.TextInput(
                in box,
                value: OtpValue,
                hasControlledValue: true,
                placeholderUtf8: "OTP code"u8,
                isPassword: false,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: OtpKey,
                eventSlotId: 1,
                autofill: DynamicAutofill);
            _ = b.TextInputWithPlaceholder(
                in box,
                value: EmailValue,
                hasControlledValue: true,
                placeholder: "you@example.com",
                isPassword: false,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: EmailKey,
                eventSlotId: 2,
                autofill: AutofillContentType.Email);
            _ = b.TextInputUtf8Sync(
                in box,
                syncUtf8: "1234"u8,
                applySyncUtf8: true,
                placeholderUtf8: "Passcode"u8,
                isPassword: true,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: SyncKey,
                eventSlotId: 3,
                autofill: AutofillContentType.NewPassword);

            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Input)
            {
                OtpValue = GetInputText(e.StableKey);
                StateHasChanged();
            }
        }
    }

    private static void RightClick(FrameLoopController controller, float x, float y)
    {
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Secondary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Secondary));
    }

    private static void LeftClick(FrameLoopController controller, float x, float y)
    {
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary));
    }

    [Fact]
    public void SecondaryPointer_Bubbles_RespectsSuppression_And_ConfinesToFocusTrap()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new ContextMenuBubblingHarness();
        var scene = new ComponentScene<ContextMenuBubblingHarness>(root);
        var controller = new FrameLoopController(scene, arena, new SimpleLayoutRenderer(ctx), ViewportMetrics.FromLogical(600f, 400f, 1f));

        _ = controller.StepIfDirty();

        // 1. Right-clicking Button A (x=60, y=40) inside Row A skips Button A (0 left clicks) and bubbles ContextMenu to Row A (slot 1).
        RightClick(controller, 60f, 40f);
        Assert.Equal(0, root.LeftClicks);
        Assert.Single(root.ContextMenuEvents);
        Assert.Equal((1, 60f, 40f), root.ContextMenuEvents[0]);

        // 2. InteractionSuppressionScope clears EventSlotId so an exiting overlay covering Row A never intercepts right-click.
        root.ContextMenuEvents.Clear();
        root.ShowSuppressedOverlay = true;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();

        RightClick(controller, 60f, 40f);
        Assert.Single(root.ContextMenuEvents);
        Assert.Equal(1, root.ContextMenuEvents[0].Slot); // Row A, NOT slot 4 (suppressed overlay)
        root.ShowSuppressedOverlay = false;

        // 3. Outside right-click on an open dismissible menu dismisses the old menu AND opens the new target's menu in ONE click.
        root.ContextMenuEvents.Clear();
        root.ShowDismissibleMenuOverlay = true;
        root.OpenMenuOnRowB = true;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();

        // Right-click Row B (x=60, y=100) while dismissible menu is open at (400..520, 40..120).
        RightClick(controller, 60f, 100f);
        Assert.Equal(1, root.DismissOverlayCloses);
        Assert.Single(root.ContextMenuEvents);
        Assert.Equal(3, root.ContextMenuEvents[0].Slot);
        Assert.True(root.ShowDismissibleMenuOverlay);

        // 4. Small non-dismissible OverlayFocusTrap blocks background right-clicks even beneath a just-dismissed menu!
        root.ContextMenuEvents.Clear();
        root.OpenMenuOnRowB = false;
        root.ShowNonDismissibleTrap = true;
        root.ShowDismissibleMenuOverlay = true;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();

        // Right-click Row A (x=60, y=40) outside both the dismissible menu and the non-dismissible focus trap:
        // The dismissible menu closes, AND the remaining non-dismissible trap blocks the background Row A right-click!
        RightClick(controller, 60f, 40f);
        Assert.Equal(2, root.DismissOverlayCloses);
        Assert.Empty(root.ContextMenuEvents);

        // Right-clicking INSIDE the non-dismissible focus trap (x=250, y=240) dispatches to TrapRow (slot 6)!
        _ = controller.StepIfDirty();
        RightClick(controller, 250f, 240f);
        Assert.Single(root.ContextMenuEvents);
        Assert.Equal(6, root.ContextMenuEvents[0].Slot);
    }

    [Fact]
    public async Task OverlayService_ShowContextMenuAsync_ReturnsSelectedId_And_ViewportPointFlips2Axes()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        using var overlays = new OverlayController();
        var root = new OverlayContextMenuHarness(overlays);
        var scene = new ComponentScene<OverlayContextMenuHarness>(root);
        var controller = new FrameLoopController(scene, arena, new SimpleLayoutRenderer(ctx), ViewportMetrics.FromLogical(480f, 320f, 1f));

        // 1. Verify pointer-anchored <Menu> injects ZERO phantom flex children into its parent Row.
        _ = controller.StepIfDirty();
        ReadOnlySpan<ElementNode> initialNodes = arena.ActiveNodes;
        ref readonly ElementNode rowNode = ref initialNodes[(int)root.BodyChildCountMeasured];
        uint childCount = 0;
        for (uint c = rowNode.FirstChildIndex; c != ElementNode.NoneIndex; c = initialNodes[(int)c].NextSiblingIndex)
        {
            childCount++;
        }

        Assert.Equal(2u, childCount);

        // 2. Open context menu near bottom-right corner (470, 310) -> ViewportPoint must flip BOTH axes and clamp inside 480x320.
        RaviaMenuItem[] items =
        [
            new("inspect", "Inspect", RaviaIcon.Info),
            new("rename", "Rename", RaviaIcon.Edit),
            new("delete", "Delete", RaviaIcon.Trash, IsDestructive: true),
        ];
        Task<string?> t1 = overlays.ShowContextMenuAsync(items, 470f, 310f);
        Assert.True(overlays.HasOpenContextMenu);
        _ = controller.StepIfDirty();
        _ = controller.StepIfDirty();

        // Find the OverlayPortal node in the arena and verify 2-axis flip & clamping.
        uint portalIdx = ElementNode.NoneIndex;
        ReadOnlySpan<ElementNode> activeNodes = arena.ActiveNodes;
        for (uint i = 0; i < (uint)activeNodes.Length; i++)
        {
            if ((activeNodes[(int)i].Style.Flags & StyleFlags.OverlayPortal) != 0)
            {
                portalIdx = i;
                break;
            }
        }

        Assert.NotEqual(ElementNode.NoneIndex, portalIdx);
        LayoutBox portalBox = arena.ActiveLayoutBoxes[(int)portalIdx];
        Assert.True(portalBox.Width > 0f);
        Assert.True(portalBox.Height > 0f);
        Assert.True(portalBox.X >= 0f);
        Assert.True(portalBox.Y >= 0f);
        Assert.True(portalBox.X + portalBox.Width <= 480.5f);
        Assert.True(portalBox.Y + portalBox.Height <= 320.5f);
        // Must have flipped left & up from (470, 310).
        Assert.True(portalBox.X < 470f - 40f);
        Assert.True(portalBox.Y < 310f - 40f);

        // 3. Click first menu item -> Task<string?> MUST resolve to non-null "inspect" (verifying OnDismiss separation!).
        float itemClickX = portalBox.X + (portalBox.Width * 0.5f);
        float itemClickY = portalBox.Y + 22f;
        LeftClick(controller, itemClickX, itemClickY);
        string? picked = await t1;
        Assert.Equal("inspect", picked);
        Assert.False(overlays.HasOpenContextMenu);

        // Pump exit animations until Menu.OnExitComplete releases _activeContextMenu.
        for (int f = 0; f < 30 && (controller.HasActiveAnimations || overlays.HasAnyContextMenuEntry); f++)
        {
            controller.TickAnimations(1f / 30f);
            _ = controller.StepIfDirty();
        }

        Assert.False(overlays.HasAnyContextMenuEntry);

        // 4. Outside click dismisses context menu with null.
        Task<string?> t2 = overlays.ShowContextMenuAsync(items, 120f, 80f);
        _ = controller.StepIfDirty();
        LeftClick(controller, 5f, 5f);
        Assert.Null(await t2);

        // 4b. Escape key dismisses an open context menu with null.
        Task<string?> tEsc = overlays.ShowContextMenuAsync(items, 120f, 80f);
        _ = controller.StepIfDirty();
        _ = controller.HandleKeyDown(KeyCode.Escape);
        Assert.Null(await tEsc);

        // 4c. Dismissing a context menu BEFORE OverlayHost renders its first frame must NOT leak _activeContextMenu.
        Task<string?> tEarly = overlays.ShowContextMenuAsync(items, 100f, 90f);
        Assert.True(overlays.DismissContextMenu());
        Assert.Null(await tEarly);
        _ = controller.StepIfDirty();
        Assert.False(overlays.HasOpenContextMenu);
        Assert.False(overlays.HasAnyContextMenuEntry);

        // 5. Rapid A -> B context menu switching resolves A with null and mounts distinct entry.Id-keyed <Menu> for B.
        Task<string?> tA = overlays.ShowContextMenuAsync(items, 100f, 80f);
        _ = controller.StepIfDirty();
        Task<string?> tB = overlays.ShowContextMenuAsync(items, 220f, 120f);
        Assert.Null(await tA);
        Assert.False(tB.IsCompleted);
        Assert.True(overlays.HasOpenContextMenu);
        _ = controller.StepIfDirty();

        // 6. Opening a modal immediately clears _activeContextMenu (resolving null) so menu never fades over modal.
        Task<OverlayResult<int>> modalTask = overlays.ShowDialogAsync<int>(new DialogOptions("Confirm"), static () => new EmptyModal());
        Assert.Null(await tB);
        Assert.False(overlays.HasOpenContextMenu);
        Assert.False(overlays.HasAnyContextMenuEntry);
        Assert.True(overlays.HasOpenModal);

        // Context menu opened INSIDE an open modal paints after the modal and resolves cleanly.
        Task<string?> insideModalMenu = overlays.ShowContextMenuAsync(items, 180f, 140f);
        Assert.True(overlays.HasOpenContextMenu);
        _ = controller.StepIfDirty();
        Assert.True(overlays.DismissContextMenu());
        Assert.Null(await insideModalMenu);

        // Clean up open modal.
        overlays.DismissTopModal();
        Assert.False((await modalTask).IsConfirmed);

        // 7. Declarative <Menu AnchorX AnchorY> also flips/clamps and fires OnDismiss + OnExitComplete cleanly.
        root.ShowDeclarativeMenu = true;
        root.DeclX = 460f;
        root.DeclY = 300f;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        LeftClick(controller, 4f, 4f);
        Assert.Equal(1, root.DeclDismissCount);
        for (int f = 0; f < 30 && (controller.HasActiveAnimations || root.DeclExitCount == 0); f++)
        {
            controller.TickAnimations(1f / 30f);
            _ = controller.StepIfDirty();
        }

        Assert.Equal(1, root.DeclExitCount);
    }

    [Fact]
    public void TextInput_AutofillContentType_AllOverloads_And_MobileMapping()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new AutofillInputsComponent();
        var scene = new ComponentScene<AutofillInputsComponent>(root);
        var controller = new FrameLoopController(scene, arena, new SimpleLayoutRenderer(ctx), ViewportMetrics.FromLogical(400f, 500f, 2f));
        using var overlayHost = new InMemoryTextInputOverlayHost();
        using var coordinator = new NativeTextInputOverlayCoordinator(controller, overlayHost);

        _ = controller.StepIfDirty();

        // 1. Focus first <TextInput> (TextInput overload) -> AutofillContentType.OneTimeCode propagates to spec.
        LeftClick(controller, 60f, 30f);
        _ = controller.StepIfDirty();
        Assert.True(overlayHost.IsVisible);
        Assert.Equal(AutofillContentType.OneTimeCode, overlayHost.CurrentSpec.AutofillContentType);

        // HandleNativeTextChanged preserves AutofillContentType on coordinator's cached spec.
        Assert.True(coordinator.HandleNativeTextChanged("654321", 6, 0));
        Assert.Equal("654321", root.OtpValue);
        _ = controller.StepIfDirty();
        Assert.Equal(AutofillContentType.OneTimeCode, overlayHost.CurrentSpec.AutofillContentType);

        // Changing AutofillContentType on the same focused input breaks MatchesTargetAndLayout and updates native host.
        int callsBefore = overlayHost.ShowOrUpdateCount;
        root.DynamicAutofill = AutofillContentType.Username;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        Assert.Equal(AutofillContentType.Username, overlayHost.CurrentSpec.AutofillContentType);
        Assert.True(overlayHost.ShowOrUpdateCount > callsBefore);

        // 2. Focus second <TextInput> (TextInputWithPlaceholder overload) -> AutofillContentType.Email.
        LeftClick(controller, 60f, 78f);
        _ = controller.StepIfDirty();
        Assert.Equal(AutofillContentType.Email, overlayHost.CurrentSpec.AutofillContentType);

        // 3. Focus third <TextInput> (TextInputUtf8Sync overload) -> AutofillContentType.NewPassword + IsPassword.
        LeftClick(controller, 60f, 126f);
        _ = controller.StepIfDirty();
        Assert.Equal(AutofillContentType.NewPassword, overlayHost.CurrentSpec.AutofillContentType);
        Assert.True(overlayHost.CurrentSpec.IsPassword);

        // 4. NativeTextInputOverlaySpec equality & hash reflect AutofillContentType.
        NativeTextInputOverlaySpec specA = overlayHost.CurrentSpec;
        NativeTextInputOverlaySpec specB = new(
            specA.IsActive, specA.ComponentId, specA.StableKey, specA.X, specA.Y, specA.Width, specA.Height,
            specA.FontSize, specA.FontWeight, specA.IsPassword, specA.IsReadOnly,
            specA.SelectionStartUtf16, specA.SelectionLengthUtf16, specA.TextRevision,
            specA.TextColor, specA.PlaceholderColor, specA.IsMultiline, AutofillContentType.Email);
        Assert.False(specA.Equals(specB));
        Assert.False(specA.MatchesTargetAndLayout(in specB));
        Assert.NotEqual(specA.GetHashCode(), specB.GetHashCode());

        // 5. Verify all 11 AutofillContentType values in MobileAutofillMapping (iOS + Android).
        Assert.Equal(new IosAutofillConfig(IosTextContentTypeKind.None, IosAutofillKeyboardKind.Default, false, false),
            MobileAutofillMapping.MapToIos(AutofillContentType.None, isPassword: false));
        Assert.Equal(new IosAutofillConfig(IosTextContentTypeKind.None, IosAutofillKeyboardKind.Default, true, true),
            MobileAutofillMapping.MapToIos(AutofillContentType.None, isPassword: true));
        Assert.Equal(new IosAutofillConfig(IosTextContentTypeKind.OneTimeCode, IosAutofillKeyboardKind.Default, true, true),
            MobileAutofillMapping.MapToIos(AutofillContentType.OneTimeCode));
        Assert.Equal(new IosAutofillConfig(IosTextContentTypeKind.EmailAddress, IosAutofillKeyboardKind.EmailAddress, true, true),
            MobileAutofillMapping.MapToIos(AutofillContentType.Email));
        Assert.Equal(new IosAutofillConfig(IosTextContentTypeKind.Password, IosAutofillKeyboardKind.Default, true, true),
            MobileAutofillMapping.MapToIos(AutofillContentType.Password, isPassword: true));
        Assert.Equal(new IosAutofillConfig(IosTextContentTypeKind.NewPassword, IosAutofillKeyboardKind.Default, true, true),
            MobileAutofillMapping.MapToIos(AutofillContentType.NewPassword, isPassword: true));
        Assert.Equal(new IosAutofillConfig(IosTextContentTypeKind.Username, IosAutofillKeyboardKind.Default, true, true),
            MobileAutofillMapping.MapToIos(AutofillContentType.Username));
        Assert.Equal(new IosAutofillConfig(IosTextContentTypeKind.TelephoneNumber, IosAutofillKeyboardKind.PhonePad, true, true),
            MobileAutofillMapping.MapToIos(AutofillContentType.Phone));
        Assert.Equal(new IosAutofillConfig(IosTextContentTypeKind.Name, IosAutofillKeyboardKind.Default, false, false),
            MobileAutofillMapping.MapToIos(AutofillContentType.Name));
        Assert.Equal(new IosAutofillConfig(IosTextContentTypeKind.PostalCode, IosAutofillKeyboardKind.Default, true, true),
            MobileAutofillMapping.MapToIos(AutofillContentType.PostalCode));
        Assert.Equal(new IosAutofillConfig(IosTextContentTypeKind.FullStreetAddress, IosAutofillKeyboardKind.Default, false, false),
            MobileAutofillMapping.MapToIos(AutofillContentType.StreetAddress));
        Assert.Equal(new IosAutofillConfig(IosTextContentTypeKind.Url, IosAutofillKeyboardKind.Url, true, true),
            MobileAutofillMapping.MapToIos(AutofillContentType.Url));

        Assert.Equal(new AndroidAutofillConfig(null, AndroidAutofillInputVariation.Normal),
            MobileAutofillMapping.MapToAndroid(AutofillContentType.None, isPassword: false));
        Assert.Equal(new AndroidAutofillConfig(null, AndroidAutofillInputVariation.Password),
            MobileAutofillMapping.MapToAndroid(AutofillContentType.None, isPassword: true));
        Assert.Equal(new AndroidAutofillConfig("smsOTPCode", AndroidAutofillInputVariation.OneTimeCode),
            MobileAutofillMapping.MapToAndroid(AutofillContentType.OneTimeCode, isPassword: false));
        Assert.Equal(new AndroidAutofillConfig("emailAddress", AndroidAutofillInputVariation.EmailAddress),
            MobileAutofillMapping.MapToAndroid(AutofillContentType.Email, isPassword: false));
        Assert.Equal(new AndroidAutofillConfig("password", AndroidAutofillInputVariation.Password),
            MobileAutofillMapping.MapToAndroid(AutofillContentType.Password, isPassword: true));
        Assert.Equal(new AndroidAutofillConfig("password", AndroidAutofillInputVariation.VisiblePassword),
            MobileAutofillMapping.MapToAndroid(AutofillContentType.Password, isPassword: false));
        Assert.Equal(new AndroidAutofillConfig("newPassword", AndroidAutofillInputVariation.VisiblePassword),
            MobileAutofillMapping.MapToAndroid(AutofillContentType.NewPassword, isPassword: false));
        Assert.Equal(new AndroidAutofillConfig("username", AndroidAutofillInputVariation.Normal),
            MobileAutofillMapping.MapToAndroid(AutofillContentType.Username, isPassword: false));
        Assert.Equal(new AndroidAutofillConfig("phoneNumber", AndroidAutofillInputVariation.Phone),
            MobileAutofillMapping.MapToAndroid(AutofillContentType.Phone, isPassword: false));
        Assert.Equal(new AndroidAutofillConfig("personName", AndroidAutofillInputVariation.PersonName),
            MobileAutofillMapping.MapToAndroid(AutofillContentType.Name, isPassword: false));
        Assert.Equal(new AndroidAutofillConfig("postalCode", AndroidAutofillInputVariation.PostalAddress),
            MobileAutofillMapping.MapToAndroid(AutofillContentType.PostalCode, isPassword: false));
        Assert.Equal(new AndroidAutofillConfig("postalAddress", AndroidAutofillInputVariation.PostalAddress),
            MobileAutofillMapping.MapToAndroid(AutofillContentType.StreetAddress, isPassword: false));
        Assert.Equal(new AndroidAutofillConfig(null, AndroidAutofillInputVariation.Uri),
            MobileAutofillMapping.MapToAndroid(AutofillContentType.Url, isPassword: false));
    }
}
