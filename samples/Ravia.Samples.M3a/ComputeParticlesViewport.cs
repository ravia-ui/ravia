using System.Runtime.InteropServices;

namespace Ravia.Samples.M3a;

/// <summary>
/// Interactive zero-GC WGSL Compute particle simulation (<c>FX6</c>) updating 512 GPU particles
/// via a two-buffer compute pass and drawing the generated vertex buffer directly in a single pass.
/// Falls back cleanly to a calm dark clear when WGSL compute is unavailable.
/// </summary>
public sealed class ComputeParticlesViewport : IGpuViewport
{
    private const string ComputeWgslResource = "Ravia.Samples.M3a.Shaders.particles_compute.wgsl";
    private const string RenderWgslResource = "Ravia.Samples.M3a.Shaders.particles_render.wgsl";
    private const uint ParticleCount = 512;
    private const uint WorkgroupSize = 64;
    private const float InteractiveCoastDurationSeconds = 3.0f;
    private const float InteractiveDriveFadeSeconds = 0.75f;

    [StructLayout(LayoutKind.Sequential)]
    private struct SimUniforms
    {
        public float Dt;
        public float TimeSeconds;
        public float Aspect;
        public uint Count;
        public float AttractorX;
        public float AttractorY;
        public float RadiusNdc;
        public float AttractorStrength;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ParticleState
    {
        public float PosX;
        public float PosY;
        public float VelX;
        public float VelY;
        public float R;
        public float G;
        public float B;
        public float A;
    }

    private static readonly GpuVertexAttribute[] QuadVertexAttrs =
    [
        new(GpuVertexFormat.Float32x2, 0u, 0u),
        new(GpuVertexFormat.Float32x2, 8u, 1u),
        new(GpuVertexFormat.Float32x4, 16u, 2u),
    ];

    private readonly ParticleState[] _seedParticles = new ParticleState[ParticleCount];
    private IGpuViewportInvalidationHost? _invalidationHost;
    private GpuComputePipelineHandle _computePipeline;
    private GpuPipelineHandle _renderPipeline;
    private GpuBufferHandle _particleBuffer;
    private GpuBufferHandle _vertexBuffer;
    private uint _resourceEpoch;
    private float _timeSeconds;
    private float _pendingDt = 0.016f;
    private float _interactiveCoastSeconds;
    private float _lastLogicalWidth = 992f;
    private float _lastLogicalHeight = 520f;
    private float _attractorX;
    private float _attractorY;
    private bool _animating;
    private bool _resetPending;

    /// <inheritdoc />
    public GpuViewportOptions Options => GpuViewportOptions.Default;

    /// <inheritdoc />
    public bool WantsAnimationTick => _animating || _interactiveCoastSeconds > 0f;

    /// <inheritdoc />
    public void AttachInvalidationHost(IGpuViewportInvalidationHost? host) => _invalidationHost = host;

    /// <summary>Toggles continuous particle simulation ticks (0.0% idle CPU when <c>false</c>).</summary>
    public void SetAnimating(bool animating)
    {
        _animating = animating;
        if (!animating)
        {
            _interactiveCoastSeconds = 0f;
        }

        _invalidationHost?.RequestRedraw();
    }

    /// <summary>Resets all particles back to their initial galaxy spiral and requests redraw.</summary>
    public void ResetParticles()
    {
        _attractorX = 0f;
        _attractorY = 0f;
        _interactiveCoastSeconds = 0f;
        _pendingDt = 0f;
        _resetPending = true;
        _invalidationHost?.RequestRedraw();
    }

    /// <summary>Updates the normalized <c>[-1, 1]</c> particle attractor target and wakes a demand-driven coast animation.</summary>
    public void SetAttractor(float ndcX, float ndcY)
    {
        _attractorX = Math.Clamp(ndcX, -0.92f, 0.92f);
        _attractorY = Math.Clamp(ndcY, -0.92f, 0.92f);
        _interactiveCoastSeconds = InteractiveCoastDurationSeconds;
        _pendingDt = MathF.Max(_pendingDt, 1f / 120f);
        _invalidationHost?.RequestRedraw();
    }

    /// <summary>Maps window logical pointer coordinates into viewport NDC using the last observed viewport dimensions.</summary>
    public void SetAttractorFromWindowPointer(float pointerX, float pointerY, float viewportOffsetX, float viewportOffsetY)
    {
        float w = MathF.Max(_lastLogicalWidth, 1f);
        float h = MathF.Max(_lastLogicalHeight, 1f);
        float u = (pointerX - viewportOffsetX) / w;
        float v = (pointerY - viewportOffsetY) / h;
        SetAttractor((u * 2f) - 1f, 1f - (v * 2f));
    }

    /// <inheritdoc />
    public void Tick(float deltaTimeSeconds)
    {
        if (!_animating && _interactiveCoastSeconds <= 0f)
        {
            return;
        }

        float dt = Math.Clamp(deltaTimeSeconds, 0.001f, 0.033f);
        _pendingDt = dt;
        _timeSeconds += dt;
        if (!_animating)
        {
            _interactiveCoastSeconds = MathF.Max(0f, _interactiveCoastSeconds - dt);
        }

        _invalidationHost?.RequestRedraw();
    }

