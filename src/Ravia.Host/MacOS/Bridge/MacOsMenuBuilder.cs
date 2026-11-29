using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;

namespace Ravia.Host.MacOS.Bridge;

/// <summary>
/// Shared native macOS <c>NSMenu</c>/<c>NSMenuItem</c> builder and multi-owner action dispatcher
/// used by both <see cref="MacOsMenuBar"/> and <see cref="MacOsTrayIcon"/>.
/// </summary>
internal static unsafe class MacOsMenuBuilder
{
    internal const ulong NsEventModifierFlagShift = 1UL << 17;
    internal const ulong NsEventModifierFlagControl = 1UL << 18;
    internal const ulong NsEventModifierFlagOption = 1UL << 19;
    internal const ulong NsEventModifierFlagCommand = 1UL << 20;

    private static readonly Lock s_targetsLock = new();
    private static readonly Dictionary<nint, Action<nint>> s_targets = new();
    private static bool s_targetClassRegistered;

    /// <summary>Translates portable <see cref="MenuModifiers"/> bitflags into AppKit <c>NSEventModifierFlags</c>.</summary>
    internal static ulong TranslateModifiers(MenuModifiers modifiers)
    {
        ulong mask = 0UL;
        if ((modifiers & MenuModifiers.Shift) != 0) mask |= NsEventModifierFlagShift;
        if ((modifiers & MenuModifiers.Control) != 0) mask |= NsEventModifierFlagControl;
        if ((modifiers & MenuModifiers.Alt) != 0) mask |= NsEventModifierFlagOption;
        if ((modifiers & MenuModifiers.Command) != 0) mask |= NsEventModifierFlagCommand;
        return mask;
    }

    /// <summary>Allocates a retained <c>RaviaMenuActionTarget</c> ObjC instance dispatching to <paramref name="handler"/>.</summary>
    [ExcludeFromCodeCoverage]
    internal static nint CreateActionTarget(Action<nint> handler)
    {
        ObjCRuntime.EnsureFrameworksLoaded();
        EnsureTargetClassRegistered();

        nint cls = ObjCRuntime.GetClass("RaviaMenuActionTarget");
        nint target = ObjCRuntime.MsgSend_IntPtr(
            ObjCRuntime.MsgSend_IntPtr(cls, ObjCRuntime.RegisterSelector("alloc")),
            ObjCRuntime.RegisterSelector("init"));
        if (target != 0)
        {
            lock (s_targetsLock)
            {
                s_targets[target] = handler;
            }
        }

        return target;
    }

