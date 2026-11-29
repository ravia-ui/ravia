using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia.Host.MacOS.Bridge;

/// <summary>
/// NativeAOT-safe macOS <c>NSApplication.mainMenu</c> implementation of <see cref="IMenuBar"/>.
/// Automatically synthesizes the required macOS Application menu at index <c>0</c>
/// (with <c>Quit Cmd+Q</c> wired to <see cref="IBridgeHostContext.RequestClose"/>) ahead of caller-supplied sections.
/// </summary>
internal sealed class MacOsMenuBar : IMenuBar, IDisposable
{
    private const long QuitMenuItemTag = -1;

    private readonly IBridgeHostContext _context;
    private readonly Dictionary<long, MenuItem> _tagMap = new();
    private nint _actionTarget;
    private nint _currentMainMenu;
    private long _nextTag;
    private int _disposed;

    public MacOsMenuBar(IBridgeHostContext context)
    {
        _context = context;
    }

    public bool IsSupported => OperatingSystem.IsMacOS() && _context.ApplicationHandle != 0;

    public event Action<string>? ItemInvoked;

    public void SetMenus(IReadOnlyList<MenuSection> sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
        if (!IsSupported || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (_context.IsMainThread)
        {
            ApplyMenusOnMainThread(sections);
        }
        else
        {
            _ = _context.TryPostMainThreadAction(() =>
            {
                if (Volatile.Read(ref _disposed) == 0)
                {
                    ApplyMenusOnMainThread(sections);
                }
            });
        }
    }

    public void Clear() => SetMenus(Array.Empty<MenuSection>());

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
    private void ApplyMenusOnMainThread(IReadOnlyList<MenuSection> sections)
    {
        ObjCRuntime.EnsureFrameworksLoaded();
        if (_actionTarget == 0)
        {
            _actionTarget = MacOsMenuBuilder.CreateActionTarget(HandleSenderOnMainThread);
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            _tagMap.Clear();
            _nextTag = 0;

            nint menuCls = ObjCRuntime.GetClass("NSMenu");
            nint itemCls = ObjCRuntime.GetClass("NSMenuItem");
            nint selAlloc = ObjCRuntime.RegisterSelector("alloc");
            nint selInitTitle = ObjCRuntime.RegisterSelector("initWithTitle:");
            nint selInitItem = ObjCRuntime.RegisterSelector("initWithTitle:action:keyEquivalent:");
            nint selAddItem = ObjCRuntime.RegisterSelector("addItem:");
            nint selSetSubmenu = ObjCRuntime.RegisterSelector("setSubmenu:");
            nint selSetTarget = ObjCRuntime.RegisterSelector("setTarget:");
            nint selSetTag = ObjCRuntime.RegisterSelector("setTag:");
            nint selSetModMask = ObjCRuntime.RegisterSelector("setKeyEquivalentModifierMask:");
            nint selRelease = ObjCRuntime.RegisterSelector("release");
            nint selAction = ObjCRuntime.RegisterSelector("onMenuItem:");

            nint mainMenu = ObjCRuntime.MsgSend_IntPtr_IntPtr(
                ObjCRuntime.MsgSend_IntPtr(menuCls, selAlloc),
                selInitTitle,
                ObjCRuntime.CreateNSString(string.Empty));
            if (mainMenu == 0)
            {
                return;
            }

            // Index 0 on macOS is ALWAYS the bold Application menu.
            string appName = string.IsNullOrWhiteSpace(_context.ApplicationTitle) ? "Ravia App" : _context.ApplicationTitle;
            nint appTopItem = ObjCRuntime.MsgSend_IntPtr_IntPtr_IntPtr_IntPtr(
                ObjCRuntime.MsgSend_IntPtr(itemCls, selAlloc),
                selInitItem,
                ObjCRuntime.CreateNSString(appName),
                0,
                ObjCRuntime.CreateNSString(string.Empty));
            nint appSubMenu = ObjCRuntime.MsgSend_IntPtr_IntPtr(
                ObjCRuntime.MsgSend_IntPtr(menuCls, selAlloc),
                selInitTitle,
                ObjCRuntime.CreateNSString(appName));

            nint quitItem = ObjCRuntime.MsgSend_IntPtr_IntPtr_IntPtr_IntPtr(
                ObjCRuntime.MsgSend_IntPtr(itemCls, selAlloc),
                selInitItem,
                ObjCRuntime.CreateNSString($"Quit {appName}"),
                selAction,
                ObjCRuntime.CreateNSString("q"));
            if (quitItem != 0)
            {
                if (appSubMenu != 0)
                {
                    ObjCRuntime.MsgSend_Void_IntPtr(quitItem, selSetTarget, _actionTarget);
                    ObjCRuntime.MsgSend_Void_Nint(quitItem, selSetTag, (nint)QuitMenuItemTag);
                    ObjCRuntime.MsgSend_Void_Ulong(quitItem, selSetModMask, MacOsMenuBuilder.NsEventModifierFlagCommand);
                    ObjCRuntime.MsgSend_Void_IntPtr(appSubMenu, selAddItem, quitItem);
                }

                ObjCRuntime.MsgSend_Void(quitItem, selRelease);
            }

            if (appTopItem != 0 && appSubMenu != 0)
            {
                ObjCRuntime.MsgSend_Void_IntPtr(appTopItem, selSetSubmenu, appSubMenu);
                ObjCRuntime.MsgSend_Void_IntPtr(mainMenu, selAddItem, appTopItem);
            }

            if (appSubMenu != 0)
            {
                ObjCRuntime.MsgSend_Void(appSubMenu, selRelease);
            }

            if (appTopItem != 0)
            {
                ObjCRuntime.MsgSend_Void(appTopItem, selRelease);
            }

            // Append caller-supplied MenuSections starting at index 1 (e.g., File, Edit, View).
            for (int i = 0; i < sections.Count; i++)
            {
                MenuSection section = sections[i];
                nint sectionItem = ObjCRuntime.MsgSend_IntPtr_IntPtr_IntPtr_IntPtr(
                    ObjCRuntime.MsgSend_IntPtr(itemCls, selAlloc),
                    selInitItem,
                    ObjCRuntime.CreateNSString(section.Title),
                    0,
                    ObjCRuntime.CreateNSString(string.Empty));
                if (sectionItem == 0)
                {
                    continue;
                }

                nint subMenu = MacOsMenuBuilder.BuildRetainedMenu(
                    section.Title,
                    section.Items,
                    _actionTarget,
                    _tagMap,
                    ref _nextTag);
                if (subMenu != 0)
                {
                    ObjCRuntime.MsgSend_Void_IntPtr(sectionItem, selSetSubmenu, subMenu);
                    ObjCRuntime.MsgSend_Void(subMenu, selRelease);
                }

                ObjCRuntime.MsgSend_Void_IntPtr(mainMenu, selAddItem, sectionItem);
                ObjCRuntime.MsgSend_Void(sectionItem, selRelease);
            }

            ObjCRuntime.MsgSend_Void_IntPtr(
                _context.ApplicationHandle,
                ObjCRuntime.RegisterSelector("setMainMenu:"),
                mainMenu);

            if (_currentMainMenu != 0)
            {
                ObjCRuntime.MsgSend_Void(_currentMainMenu, selRelease);
            }

            _currentMainMenu = mainMenu;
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
        if (tag == QuitMenuItemTag)
        {
            _context.RequestClose();
            return;
        }

        if (_tagMap.TryGetValue(tag, out MenuItem? item) && item.IsEnabled)
        {
            item.OnClick?.Invoke();
            ItemInvoked?.Invoke(item.Id);
        }
    }

    [ExcludeFromCodeCoverage]
    private void DisposeOnMainThread()
    {
        _tagMap.Clear();
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            if (_currentMainMenu != 0)
            {
                if (_context.ApplicationHandle != 0)
                {
                    ObjCRuntime.MsgSend_Void_IntPtr(
                        _context.ApplicationHandle,
                        ObjCRuntime.RegisterSelector("setMainMenu:"),
                        0);
                }

                ObjCRuntime.MsgSend_Void(_currentMainMenu, ObjCRuntime.RegisterSelector("release"));
                _currentMainMenu = 0;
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
