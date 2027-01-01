using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class FocusRingModeTests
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

    private sealed class FocusRingHarness : RaviaComponent
    {
        public const uint DefaultBtnKey = 10u;
        public const uint ExplicitFocusRingBtnKey = 20u;
        public const uint AlwaysRingBtnKey = 30u;
        public const uint PlainInputKey = 40u;
        public const uint PlainTextAreaKey = 50u;

        public uint DefaultBtnNode { get; private set; } = ElementNode.NoneIndex;
        public uint ExplicitFocusRingBtnNode { get; private set; } = ElementNode.NoneIndex;
        public uint AlwaysRingBtnNode { get; private set; } = ElementNode.NoneIndex;
        public uint PlainInputNode { get; private set; } = ElementNode.NoneIndex;
        public uint PlainTextAreaNode { get; private set; } = ElementNode.NoneIndex;
        public ComponentId CheckboxId { get; private set; }

        public string InputValue { get; set; } = string.Empty;
        public bool Checked { get; set; }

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

            // 1. Default <Button> with no explicit focus:* class
            Style btnBase = Style.Default with { Width = Dimension.Px(160f), Height = Dimension.Px(36f) };
            DefaultBtnNode = b.OpenButton(in btnBase, selfId.Value, DefaultBtnKey, eventSlotId: 1);
            b.CloseButton();

            // 2. Explicit focus:ring-1 <Button> (applyDefaultFocusRing: false, style applies ShadowSpread=1 when focused)
            Style explicitFocusStyle = btnBase;
            if (b.IsFocused(selfId.Value, ExplicitFocusRingBtnKey))
            {
                explicitFocusStyle.ShadowSpread = 1f;
                explicitFocusStyle.ShadowColor = ColorToken.FromTheme(ThemeColorId.FocusRing);
            }

            ExplicitFocusRingBtnNode = b.OpenButton(
                in explicitFocusStyle,
                selfId.Value,
                ExplicitFocusRingBtnKey,
                eventSlotId: 2,
                applyDefaultFocusRing: false);
            b.CloseButton();

            // 3. Explicit always-on ring-1 <Button>
            Style alwaysRingStyle = btnBase with
            {
                ShadowSpread = 1f,
                ShadowColor = ColorToken.FromTheme(ThemeColorId.FocusRing),
            };
            AlwaysRingBtnNode = b.OpenButton(in alwaysRingStyle, selfId.Value, AlwaysRingBtnKey, eventSlotId: 3);
            b.CloseButton();

            // 4. Plain <TextInput> with no explicit focus:* class
            Style inputStyle = Style.Default with
            {
                Width = Dimension.Px(200f),
                Height = Dimension.Px(36f),
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            PlainInputNode = b.TextInput(
                in inputStyle,
                value: InputValue,
                hasControlledValue: true,
                placeholderUtf8: "Email"u8,
                componentId: selfId.Value,
                stableKey: PlainInputKey,
                eventSlotId: 4);

            // 5. Plain <TextArea> with no explicit focus:* class
            Style areaStyle = Style.Default with
            {
                Width = Dimension.Px(200f),
                Height = Dimension.Px(60f),
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            PlainTextAreaNode = b.TextArea(
                in areaStyle,
                value: string.Empty,
                hasControlledValue: true,
                rows: 2,
                componentId: selfId.Value,
                stableKey: PlainTextAreaKey,
                eventSlotId: 5);

            // 6. Built-in Ravia.Controls <Checkbox>
            if (!b.TryGetChild(selfId, 1u, 0u, out Checkbox? cb, out ComponentId cbId))
            {
                cb = new Checkbox();
                cbId = b.MountChild(selfId, 1u, 0u, cb);
            }

            CheckboxId = cbId;
            cb.Value = Checked;
            cb.Label = "Accept";
            b.RenderChild(cb, cbId, paramsChanged: false, forceRender: true);

            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 4 && e.Kind == UiEventKind.Input)
            {
                InputValue = GetInputText(e.StableKey);
                StateHasChanged();
            }
        }
    }

    private static void Click(FrameLoopController controller, float x, float y)
    {
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary));
    }

    private static bool HasFocusRingShadow(FrameArena arena, uint nodeIndex, float expectedSpread)
    {
        ref readonly ElementNode node = ref arena.ActiveNodes[(int)nodeIndex];
        return MathF.Abs(node.Style.ShadowSpread - expectedSpread) < 0.01f &&
               node.Style.ShadowColor == ColorToken.FromTheme(ThemeColorId.FocusRing);
    }

    private static bool HasFocusRingBorderInComponent(FrameArena arena, uint componentId)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].ComponentId == componentId)
            {
                if (SubtreeHasFocusRingBorder(nodes, (uint)i))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool SubtreeHasFocusRingBorder(ReadOnlySpan<ElementNode> nodes, uint nodeIndex)
    {
        ref readonly ElementNode node = ref nodes[(int)nodeIndex];
        if (node.Style.BorderWidth > 0f && node.Style.BorderColor == ColorToken.FromTheme(ThemeColorId.FocusRing))
        {
            return true;
        }

        for (uint c = node.FirstChildIndex; c != ElementNode.NoneIndex; c = nodes[(int)c].NextSiblingIndex)
        {
            if (SubtreeHasFocusRingBorder(nodes, c))
            {
                return true;
            }
        }

        return false;
    }

    [Fact]
    public void ExplicitOnly_DisablesDefaultFocusRingsGlobally_WhileHonoringExplicitRingAndFocusRingClasses()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new FocusRingHarness();
        var scene = new ComponentScene<FocusRingHarness>(root, focusRingMode: FocusRingMode.ExplicitOnly);
        var controller = new FrameLoopController(scene, arena, new SimpleLayoutRenderer(ctx), ViewportMetrics.FromLogical(480f, 480f, 1f));

        _ = controller.StepIfDirty();
        Assert.Equal(FocusRingMode.ExplicitOnly, scene.Host.FocusRingMode);
        // Always-on ring-1 button has its 1px ring even unfocused.
        Assert.True(HasFocusRingShadow(arena, root.AlwaysRingBtnNode, 1f));

        // 1. Default <Button>: pointer click AND Tab focus MUST NOT show default focus ring.
        Click(controller, 60f, 24f);
        _ = controller.StepIfDirty();
        Assert.Equal(FocusRingHarness.DefaultBtnKey, scene.Interaction.FocusedStableKey);
        Assert.False(HasFocusRingShadow(arena, root.DefaultBtnNode, 2f));
        Assert.Equal(0f, arena.ActiveNodes[(int)root.DefaultBtnNode].Style.ShadowSpread);

        // 2. Tab onto explicit `focus:ring-1` <Button>: MUST show its explicit 1px focus ring!
        Assert.True(controller.HandleKeyDown(KeyCode.Tab));
        _ = controller.StepIfDirty();
        Assert.Equal(FocusRingHarness.ExplicitFocusRingBtnKey, scene.Interaction.FocusedStableKey);
        Assert.True(HasFocusRingShadow(arena, root.ExplicitFocusRingBtnNode, 1f));

        // 3. Tab onto `ring-1` <Button>: keeps its explicit 1px ring (NOT overwritten to 2px).
        Assert.True(controller.HandleKeyDown(KeyCode.Tab));
        _ = controller.StepIfDirty();
        Assert.Equal(FocusRingHarness.AlwaysRingBtnKey, scene.Interaction.FocusedStableKey);
        Assert.True(HasFocusRingShadow(arena, root.AlwaysRingBtnNode, 1f));

        // 4. Tab onto plain <TextInput>: NO default focus ring, yet input is focused and accepts typing!
        Assert.True(controller.HandleKeyDown(KeyCode.Tab));
        _ = controller.StepIfDirty();
        Assert.Equal(FocusRingHarness.PlainInputKey, scene.Interaction.FocusedStableKey);
        Assert.Equal(0f, arena.ActiveNodes[(int)root.PlainInputNode].Style.ShadowSpread);
        Assert.True(controller.HandleTextInput("hi"u8));
        _ = controller.StepIfDirty();
        Assert.Equal("hi", root.InputValue);

        // 5. Tab onto plain <TextArea>: NO default focus ring.
        Assert.True(controller.HandleKeyDown(KeyCode.Tab));
        _ = controller.StepIfDirty();
        Assert.Equal(FocusRingHarness.PlainTextAreaKey, scene.Interaction.FocusedStableKey);
        Assert.Equal(0f, arena.ActiveNodes[(int)root.PlainTextAreaNode].Style.ShadowSpread);

        // 6. Tab onto built-in <Checkbox>: focused, but NO default ThemeColorId.FocusRing border!
        Assert.True(controller.HandleKeyDown(KeyCode.Tab));
        _ = controller.StepIfDirty();
        Assert.Equal(root.CheckboxId.Value, scene.Interaction.FocusedComponentId);
        Assert.False(HasFocusRingBorderInComponent(arena, root.CheckboxId.Value));

        // 7. Dynamic runtime toggle back to FocusRingMode.Always immediately restores default focus ring on next frame.
        scene.ConfigureFocusRingMode(FocusRingMode.Always);
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
        Assert.True(HasFocusRingBorderInComponent(arena, root.CheckboxId.Value));
    }

    [Fact]
    public void KeyboardOnly_HidesDefaultRingOnPointerClick_AndShowsItOnKeyboardTab()
    {
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new FocusRingHarness();
        var scene = new ComponentScene<FocusRingHarness>(root);
        // Also verify WindowOptions.FocusRingMode propagation via ConfigureFocusRingMode.
        var options = new WindowOptions("FocusRingTest", FocusRingMode: FocusRingMode.KeyboardOnly);
        Assert.Equal(FocusRingMode.KeyboardOnly, options.FocusRingMode);
        scene.ConfigureFocusRingMode(options.FocusRingMode!.Value);

        var controller = new FrameLoopController(scene, arena, new SimpleLayoutRenderer(ctx), ViewportMetrics.FromLogical(480f, 480f, 1f));
        _ = controller.StepIfDirty();

        // 1. Mouse click on default <Button>: focused, IsKeyboardFocus == false -> NO default focus ring!
        Click(controller, 60f, 24f);
        _ = controller.StepIfDirty();
        Assert.Equal(FocusRingHarness.DefaultBtnKey, scene.Interaction.FocusedStableKey);
        Assert.False(scene.Interaction.IsKeyboardFocus);
        Assert.Equal(0f, arena.ActiveNodes[(int)root.DefaultBtnNode].Style.ShadowSpread);

        // 2. Shift+Tab / Tab onto default <Button> via keyboard: IsKeyboardFocus == true -> default 2px focus ring appears!
        Assert.True(controller.HandleKeyDown(KeyCode.Tab)); // -> ExplicitFocusRingBtn
        Assert.True(controller.HandleKeyDown(KeyCode.Tab, KeyModifiers.Shift)); // -> back to DefaultBtn via keyboard
        _ = controller.StepIfDirty();
        Assert.Equal(FocusRingHarness.DefaultBtnKey, scene.Interaction.FocusedStableKey);
        Assert.True(scene.Interaction.IsKeyboardFocus);
        Assert.True(HasFocusRingShadow(arena, root.DefaultBtnNode, 2f));

        // 3. Clicking the ALREADY keyboard-focused button switches IsKeyboardFocus -> false and hides the default ring!
        Click(controller, 60f, 24f);
        _ = controller.StepIfDirty();
        Assert.Equal(FocusRingHarness.DefaultBtnKey, scene.Interaction.FocusedStableKey);
        Assert.False(scene.Interaction.IsKeyboardFocus);
        Assert.Equal(0f, arena.ActiveNodes[(int)root.DefaultBtnNode].Style.ShadowSpread);

        // 4. Steady-state zero-GC gate across FocusRingMode.KeyboardOnly and ExplicitOnly renders!
        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            scene.Host.MarkComponentDirty(scene.RootId);
            _ = controller.StepIfDirty();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforeBytes);
    }
}
