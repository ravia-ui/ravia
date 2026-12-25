using System.Diagnostics;

namespace Ravia.Three.Components;

/// <summary>Captures the mouse for one control of this canvas (plan m10d F3b-3 E14-E17).</summary>
public sealed partial class ThreeState : IRelativePointerTarget
{
    private ILookControl? _looker;

    // Kept from the lock: an unmounting component has already lost its host, and the cursor must come back all the same.
    private IRelativePointer? _pointer;
    private HeldButton _button;

    private enum HeldButton { None, Primary, Secondary }

    /// <summary>The host of the canvas, whose window can capture the mouse.</summary>
    internal ComponentHost? Host { get; set; }

    /// <summary>Whether a control of this canvas has captured the mouse.</summary>
    internal bool IsPointerLocked => _looker != null;

    internal bool CanLockPointer => !IsDisposed && Host?.RelativePointer is { IsSupported: true };

    internal bool IsLockedBy(ILookControl control) => ReferenceEquals(_looker, control);

    /// <summary>Captures the mouse for a control. True when it holds it afterwards.</summary>
    internal bool LockPointer(ILookControl control)
    {
        if (_looker != null) return IsLockedBy(control);
        if (!CanLockPointer || !control.Active) return false;
        IRelativePointer pointer = Host!.RelativePointer!;

        // Before the capture: this throws when the input storage is used up.
        EnsureInput();
        if (!pointer.TryLock(this)) return false;
        _pointer = pointer;
        _looker = control;
        try { SwitchNow(); }
        finally { Raise(control, locked: true); }
        return IsLockedBy(control);
    }

    /// <summary>Gives the mouse back if this canvas holds it.</summary>
    internal void UnlockPointer()
    {
        if (_looker == null) return;
        try { _pointer!.Release(this); }
        finally { EndLock(); }
    }

    void IRelativePointerTarget.Lost() => EndLock();

    void IRelativePointerTarget.Move(float dx, float dy)
    {
        _looker?.Look(dx, dy);
        Invalidate();
    }

    /// <summary>There is no cursor to click with, so a click means the centre of the view, like a crosshair.</summary>
    void IRelativePointerTarget.Button(bool secondary, bool down, KeyModifiers modifiers)
    {
        HeldButton button = secondary ? HeldButton.Secondary : HeldButton.Primary;
        if (_looker == null || Input == null || _button != (down ? HeldButton.None : button)) return;
        _button = HeldButton.None;
        var input = new ViewInput
        {
            Action = down ? ViewAction.Down : ViewAction.Up,
            X = _size.X / 2,
            Y = _size.Y / 2,
            Width = _size.X,
            Height = _size.Y,
            Secondary = secondary,
            Modifiers = modifiers,
            Time = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency
        };
        if (!(input.Width > 0) || !(input.Height > 0)) return;
        Input.Dispatch(ref input);
        if (down)
        {
            if (!input.Aborted && _looker != null) _button = button;
            return;
        }

        // The view moves without telling what is under its centre, so nothing stays hovered.
        input = new ViewInput { Action = ViewAction.Exit, Width = input.Width, Height = input.Height };
        Input?.Dispatch(ref input);
    }

    private void EndLock()
    {
        if (_looker is not { } control) return;
        _looker = null;
        _pointer = null;
        _button = HeldButton.None;
        try { SwitchNow(); }
        finally { Raise(control, locked: false); }
    }

    /// <summary>
    /// Changes the controller at once, so that the next frame sees no change and keeps the first motion and the first click.
    /// The press ends with it: its clock and its place mean nothing to the other side.
    /// </summary>
    private void SwitchNow()
    {
        try
        {
            CancelRoute();
            Input?.Cancel();
        }
        finally
        {
            SwitchControl(Control);
            Invalidate();
        }
    }

    private static void Raise(ILookControl control, bool locked)
    {
        RaviaCallback<bool> changed = control.LockChanged;
        if (changed.Live) changed.Invoke(locked);
    }
}
