using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>Depth attachment format for an offscreen <c>&lt;GpuViewport&gt;</c> render target.</summary>
public enum GpuViewportDepthFormat : uint
{
    /// <summary>Color-only <c>Rgba8Unorm</c> render target (zero extra depth VRAM).</summary>
    None = 0,

    /// <summary>Adds a <c>Depth24Plus</c> depth attachment alongside <c>Rgba8Unorm</c>.</summary>
    Depth24Plus = 1,
}

/// <summary>Compositing option bitflags for an offscreen <c>&lt;GpuViewport&gt;</c> render target.</summary>
[Flags]
public enum GpuViewportFlags : uint
{
    /// <summary>Standard straight-alpha top-down orientation.</summary>
    None = 0,

    /// <summary>Offscreen color texture stores premultiplied RGB values (unpremultiplied on composite).</summary>
    PremultipliedAlpha = 1u << 0,

    /// <summary>Inverts vertical sampling (<c>v0 = 1.0, v1 = 0.0</c>) for bottom-up renderers.</summary>
    FlipY = 1u << 1,

    /// <summary>
    /// Backing texture is supplied externally (e.g., Apple <c>IOSurfaceRef</c> zero-copy import or
    /// premultiplied RGBA8 upload), so <c>ResizeViewport</c> records target dimensions without
    /// pre-allocating a <c>RENDER_ATTACHMENT</c> texture.
    /// </summary>
    ExternalBacking = 1u << 2,

    /// <summary>
    /// Composites the backing texture at 1:1 physical pixels centered inside the viewport rect
    /// (cropping when the viewport is smaller than the texture and centering without stretching
    /// when larger), avoiding squeeze/zoom distortion during asynchronous resize.
    /// </summary>
    PixelCentered = 1u << 3,
}

/// <summary>Vertex attribute formats supported by custom WGSL <see cref="GpuPipelineDescriptor"/> layouts.</summary>
public enum GpuVertexFormat : uint
{
    /// <summary>Single 32-bit float (<c>f32</c>).</summary>
    Float32 = 0,

    /// <summary>Two 32-bit floats (<c>vec2&lt;f32&gt;</c>).</summary>
    Float32x2 = 1,

    /// <summary>Three 32-bit floats (<c>vec3&lt;f32&gt;</c>).</summary>
    Float32x3 = 2,

    /// <summary>Four 32-bit floats (<c>vec4&lt;f32&gt;</c>).</summary>
    Float32x4 = 3,

    /// <summary>Single 32-bit unsigned integer (<c>u32</c>).</summary>
    Uint32 = 4,

    /// <summary>Two 32-bit unsigned integers (<c>vec2&lt;u32&gt;</c>).</summary>
    Uint32x2 = 5,

    /// <summary>Four 32-bit unsigned integers (<c>vec4&lt;u32&gt;</c>).</summary>
    Uint32x4 = 6,

    /// <summary>Four unsigned normalized bytes (<c>vec4&lt;f32&gt;</c> in WGSL).</summary>
    Unorm8x4 = 7,
}

/// <summary>Primitive assembly topology for custom WGSL render pipelines.</summary>
public enum GpuPrimitiveTopology : uint
{
    /// <summary>Independent triangles (3 vertices per triangle).</summary>
    TriangleList = 0,

    /// <summary>Connected triangle strip.</summary>
    TriangleStrip = 1,

    /// <summary>Independent line segments (2 vertices per line).</summary>
    LineList = 2,

    /// <summary>Connected line strip.</summary>
    LineStrip = 3,

    /// <summary>Point sprites (1 vertex per point).</summary>
    PointList = 4,
}

/// <summary>Polygon face culling mode for custom WGSL render pipelines.</summary>
public enum GpuCullMode : uint
{
    /// <summary>Disable face culling.</summary>
    None = 0,

    /// <summary>Cull front-facing primitives.</summary>
    Front = 1,

    /// <summary>Cull back-facing primitives.</summary>
    Back = 2,
}

/// <summary>Color blending mode for custom WGSL render pipelines.</summary>
public enum GpuBlendMode : uint
{
    /// <summary>Overwrite destination pixels directly.</summary>
    Replace = 0,

