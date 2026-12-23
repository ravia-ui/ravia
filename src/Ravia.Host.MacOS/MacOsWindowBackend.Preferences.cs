using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia.Host.MacOS;

internal sealed unsafe partial class MacOsWindowBackend
{
    private AccessibilityPreferences _accessibilityPreferences = AccessibilityPreferences.Default;
    private Action<AccessibilityPreferences>? _onAccessibilityPreferencesChanged;
    private Action? _refreshPreferencesMainThreadAction;
    private nint _workspaceNotificationCenter;
    private nint _defaultNotificationCenter;
    private nint _clsNSProcessInfo;
    private nint _selProcessInfo;
    private nint _selIsLowPowerModeEnabled;
    private bool _workspaceObserverRegistered;
    private bool _powerStateObserverRegistered;

    public AccessibilityPreferences CurrentAccessibilityPreferences => _accessibilityPreferences;

    public void SetAccessibilityPreferencesCallback(Action<AccessibilityPreferences>? onChanged)
    {
        _onAccessibilityPreferencesChanged = onChanged;
    }

    private static void RegisterPreferencesDelegateMethods(nint delegateCls)
    {
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> wsChangedImp = &WorkspaceAccessibilityChangedImp;
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> powerChangedImp = &ProcessPowerStateChangedImp;
        _ = ObjCRuntime.AddMethod(
            delegateCls,
            ObjCRuntime.RegisterSelector("raviaWorkspaceAccessibilityChanged:"),
            (nint)wsChangedImp,
            "v@:@");
        _ = ObjCRuntime.AddMethod(
            delegateCls,
            ObjCRuntime.RegisterSelector("raviaProcessPowerStateChanged:"),
            (nint)powerChangedImp,
            "v@:@");
    }

    private static void RegisterPreferencesViewMethods(nint viewCls)
    {
        delegate* unmanaged[Cdecl]<nint, nint, void> appearanceImp = &ViewDidChangeEffectiveAppearanceImp;
        _ = ObjCRuntime.AddMethod(
            viewCls,
            ObjCRuntime.RegisterSelector("viewDidChangeEffectiveAppearance"),
            (nint)appearanceImp,
            "v@:");
    }

    private void InitializeAccessibilityPreferencesObserver()
    {
        _clsNSProcessInfo = ObjCRuntime.GetClass("NSProcessInfo");
        _selProcessInfo = ObjCRuntime.RegisterSelector("processInfo");
        _selIsLowPowerModeEnabled = ObjCRuntime.RegisterSelector("isLowPowerModeEnabled");
        _refreshPreferencesMainThreadAction = NotifyAccessibilityPreferencesChangedFromAppKit;
        _accessibilityPreferences = QueryCurrentAccessibilityPreferences();

        if (_delegate == 0)
        {
            return;
        }

        nint wsCls = ObjCRuntime.GetClass("NSWorkspace");
        if (wsCls != 0)
        {
            nint ws = ObjCRuntime.MsgSend_IntPtr(wsCls, ObjCRuntime.RegisterSelector("sharedWorkspace"));
            if (ws != 0)
            {
                // Observe [[NSWorkspace sharedWorkspace] notificationCenter] (NOT [NSNotificationCenter defaultCenter])
                // so accessibility display changes fire at 0.0% idle CPU with zero polling.
                nint nc = ObjCRuntime.MsgSend_IntPtr(ws, ObjCRuntime.RegisterSelector("notificationCenter"));
                if (nc != 0)
                {
                    _workspaceNotificationCenter = nc;
                    nint notifName = ObjCRuntime.CreateNSString("NSWorkspaceAccessibilityDisplayOptionsDidChangeNotification");
                    ObjCRuntime.MsgSend_Void_IntPtr_IntPtr_IntPtr_IntPtr(
                        nc,
                        ObjCRuntime.RegisterSelector("addObserver:selector:name:object:"),
                        _delegate,
                        ObjCRuntime.RegisterSelector("raviaWorkspaceAccessibilityChanged:"),
                        notifName,
                        0);
                    _workspaceObserverRegistered = true;
                }
            }
        }

        // NSProcessInfoPowerStateDidChangeNotification is posted on [NSNotificationCenter defaultCenter]
        // (and may fire on an arbitrary Foundation thread, so ProcessPowerStateChangedImp marshals to main).
        nint ncCls = ObjCRuntime.GetClass("NSNotificationCenter");
        if (ncCls != 0)
        {
            nint defaultNc = ObjCRuntime.MsgSend_IntPtr(ncCls, ObjCRuntime.RegisterSelector("defaultCenter"));
            if (defaultNc != 0)
            {
                _defaultNotificationCenter = defaultNc;
                nint powerNotif = ObjCRuntime.CreateNSString("NSProcessInfoPowerStateDidChangeNotification");
                ObjCRuntime.MsgSend_Void_IntPtr_IntPtr_IntPtr_IntPtr(
                    defaultNc,
                    ObjCRuntime.RegisterSelector("addObserver:selector:name:object:"),
                    _delegate,
                    ObjCRuntime.RegisterSelector("raviaProcessPowerStateChanged:"),
                    powerNotif,
                    0);
                _powerStateObserverRegistered = true;
            }
        }
    }

