namespace Ravia.Host.MacOS;

internal sealed unsafe partial class MacOsWindowBackend
{
    private const ulong NsEventTypeLeftMouseDown = 1;
    private const ulong NsEventTypeLeftMouseUp = 2;
    private const ulong NsEventTypeRightMouseDown = 3;
    private const ulong NsEventTypeRightMouseUp = 4;
    private const ulong NsEventTypeMouseMoved = 5;
    private const ulong NsEventTypeLeftMouseDragged = 6;
    private const ulong NsEventTypeRightMouseDragged = 7;
    private const ulong NsEventTypeMouseExited = 9;
    private const ulong NsEventTypeKeyDown = 10;
    private const ulong NsEventTypeApplicationDefined = 15;
    private const ulong NsEventTypeScrollWheel = 22;

    private const ulong NsEventModifierFlagShift = 1UL << 17;
    private const ulong NsEventModifierFlagControl = 1UL << 18;
    private const ulong NsEventModifierFlagOption = 1UL << 19;
    private const ulong NsEventModifierFlagCommand = 1UL << 20;

    private const float DiscreteScrollLineScale = 40f;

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

    internal void DispatchEvent(nint ev)
    {
        ulong evType = ObjCRuntime.MsgSend_Ulong(ev, _selType);
        if (evType == NsEventTypeApplicationDefined)
        {
            // Clear coalesced wakeup flag on dequeue (full fence) so mid-drain PostWakeup calls
            // can never leave _wakeupPending stuck at 1 after their event is drained.
            Interlocked.Exchange(ref _wakeupPending, 0);
            return;
        }

        // Route via MacOsWindowRegistry: if ev targets a non-Ravia NSWindow (e.g., NSOpenPanel,
        // NSSavePanel, NSPrintPanel, Touch ID sheet), forward straight to AppKit without stealing input.
        nint evWindow = ObjCRuntime.MsgSend_IntPtr(ev, _selWindow);
        if (evWindow != 0 && evWindow != _window)
        {
            if (MacOsWindowRegistry.TryGetByWindow(evWindow, out MacOsWindowBackend? other))
            {
                other.DispatchEventForSelf(ev, evType);
                return;
            }

            ObjCRuntime.MsgSend_Void_IntPtr(_nsApp, _selSendEvent, ev);
            Interlocked.Exchange(ref _wakeupPending, 0);
            return;
        }

        if (evWindow == 0 && _nsApp != 0)
        {
            nint keyWin = ObjCRuntime.MsgSend_IntPtr(_nsApp, ObjCRuntime.RegisterSelector("keyWindow"));
            if (keyWin != 0 && keyWin != _window && MacOsWindowRegistry.TryGetByWindow(keyWin, out MacOsWindowBackend? keyBackend))
            {
                keyBackend.DispatchEventForSelf(ev, evType);
                return;
            }
        }

        DispatchEventForSelf(ev, evType);
    }

