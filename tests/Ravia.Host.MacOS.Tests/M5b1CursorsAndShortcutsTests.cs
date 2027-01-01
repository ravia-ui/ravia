using Xunit;

namespace Ravia.Host.MacOS.Tests;

public sealed class M5b1CursorsAndShortcutsTests
{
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
}
