namespace Ravia;

public unsafe ref partial struct FrameBuilder
{
    internal readonly void RegisterView(ViewRoute route, ComponentId owner, uint node, uint key)
    {
        if (IsInteractionSuppressed || _state.ComponentHost is not ComponentHost host) return;
        if (!route.Owner.IsValid)
        {
            route.Next = host.Routes;
            host.Routes = route;
        }
        route.Owner = owner;
        route.Node = node;
        route.Frame = host.CurrentFrame;
        route.Key = key;
    }
}
