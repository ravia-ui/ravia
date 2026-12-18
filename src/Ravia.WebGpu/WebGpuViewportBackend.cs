namespace Ravia.WebGpu;

/// <summary>
/// Zero-GC <see cref="IGpuViewportBackend"/> bridging <see cref="GpuViewportManager"/> onto
/// <see cref="IWebGpuBackend"/> for offscreen WebGPU <c>&lt;GpuViewport&gt;</c> render targets
/// (<c>1×</c> and <c>4×</c> MSAA), persistent <c>Storage</c>/<c>Vertex</c>/<c>Index</c> buffers,
/// custom WGSL render pipelines, and custom WGSL compute pipelines + dispatch.
/// </summary>
public sealed class WebGpuViewportBackend : IGpuViewportBackend
{
    private const uint MaxUniformBindingBytes = 16 * 1024;
    private const ulong DefaultViewportBudgetBytes = 64UL * 1024 * 1024;

    private struct ViewportSlot
    {
        public bool Active;
        public uint Generation;
        public GpuViewportOptions Options;
        public uint WidthPx;
        public uint HeightPx;
        public ulong AllocatedBytes;
    }

    private struct RenderPipelineSlot
    {
        public bool Active;
        public uint Generation;
        public uint UniformSizeBytes;
        public uint SampleCount;
        public GpuDepthMode DepthMode;
    }

    private struct BufferSlot
    {
        public bool Active;
        public uint Generation;
        public GpuBufferUsage Usage;
        public uint SizeBytes;
    }

    private struct ComputePipelineSlot
    {
        public bool Active;
        public uint Generation;
        public uint StorageBufferCount;
        public uint StorageBufferReadOnlyMask;
        public uint UniformSizeBytes;
    }

    private readonly IWebGpuBackend _backend;
    private ViewportSlot[] _viewports = new ViewportSlot[8];
    private RenderPipelineSlot[] _renderPipelines = new RenderPipelineSlot[8];
    private BufferSlot[] _buffers = new BufferSlot[16];
    private ComputePipelineSlot[] _computePipelines = new ComputePipelineSlot[8];

    private ulong _budgetBytes = DefaultViewportBudgetBytes;
    private ulong _residentBytes;
    private uint _activeViewportCount;
    private uint _allocatedTextureCount;
    private uint _activePipelineCount;
    private uint _activeBufferCount;
    private int _computeDispatchCount;

    /// <summary>Creates a <see cref="WebGpuViewportBackend"/> backed by <paramref name="backend"/>.</summary>
    public WebGpuViewportBackend(IWebGpuBackend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _backend = backend;
    }

    /// <summary>Cumulative number of validated WGSL compute dispatches submitted through this backend.</summary>
    public int ComputeDispatchCount => _computeDispatchCount;

    /// <inheritdoc />
    public uint MaxTextureDimension2D => 8192u;

    /// <summary>Host capability gate synced from <see cref="RenderCapabilities.ComputeShaders"/>.</summary>
    internal bool ComputeCapabilityEnabled { get; set; } = true;

    /// <inheritdoc />
    public bool SupportsCompute => _backend.SupportsCompute && ComputeCapabilityEnabled;

    /// <inheritdoc />
    public void SetViewportBudget(ulong maxBytes) =>
        _budgetBytes = maxBytes == 0 ? 1UL : maxBytes;

    /// <inheritdoc />
    public GpuViewportHandle CreateViewport(in GpuViewportOptions options)
    {
        uint sampleCount = NormalizeSampleCount(options.SampleCount);
        GpuViewportOptions normalized = new(options.DepthFormat, sampleCount, options.Flags);

        for (int i = 0; i < _viewports.Length; i++)
        {
            if (!_viewports[i].Active)
            {
                uint gen = NextGeneration(_viewports[i].Generation);
                _viewports[i] = new ViewportSlot
                {
                    Active = true,
                    Generation = gen,
                    Options = normalized,
                };
                _activeViewportCount++;
                return new GpuViewportHandle((uint)(i + 1), gen);
            }
        }

        int idx = _viewports.Length;
        Array.Resize(ref _viewports, _viewports.Length * 2);
        _viewports[idx] = new ViewportSlot
        {
            Active = true,
            Generation = 1u,
            Options = normalized,
        };
        _activeViewportCount++;
        return new GpuViewportHandle((uint)(idx + 1), 1u);
    }

