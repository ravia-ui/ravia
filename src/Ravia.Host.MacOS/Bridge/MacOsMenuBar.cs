using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia.Host.MacOS.Bridge;

/// <summary>
/// Pure-C# descriptor for an item inside the default macOS index-0 Application menu.
/// </summary>
internal readonly record struct MacOsDefaultAppMenuItemSpec(
    string Title,
    string SelectorName,
    string KeyEquivalent,
    ulong ModifierMask,
    bool IsSeparator,
    bool IsQuitAction);

/// <summary>
/// NativeAOT-safe macOS <c>NSApplication.mainMenu</c> implementation of <see cref="IMenuBar"/>.
/// Automatically synthesizes the required macOS Application menu at index <c>0</c>
/// (with <c>Hide</c>, <c>Hide Others</c>, <c>Show All</c>, and <c>Quit Cmd+Q</c> wired to
/// <see cref="IBridgeHostContext.RequestClose"/>) ahead of caller-supplied sections.
/// </summary>
internal sealed class MacOsMenuBar : IMenuBar, IDisposable
{
    internal const long QuitMenuItemTag = -1;

    /// <summary>
    /// Builds the standard macOS index-0 Application menu specification for <paramref name="appTitle"/>
    /// (falling back to <c>"Ravia App"</c> when blank).
    /// </summary>
    internal static MacOsDefaultAppMenuItemSpec[] BuildDefaultAppMenuSpec(string? appTitle)
    {
        string appName = string.IsNullOrWhiteSpace(appTitle) ? "Ravia App" : appTitle.Trim();
        return
        [
            new MacOsDefaultAppMenuItemSpec(
                $"Hide {appName}",
                "hide:",
                "h",
                MacOsMenuBuilder.NsEventModifierFlagCommand,
                IsSeparator: false,
                IsQuitAction: false),
            new MacOsDefaultAppMenuItemSpec(
                "Hide Others",
                "hideOtherApplications:",
                "h",
                MacOsMenuBuilder.NsEventModifierFlagCommand | MacOsMenuBuilder.NsEventModifierFlagOption,
                IsSeparator: false,
                IsQuitAction: false),
            new MacOsDefaultAppMenuItemSpec(
                "Show All",
                "unhideAllApplications:",
                string.Empty,
                0UL,
                IsSeparator: false,
                IsQuitAction: false),
            new MacOsDefaultAppMenuItemSpec(
                string.Empty,
                string.Empty,
                string.Empty,
                0UL,
                IsSeparator: true,
                IsQuitAction: false),
            new MacOsDefaultAppMenuItemSpec(
                $"Quit {appName}",
                "onMenuItem:",
                "q",
                MacOsMenuBuilder.NsEventModifierFlagCommand,
                IsSeparator: false,
                IsQuitAction: true),
        ];
    }

