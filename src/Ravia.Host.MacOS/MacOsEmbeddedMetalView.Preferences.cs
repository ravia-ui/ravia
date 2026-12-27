using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia.Host.MacOS;

internal sealed unsafe partial class MacOsEmbeddedMetalView
{
    private AccessibilityPreferences _accessibilityPreferences = AccessibilityPreferences.Default;
    private Action<AccessibilityPreferences>? _onAccessibilityPreferencesChanged;
    private nint _workspaceNotificationCenter;
    private nint _defaultNotificationCenter;
    private nint _workspaceNotifName;
    private nint _powerStateNotifName;
    private nint _clsNSProcessInfo;
    private nint _selProcessInfo;
    private nint _selIsLowPowerModeEnabled;
    private bool _workspaceObserverRegistered;
    private bool _powerStateObserverRegistered;
    private int _preferencesRefreshPending;

    public AccessibilityPreferences CurrentAccessibilityPreferences => _accessibilityPreferences;

    public void SetAccessibilityPreferencesCallback(Action<AccessibilityPreferences>? onChanged) =>
        _onAccessibilityPreferencesChanged = onChanged;

    private static void RegisterPreferencesMethods(nint viewCls)
    {
        delegate* unmanaged[Cdecl]<nint, nint, void> appearanceImp = &ViewDidChangeEffectiveAppearanceImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> wsChangedImp = &WorkspaceAccessibilityChangedImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> powerChangedImp = &ProcessPowerStateChangedImp;
        _ = ObjCRuntime.AddMethod(
            viewCls,
            ObjCRuntime.RegisterSelector("viewDidChangeEffectiveAppearance"),
            (nint)appearanceImp,
            "v@:");
        _ = ObjCRuntime.AddMethod(
            viewCls,
            ObjCRuntime.RegisterSelector("raviaEmbeddedWorkspaceAccessibilityChanged:"),
            (nint)wsChangedImp,
            "v@:@");
        _ = ObjCRuntime.AddMethod(
            viewCls,
            ObjCRuntime.RegisterSelector("raviaEmbeddedProcessPowerStateChanged:"),
            (nint)powerChangedImp,
            "v@:@");
    }

    private void InitializePreferencesObserver()
    {
        _clsNSProcessInfo = ObjCRuntime.GetClass("NSProcessInfo");
        _selProcessInfo = ObjCRuntime.RegisterSelector("processInfo");
        _selIsLowPowerModeEnabled = ObjCRuntime.RegisterSelector("isLowPowerModeEnabled");
        _accessibilityPreferences = QueryCurrentAccessibilityPreferences();

        if (_view == 0)
        {
            return;
        }

        nint wsCls = ObjCRuntime.GetClass("NSWorkspace");
        if (wsCls != 0)
        {
            nint ws = ObjCRuntime.MsgSend_IntPtr(wsCls, ObjCRuntime.RegisterSelector("sharedWorkspace"));
            if (ws != 0)
            {
                nint nc = ObjCRuntime.MsgSend_IntPtr(ws, ObjCRuntime.RegisterSelector("notificationCenter"));
                if (nc != 0)
                {
                    _workspaceNotificationCenter = nc;
                    nint notifName = ObjCRuntime.CreateNSString("NSWorkspaceAccessibilityDisplayOptionsDidChangeNotification");
                    _workspaceNotifName = notifName != 0 ? ObjCRuntime.MsgSend_IntPtr(notifName, _selRetain) : 0;
                    if (_workspaceNotifName != 0)
                    {
                        ObjCRuntime.MsgSend_Void_IntPtr_IntPtr_IntPtr_IntPtr(
                            nc,
                            ObjCRuntime.RegisterSelector("addObserver:selector:name:object:"),
                            _view,
                            ObjCRuntime.RegisterSelector("raviaEmbeddedWorkspaceAccessibilityChanged:"),
                            _workspaceNotifName,
                            0);
                        _workspaceObserverRegistered = true;
                    }
                }
            }
        }

        nint ncCls = ObjCRuntime.GetClass("NSNotificationCenter");
        if (ncCls != 0)
        {
            nint defaultNc = ObjCRuntime.MsgSend_IntPtr(ncCls, ObjCRuntime.RegisterSelector("defaultCenter"));
            if (defaultNc != 0)
            {
                _defaultNotificationCenter = defaultNc;
                nint powerNotif = ObjCRuntime.CreateNSString("NSProcessInfoPowerStateDidChangeNotification");
                _powerStateNotifName = powerNotif != 0 ? ObjCRuntime.MsgSend_IntPtr(powerNotif, _selRetain) : 0;
                if (_powerStateNotifName != 0)
                {
                    ObjCRuntime.MsgSend_Void_IntPtr_IntPtr_IntPtr_IntPtr(
                        defaultNc,
                        ObjCRuntime.RegisterSelector("addObserver:selector:name:object:"),
                        _view,
                        ObjCRuntime.RegisterSelector("raviaEmbeddedProcessPowerStateChanged:"),
                        _powerStateNotifName,
                        0);
                    _powerStateObserverRegistered = true;
                }
            }
        }
    }

