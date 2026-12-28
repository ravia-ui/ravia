using Ravia.Three.Components;

namespace Ravia.Three.Addons.Components;

/// <summary>
/// Looks around with a captured mouse, on macOS. <see cref="Lock"/> hides the cursor, and moving the mouse turns the camera until
/// the user presses Escape, changes the window or <see cref="Unlock"/> is called. Meanwhile a click means the centre of the view,
/// and the canvas's other camera controls rest. Without a capture this component does nothing.
/// </summary>
public sealed class PointerLockControls : RaviaComponent, ILookControl
{
    private readonly Controls.PointerLockControls _controls = new();
    private ThreeState? _state;
    private Camera? _camera;

    /// <summary>Whether the mouse can be captured (default true). Turning it off gives the mouse back.</summary>
    [Parameter] public bool Enabled { get; set; } = true;

    /// <summary>Turning speed (default 1: 0.002 radians per point).</summary>
    [Parameter] public float PointerSpeed { get; set; } = 1;

    /// <summary>Hears every change of <see cref="IsLocked"/>.</summary>
    [Parameter] public RaviaCallback<bool> OnLockChange { get; set; }

    /// <summary>Whether this window can capture the mouse: true on macOS, false on phones, Windows and Linux.</summary>
    public bool IsSupported => _state?.CanLockPointer == true;

    /// <summary>Whether this control holds the mouse now.</summary>
    public bool IsLocked => _state?.IsLockedBy(this) == true;

    /// <summary>
    /// Captures the mouse. Call it from a click or a key press: the window must be in use and the cursor inside it.
    /// </summary>
    /// <returns>Whether this control holds the mouse now.</returns>
    public bool Lock() => _state?.LockPointer(this) == true;

    /// <summary>Gives the mouse back. The cursor appears where it vanished.</summary>
    public void Unlock()
    {
        if (IsLocked) _state!.UnlockPointer();
    }

    /// <inheritdoc/>
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        _ = b.TryReadCascadingValue(null, out ThreeState? state);
        if (ReferenceEquals(_state, state)) return false;
        Leave();
        _state = state;
        return true;
    }

    /// <inheritdoc/>
    protected override void OnParametersSet()
    {
        _controls.PointerSpeed = PointerSpeed;
        if (!Enabled) Unlock();
    }

    /// <inheritdoc/>
    public override void Render(scoped ref FrameBuilder b) { }

    /// <inheritdoc/>
    public override void OnUnmount()
    {
        try { Leave(); }
        finally { base.OnUnmount(); }
    }

    /// <summary>Lets go of the canvas first, so that whoever hears of the unlock cannot lock again for it.</summary>
    private void Leave()
    {
        ThreeState? state = _state;
        _state = null;
        if (state?.IsLockedBy(this) == true) state.UnlockPointer();
    }

    RaviaCallback<bool> ILookControl.LockChanged => OnLockChange;
    bool ICameraController.Active => Enabled && _state != null;
    bool ICameraController.CanPinch => false;
    bool ICameraController.Pending => _controls.Pending;
    void ILookControl.Look(float dx, float dy) => _controls.Look(dx, dy);
    void ICameraController.Bind(Camera camera, bool takesOver) => _camera = camera;
    bool ICameraController.Update(double dt) => _camera != null && _controls.Update(_camera);
    void ICameraController.Cancel() => _controls.Cancel();
    bool ICameraController.Drag(float x, float y, float width, float height, bool secondary) => false;
    float ICameraController.Zoom(float delta) => 0;
}
