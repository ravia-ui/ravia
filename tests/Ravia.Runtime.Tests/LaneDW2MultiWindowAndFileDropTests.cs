using Ravia.Bridge;
using Xunit;
using static Ravia.Tests.LaneDW2MultiWindowAndFileDropTestsSupport;

namespace Ravia.Runtime.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW2MultiWindowAndFileDropTests
{
    [Fact]
    public async Task WindowManager_Constraints_States_AsyncCloseGuard_Reentrancy_Escape_AndShutdownModes()
    {
        using var bridge = new InMemoryRaviaBridge();
        InMemoryWindowManager manager = bridge.Windows;
        manager.ShutdownMode = WindowShutdownMode.OnLastWindowClose;

        // 1. Main window with InsetCustom titlebar + constraints + CloseOnUnhandledEscape = false.
        InMemoryRaviaWindow main = manager.CreateMainWindow(new WindowCreateOptions(
            Title: "Main Studio",
            LogicalWidth: 900f,
            LogicalHeight: 600f,
            MinLogicalWidth: 400f,
            MinLogicalHeight: 300f,
            MaxLogicalWidth: 1200f,
            MaxLogicalHeight: 800f,
            TitleBarStyle: WindowTitleBarStyle.InsetCustom,
            CloseOnUnhandledEscape: false));

        Assert.Equal(28f, main.TitleBarInsetHeight);
        main.SetSize(200f, 200f);
        Assert.Equal(400f, main.LogicalBounds.Width);
        Assert.Equal(300f, main.LogicalBounds.Height);
        main.SetSize(2000f, 1500f);
        Assert.Equal(1200f, main.LogicalBounds.Width);
        Assert.Equal(800f, main.LogicalBounds.Height);

        // Fullscreen zeros TitleBarInsetHeight; restore brings it back.
        main.SetFullscreen(true);
        Assert.Equal(WindowState.Fullscreen, main.State);
        Assert.Equal(0f, main.TitleBarInsetHeight);
        main.SetFullscreen(false);
        Assert.Equal(WindowState.Normal, main.State);
        Assert.Equal(28f, main.TitleBarInsetHeight);

        // CloseOnUnhandledEscape == false ignores Escape.
        Assert.False(await main.SimulateUnhandledEscapeAsync());
        Assert.False(main.IsClosed);

        // 2. Secondary window with async close guard + re-entrancy protection + Escape enabled.
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int asyncGuardCalls = 0;
        var guard = new DelegateWindowCloseGuard(
            canCloseNow: () => false,
            canCloseAsync: async ct =>
            {
                asyncGuardCalls++;
                return await gate.Task.WaitAsync(ct);
            });

        IRaviaWindow? rawSecondary = await manager.OpenWindowAsync(
            new WindowCreateOptions(
                Title: "Inspector",
                LogicalWidth: 480f,
                LogicalHeight: 360f,
                CloseOnUnhandledEscape: true,
                CloseGuard: guard),
            static () => new SecondaryProbeComponent());
        var secondary = Assert.IsType<InMemoryRaviaWindow>(rawSecondary);
        Assert.Equal(2, manager.Windows.Count);

        // Start async close via Escape; concurrent re-entrant CloseAsync MUST return false without re-invoking guard.
        ValueTask<bool> firstClose = secondary.SimulateUnhandledEscapeAsync();
        Assert.Equal(1, asyncGuardCalls);
        Assert.False(await secondary.CloseAsync());
        Assert.Equal(1, asyncGuardCalls);

        // Guard rejects close -> window remains open.
        gate.SetResult(false);
        Assert.False(await firstClose);
        Assert.False(secondary.IsClosed);

        // Next close attempt invokes guard again and allows close.
        gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ValueTask<bool> secondClose = secondary.CloseAsync();
        gate.SetResult(true);
        Assert.True(await secondClose);
        Assert.True(secondary.IsClosed);
        Assert.Equal(2, asyncGuardCalls);
        Assert.False(manager.HasExited); // Main window still open under OnLastWindowClose.

        // Closing main exits manager.
        Assert.True(await main.CloseAsync());
        Assert.True(manager.HasExited);

        // 3. OnMainWindowClose MUST run child IWindowCloseGuards (veto keeps all windows open; approval closes all cleanly).
        var manager2 = new InMemoryWindowManager { ShutdownMode = WindowShutdownMode.OnMainWindowClose };
        InMemoryRaviaWindow main2 = manager2.CreateMainWindow();
        bool allowChildClose = false;
        int childGuardCalls = 0;
        var childGuard = new DelegateWindowCloseGuard(
            canCloseNow: () => false,
            canCloseAsync: _ =>
            {
                childGuardCalls++;
                return ValueTask.FromResult(allowChildClose);
            });
        IRaviaWindow? child2 = await manager2.OpenWindowAsync(
            new WindowCreateOptions(Title: "Dirty Child", CloseGuard: childGuard),
            static () => new SecondaryProbeComponent());
        Assert.NotNull(child2);
        Assert.Equal(2, manager2.Windows.Count);

        // Child guard vetoes closing main window -> BOTH main and child remain open!
        Assert.False(await main2.CloseAsync());
        Assert.Equal(1, childGuardCalls);
        Assert.False(main2.IsClosed);
        Assert.False(child2!.IsClosed);
        Assert.False(manager2.HasExited);

        // Once child guard approves -> both child and main close and manager exits.
        allowChildClose = true;
        Assert.True(await main2.CloseAsync());
        Assert.Equal(2, childGuardCalls);
        Assert.True(main2.IsClosed);
        Assert.True(child2.IsClosed);
        Assert.True(manager2.HasExited);

        // 4. App-wide RequestQuitAsync (Cmd+Q / Quit menu) under OnLastWindowClose evaluates ALL open window guards.
        var manager3 = new InMemoryWindowManager { ShutdownMode = WindowShutdownMode.OnLastWindowClose };
        InMemoryRaviaWindow main3 = manager3.CreateMainWindow();
        bool allowQuitChild = false;
        IRaviaWindow? child3 = await manager3.OpenWindowAsync(
            new WindowCreateOptions(
                Title: "Unsaved Inspector",
                CloseGuard: new DelegateWindowCloseGuard(
                    canCloseNow: () => false,
                    canCloseAsync: _ => ValueTask.FromResult(allowQuitChild))),
            static () => new SecondaryProbeComponent());
        Assert.NotNull(child3);

        // Rejecting child guard vetoes Cmd+Q across all windows.
        Assert.False(await manager3.RequestQuitAsync());
        Assert.False(main3.IsClosed);
        Assert.False(child3!.IsClosed);
        Assert.False(manager3.HasExited);

        // Approving child guard closes all windows cleanly on Cmd+Q.
        allowQuitChild = true;
        Assert.True(await manager3.RequestQuitAsync());
        Assert.True(main3.IsClosed);
        Assert.True(child3.IsClosed);
        Assert.True(manager3.HasExited);
    }