    private void ReleasePreferencesObserver()
    {
        _onAccessibilityPreferencesChanged = null;
        Interlocked.Exchange(ref _preferencesRefreshPending, 0);

        // Use targeted removeObserver:name:object: so NSWindowDidResignKeyNotification
        // registered by ObserveWindow on _view is never clobbered.
        nint selRemoveTargeted = ObjCRuntime.RegisterSelector("removeObserver:name:object:");
        if (_workspaceObserverRegistered && _workspaceNotificationCenter != 0 && _view != 0 && _workspaceNotifName != 0)
        {
            ObjCRuntime.MsgSend_Void_Nint_IntPtr_IntPtr(
                _workspaceNotificationCenter,
                selRemoveTargeted,
                _view,
                _workspaceNotifName,
                0);
        }

        if (_powerStateObserverRegistered && _defaultNotificationCenter != 0 && _view != 0 && _powerStateNotifName != 0)
        {
            ObjCRuntime.MsgSend_Void_Nint_IntPtr_IntPtr(
                _defaultNotificationCenter,
                selRemoveTargeted,
                _view,
                _powerStateNotifName,
                0);
        }

        if (_workspaceNotifName != 0)
        {
            ObjCRuntime.MsgSend_Void(_workspaceNotifName, _selRelease);
            _workspaceNotifName = 0;
        }

        if (_powerStateNotifName != 0)
        {
            ObjCRuntime.MsgSend_Void(_powerStateNotifName, _selRelease);
            _powerStateNotifName = 0;
        }

        _workspaceObserverRegistered = false;
        _workspaceNotificationCenter = 0;
        _powerStateObserverRegistered = false;
        _defaultNotificationCenter = 0;
    }

