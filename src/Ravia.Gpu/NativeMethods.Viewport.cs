using System.Runtime.InteropServices;

namespace Ravia.Gpu;

/// <summary>
/// Blittable native WGSL render-pipeline descriptor (<c>80</c> bytes, align <c>8</c>) matching
/// <c>ravia_native::abi_viewport::RaviaGpuPipelineDesc</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RaviaGpuPipelineDescNative
{
    public byte* WgslUtf8;
    public byte* VertexEntryUtf8;
    public byte* FragmentEntryUtf8;
    public GpuVertexAttribute* VertexAttrs;
    public uint WgslLen;
    public uint VertexEntryLen;
    public uint FragmentEntryLen;
    public uint VertexAttrCount;
    public uint VertexStride;
    public GpuPrimitiveTopology Topology;
    public GpuCullMode CullMode;
    public GpuBlendMode BlendMode;
    public GpuDepthMode DepthMode;
    public uint UniformBindingSize;
    public uint SampleCount;
    public uint Reserved;
}

/// <summary>
/// Blittable native WGSL compute-pipeline descriptor (<c>40</c> bytes, align <c>8</c>) matching
/// <c>ravia_native::abi_viewport::RaviaGpuComputePipelineDesc</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RaviaGpuComputePipelineDescNative
{
    public byte* WgslUtf8;
    public byte* EntryUtf8;
    public uint WgslLen;
    public uint EntryLen;
    public uint StorageBufferCount;
    public uint StorageBufferReadOnlyMask;
    public uint UniformBindingSize;
    public uint Reserved;
}

/// <summary>
/// Blittable native offscreen render-pass submission descriptor (<c>56</c> bytes, align <c>8</c>) matching
/// <c>ravia_native::abi_viewport::RaviaViewportPassDesc</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RaviaViewportPassDescNative
{
    public GpuDrawCommand* Commands;
    public byte* InlineUniformBytes;
    public uint CommandCount;
    public uint InlineUniformLen;
    public float ClearR;
    public float ClearG;
    public float ClearB;
    public float ClearA;
    public float ClearDepth;
    public GpuLoadOp LoadOp;
    public GpuDepthLoadOp DepthLoadOp;
    public uint Reserved;
}

