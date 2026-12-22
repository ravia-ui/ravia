using Ravia.Diagnostics;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

public sealed class M5b1CursorsAndShortcutsTests
{
    private sealed class CursorAndShortcutPage : RaviaComponent, IModifierObserver
    {
        public readonly ShortcutMap OuterShortcuts = new();
        public readonly ShortcutMap InnerShortcuts = new();
        public readonly ShortcutMap ModalShortcuts = new();

        public bool ShowInnerScope = true;
        public bool ShowModalTrap;
        public int OuterUndoCount;
        public int InnerUndoCount;
        public int ModalSaveCount;
        public int TextInputAllowedCount;
        public int RepeatShortcutCount;
        public int KeyUpCount;
        public KeyCode LastKeyUp;
        public KeyModifiers LastObservedModifiers;
        public int ModifierNotifyCount;

        protected override void OnInitialized()
        {
            RegisterModifierObserver(this);
            OuterShortcuts
                .Bind(ShortcutChord.Primary(KeyCode.Z), () => OuterUndoCount++)
                .Bind(ShortcutChord.Primary(KeyCode.S, allowInTextInput: true), () => TextInputAllowedCount++)
                .Bind(new ShortcutChord(KeyCode.R, KeyModifiers.None, includeRepeats: true), () => RepeatShortcutCount++);
            InnerShortcuts.Bind(ShortcutChord.Primary(KeyCode.Z), () => InnerUndoCount++);
            ModalShortcuts.Bind(ShortcutChord.Primary(KeyCode.K), () => ModalSaveCount++);
        }

        public void OnHeldModifiersChanged(KeyModifiers heldModifiers)
        {
            LastObservedModifiers = heldModifiers;
            ModifierNotifyCount++;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f), Direction = FlexDirection.Column, Padding = new Edges(10f, 10f, 10f, 10f), GapRow = 8f };
            _ = b.BeginShortcutScope(in rootStyle, OuterShortcuts, active: true, selfId.Value, 1u);

