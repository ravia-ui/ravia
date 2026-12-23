using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia.Host.MacOS.Bridge;

/// <summary>
/// Strictly lazy macOS <c>NSStatusItem</c> implementation of <see cref="ITrayIcon"/>.
/// Allocates zero status-bar objects until <see cref="SetState"/> (with <c>IsVisible == true</c>)
/// or <see cref="SetMenu"/> is explicitly invoked.
/// </summary>
internal sealed unsafe class MacOsTrayIcon : ITrayIcon
{
    private const double NsVariableStatusItemLength = -1.0;
    private const long TrayClickTag = -2;

    private readonly IBridgeHostContext _context;
    private readonly Dictionary<long, MenuItem> _tagMap = new();
    private nint _statusItem;
    private nint _menu;
    private nint _actionTarget;
    private long _nextTag;
    private bool _visible;
    private int _disposed;

    public MacOsTrayIcon(IBridgeHostContext context)
    {
        _context = context;
    }

    public bool IsSupported => OperatingSystem.IsMacOS() && _context.ApplicationHandle != 0;

    public bool IsVisible => Volatile.Read(ref _disposed) == 0 && _visible;

    public event Action? Clicked;

    public event Action<string>? MenuItemInvoked;

    public void SetState(in TrayIconState state)
    {
        if (!IsSupported || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        TrayIconState captured = state;
        if (_context.IsMainThread)
        {
            ApplyStateOnMainThread(in captured);
        }
        else
        {
            _ = _context.TryPostMainThreadAction(() =>
            {
                if (Volatile.Read(ref _disposed) == 0)
                {
                    ApplyStateOnMainThread(in captured);
                }
            });
        }
    }

    public void SetMenu(IReadOnlyList<MenuItem>? items)
    {
        if (!IsSupported || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (_context.IsMainThread)
        {
            ApplyMenuOnMainThread(items);
        }
        else
        {
            _ = _context.TryPostMainThreadAction(() =>
            {
                if (Volatile.Read(ref _disposed) == 0)
                {
                    ApplyMenuOnMainThread(items);
                }
            });
        }
    }

    public void Hide()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (_context.IsMainThread)
        {
            RemoveStatusItemOnMainThread();
        }
        else
        {
            _ = _context.TryPostMainThreadAction(RemoveStatusItemOnMainThread);
        }
    }

    [ExcludeFromCodeCoverage]
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (_context.IsMainThread)
        {
            DisposeOnMainThread();
        }
        else
        {
            _ = _context.TryPostMainThreadAction(DisposeOnMainThread);
        }
    }

    [ExcludeFromCodeCoverage]
    private void ApplyStateOnMainThread(in TrayIconState state)
    {
        if (!state.IsVisible)
        {
            RemoveStatusItemOnMainThread();
            return;
        }

        EnsureStatusItemOnMainThread();
        if (_statusItem == 0)
        {
            return;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint button = ObjCRuntime.MsgSend_IntPtr(_statusItem, ObjCRuntime.RegisterSelector("button"));
            if (button == 0)
            {
                return;
            }

            ObjCRuntime.MsgSend_Void_IntPtr(
                button,
                ObjCRuntime.RegisterSelector("setTitle:"),
                ObjCRuntime.CreateNSString(state.Title ?? string.Empty));
            ObjCRuntime.MsgSend_Void_IntPtr(
                button,
                ObjCRuntime.RegisterSelector("setToolTip:"),
                ObjCRuntime.CreateNSString(state.Tooltip ?? string.Empty));

            if (!state.IconPngBytes.IsEmpty)
            {
                ReadOnlySpan<byte> png = state.IconPngBytes.Span;
                fixed (byte* ptr = png)
                {
                    nint nsData = ObjCRuntime.MsgSend_IntPtr_Bytes_Nuint(
                        ObjCRuntime.GetClass("NSData"),
                        ObjCRuntime.RegisterSelector("dataWithBytes:length:"),
                        ptr,
                        (nuint)png.Length);
                    if (nsData != 0)
                    {
                        nint imgAlloc = ObjCRuntime.MsgSend_IntPtr(
                            ObjCRuntime.GetClass("NSImage"),
                            ObjCRuntime.RegisterSelector("alloc"));
                        nint nsImage = ObjCRuntime.MsgSend_IntPtr_IntPtr(
                            imgAlloc,
                            ObjCRuntime.RegisterSelector("initWithData:"),
                            nsData);
                        if (nsImage != 0)
                        {
                            ObjCRuntime.MsgSend_Void_CGSize(
                                nsImage,
                                ObjCRuntime.RegisterSelector("setSize:"),
                                new ObjCRuntime.CGSize(18.0, 18.0));
                            ObjCRuntime.MsgSend_Void_Bool(
                                nsImage,
                                ObjCRuntime.RegisterSelector("setTemplate:"),
                                state.IsTemplateImage);
                            ObjCRuntime.MsgSend_Void_IntPtr(
                                button,
                                ObjCRuntime.RegisterSelector("setImage:"),
                                nsImage);
                            ObjCRuntime.MsgSend_Void(nsImage, ObjCRuntime.RegisterSelector("release"));
                        }
                    }
                }
            }
            else
            {
                ObjCRuntime.MsgSend_Void_IntPtr(button, ObjCRuntime.RegisterSelector("setImage:"), 0);
            }

            _visible = true;
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [ExcludeFromCodeCoverage]
    private void ApplyMenuOnMainThread(IReadOnlyList<MenuItem>? items)
    {
        if (items is null || items.Count == 0)
        {
            _tagMap.Clear();
            nint pool = ObjCRuntime.AutoreleasePoolPush();
            try
            {
                if (_statusItem != 0)
                {
                    ObjCRuntime.MsgSend_Void_IntPtr(_statusItem, ObjCRuntime.RegisterSelector("setMenu:"), 0);
                    WireButtonClickTargetOnMainThread();
                }

                if (_menu != 0)
                {
                    ObjCRuntime.MsgSend_Void(_menu, ObjCRuntime.RegisterSelector("release"));
                    _menu = 0;
                }
            }
            finally
            {
                ObjCRuntime.AutoreleasePoolPop(pool);
            }

            return;
        }

        EnsureStatusItemOnMainThread();
        if (_statusItem == 0)
        {
            return;
        }

        nint pool2 = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            _tagMap.Clear();
            _nextTag = 0;
            nint newMenu = MacOsMenuBuilder.BuildRetainedMenu(
                string.Empty,
                items,
                _actionTarget,
                _tagMap,
                ref _nextTag);
            if (newMenu == 0)
            {
                return;
            }

            ObjCRuntime.MsgSend_Void_IntPtr(_statusItem, ObjCRuntime.RegisterSelector("setMenu:"), newMenu);
            if (_menu != 0)
            {
                ObjCRuntime.MsgSend_Void(_menu, ObjCRuntime.RegisterSelector("release"));
            }

            _menu = newMenu;
            _visible = true;
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool2);
        }
    }

