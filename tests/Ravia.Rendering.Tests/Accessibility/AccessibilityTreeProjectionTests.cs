using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Rendering.Tests.Accessibility;

public sealed class AccessibilityTreeProjectionTests
{
    private sealed class AccessibleSceneComponent : RaviaComponent
    {
        public int PrimaryClicks { get; private set; }
        public int ModalClicks { get; private set; }
        public string InputValue { get; private set; } = "hello";
        public bool ShowModal { get; set; }
        public bool ShowScrollItems { get; set; } = true;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            uint rootIdx = b.OpenCol(Style.Default with
            {
                Width = Dimension.Px(600f),
                Height = Dimension.Px(400f),
                Padding = Edges.All(12f),
                GapRow = 8f,
            }, selfId.Value, 1);
            b.SetAccessibilityLabel(rootIdx, selfId.Value, 1, "Main Panel");

            // Decorative nested Row without AriaLabel (should be pruned so semantic children promote upward).
            b.OpenRow(Style.Default with { GapColumn = 8f }, selfId.Value, 2);

            // Button deriving label from child <Text> (suppressing duplicate AXStaticText).
            b.OpenButton(
                FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(120f), Height = Dimension.Px(36f) },
                selfId.Value,
                10,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                eventSlotId: 1);
            b.Text(Style.Default with { FontSize = 14f }, "Save File"u8, selfId.Value, 11);
            b.CloseButton();

