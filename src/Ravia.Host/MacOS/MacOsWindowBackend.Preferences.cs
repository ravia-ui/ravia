using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia.Host.MacOS;

internal sealed unsafe partial class MacOsWindowBackend
{
    private AccessibilityPreferences _accessibilityPreferences = AccessibilityPreferences.Default;
    private Action<AccessibilityPreferences>? _onAccessibilityPreferencesChanged;
    private nint _workspaceNotificationCenter;
    private bool _workspaceObserverRegistered;

    public AccessibilityPreferences CurrentAccessibilityPreferences => _accessibilityPreferences;

    public void SetAccessibilityPreferencesCallback(Action<AccessibilityPreferences>? onChanged)
    {
        _onAccessibilityPreferencesChanged = onChanged;
    }

    private static void RegisterPreferencesDelegateMethods(nint delegateCls)
    {
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> wsChangedImp = &WorkspaceAccessibilityChangedImp;
        _ = ObjCRuntime.AddMethod(
            delegateCls,
            ObjCRuntime.RegisterSelector("raviaWorkspaceAccessibilityChanged:"),
            (nint)wsChangedImp,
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
        _accessibilityPreferences = QueryCurrentAccessibilityPreferences();

        nint wsCls = ObjCRuntime.GetClass("NSWorkspace");
        if (wsCls == 0 || _delegate == 0)
        {
            return;
        }

        nint ws = ObjCRuntime.MsgSend_IntPtr(wsCls, ObjCRuntime.RegisterSelector("sharedWorkspace"));
        if (ws == 0)
        {
            return;
        }

        // Observe [[NSWorkspace sharedWorkspace] notificationCenter] (NOT [NSNotificationCenter defaultCenter])
        // so accessibility display changes fire at 0.0% idle CPU with zero polling.
        nint nc = ObjCRuntime.MsgSend_IntPtr(ws, ObjCRuntime.RegisterSelector("notificationCenter"));
        if (nc == 0)
        {
            return;
        }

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

    private void ReleaseAccessibilityPreferencesObserver()
    {
        _onAccessibilityPreferencesChanged = null;
        if (_workspaceObserverRegistered && _workspaceNotificationCenter != 0 && _delegate != 0)
        {
            ObjCRuntime.MsgSend_Void_IntPtr(
                _workspaceNotificationCenter,
                ObjCRuntime.RegisterSelector("removeObserver:"),
                _delegate);
        }

        _workspaceObserverRegistered = false;
        _workspaceNotificationCenter = 0;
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

        return new AccessibilityPreferences(
            prefersReducedMotion: reduceMotion,
            prefersReducedTransparency: reduceTransparency,
            prefersHighContrast: highContrast,
            invertColors: invertColors,
            systemColorScheme: scheme,
            osTextScale: 1f);
    }

    private void NotifyAccessibilityPreferencesChangedFromAppKit()
    {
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
