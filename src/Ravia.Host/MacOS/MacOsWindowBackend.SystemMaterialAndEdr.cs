using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;

namespace Ravia.Host.MacOS;

internal sealed unsafe partial class MacOsWindowBackend
{
    private const double WindowMaterialZPosition = -2.0;
    private const int MaxRecycledMaterialViewsPerKind = 4;

    private nint _clsRaviaMaterialClipView;
    private nint _clsNSVisualEffectView;
    private nint _clsNSGlassEffectView;
    private nint _clsNSColor;
    private nint _clsNSScreen;
    private nint _selSetMaterial;
    private nint _selSetBlendingMode;
    private nint _selSetState;
    private nint _selSetStyle;
    private nint _selSetCornerRadius;
    private nint _selSetMaskedCorners;
    private nint _selSetBackgroundColor;
    private nint _selClearColor;
    private nint _selWindowBackgroundColor;
    private nint _selInvalidateShadow;
    private nint _selSetWantsEdr;
    private nint _selSetColorspace;
    private nint _selScreen;
    private nint _selMainScreen;
    private nint _selMaxEdrValue;

    private WindowMaterial _currentMaterial = WindowMaterial.None;
    private bool _systemMaterialCapabilityEnabled = true;
    private bool _edrRequested;
    private bool _edrCapabilityEnabled = true;
    private float _currentEdrHeadroom = 1.0f;
    private bool _windowMaterialBackdropVisible;
    private bool _windowTransparentApplied;

    private nint _windowMaterialClipView;
    private nint _windowMaterialClipLayer;
    private nint _windowMaterialView;
    private MacOsMaterialViewKind _windowMaterialViewKind;
    private MacOsSystemMaterialProvider? _systemMaterialProvider;
    private Action<float>? _onEdrHeadroomChanged;
    private Action? _onSystemMaterialAvailabilityChanged;
    private nint _screenNotificationCenter;
    private bool _screenObserverRegistered;

    public WindowMaterial CurrentMaterial => _currentMaterial;

    public bool IsSystemMaterialSupported =>
        Volatile.Read(ref _disposedFlag) == 0 &&
        _metalLayer != 0 &&
        _clsNSVisualEffectView != 0 &&
        _systemMaterialCapabilityEnabled &&
        !_accessibilityPreferences.ShouldDegradeGlass;

    public ISystemMaterialProvider? SystemMaterialProvider => _systemMaterialProvider;

    public bool IsWindowMaterialActive =>
        _currentMaterial != WindowMaterial.None && IsSystemMaterialSupported;

    public bool IsEdrEnabled => _metalLayer != 0 && _edrRequested && _edrCapabilityEnabled;

    public float CurrentEdrHeadroom => _metalLayer != 0 && _edrCapabilityEnabled ? _currentEdrHeadroom : 1.0f;

    public void SetEdrHeadroomChangedCallback(Action<float>? onChanged)
    {
        _onEdrHeadroomChanged = onChanged;
    }

    internal void SetSystemMaterialAvailabilityChangedCallback(Action? onChanged)
    {
        _onSystemMaterialAvailabilityChanged = onChanged;
    }

