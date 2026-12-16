namespace Ravia;

internal enum ViewAction { Down, Move, Up, Wheel, Exit, Cancel, Hold, Refresh, Pinch, PinchEnd }
internal struct ViewInput
{
    internal ViewAction Action;
    internal ViewRoute? WheelRoute;
    internal float ScreenX, ScreenY;
    internal bool Routed, PinchCancelled;
    internal float X, Y, Width, Height, Dx, Dy, Scale, WheelUsed;
    internal bool Touch, Secondary, Outside, Claim, Stop, PinchStart, Aborted;
    internal KeyModifiers Modifiers;
    internal double Time;
}

internal interface IViewLifetime
{
    void BeforeDetach();
}

internal interface IViewTarget
{
    bool Interactive { get; }
    bool Navigable { get; }
    void ResetInput();
}

// A mount owns one entry. No retained arena references or per-frame collection growth.
internal sealed class ViewRoute(IViewTarget target)
{
    internal readonly IViewTarget Target = target;
    internal ComponentId Owner;
    internal uint Key, Node, Frame;
    internal ViewRoute? Next;
    internal ViewInput Input;
    internal bool Sending;
    internal InteractionController? Controller;

    internal void Reset()
    {
        Controller?.Forget(this);
        Controller = null;
        Target.ResetInput();
    }
}

public sealed partial class ComponentHost
{
    internal ViewRoute? Routes;
    private void DropRoutes(uint owner = 0, bool prune = false, uint rollback = uint.MaxValue)
    {
        Exception? failure = null;
        ref ViewRoute? link = ref Routes;
        while (link is { } route)
        {
            if (prune ? route.Frame != CurrentFrame :
                rollback != uint.MaxValue ? route.Frame == CurrentFrame && route.Node >= rollback :
                owner == 0 || route.Owner.Value == owner)
            {
                link = route.Next;
                route.Next = null;
                route.Owner = default;
                try { route.Reset(); }
                catch (Exception ex) { failure ??= ex; }
            }
            else link = ref route.Next;
        }
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }
}
