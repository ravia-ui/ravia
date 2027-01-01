using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class M4b1RippleAndPresenceTests
{
    private static void RenderHost(
        FrameArena arena,
        ComponentHost host,
        ComponentId rootId,
        float width,
        float height,
        InteractionSnapshot interaction = default)
    {
        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(width, height, 1f);
        b.AttachContext(in interaction, host);
        host.RenderRoot(ref b, rootId);
        host.PruneUnvisitedChildren();
    }

    [Fact]
    public void InteractionController_RippleBoxWithoutOnClick_TriggersAndReleasesWithoutSpuriousClick()
    {
        using var arena = new FrameArena();
        using var gpu = new Ravia.Gpu.RaviaGpuContext();
        var host = new ComponentHost();
        var root = new RippleBoxComponent();
        ComponentId rootId = host.MountRoot(root);
        var controller = new InteractionController();

        RenderHost(arena, host, rootId, 200f, 100f);
        gpu.ComputeLayout(arena);

        // Pointer down on Ripple-only box (100x50 at (0,0), no OnClick, no Clickable flag) triggers ripple at local UV (0.5, 0.5).
        Assert.True(controller.HandlePointerDown(arena, host, 50f, 25f));
        Assert.Equal(1, host.Ripples.ActiveCount);
        Assert.True(host.HasActiveControlAnimations);

        // Re-render populates FrameArena.ActiveRipples with 1 RippleEffect using Accent color.
        RenderHost(arena, host, rootId, 200f, 100f, controller.Snapshot);
        gpu.ComputeLayout(arena);
        Assert.Equal(1u, arena.RippleCount);
        Assert.Equal(1u, arena.ActiveRipples[0].TargetNodeIndex);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), arena.ActiveRipples[0].Color);
        Assert.InRange(arena.ActiveRipples[0].OriginU, 0.49f, 0.51f);
        Assert.InRange(arena.ActiveRipples[0].OriginV, 0.49f, 0.51f);

        // Pointer up releases held ripple without firing Click.
        Assert.True(controller.HandlePointerUp(arena, host, 50f, 25f));
        Assert.Equal(0, root.ClickCount);

        // Keyboard Enter on focused ripple button triggers centered ripple with TextPrimary (Auto) + Click.
        Assert.True(controller.HandleKeyDown(arena, host, KeyCode.Tab, KeyModifiers.None));
        Assert.True(controller.HandleKeyDown(arena, host, KeyCode.Enter, KeyModifiers.None));
        Assert.Equal(1, root.ClickCount);
        Assert.Equal(2, host.Ripples.ActiveCount);
        RenderHost(arena, host, rootId, 200f, 100f, controller.Snapshot);
        Assert.Equal(2u, arena.RippleCount);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.TextPrimary), arena.ActiveRipples[1].Color);

        // Pointer cancel (e.g. mobile touch-scroll interception) releases held ripples so idle CPU returns to 0%.
        _ = controller.HandlePointerDown(arena, host, 50f, 25f);
        Assert.True(controller.HandlePointerCancel(host));
        for (int i = 0; i < 60; i++)
        {
            _ = host.StepControlAnimations(0.016f);
        }

        Assert.Equal(0, host.Ripples.ActiveCount);
        Assert.False(host.Ripples.HasActiveRipples);

        // Window resign-key releases all held ripples.
        _ = controller.HandlePointerDown(arena, host, 50f, 25f);
        Assert.True(controller.HandleWindowResignKey(host));

        // Ripple under a transformed VisualEffect ancestor maps pointer coordinates through inverse transform.
        root.ApplyAncestorTransform = true;
        RenderHost(arena, host, rootId, 200f, 100f, controller.Snapshot);
        gpu.ComputeLayout(arena);
        Assert.True(controller.HandlePointerDown(arena, host, 70f, 35f));
        Assert.True(controller.HandlePointerUp(arena, host, 70f, 35f));
    }

    private sealed class RippleBoxComponent : RaviaComponent
    {
        public int ClickCount { get; private set; }
        public bool ApplyAncestorTransform { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rowStyle = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(100f) };
            if (ApplyAncestorTransform)
            {
                VisualEffect fx = new(20f, 10f, 1f, 1f, 1f, 0f, 0.5f, 0.5f);
                b.AttachVisualEffect(ref rowStyle, in fx);
            }

            _ = b.OpenRow(in rowStyle, selfId.Value, 100u);

            _ = b.Box(
                Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(50f) },
                selfId.Value,
                1u,
                InteractionFlags.Ripple,
                ElementNode.NoEventSlot,
                RippleColorMode.Accent);
            _ = b.OpenButton(
                Style.Default with { Width = Dimension.Px(60f), Height = Dimension.Px(50f) },
                selfId.Value,
                2u,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple,
                1,
                rippleColorMode: RippleColorMode.Auto);
            b.CloseButton();
            b.CloseRow();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                ClickCount++;
            }
        }
    }
}
