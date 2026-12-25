using System.Diagnostics.CodeAnalysis;

namespace Ravia.Host.MacOS;

internal sealed unsafe partial class MacOsWindowBackend : IRelativePointer, IMacOsLockWindow
{
    bool IRelativePointer.IsSupported => Volatile.Read(ref _disposedFlag) == 0;

    bool IRelativePointer.TryLock(IRelativePointerTarget target) => MacOsRelativePointer.Shared.TryLock(this, target);

    void IRelativePointer.Release(IRelativePointerTarget target) => MacOsRelativePointer.Shared.Release(target);

    bool IMacOsLockWindow.LeftHeld => _primaryPressed || _ctrlSecondaryClickActive;

    bool IMacOsLockWindow.RightHeld => _secondaryPressed && !_ctrlSecondaryClickActive;

    bool IMacOsLockWindow.CanLock
    {
        get
        {
            if (Volatile.Read(ref _disposedFlag) != 0 || _shouldClose || _window == 0 || _view == 0 ||
                _imeTarget is FrameLoopController { InputBlocked: true } ||
                !ObjCRuntime.MsgSend_Bool(_window, ObjCRuntime.RegisterSelector("isKeyWindow")) ||
                !ObjCRuntime.MsgSend_Bool(_nsApp, ObjCRuntime.RegisterSelector("isActive")))
            {
                return false;
            }

            ObjCRuntime.CGPoint at = ObjCRuntime.MsgSend_CGPoint(_window, ObjCRuntime.RegisterSelector("mouseLocationOutsideOfEventStream"));
            at = ObjCRuntime.MsgSend_CGPoint_CGPoint_IntPtr(_view, _selConvertPointFromView, at, 0);
            ObjCRuntime.CGRect bounds = ObjCRuntime.MsgSend_CGRect(_view, _selBounds);
            return at.X >= 0 && at.X < bounds.Size.Width && at.Y >= 0 && at.Y < bounds.Size.Height;
        }
    }

    void IMacOsLockWindow.ClearHover() => _onPointer?.Invoke(new PointerInputEvent(PointerEventKind.Leave));

    /// <summary>Gives the mouse back if this window captured it.</summary>
    private void EndRelativePointer() => MacOsRelativePointer.Shared.End(this);

    /// <summary>Whether a mouse capture used the event up.</summary>
    private bool FilterRelativePointer(nint ev, ulong type)
    {
        MacOsRelativePointer pointer = MacOsRelativePointer.Shared;
        float dx = 0, dy = 0;
        ushort key = 0;
        bool repeat = false;
        if (type is NsEventTypeKeyDown or NsEventTypeKeyUp)
        {
            key = ObjCRuntime.MsgSend_Ushort(ev, _selKeyCode);
            repeat = type == NsEventTypeKeyDown && ObjCRuntime.MsgSend_Bool(ev, _selIsARepeat);
        }
        else if (pointer.IsLocked && type is MacOsRelativePointer.Moved or MacOsRelativePointer.LeftDragged or
            MacOsRelativePointer.RightDragged or MacOsRelativePointer.OtherDragged)
        {
            dx = (float)ObjCRuntime.MsgSend_Double(ev, Deltas.X);
            dy = (float)ObjCRuntime.MsgSend_Double(ev, Deltas.Y);
        }

        KeyModifiers modifiers = TranslateModifiers(ObjCRuntime.MsgSend_Ulong(ev, _selModifierFlags));
        if (!pointer.Filter(this, type, dx, dy, modifiers, key, repeat)) return false;
        Interlocked.Exchange(ref _wakeupPending, 0);
        return true;
    }

    /// <summary>Looked up with the first captured move, once.</summary>
    private static class Deltas
    {
        internal static readonly nint X = ObjCRuntime.RegisterSelector("deltaX"), Y = ObjCRuntime.RegisterSelector("deltaY");
    }
}

/// <summary>The real cursor. The display argument of the two cursor calls is not used by the system.</summary>
[ExcludeFromCodeCoverage]
internal sealed class MacOsSystemCursor : IMacOsCursor
{
    public long Now => Environment.TickCount64;

    public bool Connect(bool connected) => MacOsCoreGraphics.CGAssociateMouseAndMouseCursorPosition(connected ? 1 : 0) == 0;

    public bool Hide() => MacOsCoreGraphics.CGDisplayHideCursor(0) == 0;

    public void Show() => _ = MacOsCoreGraphics.CGDisplayShowCursor(0);
}
