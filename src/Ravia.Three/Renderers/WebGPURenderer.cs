// Ported from three.js r186 (src/renderers/common/Renderer.js: render, setAnimationLoop, setPixelRatio, setSize,
// getSize, getDrawingBufferSize, setClearColor/getClearColor/setClearAlpha/getClearAlpha, toneMapping,
// toneMappingExposure, outputColorSpace, sortObjects, autoClear, init, dispose), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape (plan F1b B3/B8): Render flushes one packed draw list into the native wgpu renderer
// (ravia_three_renderer_submit); a <ThreeView> shows it (replaces renderer.domElement). setAnimationLoop runs from the
// view's demand-driven frame loop (ticks only while a loop is set and the view is mounted: 0 % idle CPU, deviation
// from r186's endless rAF). Render twice in one frame: the last call wins. When the native engine library is
// unavailable (e.g. ManagedOnly hosts) the renderer still updates matrices and Info.Render.Calls but draws nothing (IsAvailable = false).
// Not ported: domElement, setViewport/setScissor, clear*, compile*, render targets, XR, readRenderTargetPixels,
// toneMapping other than None/Linear (planned M10b), autoClearColor/Depth/Stencil split.
using System.Diagnostics;
using Ravia.Three.Interop;

namespace Ravia.Three;

/// <summary>
/// three.js <c>WebGPURenderer</c>: draws a <see cref="Scene"/> through Ravia's native <c>wgpu</c> renderer into a
/// <see cref="ThreeView"/>. Steady-state <see cref="Render"/> calls allocate 0 bytes.
/// </summary>
public partial class WebGPURenderer : IDisposable
{
    private const long MiB = 1024 * 1024;

    private static readonly Action<object?, Delegate, double> s_plainLoop =
        static (_, callback, time) => ((Action<double>)callback)(time);

    private static readonly Lock s_budgetLock = new();
    private static long s_maxTargetBytes = DefaultMaxTargetBytes(IsMobilePlatform);
    private static bool s_budgetPushed;

    private readonly ThreeRenderer? _native;
    private readonly DrawListWriter _writer = new();
    private readonly ResourceTracker _tracker;
    private Delegate? _loopCallback;
    private object? _loopState;
    private Action<object?, Delegate, double>? _loopInvoker;
    private float _pixelRatio = 1;
    private float _width;
    private float _height;
    private Color _clearColor;
    private float _clearAlpha;
    private bool _inLoop;
    private bool _disposed;
    private Object3D? _lastScene;
    private Camera? _lastCamera;

    /// <summary>Creates a renderer (three.js <c>new WebGPURenderer(parameters)</c>; r186 defaults when <see langword="null"/>).</summary>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="WebGPURendererParameters.MaxTargetBytes"/> is not positive.</exception>
    public WebGPURenderer(WebGPURendererParameters? parameters = null)
    {
        parameters ??= new WebGPURendererParameters();
        _tracker = new ResourceTracker { Renderer = this };
        if (parameters.MaxTargetBytes is { } requestedCap)
        {
            // 0 would read as "no cap" natively and a negative value as a huge one: null is the way to say "none".
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(requestedCap, nameof(parameters));
        }

        Antialias = parameters.Antialias;
        Alpha = parameters.Alpha;
        Samples = parameters.Samples;
        Depth = parameters.Depth;
        RendererMaxTargetBytes = parameters.MaxTargetBytes;
        _clearColor = new Color(0, 0, 0);
        _clearAlpha = Alpha ? 0 : 1;
        if (ThreeRenderer.TryCreate(out ThreeRenderer? native))
        {
            _native = native;
            PushProcessBudget(force: false);
            if (parameters.MaxTargetBytes is { } cap)
            {
                _ = native.SetMaxTargetBytes((ulong)cap);
            }
        }
    }

