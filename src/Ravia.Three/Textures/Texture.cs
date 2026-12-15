// Ported from three.js r186 (src/textures/Texture.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape (plan m10b F2b D7): r186 names and defaults. Mapping, wrapping, filter, format and type are ints with
// the three.js values (ThreeConstants); ColorSpace is the Ravia enum. Like three.js, changing a property does not
// bump Version: set NeedsUpdate after sampler or pixel changes (Offset/Repeat/Rotation/Center reach the GPU every
// frame through Matrix). Not ported: isTexture, setValues (use object initializers), toJSON, updateRanges,
// onUpdate, renderTarget/isRenderTargetTexture/isArrayTexture, normalized,
// depth. userData is copied by reference (three.js deep-clones it through JSON). Dispose queues a texture release in
// every renderer that uploaded it (the three.js 'dispose' event the renderer listens to) and does not free the
// shared TextureSource.

namespace Ravia.Three;

/// <summary>
/// A texture applied to a material (three.js <c>Texture</c>): sampling state, UV transform and a shared
/// <see cref="TextureSource"/> holding the pixels. Load images with the texture loader or build pixel data with
/// <see cref="DataTexture"/>.
/// </summary>
/// <remarks>Not thread-safe: create and mutate textures on the UI thread, like the rest of the scene graph.</remarks>
public partial class Texture
{
    private static int s_nextId = -1;

    private string? _uuid;
    private Vector2 _offset;
    private Vector2 _repeat = new(1, 1);
    private Vector2 _center;
    private Matrix3 _matrix = Matrix3.Identity;

    /// <summary>Creates a texture without an image, with the r186 defaults.</summary>
    public Texture()
        : this(null)
    {
    }

    /// <summary>Creates a texture (three.js <c>new Texture(image, mapping, wrapS, wrapT, magFilter, minFilter, format, type, anisotropy, colorSpace)</c>).</summary>
    /// <param name="image">The image (<see langword="null"/> until loaded).</param>
    /// <param name="mapping">How the image is applied; <see langword="null"/> uses <see cref="DefaultMapping"/>.</param>
    /// <param name="wrapS">Horizontal wrapping (default <see cref="ThreeConstants.ClampToEdgeWrapping"/>).</param>
    /// <param name="wrapT">Vertical wrapping (default <see cref="ThreeConstants.ClampToEdgeWrapping"/>).</param>
    /// <param name="magFilter">Magnification filter (default <see cref="ThreeConstants.LinearFilter"/>).</param>
    /// <param name="minFilter">Minification filter (default <see cref="ThreeConstants.LinearMipmapLinearFilter"/>).</param>
    /// <param name="format">Texel format (default <see cref="ThreeConstants.RGBAFormat"/>).</param>
    /// <param name="type">Texel component type (default <see cref="ThreeConstants.UnsignedByteType"/>).</param>
    /// <param name="anisotropy">Anisotropic filtering samples; <see langword="null"/> uses <see cref="DefaultAnisotropy"/>.</param>
    /// <param name="colorSpace">Colour space of the texels (default <see cref="ColorSpace.NoColorSpace"/>).</param>
    public Texture(
        TextureImage? image,
        int? mapping = null,
        int wrapS = ThreeConstants.ClampToEdgeWrapping,
        int wrapT = ThreeConstants.ClampToEdgeWrapping,
        int magFilter = ThreeConstants.LinearFilter,
        int minFilter = ThreeConstants.LinearMipmapLinearFilter,
        int format = ThreeConstants.RGBAFormat,
        int type = ThreeConstants.UnsignedByteType,
        int? anisotropy = null,
        ColorSpace colorSpace = ColorSpace.NoColorSpace)
    {
        Id = Interlocked.Increment(ref s_nextId);
        Source = new TextureSource(image);
        Mapping = mapping ?? DefaultMapping;
        WrapS = wrapS;
        WrapT = wrapT;
        MagFilter = magFilter;
        MinFilter = minFilter;
        Anisotropy = anisotropy ?? DefaultAnisotropy;
        Format = format;
        Type = type;
        ColorSpace = colorSpace;
    }

    /// <summary>The mapping new textures get when none is passed (three.js <c>Texture.DEFAULT_MAPPING</c>, <see cref="ThreeConstants.UVMapping"/>).</summary>
    public static int DefaultMapping { get; set; } = ThreeConstants.UVMapping;

    /// <summary>The anisotropy new textures get when none is passed (three.js <c>Texture.DEFAULT_ANISOTROPY</c>, 1).</summary>
    public static int DefaultAnisotropy { get; set; } = 1;