    internal void DispatchEventForSelf(nint ev, ulong evType)
    {
        if (_imeTarget is FrameLoopController loop)
        {
            if (evType is NsEventTypeKeyDown or NsEventTypeKeyUp)
            {
                bool down = evType == NsEventTypeKeyDown;
                if (loop.FilterHardwareKey(ObjCRuntime.MsgSend_Ushort(ev, _selKeyCode), down,
                    down && ObjCRuntime.MsgSend_Bool(ev, _selIsARepeat))) return;
            }
            else if (evType == NsEventTypeFlagsChanged)
            {
                if (loop.FilterModifiers(TranslateModifiers(ObjCRuntime.MsgSend_Ulong(ev, _selModifierFlags)))) return;
            }
            else if (loop.InputBlocked && evType is NsEventTypeMagnify or NsEventTypeRotate)
            {
                return;
            }
        }

        if (FilterRelativePointer(ev, evType)) return;

        if (evType == NsEventTypeKeyDown)
        {
            ulong rawMods = ObjCRuntime.MsgSend_Ulong(ev, _selModifierFlags);
            ushort keyCode = ObjCRuntime.MsgSend_Ushort(ev, _selKeyCode);
            bool isRepeat = _selIsARepeat != 0 && ObjCRuntime.MsgSend_Bool(ev, _selIsARepeat);
            if (_overlayCount > 0 && RouteOverlayKey(ev, keyCode, rawMods, isFlagsChanged: false))
            {
                Interlocked.Exchange(ref _wakeupPending, 0);
                return;
            }

            KeyModifiers modifiers = TranslateModifiers(rawMods);
            KeyCode mapped = TranslateKeyCodeExtended(keyCode);
            bool hasMeta = (modifiers & KeyModifiers.Meta) != 0;
            bool textInputFocused = _imeTarget is not null && _imeTarget.GetImeFocusState().IsFocused;

            // 1. Focused <TextInput> editing shortcuts (Cmd+A/C/V/X/Left/Right/Backspace, etc.) take priority.
            bool dispatchedKeyDown = false;
            if (textInputFocused && hasMeta && mapped != KeyCode.Unknown && mapped != KeyCode.Q)
            {
                dispatchedKeyDown = true;
                if (InvokeKeyDown(mapped, modifiers, isRepeat))
                {
                    return;
                }
            }

            // 1b. Active <ShortcutScope> takes precedence before macOS mainMenu equivalents (unmatched chords like Cmd+Q still fall through).
            if (!dispatchedKeyDown &&
                mapped != KeyCode.Unknown &&
                _hasMatchingShortcut is not null &&
                _hasMatchingShortcut(mapped, modifiers, isRepeat))
            {
                dispatchedKeyDown = true;
                if (InvokeKeyDown(mapped, modifiers, isRepeat))
                {
                    return;
                }
            }

            // 2. Route Command chords to native macOS mainMenu (if attached) before fallback handlers.
            if (hasMeta && _nsApp != 0 && _selMainMenu != 0 && _selPerformKeyEquivalent != 0)
            {
                nint mainMenu = ObjCRuntime.MsgSend_IntPtr(_nsApp, _selMainMenu);
                if (mainMenu != 0 && ObjCRuntime.MsgSend_Bool_IntPtr(mainMenu, _selPerformKeyEquivalent, ev))
                {
                    Interlocked.Exchange(ref _wakeupPending, 0);
                    return;
                }
            }

            // 3. Fallback Cmd+Q terminates cleanly when no native menu bar is configured (routing through app-wide close-guards).
            if (hasMeta && keyCode == 12)
            {
                NotifyQuitRequestedFromAppKit();
                return;
            }

            // 3b. Route F12 diagnostics shortcut before AppKit NSTextInputClient (`interpretKeyEvents:`)
            // so overlay / Tap-to-Pick toggles cleanly even when a <TextInput> holds focus.
            if (mapped == KeyCode.F12 && InvokeKeyDown(mapped, modifiers, isRepeat))
            {
                return;
            }

            // 4. When a non-password <TextInput> is focused and no Meta/Control shortcut is held, route
            // through AppKit's NSTextInputClient (`interpretKeyEvents:`) FIRST so dead keys, press-and-hold
            // accents, and CJK candidate-popup navigation work natively.
            if ((modifiers & (KeyModifiers.Meta | KeyModifiers.Control)) == 0 && HandleImeKeyEvent(ev))
            {
                return;
            }

            // 5. Route command/navigation/shortcut keys; if consumed, skip AppKit sendEvent: (prevents beep).
            if (!dispatchedKeyDown && mapped != KeyCode.Unknown && InvokeKeyDown(mapped, modifiers, isRepeat))
            {
                return;
            }

            // 6. Fallback UTF-8 text delivery for password fields or hosts without an IME target.
            if (_onTextInput is not null && (modifiers & (KeyModifiers.Meta | KeyModifiers.Control)) == 0)
            {
                ForwardKeyEventText(ev);
                return;
            }

            ObjCRuntime.MsgSend_Void_IntPtr(_nsApp, _selSendEvent, ev);
            // AppKit nested modal loops inside sendEvent: can consume ApplicationDefined directly.
            Interlocked.Exchange(ref _wakeupPending, 0);
            return;
        }

        if (evType == NsEventTypeKeyUp)
        {
            if (_overlayCount == 0 || !IsFirstResponderInOverlay())
            {
                HandleKeyUpEvent(ev);
            }

            ObjCRuntime.MsgSend_Void_IntPtr(_nsApp, _selSendEvent, ev);
            Interlocked.Exchange(ref _wakeupPending, 0);
            return;
        }

        if (evType == NsEventTypeFlagsChanged)
        {
            if (_overlayCount == 0 || !IsFirstResponderInOverlay())
            {
                HandleFlagsChangedEvent(ev);
            }

            ObjCRuntime.MsgSend_Void_IntPtr(_nsApp, _selSendEvent, ev);
            Interlocked.Exchange(ref _wakeupPending, 0);
            return;
        }

        if (evType is NsEventTypeMagnify or NsEventTypeRotate)
        {
            HandleMagnifyOrRotateEvent(ev, evType);
            ObjCRuntime.MsgSend_Void_IntPtr(_nsApp, _selSendEvent, ev);
            Interlocked.Exchange(ref _wakeupPending, 0);
            return;
        }

        bool isPointerMoveOrDrag = false;
        if (_onPointer is not null)
        {
            switch (evType)
            {
                case NsEventTypeLeftMouseDown:
                case NsEventTypeLeftMouseUp:
                case NsEventTypeRightMouseDown:
                case NsEventTypeRightMouseUp:
                case NsEventTypeMouseMoved:
                case NsEventTypeLeftMouseDragged:
                case NsEventTypeRightMouseDragged:
                case NsEventTypeMouseExited:
                case NsEventTypeScrollWheel:
                    isPointerMoveOrDrag = evType is NsEventTypeMouseMoved or NsEventTypeLeftMouseDragged or NsEventTypeRightMouseDragged;
                    if (HandlePointerAppKitEvent(ev, evType))
                    {
                        Interlocked.Exchange(ref _wakeupPending, 0);
                        return;
                    }

                    break;
            }
        }

        // Forward non-key events to AppKit so native window activation, titlebar drag, and close work seamlessly.
        ObjCRuntime.MsgSend_Void_IntPtr(_nsApp, _selSendEvent, ev);
        if (isPointerMoveOrDrag &&
            _overlayCursorOwner == OverlayTarget.Ravia &&
            _currentCursor != CursorStyle.Default &&
            _currentCursor != CursorStyle.Auto)
        {
            ApplyCurrentCursor();
        }

        // AppKit nested modal loops (live-resize, titlebar drag, menu tracking) inside sendEvent:
        // can dequeue ApplicationDefined events directly; clear _wakeupPending so future PostWakeup calls never stall.
        Interlocked.Exchange(ref _wakeupPending, 0);
    }

