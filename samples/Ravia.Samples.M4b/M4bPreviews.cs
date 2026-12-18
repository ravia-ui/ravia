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
        RouteRegistry routes = new RouteRegistry()
            .MapModule(new DemoRouteModule())
            .UseGeneratedRoutes();
        var shell = new ShellNavigationController(routes, DemoRouteModule.CreateBranches());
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

    /// <summary>Builds the M5b.2 2D DataGrid &amp; FLIP transition-layout showcase across phone, tablet, and desktop viewports.</summary>
    [RaviaPreview(Name = "M5b2DataGridFlip", Group = "M5b2", Viewports = ["phone", "tablet", "desktop"], Themes = ["dark"])]
    public static RaviaComponent CreateDataGridFlipPreview() => new M5b2DataGridFlipPage();

    /// <summary>Builds the M5c.1 2D Slippy Map, GPX &amp; MapMarker showcase using deterministic offline procedural tiles.</summary>
    [RaviaPreview(Name = "M5c1Maps", Group = "M5c1", Viewports = ["phone", "tablet", "desktop"], Themes = ["dark"])]
    public static RaviaComponent CreateMapsPreview() => new M5c1MapsPage { UseOfflineTiles = true };

    /// <summary>Builds the M5d A2UI v1.0 generative UI showcase with offline embedded assets and custom [A2UiCatalogComponent].</summary>
    [RaviaPreview(Name = "M5dA2Ui", Group = "M5d", Viewports = ["phone", "tablet", "desktop"], Themes = ["dark"])]
    public static RaviaComponent CreateA2UiPreview() => new M5dA2UiPage();

    /// <summary>Builds the M6a.2 WYSIWYG <see cref="Ravia.RichText.RichTextEditor"/> showcase across phone, tablet, and desktop viewports.</summary>
    [RaviaPreview(Name = "M6a2RichText", Group = "M6a2", Viewports = ["phone", "tablet", "desktop"], Themes = ["dark"])]
    public static RaviaComponent CreateRichTextPreview() => new M6a2RichTextPage();

    /// <summary>Builds the M6c.1a Visual Polish, Accessibility, Foldables &amp; Hero showcase across phone, tablet, and desktop viewports.</summary>
    [RaviaPreview(Name = "M6c1aVisualPolish", Group = "M6c1a", Viewports = ["phone", "tablet", "desktop"], Themes = ["light", "dark"])]
    public static RaviaComponent CreateVisualPolishPreview() => new M6c1aVisualPolishPage();

    /// <summary>Builds the M6d.1 Text Editing Polish (Undo/Redo, &gt;2 KB Paste, UAX #29 Graphemes) &amp; <see cref="ErrorBoundary"/> showcase across phone, tablet, and desktop viewports.</summary>
    [RaviaPreview(Name = "M6d1TextAndError", Group = "M6d1", Viewports = ["phone", "tablet", "desktop"], Themes = ["light", "dark"])]
    public static RaviaComponent CreateTextAndErrorPreview() => new M6d1TextAndErrorPage();

    /// <summary>Builds the M7b.1 Compile-Time CLDR Plural/Select Localization &amp; ICU Formatting showcase across phone, tablet, and desktop viewports.</summary>
    [RaviaPreview(Name = "M7b1Localization", Group = "M7b1", Viewports = ["phone", "tablet", "desktop"], Themes = ["light", "dark"])]
    public static RaviaComponent CreateLocalizationPreview() => new M7b1LocalizationPage();

    /// <summary>Builds the M7b.2 Generics (@typeparam), Directives (@inherits, @ref, @bind:after/:event), 3-Arg KeyedEventTable &amp; Logical RTL showcase.</summary>
    [RaviaPreview(Name = "M7b2GenericsRtl", Group = "M7b2", Viewports = ["phone", "tablet", "desktop"], Themes = ["light", "dark"])]
    public static RaviaComponent CreateGenericsRtlPreview() => new M7b2GenericsRtlPage();

    /// <summary>Builds the M8a.1 Sliver Multi-Section Virtualized Scroll &amp; Core Form/Tab Controls showcase.</summary>
    [RaviaPreview(Name = "M8a1SliversControls", Group = "M8a1", Viewports = ["phone", "tablet", "desktop"], Themes = ["light", "dark"])]
    public static RaviaComponent CreateSliversControlsPreview() => new M8a1SliversAndControlsPage();

    /// <summary>Builds the M8a.2a Generic Pickers, Multi-Select Select, Chips/TagInput, Accordion, Virtualized TreeView, Drawer &amp; Nested Menu showcase.</summary>
    [RaviaPreview(Name = "M8a2aPickersTreesMenus", Group = "M8a2a", Viewports = ["phone", "tablet", "desktop"], Themes = ["light", "dark"])]
    public static RaviaComponent CreatePickersTreesMenusPreview() => new M8a2aPickersTreesMenusPage();

    /// <summary>Lists, viewers &amp; grid showcase page (M8a.2b: reorder, swipe, resizable split, color picker).</summary>
    [RaviaPreview(Name = "M8a2bInteractiveListsGrid", Group = "M8a2b", Viewports = ["phone", "tablet", "desktop"], Themes = ["light", "dark"])]
    public static RaviaComponent CreateInteractiveListsGridPreview() => new M8a2bInteractiveListsGridPage();

    /// <summary>Compile-time <c>@page</c> typed router, <c>Routes.*</c> builders &amp; query binding showcase (M11a.1).</summary>
    [RaviaPreview(Name = "M11a1TypedRoutes", Group = "M11a1", Viewports = ["phone", "tablet", "desktop"], Themes = ["light", "dark"])]
    public static RaviaComponent CreateTypedRoutesPreview() => new M11a1TypedRoutesPage();

    /// <summary>Declarative <see cref="Link"/>, <see cref="NavLink"/>, typed <see cref="RouteTarget"/> &amp; Universal Links showcase (M11a.2).</summary>
    [RaviaPreview(Name = "M11a2LinksAndUniversalLinks", Group = "M11a2", Viewports = ["phone", "tablet", "desktop"], Themes = ["light", "dark"])]
    public static RaviaComponent CreateLinksAndUniversalLinksPreview()
    {
        RouteRegistry routes = new RouteRegistry()
            .MapModule(new DemoRouteModule())
            .UseGeneratedRoutes();
        var nav = new NavigationController(routes, Routes.M11a2LinksAndUniversalLinksPage());
        return new NavHost { Controller = nav };
    }

    /// <summary>Opt-in <c>Ravia.Fx</c> procedural shaders, Liquid/Fluted <see cref="Ravia.Fx.GlassCard"/>, <see cref="Ravia.Fx.Shimmer"/>, and 2.5D <see cref="Ravia.Fx.LightScene"/> gallery (M13c).</summary>
    [RaviaPreview(Name = "M13FxAndLightGallery", Group = "M13", Viewports = ["phone", "tablet", "desktop"], Themes = ["light", "dark"])]
    public static RaviaComponent CreateM13FxAndLightGalleryPreview()
    {
        RouteRegistry routes = new RouteRegistry()
            .MapModule(new DemoRouteModule())
            .UseGeneratedRoutes();
        var nav = new NavigationController(routes, Routes.M13FxGalleryPage());
        return new NavHost { Controller = nav };
    }
}
