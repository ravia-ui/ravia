using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia.Host.MacOS;

internal sealed unsafe partial class MacOsEmbeddedMetalView
{
    private void DispatchPointerEvent(nint ev, PointerEventKind kind, PointerButton button)
    {
        FrameLoopController? controller = _controller;
        if (Volatile.Read(ref _disposedFlag) != 0 || _view == 0 || controller is null)
        {
            return;
        }

        if (controller.FilterPointer(kind, button)) return;
        if (kind == PointerEventKind.Down)
        {
            nint win = WindowHandle;
            if (win != 0)
            {
                _ = ObjCRuntime.MsgSend_IntPtr_IntPtr(win, _selMakeFirstResponder, _view);
            }
        }

        ObjCRuntime.CGPoint locInWindow = ObjCRuntime.MsgSend_CGPoint(ev, _selLocationInWindow);
        ObjCRuntime.CGPoint local = ObjCRuntime.MsgSend_CGPoint_CGPoint_IntPtr(_view, _selConvertPointFromView, locInWindow, 0);
        ObjCRuntime.CGRect bounds = ObjCRuntime.MsgSend_CGRect(_view, _selBounds);
        (float logicalX, float logicalY) = RaviaEmbeddedRuntime.ConvertAppKitLocalPointToRavia(local.X, local.Y, bounds.Size.Height);
        KeyModifiers mods = TranslateModifiers(ObjCRuntime.MsgSend_Ulong(ev, _selModifierFlags));

        var evt = new PointerInputEvent(kind, logicalX, logicalY, button, mods);
        _ = controller.DispatchFilteredPointer(in evt);
        _onStepFrame();
        SyncAnimationTimer();
    }

    private void DispatchScrollEvent(nint ev)
    {
        FrameLoopController? controller = _controller;
        if (Volatile.Read(ref _disposedFlag) != 0 || _view == 0 || controller is null || controller.InputBlocked)
        {
            return;
        }

        ObjCRuntime.CGPoint locInWindow = ObjCRuntime.MsgSend_CGPoint(ev, _selLocationInWindow);
        ObjCRuntime.CGPoint local = ObjCRuntime.MsgSend_CGPoint_CGPoint_IntPtr(_view, _selConvertPointFromView, locInWindow, 0);
        ObjCRuntime.CGRect bounds = ObjCRuntime.MsgSend_CGRect(_view, _selBounds);
        (float logicalX, float logicalY) = RaviaEmbeddedRuntime.ConvertAppKitLocalPointToRavia(local.X, local.Y, bounds.Size.Height);
        KeyModifiers mods = TranslateModifiers(ObjCRuntime.MsgSend_Ulong(ev, _selModifierFlags));
        bool precise = ObjCRuntime.MsgSend_Bool(ev, _selHasPreciseScrollingDeltas);
        float scale = precise ? 1f : DiscreteScrollLineScale;
        float dx = (float)ObjCRuntime.MsgSend_Double(ev, _selScrollingDeltaX) * scale;
        float dy = (float)ObjCRuntime.MsgSend_Double(ev, _selScrollingDeltaY) * scale;
        ScrollPhase phase = TranslateScrollPhase(ObjCRuntime.MsgSend_Ulong(ev, _selPhase), ObjCRuntime.MsgSend_Ulong(ev, _selMomentumPhase));

        var evt = new PointerInputEvent(PointerEventKind.Scroll, logicalX, logicalY, PointerButton.None, mods, dx, dy, phase, precise);
        _ = controller.HandlePointerEvent(in evt);
        _onStepFrame();
        SyncAnimationTimer();
    }

