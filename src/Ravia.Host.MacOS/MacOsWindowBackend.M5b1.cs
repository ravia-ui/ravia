using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia.Host.MacOS;

internal sealed unsafe partial class MacOsWindowBackend
{
    private const ulong NsEventTypeKeyUp = 11;
    private const ulong NsEventTypeFlagsChanged = 12;
    private const ulong NsEventTypeRotate = 18;
    private const ulong NsEventTypeMagnify = 30;

    // AppKit NSCursor.h (macOS 15.0+): NSCursorFrameResizePosition & NSCursorFrameResizeDirections.
    private const nuint NsCursorFrameResizePositionTopLeft = (1u << 0) | (1u << 1); // NW-SE
    private const nuint NsCursorFrameResizePositionTopRight = (1u << 0) | (1u << 3); // NE-SW
    private const nuint NsCursorFrameResizeDirectionsAll = (1u << 0) | (1u << 1); // Inward | Outward

    private nint _selMagnification;
    private nint _selRotation;
    private nint _selIsARepeat;
    private nint _selSetCursor;
    private nint _selRespondsToSelector;
    private nint _clsNSCursor;

    private Action<PinchInputEvent>? _onPinch;
    private Action<KeyCode, KeyModifiers>? _onKeyUp;
    private Action<KeyModifiers>? _onModifiersChanged;
    private Func<KeyCode, KeyModifiers, bool, bool>? _onKeyDownWithRepeat;
    private Func<KeyCode, KeyModifiers, bool, bool>? _hasMatchingShortcut;

    private CursorStyle _currentCursor = CursorStyle.Default;
    private readonly nint[] _cachedCursors = new nint[13];
    private float _trackpadCumulativeScale = 1f;
    private float _trackpadCumulativeRotation;

    private void InitM5b1Selectors()
    {
        _selMagnification = ObjCRuntime.RegisterSelector("magnification");
        _selRotation = ObjCRuntime.RegisterSelector("rotation");
        _selIsARepeat = ObjCRuntime.RegisterSelector("isARepeat");
        _selSetCursor = ObjCRuntime.RegisterSelector("set");
        _selRespondsToSelector = ObjCRuntime.RegisterSelector("respondsToSelector:");
        _clsNSCursor = ObjCRuntime.GetClass("NSCursor");
    }

    public void SetExtendedInputCallbacks(
        Action<PinchInputEvent>? onPinch,
        Action<KeyCode, KeyModifiers>? onKeyUp,
        Action<KeyModifiers>? onModifiersChanged,
        Func<KeyCode, KeyModifiers, bool, bool>? onKeyDownWithRepeat = null,
        Func<KeyCode, KeyModifiers, bool, bool>? hasMatchingShortcut = null)
    {
        _onPinch = onPinch;
        _onKeyUp = onKeyUp;
        _onModifiersChanged = onModifiersChanged;
        _onKeyDownWithRepeat = onKeyDownWithRepeat;
        _hasMatchingShortcut = hasMatchingShortcut;
    }

    public void SetCursor(CursorStyle cursor)
    {
        CursorStyle normalized = cursor == CursorStyle.Auto ? CursorStyle.Default : cursor;
        if (_currentCursor == normalized)
        {
            return;
        }

        _currentCursor = normalized;
        ApplyCurrentCursor();
    }

