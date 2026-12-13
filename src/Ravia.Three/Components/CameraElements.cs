using THREE = Ravia.Three;

namespace Ravia.Three.Components;

/// <summary>Shared <c>MakeDefault</c> handling of the camera elements.</summary>
public abstract class CameraElement : Object3DElement
{
    private ThreeState? _defaultOn;
    private bool _manualPushed;

    /// <summary>Make this the canvas's active camera while mounted (R3F/drei <c>makeDefault</c>); the previous one comes back on unmount.</summary>
    [Parameter]
    public bool MakeDefault { get; set; }

    /// <summary>The camera object.</summary>
    private protected abstract THREE.Camera CameraObject { get; }

    /// <summary>Whether the canvas leaves the frustum alone (orthographic <c>Manual</c>).</summary>
    private protected virtual bool ManualFrustum => false;

    /// <inheritdoc />
    private protected override void OnStateChanging(ThreeState? previous, ThreeState? next)
    {
        if (_defaultOn is not null && !ReferenceEquals(_defaultOn, next))
        {
            if (!_defaultOn.IsDisposed)
            {
                _defaultOn.RemoveDefaultCamera(CameraObject);
            }

            _defaultOn = null;
        }
    }

    /// <summary>Registers or unregisters the default camera after the parameters were applied.</summary>
    private protected bool SyncDefault()
    {
        ThreeState? state = MakeDefault && State is { IsDisposed: false } s ? s : null;
        if (ReferenceEquals(state, _defaultOn))
        {
            if (state is null || _manualPushed == ManualFrustum)
            {
                return false;
            }

            _manualPushed = ManualFrustum;
            state.SetDefaultCameraManual(CameraObject, _manualPushed);
            return true;
        }

        if (_defaultOn is { IsDisposed: false } previous)
        {
            previous.RemoveDefaultCamera(CameraObject);
        }

        _defaultOn = state;
        _manualPushed = ManualFrustum;
        state?.PushDefaultCamera(CameraObject, _manualPushed);
        return true;
    }

    /// <summary>Copies a changed nullable parameter.</summary>
    private protected static bool Apply(ref float? last, float? next, bool fresh)
    {
        if (!fresh && last == next)
        {
            return false;
        }

        last = next;
        return next.HasValue;
    }
}

/// <summary>
/// <c>&lt;PerspectiveCamera&gt;</c> (R3F <c>&lt;perspectiveCamera&gt;</c> / drei <c>&lt;PerspectiveCamera makeDefault&gt;</c>). three.js
/// defaults (fov 50, near 0.1, far 2000); the canvas keeps its aspect on the canvas size while it is active.
/// </summary>
public sealed class PerspectiveCamera : CameraElement
{
    private float? _fov;
    private float? _near;
    private float? _far;
    private float? _zoom;

    /// <summary>The camera (R3F <c>ref.current</c>).</summary>
    public THREE.PerspectiveCamera Object { get; } = new();

    /// <summary>Vertical field of view in degrees; <see langword="null"/> leaves the camera's value.</summary>
    [Parameter]
    public float? Fov { get; set; }

    /// <summary>Near plane; <see langword="null"/> leaves the camera's value.</summary>
    [Parameter]
    public float? Near { get; set; }

    /// <summary>Far plane; <see langword="null"/> leaves the camera's value.</summary>
    [Parameter]
    public float? Far { get; set; }

    /// <summary>Zoom; <see langword="null"/> leaves the camera's value.</summary>
    [Parameter]
    public float? Zoom { get; set; }

    /// <inheritdoc />
    protected override Object3D? Target => Object;

    /// <inheritdoc />
    private protected override THREE.Camera CameraObject => Object;

