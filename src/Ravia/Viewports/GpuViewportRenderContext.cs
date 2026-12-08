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
        bool hasDepthAttachment)
    {
        _manager = manager;
        _backend = backend;
        ViewportHandle = viewportHandle;
        PhysicalWidth = physicalWidth;
        PhysicalHeight = physicalHeight;
        LogicalWidth = logicalWidth;
        LogicalHeight = logicalHeight;
        DpiScale = dpiScale;
        DeviceEpoch = deviceEpoch;
        HasDepthAttachment = hasDepthAttachment;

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
    public void PreservePrevious(bool preserveDepth = true)
    {
        _loadOp = GpuLoadOp.Load;
        _depthLoadOp = HasDepthAttachment
            ? (preserveDepth ? GpuDepthLoadOp.Load : GpuDepthLoadOp.Clear)
            : GpuDepthLoadOp.None;
        _hasExplicitClear = true;
    }

    /// <summary>Compiles and registers a custom WGSL render pipeline on the shared GPU device (cold path).</summary>
    public GpuPipelineHandle CreatePipeline(in GpuPipelineDescriptor descriptor) =>
        _manager.CreatePipelineLocked(_backend, in descriptor);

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
}
