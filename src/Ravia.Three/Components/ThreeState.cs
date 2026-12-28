using System.Diagnostics;
using THREE = Ravia.Three;

namespace Ravia.Three.Components;

/// <summary>Receives a canvas frame (implemented by the object elements that have an <c>OnFrame</c> callback).</summary>
internal interface IFrameSubscriber
{
    /// <summary>The state dropped this subscriber (its callback threw).</summary>
    void OnUnsubscribed();

    /// <summary>Runs the subscriber's <c>OnFrame</c> callback.</summary>
    void InvokeFrame(ThreeState state, float delta, double elapsed);
}

/// <summary>
/// The state of one <see cref="ThreeCanvas"/> (R3F <c>useThree()</c> / the <c>state</c> argument of <c>useFrame</c>):
/// its scene, active camera and renderer, plus <see cref="Invalidate"/> and <see cref="Advance"/>. Cascaded to every
/// element inside the canvas.
/// </summary>
public sealed partial class ThreeState
{
    private const int InitialSubscribers = 16;
    internal Loaders.AssetPump? AssetPump { get; set; }
    internal event Action? AssetShutdown;

    /// <summary>
    /// Raised by the first frame that finds the device ready while someone listens. The native renderer knows its device only
    /// after it drew once, which is later than the callbacks of that frame. Handlers remove themselves and do not start work
    /// inline: they run inside a frame.
    /// </summary>
    internal event Action? DeviceBecameReady;

    /// <summary>Called by the frame after it read the native state.</summary>
    internal void ReportDevice()
    {
        if (DeviceBecameReady is { } ready && Renderer.DeviceReady) ready();
    }

    private static readonly Action<ThreeState, double> s_loop = static (state, timeMs) => state.RunFrame(timeMs);

    private readonly Camera _defaultCamera;
    private readonly bool _defaultManual;
    private IFrameSubscriber[] _subscribers = new IFrameSubscriber[InitialSubscribers];
    private int _subscriberCount;
    private (Camera Camera, bool Manual)[] _cameraStack = new (Camera, bool)[4];
    private int _cameraCount;
    private bool _armed;
    private double _startMs = -1;
    private double _lastMs = -1;
    private Vector2 _size;
    private Raycaster? _picking;

