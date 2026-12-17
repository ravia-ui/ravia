namespace Ravia;

/// <summary>
/// Thread-safe invalidation sink attached to an <see cref="IGpuViewport"/> so it can request
/// an offscreen redraw from any thread while preserving 0.0% idle CPU when inactive.
/// </summary>
public interface IGpuViewportInvalidationHost
{
    /// <summary>
    /// Marks the owning <see cref="IGpuViewport"/> dirty for an offscreen redraw and wakes the
    /// demand-driven host event loop without triggering a full UI relayout.
    /// </summary>
    void RequestRedraw();

    /// <summary>
    /// Marks strictly <paramref name="viewport"/> dirty for an offscreen redraw without forcing
    /// sibling <c>&lt;GpuViewport&gt;</c> slots (such as a live map) to re-render, and wakes the
    /// demand-driven host event loop (0 B steady-state GC).
    /// </summary>
    void RequestRedraw(IGpuViewport viewport) => RequestRedraw();

    /// <summary>
    /// Wakes the demand-driven host event loop without marking viewport slots dirty for redraw
    /// (used by external-texture engines that pace frame acquisition in <see cref="IGpuViewport.Tick"/>).
    /// </summary>
    void RequestWake() => RequestRedraw();

    /// <summary>
    /// Polls completed GPU work on the active backend so retired external textures (such as Apple
    /// <c>IOSurfaceRef</c> rings) invoke their release callbacks without blocking.
    /// </summary>
    void PollExternalRetirements()
    {
    }

    /// <summary>
    /// Synchronously clears any external backing texture on <paramref name="handle"/> and flushes
    /// pending GPU retirements before producer teardown.
    /// </summary>
    void ClearExternalBacking(GpuViewportHandle handle)
    {
        _ = handle;
    }
}

/// <summary>
/// Custom GPU-rendered viewport contract hosted inside a <c>&lt;GpuViewport Viewport="@_vp"&gt;</c>
/// element. Renders zero-copy into a layout-sized, HiDPI-snapped offscreen <c>Rgba8Unorm</c>
/// (perceptual sRGB) texture composited seamlessly beneath <c>.ravia</c> overlays at 120 Hz.
/// </summary>
/// <remarks>
/// Bind each <see cref="IGpuViewport"/> instance to at most one active <c>&lt;GpuViewport&gt;</c>
/// element at a time (1:1 ownership). Steady-state <see cref="Render"/> calls must allocate 0 bytes
/// on the managed GC heap.
/// </remarks>
public interface IGpuViewport
{
    /// <summary>Desired offscreen render target options (optional <c>Depth24Plus</c>, alpha mode, Y-flip).</summary>
    GpuViewportOptions Options => GpuViewportOptions.Default;

    /// <summary>
    /// When <c>true</c>, the host drives vsync-synchronized <see cref="Tick"/> callbacks without
    /// triggering UI relayouts; returns to 0.0% idle CPU immediately when <c>false</c>.
    /// </summary>
    bool WantsAnimationTick => false;

    /// <summary>
    /// Called when mounted or unmounted so the viewport can wake the demand-driven loop via
    /// <see cref="IGpuViewportInvalidationHost.RequestRedraw()"/>.
    /// </summary>
    void AttachInvalidationHost(IGpuViewportInvalidationHost? host)
    {
        _ = host;
    }

    /// <summary>
    /// Advances time-based viewport state by <paramref name="deltaTimeSeconds"/> when
    /// <see cref="WantsAnimationTick"/> is <c>true</c>. Call <c>RequestRedraw()</c> to schedule
    /// a zero-relayout <c>CachedViewportRedraw</c> frame.
    /// </summary>
    void Tick(float deltaTimeSeconds)
    {
        _ = deltaTimeSeconds;
    }

    /// <summary>
    /// Invoked when the underlying GPU device is replaced (e.g., Android <c>SurfaceDestroyed</c> or
    /// dual-device handoff). Clear cached <see cref="GpuPipelineHandle"/> and <see cref="GpuBufferHandle"/>
    /// fields so they are lazily recreated on the next <see cref="Render"/> call.
    /// </summary>
    void OnGpuDeviceLost()
    {
    }