    [Fact]
    public void InMemoryWindow_FileDropLifecycle_DeliversEnterHoverDropAndLeave_AndSuppressesWhenDisabled()
    {
        var manager = new InMemoryWindowManager();
        InMemoryRaviaWindow enabled = manager.CreateMainWindow(new WindowCreateOptions(EnableFileDrop: true));
        var events = new List<FileDropEvent>();
        enabled.FileDropped += events.Add;

        string[] paths = ["/tmp/alpha.txt"];
        // Sequence 1: Enter -> Hover -> Drop
        enabled.SimulateFileDrop(new FileDropEvent(FileDropPhase.Enter, 10f, 20f, paths));
        enabled.SimulateFileDrop(new FileDropEvent(FileDropPhase.Hover, 40f, 55f, paths));
        enabled.SimulateFileDrop(new FileDropEvent(FileDropPhase.Drop, 40f, 55f, paths));
        // Sequence 2: Enter -> Hover -> Leave (e.g., cursor exit or Escape drag cancel)
        enabled.SimulateFileDrop(new FileDropEvent(FileDropPhase.Enter, 12f, 12f, paths));
        enabled.SimulateFileDrop(new FileDropEvent(FileDropPhase.Hover, 30f, 25f, paths));
        enabled.SimulateFileDrop(new FileDropEvent(FileDropPhase.Leave, 0f, 0f, Array.Empty<string>()));

        Assert.Equal(6, events.Count);
        Assert.Equal(FileDropPhase.Enter, events[0].Phase);
        Assert.Equal(FileDropPhase.Hover, events[1].Phase);
        Assert.Equal(FileDropPhase.Drop, events[2].Phase);
        Assert.Equal("/tmp/alpha.txt", events[2].Paths[0]);
        Assert.Equal(FileDropPhase.Enter, events[3].Phase);
        Assert.Equal(FileDropPhase.Hover, events[4].Phase);
        Assert.Equal(FileDropPhase.Leave, events[5].Phase);

        // Disabled window emits zero events.
        InMemoryRaviaWindow disabled = manager.CreateMainWindow(new WindowCreateOptions(EnableFileDrop: false));
        int disabledCount = 0;
        disabled.FileDropped += _ => disabledCount++;
        disabled.SimulateFileDrop(new FileDropEvent(FileDropPhase.Drop, 10f, 10f, paths));
        Assert.Equal(0, disabledCount);
    }
}
