namespace Ravia.WebGpu;

public sealed partial class MockWebGpuBackend
{
    /// <summary>Recorded metadata for an offscreen mock <c>&lt;GpuViewport&gt;</c> texture.</summary>
    public readonly record struct MockViewportTextureRecord(
        uint ViewportId,
        uint WidthPx,
        uint HeightPx,
        GpuViewportDepthFormat DepthFormat,
        uint SampleCount,
        GpuViewportFlags Flags);

    /// <summary>Recorded metadata for a persistent mock GPU buffer.</summary>
    public readonly record struct MockGpuBufferRecord(
        uint BufferId,
        GpuBufferUsage Usage,
        uint SizeBytes);

    /// <summary>Recorded metadata for a custom WGSL render pipeline.</summary>
    public readonly record struct MockViewportPipelineRecord(
        uint PipelineId,
        uint UniformSizeBytes,
        uint SampleCount,
        GpuDepthMode DepthMode,
        GpuBlendMode BlendMode);

    /// <summary>Recorded metadata for a custom WGSL compute pipeline.</summary>
    public readonly record struct MockComputePipelineRecord(
        uint PipelineId,
        uint StorageBufferCount,
        uint ReadOnlyMask,
        uint UniformSizeBytes);

    private WebGpuFxInstance[] _lastFxInstances = [];
    private int _lastFxInstanceCount;
    private WebGpuLightSceneUniform[] _lastLightScenes = [];
    private int _lastLightSceneCount;
    private WebGpuBackdropBlurUpload[] _lastBackdropBlurs = [];
    private int _lastBackdropBlurCount;
    private WebGpuRenderCommand[] _lastCommands = [];
    private int _lastCommandCount;
    private int _extendedSubmitCount;
    private int _themeReplayWithBlurCount;
    private int _replayLastFrameCount;
    private int _purgeFxCount;
    private bool _lastPurgeFxAggressive;
    private int _purgeViewportCount;
    private bool _lastPurgeViewportAggressive;
    private int _viewportRenderPassCount;
    private uint _lastViewportRenderPassId;
    private int _lastViewportDrawCount;
    private uint _lastViewportSampleCount;
    private int _computeDispatchCount;
    private GpuComputeDispatchCommand _lastComputeCommand;
    private byte[] _lastComputeUniformBytes = new byte[256];
    private int _lastComputeUniformLength;

    private readonly Dictionary<uint, MockViewportTextureRecord> _mockViewports = new();
    private readonly Dictionary<uint, MockGpuBufferRecord> _mockBuffers = new();
    private readonly Dictionary<uint, byte[]> _mockBufferContents = new();
    private readonly Dictionary<uint, MockViewportPipelineRecord> _mockViewportPipelines = new();
    private readonly Dictionary<uint, MockComputePipelineRecord> _mockComputePipelines = new();

    /// <summary>
    /// Configurable compute shader capability flag for deterministic testing (defaults to <c>true</c>;
    /// set to <c>false</c> to simulate adapters without WebGPU compute support).
    /// </summary>
    public bool SupportsCompute { get; set; } = true;

    /// <summary>Total number of extended frames submitted via <see cref="SubmitExtendedFrame"/>.</summary>
    public int ExtendedSubmitCount => _extendedSubmitCount;

    /// <summary>Total number of theme swaps replayed with updated backdrop glass blur payloads.</summary>
    public int ThemeReplayWithBlurCount => _themeReplayWithBlurCount;

    /// <summary>Total number of zero-relayout frame replays via <see cref="ReplayLastFrame"/>.</summary>
    public int ReplayLastFrameCount => _replayLastFrameCount;

    /// <summary>Total number of <see cref="PurgeFxResources"/> calls.</summary>
    public int PurgeFxCount => _purgeFxCount;

    /// <summary>Aggressive flag passed to the most recent <see cref="PurgeFxResources"/> call.</summary>
    public bool LastPurgeFxAggressive => _lastPurgeFxAggressive;

    /// <summary>Total number of <see cref="PurgeViewportTextures"/> calls.</summary>
    public int PurgeViewportCount => _purgeViewportCount;

    /// <summary>Aggressive flag passed to the most recent <see cref="PurgeViewportTextures"/> call.</summary>
    public bool LastPurgeViewportAggressive => _lastPurgeViewportAggressive;

    /// <summary>Number of 112-byte FX instances submitted in the most recent extended frame.</summary>
    public int LastFxInstanceCount => _lastFxInstanceCount;

