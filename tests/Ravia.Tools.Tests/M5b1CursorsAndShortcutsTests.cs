using Ravia.Diagnostics;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.M5b1CursorsAndShortcutsTestsSupport;

namespace Ravia.Tools.Tests;

public sealed class M5b1CursorsAndShortcutsTests
{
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

    private sealed class MinimalShortcutHandler : IShortcutHandler
    {
        public bool TryHandleShortcut(KeyCode key, KeyModifiers modifiers, bool isRepeat, bool isTextInputFocused, KeyModifiers primaryModifier) => false;
    }

    private sealed class CountingModifierObserver : IModifierObserver
    {
        public int Count;
        public void OnHeldModifiersChanged(KeyModifiers heldModifiers) => Count++;
    }
}