    /// <summary>Straight alpha blending (<c>src_alpha</c>, <c>1 - src_alpha</c>).</summary>
    AlphaBlending = 1,

    /// <summary>Premultiplied alpha blending (<c>one</c>, <c>1 - src_alpha</c>).</summary>
    PremultipliedAlpha = 2,

    /// <summary>Additive blending (<c>src_alpha</c>, <c>one</c>).</summary>
    Additive = 3,
}

/// <summary>Depth test and write configuration for custom WGSL render pipelines.</summary>
public enum GpuDepthMode : uint
{
    /// <summary>No depth attachment (must match <see cref="GpuViewportDepthFormat.None"/>).</summary>
    None = 0,

    /// <summary><c>Depth24Plus</c> compare <c>Less</c> with depth writes enabled.</summary>
    LessWrite = 1,

    /// <summary><c>Depth24Plus</c> compare <c>LessEqual</c> with depth writes enabled.</summary>
    LessEqualWrite = 2,

    /// <summary><c>Depth24Plus</c> compare <c>Less</c> with depth writes disabled.</summary>
    LessReadOnly = 3,

    /// <summary><c>Depth24Plus</c> compare <c>Always</c> with depth writes disabled (fullscreen backgrounds inside depth viewports).</summary>
    AlwaysNoWrite = 4,
}

/// <summary>Usage bitflags for persistent GPU buffers created inside an <see cref="IGpuViewport"/>.</summary>
[Flags]
public enum GpuBufferUsage : uint
{
    /// <summary>No buffer usage flags specified.</summary>
    None = 0u,

    /// <summary>Vertex buffer (<c>VERTEX | COPY_DST</c>).</summary>
    Vertex = 1u << 0,

    /// <summary>Index buffer (<c>INDEX | COPY_DST</c>).</summary>
    Index = 1u << 1,

    /// <summary>Compute/render storage buffer (<c>STORAGE</c>).</summary>
    Storage = 1u << 2,

    /// <summary>Uniform buffer (<c>UNIFORM</c>).</summary>
    Uniform = 1u << 3,

    /// <summary>Copy source buffer (<c>COPY_SRC</c>).</summary>
    CopySrc = 1u << 4,

    /// <summary>Copy destination buffer (<c>COPY_DST</c>).</summary>
    CopyDst = 1u << 5,
}

/// <summary>Index element width for indexed GPU draw calls.</summary>
public enum GpuIndexFormat : uint
{
    /// <summary>16-bit unsigned integer indices (<c>ushort</c>).</summary>
    Uint16 = 0,

    /// <summary>32-bit unsigned integer indices (<c>uint</c>).</summary>
    Uint32 = 1,
}

/// <summary>Color attachment load operation at the start of an offscreen viewport pass.</summary>
public enum GpuLoadOp : uint
{
    /// <summary>Clear the offscreen color target to the configured clear color.</summary>
    Clear = 0,

    /// <summary>Preserve existing pixels from the previous pass.</summary>
    Load = 1,
}

/// <summary>Depth attachment load operation at the start of an offscreen viewport pass.</summary>
public enum GpuDepthLoadOp : uint
{
    /// <summary>Clear the <c>Depth24Plus</c> attachment to <c>ClearDepth</c>.</summary>
    Clear = 0,

    /// <summary>Preserve existing depth values from the previous pass.</summary>
    Load = 1,

    /// <summary>No depth attachment (color-only viewport).</summary>
    None = 2,
}