    private bool DispatchPerformKeyEquivalent(nint ev)
    {
        FrameLoopController? controller = _controller;
        if (Volatile.Read(ref _disposedFlag) != 0 || _view == 0 || ev == 0 || controller is null)
        {
            return false;
        }

        nint win = WindowHandle;
        if (win == 0 || ObjCRuntime.MsgSend_IntPtr(win, _selFirstResponder) != _view)
        {
            return false;
        }

        if (controller.FilterHardwareKey(ObjCRuntime.MsgSend_Ushort(ev, _selKeyCode), true,
            ObjCRuntime.MsgSend_Bool(ev, _selIsARepeat))) return true;

        ulong rawMods = ObjCRuntime.MsgSend_Ulong(ev, _selModifierFlags);
        KeyModifiers mods = TranslateModifiers(rawMods);
        if ((mods & (KeyModifiers.Meta | KeyModifiers.Control)) == 0)
        {
            return false;
        }

        ushort macKeyCode = ObjCRuntime.MsgSend_Ushort(ev, _selKeyCode);
        KeyCode mapped = MacOsWindowBackend.TranslateKeyCodeExtended(macKeyCode);
        if (mapped == KeyCode.Unknown)
        {
            return false;
        }

        bool isRepeat = ObjCRuntime.MsgSend_Bool(ev, _selIsARepeat);
        bool handled = controller.HandleKeyDown(mapped, mods, isRepeat);
        if (handled)
        {
            _onStepFrame();
            SyncAnimationTimer();
        }

        return handled;
    }

    private void DispatchKeyDownEvent(nint ev)
    {
        FrameLoopController? controller = _controller;
        if (Volatile.Read(ref _disposedFlag) != 0 || _view == 0 || controller is null)
        {
            return;
        }

        ulong rawMods = ObjCRuntime.MsgSend_Ulong(ev, _selModifierFlags);
        ushort macKeyCode = ObjCRuntime.MsgSend_Ushort(ev, _selKeyCode);
        bool isRepeat = ObjCRuntime.MsgSend_Bool(ev, _selIsARepeat);
        if (controller.FilterHardwareKey(macKeyCode, true, isRepeat)) return;
        KeyModifiers mods = TranslateModifiers(rawMods);
        KeyCode mapped = MacOsWindowBackend.TranslateKeyCodeExtended(macKeyCode);
        bool hasShortcutMod = (mods & (KeyModifiers.Meta | KeyModifiers.Control)) != 0;

        // 1. Non-password <TextInput> with no Meta/Control shortcut routes through AppKit NSTextInputClient first.
        if (!hasShortcutMod && HandleImeKeyEvent(ev))
        {
            _onStepFrame();
            SyncAnimationTimer();
            return;
        }

        // 2. Route command/navigation/shortcut keys; short-circuit if consumed to prevent Space/Enter double-dispatch.
        if (mapped != KeyCode.Unknown && controller.HandleKeyDown(mapped, mods, isRepeat))
        {
            _onStepFrame();
            SyncAnimationTimer();
            return;
        }

        // 3. Fallback UTF-8 text delivery for password fields or hosts without an active IME target.
        if (!hasShortcutMod)
        {
            ForwardPlainKeyText(ev);
        }

        _onStepFrame();
        SyncAnimationTimer();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte PerformKeyEquivalentImp(nint self, nint cmd, nint ev)
    {
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v))
            {
                return v.DispatchPerformKeyEquivalent(ev) ? (byte)1 : (byte)0;
            }
        }
        catch
        {
        }

        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void MouseDownImp(nint self, nint cmd, nint ev) { try { if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v)) v.DispatchPointerEvent(ev, PointerEventKind.Down, PointerButton.Primary); } catch { } }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void MouseUpImp(nint self, nint cmd, nint ev) { try { if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v)) v.DispatchPointerEvent(ev, PointerEventKind.Up, PointerButton.Primary); } catch { } }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void MouseDraggedImp(nint self, nint cmd, nint ev) { try { if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v)) v.DispatchPointerEvent(ev, PointerEventKind.Move, PointerButton.Primary); } catch { } }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void RightMouseDownImp(nint self, nint cmd, nint ev) { try { if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v)) v.DispatchPointerEvent(ev, PointerEventKind.Down, PointerButton.Secondary); } catch { } }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void RightMouseUpImp(nint self, nint cmd, nint ev) { try { if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v)) v.DispatchPointerEvent(ev, PointerEventKind.Up, PointerButton.Secondary); } catch { } }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void RightMouseDraggedImp(nint self, nint cmd, nint ev) { try { if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v)) v.DispatchPointerEvent(ev, PointerEventKind.Move, PointerButton.Secondary); } catch { } }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void MouseMovedImp(nint self, nint cmd, nint ev) { try { if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v)) v.DispatchPointerEvent(ev, PointerEventKind.Move, PointerButton.None); } catch { } }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void MouseExitedImp(nint self, nint cmd, nint ev) { try { if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v)) v.DispatchPointerEvent(ev, PointerEventKind.Leave, PointerButton.None); } catch { } }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ScrollWheelImp(nint self, nint cmd, nint ev) { try { if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v)) v.DispatchScrollEvent(ev); } catch { } }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void KeyDownImp(nint self, nint cmd, nint ev) { try { if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? v)) v.DispatchKeyDownEvent(ev); } catch { } }

    private static KeyModifiers TranslateModifiers(ulong rawMods)
    {
        KeyModifiers result = KeyModifiers.None;
        if ((rawMods & NsEventModifierFlagShift) != 0) result |= KeyModifiers.Shift;
        if ((rawMods & NsEventModifierFlagControl) != 0) result |= KeyModifiers.Control;
        if ((rawMods & NsEventModifierFlagOption) != 0) result |= KeyModifiers.Alt;
        if ((rawMods & NsEventModifierFlagCommand) != 0) result |= KeyModifiers.Meta;
        return result;
    }

    private static ScrollPhase TranslateScrollPhase(ulong phaseMask, ulong momentumMask)
    {
        if (momentumMask != 0)
        {
            return (momentumMask & ((1UL << 3) | (1UL << 4))) != 0
                ? ScrollPhase.MomentumEnded
                : ScrollPhase.MomentumChanged;
        }

        if ((phaseMask & (1UL << 0)) != 0) return ScrollPhase.Began;
        if ((phaseMask & (1UL << 4)) != 0) return ScrollPhase.Cancelled;
        if ((phaseMask & (1UL << 3)) != 0) return ScrollPhase.Ended;
        if ((phaseMask & ((1UL << 2) | (1UL << 1))) != 0) return ScrollPhase.Changed;
        return ScrollPhase.None;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void FlagsChangedImp(nint self, nint cmd, nint ev)
    {
        try
        {
            if (MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? view) &&
                view._controller is { } loop &&
                loop.FilterModifiers(TranslateModifiers(ObjCRuntime.MsgSend_Ulong(ev, view._selModifierFlags)))) return;

            nint implementation = ObjCRuntime.MsgSend_IntPtr_IntPtr(ObjCRuntime.ClassGetSuperclass(s_viewClass),
                ObjCRuntime.RegisterSelector("instanceMethodForSelector:"), cmd);
            if (implementation != 0)
                ((delegate* unmanaged[Cdecl]<nint, nint, nint, void>)implementation)(self, cmd, ev);
        }
        catch { }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void KeyUpImp(nint self, nint cmd, nint ev)
    {
        try
        {
            if (!MacOsEmbeddedViewRegistry.TryGet(self, out MacOsEmbeddedMetalView? view) ||
                view._controller is not { } loop) return;
            ushort code = ObjCRuntime.MsgSend_Ushort(ev, view._selKeyCode);
            if (loop.FilterHardwareKey(code, false, false)) return;
            KeyCode key = MacOsWindowBackend.TranslateKeyCodeExtended(code);
            if (key != KeyCode.Unknown && loop.HandleKeyUp(key, TranslateModifiers(ObjCRuntime.MsgSend_Ulong(ev, view._selModifierFlags))))
                view._onStepFrame();
        }
        catch { }
    }
}

