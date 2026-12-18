using System.Text;

namespace Ravia.Gpu;

/// <summary>
/// Shared zero-reflection unsafe marshaling helpers implementing <see cref="IGpuViewportBackend"/>
/// identically across <see cref="RaviaGpuSurface"/> and <see cref="RaviaHeadlessRenderer"/>.
/// </summary>
internal static unsafe class GpuViewportBackendHelpers
{
    public static GpuPipelineHandle CreatePipeline(
        nint targetHandle,
        bool isSurface,
        in GpuPipelineDescriptor descriptor)
    {
        if (string.IsNullOrEmpty(descriptor.WgslSource))
        {
            throw new ArgumentException("WGSL shader source cannot be null or empty.", nameof(descriptor));
        }

        if (string.IsNullOrEmpty(descriptor.VertexEntry))
        {
            throw new ArgumentException("Vertex shader entry point cannot be null or empty.", nameof(descriptor));
        }

        if (string.IsNullOrEmpty(descriptor.FragmentEntry))
        {
            throw new ArgumentException("Fragment shader entry point cannot be null or empty.", nameof(descriptor));
        }

        byte[] wgslBytes = Encoding.UTF8.GetBytes(descriptor.WgslSource);
        byte[] vsBytes = Encoding.UTF8.GetBytes(descriptor.VertexEntry);
        byte[] fsBytes = Encoding.UTF8.GetBytes(descriptor.FragmentEntry);
        ReadOnlySpan<GpuVertexAttribute> attrs = descriptor.VertexAttributes.Span;

        GpuPipelineHandle result = default;
        fixed (byte* wgslPtr = wgslBytes)
        fixed (byte* vsPtr = vsBytes)
        fixed (byte* fsPtr = fsBytes)
        fixed (GpuVertexAttribute* attrsPtr = attrs)
        {
            var nativeDesc = new RaviaGpuPipelineDescNative
            {
                WgslUtf8 = wgslPtr,
                VertexEntryUtf8 = vsPtr,
                FragmentEntryUtf8 = fsPtr,
                VertexAttrs = attrs.IsEmpty ? null : attrsPtr,
                WgslLen = (uint)wgslBytes.Length,
                VertexEntryLen = (uint)vsBytes.Length,
                FragmentEntryLen = (uint)fsBytes.Length,
                VertexAttrCount = (uint)attrs.Length,
                VertexStride = descriptor.VertexStride,
                Topology = descriptor.Topology,
                CullMode = descriptor.CullMode,
                BlendMode = descriptor.BlendMode,
                DepthMode = descriptor.DepthMode,
                UniformBindingSize = descriptor.UniformSizeBytes,
                SampleCount = descriptor.SampleCount == 0 ? 1u : descriptor.SampleCount,
                Reserved = 0,
            };

            RaviaStatus status = isSurface
                ? NativeMethods.SurfaceViewportCreatePipeline(targetHandle, &nativeDesc, &result)
                : NativeMethods.HeadlessViewportCreatePipeline(targetHandle, &nativeDesc, &result);
            RaviaNativeException.ThrowIfFailed(
                isSurface ? "ravia_surface_viewport_create_pipeline" : "ravia_headless_viewport_create_pipeline",
                status);
        }

        return result;
    }

    public static GpuBufferHandle CreateBuffer(
        nint targetHandle,
        bool isSurface,
        GpuBufferUsage usage,
        uint sizeBytes,
        ReadOnlySpan<byte> initialData)
    {
        GpuBufferHandle result = default;
        fixed (byte* ptr = initialData)
        {
            RaviaStatus status = isSurface
                ? NativeMethods.SurfaceViewportCreateBuffer(
                    targetHandle,
                    usage,
                    sizeBytes,
                    initialData.IsEmpty ? null : ptr,
                    (uint)initialData.Length,
                    &result)
                : NativeMethods.HeadlessViewportCreateBuffer(
                    targetHandle,
                    usage,
                    sizeBytes,
                    initialData.IsEmpty ? null : ptr,
                    (uint)initialData.Length,
                    &result);
            RaviaNativeException.ThrowIfFailed(
                isSurface ? "ravia_surface_viewport_create_buffer" : "ravia_headless_viewport_create_buffer",
                status);
        }

        return result;
    }