    /// <summary>The ID of the texture (a process-wide counter, like three.js).</summary>
    public int Id { get; }

    /// <summary>The UUID of the texture (generated on first access; setup-time, allocates).</summary>
    public string Uuid
    {
        get => _uuid ??= MathUtils.GenerateUUID();
        set => _uuid = value;
    }

    /// <summary>The name of the texture.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The source holding the pixels, shared with copies and clones of this texture.</summary>
    public TextureSource Source { get; set; }

    /// <summary>The image of <see cref="Source"/> (three.js <c>image</c>; setting it replaces the source's data).</summary>
    public TextureImage? Image
    {
        get => Source.Data;
        set => Source.Data = value;
    }

    /// <summary>Width of the image in texels (0 without an image).</summary>
    public int Width => Source.Data?.Width ?? 0;

    /// <summary>Height of the image in texels (0 without an image).</summary>
    public int Height => Source.Data?.Height ?? 0;

    /// <summary>
    /// User-supplied mipmaps (three.js <c>mipmaps</c>). Stored only: the renderer generates its own mip chain when
    /// <see cref="GenerateMipmaps"/> is set (plan m10b F2b non-goal).
    /// </summary>
    public List<TextureImage> Mipmaps { get; set; } = [];

    /// <summary>How the image is applied (default <see cref="ThreeConstants.UVMapping"/>).</summary>
    public int Mapping { get; set; }

    /// <summary>The UV set the texture reads: 0 = <c>uv</c> (default), 1 = <c>uv1</c>.</summary>
    public int Channel { get; set; }

    /// <summary>Horizontal (U) wrapping (default <see cref="ThreeConstants.ClampToEdgeWrapping"/>). Set <see cref="NeedsUpdate"/> after changing it.</summary>
    public int WrapS { get; set; }

    /// <summary>Vertical (V) wrapping (default <see cref="ThreeConstants.ClampToEdgeWrapping"/>). Set <see cref="NeedsUpdate"/> after changing it.</summary>
    public int WrapT { get; set; }

    /// <summary>Magnification filter (default <see cref="ThreeConstants.LinearFilter"/>). Set <see cref="NeedsUpdate"/> after changing it.</summary>
    public int MagFilter { get; set; }

    /// <summary>Minification filter (default <see cref="ThreeConstants.LinearMipmapLinearFilter"/>). Set <see cref="NeedsUpdate"/> after changing it.</summary>
    public int MinFilter { get; set; }

    /// <summary>
    /// Anisotropic filtering samples (default 1). The renderer clamps it to 16, and to 1 unless all filters are linear
    /// (WebGPU rule). Set <see cref="NeedsUpdate"/> after changing it.
    /// </summary>
    public int Anisotropy { get; set; }

    /// <summary>Texel format (default <see cref="ThreeConstants.RGBAFormat"/>).</summary>
    public int Format { get; set; }

    /// <summary>The GPU internal format name (three.js <c>internalFormat</c>; stored only, default <see langword="null"/>).</summary>
    public string? InternalFormat { get; set; }

    /// <summary>Texel component type (default <see cref="ThreeConstants.UnsignedByteType"/>).</summary>
    public int Type { get; set; }

    /// <summary>UV offset (default (0, 0)), applied through <see cref="Matrix"/>. Returned by reference.</summary>
    public ref Vector2 Offset => ref _offset;

    /// <summary>UV repeat (default (1, 1)), applied through <see cref="Matrix"/>. Returned by reference.</summary>
    public ref Vector2 Repeat => ref _repeat;

    /// <summary>Centre of <see cref="Rotation"/> in UV space (default (0, 0), the lower-left corner). Returned by reference.</summary>
    public ref Vector2 Center => ref _center;

    /// <summary>Rotation of the UVs around <see cref="Center"/>, in radians, counter-clockwise (default 0).</summary>
    public float Rotation { get; set; }

    /// <summary>
    /// Whether <see cref="Matrix"/> is recomputed from <see cref="Offset"/>, <see cref="Repeat"/>,
    /// <see cref="Rotation"/> and <see cref="Center"/> before rendering (default <see langword="true"/>). Set it to
    /// <see langword="false"/> to supply <see cref="Matrix"/> directly (affine matrices only).
    /// </summary>
    public bool MatrixAutoUpdate { get; set; } = true;

    /// <summary>The UV transform matrix (default identity). Returned by reference.</summary>
    public ref Matrix3 Matrix => ref _matrix;

    /// <summary>Whether a mip chain is generated (default <see langword="true"/>; <see langword="false"/> for <see cref="DataTexture"/>).</summary>
    public bool GenerateMipmaps { get; set; } = true;