    /// <summary>Unregisters and releases a <c>RaviaMenuActionTarget</c> created by <see cref="CreateActionTarget"/>.</summary>
    [ExcludeFromCodeCoverage]
    internal static void ReleaseActionTarget(nint target)
    {
        if (target == 0)
        {
            return;
        }

        lock (s_targetsLock)
        {
            _ = s_targets.Remove(target);
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            ObjCRuntime.MsgSend_Void(target, ObjCRuntime.RegisterSelector("release"));
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    /// <summary>
    /// Builds a retained <c>NSMenu</c> containing <paramref name="items"/> and populates
    /// <paramref name="tagMap"/> with monotonic integer tags mapped to <see cref="MenuItem"/> definitions.
    /// </summary>
    [ExcludeFromCodeCoverage]
    internal static nint BuildRetainedMenu(
        string title,
        IReadOnlyList<MenuItem> items,
        nint actionTarget,
        Dictionary<long, MenuItem> tagMap,
        ref long nextTag)
    {
        nint menuCls = ObjCRuntime.GetClass("NSMenu");
        nint alloc = ObjCRuntime.MsgSend_IntPtr(menuCls, ObjCRuntime.RegisterSelector("alloc"));
        nint menu = ObjCRuntime.MsgSend_IntPtr_IntPtr(
            alloc,
            ObjCRuntime.RegisterSelector("initWithTitle:"),
            ObjCRuntime.CreateNSString(title));
        if (menu == 0)
        {
            return 0;
        }

        ObjCRuntime.MsgSend_Void_Bool(menu, ObjCRuntime.RegisterSelector("setAutoenablesItems:"), false);
        PopulateMenuItems(menu, items, actionTarget, tagMap, ref nextTag);
        return menu;
    }

    [ExcludeFromCodeCoverage]
    internal static void PopulateMenuItems(
        nint menu,
        IReadOnlyList<MenuItem> items,
        nint actionTarget,
        Dictionary<long, MenuItem> tagMap,
        ref long nextTag)
    {
        nint itemCls = ObjCRuntime.GetClass("NSMenuItem");
        nint selAlloc = ObjCRuntime.RegisterSelector("alloc");
        nint selInit = ObjCRuntime.RegisterSelector("initWithTitle:action:keyEquivalent:");
        nint selSep = ObjCRuntime.RegisterSelector("separatorItem");
        nint selAddItem = ObjCRuntime.RegisterSelector("addItem:");
        nint selSetTarget = ObjCRuntime.RegisterSelector("setTarget:");
        nint selSetTag = ObjCRuntime.RegisterSelector("setTag:");
        nint selSetEnabled = ObjCRuntime.RegisterSelector("setEnabled:");
        nint selSetState = ObjCRuntime.RegisterSelector("setState:");
        nint selSetModMask = ObjCRuntime.RegisterSelector("setKeyEquivalentModifierMask:");
        nint selSetSubmenu = ObjCRuntime.RegisterSelector("setSubmenu:");
        nint selRelease = ObjCRuntime.RegisterSelector("release");
        nint selAction = ObjCRuntime.RegisterSelector("onMenuItem:");

        for (int i = 0; i < items.Count; i++)
        {
            MenuItem item = items[i];
            if (item.Kind == MenuItemKind.Separator)
            {
                nint sep = ObjCRuntime.MsgSend_IntPtr(itemCls, selSep);
                if (sep != 0)
                {
                    ObjCRuntime.MsgSend_Void_IntPtr(menu, selAddItem, sep);
                }

                continue;
            }

            if (item.Kind == MenuItemKind.Submenu)
            {
                nint subItem = ObjCRuntime.MsgSend_IntPtr_IntPtr_IntPtr_IntPtr(
                    ObjCRuntime.MsgSend_IntPtr(itemCls, selAlloc),
                    selInit,
                    ObjCRuntime.CreateNSString(item.Title),
                    0,
                    ObjCRuntime.CreateNSString(string.Empty));
                if (subItem != 0)
                {
                    nint subMenu = BuildRetainedMenu(item.Title, item.Children, actionTarget, tagMap, ref nextTag);
                    if (subMenu != 0)
                    {
                        ObjCRuntime.MsgSend_Void_IntPtr(subItem, selSetSubmenu, subMenu);
                        ObjCRuntime.MsgSend_Void(subMenu, selRelease);
                    }

                    ObjCRuntime.MsgSend_Void_IntPtr(menu, selAddItem, subItem);
                    ObjCRuntime.MsgSend_Void(subItem, selRelease);
                }

                continue;
            }

            string keyEquiv = item.Shortcut?.Key ?? string.Empty;
            nint nsItem = ObjCRuntime.MsgSend_IntPtr_IntPtr_IntPtr_IntPtr(
                ObjCRuntime.MsgSend_IntPtr(itemCls, selAlloc),
                selInit,
                ObjCRuntime.CreateNSString(item.Title),
                selAction,
                ObjCRuntime.CreateNSString(keyEquiv));
            if (nsItem == 0)
            {
                continue;
            }

            long tag = ++nextTag;
            tagMap[tag] = item;
            ObjCRuntime.MsgSend_Void_IntPtr(nsItem, selSetTarget, actionTarget);
            ObjCRuntime.MsgSend_Void_Nint(nsItem, selSetTag, (nint)tag);
            ObjCRuntime.MsgSend_Void_Bool(nsItem, selSetEnabled, item.IsEnabled);
            ObjCRuntime.MsgSend_Void_Nint(nsItem, selSetState, item.IsChecked ? 1 : 0);
            if (item.Shortcut.HasValue)
            {
                ObjCRuntime.MsgSend_Void_Ulong(nsItem, selSetModMask, TranslateModifiers(item.Shortcut.Value.Modifiers));
            }

            ObjCRuntime.MsgSend_Void_IntPtr(menu, selAddItem, nsItem);
            ObjCRuntime.MsgSend_Void(nsItem, selRelease);
        }
    }

    [ExcludeFromCodeCoverage]
    private static void EnsureTargetClassRegistered()
    {
        if (s_targetClassRegistered)
        {
            return;
        }

        nint nsObject = ObjCRuntime.GetClass("NSObject");
        nint cls = ObjCRuntime.AllocateClassPair(nsObject, "RaviaMenuActionTarget", 0);
        if (cls != 0)
        {
            delegate* unmanaged[Cdecl]<nint, nint, nint, void> imp = &OnMenuItemImp;
            _ = ObjCRuntime.AddMethod(
                cls,
                ObjCRuntime.RegisterSelector("onMenuItem:"),
                (nint)imp,
                "v@:@");
            ObjCRuntime.RegisterClassPair(cls);
        }

        s_targetClassRegistered = true;
    }

    [ExcludeFromCodeCoverage]
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnMenuItemImp(nint self, nint cmd, nint sender)
    {
        _ = cmd;
        try
        {
            Action<nint>? handler;
            lock (s_targetsLock)
            {
                _ = s_targets.TryGetValue(self, out handler);
            }

            handler?.Invoke(sender);
        }
        catch
        {
            // Never unwind managed exceptions across Objective-C ABI.
        }
    }
}