    /// <summary>Read-only span over the FX instances submitted in the most recent extended frame.</summary>
    public ReadOnlySpan<WebGpuFxInstance> LastFxInstances => _lastFxInstances.AsSpan(0, _lastFxInstanceCount);

    /// <summary>Number of 4,736-byte <c>&lt;LightScene&gt;</c> uniforms submitted in the most recent extended frame.</summary>
    public int LastLightSceneCount => _lastLightSceneCount;

    /// <summary>Read-only span over the <c>&lt;LightScene&gt;</c> uniforms submitted in the most recent extended frame.</summary>
    public ReadOnlySpan<WebGpuLightSceneUniform> LastLightScenes => _lastLightScenes.AsSpan(0, _lastLightSceneCount);

    /// <summary>Number of backdrop blur / glass uploads submitted in the most recent extended frame or theme replay.</summary>
    public int LastBackdropBlurCount => _lastBackdropBlurCount;

    /// <summary>Read-only span over the backdrop blur / glass uploads submitted in the most recent extended frame or theme replay.</summary>
    public ReadOnlySpan<WebGpuBackdropBlurUpload> LastBackdropBlurs => _lastBackdropBlurs.AsSpan(0, _lastBackdropBlurCount);

    /// <summary>Number of painter's-order commands submitted in the most recent extended frame.</summary>
    public int LastCommandCount => _lastCommandCount;

    /// <summary>Read-only span over the painter's-order commands submitted in the most recent extended frame.</summary>
    public ReadOnlySpan<WebGpuRenderCommand> LastCommands => _lastCommands.AsSpan(0, _lastCommandCount);

    /// <summary>Total number of offscreen <c>&lt;GpuViewport&gt;</c> render passes executed.</summary>
    public int ViewportRenderPassCount => _viewportRenderPassCount;

    /// <summary>Most recently rendered offscreen viewport ID.</summary>
    public uint LastViewportRenderPassId => _lastViewportRenderPassId;

    /// <summary>Number of draw commands executed in the most recent viewport render pass.</summary>
    public int LastViewportDrawCount => _lastViewportDrawCount;

    /// <summary>Sample count (<c>1</c> or <c>4</c>) of the most recently allocated/resized viewport texture.</summary>
    public uint LastViewportSampleCount => _lastViewportSampleCount;

    /// <summary>Total number of WGSL compute dispatches executed.</summary>
    public int ComputeDispatchCount => _computeDispatchCount;

    /// <summary>Most recently executed <see cref="GpuComputeDispatchCommand"/>.</summary>
    public GpuComputeDispatchCommand LastComputeCommand => _lastComputeCommand;

    /// <summary>Inline uniform bytes captured from the most recent compute dispatch.</summary>
    public ReadOnlySpan<byte> LastComputeUniformBytes => _lastComputeUniformBytes.AsSpan(0, _lastComputeUniformLength);

    /// <summary>Resident offscreen mock viewport texture count.</summary>
    public int ResidentViewportTextureCount => _mockViewports.Count;

    /// <summary>Resident mock persistent GPU buffer count.</summary>
    public int ResidentGpuBufferCount => _mockBuffers.Count;

    /// <summary>Resident mock custom WGSL render pipeline count.</summary>
    public int ResidentViewportPipelineCount => _mockViewportPipelines.Count;

    /// <summary>Resident mock custom WGSL compute pipeline count.</summary>
    public int ResidentComputePipelineCount => _mockComputePipelines.Count;

    /// <summary>Looks up a resident mock viewport texture record by ID.</summary>
    public bool TryGetViewportTexture(uint viewportId, out MockViewportTextureRecord record) =>
        _mockViewports.TryGetValue(viewportId, out record);

    /// <summary>Looks up a resident mock GPU buffer record by ID.</summary>
    public bool TryGetGpuBuffer(uint bufferId, out MockGpuBufferRecord record) =>
        _mockBuffers.TryGetValue(bufferId, out record);

    /// <summary>Returns a read-only view of the stored bytes for a mock GPU buffer.</summary>
    public ReadOnlySpan<byte> GetGpuBufferBytes(uint bufferId) =>
        _mockBufferContents.TryGetValue(bufferId, out byte[]? bytes) ? bytes : ReadOnlySpan<byte>.Empty;