    [ExcludeFromCodeCoverage]
    private void EnsureStatusItemOnMainThread()
    {
        if (_statusItem != 0)
        {
            return;
        }

        ObjCRuntime.EnsureFrameworksLoaded();
        if (_actionTarget == 0)
        {
            _actionTarget = MacOsMenuBuilder.CreateActionTarget(HandleSenderOnMainThread);
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint statusBar = ObjCRuntime.MsgSend_IntPtr(
                ObjCRuntime.GetClass("NSStatusBar"),
                ObjCRuntime.RegisterSelector("systemStatusBar"));
            if (statusBar == 0)
            {
                return;
            }

            nint item = ObjCRuntime.MsgSend_IntPtr_Double(
                statusBar,
                ObjCRuntime.RegisterSelector("statusItemWithLength:"),
                NsVariableStatusItemLength);
            if (item != 0)
            {
                _statusItem = ObjCRuntime.MsgSend_IntPtr(item, ObjCRuntime.RegisterSelector("retain"));
                if (_menu != 0)
                {
                    ObjCRuntime.MsgSend_Void_IntPtr(_statusItem, ObjCRuntime.RegisterSelector("setMenu:"), _menu);
                }
                else
                {
                    WireButtonClickTargetOnMainThread();
                }
            }
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [ExcludeFromCodeCoverage]
    private void WireButtonClickTargetOnMainThread()
    {
        if (_statusItem == 0 || _actionTarget == 0)
        {
            return;
        }

        nint button = ObjCRuntime.MsgSend_IntPtr(_statusItem, ObjCRuntime.RegisterSelector("button"));
        if (button != 0)
        {
            ObjCRuntime.MsgSend_Void_IntPtr(button, ObjCRuntime.RegisterSelector("setTarget:"), _actionTarget);
            ObjCRuntime.MsgSend_Void_IntPtr(button, ObjCRuntime.RegisterSelector("setAction:"), ObjCRuntime.RegisterSelector("onMenuItem:"));
            ObjCRuntime.MsgSend_Void_Nint(button, ObjCRuntime.RegisterSelector("setTag:"), (nint)TrayClickTag);
        }
    }

    [ExcludeFromCodeCoverage]
    private void RemoveStatusItemOnMainThread()
    {
        _visible = false;
        if (_statusItem == 0)
        {
            return;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint statusBar = ObjCRuntime.MsgSend_IntPtr(
                ObjCRuntime.GetClass("NSStatusBar"),
                ObjCRuntime.RegisterSelector("systemStatusBar"));
            if (statusBar != 0)
            {
                ObjCRuntime.MsgSend_Void_IntPtr(statusBar, ObjCRuntime.RegisterSelector("removeStatusItem:"), _statusItem);
            }

            ObjCRuntime.MsgSend_Void(_statusItem, ObjCRuntime.RegisterSelector("release"));
            _statusItem = 0;
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [ExcludeFromCodeCoverage]
    private void HandleSenderOnMainThread(nint sender)
    {
        if (sender == 0 || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        long tag = ObjCRuntime.MsgSend_Nint(sender, ObjCRuntime.RegisterSelector("tag"));
        if (tag == TrayClickTag)
        {
            Clicked?.Invoke();
            return;
        }

        if (_tagMap.TryGetValue(tag, out MenuItem? item) && item.IsEnabled)
        {
            item.OnClick?.Invoke();
            MenuItemInvoked?.Invoke(item.Id);
        }
    }

    [ExcludeFromCodeCoverage]
    private void DisposeOnMainThread()
    {
        RemoveStatusItemOnMainThread();
        _tagMap.Clear();
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            if (_menu != 0)
            {
                ObjCRuntime.MsgSend_Void(_menu, ObjCRuntime.RegisterSelector("release"));
                _menu = 0;
            }
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }

        if (_actionTarget != 0)
        {
            MacOsMenuBuilder.ReleaseActionTarget(_actionTarget);
            _actionTarget = 0;
        }
    }
}