    /// <summary>
    /// Allocates a retained <c>NSMenuItem</c> hosting the standard macOS Application submenu
    /// (<c>Hide</c>, <c>Hide Others</c>, <c>Show All</c>, separator, <c>Quit Cmd+Q</c>).
    /// Caller owns the returned <c>+1</c> retain count.
    /// </summary>
    [ExcludeFromCodeCoverage]
    internal static nint CreateRetainedApplicationMenuItem(
        string? appTitle,
        nint nsApp,
        nint quitTarget,
        long quitTag)
    {
        string appName = string.IsNullOrWhiteSpace(appTitle) ? "Ravia App" : appTitle.Trim();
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
        nint selSeparatorItem = ObjCRuntime.RegisterSelector("separatorItem");
        nint selRelease = ObjCRuntime.RegisterSelector("release");

        nint appTopItem = ObjCRuntime.MsgSend_IntPtr_IntPtr_IntPtr_IntPtr(
            ObjCRuntime.MsgSend_IntPtr(itemCls, selAlloc),
            selInitItem,
            ObjCRuntime.CreateNSString(appName),
            0,
            ObjCRuntime.CreateNSString(string.Empty));
        if (appTopItem == 0)
        {
            return 0;
        }

        nint appSubMenu = ObjCRuntime.MsgSend_IntPtr_IntPtr(
            ObjCRuntime.MsgSend_IntPtr(menuCls, selAlloc),
            selInitTitle,
            ObjCRuntime.CreateNSString(appName));
        if (appSubMenu == 0)
        {
            ObjCRuntime.MsgSend_Void(appTopItem, selRelease);
            return 0;
        }

        MacOsDefaultAppMenuItemSpec[] specs = BuildDefaultAppMenuSpec(appName);
        for (int i = 0; i < specs.Length; i++)
        {
            MacOsDefaultAppMenuItemSpec spec = specs[i];
            if (spec.IsSeparator)
            {
                // `[NSMenuItem separatorItem]` returns an autoreleased (+0) instance — never release it.
                nint sep = ObjCRuntime.MsgSend_IntPtr(itemCls, selSeparatorItem);
                if (sep != 0)
                {
                    ObjCRuntime.MsgSend_Void_IntPtr(appSubMenu, selAddItem, sep);
                }

                continue;
            }

            nint sel = ObjCRuntime.RegisterSelector(spec.SelectorName);
            nint menuItem = ObjCRuntime.MsgSend_IntPtr_IntPtr_IntPtr_IntPtr(
                ObjCRuntime.MsgSend_IntPtr(itemCls, selAlloc),
                selInitItem,
                ObjCRuntime.CreateNSString(spec.Title),
                sel,
                ObjCRuntime.CreateNSString(spec.KeyEquivalent));
            if (menuItem == 0)
            {
                continue;
            }

            ObjCRuntime.MsgSend_Void_IntPtr(menuItem, selSetTarget, spec.IsQuitAction ? quitTarget : nsApp);
            if (spec.IsQuitAction)
            {
                ObjCRuntime.MsgSend_Void_Nint(menuItem, selSetTag, (nint)quitTag);
            }

            if (spec.ModifierMask != 0UL)
            {
                ObjCRuntime.MsgSend_Void_Ulong(menuItem, selSetModMask, spec.ModifierMask);
            }

            ObjCRuntime.MsgSend_Void_IntPtr(appSubMenu, selAddItem, menuItem);
            ObjCRuntime.MsgSend_Void(menuItem, selRelease);
        }

        ObjCRuntime.MsgSend_Void_IntPtr(appTopItem, selSetSubmenu, appSubMenu);
        ObjCRuntime.MsgSend_Void(appSubMenu, selRelease);
        return appTopItem;
    }

    /// <summary>
    /// Allocates a retained <c>NSMenu</c> containing only the standard macOS index-0 Application menu.
    /// Caller owns the returned <c>+1</c> retain count.
    /// </summary>
    [ExcludeFromCodeCoverage]
    internal static nint CreateRetainedDefaultMainMenu(
        string? appTitle,
        nint nsApp,
        nint quitTarget,
        long quitTag)
    {
        nint menuCls = ObjCRuntime.GetClass("NSMenu");
        nint selAlloc = ObjCRuntime.RegisterSelector("alloc");
        nint selInitTitle = ObjCRuntime.RegisterSelector("initWithTitle:");
        nint selAddItem = ObjCRuntime.RegisterSelector("addItem:");
        nint selRelease = ObjCRuntime.RegisterSelector("release");

        nint mainMenu = ObjCRuntime.MsgSend_IntPtr_IntPtr(
            ObjCRuntime.MsgSend_IntPtr(menuCls, selAlloc),
            selInitTitle,
            ObjCRuntime.CreateNSString(string.Empty));
        if (mainMenu == 0)
        {
            return 0;
        }

        nint appTopItem = CreateRetainedApplicationMenuItem(appTitle, nsApp, quitTarget, quitTag);
        if (appTopItem != 0)
        {
            ObjCRuntime.MsgSend_Void_IntPtr(mainMenu, selAddItem, appTopItem);
            ObjCRuntime.MsgSend_Void(appTopItem, selRelease);
        }

        return mainMenu;
    }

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
            nint selRelease = ObjCRuntime.RegisterSelector("release");

            nint mainMenu = ObjCRuntime.MsgSend_IntPtr_IntPtr(
                ObjCRuntime.MsgSend_IntPtr(menuCls, selAlloc),
                selInitTitle,
                ObjCRuntime.CreateNSString(string.Empty));
            if (mainMenu == 0)
            {
                return;
            }

            // Index 0 on macOS is ALWAYS the bold Application menu.
            nint appTopItem = CreateRetainedApplicationMenuItem(
                _context.ApplicationTitle,
                _context.ApplicationHandle,
                _actionTarget,
                QuitMenuItemTag);
            if (appTopItem != 0)
            {
                ObjCRuntime.MsgSend_Void_IntPtr(mainMenu, selAddItem, appTopItem);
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
                    nint activeMainMenu = ObjCRuntime.MsgSend_IntPtr(
                        _context.ApplicationHandle,
                        ObjCRuntime.RegisterSelector("mainMenu"));
                    if (activeMainMenu == _currentMainMenu)
                    {
                        ObjCRuntime.MsgSend_Void_IntPtr(
                            _context.ApplicationHandle,
                            ObjCRuntime.RegisterSelector("setMainMenu:"),
                            0);
                    }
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