    /// <summary>Looks up a resident mock compute pipeline record by ID.</summary>
    public bool TryGetComputePipeline(uint pipelineId, out MockComputePipelineRecord record) =>
        _mockComputePipelines.TryGetValue(pipelineId, out record);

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
        _ = viewport;
        _ = themePalette;
        _lastFrameExtras = frameExtras;
        _lastCanvasClips = canvasClips;
        _lastViewportBytes = ViewportUniform.SizeBytes;
        _lastThemeBytes = ThemePaletteUniform.SizeBytes;
        _lastExtrasBytes = FrameExtrasUniform.SizeBytes;
        _lastClipsBytes = CanvasClipUniform.SizeBytes;

        if (_lastInstances.Length < instances.Length)
        {
            _lastInstances = new WebGpuPrimitiveInstance[Math.Max(instances.Length, _lastInstances.Length * 2)];
        }

        instances.CopyTo(_lastInstances);
        _lastInstanceCount = instances.Length;

        CopySpanToArray(ref _lastFxInstances, fxInstances, out _lastFxInstanceCount);
        CopySpanToArray(ref _lastLightScenes, lightScenes, out _lastLightSceneCount);
        CopySpanToArray(ref _lastBackdropBlurs, backdropBlurs, out _lastBackdropBlurCount);
        CopySpanToArray(ref _lastCommands, commands, out _lastCommandCount);

        int drawBatchCount = 0;
        for (int i = 0; i < commands.Length; i++)
        {
            ref readonly WebGpuRenderCommand cmd = ref commands[i];
            if (cmd.Kind == WebGpuRenderCommandKind.StandaloneImage && cmd.ResourceId != 0u)
            {
                TouchImage(cmd.ResourceId, _activeFrame);
                drawBatchCount++;
            }
            else if (cmd.Kind is WebGpuRenderCommandKind.PrimaryPrimitives or WebGpuRenderCommandKind.ViewportTexture)
            {
                drawBatchCount++;
            }
        }

