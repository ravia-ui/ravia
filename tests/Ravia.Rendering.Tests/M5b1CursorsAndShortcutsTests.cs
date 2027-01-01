using Ravia.Host;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.M5b1CursorsAndShortcutsTestsSupport;

namespace Ravia.Rendering.Tests;

public sealed class M5b1CursorsAndShortcutsTests
{
    [Fact]
    public async Task ShortcutScope_HonorsLifoPrecedence_PrimaryModifier_TextInputDeferral_ModalFocusTrap_AndKeyUpHeldModifiers()
    {
        var page = new CursorAndShortcutPage();
        using RaviaTestHost<CursorAndShortcutPage> host = RaviaTestHost.Create(
            page,
            new RaviaTestHostOptions
            {
                LogicalWidth = 400f,
                LogicalHeight = 300f,
                PlatformPrimaryModifier = KeyModifiers.Control,
            });

        // 1. LIFO: InnerScope wins Ctrl+Z over OuterScope.
        Assert.True(host.Controller.HasMatchingShortcut(KeyCode.Z, KeyModifiers.Control));
        await host.SendKeyAsync(KeyCode.Z, KeyModifiers.Control);
        Assert.Equal(1, page.InnerUndoCount);
        Assert.Equal(0, page.OuterUndoCount);

        // Repeat suppressed by default (includeRepeats: false), but honored when includeRepeats: true.
        await host.SendKeyAsync(KeyCode.Z, KeyModifiers.Control, isRepeat: true);
        Assert.Equal(1, page.InnerUndoCount);
        await host.SendKeyAsync(KeyCode.R, KeyModifiers.None, isRepeat: true);
        Assert.Equal(1, page.RepeatShortcutCount);

        // Deactivating inner scope falls back to outer scope.
        page.ShowInnerScope = false;
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();
        await host.SendKeyAsync(KeyCode.Z, KeyModifiers.Control);
        Assert.Equal(1, page.OuterUndoCount);

        // 2. Focus TextInput: Ctrl+Z (allowInTextInput=false) does NOT fire outer shortcut, Ctrl+S (allowInTextInput=true) DOES fire.
        await host.TapAsync(UiTarget.At(50f, 130f));
        await host.SendKeyAsync(KeyCode.Z, KeyModifiers.Control);
        Assert.Equal(1, page.OuterUndoCount);
        await host.SendKeyAsync(KeyCode.S, KeyModifiers.Control);
        Assert.Equal(1, page.TextInputAllowedCount);

        // 3. Modal OverlayFocusTrap blocks background OuterShortcuts while allowing ModalShortcuts.
        page.ShowModalTrap = true;
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();
        await host.SendKeyAsync(KeyCode.S, KeyModifiers.Control);
        Assert.Equal(1, page.TextInputAllowedCount);
        await host.SendKeyAsync(KeyCode.K, KeyModifiers.Control);
        Assert.Equal(1, page.ModalSaveCount);

        // 4. KeyUp + HeldModifiers + WindowResignKey clears stuck modifiers.
        page.ShowModalTrap = false;
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();
        await host.TapAsync(UiTarget.At(40f, 85f));
        await host.SetHeldModifiersAsync(KeyModifiers.Shift | KeyModifiers.Alt);
        Assert.Equal(KeyModifiers.Shift | KeyModifiers.Alt, host.ComponentHost.HeldModifiers);
        Assert.Equal(KeyModifiers.Shift | KeyModifiers.Alt, page.LastObservedModifiers);

        await host.SendKeyUpAsync(KeyCode.Space, KeyModifiers.Shift);
        Assert.Equal(1, page.KeyUpCount);
        Assert.Equal(KeyCode.Space, page.LastKeyUp);

        host.Controller.HandleWindowResignKey();
        Assert.Equal(KeyModifiers.None, host.ComponentHost.HeldModifiers);
    }

    private sealed class MemoizedChildShortcutComponent : RaviaComponent
    {
        public readonly ShortcutMap ChildShortcuts = new();
        public int ChildHits;