    /// <summary>
    /// Records zero-GC offscreen GPU draw commands into <paramref name="context"/> after Flexbox layout
    /// has finalized the viewport's exact physical pixel dimensions.
    /// </summary>
    void Render(ref GpuViewportRenderContext context);
}

/// <summary>
/// Backend seam abstracting native offscreen <c>wgpu</c> viewport storage and custom pass execution.
/// Implemented by <c>Ravia.Gpu.RaviaGpuSurface</c> and <c>Ravia.Gpu.RaviaHeadlessRenderer</c>.
/// </summary>
public interface IGpuViewportBackend
{
    /// <summary>Maximum 2D texture dimension supported by the underlying GPU device.</summary>
    uint MaxTextureDimension2D => 8192;

    /// <summary>Configures the offscreen viewport VRAM byte budget (<c>MaxViewportBytes</c>).</summary>
    void SetViewportBudget(ulong maxBytes);

    /// <summary>Registers a new logical offscreen viewport handle (0 bytes allocated until resized).</summary>
    GpuViewportHandle CreateViewport(in GpuViewportOptions options);

    /// <summary>
    /// Allocates or resizes an offscreen viewport texture pair to snapped physical pixels.
    /// When an exception is thrown, <see cref="GpuViewportManager"/> immediately discards
    /// <paramref name="handle"/> via <see cref="DestroyViewport"/> and lazily creates a fresh handle
    /// on a subsequent frame.
    /// </summary>
    void ResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight);

    /// <summary>
    /// Attempts to allocate or resize an offscreen viewport texture pair to snapped physical pixels.
    /// Returns <c>false</c> when the resize would exceed the configured <c>MaxViewportBytes</c> budget
    /// (bounded resource failure with 0 B managed allocations; any existing backing for
    /// <paramref name="handle"/> MUST remain intact). Throws on invalid arguments or fatal GPU errors,
    /// in which case <see cref="GpuViewportManager"/> discards <paramref name="handle"/> via
    /// <see cref="DestroyViewport"/> so backends may either discard or retain the old backing prior to
    /// throwing without desynchronizing residency accounting.
    /// </summary>
    bool TryResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight)
    {
        ResizeViewport(handle, physicalWidth, physicalHeight);
        return true;
    }

    /// <summary>
    /// Destroys an offscreen viewport handle and frees its GPU textures immediately.
    /// Custom backends that rely on the default <see cref="TryDestroyViewport"/> implementation must
    /// keep <see cref="DestroyViewport"/> idempotent on already-destroyed handles (no-op if a prior
    /// call already released <paramref name="handle"/> before throwing), or override
    /// <see cref="TryDestroyViewport"/> to return <c>true</c> for already-destroyed handles.
    /// </summary>
    void DestroyViewport(GpuViewportHandle handle);

    /// <summary>
    /// Retry-safe viewport handle destruction used by <see cref="GpuViewportManager"/> during
    /// failure recovery, unmount pruning, and teardown.
    /// Returns <c>true</c> once <paramref name="handle"/> is guaranteed destroyed (including when
    /// <paramref name="handle"/> was already released by an earlier call that threw after releasing it).
    /// Returning <c>false</c> defers destruction without throwing and requires
    /// <see cref="SubscribeCleanupReady"/> to return <c>true</c> so the backend can wake idle cleanup
    /// when ready; otherwise <see cref="GpuViewportManager"/> retains ownership of <paramref name="handle"/>
    /// and throws <see cref="InvalidOperationException"/>. Throwing any exception also retains ownership
    /// until destruction succeeds or the host explicitly calls
    /// <see cref="GpuViewportManager.NotifyBackendDisposed"/>.
    /// </summary>
    bool TryDestroyViewport(GpuViewportHandle handle)
    {
        DestroyViewport(handle);
        return true;
    }

    /// <summary>
    /// Optional subscription hook registered by <see cref="GpuViewportManager"/> so a backend that
    /// defers destruction (returning <c>false</c> from <see cref="TryDestroyViewport"/>) can signal
    /// readiness from any thread to wake every subscribed manager without causing an idle spin.
    /// Returns <c>true</c> when the backend supports readiness notifications; the default no-op
    /// implementation returns <c>false</c>. Multiple <see cref="GpuViewportManager"/> instances may
    /// subscribe independently to a shared backend.
    /// </summary>
    bool SubscribeCleanupReady(Action notifyCleanupReady)
    {
        _ = notifyCleanupReady;
        return false;
    }

    /// <summary>
    /// Removes a previously registered <paramref name="notifyCleanupReady"/> callback without
    /// affecting subscriptions owned by other <see cref="GpuViewportManager"/> instances sharing
    /// this backend.
    /// </summary>
    void UnsubscribeCleanupReady(Action notifyCleanupReady)
    {
        _ = notifyCleanupReady;
    }

    /// <summary>Purges allocated offscreen viewport textures (mobile background / critical memory hook).</summary>
    void PurgeViewports(bool aggressive);

    /// <summary>Returns current offscreen viewport VRAM and resource telemetry.</summary>
    GpuViewportStats GetViewportStats();

    /// <summary>Compiles and registers a custom WGSL render pipeline on the shared GPU device.</summary>
    GpuPipelineHandle CreatePipeline(in GpuPipelineDescriptor descriptor);

    /// <summary>Destroys a previously compiled custom WGSL render pipeline.</summary>
    void DestroyPipeline(GpuPipelineHandle handle);

    /// <summary>Creates a persistent GPU vertex or index buffer with optional initial bytes (4-byte aligned).</summary>
    GpuBufferHandle CreateBuffer(GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData = default);

    /// <summary>Updates a 4-byte-aligned byte slice of an existing GPU vertex or index buffer.</summary>
    void UpdateBuffer(GpuBufferHandle handle, uint offsetBytes, ReadOnlySpan<byte> data);

    /// <summary>Destroys a previously created GPU vertex or index buffer.</summary>
    void DestroyBuffer(GpuBufferHandle handle);

    /// <summary>Executes a single batched offscreen render pass into <paramref name="handle"/> with 0 GC allocations.</summary>
    void ExecuteViewportPass(
        GpuViewportHandle handle,
        ReadOnlySpan<GpuDrawCommand> commands,
        ReadOnlySpan<byte> inlineUniformBytes,
        float clearR,
        float clearG,
        float clearB,
        float clearA,
        float clearDepth,
        GpuLoadOp loadOp,
        GpuDepthLoadOp depthLoadOp);

    /// <summary>True when this backend can attach native (in-process Rust) viewport producers.</summary>
    bool SupportsNativeProducers => false;

    /// <summary>
    /// Attaches (or with <see cref="GpuNativeProducerKind.None"/>, detaches) a native producer on
    /// <paramref name="handle"/>. Returns <c>false</c> when the backend, native build, or GPU does not support
    /// it, or when the arguments or handle are rejected; throws for any other native failure.
    /// </summary>
    bool TryAttachNativeProducer(GpuViewportHandle handle, GpuNativeProducerKind kind, in GpuNativeProducerArgs args)
    {
        _ = handle;
        _ = kind;
        _ = args;
        return false;
    }

    /// <summary>Renders the native producer attached to <paramref name="handle"/> into its offscreen texture.</summary>
    void RenderNativeProducer(GpuViewportHandle handle, float dpiScale)
    {
        _ = handle;
        _ = dpiScale;
        throw new NotSupportedException("This GPU viewport backend does not support native producers.");
    }

    /// <summary>
    /// Imports an Apple <c>IOSurfaceRef</c> zero-copy into <paramref name="handle"/>.
    /// Returns <c>false</c> when unsupported on the current platform or when <c>MaxViewportBytes</c>
    /// would be exceeded (in which case <paramref name="releaseCallback"/> is never invoked).
    /// </summary>
    bool TryImportAppleIoSurface(
        GpuViewportHandle handle,
        nint ioSurfaceRef,
        uint expectedWidth,
        uint expectedHeight,
        GpuViewportFlags flags,
        nint releaseCallback = 0,
        nint releaseContext = 0)
    {
        _ = handle;
        _ = ioSurfaceRef;
        _ = expectedWidth;
        _ = expectedHeight;
        _ = flags;
        _ = releaseCallback;
        _ = releaseContext;
        return false;
    }

    /// <summary>
    /// Imports an Apple <c>IOSurfaceRef</c> zero-copy into <paramref name="handle"/>, reporting via
    /// <paramref name="budgetExceeded"/> whether a <c>false</c> return was caused specifically by
    /// <c>MaxViewportBytes</c> rather than an unsupported platform or pixel format.
    /// </summary>
    bool TryImportAppleIoSurface(
        GpuViewportHandle handle,
        nint ioSurfaceRef,
        uint expectedWidth,
        uint expectedHeight,
        GpuViewportFlags flags,
        nint releaseCallback,
        nint releaseContext,
        out bool budgetExceeded)
    {
        budgetExceeded = false;
        return TryImportAppleIoSurface(
            handle,
            ioSurfaceRef,
            expectedWidth,
            expectedHeight,
            flags,
            releaseCallback,
            releaseContext);
    }

    /// <summary>
    /// Imports an Android <c>AHardwareBuffer*</c> via GPU-only Vulkan copy into <paramref name="handle"/>.
    /// On <c>false</c> or exception, <paramref name="fenceFd"/> is never closed and
    /// <paramref name="releaseCallback"/> is never invoked.
    /// </summary>
    bool TryImportAndroidHardwareBuffer(
        GpuViewportHandle handle,
        nint hardwareBufferPtr,
        int fenceFd,
        uint expectedWidth,
        uint expectedHeight,
        GpuViewportFlags flags,
        nint releaseCallback,
        nint releaseContext,
        out bool budgetExceeded)
    {
        _ = handle;
        _ = hardwareBufferPtr;
        _ = fenceFd;
        _ = expectedWidth;
        _ = expectedHeight;
        _ = flags;
        _ = releaseCallback;
        _ = releaseContext;
        budgetExceeded = false;
        return false;
    }

    /// <summary>
    /// Uploads RGBA8 pixels into an external-backing viewport texture with 0 B managed allocations.
    /// Returns <c>false</c> when <c>MaxViewportBytes</c> would be exceeded.
    /// </summary>
    bool TryUploadViewportRgba8(
        GpuViewportHandle handle,
        ReadOnlySpan<byte> rgba8,
        uint width,
        uint height,
        uint strideBytes,
        GpuViewportFlags flags)
    {
        _ = handle;
        _ = rgba8;
        _ = width;
        _ = height;
        _ = strideBytes;
        _ = flags;
        return false;
    }

    /// <summary>
    /// Drops any external backing texture bound to <paramref name="handle"/> and synchronously
    /// drains retired GPU work so producer release callbacks complete before teardown.
    /// </summary>
    void ClearExternalViewportBacking(GpuViewportHandle handle)
    {
        _ = handle;
    }

    /// <summary>
    /// Polls completed GPU work on the active backend so retired external textures invoke their
    /// release callbacks promptly without starving fixed-depth producer rings.
    /// </summary>
    void PollExternalViewportRetirements()
    {
    }

    /// <summary>True when this backend supports custom WGSL compute pipelines and dispatches.</summary>
    bool SupportsCompute => false;

    /// <summary>Compiles and registers a custom WGSL compute pipeline on the shared GPU device.</summary>
    GpuComputePipelineHandle CreateComputePipeline(in GpuComputePipelineDescriptor descriptor)
    {
        _ = descriptor;
        throw new NotSupportedException("This GPU viewport backend does not support WGSL compute shaders.");
    }

    /// <summary>Destroys a previously compiled custom WGSL compute pipeline.</summary>
    void DestroyComputePipeline(GpuComputePipelineHandle handle)
    {
        _ = handle;
    }

    /// <summary>Dispatches a custom WGSL compute shader immediately on the shared GPU queue (0 B GC).</summary>
    void DispatchCompute(in GpuComputeDispatchCommand command, ReadOnlySpan<byte> inlineUniformBytes)
    {
        _ = command;
        _ = inlineUniformBytes;
        throw new NotSupportedException("This GPU viewport backend does not support WGSL compute shaders.");
    }
}
