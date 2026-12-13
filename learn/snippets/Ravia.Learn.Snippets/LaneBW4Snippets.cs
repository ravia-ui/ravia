using Ravia.Navigation;

namespace Ravia.Learn.Snippets;

public enum LaneBW4ViewMode
{
    Summary = 0,
    Detail = 1,
}

public static class LaneBW4Snippets
{
    public static RouteRegistry CreateTypedRegistry()
    {
        return new RouteRegistry().UseGeneratedRoutes();
    }

    public static (string IndexUrl, string DetailUrl) BuildSampleUrls()
    {
        string indexUrl = Routes.LaneBW4NotePage();
        string detailUrl = Routes.LaneBW4NotePage(
            noteId: 42,
            tag: "c# & aot",
            mode: LaneBW4ViewMode.Detail,
            flagged: true);
        return (indexUrl, detailUrl);
    }

    public static NavigationController CreateController()
    {
        RouteRegistry registry = CreateTypedRegistry();
        var controller = new NavigationController(registry, "/learn-notes");
        controller.Push("/learn-notes/42?mode=Detail&flagged=true");
        return controller;
    }
}
