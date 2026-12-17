using System.Runtime.CompilerServices;

namespace Ravia.Navigation;

internal static class NavigationModuleInit
{
    // Registers zero-boxing by-ref equality for RouteTarget once on assembly load so default(RouteTarget)
    // is covered without adding a .cctor guard to hot RouteTarget struct operations on Mono WASM / NativeAOT.
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void RegisterFastParameterComparers()
    {
        RaviaParameterComparer.RegisterFastEquality<RouteTarget>(
            static (in RouteTarget left, in RouteTarget right) => left.Equals(right));
        RaviaParameterComparer.RegisterFastEquality<RouteTarget?>(
            static (in RouteTarget? left, in RouteTarget? right) =>
                left.HasValue == right.HasValue &&
                (!left.HasValue || left.GetValueOrDefault().Equals(right.GetValueOrDefault())));
    }
}
