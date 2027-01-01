namespace Ravia.Tests;

/// <summary>Helpers of the <c>M4eAssetsThemeDiLocalizationTests</c> cases, used by more than one suite.</summary>
internal static class M4eAssetsThemeDiLocalizationTestsSupport
{
    internal sealed class MapServiceProvider(Dictionary<Type, object> services, IServiceProvider? fallback = null) : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            services.TryGetValue(serviceType, out object? val) ? val : fallback?.GetService(serviceType);
    }

    internal sealed class FakeScope(IServiceProvider services, Action onDispose) : IDisposable
    {
        private bool _disposed;
        public IServiceProvider Services { get; } = services;
        public bool IsDisposed => _disposed;

        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                onDispose();
            }
        }
    }

    internal sealed class ScopedCounterService
    {
        public string ScopeTag { get; init; } = string.Empty;
    }

    internal sealed class ScopedDescendant(ScopedCounterService svc) : RaviaComponent
    {
        public string DescendantTag { get; } = svc.ScopeTag;
        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.Text(Style.Default, "desc"u8);
        }
    }

    internal sealed class ScopedLeaf(ScopedCounterService svc) : RaviaComponent
    {
        public string ObservedTag { get; } = svc.ScopeTag;
        public string InjectedTag { get; private set; } = string.Empty;
        public ScopedDescendant? Descendant { get; private set; }

        protected override void InjectServices(IServiceProvider services)
        {
            InjectedTag = RaviaServiceLookup.GetRequired<ScopedCounterService>(services, typeof(ScopedLeaf)).ScopeTag;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenBox(Style.Default);
            _ = b.Text(Style.Default, $"{ObservedTag}");
            if (!b.TryGetChild(selfId, 1u, 1u, out ScopedDescendant? d, out ComponentId dId))
            {
                d = new ScopedDescendant(b.GetRequiredService<ScopedCounterService>(typeof(ScopedDescendant)));
                dId = b.MountChild(selfId, 1u, 1u, d);
            }

            Descendant = d;
            b.RenderChild(d, dId, paramsChanged: false);
            b.CloseBox();
        }
    }
}