        protected override void OnInitialized() =>
            ChildShortcuts.Bind(ShortcutChord.Primary(KeyCode.Z), () => ChildHits++);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(40f) };
            _ = b.BeginShortcutScope(in s, ChildShortcuts, active: true, selfId.Value, 1u);
            b.EndShortcutScope();
        }
    }

    private sealed class MemoizedParentShortcutComponent : RaviaComponent
    {
        public readonly ShortcutMap ParentShortcuts = new();
        public int ParentHits;
        public int RenderBump;
        public bool SuppressChildRoute;
        public ComponentId ChildId;
        public MemoizedChildShortcutComponent? Child { get; private set; }

        protected override void OnInitialized() =>
            ParentShortcuts.Bind(ShortcutChord.Primary(KeyCode.Z), () => ParentHits++);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(200f), Direction = FlexDirection.Column };
            _ = b.BeginShortcutScope(in root, ParentShortcuts, active: true, selfId.Value, 1u);

            // Dynamic StyleOverride.WithCursor via RaviaStyleMerge.ApplyNodeVisuals (High #4 regression).
            Style dynStyle = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(40f) };
            uint dynNode = b.Box(in dynStyle, selfId.Value, 5u);
            StyleOverride dynCursor = StyleOverride.Empty.WithCursor(CursorStyle.ResizeNesw);
            RaviaStyleMerge.ApplyNodeVisuals(ref b, dynNode, in dynCursor);

            for (int i = 0; i <= (RenderBump % 2); i++)
            {
                Style filler = Style.Default with { Height = Dimension.Px(8f) };
                _ = b.Box(in filler, selfId.Value, (uint)(10 + i));
            }

            if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 99u, out MemoizedChildShortcutComponent? child, out ComponentId childId))
            {
                child = new MemoizedChildShortcutComponent();
                childId = b.MountChild(selfId, callSiteId: 1u, stableKey: 99u, child);
            }

            Child = child;
            ChildId = childId;
            if (SuppressChildRoute)
            {
                using InteractionSuppressionScope suppress = b.PushSuppressInteraction();
                b.RenderChild(child, childId, paramsChanged: false);
            }
            else
            {
                b.RenderChild(child, childId, paramsChanged: false);
            }

            b.EndShortcutScope();
        }
    }

    [Fact]
    public async Task MustFail3And7_DynamicCursorOverride_ZeroRelayout_MemoizedShortcutLifo_RouteSuppression_AndZeroGc()
    {
        var parent = new MemoizedParentShortcutComponent();
        using RaviaTestHost<MemoizedParentShortcutComponent> host = RaviaTestHost.Create(
            parent,
            new RaviaTestHostOptions { LogicalWidth = 300f, LogicalHeight = 200f, PlatformPrimaryModifier = KeyModifiers.Control });

        // 1. Dynamic StyleOverride.WithCursor applied via RaviaStyleMerge.ApplyNodeVisuals works!
        await host.MovePointerAsync(40f, 20f);
        Assert.Equal(CursorStyle.ResizeNesw, host.CurrentCursor);

        // 2. Cursor hover sweep triggers 0 Flexbox relayouts (0 full frames when only pointer moves across cursors).
        uint framesBefore = host.ComponentHost.CurrentFrame;
        await host.MovePointerAsync(250f, 180f);
        Assert.Equal(CursorStyle.Default, host.CurrentCursor);
        await host.MovePointerAsync(40f, 20f);
        Assert.Equal(CursorStyle.ResizeNesw, host.CurrentCursor);
        Assert.Equal(framesBefore, host.ComponentHost.CurrentFrame);
        Assert.False(host.Controller.IsDirty);

        // 3. Re-rendering parent while child hits memoization MUST NOT invert LIFO shortcut precedence (child still wins!).
        parent.RenderBump++;
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();
        Assert.True(host.ComponentHost.MemoizedSubtreeHitCount > 0);
        await host.SendKeyAsync(KeyCode.Z, KeyModifiers.Control);
        Assert.Equal(1, parent.Child!.ChildHits);
        Assert.Equal(0, parent.ParentHits);

        // 4. Suppressing inactive route/tab suppresses child's ShortcutScope and falls back to active parent scope!
        parent.SuppressChildRoute = true;
        host.ComponentHost.MarkComponentDirty(host.ComponentHost.RootId);
        _ = host.Pump();
        await host.SendKeyAsync(KeyCode.Z, KeyModifiers.Control);
        Assert.Equal(1, parent.Child!.ChildHits);
        Assert.Equal(1, parent.ParentHits);

        // 5. Must-Fail #3: 0 B steady-state GC on cursor hover sweeps, FlagsChanged held-modifier updates, and ShortcutScope dispatch!
        bool toggle = false;
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            toggle = !toggle;
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, toggle ? 40f : 250f, toggle ? 20f : 180f));
        }, warmupIterations: 3, measuredIterations: 20);

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            toggle = !toggle;
            _ = host.Controller.HandleModifiersChanged(toggle ? KeyModifiers.Alt : KeyModifiers.Shift);
        }, warmupIterations: 3, measuredIterations: 20);

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            _ = host.Controller.HandleKeyDown(KeyCode.Z, KeyModifiers.Control);
        }, warmupIterations: 3, measuredIterations: 20);
    }
}
