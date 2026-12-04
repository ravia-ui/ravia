using Ravia;
using Ravia.Controls;
using Ravia.Navigation;
using RaviaStarterApp.Models;
using RaviaStarterApp.Routes;

namespace RaviaStarterApp;

/// <summary>Result payload returned by <see cref="NewNoteSheet"/>.</summary>
public sealed record NewNoteResult(string Title, string Body);

/// <summary>Shared root factory &amp; reflection-free <c>[RaviaPreview]</c> catalog for RaviaStarterApp.</summary>
public static class AppBootstrap
{
    /// <summary>Creates the wired multi-screen shell component and its disposable controllers.</summary>
    public static (AppShell Root, ShellNavigationController Shell, OverlayController Overlays) CreateShell(NotesStore? store = null)
    {
        NotesStore activeStore = store ?? new NotesStore();
        RouteRegistry routes = new RouteRegistry().MapModule(new AppRouteModule(activeStore));
        var shell = new ShellNavigationController(routes, [
            new ShellBranch("notes", "/"),
            new ShellBranch("pinned", "/settings"),
        ]);
        var overlays = new OverlayController();
        var root = new AppShell { Shell = shell, Overlays = overlays };
        return (root, shell, overlays);
    }

    [RaviaPreview(Name = "AppShell", Group = "Screens", Viewports = ["phone", "tablet", "desktop"], Themes = ["light", "dark"])]
    public static RaviaComponent PreviewShell()
    {
        var (root, _, _) = CreateShell();
        root.OwnsControllers = true;
        return root;
    }
}
