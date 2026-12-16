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