    public void SetWindowMaterial(WindowMaterial material)
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _currentMaterial == material)
        {
            return;
        }

        _currentMaterial = material;
        EnsureWindowMaterialViewMatchesPolicy();
    }

    public void SetSystemMaterialCapabilityEnabled(bool enabled)
    {
        if (_systemMaterialCapabilityEnabled == enabled)
        {
            return;
        }

        _systemMaterialCapabilityEnabled = enabled;
        EnsureWindowMaterialViewMatchesPolicy();
        _systemMaterialProvider?.BumpAvailabilityEpoch();
        _onSystemMaterialAvailabilityChanged?.Invoke();
    }

    public void SetEdrCapabilityEnabled(bool enabled)
    {
        if (_edrCapabilityEnabled == enabled)
        {
            return;
        }

        float prevHeadroom = CurrentEdrHeadroom;
        _edrCapabilityEnabled = enabled;

        if (Volatile.Read(ref _disposedFlag) == 0 && _metalLayer != 0 && _edrRequested)
        {
            // Keep colorspace intact on an already-created Rgba16Float layer so [0, 1] sRGB gamma
            // remains accurate while wantsExtendedDynamicRangeContent clamps headroom to SDR.
            SetMetalLayerWantsEdr(enabled);
        }

        if (enabled)
        {
            _currentEdrHeadroom = QueryScreenEdrHeadroom();
        }

        float nextHeadroom = CurrentEdrHeadroom;
        if (MathF.Abs(nextHeadroom - prevHeadroom) > 0.001f)
        {
            _onEdrHeadroomChanged?.Invoke(nextHeadroom);
        }
    }

    private static void RegisterMaterialClipViewClass(nint nsViewClass)
    {
        if (nsViewClass == 0 || ObjCRuntime.GetClass("RaviaMaterialClipView") != 0)
        {
            return;
        }

        nint clipCls = ObjCRuntime.AllocateClassPair(nsViewClass, "RaviaMaterialClipView", 0);
        if (clipCls != 0)
        {
            delegate* unmanaged[Cdecl]<nint, nint, ObjCRuntime.CGPoint, nint> hitTestImp = &MaterialClipViewHitTestImp;
            _ = ObjCRuntime.AddMethod(
                clipCls,
                ObjCRuntime.RegisterSelector("hitTest:"),
                (nint)hitTestImp,
                "@@:{CGPoint=dd}");
            ObjCRuntime.RegisterClassPair(clipCls);
        }
    }

    private static void RegisterSystemMaterialAndEdrDelegateMethods(nint delegateCls)
    {
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> screenChangedImp = &WindowScreenChangedImp;
        _ = ObjCRuntime.AddMethod(
            delegateCls,
            ObjCRuntime.RegisterSelector("windowDidChangeScreen:"),
            (nint)screenChangedImp,
            "v@:@");
        _ = ObjCRuntime.AddMethod(
            delegateCls,
            ObjCRuntime.RegisterSelector("windowDidChangeScreenProperties:"),
            (nint)screenChangedImp,
            "v@:@");
        _ = ObjCRuntime.AddMethod(
            delegateCls,
            ObjCRuntime.RegisterSelector("raviaScreenParametersChanged:"),
            (nint)screenChangedImp,
            "v@:@");
    }

    private void InitializeSystemMaterialAndEdr(WindowOptions options)
    {
        _clsRaviaMaterialClipView = ObjCRuntime.GetClass("RaviaMaterialClipView");
        _clsNSVisualEffectView = ObjCRuntime.GetClass("NSVisualEffectView");
        _clsNSGlassEffectView = ObjCRuntime.GetClass("NSGlassEffectView");
        _clsNSColor = ObjCRuntime.GetClass("NSColor");
        _clsNSScreen = ObjCRuntime.GetClass("NSScreen");
        _selSetMaterial = ObjCRuntime.RegisterSelector("setMaterial:");
        _selSetBlendingMode = ObjCRuntime.RegisterSelector("setBlendingMode:");
        _selSetState = ObjCRuntime.RegisterSelector("setState:");
        _selSetStyle = ObjCRuntime.RegisterSelector("setStyle:");
        _selSetCornerRadius = ObjCRuntime.RegisterSelector("setCornerRadius:");
        _selSetMaskedCorners = ObjCRuntime.RegisterSelector("setMaskedCorners:");
        _selSetBackgroundColor = ObjCRuntime.RegisterSelector("setBackgroundColor:");
        _selClearColor = ObjCRuntime.RegisterSelector("clearColor");
        _selWindowBackgroundColor = ObjCRuntime.RegisterSelector("windowBackgroundColor");
        _selInvalidateShadow = ObjCRuntime.RegisterSelector("invalidateShadow");
        _selSetWantsEdr = ObjCRuntime.RegisterSelector("setWantsExtendedDynamicRangeContent:");
        _selSetColorspace = ObjCRuntime.RegisterSelector("setColorspace:");
        _selScreen = ObjCRuntime.RegisterSelector("screen");
        _selMainScreen = ObjCRuntime.RegisterSelector("mainScreen");
        _selMaxEdrValue = ObjCRuntime.RegisterSelector("maximumExtendedDynamicRangeColorComponentValue");

        if (_metalLayer == 0)
        {
            _systemMaterialCapabilityEnabled = false;
            _edrCapabilityEnabled = false;
        }

        _systemMaterialProvider = new MacOsSystemMaterialProvider(this);
        _currentMaterial = options.Material;
        EnsureWindowMaterialViewMatchesPolicy();

        _edrRequested = options.EnableEdr && _metalLayer != 0;
        if (_edrRequested && _metalLayer != 0)
        {
            // Cross-lane A6a <-> D6a contract: configure both wantsExtendedDynamicRangeContent and
            // kCGColorSpaceExtendedSRGB strictly before RaviaGpuSurface creates the Metal swapchain.
            SetMetalLayerWantsEdr(true);
            ApplyExtendedSrgbColorSpaceToMetalLayer();
        }

        _currentEdrHeadroom = _metalLayer != 0 ? QueryScreenEdrHeadroom() : 1.0f;
        RegisterScreenParametersObserver();
    }

    private void RegisterScreenParametersObserver()
    {
        if (_delegate == 0)
        {
            return;
        }

        nint ncCls = ObjCRuntime.GetClass("NSNotificationCenter");
        if (ncCls == 0)
        {
            return;
        }

        nint nc = ObjCRuntime.MsgSend_IntPtr(ncCls, ObjCRuntime.RegisterSelector("defaultCenter"));
        if (nc == 0)
        {
            return;
        }

        _screenNotificationCenter = nc;
        nint notifName = ObjCRuntime.CreateNSString("NSApplicationDidChangeScreenParametersNotification");
        ObjCRuntime.MsgSend_Void_IntPtr_IntPtr_IntPtr_IntPtr(
            nc,
            ObjCRuntime.RegisterSelector("addObserver:selector:name:object:"),
            _delegate,
            ObjCRuntime.RegisterSelector("raviaScreenParametersChanged:"),
            notifName,
            0);
        _screenObserverRegistered = true;
    }

    private void ReleaseSystemMaterialAndEdr()
    {
        _onEdrHeadroomChanged = null;
        _onSystemMaterialAvailabilityChanged = null;

        if (_screenObserverRegistered && _screenNotificationCenter != 0 && _delegate != 0)
        {
            ObjCRuntime.MsgSend_Void_IntPtr(
                _screenNotificationCenter,
                ObjCRuntime.RegisterSelector("removeObserver:"),
                _delegate);
        }

        _screenObserverRegistered = false;
        _screenNotificationCenter = 0;

        ReleaseWindowMaterialViews();
        _systemMaterialProvider?.Dispose();
        _systemMaterialProvider = null;
    }

    private void DisableSystemMaterialAndEdrForCpuPresentation(float prevHeadroom)
    {
        _systemMaterialCapabilityEnabled = false;
        _edrCapabilityEnabled = false;
        _edrRequested = false;
        _currentEdrHeadroom = 1.0f;

        bool wasTransparent = _windowTransparentApplied;
        ReleaseWindowMaterialViews();
        if (wasTransparent && _window != 0)
        {
            ObjCRuntime.MsgSend_Void_Bool(_window, _selSetOpaque, true);
            if (_clsNSColor != 0)
            {
                nint bgColor = ObjCRuntime.MsgSend_IntPtr(_clsNSColor, _selWindowBackgroundColor);
                if (bgColor != 0)
                {
                    ObjCRuntime.MsgSend_Void_IntPtr(_window, _selSetBackgroundColor, bgColor);
                }
            }

            ObjCRuntime.MsgSend_Void(_window, _selInvalidateShadow);
        }

        _systemMaterialProvider?.BumpAvailabilityEpoch();
        _onSystemMaterialAvailabilityChanged?.Invoke();
        if (MathF.Abs(1.0f - prevHeadroom) > 0.001f)
        {
            _onEdrHeadroomChanged?.Invoke(1.0f);
        }
    }

    private void OnAccessibilityPreferencesChangedForMaterials()
    {
        EnsureWindowMaterialViewMatchesPolicy();
        _systemMaterialProvider?.BumpAvailabilityEpoch();
        _onSystemMaterialAvailabilityChanged?.Invoke();
    }

    private void SyncWindowMaterialViewFrameInTransaction(ObjCRuntime.CGRect bounds)
    {
        if (_windowMaterialClipView != 0)
        {
            ObjCRuntime.MsgSend_Void_CGRect(_windowMaterialClipView, _selSetFrame, bounds);
            EnsureWindowMaterialClipLayerConfigured();
        }

        if (_windowMaterialView != 0)
        {
            var localBounds = new ObjCRuntime.CGRect(0, 0, bounds.Size.Width, bounds.Size.Height);
            ObjCRuntime.MsgSend_Void_CGRect(_windowMaterialView, _selSetFrame, localBounds);
        }
    }

    private void SyncWindowBackdropAndWindowOpacity(bool windowMaterialVisible, bool anyVisibleMaterialUnderlay)
    {
        _windowMaterialBackdropVisible = windowMaterialVisible;
        if (_windowMaterialClipView != 0)
        {
            if (windowMaterialVisible)
            {
                EnsureWindowMaterialClipLayerConfigured();
            }

            ObjCRuntime.MsgSend_Void_Bool(_windowMaterialClipView, _selSetHidden, !windowMaterialVisible);
        }

        bool wantTransparentWindow = windowMaterialVisible || anyVisibleMaterialUnderlay;
        if (wantTransparentWindow == _windowTransparentApplied || _window == 0)
        {
            return;
        }

        _windowTransparentApplied = wantTransparentWindow;
        ObjCRuntime.MsgSend_Void_Bool(_window, _selSetOpaque, !wantTransparentWindow);
        if (_clsNSColor != 0)
        {
            nint bgColor = ObjCRuntime.MsgSend_IntPtr(
                _clsNSColor,
                wantTransparentWindow ? _selClearColor : _selWindowBackgroundColor);
            if (bgColor != 0)
            {
                ObjCRuntime.MsgSend_Void_IntPtr(_window, _selSetBackgroundColor, bgColor);
            }
        }

        ObjCRuntime.MsgSend_Void(_window, _selInvalidateShadow);
    }

    private void EnsureWindowMaterialViewMatchesPolicy()
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _view == 0)
        {
            return;
        }

        MacOsMaterialResolution resolved = MacOsMaterialPolicy.Resolve(
            _currentMaterial,
            glassClassAvailable: _clsNSGlassEffectView != 0,
            systemMaterialCapabilityEnabled: _systemMaterialCapabilityEnabled && _metalLayer != 0,
            degradeGlass: _accessibilityPreferences.ShouldDegradeGlass);

        if (!resolved.IsActive)
        {
            // Keep OnNativeHostsSyncedInternal -> SyncWindowBackdropAndWindowOpacity as the single
            // authority for hiding _windowMaterialClipView atomically with _metalLayer.opaque and
            // NSWindow.opaque so disabling a window material never exposes a 1-frame transparent hole.
            return;
        }

        ObjCRuntime.CGRect bounds = ObjCRuntime.MsgSend_CGRect(_view, _selBounds);
        var localBounds = new ObjCRuntime.CGRect(0, 0, bounds.Size.Width, bounds.Size.Height);

        ObjCRuntime.MsgSend_Void(_clsCATransaction, _selBegin);
        try
        {
            ObjCRuntime.MsgSend_Void_Bool(_clsCATransaction, _selSetDisableActions, true);
            if (_windowMaterialClipView == 0)
            {
                nint clipCls = _clsRaviaMaterialClipView != 0 ? _clsRaviaMaterialClipView : _clsNSView;
                _windowMaterialClipView = ObjCRuntime.MsgSend_IntPtr_CGRect(
                    ObjCRuntime.MsgSend_IntPtr(clipCls, _selOverlayAlloc),
                    _selInitWithFrame,
                    bounds);
                ObjCRuntime.MsgSend_Void_Bool(_windowMaterialClipView, _selSetWantsLayer, true);
                // Stay hidden until FrameLoopController confirms transparent swapchain activation.
                ObjCRuntime.MsgSend_Void_Bool(_windowMaterialClipView, _selSetHidden, !_windowMaterialBackdropVisible);
                ObjCRuntime.MsgSend_Void_IntPtr(_view, _selAddSubview, _windowMaterialClipView);
                EnsureWindowMaterialClipLayerConfigured();
            }

            if (_windowMaterialView != 0 && _windowMaterialViewKind != resolved.ViewKind)
            {
                ObjCRuntime.MsgSend_Void(_windowMaterialView, _selRemoveFromSuperview);
                ObjCRuntime.MsgSend_Void(_windowMaterialView, _selRelease);
                _windowMaterialView = 0;
                _windowMaterialViewKind = MacOsMaterialViewKind.None;
            }

            if (_windowMaterialView == 0)
            {
                _windowMaterialView = CreateRetainedMaterialView(in resolved, localBounds);
                _windowMaterialViewKind = _windowMaterialView != 0 ? resolved.ViewKind : MacOsMaterialViewKind.None;
                if (_windowMaterialView != 0)
                {
                    ObjCRuntime.MsgSend_Void_IntPtr(_windowMaterialClipView, _selAddSubview, _windowMaterialView);
                }
            }
            else
            {
                ConfigureMaterialView(_windowMaterialView, in resolved);
            }
        }
        finally
        {
            ObjCRuntime.MsgSend_Void(_clsCATransaction, _selCommit);
        }
    }

    private void ConfigureMaterialClipLayer(nint clipLayer, double zPosition)
    {
        ObjCRuntime.MsgSend_Void_Bool(clipLayer, _selSetMasksToBounds, true);
        ObjCRuntime.MsgSend_Void_Double(clipLayer, _selSetZPosition, zPosition);
    }

    private void EnsureWindowMaterialClipLayerConfigured()
    {
        if (_windowMaterialClipLayer != 0 || _windowMaterialClipView == 0)
        {
            return;
        }

        nint clipLayer = ObjCRuntime.MsgSend_IntPtr(_windowMaterialClipView, _selLayer);
        if (clipLayer != 0)
        {
            ConfigureMaterialClipLayer(clipLayer, WindowMaterialZPosition);
            _windowMaterialClipLayer = clipLayer;
        }
    }

    private void ReleaseWindowMaterialViews()
    {
        if (_windowMaterialView != 0)
        {
            ObjCRuntime.MsgSend_Void(_windowMaterialView, _selRemoveFromSuperview);
            ObjCRuntime.MsgSend_Void(_windowMaterialView, _selRelease);
            _windowMaterialView = 0;
        }

        if (_windowMaterialClipView != 0)
        {
            ObjCRuntime.MsgSend_Void(_windowMaterialClipView, _selRemoveFromSuperview);
            ObjCRuntime.MsgSend_Void(_windowMaterialClipView, _selRelease);
            _windowMaterialClipView = 0;
        }

        _windowMaterialClipLayer = 0;
        _windowMaterialViewKind = MacOsMaterialViewKind.None;
        _windowMaterialBackdropVisible = false;
        _windowTransparentApplied = false;
    }

    private nint CreateRetainedMaterialView(in MacOsMaterialResolution resolved, ObjCRuntime.CGRect frame)
    {
        nint cls = resolved.ViewKind == MacOsMaterialViewKind.GlassEffectView
            ? _clsNSGlassEffectView
            : _clsNSVisualEffectView;
        if (cls == 0)
        {
            return 0;
        }

        nint view = ObjCRuntime.MsgSend_IntPtr_CGRect(
            ObjCRuntime.MsgSend_IntPtr(cls, _selOverlayAlloc),
            _selInitWithFrame,
            frame);
        if (view != 0)
        {
            ConfigureMaterialView(view, in resolved);
        }

        return view;
    }

    private void ConfigureMaterialView(nint view, in MacOsMaterialResolution resolved)
    {
        if (view == 0)
        {
            return;
        }

        if (resolved.ViewKind == MacOsMaterialViewKind.GlassEffectView)
        {
            if (ObjCRuntime.MsgSend_Bool_IntPtr(view, _selRespondsToSelectorOverlay, _selSetStyle))
            {
                ObjCRuntime.MsgSend_Void_Nint(view, _selSetStyle, resolved.NsGlassEffectStyle);
            }

            return;
        }

        if (resolved.ViewKind == MacOsMaterialViewKind.VisualEffectView)
        {
            ObjCRuntime.MsgSend_Void_Nint(view, _selSetMaterial, resolved.NsVisualEffectMaterial);
            ObjCRuntime.MsgSend_Void_Nint(view, _selSetBlendingMode, MacOsMaterialPolicy.NsVisualEffectBlendingModeBehindWindow);
            ObjCRuntime.MsgSend_Void_Nint(view, _selSetState, MacOsMaterialPolicy.NsVisualEffectStateFollowsWindowActiveState);
        }
    }

    private void SetMetalLayerWantsEdr(bool wantsEdr)
    {
        if (_metalLayer == 0 || _selSetWantsEdr == 0)
        {
            return;
        }

        if (ObjCRuntime.MsgSend_Bool_IntPtr(_metalLayer, _selRespondsToSelectorOverlay, _selSetWantsEdr))
        {
            ObjCRuntime.MsgSend_Void_Bool(_metalLayer, _selSetWantsEdr, wantsEdr);
        }
    }

    private void ApplyExtendedSrgbColorSpaceToMetalLayer()
    {
        if (_metalLayer == 0 || _selSetColorspace == 0 ||
            !ObjCRuntime.MsgSend_Bool_IntPtr(_metalLayer, _selRespondsToSelectorOverlay, _selSetColorspace))
        {
            return;
        }

        nint cs = ObjCRuntime.TryCreateExtendedSrgbColorSpace();
        if (cs == 0)
        {
            return;
        }

        try
        {
            ObjCRuntime.MsgSend_Void_IntPtr(_metalLayer, _selSetColorspace, cs);
        }
        finally
        {
            ObjCRuntime.CGColorSpaceRelease(cs);
        }
    }

    private float QueryScreenEdrHeadroom()
    {
        nint screen = _window != 0 && _selScreen != 0
            ? ObjCRuntime.MsgSend_IntPtr(_window, _selScreen)
            : 0;
        if (screen == 0 && _clsNSScreen != 0 && _selMainScreen != 0)
        {
            screen = ObjCRuntime.MsgSend_IntPtr(_clsNSScreen, _selMainScreen);
        }

        if (screen == 0 || _selMaxEdrValue == 0 ||
            !ObjCRuntime.MsgSend_Bool_IntPtr(screen, _selRespondsToSelectorOverlay, _selMaxEdrValue))
        {
            return 1.0f;
        }

        double raw = ObjCRuntime.MsgSend_Double(screen, _selMaxEdrValue);
        return MacOsMaterialPolicy.SanitizeEdrHeadroom(raw);
    }

    private void NotifyScreenParametersChangedFromAppKit()
    {
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            return;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            float prevReported = CurrentEdrHeadroom;
            _currentEdrHeadroom = QueryScreenEdrHeadroom();
            float nextReported = CurrentEdrHeadroom;
            if (MathF.Abs(nextReported - prevReported) > 0.001f)
            {
                _onEdrHeadroomChanged?.Invoke(nextReported);
            }
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint MaterialClipViewHitTestImp(nint self, nint cmd, ObjCRuntime.CGPoint point)
    {
        _ = self;
        _ = cmd;
        _ = point;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void WindowScreenChangedImp(nint self, nint cmd, nint notification)
    {
        _ = cmd;
        _ = notification;
        try
        {
            if (MacOsWindowRegistry.TryGetByDelegate(self, out MacOsWindowBackend? inst))
            {
                inst.NotifyScreenParametersChangedFromAppKit();
            }
        }
        catch
        {
            // Never allow managed exceptions to unwind across the Objective-C ABI boundary.
        }
    }

    /// <summary>
    /// Pooled zero-GC macOS <see cref="ISystemMaterialProvider"/> keyed by
    /// <c>(ComponentId, StableKey, MacOsMaterialViewKind)</c> with bounded free-list view recycling.
    /// </summary>
    [ExcludeFromCodeCoverage]
    private sealed class MacOsSystemMaterialProvider : ISystemMaterialProvider, IDisposable
    {
        private struct Slot
        {
            public bool InUse;
            public ComponentId ComponentId;
            public uint StableKey;
            public MacOsMaterialViewKind ViewKind;
            public WindowMaterial Material;
            public MacOsMaterialUnderlaySurface? Surface;
        }

        private readonly MacOsWindowBackend _owner;
        private Slot[] _slots = new Slot[8];
        private readonly nint[] _recycledVisualViews = new nint[MaxRecycledMaterialViewsPerKind];
        private int _recycledVisualCount;
        private readonly nint[] _recycledGlassViews = new nint[MaxRecycledMaterialViewsPerKind];
        private int _recycledGlassCount;
        private uint _availabilityEpoch = 1u;
        private bool _disposed;

        public MacOsSystemMaterialProvider(MacOsWindowBackend owner) => _owner = owner;

        public bool IsSupported => !_disposed && _owner.IsSystemMaterialSupported;

        public uint AvailabilityEpoch => _availabilityEpoch;

        public void BumpAvailabilityEpoch()
        {
            unchecked
            {
                _availabilityEpoch++;
                if (_availabilityEpoch == 0u)
                {
                    _availabilityEpoch = 1u;
                }
            }
        }

        public bool TryAcquireMaterialSurface(
            ComponentId componentId,
            uint stableKey,
            WindowMaterial material,
            [MaybeNullWhen(false)] out INativeHostSurface surface)
        {
            if (_disposed || !IsSupported)
            {
                surface = null;
                return false;
            }

            MacOsMaterialResolution resolved = MacOsMaterialPolicy.Resolve(
                material,
                glassClassAvailable: _owner._clsNSGlassEffectView != 0,
                systemMaterialCapabilityEnabled: _owner._systemMaterialCapabilityEnabled,
                degradeGlass: _owner._accessibilityPreferences.ShouldDegradeGlass);
            if (!resolved.IsActive)
            {
                surface = null;
                return false;
            }

            int freeIdx = -1;
            for (int i = 0; i < _slots.Length; i++)
            {
                ref Slot slot = ref _slots[i];
                if (!slot.InUse)
                {
                    if (freeIdx < 0)
                    {
                        freeIdx = i;
                    }

                    continue;
                }

                if (slot.ComponentId == componentId &&
                    slot.StableKey == stableKey &&
                    slot.ViewKind == resolved.ViewKind &&
                    slot.Surface is not null)
                {
                    if (slot.Material != material)
                    {
                        slot.Material = material;
                        _owner.ConfigureMaterialView(slot.Surface.NativeViewHandle, in resolved);
                    }

                    surface = slot.Surface;
                    return true;
                }
            }

            nint viewHandle = AcquireOrCreateView(in resolved);
            if (viewHandle == 0)
            {
                surface = null;
                return false;
            }

            if (freeIdx < 0)
            {
                freeIdx = _slots.Length;
                Array.Resize(ref _slots, _slots.Length * 2);
            }

            var newSurface = new MacOsMaterialUnderlaySurface(this, _owner, freeIdx, resolved.ViewKind, viewHandle);
            _slots[freeIdx] = new Slot
            {
                InUse = true,
                ComponentId = componentId,
                StableKey = stableKey,
                ViewKind = resolved.ViewKind,
                Material = material,
                Surface = newSurface,
            };
            surface = newSurface;
            return true;
        }

        internal void OnSurfaceDetached(
            MacOsMaterialUnderlaySurface surface,
            int slotIndex,
            MacOsMaterialViewKind viewKind,
            nint viewHandle)
        {
            if ((uint)slotIndex < (uint)_slots.Length &&
                _slots[slotIndex].InUse &&
                ReferenceEquals(_slots[slotIndex].Surface, surface))
            {
                _slots[slotIndex] = default;
            }

            if (viewHandle == 0)
            {
                return;
            }

            if (_disposed)
            {
                ObjCRuntime.MsgSend_Void(viewHandle, _owner._selRelease);
                return;
            }

            if (viewKind == MacOsMaterialViewKind.GlassEffectView)
            {
                if (_recycledGlassCount < _recycledGlassViews.Length)
                {
                    _recycledGlassViews[_recycledGlassCount++] = viewHandle;
                    return;
                }
            }
            else if (viewKind == MacOsMaterialViewKind.VisualEffectView)
            {
                if (_recycledVisualCount < _recycledVisualViews.Length)
                {
                    _recycledVisualViews[_recycledVisualCount++] = viewHandle;
                    return;
                }
            }

            ObjCRuntime.MsgSend_Void(viewHandle, _owner._selRelease);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].InUse && _slots[i].Surface is { } s)
                {
                    s.ReleaseViewImmediately();
                }

                _slots[i] = default;
            }

            for (int i = 0; i < _recycledVisualCount; i++)
            {
                if (_recycledVisualViews[i] != 0)
                {
                    ObjCRuntime.MsgSend_Void(_recycledVisualViews[i], _owner._selRelease);
                    _recycledVisualViews[i] = 0;
                }
            }

            _recycledVisualCount = 0;
            for (int i = 0; i < _recycledGlassCount; i++)
            {
                if (_recycledGlassViews[i] != 0)
                {
                    ObjCRuntime.MsgSend_Void(_recycledGlassViews[i], _owner._selRelease);
                    _recycledGlassViews[i] = 0;
                }
            }

            _recycledGlassCount = 0;
        }

        private nint AcquireOrCreateView(in MacOsMaterialResolution resolved)
        {
            nint recycled = 0;
            if (resolved.ViewKind == MacOsMaterialViewKind.GlassEffectView && _recycledGlassCount > 0)
            {
                recycled = _recycledGlassViews[--_recycledGlassCount];
                _recycledGlassViews[_recycledGlassCount] = 0;
            }
            else if (resolved.ViewKind == MacOsMaterialViewKind.VisualEffectView && _recycledVisualCount > 0)
            {
                recycled = _recycledVisualViews[--_recycledVisualCount];
                _recycledVisualViews[_recycledVisualCount] = 0;
            }

            if (recycled != 0)
            {
                _owner.ConfigureMaterialView(recycled, in resolved);
                return recycled;
            }

            return _owner.CreateRetainedMaterialView(in resolved, new ObjCRuntime.CGRect(0, 0, 1, 1));
        }
    }

    [ExcludeFromCodeCoverage]
    private sealed class MacOsMaterialUnderlaySurface : IMacOsUnderlayViewSurface
    {
        private readonly MacOsSystemMaterialProvider _provider;
        private readonly MacOsWindowBackend _owner;
        private readonly int _slotIndex;
        private readonly MacOsMaterialViewKind _viewKind;
        private nint _viewHandle;
        private nint _lastClipLayer;
        private MacOsCornerMask _lastCornerMask;
        private bool _hasCornerMask;

        public MacOsMaterialUnderlaySurface(
            MacOsSystemMaterialProvider provider,
            MacOsWindowBackend owner,
            int slotIndex,
            MacOsMaterialViewKind viewKind,
            nint viewHandle)
        {
            _provider = provider;
            _owner = owner;
            _slotIndex = slotIndex;
            _viewKind = viewKind;
            _viewHandle = viewHandle;
        }

        public nint NativeViewHandle => _viewHandle;

        public bool IsMaterialUnderlay => true;

        public void ApplyMaterialCornerRadius(in Corners radii, nint clipLayer)
        {
            MacOsCornerMask mask = MacOsMaterialPolicy.ResolveCornerMask(in radii);
            if (_hasCornerMask && _lastClipLayer == clipLayer && mask.Equals(_lastCornerMask))
            {
                return;
            }

            _lastClipLayer = clipLayer;
            _lastCornerMask = mask;
            _hasCornerMask = true;

            if (clipLayer != 0)
            {
                ObjCRuntime.MsgSend_Void_Double(clipLayer, _owner._selSetCornerRadius, mask.CornerRadius);
                if (ObjCRuntime.MsgSend_Bool_IntPtr(clipLayer, _owner._selRespondsToSelectorOverlay, _owner._selSetMaskedCorners))
                {
                    ObjCRuntime.MsgSend_Void_Ulong(clipLayer, _owner._selSetMaskedCorners, mask.CaMaskedCorners);
                }
            }

            if (_viewKind == MacOsMaterialViewKind.GlassEffectView &&
                _viewHandle != 0 &&
                ObjCRuntime.MsgSend_Bool_IntPtr(_viewHandle, _owner._selRespondsToSelectorOverlay, _owner._selSetCornerRadius))
            {
                double glassRadius = mask.IsAllFourUniform ? mask.CornerRadius : 0.0;
                ObjCRuntime.MsgSend_Void_Double(_viewHandle, _owner._selSetCornerRadius, glassRadius);
            }
        }

        public void OnDetached()
        {
            nint handle = _viewHandle;
            if (handle == 0)
            {
                return;
            }

            _viewHandle = 0;
            _lastClipLayer = 0;
            _hasCornerMask = false;
            _provider.OnSurfaceDetached(this, _slotIndex, _viewKind, handle);
        }

        internal void ReleaseViewImmediately()
        {
            nint handle = _viewHandle;
            _viewHandle = 0;
            if (handle != 0)
            {
                ObjCRuntime.MsgSend_Void(handle, _owner._selRelease);
            }
        }
    }
}
