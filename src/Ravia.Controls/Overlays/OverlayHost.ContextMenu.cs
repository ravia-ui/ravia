namespace Ravia.Controls;

internal sealed class ContextMenuEntry
{
    private readonly TaskCompletionSource<string?> _tcs =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ContextMenuEntry(
        OverlayController owner,
        uint id,
        IReadOnlyList<RaviaMenuItem> items,
        float x,
        float y,
        RaviaCallbackDelegate<string> onSelect,
        RaviaCallbackDelegate onDismiss,
        RaviaCallbackDelegate onExitComplete)
    {
        Owner = owner;
        Id = id;
        Items = items;
        X = x;
        Y = y;
        SelectCallback = new RaviaCallback<string>(this, onSelect);
        DismissCallback = new RaviaCallback(this, onDismiss);
        ExitCallback = new RaviaCallback(this, onExitComplete);
    }

    public OverlayController Owner { get; }
    public uint Id { get; }
    public IReadOnlyList<RaviaMenuItem> Items { get; }
    public float X { get; }
    public float Y { get; }
    public RaviaCallback<string> SelectCallback { get; }
    public RaviaCallback DismissCallback { get; }
    public RaviaCallback ExitCallback { get; }
    public bool IsClosing { get; set; }
    public Task<string?> Task => _tcs.Task;

    public void TryComplete(string? selectedId) => _tcs.TrySetResult(selectedId);
}

public sealed partial class OverlayHost
{
    private void RenderContextMenu(scoped ref FrameBuilder b, ComponentId selfId, OverlayController controller)
    {
        controller.GetContextMenuSnapshot(out ContextMenuEntry? entry, out bool isClosing);
        if (entry is null)
        {
            return;
        }

        if (!b.TryGetChild(selfId, ContextMenuCallSiteId, entry.Id, out Menu? menu, out ComponentId menuId))
        {
            if (isClosing)
            {
                controller.ClearUnmountedContextMenu(entry);
                return;
            }

            menu = new Menu();
            menuId = b.MountChild(selfId, ContextMenuCallSiteId, entry.Id, menu);
        }

        bool isOpen = !isClosing;
        bool changed = false;

        if (menu.IsOpen != isOpen)
        {
            menu.IsOpen = isOpen;
            changed = true;
        }

        if (!ReferenceEquals(menu.Items, entry.Items))
        {
            menu.Items = entry.Items;
            changed = true;
        }

        if (!menu.AnchorX.HasValue || BitConverter.SingleToInt32Bits(menu.AnchorX.Value) != BitConverter.SingleToInt32Bits(entry.X))
        {
            menu.AnchorX = entry.X;
            changed = true;
        }

        if (!menu.AnchorY.HasValue || BitConverter.SingleToInt32Bits(menu.AnchorY.Value) != BitConverter.SingleToInt32Bits(entry.Y))
        {
            menu.AnchorY = entry.Y;
            changed = true;
        }

        if (menu.OnSelect != entry.SelectCallback)
        {
            menu.OnSelect = entry.SelectCallback;
            changed = true;
        }

        if (menu.OnDismiss != entry.DismissCallback)
        {
            menu.OnDismiss = entry.DismissCallback;
            changed = true;
        }

        if (menu.OnExitComplete != entry.ExitCallback)
        {
            menu.OnExitComplete = entry.ExitCallback;
            changed = true;
        }

        b.RenderChild(menu, menuId, paramsChanged: changed, forceRender: true);
    }
}