    private MacPointerRouting _pointerRouting;

    private bool HandlePointerAppKitEvent(nint ev, ulong evType)
    {
        nint evWindow = ObjCRuntime.MsgSend_IntPtr(ev, _selWindow);
        if (evWindow != _window)
        {
            return false;
        }

        KeyModifiers mods = TranslateModifiers(ObjCRuntime.MsgSend_Ulong(ev, _selModifierFlags));
        if (evType == NsEventTypeMouseExited)
        {
            if (!_primaryPressed && !_secondaryPressed)
            {
                _onPointer?.Invoke(new PointerInputEvent(PointerEventKind.Leave, modifiers: mods));
            }

            return false;
        }

        ObjCRuntime.CGPoint windowPt = ObjCRuntime.MsgSend_CGPoint(ev, _selLocationInWindow);
        bool nativeWidget = (evType is NsEventTypeLeftMouseDown or NsEventTypeRightMouseDown) &&
            IsPointInNativeTitlebarWidget(windowPt);
        ObjCRuntime.CGPoint viewPt = ObjCRuntime.MsgSend_CGPoint_CGPoint_IntPtr(_view, _selConvertPointFromView, windowPt, 0);
        ObjCRuntime.CGRect bounds = ObjCRuntime.MsgSend_CGRect(_view, _selBounds);

        float logicalX = (float)viewPt.X;
        float logicalY = (float)(bounds.Size.Height - viewPt.Y);
        bool inViewBounds =
            viewPt.X >= 0.0 && viewPt.X < bounds.Size.Width &&
            viewPt.Y >= 0.0 && viewPt.Y < bounds.Size.Height;

        if (_imeTarget is FrameLoopController loop)
        {
            var kind = evType switch
            {
                NsEventTypeLeftMouseDown or NsEventTypeRightMouseDown => PointerEventKind.Down,
                NsEventTypeLeftMouseUp or NsEventTypeRightMouseUp => PointerEventKind.Up,
                _ => PointerEventKind.Move,
            };
            var button = evType switch
            {
                NsEventTypeRightMouseDown or NsEventTypeRightMouseUp or NsEventTypeRightMouseDragged => PointerButton.Secondary,
                NsEventTypeLeftMouseDown or NsEventTypeLeftMouseUp or NsEventTypeLeftMouseDragged => PointerButton.Primary,
                _ => PointerButton.None,
            };
            MacPointerRoute route = _pointerRouting.Route(loop, kind, button, inViewBounds && !nativeWidget);
            if (route != MacPointerRoute.Normal) return route == MacPointerRoute.Consume;
        }
        else if (nativeWidget)
        {
            return false;
        }

        if (_overlayCount > 0 && RouteOverlayPointer(evType, logicalX, logicalY, mods))
        {
            // Interactive overlay (e.g. WKWebView) owns this event: deliver it through [NSApp sendEvent:] only.
            return false;
        }

        switch (evType)
        {
            case NsEventTypeLeftMouseDown:
                if (inViewBounds)
                {
                    byte clickCount = (byte)Math.Clamp((long)ObjCRuntime.MsgSend_IntPtr(ev, _selClickCount), 1L, 255L);
                    bool isCtrlSecondary = (mods & KeyModifiers.Control) != 0 &&
                        (mods & (KeyModifiers.Meta | KeyModifiers.Alt)) == 0;
                    bool hitInteractive = !isCtrlSecondary && (_isInteractiveHitTest?.Invoke(logicalX, logicalY) ?? false);

                    if (isCtrlSecondary)
                    {
                        _ctrlSecondaryClickActive = true;
                        _secondaryPressed = true;
                        _onPointer?.Invoke(new PointerInputEvent(
                            PointerEventKind.Down,
                            logicalX,
                            logicalY,
                            PointerButton.Secondary,
                            mods,
                            clickCount: clickCount));
                    }
                    else
                    {
                        _primaryPressed = true;
                        _onPointer?.Invoke(new PointerInputEvent(
                            PointerEventKind.Down,
                            logicalX,
                            logicalY,
                            PointerButton.Primary,
                            mods,
                            clickCount: clickCount));
                        if (ShouldStartCustomTitlebarInteraction(_titleBarStyle, _titleBarInsetHeight, logicalY, clickCount, isCtrlSecondary, hitInteractive) &&
                            TryHandleCustomTitlebarMouseDown(ev, logicalY, clickCount))
                        {
                            return true;
                        }
                    }
                }

                break;

            case NsEventTypeLeftMouseUp:
                if (_ctrlSecondaryClickActive)
                {
                    _ctrlSecondaryClickActive = false;
                    _secondaryPressed = false;
                    _onPointer?.Invoke(new PointerInputEvent(
                        PointerEventKind.Up,
                        logicalX,
                        logicalY,
                        PointerButton.Secondary,
                        mods));
                }
                else if (_primaryPressed || inViewBounds)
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

            case NsEventTypeRightMouseDown:
                if (inViewBounds)
                {
                    _secondaryPressed = true;
                    byte clickCount = (byte)Math.Clamp((long)ObjCRuntime.MsgSend_IntPtr(ev, _selClickCount), 1L, 255L);
                    _onPointer?.Invoke(new PointerInputEvent(
                        PointerEventKind.Down,
                        logicalX,
                        logicalY,
                        PointerButton.Secondary,
                        mods,
                        clickCount: clickCount));
                }

                break;

            case NsEventTypeRightMouseUp:
                if (_secondaryPressed || inViewBounds)
                {
                    _secondaryPressed = false;
                    _onPointer?.Invoke(new PointerInputEvent(
                        PointerEventKind.Up,
                        logicalX,
                        logicalY,
                        PointerButton.Secondary,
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
                if (_ctrlSecondaryClickActive)
                {
                    _onPointer?.Invoke(new PointerInputEvent(
                        PointerEventKind.Move,
                        logicalX,
                        logicalY,
                        PointerButton.Secondary,
                        mods));
                }
                else if (_primaryPressed || inViewBounds)
                {
                    _onPointer?.Invoke(new PointerInputEvent(
                        PointerEventKind.Move,
                        logicalX,
                        logicalY,
                        PointerButton.Primary,
                        mods));
                }

                break;

            case NsEventTypeRightMouseDragged:
                if (_secondaryPressed || inViewBounds)
                {
                    _onPointer?.Invoke(new PointerInputEvent(
                        PointerEventKind.Move,
                        logicalX,
                        logicalY,
                        PointerButton.Secondary,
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
                    ulong rawPhase = ObjCRuntime.MsgSend_Ulong(ev, _selPhase);
                    ulong rawMomentum = ObjCRuntime.MsgSend_Ulong(ev, _selMomentumPhase);
                    ScrollPhase phase = TranslateScrollPhase(rawPhase, rawMomentum);
                    _onPointer?.Invoke(new PointerInputEvent(
                        PointerEventKind.Scroll,
                        logicalX,
                        logicalY,
                        PointerButton.None,
                        mods,
                        dx,
                        dy,
                        phase,
                        precise));
                }

                break;
        }

        return false;
    }

    private void ForwardKeyEventText(nint ev)
    {
        nint nsChars = ObjCRuntime.MsgSend_IntPtr(ev, _selCharacters);
        if (nsChars == 0)
        {
            return;
        }

        byte* utf8Ptr = ObjCRuntime.MsgSend_BytePtr(nsChars, _selUtf8String);
        if (utf8Ptr == null)
        {
            return;
        }

        int len = 0;
        while (len < 128 && utf8Ptr[len] != 0)
        {
            len++;
        }

        if (len == 0)
        {
            return;
        }

        ReadOnlySpan<byte> raw = new(utf8Ptr, len);
        Span<byte> filtered = stackalloc byte[128];
        int outLen = 0;
        int pos = 0;
        while (pos < raw.Length)
        {
            System.Buffers.OperationStatus status = System.Text.Rune.DecodeFromUtf8(raw[pos..], out System.Text.Rune rune, out int consumed);
            if (status != System.Buffers.OperationStatus.Done || consumed <= 0)
            {
                break;
            }

            int scalar = rune.Value;
            // Filter ASCII control characters (0x00..0x1F, 0x7F) and macOS PUA function keys (U+F700..U+F8FF).
            if (scalar >= 0x20 && scalar != 0x7F && (scalar < 0xF700 || scalar > 0xF8FF))
            {
                if (outLen + consumed <= filtered.Length)
                {
                    raw.Slice(pos, consumed).CopyTo(filtered.Slice(outLen, consumed));
                    outLen += consumed;
                }
            }

            pos += consumed;
        }

        if (outLen > 0)
        {
            _onTextInput?.Invoke(filtered[..outLen]);
        }
    }

    private static ScrollPhase TranslateScrollPhase(ulong phaseMask, ulong momentumMask)
    {
        // NSEventPhase bitmask: Began=1<<0, Stationary=1<<1, Changed=1<<2, Ended=1<<3, Cancelled=1<<4, MayBegin=1<<5.
        if (momentumMask != 0)
        {
            if ((momentumMask & ((1UL << 3) | (1UL << 4))) != 0)
            {
                return ScrollPhase.MomentumEnded;
            }

            return ScrollPhase.MomentumChanged;
        }

        if ((phaseMask & (1UL << 0)) != 0) return ScrollPhase.Began;
        if ((phaseMask & (1UL << 4)) != 0) return ScrollPhase.Cancelled;
        if ((phaseMask & (1UL << 3)) != 0) return ScrollPhase.Ended;
        if ((phaseMask & ((1UL << 2) | (1UL << 1))) != 0) return ScrollPhase.Changed;
        return ScrollPhase.None;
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
}
