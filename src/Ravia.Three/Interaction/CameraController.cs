namespace Ravia.Three;

internal interface ICameraController
{
    bool Active { get; }
    bool CanPinch { get; }
    bool Pending { get; }

    /// <summary>This controller is in use from now on, or the canvas has another camera.</summary>
    /// <param name="camera">The camera to move.</param>
    /// <param name="takesOver">Whether another control with a target moved the camera until now.</param>
    void Bind(Camera camera, bool takesOver);

    bool Drag(float dx, float dy, float width, float height, bool secondary);
    float Zoom(float delta);
    bool Update(double dt);
    void Cancel();

    /// <summary>Goes back to the first pose; see <see cref="Components.ThreeState.ResetLater"/>.</summary>
    void Reset() { }
}

/// <summary>A controller that turns the camera with a captured mouse.</summary>
internal interface ILookControl : ICameraController
{
    /// <summary>Hears every start and end of the capture.</summary>
    RaviaCallback<bool> LockChanged { get; }

    /// <summary>The mouse moved, in points; positive Y is towards the user.</summary>
    void Look(float dx, float dy);
}
