using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;

namespace Ravia.WebGpu;

public sealed partial class BrowserWebGpuBackend
{
    // Lazy staging buffers (0 B until first M13 FX / Light / Blur / Viewport use; every cap < 85 KB LOH).
    private byte[]? _fxStaging;
    private byte[]? _lightSceneStaging;
    private byte[]? _blurStaging;
    private byte[]? _cmdStaging;
    private byte[]? _vpAttrStaging;
    private byte[]? _vpDrawCmdStaging;
    private byte[]? _vpUniformStaging;

    /// <inheritdoc />
    public void SubmitExtendedFrame(
        in ViewportUniform viewport,
        in ThemePaletteUniform themePalette,
        in FrameExtrasUniform frameExtras,
        in CanvasClipUniform canvasClips,
        ReadOnlySpan<WebGpuPrimitiveInstance> instances,
        ReadOnlySpan<WebGpuFxInstance> fxInstances,
        ReadOnlySpan<WebGpuLightSceneUniform> lightScenes,
        ReadOnlySpan<WebGpuBackdropBlurUpload> backdropBlurs,
        ReadOnlySpan<WebGpuRenderCommand> commands)
    {
        if (_disposed)
        {
            return;
        }

        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in viewport, 1)).CopyTo(_viewportStaging);
        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in themePalette, 1)).CopyTo(_themeStaging);
        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in frameExtras, 1)).CopyTo(_extrasStaging);
        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in canvasClips, 1)).CopyTo(_clipsStaging);

        ReadOnlySpan<byte> instBytes = MemoryMarshal.AsBytes(instances);
        if (_instanceStaging.Length < instBytes.Length)
        {
            _instanceStaging = new byte[Math.Max(instBytes.Length, _instanceStaging.Length * 2)];
        }

        Span<byte> instSlice = instBytes.Length > 0 ? _instanceStaging.AsSpan(0, instBytes.Length) : Span<byte>.Empty;
        if (instBytes.Length > 0)
        {
            instBytes.CopyTo(instSlice);
        }

        Span<byte> fxSlice = CopyToLazyStaging(ref _fxStaging, MemoryMarshal.AsBytes(fxInstances), 64 * WebGpuFxInstance.SizeBytes);
        Span<byte> lightSlice = CopyToLazyStaging(
            ref _lightSceneStaging,
            MemoryMarshal.AsBytes(lightScenes),
            2 * WebGpuLightSceneUniform.SizeBytes,
            WebGpuLightSceneUniform.MaxScenesPerFrame * WebGpuLightSceneUniform.SizeBytes);
        Span<byte> blurSlice = CopyToLazyStaging(
            ref _blurStaging,
            MemoryMarshal.AsBytes(backdropBlurs),
            4 * WebGpuBackdropBlurUpload.SizeBytes,
            WebGpuBackdropBlurUpload.MaxBlurPassesPerFrame * WebGpuBackdropBlurUpload.SizeBytes);
        Span<byte> cmdSlice = CopyToLazyStaging(ref _cmdStaging, MemoryMarshal.AsBytes(commands), 64 * WebGpuRenderCommand.SizeBytes);

        SubmitFrameExtendedJs(
            _viewportStaging,
            _themeStaging,
            _extrasStaging,
            _clipsStaging,
            instSlice,
            instances.Length,
            fxSlice,
            fxInstances.Length,
            lightSlice,
            lightScenes.Length,
            blurSlice,
            backdropBlurs.Length,
            cmdSlice,
            commands.Length);
    }

    /// <inheritdoc />
    public void UploadThemePaletteAndReplay(
        in ThemePaletteUniform palette,
        ReadOnlySpan<WebGpuBackdropBlurUpload> updatedBackdropBlurs)
    {
        if (_disposed)
        {
            return;
        }

        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in palette, 1)).CopyTo(_themeStaging);
        Span<byte> blurSlice = CopyToLazyStaging(
            ref _blurStaging,
            MemoryMarshal.AsBytes(updatedBackdropBlurs),
            4 * WebGpuBackdropBlurUpload.SizeBytes,
            WebGpuBackdropBlurUpload.MaxBlurPassesPerFrame * WebGpuBackdropBlurUpload.SizeBytes);
        UploadThemePaletteAndReplayJs(_themeStaging, blurSlice, updatedBackdropBlurs.Length);
    }

    /// <inheritdoc />
    public void ReplayLastFrame()
    {
        if (!_disposed)
        {
            ReplayLastFrameJs();
        }
    }

    /// <inheritdoc />
    public void PurgeFxResources(bool aggressive)
    {
        if (!_disposed)
        {
            PurgeFxResourcesJs(aggressive);
        }
    }

    /// <inheritdoc />
    public bool TryResizeViewportTexture(
        uint viewportId,
        uint widthPx,
        uint heightPx,
        GpuViewportDepthFormat depthFormat,
        uint sampleCount,
        GpuViewportFlags flags)
    {
        _ = flags;
        return !_disposed && ResizeViewportTextureJs(
            unchecked((int)viewportId),
            unchecked((int)widthPx),
            unchecked((int)heightPx),
            (int)depthFormat,
            unchecked((int)sampleCount));
    }

    /// <inheritdoc />
    public void DestroyViewportTexture(uint viewportId)
    {
        if (!_disposed && viewportId != 0u)
        {
            DestroyViewportTextureJs(unchecked((int)viewportId));
        }
    }

    /// <inheritdoc />
    public void PurgeViewportTextures(bool aggressive)
    {
        if (!_disposed)
        {
            PurgeViewportTexturesJs(aggressive);
        }
    }

    /// <inheritdoc />
    public bool TryCreateViewportPipeline(uint pipelineId, in GpuPipelineDescriptor descriptor)
    {
        if (_disposed || pipelineId == 0u)
        {
            return false;
        }

        ReadOnlySpan<GpuVertexAttribute> attrs = descriptor.VertexAttributes.Span;
        Span<byte> attrSlice = CopyToLazyStaging(ref _vpAttrStaging, MemoryMarshal.AsBytes(attrs), 16 * 16);
        return CreateViewportPipelineJs(
            unchecked((int)pipelineId),
            descriptor.WgslSource,
            descriptor.VertexEntry,
            descriptor.FragmentEntry,
            attrSlice,
            attrs.Length,
            unchecked((int)descriptor.VertexStride),
            (int)descriptor.Topology,
            (int)descriptor.CullMode,
            (int)descriptor.BlendMode,
            (int)descriptor.DepthMode,
            unchecked((int)descriptor.UniformSizeBytes),
            unchecked((int)(descriptor.SampleCount == 4u ? 4u : 1u)));
    }

    /// <inheritdoc />
    public void DestroyViewportPipeline(uint pipelineId)
    {
        if (!_disposed && pipelineId != 0u)
        {
            DestroyViewportPipelineJs(unchecked((int)pipelineId));
        }
    }

    /// <inheritdoc />
    public bool TryCreateGpuBuffer(uint bufferId, GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData)
    {
        if (_disposed || bufferId == 0u || sizeBytes == 0u)
        {
            return false;
        }

        if (initialData.IsEmpty)
        {
            return CreateGpuBufferJs(unchecked((int)bufferId), (int)usage, unchecked((int)sizeBytes), Span<byte>.Empty, 0);
        }

        EnsureUploadCapacity(initialData.Length);
        Span<byte> slice = _uploadStaging.AsSpan(0, initialData.Length);
        initialData.CopyTo(slice);
        return CreateGpuBufferJs(unchecked((int)bufferId), (int)usage, unchecked((int)sizeBytes), slice, initialData.Length);
    }

    /// <inheritdoc />
    public bool TryUpdateGpuBuffer(uint bufferId, uint offsetBytes, ReadOnlySpan<byte> data)
    {
        if (_disposed || bufferId == 0u || data.IsEmpty)
        {
            return false;
        }

        EnsureUploadCapacity(data.Length);
        Span<byte> slice = _uploadStaging.AsSpan(0, data.Length);
        data.CopyTo(slice);
        return UpdateGpuBufferJs(unchecked((int)bufferId), unchecked((int)offsetBytes), slice, data.Length);
    }

    /// <inheritdoc />
    public void DestroyGpuBuffer(uint bufferId)
    {
        if (!_disposed && bufferId != 0u)
        {
            DestroyGpuBufferJs(unchecked((int)bufferId));
        }
    }

    /// <inheritdoc />
    public void ExecuteViewportRenderPass(
        uint viewportId,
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
        if (_disposed || viewportId == 0u)
        {
            return;
        }

        Span<byte> cmdSlice = CopyToLazyStaging(ref _vpDrawCmdStaging, MemoryMarshal.AsBytes(commands), 32 * 72);
        Span<byte> uniformSlice = CopyToLazyStaging(ref _vpUniformStaging, inlineUniformBytes, 4096);
        ExecuteViewportRenderPassJs(
            unchecked((int)viewportId),
            cmdSlice,
            commands.Length,
            uniformSlice,
            inlineUniformBytes.Length,
            clearR,
            clearG,
            clearB,
            clearA,
            clearDepth,
            (int)loadOp,
            (int)depthLoadOp);
    }

    /// <inheritdoc />
    public bool TryCreateComputePipeline(uint pipelineId, in GpuComputePipelineDescriptor descriptor)
    {
        if (_disposed || !_supportsCompute || pipelineId == 0u)
        {
            return false;
        }

        return CreateComputePipelineJs(
            unchecked((int)pipelineId),
            descriptor.WgslSource,
            descriptor.EntryPoint,
            unchecked((int)descriptor.StorageBufferCount),
            unchecked((int)descriptor.StorageBufferReadOnlyMask),
            unchecked((int)descriptor.UniformSizeBytes));
    }

    /// <inheritdoc />
    public void DestroyComputePipeline(uint pipelineId)
    {
        if (!_disposed && pipelineId != 0u)
        {
            DestroyComputePipelineJs(unchecked((int)pipelineId));
        }
    }

    /// <inheritdoc />
    public void DispatchComputePass(in GpuComputeDispatchCommand command, ReadOnlySpan<byte> inlineUniformBytes)
    {
        if (_disposed || !_supportsCompute || !command.Pipeline.IsValid)
        {
            return;
        }

        Span<byte> uniformSlice = CopyToLazyStaging(ref _vpUniformStaging, inlineUniformBytes, 4096);
        DispatchComputePassJs(
            unchecked((int)command.Pipeline.Id),
            unchecked((int)command.StorageBuffer0.Id),
            unchecked((int)command.StorageBuffer1.Id),
            unchecked((int)command.StorageBuffer2.Id),
            unchecked((int)command.StorageBuffer3.Id),
            unchecked((int)command.StorageBufferCount),
            uniformSlice,
            inlineUniformBytes.Length,
            unchecked((int)command.WorkgroupsX),
            unchecked((int)command.WorkgroupsY),
            unchecked((int)command.WorkgroupsZ));
    }

    private void DisposeM13State()
    {
        _fxStaging = null;
        _lightSceneStaging = null;
        _blurStaging = null;
        _cmdStaging = null;
        _vpAttrStaging = null;
        _vpDrawCmdStaging = null;
        _vpUniformStaging = null;
    }

    private static Span<byte> CopyToLazyStaging(ref byte[]? buffer, ReadOnlySpan<byte> source, int initialBytes, int maxBytes = 0)
    {
        if (source.IsEmpty)
        {
            return Span<byte>.Empty;
        }

        if (buffer is null)
        {
            int cap = Math.Max(initialBytes, source.Length);
            if (maxBytes > 0 && source.Length <= maxBytes && cap > maxBytes)
            {
                cap = maxBytes;
            }

            buffer = new byte[cap];
        }
        else if (buffer.Length < source.Length)
        {
            int nextLen = Math.Max(source.Length, buffer.Length * 2);
            if (maxBytes > 0 && source.Length <= maxBytes && nextLen > maxBytes)
            {
                nextLen = maxBytes;
            }

            buffer = new byte[nextLen];
        }

        Span<byte> dst = buffer.AsSpan(0, source.Length);
        source.CopyTo(dst);
        return dst;
    }

    [JSImport("getSupportsCompute", ModuleName)]
    private static partial bool GetSupportsComputeJs();

    [JSImport("submitFrameExtended", ModuleName)]
    private static partial void SubmitFrameExtendedJs(
        [JSMarshalAs<JSType.MemoryView>] Span<byte> viewportBytes,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> themeBytes,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> extrasBytes,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> clipsBytes,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> instanceBytes,
        int instanceCount,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> fxBytes,
        int fxCount,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> lightBytes,
        int lightCount,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> blurBytes,
        int blurCount,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> cmdBytes,
        int cmdCount);

    [JSImport("uploadThemePaletteAndReplay", ModuleName)]
    private static partial void UploadThemePaletteAndReplayJs(
        [JSMarshalAs<JSType.MemoryView>] Span<byte> themeBytes,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> blurBytes,
        int blurCount);

    [JSImport("replayLastFrame", ModuleName)]
    private static partial void ReplayLastFrameJs();

    [JSImport("purgeFxResources", ModuleName)]
    private static partial void PurgeFxResourcesJs(bool aggressive);

    [JSImport("resizeViewportTexture", ModuleName)]
    private static partial bool ResizeViewportTextureJs(
        int viewportId,
        int widthPx,
        int heightPx,
        int depthFormat,
        int sampleCount);

    [JSImport("destroyViewportTexture", ModuleName)]
    private static partial void DestroyViewportTextureJs(int viewportId);

    [JSImport("purgeViewportTextures", ModuleName)]
    private static partial void PurgeViewportTexturesJs(bool aggressive);

    [JSImport("createViewportPipeline", ModuleName)]
    private static partial bool CreateViewportPipelineJs(
        int pipelineId,
        string wgslCode,
        string vertexEntry,
        string fragmentEntry,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> attrBytes,
        int attrCount,
        int vertexStride,
        int topology,
        int cullMode,
        int blendMode,
        int depthMode,
        int uniformSize,
        int sampleCount);

    [JSImport("destroyViewportPipeline", ModuleName)]
    private static partial void DestroyViewportPipelineJs(int pipelineId);

    [JSImport("createGpuBuffer", ModuleName)]
    private static partial bool CreateGpuBufferJs(
        int bufferId,
        int usageMask,
        int sizeBytes,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> initBytes,
        int initLen);

    [JSImport("updateGpuBuffer", ModuleName)]
    private static partial bool UpdateGpuBufferJs(
        int bufferId,
        int offsetBytes,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> dataBytes,
        int dataLen);

    [JSImport("destroyGpuBuffer", ModuleName)]
    private static partial void DestroyGpuBufferJs(int bufferId);

    [JSImport("executeViewportRenderPass", ModuleName)]
    private static partial void ExecuteViewportRenderPassJs(
        int viewportId,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> cmdBytes,
        int cmdCount,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> uniformBytes,
        int uniformLen,
        double clearR,
        double clearG,
        double clearB,
        double clearA,
        double clearDepth,
        int loadOp,
        int depthLoadOp);

    [JSImport("createComputePipeline", ModuleName)]
    private static partial bool CreateComputePipelineJs(
        int pipelineId,
        string wgslCode,
        string entryPoint,
        int storageCount,
        int readOnlyMask,
        int uniformSize);

    [JSImport("destroyComputePipeline", ModuleName)]
    private static partial void DestroyComputePipelineJs(int pipelineId);

    [JSImport("dispatchComputePass", ModuleName)]
    private static partial void DispatchComputePassJs(
        int pipelineId,
        int storageBuf0,
        int storageBuf1,
        int storageBuf2,
        int storageBuf3,
        int storageCount,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> uniformBytes,
        int uniformLen,
        int workgroupsX,
        int workgroupsY,
        int workgroupsZ);
}