    public static void UpdateBuffer(
        nint targetHandle,
        bool isSurface,
        GpuBufferHandle handle,
        uint offsetBytes,
        ReadOnlySpan<byte> data)
    {
        fixed (byte* ptr = data)
        {
            RaviaStatus status = isSurface
                ? NativeMethods.SurfaceViewportUpdateBuffer(
                    targetHandle,
                    handle,
                    offsetBytes,
                    data.IsEmpty ? null : ptr,
                    (uint)data.Length)
                : NativeMethods.HeadlessViewportUpdateBuffer(
                    targetHandle,
                    handle,
                    offsetBytes,
                    data.IsEmpty ? null : ptr,
                    (uint)data.Length);
            RaviaNativeException.ThrowIfFailed(
                isSurface ? "ravia_surface_viewport_update_buffer" : "ravia_headless_viewport_update_buffer",
                status);
        }
    }

    public static void ExecutePass(
        nint targetHandle,
        bool isSurface,
        GpuViewportHandle handle,
        ReadOnlySpan<GpuDrawCommand> commands,
        ReadOnlySpan<byte> inlineUniformBytes,
        float clearR,
        float clearG,
        float clearB,
        float clearA,
        float clearDepth,
        GpuLoadOp loadOp,
        GpuDepthLoadOp depthLoadOp)
    {
        fixed (GpuDrawCommand* cmdPtr = commands)
        fixed (byte* uniformPtr = inlineUniformBytes)
        {
            var nativePass = new RaviaViewportPassDescNative
            {
                Commands = commands.IsEmpty ? null : cmdPtr,
                InlineUniformBytes = inlineUniformBytes.IsEmpty ? null : uniformPtr,
                CommandCount = (uint)commands.Length,
                InlineUniformLen = (uint)inlineUniformBytes.Length,
                ClearR = clearR,
                ClearG = clearG,
                ClearB = clearB,
                ClearA = clearA,
                ClearDepth = clearDepth,
                LoadOp = loadOp,
                DepthLoadOp = depthLoadOp,
                Reserved = 0,
            };

            RaviaStatus status = isSurface
                ? NativeMethods.SurfaceViewportExecutePass(targetHandle, handle, &nativePass)
                : NativeMethods.HeadlessViewportExecutePass(targetHandle, handle, &nativePass);
            RaviaNativeException.ThrowIfFailed(
                isSurface ? "ravia_surface_viewport_execute_pass" : "ravia_headless_viewport_execute_pass",
                status);
        }
    }

    public static bool TryAttachProducer(
        nint targetHandle,
        bool isSurface,
        GpuViewportHandle handle,
        GpuNativeProducerKind kind,
        in GpuNativeProducerArgs args)
    {
        GpuNativeProducerArgs local = args;
        RaviaStatus status = isSurface
            ? NativeMethods.SurfaceViewportAttachProducer(targetHandle, handle, kind, &local)
            : NativeMethods.HeadlessViewportAttachProducer(targetHandle, handle, kind, &local);
        switch (status)
        {
            case RaviaStatus.Ok:
                return true;
            case RaviaStatus.Unsupported:
            case RaviaStatus.InvalidArgument:
            case RaviaStatus.InvalidHandle:
                return false;
            default:
                throw new RaviaNativeException(
                    isSurface ? "ravia_surface_viewport_attach_producer" : "ravia_headless_viewport_attach_producer",
                    status);
        }
    }

    public static void RenderProducer(nint targetHandle, bool isSurface, GpuViewportHandle handle, float dpiScale)
    {
        RaviaStatus status = isSurface
            ? NativeMethods.SurfaceViewportRenderProducer(targetHandle, handle, dpiScale)
            : NativeMethods.HeadlessViewportRenderProducer(targetHandle, handle, dpiScale);
        RaviaNativeException.ThrowIfFailed(
            isSurface ? "ravia_surface_viewport_render_producer" : "ravia_headless_viewport_render_producer",
            status);
    }

