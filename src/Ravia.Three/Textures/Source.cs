// Ported from three.js r186 (src/textures/TextureSource.js; Source.js is its deprecated alias), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// r186 renamed Source to TextureSource (the old name warns, @deprecated r186), so Ravia ports the new name only.
// The JavaScript `data` (an HTMLImageElement, ImageBitmap or `{ data, width, height }`) is a TextureImage. Not ported:
// isTextureSource, toJSON/serializeImage, video/VideoFrame sizes. Ravia additions (internal, plan m10b F2b D9/D10):
// the load state machine, the originating ImageSource and the decoded-image handle slot the loader fills.

using System.Runtime.InteropServices;
using Ravia.Three.Interop;

namespace Ravia.Three;

/// <summary>
/// The pixel data of a texture, shared by every <see cref="Texture"/> that uses it (three.js <c>TextureSource</c>):
/// <see cref="Texture.Copy"/> and <see cref="Texture.Clone"/> share the source instead of copying pixels.
/// </summary>
public class TextureSource
{
    private static int s_nextId = -1;

    private string? _uuid;

    /// <summary>Creates a source holding <paramref name="data"/> (three.js <c>new TextureSource(data)</c>).</summary>
    public TextureSource(TextureImage? data = null)
    {
        Id = Interlocked.Increment(ref s_nextId);
        Data = data;
        LoadState = data is null ? TextureLoadState.Unloaded : TextureLoadState.Ready;
    }

    /// <summary>The ID of the source (a process-wide counter, like three.js).</summary>
    public int Id { get; }

    /// <summary>The UUID of the source (generated on first access; setup-time, allocates).</summary>
    public string Uuid
    {
        get => _uuid ??= MathUtils.GenerateUUID();
        set => _uuid = value;
    }

    /// <summary>The image of the source (three.js <c>data</c>); <see langword="null"/> until an image is assigned or loaded.</summary>
    public TextureImage? Data { get; set; }

    /// <summary>Whether the data is ready to be used (default <see langword="true"/>, as three.js).</summary>
    public bool DataReady { get; set; } = true;

    /// <summary>Counts how many times <see cref="NeedsUpdate"/> was set to <see langword="true"/> (default 0).</summary>
    public int Version { get; private set; }

    /// <summary>Setting this to <see langword="true"/> increments <see cref="Version"/> (the pixels must be re-uploaded).</summary>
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

    /// <summary>
    /// Width, height and depth of <see cref="Data"/> (three.js <c>getSize</c>): <c>(0, 0, 0)</c> without data. The
    /// depth is always 0 (array and 3D textures are not supported).
    /// </summary>
    public Vector3 GetSize() => Data is { } d ? new Vector3(d.Width, d.Height, 0) : default;

    /// <summary>
    /// Load state of the pixels (plan m10b F2b D9/D10). <see cref="TextureLoadState.Ready"/> for sources created with
    /// data (<see cref="DataTexture"/>, user images); the texture loader drives the other states.
    /// </summary>
    internal TextureLoadState LoadState { get; set; }

    /// <summary>
    /// Where a loader texture's encoded bytes come from (plan D9/D10: re-fetched after a purge or device loss);
    /// <see langword="null"/> for data the application supplied.
    /// </summary>
    internal ImageSource? Origin { get; set; }
    internal int ImportedClaims;
    internal bool HasClaims => ImportedClaims != 0 || PendingRenderers is { Count: > 0 };
    internal Loaders.GltfImageOrigin? Imported { get; set; }

    /// <summary>The precompressed level chain of a <see cref="CompressedTexture"/> (plan m10c F3a-3).</summary>
    internal CompressedChain? Compressed { get; set; }

    /// <summary>
    /// The decoded image (plan D9: an owned native <c>RaviaDecodedImage*</c> wrapped in a <see cref="SafeHandle"/>,
    /// shared by every texture and renderer using this source). The texture loader stores its handle here; it is
    /// freed once every pending renderer uploaded it, or by the other D9 exits (over budget, unclaimed, pressure).
    /// </summary>
    internal DecodedImageHandle? DecodedImage { get; set; }

    internal List<WeakReference<CubeTexture>>? PendingCubes { get; set; }
    /// <summary>Face metadata survives a purge. The first face also supplies Data.</summary>
    internal TextureImage[]? Faces { get; set; }
    internal EnvironmentDecode? EnvironmentDecode { get; set; }
    internal EnvironmentPixels? EnvironmentPixels { get; set; }
    internal int DecodedType { get; set; } = ThreeConstants.UnsignedByteType;
    internal int LoadSerial { get; set; }
    internal bool HasPixels => DecodedImage is not null || EnvironmentPixels is not null;