    /// <inheritdoc />
    private protected override bool ApplyElementParameters(bool fresh)
    {
        bool projection = false;
        if (Apply(ref _fov, Fov, fresh))
        {
            Object.Fov = _fov!.Value;
            projection = true;
        }

        if (Apply(ref _near, Near, fresh))
        {
            Object.Near = _near!.Value;
            projection = true;
        }

        if (Apply(ref _far, Far, fresh))
        {
            Object.Far = _far!.Value;
            projection = true;
        }

        if (Apply(ref _zoom, Zoom, fresh))
        {
            Object.Zoom = _zoom!.Value;
            projection = true;
        }

        if (projection)
        {
            Object.UpdateProjectionMatrix();
        }

        return SyncDefault() | projection;
    }
}

/// <summary>
/// <c>&lt;OrthographicCamera&gt;</c> (R3F <c>&lt;orthographicCamera&gt;</c> / drei <c>makeDefault</c>). While it is the active camera
/// the canvas sets its frustum to the canvas size in logical pixels (±width/2, ±height/2) unless <see cref="Manual"/>.
/// </summary>
public sealed class OrthographicCamera : CameraElement
{
    private float? _left;
    private float? _right;
    private float? _top;
    private float? _bottom;
    private float? _near;
    private float? _far;
    private float? _zoom;
    private bool _manual;

    /// <summary>The camera (R3F <c>ref.current</c>).</summary>
    public THREE.OrthographicCamera Object { get; } = new();

    /// <summary>Left plane (used with <see cref="Manual"/>); <see langword="null"/> leaves the camera's value.</summary>
    [Parameter]
    public float? Left { get; set; }

    /// <summary>Right plane (used with <see cref="Manual"/>); <see langword="null"/> leaves the camera's value.</summary>
    [Parameter]
    public float? Right { get; set; }

    /// <summary>Top plane (used with <see cref="Manual"/>); <see langword="null"/> leaves the camera's value.</summary>
    [Parameter]
    public float? Top { get; set; }

    /// <summary>Bottom plane (used with <see cref="Manual"/>); <see langword="null"/> leaves the camera's value.</summary>
    [Parameter]
    public float? Bottom { get; set; }

    /// <summary>Near plane; <see langword="null"/> leaves the camera's value.</summary>
    [Parameter]
    public float? Near { get; set; }

    /// <summary>Far plane; <see langword="null"/> leaves the camera's value.</summary>
    [Parameter]
    public float? Far { get; set; }

    /// <summary>Zoom; <see langword="null"/> leaves the camera's value.</summary>
    [Parameter]
    public float? Zoom { get; set; }

    /// <summary>Keep <see cref="Left"/>/<see cref="Right"/>/<see cref="Top"/>/<see cref="Bottom"/> instead of the canvas size (R3F <c>manual</c>).</summary>
    [Parameter]
    public bool Manual { get; set; }

    /// <inheritdoc />
    protected override Object3D? Target => Object;

    /// <inheritdoc />
    private protected override THREE.Camera CameraObject => Object;

    /// <inheritdoc />
    private protected override bool ManualFrustum => Manual;

    /// <inheritdoc />
    private protected override bool ApplyElementParameters(bool fresh)
    {
        bool projection = false;

        // Turning Manual on: the canvas has been sizing the frustum, so the planes are written again.
        bool planes = fresh || (Manual && !_manual);
        _manual = Manual;
        if (Apply(ref _left, Left, planes))
        {
            Object.Left = _left!.Value;
            projection = true;
        }

        if (Apply(ref _right, Right, planes))
        {
            Object.Right = _right!.Value;
            projection = true;
        }

        if (Apply(ref _top, Top, planes))
        {
            Object.Top = _top!.Value;
            projection = true;
        }

        if (Apply(ref _bottom, Bottom, planes))
        {
            Object.Bottom = _bottom!.Value;
            projection = true;
        }

        if (Apply(ref _near, Near, fresh))
        {
            Object.Near = _near!.Value;
            projection = true;
        }

        if (Apply(ref _far, Far, fresh))
        {
            Object.Far = _far!.Value;
            projection = true;
        }

        if (Apply(ref _zoom, Zoom, fresh))
        {
            Object.Zoom = _zoom!.Value;
            projection = true;
        }

        if (projection)
        {
            Object.UpdateProjectionMatrix();
        }

        return SyncDefault() | projection;
    }
}