    /// <summary>Canvas-owned picker. Prepare geometry during scene setup, outside frame and input callbacks.</summary>
    public Raycaster Picking
    {
        get
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            return _picking ??= new Raycaster { WakeRenderer = Renderer };
        }
    }

    /// <summary>
    /// Schedules optional acceleration for the current scene. Call once after scene setup or replacement,
    /// outside frame and input loops. Over-budget meshes retain exact picking.
    /// </summary>
    public void PreparePicking() => Scene.Traverse(Picking, static (picker, obj) =>
    {
        if (obj is THREE.Mesh mesh)
        {
            _ = picker.Prepare(mesh.Geometry);
        }
    });

    internal ThreeState(WebGPURenderer renderer, Scene scene, Camera defaultCamera, bool defaultManual, FrameLoop frameLoop)
    {
        Renderer = renderer;
        Scene = scene;
        _defaultCamera = defaultCamera;
        _defaultManual = defaultManual;
        Camera = defaultCamera;
        FrameLoop = frameLoop;
        renderer.TextureReady += OnTextureReady;
        renderer.RedrawRequested += OnTextureReady;
    }

    /// <summary>The renderer the canvas created.</summary>
    public WebGPURenderer Renderer { get; }

    /// <summary>The scene every top-level element attaches to.</summary>
    public Scene Scene { get; }

    /// <summary>The active camera: the last mounted <c>MakeDefault</c> camera, else the canvas's default camera.</summary>
    public Camera Camera { get; private set; }

    /// <summary>When the canvas renders (<see cref="Three.FrameLoop.Demand"/> by default).</summary>
    public FrameLoop FrameLoop { get; private set; }

    /// <summary>True after the canvas unmounted (elements still dispose what they own; nothing renders).</summary>
    public bool IsDisposed { get; private set; }

    /// <summary>The canvas size in logical pixels (R3F <c>state.size</c>), as of the last frame.</summary>
    public Vector2 Size => _size;

    /// <summary>Number of rendered canvas frames (tests).</summary>
    internal long FrameCount { get; private set; }

    /// <summary>Time of the last frame in milliseconds (tests).</summary>
    internal double LastFrameMs => _lastMs;

    /// <summary>The 3D text of this canvas; created by the first text.</summary>
    internal SdfText.SdfTextStore? Texts { get; private set; }

    internal SdfText.SdfTextStore EnsureTexts() => Texts ??= new SdfText.SdfTextStore();

    /// <summary>The view showing the renderer (set by the canvas).</summary>
    internal ThreeView? View { get; set; }

    /// <summary>Number of active <c>OnFrame</c> subscribers (tests).</summary>
    internal int SubscriberCount => _subscriberCount;

    /// <summary>
    /// Asks for one frame (R3F <c>invalidate()</c>): in <see cref="Three.FrameLoop.Demand"/> mode the next frame runs
    /// the <c>OnFrame</c> callbacks and renders once, then the canvas idles again. Calling it several times before that
    /// frame still renders once. A no-op in <see cref="Three.FrameLoop.Never"/> mode and after the canvas unmounted.
    /// Element parameter changes call it automatically.
    /// </summary>
    public void Invalidate()
    {
        if (IsDisposed || FrameLoop == FrameLoop.Never)
        {
            return;
        }

        if (View is { AttachFailed: true } view)
        {
            view.Invalidate();
        }

        if (FrameLoop == FrameLoop.Always)
        {
            // Re-arms a loop the view cleared after it threw.
            if (!Renderer.HasAnimationLoop)
            {
                Renderer.SetAnimationLoop(this, s_loop);
            }

            return;
        }

        if (_armed && Renderer.HasAnimationLoop)
        {
            return;
        }

        _armed = true;
        Renderer.SetAnimationLoop(this, s_loop);
    }

    /// <summary>
    /// Runs one frame now (R3F <c>advance(timestamp)</c>): the <c>OnFrame</c> callbacks, then a render. Use it with
    /// <see cref="Three.FrameLoop.Never"/>. <paramref name="timestampMs"/> drives <see cref="FrameState.Delta"/>.
    /// </summary>
    public void Advance(double timestampMs)
    {
        if (!IsDisposed)
        {
            RunFrame(timestampMs);
        }
    }

    /// <summary>Applies a frame-loop mode (the canvas parameter changed or the canvas was created).</summary>
    internal void SetFrameLoop(FrameLoop mode)
    {
        if (IsDisposed)
        {
            return;
        }

        FrameLoop previous = FrameLoop;
        FrameLoop = mode;
        switch (mode)
        {
            case FrameLoop.Always:
                _armed = false;
                Renderer.SetAnimationLoop(this, s_loop);
                break;
            case FrameLoop.Demand:
                if (previous != FrameLoop.Demand)
                {
                    Renderer.ClearAnimationLoopQuiet();
                    _armed = false;
                }

                Invalidate();
                break;
            default:
                Renderer.ClearAnimationLoopQuiet();
                _armed = false;
                break;
        }
    }

    /// <summary>Makes <paramref name="camera"/> the active camera until it is removed (R3F <c>makeDefault</c>).</summary>
    internal void PushDefaultCamera(Camera camera, bool manual)
    {
        RemoveDefaultCamera(camera, invalidate: false);
        if (_cameraCount == _cameraStack.Length)
        {
            Array.Resize(ref _cameraStack, _cameraCount * 2);
        }

        _cameraStack[_cameraCount++] = (camera, manual);
        Camera = camera;
        Invalidate();
    }

    /// <summary>Updates whether the canvas leaves a registered default camera's frustum alone (orthographic <c>Manual</c>).</summary>
    internal void SetDefaultCameraManual(Camera camera, bool manual)
    {
        for (int i = 0; i < _cameraCount; i++)
        {
            if (ReferenceEquals(_cameraStack[i].Camera, camera))
            {
                _cameraStack[i].Manual = manual;
                Invalidate();
                return;
            }
        }
    }

    /// <summary>Removes a <c>MakeDefault</c> camera; the most recent remaining one (or the default camera) becomes active.</summary>
    internal void RemoveDefaultCamera(Camera camera, bool invalidate = true)
    {
        for (int i = _cameraCount - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(_cameraStack[i].Camera, camera))
            {
                continue;
            }

            Array.Copy(_cameraStack, i + 1, _cameraStack, i, _cameraCount - i - 1);
            _cameraStack[--_cameraCount] = default;
            Camera = _cameraCount > 0 ? _cameraStack[_cameraCount - 1].Camera : _defaultCamera;
            if (invalidate)
            {
                Invalidate();
            }

            return;
        }
    }

    /// <summary>Adds an <c>OnFrame</c> subscriber (runs from the next frame, in mount order).</summary>
    internal void Subscribe(IFrameSubscriber subscriber)
    {
        for (int i = 0; i < _subscriberCount; i++)
        {
            if (ReferenceEquals(_subscribers[i], subscriber))
            {
                return;
            }
        }

        if (_subscriberCount == _subscribers.Length)
        {
            Array.Resize(ref _subscribers, _subscriberCount * 2);
        }

        _subscribers[_subscriberCount++] = subscriber;
    }

    /// <summary>Removes an <c>OnFrame</c> subscriber, keeping the others in mount order.</summary>
    internal void Unsubscribe(IFrameSubscriber subscriber)
    {
        for (int i = 0; i < _subscriberCount; i++)
        {
            if (ReferenceEquals(_subscribers[i], subscriber))
            {
                Array.Copy(_subscribers, i + 1, _subscribers, i, _subscriberCount - i - 1);
                _subscribers[--_subscriberCount] = null!;
                return;
            }
        }
    }

    /// <summary>Marks the canvas unmounted and stops its loop (the canvas disposes the renderer).</summary>
    internal void MarkDisposed()
    {
        Exception? failure = null;
        try { UnlockPointer(); }
        catch (Exception ex) { failure = ex; }
        Renderer.TextureReady -= OnTextureReady;
        Renderer.RedrawRequested -= OnTextureReady;
        try { Input?.Dispose(); }
        catch (Exception ex) { failure ??= ex; }
        Input = null;
        Overlay?.Dispose();
        Overlay = null;
        IsDisposed = true;
        Texts?.Dispose();
        Texts = null;
        EndAnimations();
        AssetShutdown?.Invoke();
        AssetShutdown = null;
        DeviceBecameReady = null;
        AssetPump = null;
        _armed = false;
        Renderer.ClearAnimationLoopQuiet();
        Array.Clear(_subscribers, 0, _subscriberCount);
        _subscriberCount = 0;
        _cameraCount = 0;
        _picking?.Dispose();
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }

    /// <summary>
    /// A texture drawn while loading is ready, or the renderer needs a frame for its textures (plan F2b D7/D10): one
    /// frame, so a Demand canvas redraws exactly once.
    /// </summary>
    private void OnTextureReady(WebGPURenderer renderer)
    {
        _ = renderer;
        Invalidate();
    }

    /// <summary>One canvas frame: disarm (Demand), size the camera, run the subscribers, render.</summary>
    internal void RunFrame(double timeMs)
    {
        if (IsDisposed)
        {
            return;
        }

        if (FrameLoop == FrameLoop.Demand)
        {
            // Disarm first, quietly: a subscriber that calls Invalidate() re-arms for exactly one more frame.
            Renderer.ClearAnimationLoopQuiet();
            _armed = false;
        }

        float delta;
        if (_startMs < 0)
        {
            _startMs = timeMs;
            delta = 0;
        }
        else
        {
            delta = (float)Math.Max(0, (timeMs - _lastMs) / 1000.0);
        }

        _lastMs = timeMs;
        double elapsed = (timeMs - _startMs) / 1000.0;
        FrameCount++;
        AssetPump?.Drain(FrameCount);
        UpdateCamera();
        StepControl(delta);
        StepAnimations(delta);
        // An event handler may have closed the canvas.
        if (IsDisposed) return;

        // Subscribers added during this frame run from the next one.
        int count = _subscriberCount;
        for (int i = 0; i < count && i < _subscriberCount; i++)
        {
            IFrameSubscriber subscriber = _subscribers[i];
            try
            {
                subscriber.InvokeFrame(this, delta, elapsed);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"THREE.ThreeCanvas: an OnFrame callback threw and was removed: {ex}");
                Unsubscribe(subscriber);
                subscriber.OnUnsubscribed();
                i--;
                count--;
            }
        }

        if (FrameLoop == FrameLoop.Never) Renderer.ManualVideoDelta = delta;
        _picking?.PublishReady();
        if (Texts?.Update() == true) Invalidate();
        PlaceEditors();
        Renderer.Render(Scene, Camera);
        ReportDevice();
        Overlay?.Update();
    }

    /// <summary>
    /// Called by the view when it draws the last scene again, which also happens when a tree build ends. Before the first
    /// frame there is nothing to draw, and no matrix to place labels and buttons with.
    /// </summary>
    internal void OnRedraw(bool drawn)
    {
        _picking?.PublishReady();
        if (drawn) Overlay?.Update();
    }

    /// <summary>Called by the view after a resize or attach, so a re-rendered last frame uses the new size.</summary>
    internal void SyncCameraToSize()
    {
        UpdateCamera();
        PlaceEditors();
    }

    /// <summary>Keeps the active camera's aspect (perspective) or frustum (non-manual orthographic) on the canvas size.</summary>
    private void UpdateCamera()
    {
        _ = Renderer.GetSize(ref _size);
        float width = _size.X;
        float height = _size.Y;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        switch (Camera)
        {
            case THREE.PerspectiveCamera perspective when perspective.Aspect != width / height:
                perspective.Aspect = width / height;
                perspective.UpdateProjectionMatrix();
                break;
            case THREE.OrthographicCamera orthographic when !IsManual(orthographic) &&
                (orthographic.Right != width / 2 || orthographic.Top != height / 2):
                orthographic.Left = -width / 2;
                orthographic.Right = width / 2;
                orthographic.Top = height / 2;
                orthographic.Bottom = -height / 2;
                orthographic.UpdateProjectionMatrix();
                break;
        }
    }

    private bool IsManual(Camera camera)
    {
        for (int i = _cameraCount - 1; i >= 0; i--)
        {
            if (ReferenceEquals(_cameraStack[i].Camera, camera))
            {
                return _cameraStack[i].Manual;
            }
        }

        return ReferenceEquals(camera, _defaultCamera) && _defaultManual;
    }
}