/// <summary>
/// Generation-tagged handle referencing a native offscreen <c>&lt;GpuViewport&gt;</c> target (<c>8</c> bytes, align <c>4</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct GpuViewportHandle : IEquatable<GpuViewportHandle>
{
    /// <summary>Sentinel empty handle denoting no offscreen viewport texture.</summary>
    public static readonly GpuViewportHandle None;

    /// <summary>Non-zero native slot identifier (<c>0</c> = none).</summary>
    public readonly uint Id;

    /// <summary>Monotonic generation preventing stale-handle aliasing across destroys.</summary>
    public readonly uint Generation;

    /// <summary>Creates a generation-tagged <see cref="GpuViewportHandle"/>.</summary>
    public GpuViewportHandle(uint id, uint generation)
    {
        Id = id;
        Generation = generation;
    }

    /// <summary>True when both <see cref="Id"/> and <see cref="Generation"/> are non-zero.</summary>
    public bool IsValid => Id != 0 && Generation != 0;

    /// <inheritdoc />
    public bool Equals(GpuViewportHandle other) => Id == other.Id && Generation == other.Generation;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is GpuViewportHandle other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Id, Generation);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(GpuViewportHandle left, GpuViewportHandle right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(GpuViewportHandle left, GpuViewportHandle right) => !left.Equals(right);
}

/// <summary>
/// Generation-tagged handle referencing a compiled custom WGSL render pipeline (<c>8</c> bytes, align <c>4</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct GpuPipelineHandle : IEquatable<GpuPipelineHandle>
{
    /// <summary>Sentinel empty pipeline handle.</summary>
    public static readonly GpuPipelineHandle None;

    /// <summary>Non-zero native slot identifier (<c>0</c> = none).</summary>
    public readonly uint Id;

    /// <summary>Monotonic generation tag.</summary>
    public readonly uint Generation;

    /// <summary>Creates a generation-tagged <see cref="GpuPipelineHandle"/>.</summary>
    public GpuPipelineHandle(uint id, uint generation)
    {
        Id = id;
        Generation = generation;
    }

    /// <summary>True when both <see cref="Id"/> and <see cref="Generation"/> are non-zero.</summary>
    public bool IsValid => Id != 0 && Generation != 0;

    /// <inheritdoc />
    public bool Equals(GpuPipelineHandle other) => Id == other.Id && Generation == other.Generation;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is GpuPipelineHandle other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Id, Generation);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(GpuPipelineHandle left, GpuPipelineHandle right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(GpuPipelineHandle left, GpuPipelineHandle right) => !left.Equals(right);
}

/// <summary>
/// Generation-tagged handle referencing a persistent GPU vertex or index buffer (<c>8</c> bytes, align <c>4</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct GpuBufferHandle : IEquatable<GpuBufferHandle>
{
    /// <summary>Sentinel empty buffer handle.</summary>
    public static readonly GpuBufferHandle None;

    /// <summary>Non-zero native slot identifier (<c>0</c> = none).</summary>
    public readonly uint Id;

    /// <summary>Monotonic generation tag.</summary>
    public readonly uint Generation;

    /// <summary>Creates a generation-tagged <see cref="GpuBufferHandle"/>.</summary>
    public GpuBufferHandle(uint id, uint generation)
    {
        Id = id;
        Generation = generation;
    }

    /// <summary>True when both <see cref="Id"/> and <see cref="Generation"/> are non-zero.</summary>
    public bool IsValid => Id != 0 && Generation != 0;

    /// <inheritdoc />
    public bool Equals(GpuBufferHandle other) => Id == other.Id && Generation == other.Generation;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is GpuBufferHandle other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Id, Generation);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(GpuBufferHandle left, GpuBufferHandle right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(GpuBufferHandle left, GpuBufferHandle right) => !left.Equals(right);
}

