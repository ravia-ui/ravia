using Ravia.Controls;
using Ravia.Navigation;

namespace Ravia.Samples.M4b;

/// <summary>Compile-time <c>[RaviaPreview]</c> factories dogfooding wired multi-screen M4b views (stripped in Release NativeAOT).</summary>
public static class M4bPreviews
{
    /// <summary>Builds a fully wired <see cref="M4bDemoShell"/> preview with routes and overlays.</summary>
    [RaviaPreview(Name = "M4bWiredShell", Group = "M4b", Viewports = ["phone", "desktop"], Themes = ["dark"])]
    public static RaviaComponent CreateWiredShell()
    {
        RouteRegistry routes = new RouteRegistry().MapModule(new DemoRouteModule());
        var shell = new ShellNavigationController(routes, [
            new ShellBranch("feed", "/"),
            new ShellBranch("spots", "/spots"),
            new ShellBranch("controls", "/controls"),
            new ShellBranch("di-l10n", "/di-l10n"),
            new ShellBranch("typography", "/typography"),
            new ShellBranch("studio", "/studio"),
            new ShellBranch("canvas", "/canvas"),
        ]);
        var overlays = new OverlayController();
        return new M4bDemoShell
        {
            Shell = shell,
            Overlays = overlays,
        };
    }

    /// <summary>Builds the M5b.1 Canvas, Gestures, DnD, Cursors &amp; Shortcuts showcase across phone, tablet, and desktop viewports.</summary>
    [RaviaPreview(Name = "M5b1CanvasGestures", Group = "M5b1", Viewports = ["phone", "tablet", "desktop"], Themes = ["dark"])]
    public static RaviaComponent CreateCanvasGesturesPreview() => new M5b1CanvasGesturesPage();
}