            // Outer grab cursor box with inner crosshair child overriding it.
            Style outerBox = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(60f) };
            uint outerNode = b.OpenBox(in outerBox, selfId.Value, 10u);
            _ = b.TryAttachCursorStyle(outerNode, CursorStyle.Grab);
            Style innerBox = Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(40f) };
            uint innerNode = b.OpenBox(in innerBox, selfId.Value, 11u);
            _ = b.TryAttachCursorStyle(innerNode, CursorStyle.Crosshair);
            b.CloseBox();
            b.CloseBox();

            // Focusable KeyInput box for OnKeyUp verification.
            Style keyBox = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(32f) };
            _ = b.OpenBox(in keyBox, selfId.Value, 20u, InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput, eventSlotId: 1);
            b.CloseBox();

            // TextInput for deferral check.
            Style inputStyle = Style.Default with { Width = Dimension.Px(180f), Height = Dimension.Px(32f) };
            _ = b.TextInput(in inputStyle, placeholderUtf8: "type"u8, componentId: selfId.Value, stableKey: 30u, eventSlotId: 2);

            // Inner nested ShortcutScope (LIFO precedence).
            Style scopeStyle = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(20f) };
            _ = b.BeginShortcutScope(in scopeStyle, InnerShortcuts, active: ShowInnerScope, selfId.Value, 40u);
            b.EndShortcutScope();

            if (ShowModalTrap)
            {
                Style modalStyle = Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(20f, 20f, 20f, 20f),
                    Width = Dimension.Px(240f),
                    Height = Dimension.Px(160f),
                    Flags = StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap | StyleFlags.OverlayOccludesPointer,
                };
                _ = b.OpenBox(in modalStyle, selfId.Value, 50u);
                Style modalScope = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(100f) };
                _ = b.BeginShortcutScope(in modalScope, ModalShortcuts, active: true, selfId.Value, 51u);
                b.EndShortcutScope();
                b.CloseBox();
            }

            b.EndShortcutScope();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.KeyUp)
            {
                KeyUpCount++;
                LastKeyUp = (KeyCode)e.KeyCode;
            }
        }
    }

    [Fact]
    public async Task CursorResolution_InnermostExplicitWins_AndDiagnosticsLivePatchParsesCursorTokens()
    {
        var page = new CursorAndShortcutPage();
        using RaviaTestHost<CursorAndShortcutPage> host = RaviaTestHost.Create(
            page,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f });

        // Inside inner crosshair child (10..90, 10..50).
        await host.MovePointerAsync(40f, 25f);
        Assert.Equal(CursorStyle.Crosshair, host.CurrentCursor);

        // Inside outer grab parent outside inner child (150, 25).
        await host.MovePointerAsync(150f, 25f);
        Assert.Equal(CursorStyle.Grab, host.CurrentCursor);

        // Over TextInput (10..190, 118..150) => implicit CursorStyle.Text.
        await host.MovePointerAsync(50f, 130f);
        Assert.Equal(CursorStyle.Text, host.CurrentCursor);

        // Diagnostics Tailwind live-patch parser supports cursor-* tokens cleanly.
        Assert.True(TailwindStylePatchParser.TryParseClasses("cursor-ew-resize", out StyleOverride parsed, out string? parseErr), parseErr);
        Assert.True((parsed.NodeExt.Mask & NodeExtPatchMask.CursorStyle) != 0);
        Assert.Equal(CursorStyle.ResizeEw, parsed.NodeExt.CursorStyle);
    }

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

    [Fact]
    public void ShortcutTypes_ChordMapRegistryAndModifierObservers_CoverAllBranchesAndAll13Cursors()
    {
        // ShortcutChord equality, hashing, factories, Primary/Shift/Alt/Control matching.
        ShortcutChord a = ShortcutChord.Primary(KeyCode.Z, KeyModifiers.Shift);
        ShortcutChord b = ShortcutChord.PrimaryShift(KeyCode.Z);
        ShortcutChord c = ShortcutChord.Of(KeyCode.Z);
        Assert.NotEqual(KeyModifiers.None, ShortcutChord.DefaultPlatformPrimaryModifier);
        Assert.True(a == b);
        Assert.True(a != c);
        Assert.True(a.Equals((object)b));
        Assert.False(a.Equals("not-a-chord"));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.True(a.Matches(KeyCode.Z, KeyModifiers.Meta | KeyModifiers.Shift, isRepeat: false, isTextInputFocused: false, primaryModifier: KeyModifiers.Meta));
        Assert.False(a.Matches(KeyCode.Z, KeyModifiers.Meta, isRepeat: false, isTextInputFocused: false, primaryModifier: KeyModifiers.Meta));
        Assert.False(c.Matches(KeyCode.Unknown, KeyModifiers.None, false, false, KeyModifiers.Control));

        // Default IShortcutHandler.HasMatchingShortcut returns false.
        IShortcutHandler minimalHandler = new MinimalShortcutHandler();
        Assert.False(minimalHandler.HasMatchingShortcut(KeyCode.A, KeyModifiers.None, false, false, KeyModifiers.Control));

        // ShortcutMap: Bind(Action) replace, Bind(Func<bool>) fallthrough & consume, resize > 8, Clear.
        var map = new ShortcutMap();
        int hits = 0;
        bool shouldConsume = false;
        map.Bind(new ShortcutChord(KeyCode.A), () => hits += 1);
        map.Bind(new ShortcutChord(KeyCode.A), () => hits += 10); // replace identical chord
        map.Bind(new ShortcutChord(KeyCode.B), () => shouldConsume);
        map.Bind(new ShortcutChord(KeyCode.B), () => { if (!shouldConsume) return false; hits += 100; return true; });
        for (int i = 0; i < 9; i++)
        {
            map.Bind(new ShortcutChord((KeyCode)((int)KeyCode.Digit0 + i)), () => hits++);
        }

        Assert.Equal(11, map.Count);
        Assert.True(map.TryHandleShortcut(KeyCode.A, KeyModifiers.None, false, false, KeyModifiers.Control));
        Assert.Equal(10, hits);
        Assert.False(map.TryHandleShortcut(KeyCode.B, KeyModifiers.None, false, false, KeyModifiers.Control));
        shouldConsume = true;
        Assert.True(map.TryHandleShortcut(KeyCode.B, KeyModifiers.None, false, false, KeyModifiers.Control));
        Assert.Equal(110, hits);
        Assert.False(map.HasMatchingShortcut(KeyCode.Escape, KeyModifiers.None, false, false, KeyModifiers.Control));
        map.Clear();
        Assert.Equal(0, map.Count);

        // ShortcutScopeTable rebase, prune, release, clear.
        var registry = new ShortcutScopeTable();
        map.Bind(new ShortcutChord(KeyCode.F1), () => hits++);
        registry.Register(componentId: 7u, stableKey: 1u, nodeIndex: 2u, map, currentFrame: 1u);
        Assert.Equal(1, registry.Count);
        registry.RebaseForComponent(7u, nodeDelta: 3, currentFrame: 2u);
        registry.PruneUnvisited(currentFrame: 2u);
        registry.ReleaseForComponent(7u);
        Assert.Equal(0, registry.Count);
        registry.Clear();

        // ModifierObserverStack register, dedup, resize > 8, unregister, release, clear.
        var stack = new ModifierObserverStack();
        Assert.False(stack.HasObservers);
        var validCompId = new ComponentId(slotIndex: 1, generation: 1);
        var obsList = new CountingModifierObserver[10];
        for (int i = 0; i < obsList.Length; i++)
        {
            obsList[i] = new CountingModifierObserver();
            stack.Register(validCompId, obsList[i]);
        }

        stack.Register(validCompId, obsList[0]); // dedup
        Assert.True(stack.HasObservers);
        stack.Notify(KeyModifiers.Alt);
        Assert.Equal(1, obsList[0].Count);
        stack.Unregister(validCompId, obsList[0]);
        stack.ReleaseForComponent(validCompId);
        Assert.False(stack.HasObservers);
        stack.Clear();

        // ResolveCursor edge cases: empty arena, implicit Pointer on clickable, out-of-bounds Default.
        using var emptyArena = new FrameArena();
        var page = new CursorAndShortcutPage();
        using RaviaTestHost<CursorAndShortcutPage> cursorHost = RaviaTestHost.Create(
            page,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f });
        Assert.Equal(CursorStyle.Default, cursorHost.Scene.ResolveCursor(emptyArena, 10f, 10f));
        // Clickable focusable keyBox at (10..130, 78..110) => implicit Pointer.
        Assert.Equal(CursorStyle.Pointer, cursorHost.Scene.ResolveCursor(cursorHost.Arena, 40f, 90f));
        // Outside all explicit/clickable children => Default.
        Assert.Equal(CursorStyle.Default, cursorHost.Scene.ResolveCursor(cursorHost.Arena, 350f, 280f));

        // Verify all 13 cursor-* Tailwind tokens parse cleanly via Diagnostics live patch parser.
        string[] allCursorTokens =
        [
            "cursor-auto", "cursor-default", "cursor-pointer", "cursor-text", "cursor-crosshair",
            "cursor-move", "cursor-grab", "cursor-grabbing", "cursor-not-allowed",
            "cursor-ew-resize", "cursor-ns-resize", "cursor-nesw-resize", "cursor-nwse-resize",
        ];
        foreach (string token in allCursorTokens)
        {
            Assert.True(TailwindStylePatchParser.TryParseClasses(token, out StyleOverride parsed, out string? err), $"{token}: {err}");
            Assert.True((parsed.NodeExt.Mask & NodeExtPatchMask.CursorStyle) != 0);
        }
    }

    [Fact]
    public void MacOsCursorResolution_MapsDiagonalResizeSelectorsAndMatchesAppKitRuntime()
    {
        string nwseSel = Ravia.Host.MacOS.MacOsWindowBackend.ResolveCursorSelector(
            CursorStyle.ResizeNwse,
            out nuint nwsePos,
            out nuint nwseDirs);
        string neswSel = Ravia.Host.MacOS.MacOsWindowBackend.ResolveCursorSelector(
            CursorStyle.ResizeNesw,
            out nuint neswPos,
            out nuint neswDirs);

        Assert.Equal("frameResizeCursorFromPosition:inDirections:", nwseSel);
        Assert.Equal("frameResizeCursorFromPosition:inDirections:", neswSel);
        Assert.Equal((nuint)3, nwsePos); // Top | Left
        Assert.Equal((nuint)9, neswPos); // Top | Right
        Assert.Equal((nuint)3, nwseDirs); // Inward | Outward
        Assert.Equal((nuint)3, neswDirs);

        string ptrSel = Ravia.Host.MacOS.MacOsWindowBackend.ResolveCursorSelector(
            CursorStyle.Pointer,
            out nuint ptrPos,
            out nuint ptrDirs);
        Assert.Equal("pointingHandCursor", ptrSel);
        Assert.Equal((nuint)0, ptrPos);
        Assert.Equal((nuint)0, ptrDirs);

        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        Ravia.Host.MacOS.ObjCRuntime.EnsureFrameworksLoaded();
        nint clsNsCursor = Ravia.Host.MacOS.ObjCRuntime.GetClass("NSCursor");
        nint selResponds = Ravia.Host.MacOS.ObjCRuntime.RegisterSelector("respondsToSelector:");
        Assert.NotEqual(0, clsNsCursor);

        // Verify AppKit responds to every resolved cursor selector without initializing NSApplication on a worker thread.
        foreach (CursorStyle style in Enum.GetValues<CursorStyle>())
        {
            string selName = Ravia.Host.MacOS.MacOsWindowBackend.ResolveCursorSelector(style, out _, out nuint dirs);
            if (dirs != 0 && !OperatingSystem.IsMacOSVersionAtLeast(15))
            {
                continue;
            }

            nint sel = Ravia.Host.MacOS.ObjCRuntime.RegisterSelector(selName);
            Assert.True(
                Ravia.Host.MacOS.ObjCRuntime.MsgSend_Bool_IntPtr(clsNsCursor, selResponds, sel),
                $"NSCursor did not respond to '{selName}' for {style}.");
        }
    }

    private sealed class MinimalShortcutHandler : IShortcutHandler
    {
        public bool TryHandleShortcut(KeyCode key, KeyModifiers modifiers, bool isRepeat, bool isTextInputFocused, KeyModifiers primaryModifier) => false;
    }

    private sealed class CountingModifierObserver : IModifierObserver
    {
        public int Count;
        public void OnHeldModifiersChanged(KeyModifiers heldModifiers) => Count++;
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