internal static unsafe partial class NativeMethods
{
    // Live swapchain (`RaviaSurface`) offscreen viewport entrypoints.
    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_create")]
    internal static partial RaviaStatus SurfaceViewportCreate(
        nint surface,
        GpuViewportOptions* options,
        GpuViewportHandle* outHandle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_resize")]
    internal static partial RaviaStatus SurfaceViewportResize(
        nint surface,
        GpuViewportHandle handle,
        uint physicalWidth,
        uint physicalHeight);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_destroy")]
    internal static partial RaviaStatus SurfaceViewportDestroy(
        nint surface,
        GpuViewportHandle handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_create_pipeline")]
    internal static partial RaviaStatus SurfaceViewportCreatePipeline(
        nint surface,
        RaviaGpuPipelineDescNative* desc,
        GpuPipelineHandle* outHandle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_destroy_pipeline")]
    internal static partial RaviaStatus SurfaceViewportDestroyPipeline(
        nint surface,
        GpuPipelineHandle handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_create_buffer")]
    internal static partial RaviaStatus SurfaceViewportCreateBuffer(
        nint surface,
        GpuBufferUsage usage,
        uint sizeBytes,
        byte* initialData,
        uint initialLen,
        GpuBufferHandle* outHandle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_update_buffer")]
    internal static partial RaviaStatus SurfaceViewportUpdateBuffer(
        nint surface,
        GpuBufferHandle handle,
        uint offsetBytes,
        byte* data,
        uint dataLen);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_destroy_buffer")]
    internal static partial RaviaStatus SurfaceViewportDestroyBuffer(
        nint surface,
        GpuBufferHandle handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_execute_pass")]
    internal static partial RaviaStatus SurfaceViewportExecutePass(
        nint surface,
        GpuViewportHandle handle,
        RaviaViewportPassDescNative* passDesc);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_set_budget")]
    internal static partial RaviaStatus SurfaceViewportSetBudget(
        nint surface,
        ulong maxBytes);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_purge")]
    internal static partial RaviaStatus SurfaceViewportPurge(
        nint surface,
        byte aggressive);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_attach_producer")]
    internal static partial RaviaStatus SurfaceViewportAttachProducer(
        nint surface,
        GpuViewportHandle handle,
        GpuNativeProducerKind kind,
        GpuNativeProducerArgs* args);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_render_producer")]
    internal static partial RaviaStatus SurfaceViewportRenderProducer(
        nint surface,
        GpuViewportHandle handle,
        float dpiScale);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_get_stats")]
    internal static partial RaviaStatus SurfaceViewportGetStats(
        nint surface,
        GpuViewportStats* outStats);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_supports_compute")]
    internal static partial RaviaStatus SurfaceViewportSupportsCompute(
        nint surface,
        byte* outSupported);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_create_compute_pipeline")]
    internal static partial RaviaStatus SurfaceViewportCreateComputePipeline(
        nint surface,
        RaviaGpuComputePipelineDescNative* desc,
        GpuComputePipelineHandle* outHandle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_destroy_compute_pipeline")]
    internal static partial RaviaStatus SurfaceViewportDestroyComputePipeline(
        nint surface,
        GpuComputePipelineHandle handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_surface_viewport_dispatch_compute")]
    internal static partial RaviaStatus SurfaceViewportDispatchCompute(
        nint surface,
        GpuComputeDispatchCommand* command,
        byte* inlineUniforms,
        uint inlineUniformLen);

    // Headless (`RaviaHeadless`) offscreen viewport entrypoints.
    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_create")]
    internal static partial RaviaStatus HeadlessViewportCreate(
        nint headless,
        GpuViewportOptions* options,
        GpuViewportHandle* outHandle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_resize")]
    internal static partial RaviaStatus HeadlessViewportResize(
        nint headless,
        GpuViewportHandle handle,
        uint physicalWidth,
        uint physicalHeight);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_destroy")]
    internal static partial RaviaStatus HeadlessViewportDestroy(
        nint headless,
        GpuViewportHandle handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_create_pipeline")]
    internal static partial RaviaStatus HeadlessViewportCreatePipeline(
        nint headless,
        RaviaGpuPipelineDescNative* desc,
        GpuPipelineHandle* outHandle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_destroy_pipeline")]
    internal static partial RaviaStatus HeadlessViewportDestroyPipeline(
        nint headless,
        GpuPipelineHandle handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_create_buffer")]
    internal static partial RaviaStatus HeadlessViewportCreateBuffer(
        nint headless,
        GpuBufferUsage usage,
        uint sizeBytes,
        byte* initialData,
        uint initialLen,
        GpuBufferHandle* outHandle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_update_buffer")]
    internal static partial RaviaStatus HeadlessViewportUpdateBuffer(
        nint headless,
        GpuBufferHandle handle,
        uint offsetBytes,
        byte* data,
        uint dataLen);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_destroy_buffer")]
    internal static partial RaviaStatus HeadlessViewportDestroyBuffer(
        nint headless,
        GpuBufferHandle handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_execute_pass")]
    internal static partial RaviaStatus HeadlessViewportExecutePass(
        nint headless,
        GpuViewportHandle handle,
        RaviaViewportPassDescNative* passDesc);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_set_budget")]
    internal static partial RaviaStatus HeadlessViewportSetBudget(
        nint headless,
        ulong maxBytes);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_purge")]
    internal static partial RaviaStatus HeadlessViewportPurge(
        nint headless,
        byte aggressive);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_attach_producer")]
    internal static partial RaviaStatus HeadlessViewportAttachProducer(
        nint headless,
        GpuViewportHandle handle,
        GpuNativeProducerKind kind,
        GpuNativeProducerArgs* args);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_render_producer")]
    internal static partial RaviaStatus HeadlessViewportRenderProducer(
        nint headless,
        GpuViewportHandle handle,
        float dpiScale);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_get_stats")]
    internal static partial RaviaStatus HeadlessViewportGetStats(
        nint headless,
        GpuViewportStats* outStats);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_supports_compute")]
    internal static partial RaviaStatus HeadlessViewportSupportsCompute(
        nint headless,
        byte* outSupported);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_create_compute_pipeline")]
    internal static partial RaviaStatus HeadlessViewportCreateComputePipeline(
        nint headless,
        RaviaGpuComputePipelineDescNative* desc,
        GpuComputePipelineHandle* outHandle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_destroy_compute_pipeline")]
    internal static partial RaviaStatus HeadlessViewportDestroyComputePipeline(
        nint headless,
        GpuComputePipelineHandle handle);

    [LibraryImport(LibraryName, EntryPoint = "ravia_headless_viewport_dispatch_compute")]
    internal static partial RaviaStatus HeadlessViewportDispatchCompute(
        nint headless,
        GpuComputeDispatchCommand* command,
        byte* inlineUniforms,
        uint inlineUniformLen);
}