    internal DecodedSourceImage? GetDecodedImage(int face = 0)
    {
        if (EnvironmentPixels is { } pixels && (uint)face < (uint)pixels.Views.Length)
        {
            return pixels.Views[face];
        }

        return face == 0 && DecodedImage is { } image ? new DecodedSourceImage(image, image.Width, image.Height) : null;
    }

    /// <summary>The failure of the last load or re-fetch (<see cref="TextureLoadState.Failed"/>), for <c>onError</c>.</summary>
    internal Exception? LoadError { get; set; }

    /// <summary>The loader that created this source (its fetcher re-fetches the bytes after a purge or device loss).</summary>
    internal TextureLoader? Loader { get; set; }

    /// <summary>
    /// Incremented when a decode brings new pixels (the first one, or a different decoded size): renderers re-upload a
    /// loader texture when it moves. A re-decode of the same origin to the same size (after a purge or an upload freed
    /// the image) keeps it, so resident copies in other renderers stay valid.
    /// </summary>
    internal int DecodeGeneration { get; set; }

    /// <summary>The managed thread that decoded the current image (test hook, plan D9: a worker, never the UI thread).</summary>
    internal int DecodeThread { get; set; } = -1;

    /// <summary>Renderers that staged the decoded image and have not completed a non-deferred submit yet (plan D9).</summary>
    internal List<ResourceTracker>? PendingRenderers { get; set; }

    /// <summary>Whether a renderer uploaded the current decoded image at least once.</summary>
    internal bool UploadedOnce { get; set; }

    /// <summary>The <see cref="TextureBudget.RenderCounter"/> when the decoded image was applied or last staged.</summary>
    internal long LastClaimRender { get; set; }

    /// <summary>Renderers that drew this source while it was loading; each gets one texture-ready event (plan D7).</summary>
    internal List<WeakReference<WebGPURenderer>>? Waiters { get; set; }
}

/// <summary>
/// The image of a <see cref="TextureSource"/>: its size and, for a <see cref="DataTexture"/>, the user-owned pixel
/// array (three.js <c>texture.image</c>, an <c>HTMLImageElement</c> or <c>{ data, width, height }</c>).
/// </summary>
/// <remarks>
/// Loader images keep their decoded pixels natively, never on the managed heap (plan m10b F2b D9):
/// <see cref="Data"/> is <see langword="null"/> for them. <see cref="Width"/>/<see cref="Height"/> are the decoded
/// size (after the platform decode cap); <see cref="NaturalWidth"/>/<see cref="NaturalHeight"/> the encoded size.
/// </remarks>
public sealed class TextureImage
{
    /// <summary>Creates an image of <paramref name="width"/> × <paramref name="height"/> texels with optional pixel data.</summary>
    public TextureImage(int width, int height, Array? data = null)
    {
        Width = width;
        Height = height;
        NaturalWidth = width;
        NaturalHeight = height;
        Data = data;
    }

    /// <summary>Width in texels (the decoded width for loader images).</summary>
    public int Width { get; set; }

    /// <summary>Height in texels (the decoded height for loader images).</summary>
    public int Height { get; set; }

    /// <summary>Width of the encoded image before any decode cap (equal to <see cref="Width"/> for data images).</summary>
    public int NaturalWidth { get; internal set; }

    /// <summary>Height of the encoded image before any decode cap (equal to <see cref="Height"/> for data images).</summary>
    public int NaturalHeight { get; internal set; }

    /// <summary>
    /// The pixel array of a <see cref="DataTexture"/> (<see cref="byte"/>[], <see cref="Half"/>[] or
    /// <see cref="float"/>[]), owned by the application: edit it in place and set <see cref="Texture.NeedsUpdate"/>.
    /// <see langword="null"/> for loader images.
    /// </summary>
    public Array? Data { get; set; }
}

/// <summary>Load state of a <see cref="TextureSource"/> (plan m10b F2b D7/D9/D10).</summary>
internal enum TextureLoadState
{
    /// <summary>No pixels: not loaded yet, or the decoded image was freed (over budget, unclaimed) and must be re-fetched.</summary>
    Unloaded = 0,

    /// <summary>Fetching / decoding on a worker; renderers sample the 1 × 1 default meanwhile.</summary>
    Loading = 1,

    /// <summary>Pixels available (decoded handle alive, or application data).</summary>
    Ready = 2,

    /// <summary>Re-fetching after a purge, device loss or pixel-property change; the current GPU copy stays until the new one arrives.</summary>
    Reloading = 3,

    /// <summary>The fetch or decode failed (<see cref="TextureSource.LoadError"/>); the default keeps being sampled.</summary>
    Failed = 4,
}
