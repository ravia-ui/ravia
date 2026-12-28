namespace Ravia.Three.Components;

/// <summary>
/// The default camera of a <see cref="ThreeCanvas"/> (R3F <c>&lt;Canvas camera={{ … }}&gt;</c>). <c>new()</c> gives the R3F
/// defaults: a perspective camera at <c>(0, 0, 5)</c>, fov 75, near 0.1, far 1000, zoom 1. Read once when the canvas
/// is created, like R3F; use <c>&lt;PerspectiveCamera MakeDefault&gt;</c> for a camera that changes.
/// </summary>
public readonly record struct CanvasCamera
{
    /// <summary>Creates the R3F default camera description.</summary>
    public CanvasCamera()
    {
    }

    /// <summary>Camera position (default <c>(0, 0, 5)</c>). The camera faces the origin, as in R3F; turn it in <c>OnCreated</c>.</summary>
    public Vector3 Position { get; init; } = new(0, 0, 5);

    /// <summary>Vertical field of view in degrees (perspective only; default 75).</summary>
    public float Fov { get; init; } = 75;

    /// <summary>Near plane (default 0.1).</summary>
    public float Near { get; init; } = 0.1f;

    /// <summary>Far plane (default 1000).</summary>
    public float Far { get; init; } = 1000;

    /// <summary>Zoom factor (default 1).</summary>
    public float Zoom { get; init; } = 1;

    /// <summary>An orthographic camera sized to the canvas in logical pixels (R3F <c>orthographic</c>).</summary>
    public bool Orthographic { get; init; }
}