    private void ApplyCurrentCursor()
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _clsNSCursor == 0 || _selSetCursor == 0)
        {
            return;
        }

        nint handle = ResolveNsCursor(_currentCursor);
        if (handle != 0)
        {
            ObjCRuntime.MsgSend_Void(handle, _selSetCursor);
        }
    }

    private nint ResolveNsCursor(CursorStyle cursor)
    {
        int idx = (int)cursor;
        if ((uint)idx >= (uint)_cachedCursors.Length)
        {
            idx = (int)CursorStyle.Default;
        }

        nint cached = _cachedCursors[idx];
        if (cached != 0)
        {
            return cached;
        }

        nint handle = ResolveSystemNsCursorHandle(_clsNSCursor, _selRespondsToSelector, cursor);

        if (handle != 0)
        {
            handle = ObjCRuntime.MsgSend_IntPtr(handle, ObjCRuntime.RegisterSelector("retain"));
            _cachedCursors[idx] = handle;
        }

        return handle;
    }

    internal static string ResolveCursorSelector(CursorStyle cursor, out nuint frameResizePosition, out nuint frameResizeDirections)
    {
        switch (cursor)
        {
            case CursorStyle.ResizeNwse:
                frameResizePosition = NsCursorFrameResizePositionTopLeft;
                frameResizeDirections = NsCursorFrameResizeDirectionsAll;
                return "frameResizeCursorFromPosition:inDirections:";
            case CursorStyle.ResizeNesw:
                frameResizePosition = NsCursorFrameResizePositionTopRight;
                frameResizeDirections = NsCursorFrameResizeDirectionsAll;
                return "frameResizeCursorFromPosition:inDirections:";
            default:
                frameResizePosition = 0;
                frameResizeDirections = 0;
                return cursor switch
                {
                    CursorStyle.Pointer => "pointingHandCursor",
                    CursorStyle.Text => "IBeamCursor",
                    CursorStyle.Grab => "openHandCursor",
                    CursorStyle.Grabbing => "closedHandCursor",
                    CursorStyle.Move => "openHandCursor",
                    CursorStyle.Crosshair => "crosshairCursor",
                    CursorStyle.NotAllowed => "operationNotAllowedCursor",
                    CursorStyle.ResizeEw => "resizeLeftRightCursor",
                    CursorStyle.ResizeNs => "resizeUpDownCursor",
                    _ => "arrowCursor",
                };
        }
    }

    internal static nint ResolveSystemNsCursorHandle(nint clsNSCursor, nint selRespondsToSelector, CursorStyle cursor)
    {
        if (clsNSCursor == 0)
        {
            return 0;
        }

        string selName = ResolveCursorSelector(cursor, out nuint frameResizePosition, out nuint frameResizeDirections);
        nint handle = 0;
        nint sel = ObjCRuntime.RegisterSelector(selName);
        if (selRespondsToSelector != 0 &&
            ObjCRuntime.MsgSend_Bool_IntPtr(clsNSCursor, selRespondsToSelector, sel))
        {
            // macOS 15+ public AppKit API: +[NSCursor frameResizeCursorFromPosition:inDirections:]
            // Gracefully falls back to arrowCursor on macOS < 15 when the selector is absent.
            handle = frameResizeDirections != 0
                ? ObjCRuntime.MsgSend_IntPtr_Nuint_Nuint(clsNSCursor, sel, frameResizePosition, frameResizeDirections)
                : ObjCRuntime.MsgSend_IntPtr(clsNSCursor, sel);
        }

        if (handle == 0)
        {
            nint arrowSel = ObjCRuntime.RegisterSelector("arrowCursor");
            handle = ObjCRuntime.MsgSend_IntPtr(clsNSCursor, arrowSel);
        }

        return handle;
    }

    private void ReleaseCachedCursors()
    {
        nint selRelease = ObjCRuntime.RegisterSelector("release");
        for (int i = 0; i < _cachedCursors.Length; i++)
        {
            if (_cachedCursors[i] != 0)
            {
                ObjCRuntime.MsgSend_Void(_cachedCursors[i], selRelease);
                _cachedCursors[i] = 0;
            }
        }
    }

    private bool InvokeKeyDown(KeyCode key, KeyModifiers modifiers, bool isRepeat)
    {
        if (_onKeyDownWithRepeat is not null)
        {
            return _onKeyDownWithRepeat(key, modifiers, isRepeat);
        }

        return _onKeyDown is not null && _onKeyDown(key, modifiers);
    }

    private void HandleKeyUpEvent(nint ev)
    {
        if (_onKeyUp is null)
        {
            return;
        }

        ulong rawMods = ObjCRuntime.MsgSend_Ulong(ev, _selModifierFlags);
        ushort keyCode = ObjCRuntime.MsgSend_Ushort(ev, _selKeyCode);
        KeyModifiers modifiers = TranslateModifiers(rawMods);
        KeyCode mapped = TranslateKeyCodeExtended(keyCode);
        _onKeyUp(mapped, modifiers);
    }

    private void HandleFlagsChangedEvent(nint ev)
    {
        if (_onModifiersChanged is null)
        {
            return;
        }

        ulong rawMods = ObjCRuntime.MsgSend_Ulong(ev, _selModifierFlags);
        _onModifiersChanged(TranslateModifiers(rawMods));
    }

    private void HandleMagnifyOrRotateEvent(nint ev, ulong evType)
    {
        if (_onPinch is null)
        {
            return;
        }

        nint evWindow = ObjCRuntime.MsgSend_IntPtr(ev, _selWindow);
        if (evWindow != _window)
        {
            return;
        }

        ObjCRuntime.CGPoint windowPt = ObjCRuntime.MsgSend_CGPoint(ev, _selLocationInWindow);
        ObjCRuntime.CGPoint viewPt = ObjCRuntime.MsgSend_CGPoint_CGPoint_IntPtr(_view, _selConvertPointFromView, windowPt, 0);
        ObjCRuntime.CGRect bounds = ObjCRuntime.MsgSend_CGRect(_view, _selBounds);
        float logicalX = (float)viewPt.X;
        float logicalY = (float)(bounds.Size.Height - viewPt.Y);

        ulong rawPhase = ObjCRuntime.MsgSend_Ulong(ev, _selPhase);
        GesturePhase phase = TranslateGesturePhase(rawPhase);
        KeyModifiers mods = TranslateModifiers(ObjCRuntime.MsgSend_Ulong(ev, _selModifierFlags));

        if (phase == GesturePhase.Began)
        {
            _trackpadCumulativeScale = 1f;
            _trackpadCumulativeRotation = 0f;
        }

        float scaleDelta = 1f;
        float rotationDelta = 0f;
        if (evType == NsEventTypeMagnify)
        {
            double mag = ObjCRuntime.MsgSend_Double(ev, _selMagnification);
            scaleDelta = MathF.Max(0.01f, 1f + (float)mag);
            _trackpadCumulativeScale = Math.Clamp(_trackpadCumulativeScale * scaleDelta, 0.01f, 100f);
        }
        else if (evType == NsEventTypeRotate)
        {
            // AppKit -[NSEvent rotation] returns 32-bit C float degrees counter-clockwise; negate for clockwise radians.
            float rotDeg = ObjCRuntime.MsgSend_Float(ev, _selRotation);
            if (float.IsFinite(rotDeg))
            {
                rotationDelta = -rotDeg * (MathF.PI / 180f);
                _trackpadCumulativeRotation += rotationDelta;
            }
        }

        var pinch = new PinchInputEvent(
            phase == GesturePhase.None ? GesturePhase.Changed : phase,
            logicalX,
            logicalY,
            scaleDelta: scaleDelta,
            rotationDeltaRadians: rotationDelta,
            deltaX: 0f,
            deltaY: 0f,
            modifiers: mods,
            modality: InputModality.Pointer,
            cumulativeScale: _trackpadCumulativeScale,
            cumulativeRotationRadians: _trackpadCumulativeRotation);
        _onPinch(pinch);

        if (phase is GesturePhase.Ended or GesturePhase.Cancelled)
        {
            _trackpadCumulativeScale = 1f;
            _trackpadCumulativeRotation = 0f;
        }
    }

    private static GesturePhase TranslateGesturePhase(ulong phaseMask)
    {
        if ((phaseMask & (1UL << 0)) != 0) return GesturePhase.Began;
        if ((phaseMask & (1UL << 4)) != 0) return GesturePhase.Cancelled;
        if ((phaseMask & (1UL << 3)) != 0) return GesturePhase.Ended;
        if ((phaseMask & ((1UL << 2) | (1UL << 1))) != 0) return GesturePhase.Changed;
        return GesturePhase.None;
    }

    internal static KeyCode TranslateKeyCodeExtended(ushort macKeyCode) => macKeyCode switch
    {
        0 => KeyCode.A,
        1 => KeyCode.S,
        2 => KeyCode.D,
        3 => KeyCode.F,
        4 => KeyCode.H,
        5 => KeyCode.G,
        6 => KeyCode.Z,
        7 => KeyCode.X,
        8 => KeyCode.C,
        9 => KeyCode.V,
        11 => KeyCode.B,
        12 => KeyCode.Q,
        13 => KeyCode.W,
        14 => KeyCode.E,
        15 => KeyCode.R,
        16 => KeyCode.Y,
        17 => KeyCode.T,
        18 or 83 => KeyCode.Digit1,
        19 or 84 => KeyCode.Digit2,
        20 or 85 => KeyCode.Digit3,
        21 or 86 => KeyCode.Digit4,
        22 or 88 => KeyCode.Digit6,
        23 or 87 => KeyCode.Digit5,
        24 => KeyCode.Equal,
        25 or 92 => KeyCode.Digit9,
        26 or 89 => KeyCode.Digit7,
        27 => KeyCode.Minus,
        28 or 91 => KeyCode.Digit8,
        29 or 82 => KeyCode.Digit0,
        30 => KeyCode.BracketRight,
        31 => KeyCode.O,
        32 => KeyCode.U,
        33 => KeyCode.BracketLeft,
        34 => KeyCode.I,
        35 => KeyCode.P,
        36 or 76 => KeyCode.Enter,
        37 => KeyCode.L,
        38 => KeyCode.J,
        39 => KeyCode.Quote,
        40 => KeyCode.K,
        41 => KeyCode.Semicolon,
        42 => KeyCode.Backslash,
        43 => KeyCode.Comma,
        44 => KeyCode.Slash,
        45 => KeyCode.N,
        46 => KeyCode.M,
        47 => KeyCode.Period,
        48 => KeyCode.Tab,
        49 => KeyCode.Space,
        50 => KeyCode.Backquote,
        51 => KeyCode.Backspace,
        53 => KeyCode.Escape,
        96 => KeyCode.F5,
        97 => KeyCode.F6,
        98 => KeyCode.F7,
        99 => KeyCode.F3,
        100 => KeyCode.F8,
        101 => KeyCode.F9,
        103 => KeyCode.F11,
        109 => KeyCode.F10,
        111 => KeyCode.F12,
        115 => KeyCode.Home,
        116 => KeyCode.PageUp,
        117 => KeyCode.Delete,
        118 => KeyCode.F4,
        119 => KeyCode.End,
        120 => KeyCode.F2,
        121 => KeyCode.PageDown,
        122 => KeyCode.F1,
        123 => KeyCode.Left,
        124 => KeyCode.Right,
        125 => KeyCode.Down,
        126 => KeyCode.Up,
        _ => KeyCode.Unknown,
    };

    private static void RegisterCursorUpdateMethod(nint viewCls)
    {
        delegate* unmanaged[Cdecl]<nint, nint, nint, void> cursorUpdateImp = &CursorUpdateImp;
        _ = ObjCRuntime.AddMethod(
            viewCls,
            ObjCRuntime.RegisterSelector("cursorUpdate:"),
            (nint)cursorUpdateImp,
            "v@:@");
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void CursorUpdateImp(nint self, nint cmd, nint ev)
    {
        _ = self;
        _ = cmd;
        _ = ev;
        try
        {
            if (MacOsWindowRegistry.TryGetByView(self, out MacOsWindowBackend? inst))
            {
                inst.ApplyCurrentCursor();
            }
        }
        catch
        {
            // Never allow managed exceptions to unwind across the Objective-C ABI boundary.
        }
    }
}