    /// <summary>
    /// Process-wide cap on the scene-target bytes of all renderers, shared first come, first served (plan F1b B11,
    /// Ravia addition). Default 80 MiB on iOS/Android, 256 MiB elsewhere. A renderer that does not fit walks its
    /// own ladder (4× → 1× → pixel ratio × 0.75 steps down to half the requested ratio, then that floor with
    /// <see cref="RendererRenderInfo.OverBudget"/>); nobody is evicted. Changes apply at each renderer's next frame.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not positive.</exception>
    public static long MaxTargetBytes
    {
        get => Volatile.Read(ref s_maxTargetBytes);
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            lock (s_budgetLock)
            {
                s_maxTargetBytes = value;
            }

            PushProcessBudget(force: true);
        }
    }

    /// <summary>Whether the output is multisampled (constructor parameter).</summary>
    public bool Antialias { get; }

    /// <summary>Whether the drawing buffer is transparent (constructor parameter).</summary>
    public bool Alpha { get; }

    /// <summary>Requested MSAA samples (constructor parameter; any value above 0 means 4×).</summary>
    public int Samples { get; }

    /// <summary>Whether a depth buffer is used (constructor parameter).</summary>
    public bool Depth { get; }

    /// <summary>This renderer's own scene-target cap (constructor parameter <see cref="WebGPURendererParameters.MaxTargetBytes"/>).</summary>
    internal long? RendererMaxTargetBytes { get; }

    /// <summary>
    /// Whether the process runs on iOS/Android (mobile defaults: 80 MiB target budget, pixel ratio cap 1.5). Tests
    /// read the seam through <see cref="DefaultMaxTargetBytes"/> and <see cref="ThreeView.DefaultMaxPixelRatio"/>.
    /// </summary>
    internal static bool IsMobilePlatform => OperatingSystem.IsIOS() || OperatingSystem.IsAndroid();

    /// <summary>The default process target budget for a mobile or desktop process.</summary>
    internal static long DefaultMaxTargetBytes(bool mobile) => (mobile ? 80 : 256) * MiB;

    /// <summary>The native resync epoch the uploaded resources belong to (bumped on device change/reset).</summary>
    internal uint ResyncEpoch => _tracker.ResyncEpoch;

    /// <summary>
    /// Whether the last submit could not consume its uploads (no device cached yet, e.g. right after a GPU reset):
    /// the view renders the last scene again on its next frame so the skipped meshes appear.
    /// </summary>
    internal bool UploadsPending { get; private set; }

    /// <summary>
    /// Whether the native <c>ravia_three</c> renderer in the unified <c>ravia_native</c> engine is loaded (Ravia
    /// addition). <see langword="false"/> when no native engine library is present (for example in ManagedOnly hosts):
    /// <see cref="Render"/> then only updates matrices and statistics.
    /// </summary>
    public bool IsAvailable => _native is not null;

    /// <summary>Whether objects are sorted before rendering (default <see langword="true"/>).</summary>
    public bool SortObjects { get; set; } = true;

    /// <summary>Whether the output is cleared before rendering (default <see langword="true"/>).</summary>
    public bool AutoClear { get; set; } = true;

    /// <summary>The tone mapping of the output pass (default <see cref="Three.ToneMapping.None"/>; every r186 operator renders, <see cref="Three.ToneMapping.Custom"/> renders as none).</summary>
    public ToneMapping ToneMapping { get; set; } = ToneMapping.None;

    /// <summary>The tone mapping exposure (default 1).</summary>
    public float ToneMappingExposure { get; set; } = 1;

    /// <summary>The output colour space (default <see cref="ColorSpace.SRGB"/>).</summary>
    public ColorSpace OutputColorSpace { get; set; } = ColorSpace.SRGB;

    /// <summary>Render statistics (three.js <c>renderer.info</c>).</summary>
    public RendererInfo Info { get; } = new();

    /// <summary>The view showing this renderer, set while a <see cref="ThreeView"/> is mounted with it.</summary>
    internal ThreeView? View { get; set; }

    /// <summary>The internal native handle owner (<see langword="null"/> when the native engine library is unavailable).</summary>
    internal ThreeRenderer? Native => _native;

    internal bool DeviceReady { get; private set; }

    /// <summary>Number of successful native submits (a view renders its producer when this changes).</summary>
    internal long SubmitCount { get; private set; }

    /// <summary>Whether an animation loop is set.</summary>
    internal bool HasAnimationLoop => _loopCallback is not null;

    /// <summary>The resource tracker (tests).</summary>
    internal ResourceTracker Tracker => _tracker;

    /// <summary>The draw-list writer (tests).</summary>
    internal DrawListWriter Writer => _writer;

    /// <summary>Test hook run just before the native submit (appends bogus records, for example).</summary>
    internal Action<DrawListWriter>? TestBeforeSubmit { get; set; }

    /// <summary>Whether <see cref="Dispose"/> has run.</summary>
    internal bool IsDisposed => _disposed;

    /// <summary>
    /// Sets the animation loop called by the mounted <see cref="ThreeView"/> every frame with the time in
    /// milliseconds, or clears it with <see langword="null"/> (three.js <c>setAnimationLoop</c>). Capturing lambdas
    /// allocate once here, never per frame; prefer <see cref="SetAnimationLoop{TState}"/> with a static lambda.
    /// </summary>
    public void SetAnimationLoop(Action<double>? callback)
    {
        _loopCallback = callback;
        _loopState = null;
        _loopInvoker = callback is null ? null : s_plainLoop;
        View?.RequestFrame();
    }

    /// <summary>
    /// Clears the animation loop without asking the view for another frame (unlike <c>SetAnimationLoop(null)</c>):
    /// <c>&lt;ThreeCanvas&gt;</c> disarms its one-shot <see cref="FrameLoop.Demand"/> loop this way (F1c C4).
    /// </summary>
    internal void ClearAnimationLoopQuiet()
    {
        _loopCallback = null;
        _loopState = null;
        _loopInvoker = null;
    }

    /// <summary>
    /// Sets an animation loop that receives <paramref name="state"/> (use a <c>static</c> lambda: 0 B per frame), or
    /// clears it with a <see langword="null"/> callback.
    /// </summary>
    public void SetAnimationLoop<TState>(TState state, Action<TState, double>? callback)
        where TState : class
    {
        _loopCallback = callback;
        _loopState = callback is null ? null : state;
        _loopInvoker = callback is null ? null : LoopInvoker<TState>.Invoke;
        View?.RequestFrame();
    }

    /// <summary>Sets the device pixel ratio used for the scene targets (default 1; a <see cref="ThreeView"/> sets the host ratio).</summary>
    public void SetPixelRatio(float value)
    {
        if (!float.IsFinite(value) || value <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "The pixel ratio must be positive and finite.");
        }

        _pixelRatio = value;
    }

    /// <summary>Returns the device pixel ratio.</summary>
    public float GetPixelRatio() => _pixelRatio;

    /// <summary>
    /// Sets the logical drawing size (a <see cref="ThreeView"/> with <c>AutoSize</c> calls this from layout).
    /// <paramref name="updateStyle"/> is accepted for three.js compatibility and ignored (no DOM canvas).
    /// </summary>
    public void SetSize(float width, float height, bool updateStyle = true)
    {
        _ = updateStyle;
        _width = width;
        _height = height;
    }

    /// <summary>Writes the logical drawing size into <paramref name="target"/>.</summary>
    public ref Vector2 GetSize(ref Vector2 target) => ref target.Set(_width, _height);

    /// <summary>Writes the drawing buffer size (size × pixel ratio, floored) into <paramref name="target"/>.</summary>
    public ref Vector2 GetDrawingBufferSize(ref Vector2 target) =>
        ref target.Set(MathF.Floor(_width * _pixelRatio), MathF.Floor(_height * _pixelRatio));

    /// <summary>Sets the clear colour and alpha (three.js <c>setClearColor(color, alpha = 1)</c>).</summary>
    public void SetClearColor(Color color, float alpha = 1)
    {
        _clearColor = color;
        _clearAlpha = alpha;
    }

    /// <summary>Writes the clear colour into <paramref name="target"/>.</summary>
    public ref Color GetClearColor(ref Color target)
    {
        target = _clearColor;
        return ref target;
    }

    /// <summary>Sets the clear alpha.</summary>
    public void SetClearAlpha(float alpha) => _clearAlpha = alpha;

    /// <summary>Returns the clear alpha (default 0 when <see cref="Alpha"/>, else 1).</summary>
    public float GetClearAlpha() => _clearAlpha;

    /// <summary>Initialises the renderer (no-op: the native renderer is ready at construction).</summary>
    public Task Init() => Task.CompletedTask;

    /// <summary>Initialises the renderer asynchronously (no-op, three.js <c>await renderer.init()</c> compatibility).</summary>
    public Task InitAsync() => Task.CompletedTask;

    /// <summary>
    /// Renders <paramref name="scene"/> seen through <paramref name="camera"/> (three.js <c>render</c>): updates the
    /// world matrices, switches the camera to <see cref="CoordinateSystem.WebGPU"/>, projects the visible meshes into
    /// one packed draw list and flushes it to the native renderer, which culls, sorts and draws it at the view's next
    /// frame. Called outside the animation loop it also asks the view to redraw. The renderer remembers the last
    /// <c>(scene, camera)</c>: a <see cref="ThreeView"/> re-renders it after a resize, device change or re-attach.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The renderer was disposed.</exception>
    public void Render(Object3D scene, Camera camera)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(camera);
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireOutsideRender();
        _rendering = true;
        try
        {
            RenderCore(scene, camera);
        }
        finally
        {
            _rendering = false;
        }
    }

    internal float? ManualVideoDelta { get; set; }
    private long _lastManualTime;
    private bool _rendering;

    private void RequireOutsideRender()
    {
        if (_rendering)
            throw new InvalidOperationException("Cannot reenter or release the renderer while submitting a frame.");
    }

    private void RenderCore(Object3D scene, Camera camera)
    {
        if ((!_inLoop && View?.FrameLoop == FrameLoop.Never) || ManualVideoDelta.HasValue)
        {
            long now = Stopwatch.GetTimestamp();
            float delta = ManualVideoDelta ?? (_lastManualTime == 0 ? 0 : (float)Stopwatch.GetElapsedTime(_lastManualTime, now).TotalSeconds);
            ManualVideoDelta = null;
            _lastManualTime = now;
            TickVideo(delta);
        }
        else
        {
            _lastManualTime = 0;
        }
        Info.Calls++;
        Info.Render.Calls++;
        Info.Render.FrameCalls++;
        _lastScene = scene;
        _lastCamera = camera;
        TextureBudget.Tick();
        DecodeScheduler.OnRender();
        _ = SyncNativeState();

        if (scene.MatrixWorldAutoUpdate)
        {
            scene.UpdateMatrixWorld();
        }

        if (camera.Parent is null && camera.MatrixWorldAutoUpdate)
        {
            camera.UpdateMatrixWorld();
        }

        if (camera.CoordinateSystem != CoordinateSystem.WebGPU)
        {
            camera.CoordinateSystem = CoordinateSystem.WebGPU;
            switch (camera)
            {
                case PerspectiveCamera perspective:
                    perspective.UpdateProjectionMatrix();
                    break;
                case OrthographicCamera orthographic:
                    orthographic.UpdateProjectionMatrix();
                    break;
            }
        }

        _writer.Reset();
        _shadowMode = ShadowMap.Mode();
        _acceptedLights = 0;
        _projectorCount = 0;
        _tracker.BeginFrame(_writer);
        try
        {
            ProjectScene(scene, camera.Layers);
        }
        catch
        {
            // A callback threw between staging and the submit: undo pins, reserved texture bytes and records, and
            // put the releases already moved into the writer back in the queue.
            AbandonFrame();
            throw;
        }

        if (_native is null)
        {
            _writer.ReleasePins();
            _tracker.EndDynamic(false);
            _tracker.EndGenerated(false, _writer);
            _tracker.Abandon(requeueReleases: false);
            Info.Render.Errors += _tracker.FrameErrors;
            return;
        }

        Submit(scene, camera);
        if (!_inLoop)
        {
            View?.RequestFrame();
        }
    }

    /// <summary>
    /// Releases the native renderer handle (three.js <c>dispose</c>). A view still showing it keeps its last frame
    /// until it unmounts (plan F0b contract); geometries/materials stay usable with another renderer.
    /// </summary>
    public void Dispose()
    {
        RequireOutsideRender();
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _loopCallback = null;
        _loopState = null;
        _loopInvoker = null;
        _lastScene = null;
        _lastCamera = null;
        _preload.Clear();
        _filtered.Clear();
        DisposeReopenWake();
        _tracker.Dispose();
        _native?.Dispose();
        _writer.Dispose();
        TextureReady = null;
        RedrawRequested = null;
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Runs the animation loop once with <paramref name="timeMs"/>; returns <see langword="false"/> when none is set.
    /// Exceptions propagate to the caller (the view clears the loop).
    /// </summary>
    internal bool InvokeAnimationLoop(double timeMs)
    {
        Delegate? callback = _loopCallback;
        if (callback is null || _loopInvoker is null)
        {
            return false;
        }

        _inLoop = true;
        try
        {
            _loopInvoker(_loopState, callback, timeMs);
        }
        finally
        {
            _inLoop = false;
        }

        return true;
    }

    /// <summary>
    /// Re-renders the last <c>(scene, camera)</c> as if from inside the loop (no extra redraw request). Returns
    /// <see langword="false"/> when there is none or the renderer was disposed.
    /// </summary>
    internal bool RenderLast()
    {
        if (_disposed || _lastScene is null || _lastCamera is null)
        {
            return false;
        }

        bool wasInLoop = _inLoop;
        _inLoop = true;
        try
        {
            Render(_lastScene, _lastCamera);
        }
        finally
        {
            _inLoop = wasInLoop;
        }

        return true;
    }

    /// <summary>
    /// Polls the native state (<c>ravia_three_renderer_query_info</c>): refreshes the target and memory fields of
    /// <see cref="Info"/> and, when the resync epoch changed (device change or reset), forgets every uploaded
    /// version so the next <see cref="Render"/> re-sends all resources. Returns <see langword="true"/> on an epoch
    /// change. Allocation-free.
    /// </summary>
    internal unsafe bool SyncNativeState()
    {
        if (_native is null || _disposed)
        {
            return false;
        }

        RaviaThreeInfo info = default;
        if (_native.QueryInfo(&info) != ThreeNativeStatus.Ok)
        {
            return false;
        }

        ApplyState(in info);
        DeviceReady = (info.Flags & 0x10000) != 0;
        RefreshAssetCaps(info.ResyncEpoch);
        if (!_tracker.Resync(info.ResyncEpoch)) return false;
        _tracker.PurgeDynamic();
        _tracker.PurgeGenerated();
        Info.Memory.TextureWorkBytes = _tracker.WorkBytes;
        return true;
    }

    /// <summary>Drops the native GPU state (device lost, tests): the next frames re-upload everything.</summary>
    internal void ResetGpuState()
    {
        CancelReopenWake();
        if (_native is not null && !_disposed)
        {
            if (_native.ResetGpuState() == ThreeNativeStatus.Ok) RefreshRenderInfo();
        }
    }

    /// <summary>Pushes <see cref="MaxTargetBytes"/> to the native process budget (once, or again after a set).</summary>
    private static unsafe void PushProcessBudget(bool force)
    {
        lock (s_budgetLock)
        {
            if (s_budgetPushed && !force)
            {
                return;
            }

            try
            {
                s_budgetPushed = ThreeNative.SetTargetBudget((ulong)s_maxTargetBytes) == ThreeNativeStatus.Ok;
            }
            catch (EntryPointNotFoundException)
            {
                // Native engine unavailable: nothing renders, nothing to budget.
            }
            catch (DllNotFoundException)
            {
            }
        }
    }

    private void ApplyState(in RaviaThreeInfo info)
    {
        RendererRenderInfo render = Info.Render;
        render.SampleCount = (int)info.SampleCount;
        render.PixelRatio = info.PixelRatio;
        render.ShadowsDegraded = (info.Flags & 16) != 0;
        render.ShadowsOverBudget = (info.Flags & 32) != 0;
        render.ProjectorsOverflowed = (info.Flags & 64) != 0;
        render.TiledLighting = (info.Flags & 128) != 0;
        render.ShadowLights = (int)((info.Flags >> 8) & 255);
        render.TargetBytes = (long)info.TargetBytes;
        render.Degraded = (info.Flags & ThreeAbi.InfoDegraded) != 0;
        render.OverBudget = (info.Flags & ThreeAbi.InfoOverBudget) != 0;
        Info.Memory.Geometries = info.Geometries;
        Info.Memory.Materials = info.Materials;
        Info.Memory.Textures = info.Textures;
        Info.Memory.TextureBytes = (long)info.TextureBytes;
    }

    /// <summary>Undoes a frame that will not reach the native renderer because something threw before the submit.</summary>
    private void AbandonFrame()
    {
        _writer.ReleasePins();
        _tracker.EndDynamic(false);
        _tracker.EndGenerated(false, _writer);
        _tracker.Abandon(requeueReleases: true);
    }

    private unsafe void Submit(Object3D scene, Camera camera)
    {
        try
        {
            TestBeforeSubmit?.Invoke(_writer);
        }
        catch
        {
            AbandonFrame();
            throw;
        }

        ResourceTracker.ResolveUploadPointers(_writer);
        RaviaThreeInfo info = default;
        RaviaThreeFrameDesc desc = default;
        desc.AbiVersion = ThreeAbi.AbiVersion;
        desc.StructSize = (uint)sizeof(RaviaThreeFrameDesc);
        CopyMatrix(in camera.MatrixWorldInverse, desc.View);
        CopyMatrix(in camera.ProjectionMatrix, desc.Projection);
        WriteClear(scene, desc.Clear, out bool forceClear);
        uint flags = 0;
        if (AutoClear || forceClear)
        {
            flags |= ThreeAbi.FrameAutoClear;
        }

        if (SortObjects)
        {
            flags |= ThreeAbi.FrameSortObjects;
        }

        if (Alpha)
        {
            flags |= ThreeAbi.FrameAlpha;
        }

        if (Antialias || Samples > 0)
        {
            flags |= ThreeAbi.FrameMultisample;
        }

        desc.Flags = flags;
        desc.ToneMapping = (uint)ToneMapping;
        desc.Exposure = ToneMappingExposure;
        desc.OutputColorSpace = (uint)OutputColorSpace;
        desc.PixelRatio = _pixelRatio;
        desc.Width = _width;
        desc.Height = _height;
        desc.Items = (ulong)_writer.Items;
        desc.ItemCount = (uint)_writer.ItemCount;
        desc.Materials = (ulong)_writer.Materials;
        desc.MaterialCount = (uint)_writer.MaterialCount;
        desc.Uploads = (ulong)_writer.Uploads;
        desc.UploadCount = (uint)_writer.UploadCount;
        desc.Releases = (ulong)_writer.Releases;
        desc.ReleaseCount = (uint)_writer.ReleaseCount;
        desc.InfoOut = (ulong)&info;
        desc.Shadows = (ulong)_writer.Shadows;
        desc.ShadowCount = (uint)_writer.ShadowCount;
        desc.ShadowMode = _shadowMode;
        _writer.ResolveEnvironment(ref desc);
        desc.Lights = (ulong)_writer.Lights;
        desc.LightCount = (uint)_writer.LightCount;
        desc.Textures = (ulong)_writer.Textures;
        desc.TextureCount = (uint)_writer.TextureCount;
        desc.MaterialMaps = (ulong)_writer.MaterialMaps;
        desc.MaterialMapCount = (uint)_writer.MaterialMapCount;
        WriteFog(scene, ref desc);

        ThreeNativeStatus status;
        try
        {
            status = _native!.Submit(&desc);
        }
        catch
        {
            AbandonFrame();
            throw;
        }
        finally
        {
            // Pinned DataTexture arrays and borrowed decoded images are read during the submit only (plan D9).
            _writer.ReleasePins();
            _writer.TrimStaging();
        }

        Info.Render.Errors += _tracker.FrameErrors;
        if (status != ThreeNativeStatus.Ok)
        {
            _tracker.EndDynamic(false);
            _tracker.EndGenerated(false, _writer);
            _tracker.Abandon(requeueReleases: true);
            Info.Render.Errors++;
            Debug.WriteLine($"THREE.WebGPURenderer: native submit failed ({status}).");
            return;
        }

        _tracker.EndDynamic(true);
        _tracker.EndGenerated(true, _writer);
        _tracker.Commit(in info);
        UploadsPending = (info.Flags & ThreeAbi.InfoUploadsDeferred) != 0;
        SubmitCount++;
        RendererRenderInfo render = Info.Render;
        render.DrawCalls += info.DrawCalls;
        render.Triangles += info.Triangles;
        render.Lines += info.Lines;
        render.Culled += info.Culled;
        render.Errors += info.Errors;
        ApplyState(in info);
        ApplyTextureState(in info);
    }

    /// <summary>Writes <see cref="Scene.Fog"/> into the frame (plan m10b A9; linear colour, r186 <c>Fog.js</c>).</summary>
    private static unsafe void WriteFog(Object3D scene, ref RaviaThreeFrameDesc desc)
    {
        switch (scene)
        {
            case Scene { Fog: Fog linear }:
                desc.FogKind = ThreeAbi.FogLinear;
                desc.FogParams[0] = linear.Near;
                desc.FogParams[1] = linear.Far;
                WriteFogColor(ref desc, linear.Color);
                break;
            case Scene { Fog: FogExp2 exp2 }:
                desc.FogKind = ThreeAbi.FogExp2;
                desc.FogParams[2] = exp2.Density;
                WriteFogColor(ref desc, exp2.Color);
                break;
        }
    }

    private static unsafe void WriteFogColor(ref RaviaThreeFrameDesc desc, in Color color)
    {
        desc.FogColor[0] = color.R;
        desc.FogColor[1] = color.G;
        desc.FogColor[2] = color.B;
        desc.FogColor[3] = 1;
    }

    /// <summary>
    /// Writes the premultiplied linear clear colour: a <see cref="Scene.Background"/> colour (alpha forced to 1 and
    /// always cleared, r186 <c>Background.js</c>) or the renderer clear colour/alpha.
    /// </summary>
    private unsafe void WriteClear(Object3D scene, float* clear, out bool forceClear)
    {
        if (scene is Scene { Background: { Color: { } background } })
        {
            clear[0] = background.R;
            clear[1] = background.G;
            clear[2] = background.B;
            clear[3] = 1;
            forceClear = true;
            return;
        }

        float a = _clearAlpha;
        clear[0] = _clearColor.R * a;
        clear[1] = _clearColor.G * a;
        clear[2] = _clearColor.B * a;
        clear[3] = a;
        forceClear = false;
    }

    private static unsafe void CopyMatrix(in Matrix4 m, float* dst)
    {
        for (int i = 0; i < 16; i++)
        {
            dst[i] = m.Elements[i];
        }
    }

    /// <summary>Cached 0-B invoker of a stateful loop callback.</summary>
    private static class LoopInvoker<TState>
        where TState : class
    {
        internal static readonly Action<object?, Delegate, double> Invoke =
            static (state, callback, time) => ((Action<TState, double>)callback)((TState)state!, time);
    }
}
