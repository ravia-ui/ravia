using Ravia.Host;
using Ravia.Testing;

namespace Ravia.Tests;

public sealed partial class LaneCW3bDataGridV2Tests
{
    internal static RaviaTestHost<GridV2Scene> CreateHost(GridV2Scene scene, float width = 640f, float height = 400f)
    {
        RaviaTestHost<GridV2Scene> host = RaviaTestHost.Create(scene, new RaviaTestHostOptions { LogicalWidth = width, LogicalHeight = height });
        _ = host.PumpAndSettle();
        _ = host.PumpAndSettle();
        return host;
    }

    internal static void Click(RaviaTestHost<GridV2Scene> host, float x, float y, KeyModifiers mods = KeyModifiers.None)
    {
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, x, y, PointerButton.None, mods));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary, mods));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary, mods));
        _ = host.PumpAndSettle();
    }
}
