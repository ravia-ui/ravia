using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Ravia.Navigation;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests.LaneBW4;

public enum LaneBW4DetailMode
{
    Summary = 0,
    Edit = 1,
    Audit = 2,
}

public interface ILaneBW4CtorService
{
    string Tag { get; }
}

public interface ILaneBW4GreetingService
{
    string Greeting { get; }
}

public sealed class LaneBW4CtorService : ILaneBW4CtorService
{
    public string Tag => "ctor-ok";
}

public sealed class LaneBW4GreetingService : ILaneBW4GreetingService
{
    public string Greeting => "inject-ok";
}

public readonly record struct LaneBW4Code(int Number) : ISpanParsable<LaneBW4Code>, IFormattable
{
    public static LaneBW4Code Parse(ReadOnlySpan<char> s, IFormatProvider? provider) =>
        TryParse(s, provider, out LaneBW4Code v) ? v : throw new FormatException();

    public static LaneBW4Code Parse(string s, IFormatProvider? provider) => Parse(s.AsSpan(), provider);

    public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, [MaybeNullWhen(false)] out LaneBW4Code result)
    {
        if (s.Length >= 3 && s[0] == 'C' && s[1] == '-' &&
            int.TryParse(s[2..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
        {
            result = new LaneBW4Code(n);
            return true;
        }

        result = default;
        return false;
    }

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, [MaybeNullWhen(false)] out LaneBW4Code result) =>
        TryParse(s.AsSpan(), provider, out result);

    public string ToString(string? format, IFormatProvider? formatProvider) =>
        string.Create(CultureInfo.InvariantCulture, $"C-{Number}");

    public override string ToString() => ToString(null, CultureInfo.InvariantCulture);
}

internal sealed class SimpleDictServiceProvider : IServiceProvider
{
    private readonly Dictionary<Type, object> _map = new();
    public void Add<T>(T instance) where T : notnull => _map[typeof(T)] = instance;
    public object? GetService(Type serviceType) => _map.TryGetValue(serviceType, out object? v) ? v : null;
}

public sealed class LaneBW4TypedRouterTests
{
    [Fact]
    public async Task EndToEnd_GeneratedRouteModule_BindsAllTypesNullableDiAndParentFallback()
    {
        RouteRegistry registry = new RouteRegistry().UseGeneratedRoutes();

        var sp = new SimpleDictServiceProvider();
        sp.Add<ILaneBW4CtorService>(new LaneBW4CtorService());
        sp.Add<ILaneBW4GreetingService>(new LaneBW4GreetingService());

        Guid revId = new("11111111-2222-3333-4444-555555555555");
        string indexUrl = Ravia.Rendering.Tests.Routes.LaneBW4IndexPage();
        Assert.Equal("/w4-index", indexUrl);

        string detailUrl = Ravia.Rendering.Tests.Routes.LaneBW4DetailPage(
            noteId: 42,
            revisionId: revId,
            tag: "a & b",
            mode: LaneBW4DetailMode.Edit,
            highlight: true,
            price: 19.95m,
            code: new LaneBW4Code(77));

        Assert.Equal(
            "/w4-detail/42/rev/11111111-2222-3333-4444-555555555555?code=C-77&highlight=true&mode=Edit&price=19.95&tag=a%20%26%20b",
            detailUrl);

        // Verify case-insensitive query keys (e.g. MODE=audit&HIGHLIGHT=true) & full DI + NavHost + ShellNavigationController.
        var branches = new[]
        {
            new ShellBranch("other", "/w4-index"),
            new ShellBranch("w4-branch", "/w4-index"),
        };
        using var shell = new ShellNavigationController(registry, branches, initialBranchIndex: 0);
        string mixedCaseDeepLink = "/w4-detail/42/rev/11111111-2222-3333-4444-555555555555?TAG=hello%20world&MODE=audit&HIGHLIGHT=true&PRICE=12.50&CODE=C-88";
        bool routed = await shell.NavigateDeepLinkAsync(mixedCaseDeepLink, NavTransitionKind.None);
        Assert.True(routed);
        Assert.Equal("w4-branch", shell.ActiveBranch.Id);

        using RaviaTestHost<NavHost> host = RaviaTestHost.Create(
            new NavHost { Controller = shell.ActiveController },
            new RaviaTestHostOptions
            {
                LogicalWidth = 1024f,
                LogicalHeight = 680f,
                Services = sp,
            });
        _ = host.Pump();

        Assert.NotNull(await host.FindByTextAsync("Note=42|Mode=Audit|Rev=True"));
        Assert.NotNull(await host.FindByTextAsync("Ctor=ctor-ok|Inject=inject-ok|Flag=True|Price=12.50|Code=88|Q=hello world"));

        // Verify ParentPath back fallback when deep-linked directly at stack depth 1.
        shell.ActiveController.ResetTo(detailUrl, NavTransitionKind.None);
        Assert.Equal(1, shell.ActiveController.Depth);
        Assert.True(shell.ActiveController.CanNavigateBack);
        Assert.True(shell.ActiveController.NavigateBack());
        Assert.Equal("/w4-index", shell.ActiveController.CurrentPath);

        // Verify graceful fallback (no unhandled FormatException) on malformed deep link.
        shell.ActiveController.Push("/w4-detail/not-an-int?mode=InvalidEnum&highlight=nope&price=bad&code=BAD", NavTransitionKind.None);
        _ = host.Pump();
        Assert.NotNull(await host.FindByTextAsync("Note=0|Mode=Summary|Rev=False"));
        Assert.NotNull(await host.FindByTextAsync("Ctor=ctor-ok|Inject=inject-ok|Flag=False|Price=-1|Code=-1|Q=none"));
    }

    [Fact]
    public void EndToEnd_MountedPageRoute_SteadyStateRenderAndParamLookup_AllocatesZeroBytes()
    {
        RouteRegistry registry = new RouteRegistry().UseGeneratedRoutes();
        var sp = new SimpleDictServiceProvider();
        sp.Add<ILaneBW4CtorService>(new LaneBW4CtorService());
        sp.Add<ILaneBW4GreetingService>(new LaneBW4GreetingService());

        string detailUrl = Ravia.Rendering.Tests.Routes.LaneBW4DetailPage(
            noteId: 7,
            tag: "fast",
            mode: LaneBW4DetailMode.Edit,
            highlight: true,
            price: 9.5m,
            code: new LaneBW4Code(3));

        using var nav = new NavigationController(registry, detailUrl);
        using RaviaTestHost<NavHost> host = RaviaTestHost.Create(
            new NavHost { Controller = nav },
            new RaviaTestHostOptions
            {
                LogicalWidth = 1024f,
                LogicalHeight = 680f,
                Services = sp,
            });

        // Verify 0 B GC across steady-state NavHost + mounted @page renders (both index & detail pages).
        host.AssertSteadyStateZeroGc(warmupFrames: 4, measuredFrames: 20, label: "MountedDetailPageRoute");

        nav.ResetTo(Ravia.Rendering.Tests.Routes.LaneBW4IndexPage(), NavTransitionKind.None);
        host.AssertSteadyStateZeroGc(warmupFrames: 4, measuredFrames: 20, label: "MountedIndexPageRoute");

        // Also verify 0 B GC on parameterless Routes.*() + RouteParams.TryGetString lookup.
        RouteParams currentParams = nav.CurrentParams;
        for (int w = 0; w < 4; w++)
        {
            _ = Ravia.Rendering.Tests.Routes.LaneBW4IndexPage();
            _ = currentParams.TryGetString("NoteId", out string _);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int m = 0; m < 100; m++)
        {
            _ = Ravia.Rendering.Tests.Routes.LaneBW4IndexPage();
            _ = currentParams.TryGetString("NoteId", out string _);
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }
}
