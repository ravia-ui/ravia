using Ravia.Bridge;
using Ravia.Gpu;
using Xunit;
using static Ravia.Tests.LaneDW2MultiWindowAndFileDropTestsSupport;

namespace Ravia.Host.MacOS.Tests;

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
        string fileDropSrc = File.ReadAllText(Path.Combine(LocateRepoRoot(), "src", "Ravia.Host.MacOS", "MacOsWindowBackend.FileDrop.cs"));
        Assert.Contains("wantsPeriodicDraggingUpdates", fileDropSrc, StringComparison.Ordinal);
        Assert.Contains("prepareForDragOperation:", fileDropSrc, StringComparison.Ordinal);
        Assert.Contains("draggingEnded:", fileDropSrc, StringComparison.Ordinal);
        Assert.Contains("filePathURL", fileDropSrc, StringComparison.Ordinal);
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
}