/// <summary>
/// Blittable offscreen <c>&lt;GpuViewport&gt;</c> target configuration (<c>16</c> bytes, align <c>4</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct GpuViewportOptions : IEquatable<GpuViewportOptions>
{
    /// <summary>Default color-only <c>Rgba8Unorm</c> viewport with straight alpha and top-down UVs.</summary>
    public static readonly GpuViewportOptions Default = new(GpuViewportDepthFormat.None, 1, GpuViewportFlags.None);

    /// <summary>Optional depth attachment format.</summary>
    public readonly GpuViewportDepthFormat DepthFormat;

    /// <summary>
    /// MSAA sample count: <c>1</c> (default) or <c>4</c>. A 4× viewport renders into transient multisampled
    /// color (and depth) attachments resolved into the composited texture; it cannot use
    /// <see cref="GpuViewportFlags.ExternalBacking"/> or <see cref="GpuViewportRenderContext.PreservePrevious"/>.
    /// </summary>
    public readonly uint SampleCount;

    /// <summary>Alpha and orientation compositing flags.</summary>
    public readonly GpuViewportFlags Flags;

    /// <summary>Reserved alignment padding (always <c>0</c>).</summary>
    public readonly uint Reserved;

    /// <summary>Creates a <see cref="GpuViewportOptions"/> configuration.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="sampleCount"/> is not <c>0</c>, <c>1</c> or <c>4</c>.</exception>
    public GpuViewportOptions(
        GpuViewportDepthFormat depthFormat = GpuViewportDepthFormat.None,
        uint sampleCount = 1,
        GpuViewportFlags flags = GpuViewportFlags.None)
    {
        if (sampleCount is not (0u or 1u or 4u))
        {
            throw new ArgumentOutOfRangeException(nameof(sampleCount), sampleCount, "Viewport MSAA supports only 1 (or 0 = default) and 4 samples.");
        }

        DepthFormat = depthFormat;
        SampleCount = sampleCount == 0 ? 1u : sampleCount;
        Flags = flags;
        Reserved = 0;
    }

    /// <inheritdoc />
    public bool Equals(GpuViewportOptions other) =>
        DepthFormat == other.DepthFormat &&
        SampleCount == other.SampleCount &&
        Flags == other.Flags &&
        Reserved == other.Reserved;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is GpuViewportOptions other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(DepthFormat, SampleCount, Flags);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(GpuViewportOptions left, GpuViewportOptions right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(GpuViewportOptions left, GpuViewportOptions right) => !left.Equals(right);
}

/// <summary>
/// Blittable telemetry returned by native viewport registry queries (<c>32</c> bytes, align <c>8</c>).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct GpuViewportStats
{
    /// <summary>Total resident offscreen viewport texture bytes (color + optional depth).</summary>
    public readonly ulong ResidentBytes;

    /// <summary>Configured offscreen viewport VRAM byte budget (<c>MaxViewportBytes</c>).</summary>
    public readonly ulong BudgetBytes;

    /// <summary>Number of currently registered logical viewport handles.</summary>
    public readonly uint ActiveViewportCount;

    /// <summary>Number of viewports currently backed by allocated offscreen GPU textures.</summary>
    public readonly uint AllocatedTextureCount;

    /// <summary>Number of live compiled custom WGSL render pipelines.</summary>
    public readonly uint PipelineCount;

    /// <summary>Number of live persistent GPU vertex/index buffers.</summary>
    public readonly uint BufferCount;

    /// <summary>Creates a <see cref="GpuViewportStats"/> telemetry snapshot.</summary>
    public GpuViewportStats(
        ulong residentBytes,
        ulong budgetBytes,
        uint activeViewportCount,
        uint allocatedTextureCount,
        uint pipelineCount,
        uint bufferCount)
    {
        ResidentBytes = residentBytes;
        BudgetBytes = budgetBytes;
        ActiveViewportCount = activeViewportCount;
        AllocatedTextureCount = allocatedTextureCount;
        PipelineCount = pipelineCount;
        BufferCount = bufferCount;
    }
}

/// <summary>
/// Single vertex attribute layout entry (<c>16</c> bytes, align <c>4</c>) matching <c>RaviaVertexAttrDesc</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct GpuVertexAttribute
{
    /// <summary>Attribute element format.</summary>
    public readonly GpuVertexFormat Format;

    /// <summary>Byte offset within the vertex struct.</summary>
    public readonly uint Offset;

    /// <summary>WGSL <c>@location(N)</c> index.</summary>
    public readonly uint ShaderLocation;

    /// <summary>Reserved alignment padding (always <c>0</c>).</summary>
    public readonly uint Reserved;

    /// <summary>Creates a <see cref="GpuVertexAttribute"/> descriptor.</summary>
    public GpuVertexAttribute(GpuVertexFormat format, uint offset, uint shaderLocation)
    {
        Format = format;
        Offset = offset;
        ShaderLocation = shaderLocation;
        Reserved = 0;
    }
}

/// <summary>
/// Blittable batched offscreen draw command (<c>72</c> bytes, align <c>4</c>) matching <c>RaviaGpuDrawCmd</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct GpuDrawCommand
{
    /// <summary>Compiled custom WGSL pipeline handle.</summary>
    public GpuPipelineHandle Pipeline;

    /// <summary>Optional vertex buffer handle (<see cref="GpuBufferHandle.None"/> for vertex-less procedural draws).</summary>
    public GpuBufferHandle VertexBuffer;

    /// <summary>Optional index buffer handle (<see cref="GpuBufferHandle.None"/> for non-indexed draws).</summary>
    public GpuBufferHandle IndexBuffer;

    /// <summary>Byte offset into the pass inline uniform staging buffer.</summary>
    public uint UniformOffset;

    /// <summary>Byte length of inline uniform data (<c>0</c> when pipeline has no uniform binding).</summary>
    public uint UniformLength;

    /// <summary>Vertex count (non-indexed) or index count (indexed).</summary>
    public uint VertexOrIndexCount;

    /// <summary>Instance count (must be <c>&gt;= 1</c>).</summary>
    public uint InstanceCount;

    /// <summary>First vertex or first index offset.</summary>
    public uint FirstVertexOrIndex;

    /// <summary>First instance index.</summary>
    public uint FirstInstance;

    /// <summary>Signed base vertex offset applied to indexed draws.</summary>
    public int BaseVertex;

    /// <summary>Index element width for indexed draws.</summary>
    public GpuIndexFormat IndexFormat;

    /// <summary>Optional scissor rectangle X in physical pixels.</summary>
    public uint ScissorX;

    /// <summary>Optional scissor rectangle Y in physical pixels.</summary>
    public uint ScissorY;

    /// <summary>Optional scissor rectangle width (<c>0</c> = full viewport).</summary>
    public uint ScissorWidth;

    /// <summary>Optional scissor rectangle height (<c>0</c> = full viewport).</summary>
    public uint ScissorHeight;
}

/// <summary>
/// Managed description used on the cold path to compile a custom WGSL render pipeline for <see cref="IGpuViewport"/>.
/// </summary>
public readonly struct GpuPipelineDescriptor
{
    /// <summary>WGSL shader source code.</summary>
    public string WgslSource { get; init; }

    /// <summary>Vertex shader entry point function name.</summary>
    public string VertexEntry { get; init; }

    /// <summary>Fragment shader entry point function name.</summary>
    public string FragmentEntry { get; init; }

    /// <summary>Optional vertex buffer attribute descriptions (empty for procedural vertex-less shaders).</summary>
    public ReadOnlyMemory<GpuVertexAttribute> VertexAttributes { get; init; }

    /// <summary>Vertex stride in bytes (must be a multiple of 4 when <see cref="VertexAttributes"/> is non-empty).</summary>
    public uint VertexStride { get; init; }

    /// <summary>Primitive assembly topology.</summary>
    public GpuPrimitiveTopology Topology { get; init; }

    /// <summary>Polygon face culling mode.</summary>
    public GpuCullMode CullMode { get; init; }

    /// <summary>Color target blend mode.</summary>
    public GpuBlendMode BlendMode { get; init; }

    /// <summary>Depth attachment test/write mode (must match the viewport's <see cref="GpuViewportDepthFormat"/>).</summary>
    public GpuDepthMode DepthMode { get; init; }

    /// <summary>
    /// Size in bytes of the <c>@group(0) @binding(0) var&lt;uniform&gt;</c> struct (<c>0</c> = no uniform binding;
    /// max <c>16,384</c> bytes under portable <c>wgpu</c> downlevel limits).
    /// </summary>
    public uint UniformSizeBytes { get; init; }

    /// <summary>
    /// MSAA sample count of the target viewports (<c>1</c> or <c>4</c>). <c>0</c> (default) means "match the
    /// viewport" when created through <see cref="GpuViewportRenderContext.CreatePipeline"/>, and <c>1</c> when
    /// created directly on an <see cref="IGpuViewportBackend"/>. A pipeline only draws into viewports
    /// with the same sample count.
    /// </summary>
    public uint SampleCount { get; init; }

    /// <summary>Creates a fullscreen / vertex-less WGSL pipeline descriptor.</summary>
    public static GpuPipelineDescriptor Fullscreen(
        string wgslSource,
        string vertexEntry = "vs_main",
        string fragmentEntry = "fs_main",
        uint uniformSizeBytes = 0,
        GpuBlendMode blendMode = GpuBlendMode.Replace,
        GpuDepthMode depthMode = GpuDepthMode.None) =>
        new()
        {
            WgslSource = wgslSource,
            VertexEntry = vertexEntry,
            FragmentEntry = fragmentEntry,
            Topology = GpuPrimitiveTopology.TriangleList,
            CullMode = GpuCullMode.None,
            BlendMode = blendMode,
            DepthMode = depthMode,
            UniformSizeBytes = uniformSizeBytes,
        };

    /// <summary>Creates a fullscreen / vertex-less WGSL pipeline descriptor sized to <typeparamref name="TUniform"/>.</summary>
    public static GpuPipelineDescriptor Fullscreen<TUniform>(
        string wgslSource,
        string vertexEntry = "vs_main",
        string fragmentEntry = "fs_main",
        GpuBlendMode blendMode = GpuBlendMode.Replace,
        GpuDepthMode depthMode = GpuDepthMode.None)
        where TUniform : unmanaged =>
        Fullscreen(
            wgslSource,
            vertexEntry,
            fragmentEntry,
            (uint)Unsafe.SizeOf<TUniform>(),
            blendMode,
            depthMode);

    /// <summary>Creates a vertex-buffer mesh WGSL pipeline descriptor.</summary>
    public static GpuPipelineDescriptor Mesh(
        string wgslSource,
        ReadOnlyMemory<GpuVertexAttribute> vertexAttributes,
        uint vertexStride,
        string vertexEntry = "vs_main",
        string fragmentEntry = "fs_main",
        uint uniformSizeBytes = 0,
        GpuPrimitiveTopology topology = GpuPrimitiveTopology.TriangleList,
        GpuCullMode cullMode = GpuCullMode.None,
        GpuBlendMode blendMode = GpuBlendMode.AlphaBlending,
        GpuDepthMode depthMode = GpuDepthMode.None) =>
        new()
        {
            WgslSource = wgslSource,
            VertexEntry = vertexEntry,
            FragmentEntry = fragmentEntry,
            VertexAttributes = vertexAttributes,
            VertexStride = vertexStride,
            Topology = topology,
            CullMode = cullMode,
            BlendMode = blendMode,
            DepthMode = depthMode,
            UniformSizeBytes = uniformSizeBytes,
        };
}

/// <summary>Built-in native viewport producer kinds (<c>ravia_native</c> <c>PRODUCER_KIND_*</c>).</summary>
public enum GpuNativeProducerKind : uint
{
    /// <summary>Detaches any native producer from the viewport.</summary>
    None = 0,

    /// <summary>Built-in producer clearing color (and depth) to <see cref="GpuNativeProducerArgs.ClearR"/>..A.</summary>
    Clear = 1,

    /// <summary>Ravia.Three renderer referenced by <see cref="GpuNativeProducerArgs.Handle"/> (native <c>three</c> builds only).</summary>
    Three = 2,
}

/// <summary>
/// Blittable arguments for attaching a native viewport producer (<c>32</c> bytes, align <c>8</c>) matching
/// <c>ravia_native::abi_viewport::RaviaNativeProducerArgs</c>.
/// </summary>
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public readonly struct GpuNativeProducerArgs
{
    /// <summary>Linear red clear component used by <see cref="GpuNativeProducerKind.Clear"/>.</summary>
    public readonly float ClearR;

    /// <summary>Linear green clear component used by <see cref="GpuNativeProducerKind.Clear"/>.</summary>
    public readonly float ClearG;

    /// <summary>Linear blue clear component used by <see cref="GpuNativeProducerKind.Clear"/>.</summary>
    public readonly float ClearB;

    /// <summary>Linear alpha clear component used by <see cref="GpuNativeProducerKind.Clear"/>.</summary>
    public readonly float ClearA;

    /// <summary>Opaque native renderer handle for <see cref="GpuNativeProducerKind.Three"/> (otherwise <c>0</c>).</summary>
    public readonly ulong Handle;

    /// <summary>Reserved flags (always <c>0</c>).</summary>
    public readonly uint Flags;

    /// <summary>Reserved alignment padding (always <c>0</c>).</summary>
    public readonly uint Reserved;

    private GpuNativeProducerArgs(float r, float g, float b, float a, ulong handle)
    {
        ClearR = r;
        ClearG = g;
        ClearB = b;
        ClearA = a;
        Handle = handle;
        Flags = 0;
        Reserved = 0;
    }

    /// <summary>Arguments for <see cref="GpuNativeProducerKind.Clear"/> with a linear RGBA clear color.</summary>
    public static GpuNativeProducerArgs FromClear(float r, float g, float b, float a) => new(r, g, b, a, 0);

    /// <summary>Arguments for a handle-based producer such as <see cref="GpuNativeProducerKind.Three"/>.</summary>
    public static GpuNativeProducerArgs FromHandle(nint handle) => new(0f, 0f, 0f, 0f, (ulong)handle);
}

/// <summary>
/// Generation-tagged handle referencing a compiled custom WGSL compute pipeline (<c>8</c> bytes, align <c>4</c>)
/// matching <c>ravia_native::abi_viewport::RaviaGpuComputePipelineHandle</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct GpuComputePipelineHandle : IEquatable<GpuComputePipelineHandle>
{
    /// <summary>Sentinel empty compute pipeline handle.</summary>
    public static readonly GpuComputePipelineHandle None;

    /// <summary>Non-zero native slot identifier (<c>0</c> = none).</summary>
    public readonly uint Id;

    /// <summary>Monotonic generation tag.</summary>
    public readonly uint Generation;

    /// <summary>Creates a generation-tagged <see cref="GpuComputePipelineHandle"/>.</summary>
    public GpuComputePipelineHandle(uint id, uint generation)
    {
        Id = id;
        Generation = generation;
    }

    /// <summary>True when both <see cref="Id"/> and <see cref="Generation"/> are non-zero.</summary>
    public bool IsValid => Id != 0 && Generation != 0;

    /// <inheritdoc />
    public bool Equals(GpuComputePipelineHandle other) => Id == other.Id && Generation == other.Generation;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is GpuComputePipelineHandle other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Id, Generation);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(GpuComputePipelineHandle left, GpuComputePipelineHandle right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(GpuComputePipelineHandle left, GpuComputePipelineHandle right) => !left.Equals(right);
}

/// <summary>
/// Managed cold-path descriptor used to compile a custom WGSL compute pipeline for <see cref="IGpuViewport"/>.
/// </summary>
/// <remarks>
/// Fixed <c>@group(0)</c> bind-group convention:
/// <list type="bullet">
///   <item><description><c>@binding(0)</c>: optional <c>var&lt;uniform&gt;</c> present when <see cref="UniformSizeBytes"/> &gt; 0.</description></item>
///   <item><description><c>@binding(1..=StorageBufferCount)</c>: storage buffers (<c>0..=4</c>), where bit <c>i</c> of <see cref="StorageBufferReadOnlyMask"/> marks binding <c>i + 1</c> as <c>read</c> (<c>1</c>) vs. <c>read_write</c> (<c>0</c>).</description></item>
/// </list>
/// </remarks>
public readonly struct GpuComputePipelineDescriptor
{
    /// <summary>Maximum number of storage buffers supported per compute dispatch (<c>4</c>).</summary>
    public const uint MaxStorageBuffers = 4u;

    /// <summary>Valid bitmask for <see cref="StorageBufferReadOnlyMask"/> (<c>0x0F</c>).</summary>
    public const uint ValidReadOnlyMask = 0x0Fu;

    /// <summary>WGSL compute shader source code.</summary>
    public string WgslSource { get; init; }

    /// <summary>Compute shader entry point function name (defaults to <c>"cs_main"</c>).</summary>
    public string EntryPoint { get; init; }

    /// <summary>Number of storage buffers bound at <c>@group(0) @binding(1..=N)</c> (<c>0..=4</c>).</summary>
    public uint StorageBufferCount { get; init; }

    /// <summary>
    /// Bitmask marking read-only storage buffers: bit <c>i</c> (<c>0..3</c>) corresponds to storage slot <c>i</c>
    /// (<c>@binding(i + 1)</c>). Valid mask <c>0x0F</c>.
    /// </summary>
    public uint StorageBufferReadOnlyMask { get; init; }

    /// <summary>
    /// Size in bytes of the optional <c>@group(0) @binding(0) var&lt;uniform&gt;</c> struct (<c>0</c> = no uniform binding;
    /// max <c>16,384</c> bytes under portable <c>wgpu</c> downlevel limits).
    /// </summary>
    public uint UniformSizeBytes { get; init; }

    /// <summary>Creates a custom WGSL compute pipeline descriptor.</summary>
    public static GpuComputePipelineDescriptor Create(
        string wgslSource,
        string entryPoint = "cs_main",
        uint storageBufferCount = 0,
        uint storageBufferReadOnlyMask = 0,
        uint uniformSizeBytes = 0) =>
        new()
        {
            WgslSource = wgslSource,
            EntryPoint = entryPoint,
            StorageBufferCount = storageBufferCount,
            StorageBufferReadOnlyMask = storageBufferReadOnlyMask,
            UniformSizeBytes = uniformSizeBytes,
        };

    /// <summary>Creates a custom WGSL compute pipeline descriptor with uniform size derived from <typeparamref name="TUniform"/>.</summary>
    public static GpuComputePipelineDescriptor Create<TUniform>(
        string wgslSource,
        string entryPoint = "cs_main",
        uint storageBufferCount = 0,
        uint storageBufferReadOnlyMask = 0)
        where TUniform : unmanaged =>
        Create(
            wgslSource,
            entryPoint,
            storageBufferCount,
            storageBufferReadOnlyMask,
            (uint)Unsafe.SizeOf<TUniform>());
}

/// <summary>
/// Blittable compute dispatch command (<c>64</c> bytes, align <c>4</c>) matching
/// <c>ravia_native::abi_viewport::RaviaGpuComputeDispatchCmd</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct GpuComputeDispatchCommand
{
    /// <summary>Compiled custom WGSL compute pipeline handle.</summary>
    public GpuComputePipelineHandle Pipeline;

    /// <summary>Storage buffer slot 0 (<c>@group(0) @binding(1)</c>).</summary>
    public GpuBufferHandle StorageBuffer0;

    /// <summary>Storage buffer slot 1 (<c>@group(0) @binding(2)</c>).</summary>
    public GpuBufferHandle StorageBuffer1;

    /// <summary>Storage buffer slot 2 (<c>@group(0) @binding(3)</c>).</summary>
    public GpuBufferHandle StorageBuffer2;

    /// <summary>Storage buffer slot 3 (<c>@group(0) @binding(4)</c>).</summary>
    public GpuBufferHandle StorageBuffer3;

    /// <summary>Number of active storage buffers bound (<c>0..=4</c>).</summary>
    public uint StorageBufferCount;

    /// <summary>Byte offset into the inline uniform slice (<c>0</c> when forwarded directly to a backend).</summary>
    public uint UniformOffset;

    /// <summary>Byte length of inline uniform data (<c>0</c> when pipeline has no uniform binding).</summary>
    public uint UniformLength;

    /// <summary>Number of compute workgroups to dispatch along X.</summary>
    public uint WorkgroupsX;

    /// <summary>Number of compute workgroups to dispatch along Y.</summary>
    public uint WorkgroupsY;

    /// <summary>Number of compute workgroups to dispatch along Z.</summary>
    public uint WorkgroupsZ;
}
