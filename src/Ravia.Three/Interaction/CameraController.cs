namespace Ravia.Three;

internal interface ICameraController
{
    bool Active { get; }
    bool CanPinch { get; }
    bool Pending { get; }
    void Bind(Camera camera);
    bool Drag(float dx, float dy, float width, float height, bool secondary);
    float Zoom(float delta);
    bool Update(double dt);
    void Cancel();
}

/// <summary>A controller that turns the camera with a captured mouse.</summary>
internal interface ILookControl : ICameraController
{
    /// <summary>Hears every start and end of the capture.</summary>
    RaviaCallback<bool> LockChanged { get; }

    /// <summary>The mouse moved, in points; positive Y is towards the user.</summary>
    void Look(float dx, float dy);
}
