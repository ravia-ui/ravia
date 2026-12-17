using System.Runtime.CompilerServices;

namespace Ravia.Maps;

internal static class MapsModuleInit
{
    // Registers zero-boxing by-ref equality for MapViewportSnapshot once on assembly load so
    // CascadingValue<MapViewportSnapshot> never falls back to EqualityComparer<T>.Default on Mono WASM.
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void RegisterFastParameterComparers()
    {
        RaviaParameterComparer.RegisterFastEquality<MapViewportSnapshot>(static (in MapViewportSnapshot l, in MapViewportSnapshot r) =>
            l.Equals(r));
        RaviaParameterComparer.RegisterFastEquality<MapViewportSnapshot?>(static (in MapViewportSnapshot? l, in MapViewportSnapshot? r) =>
            l.HasValue == r.HasValue && (!l.HasValue || l.GetValueOrDefault().Equals(r.GetValueOrDefault())));
    }
}