    private void ReleaseAccessibilityPreferencesObserver()
    {
        _onAccessibilityPreferencesChanged = null;
        _refreshPreferencesMainThreadAction = null;
        if (_workspaceObserverRegistered && _workspaceNotificationCenter != 0 && _delegate != 0)
        {
            ObjCRuntime.MsgSend_Void_IntPtr(
                _workspaceNotificationCenter,
                ObjCRuntime.RegisterSelector("removeObserver:"),
                _delegate);
        }

        if (_powerStateObserverRegistered && _defaultNotificationCenter != 0 && _delegate != 0)
        {
            ObjCRuntime.MsgSend_Void_IntPtr(
                _defaultNotificationCenter,
                ObjCRuntime.RegisterSelector("removeObserver:"),
                _delegate);
        }

        _workspaceObserverRegistered = false;
        _workspaceNotificationCenter = 0;
        _powerStateObserverRegistered = false;
        _defaultNotificationCenter = 0;
    }

    private AccessibilityPreferences QueryCurrentAccessibilityPreferences()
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

        nint appearanceTarget = _view != 0 ? _view : _nsApp;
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
                ObjCRuntime.MsgSend_Bool_IntPtr(procInfo, _selRespondsToSelectorOverlay, _selIsLowPowerModeEnabled))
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

    private void NotifyAccessibilityPreferencesChangedFromAppKit()
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            AccessibilityPreferences prev = _accessibilityPreferences;
            AccessibilityPreferences next = QueryCurrentAccessibilityPreferences();
            if (!next.Equals(prev))
            {
                bool materialAffectsChanged =
                    prev.ShouldDegradeGlass != next.ShouldDegradeGlass ||
                    prev.SystemColorScheme != next.SystemColorScheme;
                _accessibilityPreferences = next;
                if (materialAffectsChanged)
                {
                    // Update material views and AvailabilityEpoch BEFORE invoking the controller
                    // callback so the synchronous StepIfDirty() sees fresh material state.
                    OnAccessibilityPreferencesChangedForMaterials();
                }

                _onAccessibilityPreferencesChanged?.Invoke(next);
            }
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
        try
        {
            if (MacOsWindowRegistry.TryGetByDelegate(self, out MacOsWindowBackend? inst))
            {
                if (inst.IsMainThread)
                {
                    inst.NotifyAccessibilityPreferencesChangedFromAppKit();
                }
                else if (inst._refreshPreferencesMainThreadAction is { } refresh)
                {
                    _ = inst.TryPostMainThreadAction(refresh);
                }
            }
        }
        catch
        {
            // Never allow managed exceptions to unwind across the Objective-C ABI boundary.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void WorkspaceAccessibilityChangedImp(nint self, nint cmd, nint notification)
    {
        _ = self;
        _ = cmd;
        _ = notification;
        try
        {
            if (MacOsWindowRegistry.TryGetByDelegate(self, out MacOsWindowBackend? inst))
            {
                inst.NotifyAccessibilityPreferencesChangedFromAppKit();
            }
        }
        catch
        {
            // Never allow managed exceptions to unwind across the Objective-C ABI boundary.
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ViewDidChangeEffectiveAppearanceImp(nint self, nint cmd)
    {
        try
        {
            var superInfo = new ObjCRuntime.ObjcSuper { Receiver = self, SuperClass = s_nsViewClass };
            ObjCRuntime.MsgSendSuper_Void(&superInfo, cmd);
            if (MacOsWindowRegistry.TryGetByView(self, out MacOsWindowBackend? inst))
            {
                inst.NotifyAccessibilityPreferencesChangedFromAppKit();
            }
        }
        catch
        {
            // Never allow managed exceptions to unwind across the Objective-C ABI boundary.
        }
    }
}