    /// <summary>Whether the colour channels are premultiplied by alpha on upload (default <see langword="false"/>).</summary>
    public bool PremultiplyAlpha { get; set; }

    /// <summary>Whether the image is flipped vertically on upload (default <see langword="true"/>; <see langword="false"/> for <see cref="DataTexture"/>).</summary>
    public bool FlipY { get; set; } = true;

    /// <summary>Row alignment of the pixel data: 1, 2, 4 (default) or 8 (stored only; <see cref="DataTexture"/> defaults to 1).</summary>
    public int UnpackAlignment { get; set; } = 4;

    /// <summary>
    /// Colour space of the texels (default <see cref="ColorSpace.NoColorSpace"/>). Colour maps (map, emissive, sheen
    /// colour, specular colour, matcap) should use <see cref="ColorSpace.SRGB"/>. Set <see cref="NeedsUpdate"/> after changing it.
    /// </summary>
    public ColorSpace ColorSpace { get; set; }

    /// <summary>Custom user data (setup-time; copied by reference).</summary>
    public object? UserData { get; set; }

    /// <summary>Counts how many times <see cref="NeedsUpdate"/> was set to <see langword="true"/> (default 0).</summary>
    public int Version { get; private set; }

    /// <summary>
    /// Setting this to <see langword="true"/> increments <see cref="Version"/> and the <see cref="Source"/> version, so
    /// renderers re-send the texture (sampler state only, or the pixels when they changed).
    /// </summary>
    public bool NeedsUpdate
    {
        set
        {
            if (value)
            {
                Version++;
                Source.NeedsUpdate = true;
                if (this is CanvasTexture or VideoTexture) WakeConsumers();
            }
        }
    }

    /// <summary>Revision of explicit environment filtering requests.</summary>
    public int PMREMVersion { get; private set; }

    /// <summary>Requests a fresh environment filter pass on the next render. Set on the UI thread.</summary>
    public bool NeedsPMREMUpdate
    {
        set
        {
            if (!value) return;
            PMREMVersion++;
            WakeConsumers();
        }
    }

    private void WakeConsumers()
    {
        for (RendererSlot? slot = RendererSlots; slot is not null; slot = slot.Next)
            slot.Owner.RequestRedraw();
    }

    /// <summary>Whether <see cref="Dispose"/> has been called.</summary>
    public bool IsDisposed { get; private set; }

    /// <summary>Renderer bindings of this texture: one slot per renderer that uploaded it (filled by the renderer).</summary>
    internal RendererSlot? RendererSlots { get; set; }

    /// <summary>Copies the properties of <paramref name="source"/> into this texture; the <see cref="Source"/> is shared.</summary>
    public virtual Texture Copy(Texture source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Name = source.Name;
        Source = source.Source;
        Mipmaps = [.. source.Mipmaps];
        Mapping = source.Mapping;
        Channel = source.Channel;
        WrapS = source.WrapS;
        WrapT = source.WrapT;
        MagFilter = source.MagFilter;
        MinFilter = source.MinFilter;
        Anisotropy = source.Anisotropy;
        Format = source.Format;
        InternalFormat = source.InternalFormat;
        Type = source.Type;
        _offset = source._offset;
        _repeat = source._repeat;
        _center = source._center;
        Rotation = source.Rotation;
        MatrixAutoUpdate = source.MatrixAutoUpdate;
        _matrix = source._matrix;
        GenerateMipmaps = source.GenerateMipmaps;
        PremultiplyAlpha = source.PremultiplyAlpha;
        FlipY = source.FlipY;
        UnpackAlignment = source.UnpackAlignment;
        ColorSpace = source.ColorSpace;
        UserData = source.UserData;
        NeedsUpdate = true;
        return this;
    }

    /// <summary>Returns a new texture with the same properties, sharing the <see cref="Source"/> (setup-time, allocates).</summary>
    public virtual Texture Clone() => new Texture().Copy(this);

    /// <summary>
    /// Frees the texture's GPU resources: sets <see cref="IsDisposed"/> and queues its release in every renderer that
    /// uploaded it (applied at that renderer's next <c>Render</c>), like the three.js <c>'dispose'</c> event. The
    /// shared <see cref="Source"/> is kept; rendering the texture again re-uploads it.
    /// </summary>
    public virtual void Dispose()
    {
        IsDisposed = true;
        RendererSlots = RendererSlot.ReleaseChain(RendererSlots, Interop.ThreeAbi.ReleaseTexture);
    }
}