/// <summary>
/// Embedded macOS <see cref="INativeHostBackend"/> mounting <c>&lt;NativeHost&gt;</c> underlay
/// <c>CALayer</c>s into <see cref="MacOsEmbeddedMetalView.UnderlayLayerHandle"/> behind the Metal layer.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class MacOsEmbeddedNativeHostBackend : INativeHostBackend, IDisposable
{
    private struct UnderlayEntry
    {
        public uint HostId;
        public nint ClipLayer;
        public nint ChildLayer;
    }

    private readonly MacOsEmbeddedMetalView _metalView;
    private readonly nint _clsCATransaction;
    private readonly nint _clsCALayer;
    private readonly nint _selBegin;
    private readonly nint _selCommit;
    private readonly nint _selSetDisableActions;
    private readonly nint _selSetFrame;
    private readonly nint _selSetHidden;
    private readonly nint _selSetMasksToBounds;
    private readonly nint _selAddSublayer;
    private readonly nint _selRemoveFromSuperlayer;
    private readonly nint _selLayer;
    private readonly nint _selRetain;
    private readonly nint _selRelease;
    private UnderlayEntry[] _entries = new UnderlayEntry[4];
    private int _count;
    private int _disposed;

    public MacOsEmbeddedNativeHostBackend(MacOsEmbeddedMetalView metalView)
    {
        _metalView = metalView;
        _clsCATransaction = ObjCRuntime.GetClass("CATransaction");
        _clsCALayer = ObjCRuntime.GetClass("CALayer");
        _selBegin = ObjCRuntime.RegisterSelector("begin");
        _selCommit = ObjCRuntime.RegisterSelector("commit");
        _selSetDisableActions = ObjCRuntime.RegisterSelector("setDisableActions:");
        _selSetFrame = ObjCRuntime.RegisterSelector("setFrame:");
        _selSetHidden = ObjCRuntime.RegisterSelector("setHidden:");
        _selSetMasksToBounds = ObjCRuntime.RegisterSelector("setMasksToBounds:");
        _selAddSublayer = ObjCRuntime.RegisterSelector("addSublayer:");
        _selRemoveFromSuperlayer = ObjCRuntime.RegisterSelector("removeFromSuperlayer");
        _selLayer = ObjCRuntime.RegisterSelector("layer");
        _selRetain = ObjCRuntime.RegisterSelector("retain");
        _selRelease = ObjCRuntime.RegisterSelector("release");
    }

    public void SetUnderlayModeActive(bool active)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        ObjCRuntime.MsgSend_Void(_clsCATransaction, _selBegin);
        try
        {
            ObjCRuntime.MsgSend_Void_Bool(_clsCATransaction, _selSetDisableActions, true);
            _metalView.SetMetalLayerOpaque(!active);
        }
        finally
        {
            ObjCRuntime.MsgSend_Void(_clsCATransaction, _selCommit);
        }
    }

    public void AttachUnderlay(uint hostId, INativeHostSurface surface)
    {
        nint underlayLayer = _metalView.UnderlayLayerHandle;
        if (Volatile.Read(ref _disposed) != 0 || underlayLayer == 0)
        {
            return;
        }

        if (FindIndex(hostId) >= 0)
        {
            DetachUnderlay(hostId, surface);
        }

        nint childLayer = surface.NativeLayerHandle;
        if (childLayer == 0)
        {
            AppendEntry(new UnderlayEntry { HostId = hostId });
            surface.OnAttached(underlayLayer);
            return;
        }

        ObjCRuntime.MsgSend_Void(_clsCATransaction, _selBegin);
        try
        {
            ObjCRuntime.MsgSend_Void_Bool(_clsCATransaction, _selSetDisableActions, true);
            nint clipLayer = ObjCRuntime.MsgSend_IntPtr(ObjCRuntime.MsgSend_IntPtr(_clsCALayer, _selLayer), _selRetain);
            ObjCRuntime.MsgSend_Void_Bool(clipLayer, _selSetMasksToBounds, true);
            ObjCRuntime.MsgSend_Void_Bool(clipLayer, _selSetHidden, true);
            nint retainedChild = ObjCRuntime.MsgSend_IntPtr(childLayer, _selRetain);
            ObjCRuntime.MsgSend_Void_IntPtr(clipLayer, _selAddSublayer, retainedChild);
            ObjCRuntime.MsgSend_Void_IntPtr(underlayLayer, _selAddSublayer, clipLayer);
            AppendEntry(new UnderlayEntry { HostId = hostId, ClipLayer = clipLayer, ChildLayer = retainedChild });
        }
        finally
        {
            ObjCRuntime.MsgSend_Void(_clsCATransaction, _selCommit);
        }

        surface.OnAttached(underlayLayer);
    }

    public void UpdateUnderlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement bounds)
    {
        if (Volatile.Read(ref _disposed) != 0 || _metalView.UnderlayLayerHandle == 0)
        {
            return;
        }

        int index = FindIndex(hostId);
        if (index < 0)
        {
            AttachUnderlay(hostId, surface);
            index = FindIndex(hostId);
            if (index < 0)
            {
                return;
            }
        }

        ref UnderlayEntry entry = ref _entries[index];
        if (entry.ClipLayer == 0)
        {
            return;
        }

        bool visible = bounds.IsVisible && bounds.ClipWidth > 0f && bounds.ClipHeight > 0f && bounds.Width > 0f && bounds.Height > 0f;
        nint childLayer = surface.NativeLayerHandle;
        if (childLayer != 0 && childLayer != entry.ChildLayer)
        {
            if (entry.ChildLayer != 0)
            {
                ObjCRuntime.MsgSend_Void(entry.ChildLayer, _selRemoveFromSuperlayer);
                ObjCRuntime.MsgSend_Void(entry.ChildLayer, _selRelease);
            }

            nint retainedChild = ObjCRuntime.MsgSend_IntPtr(childLayer, _selRetain);
            ObjCRuntime.MsgSend_Void_IntPtr(entry.ClipLayer, _selAddSublayer, retainedChild);
            entry.ChildLayer = retainedChild;
        }

        ObjCRuntime.MsgSend_Void(_clsCATransaction, _selBegin);
        try
        {
            ObjCRuntime.MsgSend_Void_Bool(_clsCATransaction, _selSetDisableActions, true);
            if (!visible)
            {
                ObjCRuntime.MsgSend_Void_Bool(entry.ClipLayer, _selSetHidden, true);
                return;
            }

            double viewHeight = _metalView.QueryCurrentMetrics().LogicalHeight;
            double clipCaY = viewHeight - (bounds.ClipY + bounds.ClipHeight);
            var clipFrame = new ObjCRuntime.CGRect(bounds.ClipX, clipCaY, bounds.ClipWidth, bounds.ClipHeight);
            double relX = bounds.X - bounds.ClipX;
            double relBottom = (bounds.ClipY + bounds.ClipHeight) - (bounds.Y + bounds.Height);
            var childFrame = new ObjCRuntime.CGRect(relX, relBottom, bounds.Width, bounds.Height);

            ObjCRuntime.MsgSend_Void_Bool(entry.ClipLayer, _selSetHidden, false);
            ObjCRuntime.MsgSend_Void_CGRect(entry.ClipLayer, _selSetFrame, clipFrame);
            if (entry.ChildLayer != 0)
            {
                ObjCRuntime.MsgSend_Void_CGRect(entry.ChildLayer, _selSetFrame, childFrame);
            }
        }
        finally
        {
            ObjCRuntime.MsgSend_Void(_clsCATransaction, _selCommit);
        }
    }

    public void DetachUnderlay(uint hostId, INativeHostSurface surface)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        int index = FindIndex(hostId);
        if (index < 0)
        {
            surface.OnDetached();
            return;
        }

        UnderlayEntry entry = _entries[index];
        int last = --_count;
        if (index != last)
        {
            _entries[index] = _entries[last];
        }

        _entries[last] = default;
        ReleaseEntry(in entry);
        surface.OnDetached();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        for (int i = 0; i < _count; i++)
        {
            ReleaseEntry(in _entries[i]);
            _entries[i] = default;
        }

        _count = 0;
    }

    private void ReleaseEntry(in UnderlayEntry entry)
    {
        ObjCRuntime.MsgSend_Void(_clsCATransaction, _selBegin);
        try
        {
            ObjCRuntime.MsgSend_Void_Bool(_clsCATransaction, _selSetDisableActions, true);
            if (entry.ChildLayer != 0)
            {
                ObjCRuntime.MsgSend_Void(entry.ChildLayer, _selRemoveFromSuperlayer);
                ObjCRuntime.MsgSend_Void(entry.ChildLayer, _selRelease);
            }

            if (entry.ClipLayer != 0)
            {
                ObjCRuntime.MsgSend_Void(entry.ClipLayer, _selRemoveFromSuperlayer);
                ObjCRuntime.MsgSend_Void(entry.ClipLayer, _selRelease);
            }
        }
        finally
        {
            ObjCRuntime.MsgSend_Void(_clsCATransaction, _selCommit);
        }
    }

    private void AppendEntry(in UnderlayEntry entry)
    {
        if (_count == _entries.Length)
        {
            Array.Resize(ref _entries, _entries.Length * 2);
        }

        _entries[_count++] = entry;
    }

    private int FindIndex(uint hostId)
    {
        for (int i = 0; i < _count; i++)
        {
            if (_entries[i].HostId == hostId)
            {
                return i;
            }
        }

        return -1;
    }
}