            // Icon button with explicit AriaLabel overriding child text.
            uint iconBtn = b.OpenButton(
                FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(36f), Height = Dimension.Px(36f) },
                selfId.Value,
                12,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                eventSlotId: 1);
            b.SetAccessibilityLabel(iconBtn, selfId.Value, 12, "Close Window");
            b.Text(Style.Default with { FontSize = 14f }, "X"u8, selfId.Value, 13);
            b.CloseButton();

            // Image with Alt text.
            b.Image(
                Style.Default with { Width = Dimension.Px(32f), Height = Dimension.Px(32f) },
                ImageSource.None,
                componentId: selfId.Value,
                stableKey: 14,
                altText: "Brand Emblem");

            b.CloseRow();

            // Writable TextInput with Placeholder + AriaLabel.
            uint inputIdx = b.TextInput(
                Style.Default with { Width = Dimension.Px(260f), Height = Dimension.Px(32f) },
                value: InputValue,
                hasControlledValue: true,
                placeholderUtf8: "Type here..."u8,
                isPassword: false,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: 20,
                eventSlotId: 2);
            b.SetAccessibilityLabel(inputIdx, selfId.Value, 20, "Search Box");

            // Password TextInput (must redact plaintext!).
            b.TextInput(
                Style.Default with { Width = Dimension.Px(260f), Height = Dimension.Px(32f) },
                value: "TopSecret",
                hasControlledValue: true,
                placeholderUtf8: "Password"u8,
                isPassword: true,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: 21,
                eventSlotId: 3);

            // Read-only TextInput (must ignore SetValue).
            b.TextInput(
                Style.Default with { Width = Dimension.Px(260f), Height = Dimension.Px(32f) },
                value: "Fixed",
                hasControlledValue: true,
                placeholderUtf8: default,
                isPassword: false,
                isReadOnly: true,
                componentId: selfId.Value,
                stableKey: 22,
                eventSlotId: 4);

            // ScrollView with visible and offscreen clipped items.
            if (ShowScrollItems)
            {
                b.OpenScrollView(
                    Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(60f) },
                    ScrollDirection.Vertical,
                    showScrollbar: false,
                    componentId: selfId.Value,
                    stableKey: 30);
                b.Text(Style.Default with { Height = Dimension.Px(24f), FlexShrink = 0f }, "Visible Row"u8, selfId.Value, 31);
                b.Box(Style.Default with { Height = Dimension.Px(120f), FlexShrink = 0f });
                b.Text(Style.Default with { Height = Dimension.Px(24f), FlexShrink = 0f }, "Clipped Row"u8, selfId.Value, 32);
                b.CloseScrollView();
            }

            if (ShowModal)
            {
                uint modalIdx = b.OpenOverlay(
                    Style.Default with { Width = Dimension.Px(240f), Height = Dimension.Px(100f) },
                    OverlayPlacement.ViewportCenter,
                    offsetPx: 0,
                    dismissOnOutsideClick: true,
                    trapFocus: true,
                    occludesPointer: true,
                    componentId: selfId.Value,
                    stableKey: 40);
                b.SetAccessibilityLabel(modalIdx, selfId.Value, 40, "Confirm Dialog");
                b.OpenButton(
                    FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(100f), Height = Dimension.Px(32f) },
                    selfId.Value,
                    41,
                    InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                    eventSlotId: 5);
                b.Text(Style.Default with { FontSize = 14f }, "Confirm"u8, selfId.Value, 42);
                b.CloseButton();
                b.CloseOverlay();
            }

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                PrimaryClicks++;
                StateHasChanged();
            }
            else if (slotId == 2 && e.Kind == UiEventKind.Input)
            {
                InputValue = GetInputText(in e);
                StateHasChanged();
            }
            else if (slotId == 5 && e.Kind == UiEventKind.Click)
            {
                ModalClicks++;
                StateHasChanged();
            }
        }
    }

    private sealed class MemoLabelChild : RaviaComponent
    {
        public string LabelText { get; set; } = "Memoized Badge";

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            uint idx = b.Image(
                Style.Default with { Width = Dimension.Px(24f), Height = Dimension.Px(24f) },
                ImageSource.None,
                componentId: selfId.Value,
                stableKey: 100,
                altText: LabelText);
            _ = idx;
        }
    }

    private sealed class MemoParentComponent : RaviaComponent
    {
        public bool IncludeChild { get; set; } = true;
        public int HeaderTicks { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(200f) }, selfId.Value, 1);
            b.Text(Style.Default, $"Tick {HeaderTicks}", selfId.Value, 2);
            if (IncludeChild)
            {
                if (!b.TryGetChild(selfId, 1u, 0u, out MemoLabelChild? child, out ComponentId childId))
                {
                    child = new MemoLabelChild();
                    childId = b.MountChild(selfId, 1u, 0u, child);
                }

                b.RenderChild(child, childId, paramsChanged: false);
            }

            b.CloseCol();
        }
    }

    private sealed class LayoutOnlyTestRenderer : IFrameRenderer
    {
        private readonly RaviaGpuContext _gpu;
        public LayoutOnlyTestRenderer(RaviaGpuContext gpu) => _gpu = gpu;
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            _gpu.ComputeLayout(arena);
            return default;
        }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            _gpu.ComputeLayout(arena);
            return true;
        }

        public RaviaRenderStats RedrawCached() => default;
    }

    [Fact]
    public void AccessibilityTree_ProjectsRolesLabelsClipOverlayFocusAndRedaction()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var root = new AccessibleSceneComponent();
        var scene = new ComponentScene<AccessibleSceneComponent>(root);
        var controller = new FrameLoopController(
            scene,
            arena,
            new LayoutOnlyTestRenderer(gpu),
            ViewportMetrics.FromLogical(600f, 400f, 1f));

        _ = controller.StepIfDirty();

        AccessibilityTree tree = controller.BuildAccessibilityTree();
        Assert.True(tree.Count > 1);
        Assert.Equal(AccessibilityRole.Window, tree.Nodes[0].Role);

        // All StableIds must be unique and non-zero.
        var ids = new HashSet<ulong>();
        for (int i = 0; i < tree.Count; i++)
        {
            Assert.NotEqual(0UL, tree.Nodes[i].StableId);
            Assert.True(ids.Add(tree.Nodes[i].StableId));
        }

        // Find semantic controls by role/label.
        AccessibilityNode saveBtn = FindByLabel(tree, "Save File");
        Assert.Equal(AccessibilityRole.Button, saveBtn.Role);
        Assert.True((saveBtn.Actions & AccessibilityActions.Press) != 0);
        Assert.Empty(saveBtn.ChildIndices); // Suppresses redundant AXStaticText inside Button.

        AccessibilityNode iconBtn = FindByLabel(tree, "Close Window");
        Assert.Equal(AccessibilityRole.Button, iconBtn.Role);
        Assert.Empty(iconBtn.ChildIndices);

        AccessibilityNode imgNode = FindByLabel(tree, "Brand Emblem");
        Assert.Equal(AccessibilityRole.Image, imgNode.Role);

        AccessibilityNode searchInput = FindByLabel(tree, "Search Box");
        Assert.Equal(AccessibilityRole.TextInput, searchInput.Role);
        Assert.Equal("hello", searchInput.Value);
        Assert.Equal("Type here...", searchInput.Placeholder);
        Assert.True((searchInput.Actions & AccessibilityActions.SetValue) != 0);

        // Password field must NEVER expose plaintext "TopSecret".
        AccessibilityNode passInput = FindByRole(tree, AccessibilityRole.SecureTextInput);
        Assert.True(passInput.IsPassword);
        Assert.DoesNotContain("TopSecret", passInput.Value ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(new string('\u2022', "TopSecret".Length), passInput.Value);
        Assert.Equal("Password", passInput.Placeholder);

        // Read-only TextInput has SetValue action cleared.
        AccessibilityNode readOnlyInput = FindByValue(tree, "Fixed");
        Assert.True(readOnlyInput.IsReadOnly);
        Assert.Equal(AccessibilityActions.Focus, readOnlyInput.Actions);

        // ScrollView clip propagation: "Visible Row" is exposed, offscreen "Clipped Row" is pruned.
        _ = FindByLabel(tree, "Visible Row");
        Assert.False(ContainsLabel(tree, "Clipped Row"));

        // Hit-test lands directly on Save File button.
        int hit = tree.HitTest(saveBtn.Bounds.X + 10f, saveBtn.Bounds.Y + 10f);
        Assert.Equal(saveBtn.Index, hit);

        // Focus-trapped modal overlay scopes root accessibility children strictly to the modal subtree.
        root.ShowModal = true;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();

        AccessibilityTree modalTree = controller.BuildAccessibilityTree();
        Assert.True(ContainsLabel(modalTree, "Confirm Dialog"));
        Assert.True(ContainsLabel(modalTree, "Confirm"));
        Assert.False(ContainsLabel(modalTree, "Save File"));
    }

    [Fact]
    public void AccessibilityActions_PressFocusSetValue_DispatchAndInvalidate()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var root = new AccessibleSceneComponent();
        var scene = new ComponentScene<AccessibleSceneComponent>(root);
        var controller = new FrameLoopController(
            scene,
            arena,
            new LayoutOnlyTestRenderer(gpu),
            ViewportMetrics.FromLogical(600f, 400f, 1f));

        var notifications = new List<AccessibilityNotificationKind>();
        controller.SetAccessibilityNotificationHandler(k => notifications.Add(k));

        _ = controller.StepIfDirty();
        AccessibilityTree tree = controller.BuildAccessibilityTree();

        // 1. Press Save File button.
        AccessibilityNode saveBtn = FindByLabel(tree, "Save File");
        Assert.True(controller.PerformAccessibilityPress(saveBtn.ComponentId, saveBtn.StableKey, saveBtn.EventSlotId));
        Assert.Equal(1, root.PrimaryClicks);

        // 2. Focus Search Box TextInput.
        AccessibilityNode searchInput = FindByLabel(tree, "Search Box");
        Assert.True(controller.PerformAccessibilityFocus(searchInput.ComponentId, searchInput.StableKey));
        _ = controller.StepIfDirty();
        AccessibilityTree focusedTree = controller.BuildAccessibilityTree();
        Assert.True(focusedTree.FocusedNodeIndex > 0);
        Assert.Equal(searchInput.StableId, focusedTree.Nodes[focusedTree.FocusedNodeIndex].StableId);

        // 3. SetValue on writable TextInput updates buffer & fires OnInput.
        Assert.True(controller.PerformAccessibilitySetValue(searchInput.ComponentId, searchInput.StableKey, "ravia-a11y"));
        Assert.Equal("ravia-a11y", root.InputValue);

        // 4. SetSelectedTextRange updates UTF-16 selection cleanly.
        Assert.True(controller.PerformAccessibilitySetSelectedTextRange(searchInput.ComponentId, searchInput.StableKey, 2, 4));
        _ = controller.StepIfDirty();
        AccessibilityNode updatedInput = FindByLabel(controller.BuildAccessibilityTree(), "Search Box");
        Assert.Equal(2, updatedInput.SelectedLocationUtf16);
        Assert.Equal(4, updatedInput.SelectedLengthUtf16);

        // 5. Read-only TextInput rejects SetValue cleanly.
        AccessibilityNode roInput = FindByValue(tree, "Fixed");
        Assert.False(controller.PerformAccessibilitySetValue(roInput.ComponentId, roInput.StableKey, "hack"));

        // 6. Clearing focus works cleanly.
        Assert.True(controller.PerformAccessibilityFocus(0, 0));

        Assert.Contains(AccessibilityNotificationKind.LayoutChanged, notifications);
        Assert.Contains(AccessibilityNotificationKind.FocusChanged, notifications);
        Assert.Contains(AccessibilityNotificationKind.ValueChanged, notifications);
    }

    [Fact]
    public void AccessibilityMetadata_MemoizedSubtree_RebasesAndPrunesCleanly()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var root = new MemoParentComponent();
        var scene = new ComponentScene<MemoParentComponent>(root);
        var controller = new FrameLoopController(
            scene,
            arena,
            new LayoutOnlyTestRenderer(gpu),
            ViewportMetrics.FromLogical(300f, 200f, 1f));

        // Frame 1: Mounts child and records Alt="Memoized Badge".
        _ = controller.StepIfDirty();
        AccessibilityTree t1 = controller.BuildAccessibilityTree();
        Assert.True(ContainsLabel(t1, "Memoized Badge"));
        Assert.Equal(1, scene.Host.AccessibilityMetadata.Count);

        // Frame 2: Root re-renders, child is clean -> hits memoized arena copy & rebases AccessibilityMetadataTable!
        root.HeaderTicks++;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        Assert.True(scene.Host.MemoizedSubtreeHitCount >= 1);
        AccessibilityTree t2 = controller.BuildAccessibilityTree();
        Assert.True(ContainsLabel(t2, "Memoized Badge"));

        // Frame 3: Unmount child -> AccessibilityMetadataTable prunes stale slot cleanly.
        root.IncludeChild = false;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        Assert.Equal(0, scene.Host.AccessibilityMetadata.Count);
        Assert.False(ContainsLabel(controller.BuildAccessibilityTree(), "Memoized Badge"));
    }

    private sealed class EdgeCaseA11yComponent : RaviaComponent
    {
        public bool ClearLabel { get; set; }
        public bool ShowNestedTooltip { get; set; }
        public string PasswordValue { get; set; } = "A\U0001F680B";

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f), GapRow = 8f }, selfId.Value, 1);

            // Keyed button (key 5) and unkeyed button at node index 5 check no metadata collision.
            uint b1 = b.OpenButton(
                FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(100f), Height = Dimension.Px(30f) },
                selfId.Value,
                5,
                InteractionFlags.Clickable | InteractionFlags.Focusable,
                eventSlotId: 1);
            b.SetAccessibilityLabel(b1, selfId.Value, 5, ClearLabel ? null : "Dynamic Label");
            b.Text(Style.Default, "Fallback Text"u8, selfId.Value, 6);
            b.CloseButton();

            // Astral emoji password input ("A🚀B" -> 3 Unicode scalars, 4 UTF-16 code units).
            b.TextInput(
                Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(30f) },
                value: PasswordValue,
                hasControlledValue: true,
                placeholderUtf8: ClearLabel ? ReadOnlySpan<byte>.Empty : "Secret Hint"u8,
                isPassword: true,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: 20,
                eventSlotId: 2);

            if (ShowNestedTooltip)
            {
                uint modal = b.OpenOverlay(
                    Style.Default with { Width = Dimension.Px(240f), Height = Dimension.Px(120f) },
                    OverlayPlacement.ViewportCenter,
                    0,
                    dismissOnOutsideClick: true,
                    trapFocus: true,
                    occludesPointer: true,
                    componentId: selfId.Value,
                    stableKey: 40);
                b.SetAccessibilityLabel(modal, selfId.Value, 40, "Outer Modal");

                uint tip = b.OpenOverlay(
                    Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(30f) },
                    OverlayPlacement.ViewportCenter,
                    0,
                    dismissOnOutsideClick: false,
                    trapFocus: false,
                    occludesPointer: false,
                    componentId: selfId.Value,
                    stableKey: 41);
                b.SetAccessibilityLabel(tip, selfId.Value, 41, "Nested Tip");
                b.CloseOverlay();

                b.CloseOverlay();
            }

            b.CloseCol();
        }
    }

    [Fact]
    public void AccessibilityEdgeCases_MetadataClear_KeyedCollision_Overflow_AstralPassword_NestedOverlay_AndKeyboardFocusNotify()
    {
        // 1. Metadata table does not collide keyed (stableKey == 5) with unkeyed (nodeIndex == 5).
        var table = new AccessibilityMetadataTable();
        var compId = new ComponentId(1u);
        table.SetLabel(compId, stableKey: 5u, nodeIndex: 10u, "Keyed", currentFrame: 1u);
        table.SetLabel(compId, stableKey: 0u, nodeIndex: 5u, "Unkeyed", currentFrame: 1u);
        Assert.True(table.TryGetMetadataForNode(10u, out string? keyedLabel, out _));
        Assert.Equal("Keyed", keyedLabel);
        Assert.True(table.TryGetMetadataForNode(5u, out string? unkeyedLabel, out _));
        Assert.Equal("Unkeyed", unkeyedLabel);
        table.SetLabel(compId, stableKey: 5u, nodeIndex: 10u, null, currentFrame: 2u);
        Assert.False(table.TryGetMetadataForNode(10u, out _, out _));

        // 2. Dynamic label/placeholder clearing, astral password selection, int overflow, nested overlay, keyboard focus notification.
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var root = new EdgeCaseA11yComponent();
        var scene = new ComponentScene<EdgeCaseA11yComponent>(root);
        var controller = new FrameLoopController(
            scene,
            arena,
            new LayoutOnlyTestRenderer(gpu),
            ViewportMetrics.FromLogical(400f, 300f, 1f));

        var notifications = new List<AccessibilityNotificationKind>();
        controller.SetAccessibilityNotificationHandler(k => notifications.Add(k));
        _ = controller.StepIfDirty();

        AccessibilityTree t1 = controller.BuildAccessibilityTree();
        _ = FindByLabel(t1, "Dynamic Label");
        AccessibilityNode pwdNode = FindByRole(t1, AccessibilityRole.SecureTextInput);
        Assert.Equal("Secret Hint", pwdNode.Placeholder);
        Assert.Equal("\u2022\u2022\u2022", pwdNode.Value); // 3 scalars for "A🚀B"

        // SetSelectedTextRange on password input maps scalar index 1..3 (🚀B) cleanly, and clamps int.MaxValue overflow.
        Assert.True(controller.PerformAccessibilitySetSelectedTextRange(pwdNode.ComponentId, pwdNode.StableKey, 1, 2));
        _ = controller.StepIfDirty();
        AccessibilityNode pwdSel = FindByRole(controller.BuildAccessibilityTree(), AccessibilityRole.SecureTextInput);
        Assert.Equal(1, pwdSel.SelectedLocationUtf16);
        Assert.Equal(2, pwdSel.SelectedLengthUtf16);

        Assert.True(controller.PerformAccessibilitySetSelectedTextRange(pwdNode.ComponentId, pwdNode.StableKey, 2, int.MaxValue));
        _ = controller.StepIfDirty();
        AccessibilityNode pwdClamped = FindByRole(controller.BuildAccessibilityTree(), AccessibilityRole.SecureTextInput);
        Assert.Equal(2, pwdClamped.SelectedLocationUtf16);
        Assert.Equal(1, pwdClamped.SelectedLengthUtf16);

        // Clearing AriaLabel and Placeholder must NOT retain stale strings.
        root.ClearLabel = true;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        AccessibilityTree tCleared = controller.BuildAccessibilityTree();
        Assert.False(ContainsLabel(tCleared, "Dynamic Label"));
        _ = FindByLabel(tCleared, "Fallback Text");
        Assert.Null(FindByRole(tCleared, AccessibilityRole.SecureTextInput).Placeholder);

        // Keyboard Tab focus transition fires FocusChanged notification via FrameLoopController.
        notifications.Clear();
        Assert.True(controller.HandleKeyDown(KeyCode.Tab, KeyModifiers.None));
        _ = controller.StepIfDirty();
        Assert.Contains(AccessibilityNotificationKind.FocusChanged, notifications);

        // Nested overlay inside focus-trapped modal is projected in accessibility tree.
        root.ShowNestedTooltip = true;
        scene.Host.MarkComponentDirty(scene.RootId);
        _ = controller.StepIfDirty();
        AccessibilityTree modalTree = controller.BuildAccessibilityTree();
        Assert.True(ContainsLabel(modalTree, "Outer Modal"));
        Assert.True(ContainsLabel(modalTree, "Nested Tip"));

        // Exercise AccessibilityTree.Empty, miss paths, HitTest outside bounds, and invalid accessibility action targets.
        Assert.Equal(1, AccessibilityTree.Empty.Count);
        Assert.Empty(AccessibilityTree.Empty.Nodes[0].ChildIndices);
        Assert.False(AccessibilityTree.Empty.TryFindByStableId(123UL, out _));
        Assert.Equal(-1, AccessibilityTree.Empty.HitTest(0f, 0f));
        Assert.False(modalTree.TryFindByStableId(99999999UL, out _));
        Assert.Equal(-1, modalTree.HitTest(-50f, -50f));
        Assert.Equal(-1, modalTree.HitTest(9999f, 9999f));

        Assert.False(controller.PerformAccessibilityPress(999u, 999u, 1));
        Assert.False(controller.PerformAccessibilityFocus(999u, 999u));
        Assert.False(controller.PerformAccessibilitySetValue(999u, 999u, "abc"));
        Assert.False(controller.PerformAccessibilitySetSelectedTextRange(999u, 999u, 0, 1));

        // Empty arena produces AccessibilityTree.Empty (window root only).
        using var emptyArena = new FrameArena();
        InteractionSnapshot emptySnap = default;
        Assert.Equal(1, AccessibilityTreeBuilder.Build(emptyArena, scene.Host, in emptySnap, 1u).Count);

        // Non-modal Tooltip & Popover coexist with main content in accessibility tree.
        using var nonModalArena = new FrameArena();
        var nonModalRoot = new NonModalOverlayA11yComponent();
        var nonModalScene = new ComponentScene<NonModalOverlayA11yComponent>(nonModalRoot);
        var nonModalController = new FrameLoopController(
            nonModalScene,
            nonModalArena,
            new LayoutOnlyTestRenderer(gpu),
            ViewportMetrics.FromLogical(400f, 300f, 1f));
        _ = nonModalController.StepIfDirty();
        AccessibilityTree nonModalTree = nonModalController.BuildAccessibilityTree();
        Assert.True(ContainsLabel(nonModalTree, "Main Action"));
        Assert.True(ContainsLabel(nonModalTree, "Help Tooltip"));
        Assert.True(ContainsLabel(nonModalTree, "Floating Popover"));
        AccessibilityNode tipNode = FindByLabel(nonModalTree, "Help Tooltip");
        Assert.Equal(AccessibilityRole.Tooltip, tipNode.Role);
        AccessibilityNode popNode = FindByLabel(nonModalTree, "Floating Popover");
        Assert.Equal(AccessibilityRole.Popover, popNode.Role);
        Assert.Equal(popNode.Index, nonModalTree.HitTest(popNode.Bounds.X + 4f, popNode.Bounds.Y + 4f));
    }

    private sealed class NonModalOverlayA11yComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f), GapRow = 8f }, selfId.Value, 1);

            b.OpenButton(
                FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(120f), Height = Dimension.Px(32f) },
                selfId.Value,
                10,
                InteractionFlags.Clickable | InteractionFlags.Focusable,
                eventSlotId: 1);
            b.Text(Style.Default, "Main Action"u8, selfId.Value, 11);
            b.CloseButton();

            uint tipIdx = b.OpenOverlay(
                Style.Default with { Width = Dimension.Px(140f), Height = Dimension.Px(28f) },
                OverlayPlacement.BottomStart,
                4,
                dismissOnOutsideClick: false,
                trapFocus: false,
                occludesPointer: false,
                componentId: selfId.Value,
                stableKey: 20);
            b.SetAccessibilityLabel(tipIdx, selfId.Value, 20, "Help Tooltip");
            b.CloseOverlay();

            uint popIdx = b.OpenOverlay(
                Style.Default with { Width = Dimension.Px(160f), Height = Dimension.Px(60f) },
                OverlayPlacement.ViewportCenter,
                0,
                dismissOnOutsideClick: true,
                trapFocus: false,
                occludesPointer: true,
                componentId: selfId.Value,
                stableKey: 30);
            b.SetAccessibilityLabel(popIdx, selfId.Value, 30, "Floating Popover");
            b.CloseOverlay();

            b.CloseCol();
        }
    }

    private static AccessibilityNode FindByLabel(AccessibilityTree tree, string label)
    {
        for (int i = 0; i < tree.Count; i++)
        {
            if (string.Equals(tree.Nodes[i].Label, label, StringComparison.Ordinal))
            {
                return tree.Nodes[i];
            }
        }

        throw new Xunit.Sdk.XunitException($"Accessibility node with label '{label}' was not found.");
    }

    private static AccessibilityNode FindByRole(AccessibilityTree tree, AccessibilityRole role)
    {
        for (int i = 0; i < tree.Count; i++)
        {
            if (tree.Nodes[i].Role == role)
            {
                return tree.Nodes[i];
            }
        }

        throw new Xunit.Sdk.XunitException($"Accessibility node with role '{role}' was not found.");
    }

    private static AccessibilityNode FindByValue(AccessibilityTree tree, string value)
    {
        for (int i = 0; i < tree.Count; i++)
        {
            if (string.Equals(tree.Nodes[i].Value, value, StringComparison.Ordinal))
            {
                return tree.Nodes[i];
            }
        }

        throw new Xunit.Sdk.XunitException($"Accessibility node with value '{value}' was not found.");
    }

    private static bool ContainsLabel(AccessibilityTree tree, string label)
    {
        for (int i = 0; i < tree.Count; i++)
        {
            if (string.Equals(tree.Nodes[i].Label, label, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
