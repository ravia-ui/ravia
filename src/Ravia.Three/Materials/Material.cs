// Ported from three.js r186 (src/materials/Material.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape (plan A14): CPU-side properties only; rendering arrives in F1b. Benign deviation: setting a property
// that changes the render pipeline (Side, Transparent, Blending, DepthTest, DepthWrite, DepthFunc, ColorWrite,
// VertexColors, AlphaTest crossing zero, and Wireframe/FlatShading/DepthPacking on subclasses) to a different
// value bumps Version automatically; three.js needs a manual needsUpdate = true for most of them.
// Not ported: isMaterial, setValues (C# object initializers replace it), toJSON, onBeforeRender/onBeforeCompile/
// customProgramCacheKey, the blend factor/equation/color, stencil, clipping-plane, shadowSide, precision, alphaHash
// and allowOverride properties (later milestones), EventDispatcher ('dispose' arrives in F1b). userData is copied
// by reference (three.js deep-clones it through JSON).

namespace Ravia.Three;

/// <summary>
/// Abstract-in-spirit base class for materials (three.js <c>Material</c>): properties shared by every material type.
/// </summary>
public class Material
{
    private static int s_nextId = -1;

    private string? _uuid;
    private Side _side = Side.Front;
    private bool _transparent;
    private bool _vertexColors;
    private Blending _blending = Blending.NormalBlending;
    private bool _depthTest = true;
    private bool _depthWrite = true;
    private DepthFunc _depthFunc = DepthFunc.LessEqual;
    private bool _colorWrite = true;
    private float _alphaTest;

    /// <summary>Constructs a material with the r186 defaults.</summary>
    public Material() => Id = Interlocked.Increment(ref s_nextId);

    /// <summary>The ID of the material (a process-wide counter, like three.js).</summary>
    public int Id { get; }

    /// <summary>The UUID of the material (generated on first access; setup-time, allocates).</summary>
    public string Uuid
    {
        get => _uuid ??= MathUtils.GenerateUUID();
        set => _uuid = value;
    }

    /// <summary>The name of the material.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The type of the material (three.js <c>type</c>, e.g. <c>"MeshBasicMaterial"</c>).</summary>
    public virtual string Type => "Material";

    /// <summary>Which side of faces is rendered (default <see cref="Side.Front"/>). Bumps <see cref="Version"/> on change.</summary>
    public Side Side
    {
        get => _side;
        set => SetPipelineKey(ref _side, value);
    }

    /// <summary>Whether the material is transparent (rendered after opaque objects). Bumps <see cref="Version"/> on change.</summary>
    public bool Transparent
    {
        get => _transparent;
        set => SetPipelineKey(ref _transparent, value);
    }

    /// <summary>Whether vertex colors are used. Bumps <see cref="Version"/> on change.</summary>
    public bool VertexColors
    {
        get => _vertexColors;
        set => SetPipelineKey(ref _vertexColors, value);
    }

    /// <summary>The opacity in [0, 1] (default 1); effective when <see cref="Transparent"/> is set.</summary>
    public float Opacity { get; set; } = 1;

    /// <summary>
    /// Fragments with an alpha below this value are discarded (default 0). Crossing zero bumps <see cref="Version"/>,
    /// like three.js.
    /// </summary>
    public float AlphaTest
    {
        get => _alphaTest;
        set
        {
            if (_alphaTest > 0 != value > 0)
            {
                Version++;
            }

            _alphaTest = value;
        }
    }

    /// <summary>The blending mode (default <see cref="Blending.NormalBlending"/>). Bumps <see cref="Version"/> on change.</summary>
    public Blending Blending
    {
        get => _blending;
        set => SetPipelineKey(ref _blending, value);
    }

    /// <summary>Whether depth testing is enabled (default <see langword="true"/>). Bumps <see cref="Version"/> on change.</summary>
    public bool DepthTest
    {
        get => _depthTest;
        set => SetPipelineKey(ref _depthTest, value);
    }

    /// <summary>Whether rendering writes to the depth buffer (default <see langword="true"/>). Bumps <see cref="Version"/> on change.</summary>
    public bool DepthWrite
    {
        get => _depthWrite;
        set => SetPipelineKey(ref _depthWrite, value);
    }

    /// <summary>The depth comparison function (default <see cref="DepthFunc.LessEqual"/>). Bumps <see cref="Version"/> on change.</summary>
    public DepthFunc DepthFunc
    {
        get => _depthFunc;
        set => SetPipelineKey(ref _depthFunc, value);
    }

    /// <summary>Whether color is written (default <see langword="true"/>). Bumps <see cref="Version"/> on change.</summary>
    public bool ColorWrite
    {
        get => _colorWrite;
        set => SetPipelineKey(ref _colorWrite, value);
    }

