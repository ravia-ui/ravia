namespace Ravia.Host.MacOS;

internal sealed unsafe partial class MacOsWindowBackend
{
    private const ulong NsEventTypeLeftMouseDown = 1;
    private const ulong NsEventTypeLeftMouseUp = 2;
    private const ulong NsEventTypeMouseMoved = 5;
    private const ulong NsEventTypeLeftMouseDragged = 6;
    private const ulong NsEventTypeMouseExited = 9;
    private const ulong NsEventTypeKeyDown = 10;
    private const ulong NsEventTypeApplicationDefined = 15;
    private const ulong NsEventTypeScrollWheel = 22;

    private const ulong NsEventModifierFlagShift = 1UL << 17;
    private const ulong NsEventModifierFlagControl = 1UL << 18;
    private const ulong NsEventModifierFlagOption = 1UL << 19;
    private const ulong NsEventModifierFlagCommand = 1UL << 20;

    private const float DiscreteScrollLineScale = 10f;

    public void PostWakeup()
    {
        if (Volatile.Read(ref _disposedFlag) != 0 || _nsApp == 0 || _clsNSEvent == 0)
        {
            return;
        }

        if (Interlocked.Exchange(ref _wakeupPending, 1) != 0)
        {
            return;
        }

        // Re-check dispose after winning the coalescing race; wrap autoreleased NSEvent in a pool.
        if (Volatile.Read(ref _disposedFlag) != 0)
        {
            Volatile.Write(ref _wakeupPending, 0);
            return;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint wakeupEvent = ObjCRuntime.MsgSend_OtherEvent(
                _clsNSEvent,
                _selOtherEvent,
                NsEventTypeApplicationDefined,
                new ObjCRuntime.CGPoint(0.0, 0.0),
                0UL,
                0.0,
                0,
                0,
                0,
                0,
                0);
            if (wakeupEvent != 0 && Volatile.Read(ref _disposedFlag) == 0)
            {
                ObjCRuntime.MsgSend_Void_IntPtr_Bool(_nsApp, _selPostEvent, wakeupEvent, false);
            }
            else
            {
                Volatile.Write(ref _wakeupPending, 0);
            }
        }
        catch
        {
            Volatile.Write(ref _wakeupPending, 0);
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    private void DispatchEvent(nint ev)
    {
        ulong evType = ObjCRuntime.MsgSend_Ulong(ev, _selType);
        if (evType == NsEventTypeApplicationDefined)
        {
            // Clear coalesced wakeup flag on dequeue (full fence) so mid-drain PostWakeup calls
            // can never leave _wakeupPending stuck at 1 after their event is drained.
            Interlocked.Exchange(ref _wakeupPending, 0);
            return;
        }

        if (evType == NsEventTypeKeyDown)
        {
            ulong rawMods = ObjCRuntime.MsgSend_Ulong(ev, _selModifierFlags);
            ushort keyCode = ObjCRuntime.MsgSend_Ushort(ev, _selKeyCode);

            // Cmd+Q terminates cleanly.
            if ((rawMods & NsEventModifierFlagCommand) != 0 && keyCode == 12)
            {
                _shouldClose = true;
                return;
            }

            KeyModifiers modifiers = TranslateModifiers(rawMods);
            KeyCode mapped = TranslateKeyCode(keyCode);
            if (mapped != KeyCode.Unknown &&
                (modifiers & (KeyModifiers.Meta | KeyModifiers.Control)) == 0)
            {
                _onKeyDown?.Invoke(mapped, modifiers);
                return;
            }

            ObjCRuntime.MsgSend_Void_IntPtr(_nsApp, _selSendEvent, ev);
            // AppKit nested modal loops inside sendEvent: can consume ApplicationDefined directly.
            Interlocked.Exchange(ref _wakeupPending, 0);
            return;
        }

        if (_onPointer is not null)
        {
            switch (evType)
            {
                case NsEventTypeLeftMouseDown:
                case NsEventTypeLeftMouseUp:
                case NsEventTypeMouseMoved:
                case NsEventTypeLeftMouseDragged:
                case NsEventTypeMouseExited:
                case NsEventTypeScrollWheel:
                    HandlePointerAppKitEvent(ev, evType);
                    break;
            }
        }

        // Forward non-key events to AppKit so native window activation, titlebar drag, and close work seamlessly.
        ObjCRuntime.MsgSend_Void_IntPtr(_nsApp, _selSendEvent, ev);
        // AppKit nested modal loops (live-resize, titlebar drag, menu tracking) inside sendEvent:
        // can dequeue ApplicationDefined events directly; clear _wakeupPending so future PostWakeup calls never stall.
        Interlocked.Exchange(ref _wakeupPending, 0);
    }

    private void HandlePointerAppKitEvent(nint ev, ulong evType)
    {
        nint evWindow = ObjCRuntime.MsgSend_IntPtr(ev, _selWindow);
        if (evWindow != _window)
        {
            return;
        }

        KeyModifiers mods = TranslateModifiers(ObjCRuntime.MsgSend_Ulong(ev, _selModifierFlags));
        if (evType == NsEventTypeMouseExited)
        {
            if (!_primaryPressed)
            {
                _onPointer?.Invoke(new PointerInputEvent(PointerEventKind.Leave, modifiers: mods));
            }

            return;
        }

        ObjCRuntime.CGPoint windowPt = ObjCRuntime.MsgSend_CGPoint(ev, _selLocationInWindow);
        ObjCRuntime.CGPoint viewPt = ObjCRuntime.MsgSend_CGPoint_CGPoint_IntPtr(_view, _selConvertPointFromView, windowPt, 0);
        ObjCRuntime.CGRect bounds = ObjCRuntime.MsgSend_CGRect(_view, _selBounds);

        float logicalX = (float)viewPt.X;
        float logicalY = (float)(bounds.Size.Height - viewPt.Y);
        bool inViewBounds =
            viewPt.X >= 0.0 && viewPt.X <= bounds.Size.Width &&
            viewPt.Y >= 0.0 && viewPt.Y <= bounds.Size.Height;

        switch (evType)
        {
            case NsEventTypeLeftMouseDown:
                if (inViewBounds)
                {
                    _primaryPressed = true;
                    _onPointer?.Invoke(new PointerInputEvent(
                        PointerEventKind.Down,
                        logicalX,
                        logicalY,
                        PointerButton.Primary,
                        mods));
                }

                break;

            case NsEventTypeLeftMouseUp:
                if (_primaryPressed || inViewBounds)
                {
                    _primaryPressed = false;
                    _onPointer?.Invoke(new PointerInputEvent(
                        PointerEventKind.Up,
                        logicalX,
                        logicalY,
                        PointerButton.Primary,
                        mods));
                }

                break;

            case NsEventTypeMouseMoved:
                if (inViewBounds)
                {
                    _onPointer?.Invoke(new PointerInputEvent(
                        PointerEventKind.Move,
                        logicalX,
                        logicalY,
                        PointerButton.None,
                        mods));
                }

                break;

            case NsEventTypeLeftMouseDragged:
                if (_primaryPressed || inViewBounds)
                {
                    _onPointer?.Invoke(new PointerInputEvent(
                        PointerEventKind.Move,
                        logicalX,
                        logicalY,
                        PointerButton.Primary,
                        mods));
                }

                break;

            case NsEventTypeScrollWheel:
                if (inViewBounds)
                {
                    bool precise = ObjCRuntime.MsgSend_Bool(ev, _selHasPreciseScrollingDeltas);
                    float scale = precise ? 1f : DiscreteScrollLineScale;
                    float dx = (float)ObjCRuntime.MsgSend_Double(ev, _selScrollingDeltaX) * scale;
                    float dy = (float)ObjCRuntime.MsgSend_Double(ev, _selScrollingDeltaY) * scale;
                    _onPointer?.Invoke(new PointerInputEvent(
                        PointerEventKind.Scroll,
                        logicalX,
                        logicalY,
                        PointerButton.None,
                        mods,
                        dx,
                        dy));
                }

                break;
        }
    }

    private static KeyModifiers TranslateModifiers(ulong rawMods)
    {
        KeyModifiers result = KeyModifiers.None;
        if ((rawMods & NsEventModifierFlagShift) != 0) result |= KeyModifiers.Shift;
        if ((rawMods & NsEventModifierFlagControl) != 0) result |= KeyModifiers.Control;
        if ((rawMods & NsEventModifierFlagOption) != 0) result |= KeyModifiers.Alt;
        if ((rawMods & NsEventModifierFlagCommand) != 0) result |= KeyModifiers.Meta;
        return result;
    }

    private static KeyCode TranslateKeyCode(ushort macKeyCode) => macKeyCode switch
    {
        17 => KeyCode.T,
        12 => KeyCode.Q,
        53 => KeyCode.Escape,
        49 => KeyCode.Space,
        36 or 76 => KeyCode.Enter, // Return or Numpad Enter
        48 => KeyCode.Tab,
        123 => KeyCode.Left,
        124 => KeyCode.Right,
        126 => KeyCode.Up,
        125 => KeyCode.Down,
        51 => KeyCode.Backspace,
        _ => KeyCode.Unknown,
    };
}