    /// <inheritdoc />
    public void ResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight)
    {
        if (!TryResizeViewport(handle, physicalWidth, physicalHeight))
        {
            throw new InvalidOperationException(
                $"WebGPU viewport resize ({physicalWidth}x{physicalHeight}) exceeded MaxViewportBytes ({_budgetBytes}).");
        }
    }

    /// <inheritdoc />
    public bool TryResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight)
    {
        if (physicalWidth == 0 || physicalHeight == 0 ||
            physicalWidth > MaxTextureDimension2D || physicalHeight > MaxTextureDimension2D)
        {
            throw new ArgumentOutOfRangeException(nameof(physicalWidth), "Viewport dimensions must be in [1, MaxTextureDimension2D].");
        }

        int idx = ValidateViewportIndex(handle);
        ref ViewportSlot slot = ref _viewports[idx];
        ulong newBytes = EstimateViewportBytes(physicalWidth, physicalHeight, in slot.Options);
        ulong nextResident = (_residentBytes - slot.AllocatedBytes) + newBytes;
        if (nextResident > _budgetBytes)
        {
            return false;
        }

        if (!_backend.TryResizeViewportTexture(
                handle.Id,
                physicalWidth,
                physicalHeight,
                slot.Options.DepthFormat,
                slot.Options.SampleCount,
                slot.Options.Flags))
        {
            return false;
        }

        bool wasAllocated = slot.AllocatedBytes > 0;
        _residentBytes = nextResident;
        slot.WidthPx = physicalWidth;
        slot.HeightPx = physicalHeight;
        slot.AllocatedBytes = newBytes;
        if (!wasAllocated)
        {
            _allocatedTextureCount++;
        }

        return true;
    }

    /// <inheritdoc />
    public void DestroyViewport(GpuViewportHandle handle) =>
        _ = TryDestroyViewport(handle);

    /// <inheritdoc />
    public bool TryDestroyViewport(GpuViewportHandle handle)
    {
        if (!handle.IsValid || handle.Id > (uint)_viewports.Length)
        {
            return true;
        }

        ref ViewportSlot slot = ref _viewports[(int)handle.Id - 1];
        if (!slot.Active || slot.Generation != handle.Generation)
        {
            return true;
        }

        if (slot.AllocatedBytes > 0)
        {
            _residentBytes = _residentBytes >= slot.AllocatedBytes ? _residentBytes - slot.AllocatedBytes : 0UL;
            if (_allocatedTextureCount > 0)
            {
                _allocatedTextureCount--;
            }
        }

        slot.Active = false;
        slot.WidthPx = 0;
        slot.HeightPx = 0;
        slot.AllocatedBytes = 0;
        if (_activeViewportCount > 0)
        {
            _activeViewportCount--;
        }

        _backend.DestroyViewportTexture(handle.Id);
        return true;
    }

    /// <inheritdoc />
    public void PurgeViewports(bool aggressive)
    {
        _backend.PurgeViewportTextures(aggressive);
        if (!aggressive)
        {
            return;
        }

        for (int i = 0; i < _viewports.Length; i++)
        {
            if (_viewports[i].Active && _viewports[i].AllocatedBytes > 0)
            {
                _viewports[i].WidthPx = 0;
                _viewports[i].HeightPx = 0;
                _viewports[i].AllocatedBytes = 0;
            }
        }

        _residentBytes = 0;
        _allocatedTextureCount = 0;
    }

    /// <inheritdoc />
    public GpuViewportStats GetViewportStats() =>
        new(
            residentBytes: _residentBytes,
            budgetBytes: _budgetBytes,
            activeViewportCount: _activeViewportCount,
            allocatedTextureCount: _allocatedTextureCount,
            pipelineCount: _activePipelineCount,
            bufferCount: _activeBufferCount);

    /// <inheritdoc />
    public GpuPipelineHandle CreatePipeline(in GpuPipelineDescriptor descriptor)
    {
        if (string.IsNullOrWhiteSpace(descriptor.WgslSource))
        {
            throw new ArgumentException("WGSL shader source cannot be empty.", nameof(descriptor));
        }

        if (string.IsNullOrWhiteSpace(descriptor.VertexEntry) || string.IsNullOrWhiteSpace(descriptor.FragmentEntry))
        {
            throw new ArgumentException("Vertex and fragment entry points must be non-empty.", nameof(descriptor));
        }

        if (descriptor.UniformSizeBytes > MaxUniformBindingBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(descriptor), $"UniformSizeBytes cannot exceed {MaxUniformBindingBytes}.");
        }

        if (!descriptor.VertexAttributes.IsEmpty && (descriptor.VertexStride == 0 || (descriptor.VertexStride & 3u) != 0))
        {
            throw new ArgumentException("VertexStride must be a positive multiple of 4 bytes when VertexAttributes are specified.", nameof(descriptor));
        }

        uint sampleCount = NormalizeSampleCount(descriptor.SampleCount);
        GpuPipelineDescriptor normalized = descriptor with { SampleCount = sampleCount };

        int idx = AllocateRenderPipelineSlot(out uint gen);
        uint id = (uint)(idx + 1);
        if (!_backend.TryCreateViewportPipeline(id, in normalized))
        {
            _renderPipelines[idx].Active = false;
            throw new InvalidOperationException("Failed to compile WebGPU viewport render pipeline.");
        }

        _renderPipelines[idx] = new RenderPipelineSlot
        {
            Active = true,
            Generation = gen,
            UniformSizeBytes = normalized.UniformSizeBytes,
            SampleCount = sampleCount,
            DepthMode = normalized.DepthMode,
        };
        _activePipelineCount++;
        return new GpuPipelineHandle(id, gen);
    }

    /// <inheritdoc />
    public void DestroyPipeline(GpuPipelineHandle handle)
    {
        if (!handle.IsValid || handle.Id > (uint)_renderPipelines.Length)
        {
            return;
        }

        ref RenderPipelineSlot slot = ref _renderPipelines[(int)handle.Id - 1];
        if (!slot.Active || slot.Generation != handle.Generation)
        {
            return;
        }

        slot.Active = false;
        if (_activePipelineCount > 0)
        {
            _activePipelineCount--;
        }

        _backend.DestroyViewportPipeline(handle.Id);
    }

    /// <inheritdoc />
    public GpuBufferHandle CreateBuffer(GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData = default)
    {
        if (usage == GpuBufferUsage.None)
        {
            throw new ArgumentException("GpuBufferUsage cannot be None.", nameof(usage));
        }

        if (sizeBytes == 0 || (sizeBytes & 3u) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sizeBytes), "Buffer sizeBytes must be a positive multiple of 4.");
        }

        if (!initialData.IsEmpty && ((uint)initialData.Length > sizeBytes || (initialData.Length & 3) != 0))
        {
            throw new ArgumentOutOfRangeException(nameof(initialData), "Initial buffer data must be 4-byte aligned and fit within sizeBytes.");
        }

        GpuBufferUsage effectiveUsage = usage | GpuBufferUsage.CopyDst;
        int idx = AllocateBufferSlot(out uint gen);
        uint id = (uint)(idx + 1);
        if (!_backend.TryCreateGpuBuffer(id, effectiveUsage, sizeBytes, initialData))
        {
            _buffers[idx].Active = false;
            throw new InvalidOperationException("Failed to create WebGPU viewport buffer.");
        }

        _buffers[idx] = new BufferSlot
        {
            Active = true,
            Generation = gen,
            Usage = effectiveUsage,
            SizeBytes = sizeBytes,
        };
        _activeBufferCount++;
        return new GpuBufferHandle(id, gen);
    }

    /// <inheritdoc />
    public void UpdateBuffer(GpuBufferHandle handle, uint offsetBytes, ReadOnlySpan<byte> data)
    {
        int idx = ValidateBufferIndex(handle);
        if (data.IsEmpty)
        {
            return;
        }

        if ((offsetBytes & 3u) != 0 || (data.Length & 3) != 0)
        {
            throw new ArgumentException("Buffer update offsetBytes and data length must be multiples of 4 bytes.");
        }

        ulong end = (ulong)offsetBytes + (ulong)data.Length;
        if (end > _buffers[idx].SizeBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(data), "Buffer update exceeds allocated buffer size.");
        }

        if (!_backend.TryUpdateGpuBuffer(handle.Id, offsetBytes, data))
        {
            throw new InvalidOperationException("Failed to update WebGPU viewport buffer.");
        }
    }

    /// <inheritdoc />
    public void DestroyBuffer(GpuBufferHandle handle)
    {
        if (!handle.IsValid || handle.Id > (uint)_buffers.Length)
        {
            return;
        }

        ref BufferSlot slot = ref _buffers[(int)handle.Id - 1];
        if (!slot.Active || slot.Generation != handle.Generation)
        {
            return;
        }

        slot.Active = false;
        if (_activeBufferCount > 0)
        {
            _activeBufferCount--;
        }

        _backend.DestroyGpuBuffer(handle.Id);
    }

    /// <inheritdoc />
    public void ExecuteViewportPass(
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
        int vpIdx = ValidateViewportIndex(handle);
        ref readonly ViewportSlot vp = ref _viewports[vpIdx];
        if (vp.WidthPx == 0 || vp.HeightPx == 0)
        {
            throw new InvalidOperationException("Cannot execute a viewport pass before ResizeViewport allocates a backing texture.");
        }

        for (int i = 0; i < commands.Length; i++)
        {
            ref readonly GpuDrawCommand cmd = ref commands[i];
            int pIdx = ValidateRenderPipelineIndex(cmd.Pipeline);
            ref readonly RenderPipelineSlot pipe = ref _renderPipelines[pIdx];

            if (pipe.SampleCount != vp.Options.SampleCount)
            {
                throw new InvalidOperationException(
                    $"Pipeline SampleCount ({pipe.SampleCount}) does not match viewport SampleCount ({vp.Options.SampleCount}).");
            }

            if (pipe.DepthMode != GpuDepthMode.None && vp.Options.DepthFormat == GpuViewportDepthFormat.None)
            {
                throw new InvalidOperationException("Depth-enabled pipeline cannot draw into a color-only viewport.");
            }

            if (cmd.VertexBuffer.IsValid)
            {
                int vbIdx = ValidateBufferIndex(cmd.VertexBuffer);
                if ((_buffers[vbIdx].Usage & GpuBufferUsage.Vertex) == 0)
                {
                    throw new InvalidOperationException("Bound vertex buffer was not created with GpuBufferUsage.Vertex.");
                }
            }

            if (cmd.IndexBuffer.IsValid)
            {
                int ibIdx = ValidateBufferIndex(cmd.IndexBuffer);
                if ((_buffers[ibIdx].Usage & GpuBufferUsage.Index) == 0)
                {
                    throw new InvalidOperationException("Bound index buffer was not created with GpuBufferUsage.Index.");
                }
            }

            if (cmd.UniformLength != pipe.UniformSizeBytes)
            {
                throw new ArgumentException($"Draw uniform length ({cmd.UniformLength}) must equal pipeline UniformSizeBytes ({pipe.UniformSizeBytes}).");
            }

            if (cmd.UniformLength > 0 && (ulong)cmd.UniformOffset + cmd.UniformLength > (ulong)inlineUniformBytes.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(inlineUniformBytes), "Draw uniform slice exceeds inlineUniformBytes length.");
            }
        }

        _backend.ExecuteViewportRenderPass(
            handle.Id,
            commands,
            inlineUniformBytes,
            clearR,
            clearG,
            clearB,
            clearA,
            clearDepth,
            loadOp,
            depthLoadOp);
    }

    /// <inheritdoc />
    public GpuComputePipelineHandle CreateComputePipeline(in GpuComputePipelineDescriptor descriptor)
    {
        if (!SupportsCompute)
        {
            throw new NotSupportedException("WGSL compute shaders are not supported by the active WebGPU backend.");
        }

        if (string.IsNullOrWhiteSpace(descriptor.WgslSource))
        {
            throw new ArgumentException("WGSL compute shader source cannot be empty.", nameof(descriptor));
        }

        if (string.IsNullOrWhiteSpace(descriptor.EntryPoint))
        {
            throw new ArgumentException("Compute entry point must be non-empty.", nameof(descriptor));
        }

        if (descriptor.StorageBufferCount > GpuComputePipelineDescriptor.MaxStorageBuffers)
        {
            throw new ArgumentOutOfRangeException(nameof(descriptor), $"StorageBufferCount cannot exceed {GpuComputePipelineDescriptor.MaxStorageBuffers}.");
        }

        uint activeMask = descriptor.StorageBufferCount == 0
            ? 0u
            : (1u << (int)descriptor.StorageBufferCount) - 1u;
        if ((descriptor.StorageBufferReadOnlyMask & ~GpuComputePipelineDescriptor.ValidReadOnlyMask) != 0 ||
            (descriptor.StorageBufferReadOnlyMask & ~activeMask) != 0)
        {
            throw new ArgumentException("StorageBufferReadOnlyMask contains bits outside active StorageBufferCount.", nameof(descriptor));
        }

        if (descriptor.UniformSizeBytes > MaxUniformBindingBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(descriptor), $"UniformSizeBytes cannot exceed {MaxUniformBindingBytes}.");
        }

        int idx = AllocateComputePipelineSlot(out uint gen);
        uint id = (uint)(idx + 1);
        if (!_backend.TryCreateComputePipeline(id, in descriptor))
        {
            _computePipelines[idx].Active = false;
            throw new InvalidOperationException("Failed to compile WebGPU compute pipeline.");
        }

        _computePipelines[idx] = new ComputePipelineSlot
        {
            Active = true,
            Generation = gen,
            StorageBufferCount = descriptor.StorageBufferCount,
            StorageBufferReadOnlyMask = descriptor.StorageBufferReadOnlyMask,
            UniformSizeBytes = descriptor.UniformSizeBytes,
        };
        _activePipelineCount++;
        return new GpuComputePipelineHandle(id, gen);
    }

    /// <inheritdoc />
    public void DestroyComputePipeline(GpuComputePipelineHandle handle)
    {
        if (!handle.IsValid || handle.Id > (uint)_computePipelines.Length)
        {
            return;
        }

        ref ComputePipelineSlot slot = ref _computePipelines[(int)handle.Id - 1];
        if (!slot.Active || slot.Generation != handle.Generation)
        {
            return;
        }

        slot.Active = false;
        if (_activePipelineCount > 0)
        {
            _activePipelineCount--;
        }

        _backend.DestroyComputePipeline(handle.Id);
    }

    /// <inheritdoc />
    public void DispatchCompute(in GpuComputeDispatchCommand command, ReadOnlySpan<byte> inlineUniformBytes)
    {
        if (!SupportsCompute)
        {
            throw new NotSupportedException("WGSL compute dispatch is not supported by the active WebGPU backend.");
        }

        int pIdx = ValidateComputePipelineIndex(command.Pipeline);
        ref readonly ComputePipelineSlot pipe = ref _computePipelines[pIdx];

        if (command.StorageBufferCount != pipe.StorageBufferCount)
        {
            throw new ArgumentException(
                $"Dispatch StorageBufferCount ({command.StorageBufferCount}) must match pipeline StorageBufferCount ({pipe.StorageBufferCount}).");
        }

        if ((uint)inlineUniformBytes.Length != pipe.UniformSizeBytes)
        {
            throw new ArgumentException(
                $"Dispatch inlineUniformBytes length ({inlineUniformBytes.Length}) must match pipeline UniformSizeBytes ({pipe.UniformSizeBytes}).");
        }

        Span<GpuBufferHandle> bound = stackalloc GpuBufferHandle[4];
        bound[0] = command.StorageBuffer0;
        bound[1] = command.StorageBuffer1;
        bound[2] = command.StorageBuffer2;
        bound[3] = command.StorageBuffer3;

        int count = (int)pipe.StorageBufferCount;
        for (int i = 0; i < count; i++)
        {
            int bIdx = ValidateBufferIndex(bound[i]);
            if ((_buffers[bIdx].Usage & GpuBufferUsage.Storage) == 0)
            {
                throw new InvalidOperationException($"Storage buffer slot {i} was not created with GpuBufferUsage.Storage.");
            }

            bool isWritable = ((pipe.StorageBufferReadOnlyMask >> i) & 1u) == 0u;
            if (isWritable)
            {
                for (int j = 0; j < count; j++)
                {
                    if (j != i && bound[j] == bound[i])
                    {
                        throw new InvalidOperationException(
                            $"Writable storage buffer slot {i} aliases storage buffer slot {j} in the same compute dispatch.");
                    }
                }
            }
        }

        if (command.WorkgroupsX == 0 || command.WorkgroupsY == 0 || command.WorkgroupsZ == 0)
        {
            return;
        }

        _backend.DispatchComputePass(in command, inlineUniformBytes);
        _computeDispatchCount++;
    }

    /// <summary>Invalidates all generational GPU handles after a WebGPU <c>GPUDevice.lost</c> event.</summary>
    internal void NotifyDeviceLost()
    {
        for (int i = 0; i < _viewports.Length; i++)
        {
            _viewports[i].Active = false;
            _viewports[i].WidthPx = 0;
            _viewports[i].HeightPx = 0;
            _viewports[i].AllocatedBytes = 0;
        }

        for (int i = 0; i < _renderPipelines.Length; i++)
        {
            _renderPipelines[i].Active = false;
        }

        for (int i = 0; i < _buffers.Length; i++)
        {
            _buffers[i].Active = false;
        }

        for (int i = 0; i < _computePipelines.Length; i++)
        {
            _computePipelines[i].Active = false;
        }

        _residentBytes = 0;
        _activeViewportCount = 0;
        _allocatedTextureCount = 0;
        _activePipelineCount = 0;
        _activeBufferCount = 0;
    }

    /// <summary>Resolves active offscreen viewport compositing flags and physical dimensions (0 B GC).</summary>
    internal bool TryResolveViewportMeta(
        GpuViewportHandle handle,
        out GpuViewportFlags flags,
        out uint widthPx,
        out uint heightPx)
    {
        if (handle.IsValid && handle.Id <= (uint)_viewports.Length)
        {
            ref readonly ViewportSlot slot = ref _viewports[(int)handle.Id - 1];
            if (slot.Active && slot.Generation == handle.Generation && slot.WidthPx > 0 && slot.HeightPx > 0)
            {
                flags = slot.Options.Flags;
                widthPx = slot.WidthPx;
                heightPx = slot.HeightPx;
                return true;
            }
        }

        flags = GpuViewportFlags.None;
        widthPx = 0;
        heightPx = 0;
        return false;
    }

    private static uint NormalizeSampleCount(uint sampleCount) => sampleCount switch
    {
        0u or 1u => 1u,
        4u => 4u,
        _ => throw new ArgumentOutOfRangeException(nameof(sampleCount), $"WebGPU viewports support SampleCount 1 or 4 (got {sampleCount})."),
    };

    private static ulong EstimateViewportBytes(uint widthPx, uint heightPx, in GpuViewportOptions options)
    {
        ulong pixels = (ulong)widthPx * heightPx;
        ulong colorBytes = pixels * 4UL;
        ulong msaaColor = options.SampleCount == 4u ? colorBytes * 4UL : 0UL;
        ulong depthBytes = options.DepthFormat == GpuViewportDepthFormat.Depth24Plus
            ? pixels * 4UL * options.SampleCount
            : 0UL;
        return colorBytes + msaaColor + depthBytes;
    }

    private static uint NextGeneration(uint current)
    {
        uint next = unchecked(current + 1u);
        return next == 0u ? 1u : next;
    }

    private int ValidateViewportIndex(GpuViewportHandle handle)
    {
        if (!handle.IsValid || handle.Id > (uint)_viewports.Length)
        {
            throw new ArgumentException("Invalid or stale GpuViewportHandle.", nameof(handle));
        }

        int idx = (int)handle.Id - 1;
        if (!_viewports[idx].Active || _viewports[idx].Generation != handle.Generation)
        {
            throw new ArgumentException("Invalid or stale GpuViewportHandle.", nameof(handle));
        }

        return idx;
    }

    private int ValidateRenderPipelineIndex(GpuPipelineHandle handle)
    {
        if (!handle.IsValid || handle.Id > (uint)_renderPipelines.Length)
        {
            throw new ArgumentException("Invalid or stale GpuPipelineHandle.", nameof(handle));
        }

        int idx = (int)handle.Id - 1;
        if (!_renderPipelines[idx].Active || _renderPipelines[idx].Generation != handle.Generation)
        {
            throw new ArgumentException("Invalid or stale GpuPipelineHandle.", nameof(handle));
        }

        return idx;
    }

    private int ValidateBufferIndex(GpuBufferHandle handle)
    {
        if (!handle.IsValid || handle.Id > (uint)_buffers.Length)
        {
            throw new ArgumentException("Invalid or stale GpuBufferHandle.", nameof(handle));
        }

        int idx = (int)handle.Id - 1;
        if (!_buffers[idx].Active || _buffers[idx].Generation != handle.Generation)
        {
            throw new ArgumentException("Invalid or stale GpuBufferHandle.", nameof(handle));
        }

        return idx;
    }

    private int ValidateComputePipelineIndex(GpuComputePipelineHandle handle)
    {
        if (!handle.IsValid || handle.Id > (uint)_computePipelines.Length)
        {
            throw new ArgumentException("Invalid or stale GpuComputePipelineHandle.", nameof(handle));
        }

        int idx = (int)handle.Id - 1;
        if (!_computePipelines[idx].Active || _computePipelines[idx].Generation != handle.Generation)
        {
            throw new ArgumentException("Invalid or stale GpuComputePipelineHandle.", nameof(handle));
        }

        return idx;
    }

    private int AllocateRenderPipelineSlot(out uint gen)
    {
        for (int i = 0; i < _renderPipelines.Length; i++)
        {
            if (!_renderPipelines[i].Active)
            {
                gen = NextGeneration(_renderPipelines[i].Generation);
                return i;
            }
        }

        int idx = _renderPipelines.Length;
        Array.Resize(ref _renderPipelines, _renderPipelines.Length * 2);
        gen = 1u;
        return idx;
    }

    private int AllocateBufferSlot(out uint gen)
    {
        for (int i = 0; i < _buffers.Length; i++)
        {
            if (!_buffers[i].Active)
            {
                gen = NextGeneration(_buffers[i].Generation);
                return i;
            }
        }

        int idx = _buffers.Length;
        Array.Resize(ref _buffers, _buffers.Length * 2);
        gen = 1u;
        return idx;
    }

    private int AllocateComputePipelineSlot(out uint gen)
    {
        for (int i = 0; i < _computePipelines.Length; i++)
        {
            if (!_computePipelines[i].Active)
            {
                gen = NextGeneration(_computePipelines[i].Generation);
                return i;
            }
        }

        int idx = _computePipelines.Length;
        Array.Resize(ref _computePipelines, _computePipelines.Length * 2);
        gen = 1u;
        return idx;
    }
}