    /// <summary>Whether polygon offset is used (default <see langword="false"/>).</summary>
    public bool PolygonOffset { get; set; }

    /// <summary>The polygon offset factor (default 0).</summary>
    public float PolygonOffsetFactor { get; set; }

    /// <summary>The polygon offset units (default 0).</summary>
    public float PolygonOffsetUnits { get; set; }

    /// <summary>Whether dithering is applied to the color to remove banding (default <see langword="false"/>).</summary>
    public bool Dithering { get; set; }

    /// <summary>Whether alpha to coverage is used with MSAA (default <see langword="false"/>).</summary>
    public bool AlphaToCoverage { get; set; }

    /// <summary>Whether the output color is premultiplied by alpha (default <see langword="false"/>).</summary>
    public bool PremultipliedAlpha { get; set; }

    /// <summary>Whether double-sided transparent objects render in a single pass (default <see langword="false"/>).</summary>
    public bool ForceSinglePass { get; set; }

    /// <summary>Whether the material is rendered (default <see langword="true"/>).</summary>
    public bool Visible { get; set; } = true;

    /// <summary>Whether the material is tone mapped by the renderer (default <see langword="true"/>).</summary>
    public bool ToneMapped { get; set; } = true;

    /// <summary>Custom user data (setup-time; copied by reference).</summary>
    public object? UserData { get; set; }

    /// <summary>
    /// Starts at 0 and counts how many times <see cref="NeedsUpdate"/> was set to <see langword="true"/> (plus automatic
    /// bumps from pipeline-key properties).
    /// </summary>
    public int Version { get; private set; }

    /// <summary>Setting this to <see langword="true"/> increments <see cref="Version"/> (the material must be recompiled).</summary>
    public bool NeedsUpdate
    {
        set
        {
            if (value)
            {
                Version++;
            }
        }
    }

    /// <summary>Whether <see cref="Dispose"/> has been called.</summary>
    public bool IsDisposed { get; private set; }

    /// <summary>Copies the properties of <paramref name="source"/> into this material.</summary>
    public virtual Material Copy(Material source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Name = source.Name;
        Blending = source.Blending;
        Side = source.Side;
        VertexColors = source.VertexColors;
        Opacity = source.Opacity;
        Transparent = source.Transparent;
        DepthFunc = source.DepthFunc;
        DepthTest = source.DepthTest;
        DepthWrite = source.DepthWrite;
        ColorWrite = source.ColorWrite;
        PolygonOffset = source.PolygonOffset;
        PolygonOffsetFactor = source.PolygonOffsetFactor;
        PolygonOffsetUnits = source.PolygonOffsetUnits;
        Dithering = source.Dithering;
        AlphaTest = source.AlphaTest;
        AlphaToCoverage = source.AlphaToCoverage;
        PremultipliedAlpha = source.PremultipliedAlpha;
        ForceSinglePass = source.ForceSinglePass;
        Visible = source.Visible;
        ToneMapped = source.ToneMapped;
        UserData = source.UserData;
        return this;
    }

    /// <summary>Returns a new material with the same properties (setup-time, allocates).</summary>
    public virtual Material Clone() => new Material().Copy(this);

    /// <summary>Renderer bindings of this material (plan A19): one slot per <see cref="WebGPURenderer"/> that drew it.</summary>
    internal RendererSlot? RendererSlots { get; set; }

    /// <summary>
    /// Frees the material: sets <see cref="IsDisposed"/> and queues the release of its render state in every renderer
    /// that used it (applied at that renderer's next <c>Render</c>). Rendering it again re-sends it, like three.js.
    /// Its maps are not disposed (r186 <c>Material.dispose</c>): textures may be shared, dispose them yourself.
    /// </summary>
    public virtual void Dispose()
    {
        IsDisposed = true;
        RendererSlots = RendererSlot.ReleaseChain(RendererSlots, Interop.ThreeAbi.ReleaseMaterial);
    }

    /// <summary>
    /// Assigns a map (plan m10b F2b): the texture is held by reference, never disposed by the material, and
    /// <see cref="Version"/> is bumped only when the map appears or disappears (map presence is part of the pipeline
    /// key; swapping one texture for another reaches the GPU through the per-frame material maps record).
    /// </summary>
    private protected void SetMap(ref Texture? field, Texture? value)
    {
        if (field is null != value is null)
        {
            Version++;
        }

        field = value;
    }

    /// <summary>Assigns a pipeline-key field and bumps <see cref="Version"/> when the value changes.</summary>
    private protected void SetPipelineKey<T>(ref T field, T value)
        where T : struct
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            Version++;
        }
    }
}
