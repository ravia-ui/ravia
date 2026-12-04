using Ravia.Host;
using Ravia.Navigation;

namespace Ravia.Learn.Snippets;

/// <summary>Compile-checked M4e snippets demonstrating Constructor DI, [RaviaScoped], RaviaLocalization, custom ThemePalettes, and cross-package icons.</summary>
public static class M4eEcosystemSnippets
{
    public interface IClockService
    {
        string FormatNow();
    }

    public sealed class SystemClockService : IClockService
    {
        public string FormatNow() => "12:00 UTC";
    }

    public sealed class SimpleServiceProvider : IServiceProvider
    {
        private readonly Dictionary<Type, object> _singletons = new();

        public SimpleServiceProvider Add<T>(T instance)
            where T : notnull
        {
            _singletons[typeof(T)] = instance;
            return this;
        }

        public object? GetService(Type serviceType) =>
            _singletons.TryGetValue(serviceType, out object? val) ? val : null;
    }

    [RaviaScoped]
    public sealed class ScopedClockPanel(IClockService clock, ILocalization? l10n = null) : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            string title = l10n?["clock.title"] ?? "Clock";
            _ = b.Text(Style.Default, $"{title}: {clock.FormatNow()}");
        }
    }

    public static ComponentScene<ScopedClockPanel> BuildAppScene()
    {
        var loc = new RaviaLocalization("en")
            .AddCulture("en", new()
            {
                ["clock.title"] = "Current Time",
            })
            .AddCulture("pl", new()
            {
                ["clock.title"] = "Aktualny czas",
            });

        var clock = new SystemClockService();
        IServiceProvider services = new SimpleServiceProvider()
            .Add<IClockService>(clock);

        var routes = new RouteRegistry()
            .Map("/clock", (_, sp) => new ScopedClockPanel(
                RaviaServiceLookup.GetRequired<IClockService>(sp, typeof(ScopedClockPanel)),
                RaviaServiceLookup.GetOptional<ILocalization>(sp)));

        _ = routes.CanMatch("/clock");

        var root = new ScopedClockPanel(clock, loc);
        return new ComponentScene<ScopedClockPanel>(
            root,
            services: services,
            localization: loc,
            lightPalette: ThemePalettes.Light,
            darkPalette: ThemePalettes.Dark,
            initialDarkTheme: true);
    }
}
