using Ravia.Navigation;
using RaviaStarterApp.Models;

namespace RaviaStarterApp.Routes;

/// <summary>Reflection-free route module wiring the starter list and inspector routes.</summary>
public sealed class AppRouteModule(NotesStore store) : IRouteModule
{
    public void RegisterRoutes(RouteRegistry registry)
    {
        registry
            .Map("/", _ => new NotesPage { Store = store }, new RouteOptions(BranchId: "notes"))
            .Map("/notes/{id}", p => new NoteInspectorPage { Store = store, NoteId = p.GetString("id", "1") },
                new RouteOptions(ParentPath: "/", BranchId: "notes"))
            .Map("/settings", _ => new NotesPage { Store = store, ShowPinnedOnly = true },
                new RouteOptions(BranchId: "pinned"));
    }
}