    /// <inheritdoc />
    public void OnGpuDeviceLost()
    {
        _computePipeline = GpuComputePipelineHandle.None;
        _renderPipeline = GpuPipelineHandle.None;
        _particleBuffer = GpuBufferHandle.None;
        _vertexBuffer = GpuBufferHandle.None;
        _resourceEpoch = 0;
    }

    /// <inheritdoc />
    public void Render(ref GpuViewportRenderContext context)
    {
        context.Clear(0.04f, 0.06f, 0.11f, 1.0f);
        if (!context.SupportsCompute)
        {
            return;
        }

        if (context.LogicalWidth > 1f && context.LogicalHeight > 1f)
        {
            _lastLogicalWidth = context.LogicalWidth;
            _lastLogicalHeight = context.LogicalHeight;
        }

        float aspect = context.PhysicalHeight > 0
            ? (float)context.PhysicalWidth / context.PhysicalHeight
            : 1.0f;

        if (!_computePipeline.IsValid || _resourceEpoch != context.DeviceEpoch)
        {
            InitializeGpuResources(ref context, aspect);
            _resetPending = false;
        }
        else if (_resetPending)
        {
            PopulateSeedParticles(aspect);
            context.UpdateBuffer(_particleBuffer, 0u, _seedParticles);
            _resetPending = false;
        }

        float attractorStrength = _animating ? 1.0f : ComputeInteractiveDriveStrength();

        var uniforms = new SimUniforms
        {
            Dt = _pendingDt,
            TimeSeconds = _timeSeconds,
            Aspect = aspect,
            Count = ParticleCount,
            AttractorX = _attractorX,
            AttractorY = _attractorY,
            RadiusNdc = 0.022f,
            AttractorStrength = attractorStrength,
        };
        _pendingDt = 0f;

        context.SetUniform(in uniforms);
        context.DispatchCompute(
            _computePipeline,
            _particleBuffer,
            _vertexBuffer,
            workgroupsX: (ParticleCount + WorkgroupSize - 1u) / WorkgroupSize);

        context.ClearUniform();
        context.SetPipeline(_renderPipeline);
        context.SetVertexBuffer(_vertexBuffer);
        context.Draw(vertexCount: ParticleCount * 6u);
    }

    private void InitializeGpuResources(ref GpuViewportRenderContext context, float aspect)
    {
        PopulateSeedParticles(aspect);
        _particleBuffer = context.CreateBuffer<ParticleState>(GpuBufferUsage.Storage, _seedParticles);
        _vertexBuffer = context.CreateBuffer(
            GpuBufferUsage.Storage | GpuBufferUsage.Vertex,
            ParticleCount * 6u * 32u);

        GpuComputePipelineDescriptor computeDesc = GpuComputePipelineDescriptor.Create<SimUniforms>(
            LoadEmbeddedWgsl(ComputeWgslResource),
            entryPoint: "cs_main",
            storageBufferCount: 2u,
            storageBufferReadOnlyMask: 0u);
        _computePipeline = context.CreateComputePipeline(in computeDesc);

        var renderDesc = new GpuPipelineDescriptor
        {
            WgslSource = LoadEmbeddedWgsl(RenderWgslResource),
            VertexEntry = "vs_main",
            FragmentEntry = "fs_main",
            VertexAttributes = QuadVertexAttrs,
            VertexStride = 32u,
            Topology = GpuPrimitiveTopology.TriangleList,
            BlendMode = GpuBlendMode.PremultipliedAlpha,
            DepthMode = GpuDepthMode.None,
            UniformSizeBytes = 0u,
        };
        _renderPipeline = context.CreatePipeline(in renderDesc);
        _resourceEpoch = context.DeviceEpoch;
    }

    private float ComputeInteractiveDriveStrength()
    {
        if (_interactiveCoastSeconds <= 0f)
        {
            return 0f;
        }

        // Full drive right after pointer movement, fading smoothly to 0 over InteractiveDriveFadeSeconds
        // so particles glide and visibly decelerate to a natural stop during the remaining friction coast.
        float elapsedSinceMove = InteractiveCoastDurationSeconds - _interactiveCoastSeconds;
        float t = 1f - Math.Clamp(elapsedSinceMove / InteractiveDriveFadeSeconds, 0f, 1f);
        return t * t * (3f - (2f * t));
    }

    private void PopulateSeedParticles(float aspect)
    {
        float invAspect = 1f / MathF.Max(aspect, 0.25f);
        for (int i = 0; i < _seedParticles.Length; i++)
        {
            float t = i / (float)ParticleCount;
            float angle = t * MathF.Tau * 7f;
            float radius = 0.12f + (0.72f * t);
            _seedParticles[i] = new ParticleState
            {
                PosX = MathF.Cos(angle) * radius * invAspect,
                PosY = MathF.Sin(angle) * radius,
                VelX = -MathF.Sin(angle) * 0.35f * invAspect,
                VelY = MathF.Cos(angle) * 0.35f,
                R = 0.25f + (0.75f * t),
                G = 0.55f + (0.4f * MathF.Sin(t * MathF.PI)),
                B = 1.0f - (0.55f * t),
                A = 0.92f,
            };
        }
    }

    private static string LoadEmbeddedWgsl(string resourceName)
    {
        using Stream stream = typeof(ComputeParticlesViewport).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded WGSL shader resource '{resourceName}'.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
