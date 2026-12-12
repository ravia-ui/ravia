using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia.Host.MacOS.Bridge;

/// <summary>
/// NativeAOT-safe macOS VoiceOver <see cref="IAccessibilityAnnouncer"/> backed by
/// <c>NSAccessibilityPostNotificationWithUserInfo</c> (<c>AXAnnouncementRequested</c>).
/// Short-circuits in 0 B GC on empty or whitespace messages.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class MacOsAccessibilityAnnouncer(IBridgeHostContext hostContext) : IAccessibilityAnnouncer
{
    private const nint PriorityMedium = 50;
    private const nint PriorityHigh = 90;

    public bool IsSupported => OperatingSystem.IsMacOS();

    public void Announce(
        string message,
        AccessibilityAnnouncementPriority priority = AccessibilityAnnouncementPriority.Polite)
    {
        if (!IsSupported || string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        if (hostContext.IsMainThread)
        {
            PostOnMainThread(message, priority);
        }
        else
        {
            _ = hostContext.TryPostMainThreadAction(() => PostOnMainThread(message, priority));
        }
    }

    private void PostOnMainThread(string message, AccessibilityAnnouncementPriority priority)
    {
        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        ObjCRuntime.EnsureFrameworksLoaded();

        nint target = hostContext.WindowHandle != 0 ? hostContext.WindowHandle : hostContext.ApplicationHandle;
        if (target == 0)
        {
            nint nsAppCls = ObjCRuntime.GetClass("NSApplication");
            target = nsAppCls != 0 ? ObjCRuntime.MsgSend_IntPtr(nsAppCls, ObjCRuntime.RegisterSelector("sharedApplication")) : 0;
        }

        if (target == 0)
        {
            return;
        }

        nint dictCls = ObjCRuntime.GetClass("NSMutableDictionary");
        nint numCls = ObjCRuntime.GetClass("NSNumber");
        if (dictCls == 0 || numCls == 0)
        {
            return;
        }

        nint userInfo = ObjCRuntime.MsgSend_IntPtr_Ulong(
            dictCls,
            ObjCRuntime.RegisterSelector("dictionaryWithCapacity:"),
            2UL);
        if (userInfo == 0)
        {
            return;
        }

        nint keyAnnouncement = ObjCRuntime.CreateNSString("AXAnnouncement");
        nint keyPriority = ObjCRuntime.CreateNSString("AXPriority");
        nint nsMessage = ObjCRuntime.CreateNSString(message);
        nint nsPriority = ObjCRuntime.MsgSend_IntPtr_Nint(
            numCls,
            ObjCRuntime.RegisterSelector("numberWithInteger:"),
            priority == AccessibilityAnnouncementPriority.Assertive ? PriorityHigh : PriorityMedium);
        nint selSetObj = ObjCRuntime.RegisterSelector("setObject:forKey:");

        ObjCRuntime.MsgSend_Void_IntPtr_IntPtr(userInfo, selSetObj, nsMessage, keyAnnouncement);
        ObjCRuntime.MsgSend_Void_IntPtr_IntPtr(userInfo, selSetObj, nsPriority, keyPriority);

        nint notif = ObjCRuntime.CreateNSString("AXAnnouncementRequested");
        ObjCRuntime.NSAccessibilityPostNotificationWithUserInfo(target, notif, userInfo);
    }
}
