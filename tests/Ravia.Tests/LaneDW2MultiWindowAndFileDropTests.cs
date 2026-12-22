using System.Runtime.CompilerServices;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Host.MacOS;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW2MultiWindowAndFileDropTests
{
    [Fact]
    public void MacOsWindowHandleTable_RoutesDistinctWindowsIndependently_AndLeavesNonRaviaWindowsUntouched()
    {
        var table = new MacOsWindowHandleTable<string>();

        table.Register(windowHandle: 0x1001, viewHandle: 0x2001, delegateHandle: 0x3001, "window-1");
        table.Register(windowHandle: 0x1002, viewHandle: 0x2002, delegateHandle: 0x3002, "window-2");

        Assert.Equal(2, table.Count);

        // Distinct window / view / delegate routing with zero cross-talk.
        Assert.True(table.TryGetByWindow(0x1001, out string? w1));
        Assert.Equal("window-1", w1);
        Assert.True(table.TryGetByView(0x2002, out string? v2));
        Assert.Equal("window-2", v2);
        Assert.True(table.TryGetByDelegate(0x3002, out string? d2));
        Assert.Equal("window-2", d2);

        // Non-Ravia OS window (e.g., NSOpenPanel / NSSavePanel / Touch ID sheet) MUST return false
        // even when keyWindowHandle is a registered Ravia window!
        Assert.False(table.TryResolveEventTarget(eventWindowHandle: 0x9999, keyWindowHandle: 0x1001, out string? nonRavia));
        Assert.Null(nonRavia);

        // App-wide event (eventWindowHandle == 0) falls back to keyWindowHandle ONLY when keyWindowHandle is registered.
        Assert.True(table.TryResolveEventTarget(eventWindowHandle: 0, keyWindowHandle: 0x1002, out string? keyResolved));
        Assert.Equal("window-2", keyResolved);
        Assert.False(table.TryResolveEventTarget(eventWindowHandle: 0, keyWindowHandle: 0x9999, out string? missingKey));
        Assert.Null(missingKey);

        // Unregistering Window 1 leaves Window 2 intact and never removes mismatched backend ownership.
        table.Unregister(0x1001, 0x2001, 0x3001, "wrong-owner");
        Assert.Equal(2, table.Count);
        table.Unregister(0x1001, 0x2001, 0x3001, "window-1");
        Assert.Equal(1, table.Count);
        Assert.False(table.TryGetByWindow(0x1001, out string? removedW1));
        Assert.Null(removedW1);
        Assert.True(table.TryGetByWindow(0x1002, out string? stillW2));
        Assert.Equal("window-2", stillW2);
    }

    [Fact]
    public void MacOsBackendSources_HaveZeroStaticActiveInstanceCrossTalk()
    {
        string macOsDir = Path.Combine(LocateRepoRoot(), "src", "Ravia.Host", "MacOS");
        foreach (string file in Directory.EnumerateFiles(macOsDir, "*.cs", SearchOption.AllDirectories))
        {
            foreach (string rawLine in File.ReadLines(file))
            {
                string trimmed = rawLine.TrimStart();
                if (trimmed.StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }

                Assert.DoesNotContain("s_activeInstance", trimmed, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void BuildWindowStyleMask_MatchesTitleBarStyleAndResizableFlags()
    {
        const nuint titled = 1 << 0;
        const nuint closable = 1 << 1;
        const nuint miniaturizable = 1 << 2;
        const nuint resizable = 1 << 3;
        const nuint fullSizeContentView = 1 << 15;

        nuint defaultMask = MacOsWindowBackend.BuildWindowStyleMask(new WindowOptions(
            Title: "Default",
            Resizable: true,
            TitleBarStyle: WindowTitleBarStyle.Default));
        Assert.Equal(titled | closable | miniaturizable | resizable, defaultMask);

        nuint insetMask = MacOsWindowBackend.BuildWindowStyleMask(new WindowOptions(
            Title: "Inset",
            Resizable: true,
            TitleBarStyle: WindowTitleBarStyle.InsetCustom));
        Assert.Equal(titled | closable | miniaturizable | resizable | fullSizeContentView, insetMask);

        nuint insetFixedMask = MacOsWindowBackend.BuildWindowStyleMask(new WindowOptions(
            Title: "InsetFixed",
            Resizable: false,
            TitleBarStyle: WindowTitleBarStyle.InsetCustom));
        Assert.Equal(titled | closable | miniaturizable | fullSizeContentView, insetFixedMask);

        nuint borderlessMask = MacOsWindowBackend.BuildWindowStyleMask(new WindowOptions(
            Title: "Borderless",
            Resizable: true,
            TitleBarStyle: WindowTitleBarStyle.Borderless));
        Assert.Equal(resizable, borderlessMask);

        nuint borderlessFixedMask = MacOsWindowBackend.BuildWindowStyleMask(new WindowOptions(
            Title: "BorderlessFixed",
            Resizable: false,
            TitleBarStyle: WindowTitleBarStyle.Borderless));
        Assert.Equal(0u, borderlessFixedMask);
    }

    [Fact]
    public void SecondaryComponentScene_InheritsAppConfigurationAndIsolatesGpuImageCaches()
    {
        RaviaAppConfiguration config = RaviaAppBuilder.Create()
            .UseTheme(light: ThemePalettes.Light, dark: ThemePalettes.Dark, initialDark: false)
            .UseFocusRingMode(FocusRingMode.Always)
            .UseRoot<SecondaryProbeComponent>()
            .BuildConfiguration();

        ComponentScene<RaviaComponent> mainScene = ComponentSceneFactory.CreateForSecondaryComponent(new SecondaryProbeComponent(), config);
        ComponentScene<RaviaComponent> secondaryScene = ComponentSceneFactory.CreateForSecondaryComponent(new SecondaryProbeComponent(), config);
        ComponentSceneFactory.MountDeferredRootIfPending(mainScene);
        ComponentSceneFactory.MountDeferredRootIfPending(secondaryScene);

        // Both scenes inherit configured theme and focus-ring policy.
        Assert.Equal(ThemePalettes.Light.GetColor(ThemeColorId.AppBackground), mainScene.InitialPalette.GetColor(ThemeColorId.AppBackground));
        Assert.Equal(ThemePalettes.Light.GetColor(ThemeColorId.AppBackground), secondaryScene.InitialPalette.GetColor(ThemeColorId.AppBackground));
        Assert.Equal(FocusRingMode.Always, secondaryScene.Host.FocusRingMode);

        // Two isolated GPU/Image contexts can mount and render concurrently with zero shared state conflict.
        using var gpu1 = new RaviaGpuContext();
        using var gpu2 = new RaviaGpuContext();
        using var arena1 = new FrameArena();
        using var arena2 = new FrameArena();
        using var images1 = new ImageCacheManager(gpu1);
        using var images2 = new ImageCacheManager(gpu2);
        mainScene.AttachPlatformServices(textMetrics: null, clipboard: null, images: images1);
        secondaryScene.AttachPlatformServices(textMetrics: null, clipboard: null, images: images2);

        var loop1 = new FrameLoopController(mainScene, arena1, new TestLayoutRenderer(gpu1), ViewportMetrics.FromLogical(400f, 300f, 1f));
        var loop2 = new FrameLoopController(secondaryScene, arena2, new TestLayoutRenderer(gpu2), ViewportMetrics.FromLogical(320f, 240f, 1f));

        Assert.Equal(FrameStepKind.FullRender, loop1.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, loop2.StepIfDirty().Kind);
        Assert.NotSame(mainScene.Host, secondaryScene.Host);
    }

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
    public void InsetCustomTitlebar_InteractiveControlsRemainClickable_AndScreenCoordsAndTableRangesRoundTrip()
    {
        // 1. Live scene with an interactive Button at (12..112, 4..24) inside the 28pt InsetCustom titlebar band.
        var root = new TitlebarProbeComponent();
        var scene = new ComponentScene<TitlebarProbeComponent>(root, ThemePalettes.Dark);
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var controller = new FrameLoopController(scene, arena, new TestLayoutRenderer(gpu), ViewportMetrics.FromLogical(480f, 320f, 1f));
        Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

        // Clicking on the Ravia button inside y < 28 hits an interactive control -> MUST NOT start window drag/zoom.
        bool buttonHit = controller.HasInteractiveHitAt(50f, 14f);
        Assert.True(buttonHit);
        Assert.False(MacOsWindowBackend.ShouldStartCustomTitlebarInteraction(
            WindowTitleBarStyle.InsetCustom,
            titleBarInsetHeight: 28f,
            logicalY: 14f,
            clickCount: 1,
            isCtrlSecondary: false,
            hitInteractiveControl: buttonHit));

        // Clicking empty titlebar background at x=300, y=14 -> NOT an interactive hit -> starts drag (click 1) or zoom (click 2).
        bool bgHit = controller.HasInteractiveHitAt(300f, 14f);
        Assert.False(bgHit);
        Assert.True(MacOsWindowBackend.ShouldStartCustomTitlebarInteraction(
            WindowTitleBarStyle.InsetCustom,
            titleBarInsetHeight: 28f,
            logicalY: 14f,
            clickCount: 1,
            isCtrlSecondary: false,
            hitInteractiveControl: bgHit));
        Assert.True(MacOsWindowBackend.ShouldStartCustomTitlebarInteraction(
            WindowTitleBarStyle.InsetCustom,
            titleBarInsetHeight: 28f,
            logicalY: 14f,
            clickCount: 2,
            isCtrlSecondary: false,
            hitInteractiveControl: bgHit));

        // Clicks below the titlebar band or Ctrl+click never start window drag.
        Assert.False(MacOsWindowBackend.ShouldStartCustomTitlebarInteraction(
            WindowTitleBarStyle.InsetCustom, 28f, 40f, 1, false, false));
        Assert.False(MacOsWindowBackend.ShouldStartCustomTitlebarInteraction(
            WindowTitleBarStyle.InsetCustom, 28f, 14f, 1, isCtrlSecondary: true, false));

        // 2. Top-left screen Y coordinate round-trip between SetPosition and LogicalBounds.
        const double screenHeight = 1080.0;
        const double windowFrameHeight = 600.0;
        const float desiredTopLeftY = 120f;
        double appKitTopLeftY = MacOsWindowBackend.ConvertTopLeftLogicalYToAppKitTopLeftY(desiredTopLeftY, screenHeight);
        Assert.Equal(960.0, appKitTopLeftY);
        double appKitOriginY = appKitTopLeftY - windowFrameHeight; // 360.0
        float roundTrippedY = MacOsWindowBackend.ConvertAppKitFrameToTopLeftLogicalY(appKitOriginY, windowFrameHeight, screenHeight);
        Assert.Equal(desiredTopLeftY, roundTrippedY);

        // 3. NSAccessibility v2 table row/column NSRange helper.
        var cellInfo = new AccessibilityTableCellInfo(RowIndex: 2, ColumnIndex: 1, RowSpan: 3, ColumnSpan: 2);
        MacOsWindowBackend.NsRange rowRange = MacOsWindowBackend.BuildTableIndexRange(in cellInfo, isColumn: false);
        MacOsWindowBackend.NsRange colRange = MacOsWindowBackend.BuildTableIndexRange(in cellInfo, isColumn: true);
        Assert.Equal(2u, rowRange.Location);
        Assert.Equal(3u, rowRange.Length);
        Assert.Equal(1u, colRange.Location);
        Assert.Equal(2u, colRange.Length);
    }

    [Fact]
    public void FileDropHelper_NormalizesPaths_RejectsNonFileAndFileRefIds_CapsAtMax_AndConvertsCoordinates()
    {
        // Rejects https://, mailto:, unresolved /.file/id=..., empty strings; resolves file:// URIs,
        // Finder file-reference URLs via fileReferenceResolver, and canonical POSIX paths.
        string[] normalized = MacOsFileDropHelper.NormalizeDroppedPaths(
        [
            "file:///Users/alice/Documents/My%20Report.pdf",
            "/tmp/sample.png",
            "https://ravia-ui.dev/docs",
            "mailto:hello@ravia-ui.dev",
            "file:///.file/id=6571367.2773272",
            "file:///.file/id=9999999.0000000",
            "   ",
            null,
            "relative/not-allowed.txt",
        ],
        fileReferenceResolver: static raw =>
            raw == "file:///.file/id=6571367.2773272" ? "/Users/alice/Desktop/ResolvedRef.png" : null);

        Assert.Equal(
        [
            "/Users/alice/Documents/My Report.pdf",
            "/tmp/sample.png",
            "/Users/alice/Desktop/ResolvedRef.png",
        ], normalized);

        // Caps pathological drops strictly at MaxFileDropPaths (64).
        var flood = Enumerable.Range(0, 128).Select(i => $"/tmp/file-{i}.txt");
        string[] capped = MacOsFileDropHelper.NormalizeDroppedPaths(flood);
        Assert.Equal(MacOsFileDropHelper.MaxFileDropPaths, capped.Length);
        Assert.Equal("/tmp/file-0.txt", capped[0]);
        Assert.Equal("/tmp/file-63.txt", capped[63]);

        // AppKit bottom-left -> Ravia top-left logical coordinates.
        MacOsFileDropHelper.ConvertAppKitPointToTopLeftLogical(viewX: 120.5, viewY: 150.0, viewHeight: 600.0, out float lx, out float ly);
        Assert.Equal(120.5f, lx);
        Assert.Equal(450.0f, ly);

        // Verify MacOsWindowBackend.FileDrop overrides wantsPeriodicDraggingUpdates -> 0 (NO) and draggingEnded:.
        string fileDropSrc = File.ReadAllText(Path.Combine(LocateRepoRoot(), "src", "Ravia.Host", "MacOS", "MacOsWindowBackend.FileDrop.cs"));
        Assert.Contains("wantsPeriodicDraggingUpdates", fileDropSrc, StringComparison.Ordinal);
        Assert.Contains("prepareForDragOperation:", fileDropSrc, StringComparison.Ordinal);
        Assert.Contains("draggingEnded:", fileDropSrc, StringComparison.Ordinal);
        Assert.Contains("filePathURL", fileDropSrc, StringComparison.Ordinal);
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

    private static string LocateRepoRoot([CallerFilePath] string callerPath = "")
    {
        DirectoryInfo? dir = Directory.GetParent(callerPath);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }

    private sealed class TestLayoutRenderer(RaviaGpuContext gpu) : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public bool ComputeLayoutOnly(FrameArena arena) { gpu.ComputeLayout(arena); return true; }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            gpu.ComputeLayout(arena);
            return new RaviaRenderStats(1, arena.NodeCount, 1, 64);
        }

        public RaviaRenderStats RedrawCached() => new(1, 1, 1, 64);
    }

    private sealed class TitlebarProbeComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(480f), Height = Dimension.Px(320f) }, selfId.Value, 1);
            b.OpenRow(Style.Default with { Width = Dimension.Px(480f), Height = Dimension.Px(28f), Padding = new Edges(0f, 12f, 0f, 12f), AlignItems = AlignItems.Center }, selfId.Value, 2);
            b.OpenButton(
                FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(100f), Height = Dimension.Px(20f) },
                selfId.Value,
                10,
                InteractionFlags.Clickable | InteractionFlags.Focusable,
                eventSlotId: 1);
            b.CloseButton();
            b.CloseRow();
            b.CloseCol();
        }
    }

    private sealed class SecondaryProbeComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(200f) }, selfId.Value, 1);
            b.Text(Style.Default with { FontSize = 14f }, "Secondary Probe"u8, selfId.Value, 2);
            b.CloseCol();
        }
    }
}