        _lastBatchCount = drawBatchCount;
        _activeFrame++;
        _submittedFrameCount++;
        _extendedSubmitCount++;
    }

    /// <inheritdoc />
    public void UploadThemePaletteAndReplay(
        in ThemePaletteUniform palette,
        ReadOnlySpan<WebGpuBackdropBlurUpload> updatedBackdropBlurs)
    {
        _ = palette;
        _lastThemeBytes = ThemePaletteUniform.SizeBytes;
        CopySpanToArray(ref _lastBackdropBlurs, updatedBackdropBlurs, out _lastBackdropBlurCount);
        _themeOnlyUploadCount++;
        _themeReplayWithBlurCount++;
        _lastThemeReplayBatchCount = _lastCommandCount > 0 ? _lastCommandCount : _lastBatchCount;
    }

    /// <inheritdoc />
    public void ReplayLastFrame()
    {
        _replayLastFrameCount++;
    }

    /// <inheritdoc />
    public void PurgeFxResources(bool aggressive)
    {
        _purgeFxCount++;
        _lastPurgeFxAggressive = aggressive;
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
        if (viewportId == 0u || widthPx == 0u || heightPx == 0u)
        {
            return false;
        }

        uint effectiveSamples = sampleCount == 4u ? 4u : 1u;
        _mockViewports[viewportId] = new MockViewportTextureRecord(
            viewportId,
            widthPx,
            heightPx,
            depthFormat,
            effectiveSamples,
            flags);
        _lastViewportSampleCount = effectiveSamples;
        return true;
    }

    /// <inheritdoc />
    public void DestroyViewportTexture(uint viewportId) => _ = _mockViewports.Remove(viewportId);

    /// <inheritdoc />
    public void PurgeViewportTextures(bool aggressive)
    {
        _purgeViewportCount++;
        _lastPurgeViewportAggressive = aggressive;
        if (aggressive)
        {
            _mockViewports.Clear();
        }
    }

    /// <inheritdoc />
    public bool TryCreateViewportPipeline(uint pipelineId, in GpuPipelineDescriptor descriptor)
    {
        if (pipelineId == 0u || string.IsNullOrWhiteSpace(descriptor.WgslSource))
        {
            return false;
        }

        _mockViewportPipelines[pipelineId] = new MockViewportPipelineRecord(
            pipelineId,
            descriptor.UniformSizeBytes,
            descriptor.SampleCount == 4u ? 4u : 1u,
            descriptor.DepthMode,
            descriptor.BlendMode);
        return true;
    }

    /// <inheritdoc />
    public void DestroyViewportPipeline(uint pipelineId) => _ = _mockViewportPipelines.Remove(pipelineId);

    /// <inheritdoc />
    public bool TryCreateGpuBuffer(uint bufferId, GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData)
    {
        if (bufferId == 0u || sizeBytes == 0u)
        {
            return false;
        }

        _mockBuffers[bufferId] = new MockGpuBufferRecord(bufferId, usage, sizeBytes);
        byte[] store = new byte[sizeBytes];
        if (!initialData.IsEmpty)
        {
            initialData[..Math.Min(initialData.Length, store.Length)].CopyTo(store);
        }

        _mockBufferContents[bufferId] = store;
        return true;
    }

    /// <inheritdoc />
    public bool TryUpdateGpuBuffer(uint bufferId, uint offsetBytes, ReadOnlySpan<byte> data)
    {
        if (!_mockBufferContents.TryGetValue(bufferId, out byte[]? store))
        {
            return false;
        }

        if (offsetBytes + (ulong)data.Length > (ulong)store.Length)
        {
            return false;
        }

        data.CopyTo(store.AsSpan((int)offsetBytes, data.Length));
        return true;
    }

    /// <inheritdoc />
    public void DestroyGpuBuffer(uint bufferId)
    {
        _ = _mockBuffers.Remove(bufferId);
        _ = _mockBufferContents.Remove(bufferId);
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
        _ = inlineUniformBytes;
        _ = clearR;
        _ = clearG;
        _ = clearB;
        _ = clearA;
        _ = clearDepth;
        _ = loadOp;
        _ = depthLoadOp;
        if (!_mockViewports.ContainsKey(viewportId))
        {
            return;
        }

        _viewportRenderPassCount++;
        _lastViewportRenderPassId = viewportId;
        _lastViewportDrawCount = commands.Length;
    }

    /// <inheritdoc />
    public bool TryCreateComputePipeline(uint pipelineId, in GpuComputePipelineDescriptor descriptor)
    {
        if (!SupportsCompute || pipelineId == 0u || string.IsNullOrWhiteSpace(descriptor.WgslSource))
        {
            return false;
        }

        _mockComputePipelines[pipelineId] = new MockComputePipelineRecord(
            pipelineId,
            descriptor.StorageBufferCount,
            descriptor.StorageBufferReadOnlyMask,
            descriptor.UniformSizeBytes);
        return true;
    }

    /// <inheritdoc />
    public void DestroyComputePipeline(uint pipelineId) => _ = _mockComputePipelines.Remove(pipelineId);

    /// <inheritdoc />
    public void DispatchComputePass(in GpuComputeDispatchCommand command, ReadOnlySpan<byte> inlineUniformBytes)
    {
        if (!SupportsCompute || !_mockComputePipelines.ContainsKey(command.Pipeline.Id))
        {
            return;
        }

        _computeDispatchCount++;
        _lastComputeCommand = command;
        if (_lastComputeUniformBytes.Length < inlineUniformBytes.Length)
        {
            _lastComputeUniformBytes = new byte[Math.Max(inlineUniformBytes.Length, _lastComputeUniformBytes.Length * 2)];
        }

        inlineUniformBytes.CopyTo(_lastComputeUniformBytes);
        _lastComputeUniformLength = inlineUniformBytes.Length;
    }

    private void ClearM13FrameState()
    {
        _lastFxInstanceCount = 0;
        _lastLightSceneCount = 0;
        _lastBackdropBlurCount = 0;
        _lastCommandCount = 0;
    }

    private void DisposeM13State()
    {
        _lastFxInstanceCount = 0;
        _lastLightSceneCount = 0;
        _lastBackdropBlurCount = 0;
        _lastCommandCount = 0;
        _mockViewports.Clear();
        _mockBuffers.Clear();
        _mockBufferContents.Clear();
        _mockViewportPipelines.Clear();
        _mockComputePipelines.Clear();
    }

    private static void CopySpanToArray<T>(ref T[] dst, ReadOnlySpan<T> src, out int count)
        where T : unmanaged
    {
        count = src.Length;
        if (src.IsEmpty)
        {
            return;
        }

        if (dst.Length < src.Length)
        {
            dst = new T[Math.Max(src.Length, Math.Max(8, dst.Length * 2))];
        }

        src.CopyTo(dst);
    }
}