    public static bool SupportsCompute(nint targetHandle, bool isSurface)
    {
        byte supported = 0;
        RaviaStatus status = isSurface
            ? NativeMethods.SurfaceViewportSupportsCompute(targetHandle, &supported)
            : NativeMethods.HeadlessViewportSupportsCompute(targetHandle, &supported);
        RaviaNativeException.ThrowIfFailed(
            isSurface ? "ravia_surface_viewport_supports_compute" : "ravia_headless_viewport_supports_compute",
            status);
        return supported != 0;
    }

    public static GpuComputePipelineHandle CreateComputePipeline(
        nint targetHandle,
        bool isSurface,
        in GpuComputePipelineDescriptor descriptor)
    {
        if (string.IsNullOrEmpty(descriptor.WgslSource))
        {
            throw new ArgumentException("WGSL compute shader source cannot be null or empty.", nameof(descriptor));
        }

        if (string.IsNullOrEmpty(descriptor.EntryPoint))
        {
            throw new ArgumentException("WGSL compute shader entry point cannot be null or empty.", nameof(descriptor));
        }

        byte[] wgslBytes = Encoding.UTF8.GetBytes(descriptor.WgslSource);
        byte[] entryBytes = Encoding.UTF8.GetBytes(descriptor.EntryPoint);
        GpuComputePipelineHandle result = default;
        fixed (byte* wgslPtr = wgslBytes)
        fixed (byte* entryPtr = entryBytes)
        {
            var nativeDesc = new RaviaGpuComputePipelineDescNative
            {
                WgslUtf8 = wgslPtr,
                EntryUtf8 = entryPtr,
                WgslLen = (uint)wgslBytes.Length,
                EntryLen = (uint)entryBytes.Length,
                StorageBufferCount = descriptor.StorageBufferCount,
                StorageBufferReadOnlyMask = descriptor.StorageBufferReadOnlyMask,
                UniformBindingSize = descriptor.UniformSizeBytes,
                Reserved = 0,
            };

            RaviaStatus status = isSurface
                ? NativeMethods.SurfaceViewportCreateComputePipeline(targetHandle, &nativeDesc, &result)
                : NativeMethods.HeadlessViewportCreateComputePipeline(targetHandle, &nativeDesc, &result);
            if (status == RaviaStatus.Unsupported)
            {
                throw new NotSupportedException("The active GPU backend does not support WGSL compute shaders.");
            }

            RaviaNativeException.ThrowIfFailed(
                isSurface
                    ? "ravia_surface_viewport_create_compute_pipeline"
                    : "ravia_headless_viewport_create_compute_pipeline",
                status);
        }

        return result;
    }

    public static void DestroyComputePipeline(
        nint targetHandle,
        bool isSurface,
        GpuComputePipelineHandle handle)
    {
        RaviaStatus status = isSurface
            ? NativeMethods.SurfaceViewportDestroyComputePipeline(targetHandle, handle)
            : NativeMethods.HeadlessViewportDestroyComputePipeline(targetHandle, handle);
        RaviaNativeException.ThrowIfFailed(
            isSurface
                ? "ravia_surface_viewport_destroy_compute_pipeline"
                : "ravia_headless_viewport_destroy_compute_pipeline",
            status);
    }

    public static void DispatchCompute(
        nint targetHandle,
        bool isSurface,
        in GpuComputeDispatchCommand command,
        ReadOnlySpan<byte> inlineUniformBytes)
    {
        GpuComputeDispatchCommand local = command;
        fixed (byte* uniformPtr = inlineUniformBytes)
        {
            RaviaStatus status = isSurface
                ? NativeMethods.SurfaceViewportDispatchCompute(
                    targetHandle,
                    &local,
                    inlineUniformBytes.IsEmpty ? null : uniformPtr,
                    (uint)inlineUniformBytes.Length)
                : NativeMethods.HeadlessViewportDispatchCompute(
                    targetHandle,
                    &local,
                    inlineUniformBytes.IsEmpty ? null : uniformPtr,
                    (uint)inlineUniformBytes.Length);
            if (status == RaviaStatus.Unsupported)
            {
                throw new NotSupportedException("The active GPU backend does not support WGSL compute shaders.");
            }

            RaviaNativeException.ThrowIfFailed(
                isSurface
                    ? "ravia_surface_viewport_dispatch_compute"
                    : "ravia_headless_viewport_dispatch_compute",
                status);
        }
    }
}