    public AccessibilityPreferences QueryCurrentAccessibilityPreferences()
    {
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            bool reduceMotion = false;
            bool reduceTransparency = false;
            bool highContrast = false;
            bool invertColors = false;
            SystemColorScheme scheme = SystemColorScheme.Dark;

            nint wsCls = ObjCRuntime.GetClass("NSWorkspace");
            if (wsCls != 0)
            {
                nint ws = ObjCRuntime.MsgSend_IntPtr(wsCls, ObjCRuntime.RegisterSelector("sharedWorkspace"));
                if (ws != 0)
                {
                    reduceMotion = ObjCRuntime.MsgSend_Bool(ws, ObjCRuntime.RegisterSelector("accessibilityDisplayShouldReduceMotion"));
                    reduceTransparency = ObjCRuntime.MsgSend_Bool(ws, ObjCRuntime.RegisterSelector("accessibilityDisplayShouldReduceTransparency"));
                    highContrast = ObjCRuntime.MsgSend_Bool(ws, ObjCRuntime.RegisterSelector("accessibilityDisplayShouldIncreaseContrast"));
                    invertColors = ObjCRuntime.MsgSend_Bool(ws, ObjCRuntime.RegisterSelector("accessibilityDisplayShouldInvertColors"));
                }
            }

            nint appearanceTarget = _view;
            if (appearanceTarget == 0)
            {
                nint nsAppCls = ObjCRuntime.GetClass("NSApplication");
                if (nsAppCls != 0)
                {
                    appearanceTarget = ObjCRuntime.MsgSend_IntPtr(nsAppCls, ObjCRuntime.RegisterSelector("sharedApplication"));
                }
            }

            if (appearanceTarget != 0)
            {
                nint appearance = ObjCRuntime.MsgSend_IntPtr(appearanceTarget, ObjCRuntime.RegisterSelector("effectiveAppearance"));
                if (appearance != 0)
                {
                    nint nameObj = ObjCRuntime.MsgSend_IntPtr(appearance, ObjCRuntime.RegisterSelector("name"));
                    string? name = ObjCRuntime.ReadNSString(nameObj);
                    if (!string.IsNullOrEmpty(name))
                    {
                        scheme = name.Contains("Dark", StringComparison.OrdinalIgnoreCase)
                            ? SystemColorScheme.Dark
                            : SystemColorScheme.Light;
                    }
                }
            }

            bool lowPowerMode = false;
            if (_clsNSProcessInfo != 0 && _selProcessInfo != 0 && _selIsLowPowerModeEnabled != 0)
            {
                nint procInfo = ObjCRuntime.MsgSend_IntPtr(_clsNSProcessInfo, _selProcessInfo);
                if (procInfo != 0 &&
                    ObjCRuntime.MsgSend_Bool_IntPtr(procInfo, _selRespondsToSelector, _selIsLowPowerModeEnabled))
                {
                    lowPowerMode = ObjCRuntime.MsgSend_Bool(procInfo, _selIsLowPowerModeEnabled);
                }
            }

            return new AccessibilityPreferences(
                prefersReducedMotion: reduceMotion,
                prefersReducedTransparency: reduceTransparency,
                prefersHighContrast: highContrast,
                invertColors: invertColors,
                systemColorScheme: scheme,
                osTextScale: 1f,
                lowPowerMode: lowPowerMode);
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    private void DrainPendingPreferencesRefresh()
    {
        if (Interlocked.Exchange(ref _preferencesRefreshPending, 0) != 0)
        {
            NotifyAccessibilityPreferencesChangedFromAppKit();
        }
    }

    private void NotifyAccessibilityPreferencesChangedFromAppKit()
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            AccessibilityPreferences next = QueryCurrentAccessibilityPreferences();
            if (!next.Equals(_accessibilityPreferences))
            {
                _accessibilityPreferences = next;
                _onAccessibilityPreferencesChanged?.Invoke(next);
            }
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ViewDidChangeEffectiveAppearanceImp(nint self, nint cmd)
    {
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            var sup = new ObjCRuntime.ObjcSuper { Receiver = self, SuperClass = ObjCRuntime.ClassGetSuperclass(s_viewClass) };
            ObjCRuntime.MsgSendSuper_Void(&sup, cmd);
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v))
            {
                v.NotifyAccessibilityPreferencesChangedFromAppKit();
            }
        }
        catch
        {
            // Never allow managed exceptions to unwind across the Objective-C ABI boundary.
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void WorkspaceAccessibilityChangedImp(nint self, nint cmd, nint notification)
    {
        _ = cmd;
        _ = notification;
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v))
            {
                v.NotifyAccessibilityPreferencesChangedFromAppKit();
            }
        }
        catch
        {
            // Never allow managed exceptions to unwind across the Objective-C ABI boundary.
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ProcessPowerStateChangedImp(nint self, nint cmd, nint notification)
    {
        _ = cmd;
        _ = notification;
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v))
            {
                // NSProcessInfoPowerStateDidChangeNotification may fire off the main thread;
                // arm an atomic flag drained on the main thread in DrainWakeupImp before _onStepFrame().
                Interlocked.Exchange(ref v._preferencesRefreshPending, 1);
                v.PostWakeup();
            }
        }
        catch
        {
            // Never allow managed exceptions to unwind across the Objective-C ABI boundary.
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }
}
