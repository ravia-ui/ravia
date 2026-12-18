using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>
/// Stack-only zero-GC offscreen render-pass recorder passed to <see cref="IGpuViewport.Render"/>.
/// </summary>
/// <remarks>
/// Offscreen targets use non-sRGB <c>Rgba8Unorm</c> (perceptual sRGB passthrough) so WGSL fragment
/// colors match Ravia's main Metal, Android Vulkan, and headless UI output with zero double-gamma shift.
/// All draw commands and inline uniforms write into pre-allocated unmanaged staging slabs owned by
/// <see cref="GpuViewportManager"/> (0 bytes allocated on the managed GC heap in steady state).
/// </remarks>
public ref struct GpuViewportRenderContext
{
    private readonly GpuViewportManager _manager;
    private readonly IGpuViewportBackend _backend;
    private readonly bool _supportsCompute;

    private GpuPipelineHandle _currentPipeline;
    private GpuBufferHandle _currentVertexBuffer;
    private GpuBufferHandle _currentIndexBuffer;
    private GpuIndexFormat _currentIndexFormat;
    private uint _currentUniformOffset;
    private uint _currentUniformLength;
    private uint _scissorX;
    private uint _scissorY;
    private uint _scissorWidth;
    private uint _scissorHeight;

    private float _clearR;
    private float _clearG;
    private float _clearB;
    private float _clearA;
    private float _clearDepth;
    private GpuLoadOp _loadOp;
    private GpuDepthLoadOp _depthLoadOp;
    private bool _hasExplicitClear;
    private bool _nativeProducerAttached;
    private bool _nativeProducerRenderRequested;

    internal GpuViewportRenderContext(
        GpuViewportManager manager,
        IGpuViewportBackend backend,
        GpuViewportHandle viewportHandle,
        uint physicalWidth,
        uint physicalHeight,
        float logicalWidth,
        float logicalHeight,
        float dpiScale,
        uint deviceEpoch,
        bool hasDepthAttachment,
        uint sampleCount = 1,
        bool nativeProducerAttached = false,
        bool? supportsCompute = null)
    {
        _manager = manager;
        _backend = backend;
        _supportsCompute = supportsCompute ?? backend.SupportsCompute;
        ViewportHandle = viewportHandle;
        PhysicalWidth = physicalWidth;
        PhysicalHeight = physicalHeight;
        LogicalWidth = logicalWidth;
        LogicalHeight = logicalHeight;
        DpiScale = dpiScale;
        DeviceEpoch = deviceEpoch;
        HasDepthAttachment = hasDepthAttachment;
        SampleCount = sampleCount;
        _nativeProducerAttached = nativeProducerAttached;
        _nativeProducerRenderRequested = false;

        _currentPipeline = GpuPipelineHandle.None;
        _currentVertexBuffer = GpuBufferHandle.None;
        _currentIndexBuffer = GpuBufferHandle.None;
        _currentIndexFormat = GpuIndexFormat.Uint16;
        _currentUniformOffset = 0;
        _currentUniformLength = 0;
        _scissorX = 0;
        _scissorY = 0;
        _scissorWidth = 0;
        _scissorHeight = 0;

        _clearR = 0f;
        _clearG = 0f;
        _clearB = 0f;
        _clearA = 0f;
        _clearDepth = 1f;
        _loadOp = GpuLoadOp.Clear;
        _depthLoadOp = hasDepthAttachment ? GpuDepthLoadOp.Clear : GpuDepthLoadOp.None;
        _hasExplicitClear = false;
    }

    /// <summary>Native handle of the offscreen viewport target being rendered.</summary>
    public GpuViewportHandle ViewportHandle { get; }

    /// <summary>Snapped physical offscreen texture width in pixels.</summary>
    public uint PhysicalWidth { get; }

    /// <summary>Snapped physical offscreen texture height in pixels.</summary>
    public uint PhysicalHeight { get; }

    /// <summary>Logical content box width in points.</summary>
    public float LogicalWidth { get; }

    /// <summary>Logical content box height in points.</summary>
    public float LogicalHeight { get; }

    /// <summary>Active window DPI scale factor.</summary>
    public float DpiScale { get; }

    /// <summary>Monotonic GPU device epoch incremented whenever the underlying <c>wgpu::Device</c> changes.</summary>
    public uint DeviceEpoch { get; }

    /// <summary>True when this viewport target was created with <see cref="GpuViewportDepthFormat.Depth24Plus"/>.</summary>
    public bool HasDepthAttachment { get; }

    /// <summary>MSAA sample count of this viewport target (<c>1</c> or <c>4</c>).</summary>
    public uint SampleCount { get; }

    /// <summary>True when a native producer is attached to the current viewport handle (see <see cref="AttachNativeProducer"/>).</summary>
    public readonly bool IsNativeProducerAttached => _nativeProducerAttached;

    /// <summary>Number of draw commands currently recorded in this pass.</summary>
    public int CommandCount => _manager.RecordedCommandCount;

    internal float ClearR => _clearR;
    internal float ClearG => _clearG;
    internal float ClearB => _clearB;
    internal float ClearA => _clearA;
    internal float ClearDepthValue => _clearDepth;
    internal GpuLoadOp LoadOp => _loadOp;
    internal GpuDepthLoadOp DepthLoadOp => _depthLoadOp;
    internal bool HasRecordedPassWork => _hasExplicitClear || _manager.RecordedCommandCount > 0;
    internal readonly bool NativeProducerRenderRequested => _nativeProducerRenderRequested;

    /// <summary>Clears the offscreen color target (and optionally depth buffer when enabled) at pass start.</summary>
    public void Clear(float r, float g, float b, float a, float clearDepth = 1f)
    {
        _clearR = r;
        _clearG = g;
        _clearB = b;
        _clearA = a;
        _clearDepth = clearDepth;
        _loadOp = GpuLoadOp.Clear;
        _depthLoadOp = HasDepthAttachment ? GpuDepthLoadOp.Clear : GpuDepthLoadOp.None;
        _hasExplicitClear = true;
    }

    /// <summary>Preserves the offscreen color target (and optionally depth buffer) from the previous pass.</summary>
    /// <exception cref="InvalidOperationException">The viewport is multisampled (<see cref="SampleCount"/> <c>4</c>).</exception>
    public void PreservePrevious(bool preserveDepth = true)
    {
        if (SampleCount > 1)
        {
            throw new InvalidOperationException(
                "PreservePrevious is not available on 4x MSAA viewports: multisampled attachments are discarded after resolve.");
        }

        _loadOp = GpuLoadOp.Load;
        _depthLoadOp = HasDepthAttachment
            ? (preserveDepth ? GpuDepthLoadOp.Load : GpuDepthLoadOp.Clear)
            : GpuDepthLoadOp.None;
        _hasExplicitClear = true;
    }

    /// <summary>
    /// Compiles and registers a custom WGSL render pipeline on the shared GPU device (cold path). A
    /// <see cref="GpuPipelineDescriptor.SampleCount"/> of <c>0</c> targets this viewport's <see cref="SampleCount"/>.
    /// </summary>
    public GpuPipelineHandle CreatePipeline(in GpuPipelineDescriptor descriptor)
    {
        if (descriptor.SampleCount != 0)
        {
            return _manager.CreatePipelineLocked(_backend, in descriptor);
        }

        GpuPipelineDescriptor matched = descriptor with { SampleCount = SampleCount };
        return _manager.CreatePipelineLocked(_backend, in matched);
    }

    /// <summary>
    /// Attaches (or with <see cref="GpuNativeProducerKind.None"/>, detaches) a native producer that renders
    /// directly into this viewport's texture. Returns <c>false</c> when the backend, native build, or GPU does
    /// not support it or rejects the arguments. The attachment survives resizes and purges but not handle
    /// recreation (options change, device loss, backend rebind): check <see cref="IsNativeProducerAttached"/>.
    /// </summary>
    public bool AttachNativeProducer(GpuNativeProducerKind kind, in GpuNativeProducerArgs args)
    {
        // Native detaches the current producer before building the new one, so treat the viewport
        // as detached until the attach succeeds (also if the backend throws).
        _nativeProducerAttached = false;
        bool attached = _manager.AttachNativeProducerLocked(_backend, ViewportHandle, kind, in args);
        _nativeProducerAttached = attached && kind != GpuNativeProducerKind.None;
        return attached;
    }

    /// <summary>
    /// Renders the attached native producer into this viewport for this pass, in place of recorded draws.
    /// </summary>
    /// <exception cref="InvalidOperationException">No producer is attached, or draws or a clear were recorded.</exception>
    public void RenderNativeProducer()
    {
        if (!_nativeProducerAttached)
        {
            throw new InvalidOperationException("No native producer is attached to this viewport; call AttachNativeProducer first.");
        }

        ThrowIfMixedWithProducer();
        _nativeProducerRenderRequested = true;
    }

    private readonly void ThrowIfMixedWithProducer()
    {
        if (_hasExplicitClear || _manager.RecordedCommandCount > 0)
        {
            throw new InvalidOperationException(
                "A viewport pass cannot mix a native producer render with recorded draws, Clear, or PreservePrevious.");
        }
    }

    internal readonly void ValidateProducerPass()
    {
        if (_nativeProducerRenderRequested)
        {
            ThrowIfMixedWithProducer();
        }
    }

    /// <summary>Destroys a previously compiled custom WGSL render pipeline.</summary>
    public void DestroyPipeline(GpuPipelineHandle handle) =>
        _manager.DestroyPipelineLocked(_backend, handle);

    /// <summary>Creates a persistent GPU vertex or index buffer (4-byte aligned size).</summary>
    public GpuBufferHandle CreateBuffer(GpuBufferUsage usage, uint sizeBytes, scoped ReadOnlySpan<byte> initialData = default) =>
        _manager.CreateBufferLocked(_backend, usage, sizeBytes, initialData);

    /// <summary>Creates a persistent GPU vertex or index buffer initialized from a blittable struct span.</summary>
    public GpuBufferHandle CreateBuffer<T>(GpuBufferUsage usage, scoped ReadOnlySpan<T> initialElements)
        where T : unmanaged
    {
        ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(initialElements);
        return _manager.CreateBufferLocked(_backend, usage, (uint)bytes.Length, bytes);
    }

    /// <summary>Updates a 4-byte-aligned byte slice of an existing GPU buffer.</summary>
    public void UpdateBuffer(GpuBufferHandle handle, uint offsetBytes, scoped ReadOnlySpan<byte> data) =>
        _manager.UpdateBufferLocked(_backend, handle, offsetBytes, data);

    /// <summary>Updates a persistent GPU buffer from a blittable struct span with 0 GC allocations.</summary>
    public void UpdateBuffer<T>(GpuBufferHandle handle, uint offsetBytes, scoped ReadOnlySpan<T> elements)
        where T : unmanaged =>
        _manager.UpdateBufferLocked(_backend, handle, offsetBytes, MemoryMarshal.AsBytes(elements));

    /// <summary>Destroys a previously created GPU vertex or index buffer.</summary>
    public void DestroyBuffer(GpuBufferHandle handle) =>
        _manager.DestroyBufferLocked(_backend, handle);

    /// <summary>Selects the active custom WGSL render pipeline for subsequent draw commands.</summary>
    public void SetPipeline(GpuPipelineHandle pipeline) => _currentPipeline = pipeline;

    /// <summary>Binds a vertex buffer (or <see cref="GpuBufferHandle.None"/> for vertex-less procedural draws).</summary>
    public void SetVertexBuffer(GpuBufferHandle buffer) => _currentVertexBuffer = buffer;

    /// <summary>Binds an index buffer and index width for subsequent <see cref="DrawIndexed"/> commands.</summary>
    public void SetIndexBuffer(GpuBufferHandle buffer, GpuIndexFormat format = GpuIndexFormat.Uint16)
    {
        _currentIndexBuffer = buffer;
        _currentIndexFormat = format;
    }

    /// <summary>Restricts subsequent draw commands to a physical pixel scissor rectangle.</summary>
    public void SetScissor(uint x, uint y, uint width, uint height)
    {
        _scissorX = x;
        _scissorY = y;
        _scissorWidth = width;
        _scissorHeight = height;
    }

    /// <summary>Resets the scissor rectangle back to the full offscreen viewport bounds.</summary>
    public void ResetScissor()
    {
        _scissorX = 0;
        _scissorY = 0;
        _scissorWidth = 0;
        _scissorHeight = 0;
    }

    /// <summary>
    /// Copies <paramref name="uniform"/> into the unmanaged inline uniform staging slab (0 B GC)
    /// for subsequent draw commands bound to <c>@group(0) @binding(0)</c>.
    /// </summary>
    public void SetUniform<T>(in T uniform)
        where T : unmanaged
    {
        ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in uniform), 1));
        _currentUniformOffset = _manager.AppendInlineUniformBytes(bytes);
        _currentUniformLength = (uint)bytes.Length;
    }

    /// <summary>Copies raw uniform bytes into the unmanaged inline uniform staging slab (0 B GC).</summary>
    public void SetUniformBytes(scoped ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            _currentUniformOffset = 0;
            _currentUniformLength = 0;
            return;
        }

        _currentUniformOffset = _manager.AppendInlineUniformBytes(bytes);
        _currentUniformLength = (uint)bytes.Length;
    }

    /// <summary>Clears any active inline uniform binding (for pipelines with <c>UniformSizeBytes == 0</c>).</summary>
    public void ClearUniform()
    {
        _currentUniformOffset = 0;
        _currentUniformLength = 0;
    }

    /// <summary>Records a non-indexed draw command using the currently bound pipeline, vertex buffer, and uniform slice.</summary>
    public void Draw(uint vertexCount, uint instanceCount = 1, uint firstVertex = 0, uint firstInstance = 0)
    {
        var cmd = new GpuDrawCommand
        {
            Pipeline = _currentPipeline,
            VertexBuffer = _currentVertexBuffer,
            IndexBuffer = GpuBufferHandle.None,
            UniformOffset = _currentUniformOffset,
            UniformLength = _currentUniformLength,
            VertexOrIndexCount = vertexCount,
            InstanceCount = instanceCount,
            FirstVertexOrIndex = firstVertex,
            FirstInstance = firstInstance,
            BaseVertex = 0,
            IndexFormat = GpuIndexFormat.Uint16,
            ScissorX = _scissorX,
            ScissorY = _scissorY,
            ScissorWidth = _scissorWidth,
            ScissorHeight = _scissorHeight,
        };
        _manager.AppendDrawCommand(in cmd);
    }

    /// <summary>Records an indexed draw command using the currently bound pipeline, vertex/index buffers, and uniform slice.</summary>
    public void DrawIndexed(
        uint indexCount,
        uint instanceCount = 1,
        uint firstIndex = 0,
        int baseVertex = 0,
        uint firstInstance = 0)
    {
        var cmd = new GpuDrawCommand
        {
            Pipeline = _currentPipeline,
            VertexBuffer = _currentVertexBuffer,
            IndexBuffer = _currentIndexBuffer,
            UniformOffset = _currentUniformOffset,
            UniformLength = _currentUniformLength,
            VertexOrIndexCount = indexCount,
            InstanceCount = instanceCount,
            FirstVertexOrIndex = firstIndex,
            FirstInstance = firstInstance,
            BaseVertex = baseVertex,
            IndexFormat = _currentIndexFormat,
            ScissorX = _scissorX,
            ScissorY = _scissorY,
            ScissorWidth = _scissorWidth,
            ScissorHeight = _scissorHeight,
        };
        _manager.AppendDrawCommand(in cmd);
    }

    /// <summary>
    /// Imports an Apple <c>IOSurfaceRef</c> zero-copy into this viewport handle (0 B GC).
    /// Returns <c>false</c> when unsupported on the host platform or when <c>MaxViewportBytes</c>
    /// would be exceeded (leaving any existing backing intact and never invoking <paramref name="releaseCallback"/>).
    /// </summary>
    public bool TryImportAppleIoSurface(
        nint ioSurfaceRef,
        uint expectedWidth,
        uint expectedHeight,
        GpuViewportFlags flags = GpuViewportFlags.PremultipliedAlpha,
        nint releaseCallback = 0,
        nint releaseContext = 0) =>
        _manager.TryImportAppleIoSurfaceLocked(
            _backend,
            ViewportHandle,
            ioSurfaceRef,
            expectedWidth,
            expectedHeight,
            flags,
            releaseCallback,
            releaseContext);

    /// <summary>
    /// Imports an Android <c>AHardwareBuffer*</c> into this viewport handle via GPU-only Vulkan copy (0 B GC).
    /// Returns <c>false</c> when unsupported on the host platform or when <c>MaxViewportBytes</c>
    /// would be exceeded (setting <paramref name="budgetExceeded"/> and never closing <paramref name="fenceFd"/>
    /// or invoking <paramref name="releaseCallback"/>).
    /// </summary>
    public bool TryImportAndroidHardwareBuffer(
        nint hardwareBufferPtr,
        int fenceFd,
        uint expectedWidth,
        uint expectedHeight,
        GpuViewportFlags flags,
        nint releaseCallback,
        nint releaseContext,
        out bool budgetExceeded) =>
        _manager.TryImportAndroidHardwareBufferLocked(
            _backend,
            ViewportHandle,
            hardwareBufferPtr,
            fenceFd,
            expectedWidth,
            expectedHeight,
            flags,
            releaseCallback,
            releaseContext,
            out budgetExceeded);

    /// <summary>
    /// Uploads RGBA8 pixels into this viewport's external texture with 0 B managed allocations.
    /// Returns <c>false</c> when <c>MaxViewportBytes</c> would be exceeded.
    /// </summary>
    public bool TryUploadRgba8(
        scoped ReadOnlySpan<byte> rgba8,
        uint width,
        uint height,
        uint strideBytes = 0,
        GpuViewportFlags flags = GpuViewportFlags.PremultipliedAlpha) =>
        _manager.TryUploadViewportRgba8Locked(
            _backend,
            ViewportHandle,
            rgba8,
            width,
            height,
            strideBytes,
            flags);

    /// <summary>
    /// Drops any active external backing texture on this viewport and synchronously flushes
    /// pending GPU retirements.
    /// </summary>
    public void ClearExternalBacking() =>
        _manager.ClearExternalViewportBackingLocked(_backend, ViewportHandle);

    /// <summary>Polls completed GPU work on the active backend to retire external frames promptly.</summary>
    public void PollExternalRetirements() =>
        _manager.PollExternalViewportRetirementsLocked(_backend);

    /// <summary>
    /// True when both the active GPU viewport backend and <see cref="RenderCapabilities.ComputeShaders"/>
    /// support WGSL compute pipelines and dispatches.
    /// </summary>
    public readonly bool SupportsCompute => _supportsCompute;

    /// <summary>Compiles and registers a custom WGSL compute pipeline on the shared GPU device (cold path).</summary>
    public GpuComputePipelineHandle CreateComputePipeline(in GpuComputePipelineDescriptor descriptor) =>
        _manager.CreateComputePipelineLocked(_backend, in descriptor);

    /// <summary>Destroys a previously compiled custom WGSL compute pipeline.</summary>
    public void DestroyComputePipeline(GpuComputePipelineHandle handle) =>
        _manager.DestroyComputePipelineLocked(_backend, handle);

    /// <summary>
    /// Immediately forwards a WGSL compute dispatch command to the active backend using the command's
    /// staged inline uniform slice (0 B GC). Must be called before any <see cref="Draw"/> /
    /// <see cref="DrawIndexed"/> or <see cref="RenderNativeProducer"/> calls within the same pass so
    /// compute writes precede batched draws in deterministic order.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when called after draws or a native producer render in the same pass.</exception>
    public void DispatchCompute(in GpuComputeDispatchCommand command)
    {
        ThrowIfComputeAfterProducer();
        _manager.DispatchComputeLocked(_backend, in command);
    }

    private readonly void ThrowIfComputeAfterProducer()
    {
        if (_nativeProducerRenderRequested)
        {
            throw new InvalidOperationException(
                "DispatchCompute cannot be called after RenderNativeProducer in the same viewport pass.");
        }
    }

    /// <summary>Dispatches a WGSL compute shader with <c>0</c> storage buffers and the currently staged inline uniform slice (must precede draw commands).</summary>
    public void DispatchCompute(
        GpuComputePipelineHandle pipeline,
        uint workgroupsX,
        uint workgroupsY = 1u,
        uint workgroupsZ = 1u)
    {
        ThrowIfComputeAfterProducer();
        var cmd = new GpuComputeDispatchCommand
        {
            Pipeline = pipeline,
            StorageBufferCount = 0u,
            UniformOffset = _currentUniformOffset,
            UniformLength = _currentUniformLength,
            WorkgroupsX = workgroupsX,
            WorkgroupsY = workgroupsY,
            WorkgroupsZ = workgroupsZ,
        };
        _manager.DispatchComputeLocked(_backend, in cmd);
    }

    /// <summary>Dispatches a WGSL compute shader with <c>1</c> storage buffer (<c>@binding(1)</c>) and the currently staged inline uniform slice.</summary>
    public void DispatchCompute(
        GpuComputePipelineHandle pipeline,
        GpuBufferHandle storageBuffer0,
        uint workgroupsX,
        uint workgroupsY = 1u,
        uint workgroupsZ = 1u)
    {
        ThrowIfComputeAfterProducer();
        var cmd = new GpuComputeDispatchCommand
        {
            Pipeline = pipeline,
            StorageBuffer0 = storageBuffer0,
            StorageBufferCount = 1u,
            UniformOffset = _currentUniformOffset,
            UniformLength = _currentUniformLength,
            WorkgroupsX = workgroupsX,
            WorkgroupsY = workgroupsY,
            WorkgroupsZ = workgroupsZ,
        };
        _manager.DispatchComputeLocked(_backend, in cmd);
    }

    /// <summary>Dispatches a WGSL compute shader with <c>2</c> storage buffers (<c>@binding(1..=2)</c>) and the currently staged inline uniform slice.</summary>
    public void DispatchCompute(
        GpuComputePipelineHandle pipeline,
        GpuBufferHandle storageBuffer0,
        GpuBufferHandle storageBuffer1,
        uint workgroupsX,
        uint workgroupsY = 1u,
        uint workgroupsZ = 1u)
    {
        ThrowIfComputeAfterProducer();
        var cmd = new GpuComputeDispatchCommand
        {
            Pipeline = pipeline,
            StorageBuffer0 = storageBuffer0,
            StorageBuffer1 = storageBuffer1,
            StorageBufferCount = 2u,
            UniformOffset = _currentUniformOffset,
            UniformLength = _currentUniformLength,
            WorkgroupsX = workgroupsX,
            WorkgroupsY = workgroupsY,
            WorkgroupsZ = workgroupsZ,
        };
        _manager.DispatchComputeLocked(_backend, in cmd);
    }

    /// <summary>Dispatches a WGSL compute shader with <c>3</c> storage buffers (<c>@binding(1..=3)</c>) and the currently staged inline uniform slice.</summary>
    public void DispatchCompute(
        GpuComputePipelineHandle pipeline,
        GpuBufferHandle storageBuffer0,
        GpuBufferHandle storageBuffer1,
        GpuBufferHandle storageBuffer2,
        uint workgroupsX,
        uint workgroupsY = 1u,
        uint workgroupsZ = 1u)
    {
        ThrowIfComputeAfterProducer();
        var cmd = new GpuComputeDispatchCommand
        {
            Pipeline = pipeline,
            StorageBuffer0 = storageBuffer0,
            StorageBuffer1 = storageBuffer1,
            StorageBuffer2 = storageBuffer2,
            StorageBufferCount = 3u,
            UniformOffset = _currentUniformOffset,
            UniformLength = _currentUniformLength,
            WorkgroupsX = workgroupsX,
            WorkgroupsY = workgroupsY,
            WorkgroupsZ = workgroupsZ,
        };
        _manager.DispatchComputeLocked(_backend, in cmd);
    }

    /// <summary>Dispatches a WGSL compute shader with <c>4</c> storage buffers (<c>@binding(1..=4)</c>) and the currently staged inline uniform slice.</summary>
    public void DispatchCompute(
        GpuComputePipelineHandle pipeline,
        GpuBufferHandle storageBuffer0,
        GpuBufferHandle storageBuffer1,
        GpuBufferHandle storageBuffer2,
        GpuBufferHandle storageBuffer3,
        uint workgroupsX,
        uint workgroupsY = 1u,
        uint workgroupsZ = 1u)
    {
        ThrowIfComputeAfterProducer();
        var cmd = new GpuComputeDispatchCommand
        {
            Pipeline = pipeline,
            StorageBuffer0 = storageBuffer0,
            StorageBuffer1 = storageBuffer1,
            StorageBuffer2 = storageBuffer2,
            StorageBuffer3 = storageBuffer3,
            StorageBufferCount = 4u,
            UniformOffset = _currentUniformOffset,
            UniformLength = _currentUniformLength,
            WorkgroupsX = workgroupsX,
            WorkgroupsY = workgroupsY,
            WorkgroupsZ = workgroupsZ,
        };
        _manager.DispatchComputeLocked(_backend, in cmd);
    }
}
