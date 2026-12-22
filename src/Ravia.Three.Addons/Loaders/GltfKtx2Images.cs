// Ravia shape (plan m10c F3a-3): KHR_texture_basisu images. Basis Universal payloads (ETC1S, UASTC; step 3b) are
// transcoded for the loader's mask; precompressed KTX2 payloads (ASTC 4×4, BC7, ETC2 RGBA8, RGBA8) are a documented
// superset of the extension (Q5) and warn. An unsupported payload falls back to the texture's ordinary `source`. Each
// chain re-reads its image through a recipe (GltfKtx2Recipe: the model or sidecar source again, plan K12) or, for a
// data URI, from the asset's document (GltfKtx2Origin). Its CPU bytes are freed once uploaded; with a recipe the
// document section is freed after construction too. A Basis image loaded before the device is ready is transcoded
// once more for the device, like a KTX2Loader file.
using Ravia.Three.Loaders;

namespace Ravia.Three.Addons.Loaders;

/// <summary>The converted KTX2 images of one glTF resource set, shared by every texture view (one slot per image).</summary>
internal sealed class GltfKtx2Images : IDisposable
{
    private const string Extension = "KHR_texture_basisu";
    private readonly GltfResourceSet _set;
    private readonly Dictionary<int, Entry> _images = [];
    private readonly bool _required;

    internal GltfKtx2Images(GltfResourceSet set, CancellationToken token)
    {
        _set = set;
        foreach (string name in set.Document.RequiredExtensions) _required |= name == Extension;
        var textures = set.Document.Layout.Root["textures"];
        var ranges = set.Document.Layout.Images;
        try
        {
            for (int i = 0; i < textures.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                int image = textures[i]["extensions"][Extension]["source"].Int();
                if ((uint)image >= (uint)ranges.Length || _images.ContainsKey(image)) continue;
                set.Charge(256);
                _images.Add(image, Convert(set, image, ranges[image], token));
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Whether <paramref name="bytes"/> start with the KTX2 identifier.</summary>
    internal static bool IsKtx2(ReadOnlySpan<byte> bytes) => bytes.StartsWith(Identifier);

    private static ReadOnlySpan<byte> Identifier => [0xAB, 0x4B, 0x54, 0x58, 0x20, 0x32, 0x30, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// The ordinary images that are only the fallback of textures whose KTX2 image converted. Nothing draws them, so
    /// decoding them would hold staged pixels that no renderer ever uploads. An image no texture names is not one.
    /// </summary>
    internal bool[] UnusedFallbacks()
    {
        var unused = new bool[_set.Document.Layout.Images.Length];
        var used = new bool[unused.Length];
        var textures = _set.Document.Layout.Root["textures"];
        for (int i = 0; i < textures.Count; i++)
        {
            int source = textures[i]["source"].Int();
            if ((uint)source >= (uint)unused.Length) continue;
            bool converted = _images.TryGetValue(textures[i]["extensions"][Extension]["source"].Int(), out Entry? entry) &&
                entry.Chain is not null;
            (converted ? unused : used)[source] = true;
        }

        for (int i = 0; i < unused.Length; i++) unused[i] &= !used[i];
        return unused;
    }

    /// <summary>
    /// The compressed texture of texture <paramref name="index"/>, or <see langword="null"/> when it has no
    /// KHR_texture_basisu image or falls back to its ordinary <c>source</c> (warned).
    /// </summary>
    /// <exception cref="GltfLoadException">The image is malformed, over the limits, or unsupported without a fallback.</exception>
    internal CompressedTexture? Resolve(int index, GltfMetadata item)
    {
        int image = item["extensions"][Extension]["source"].Int();
        if (!_images.TryGetValue(image, out Entry? entry)) return null;
        if (entry.Chain is { } chain)
        {
            if (!entry.Warned && !chain.Transcoded)
            {
                entry.Warned = true;
                _set.Warnings.Add($"Image {image} is a non-standard KTX2 payload ({Describe(chain.Format)}) in {Extension} (Ravia superset).");
            }

            var texture = new CompressedTexture(chain);
            if (entry.Source is { } shared) texture.Source = shared;
            else entry.Source = texture.Source;
            return texture;
        }

        bool fallback = entry.Status == 4 && !_required && item["source"].Int() >= 0;
        if (!fallback)
        {
            string code = entry.Status switch { 4 => "UnsupportedFormat", 5 => "Limit", 3 => "Malformed", _ => "NativeFailure" };
            throw new GltfLoadException(code, "model", "/textures", index);
        }

        if (!entry.Warned)
        {
            entry.Warned = true;
            _set.Warnings.Add($"Image {image} ({Extension}) is not supported here; texture {index} uses its ordinary source.");
        }

        return null;
    }

    /// <summary>Adds the sections the converted images still read (those without a recipe) to <paramref name="needed"/>.</summary>
    internal void Collect(HashSet<int> needed)
    {
        foreach (Entry entry in _images.Values)
        {
            if (entry.Origin is not (null or GltfKtx2Recipe)) needed.Add(entry.Slot);
        }
    }

    private static Entry Convert(GltfResourceSet set, int image, GltfRange range, CancellationToken token)
    {
        if (set.Ktx2Mask is not { } bits) return new Entry(4, null) { Slot = range.Section };
        ReadOnlyMemory<byte> bytes = range.Bytes(set.Document);
        try
        {
            using var worker = new AssetWorker(token);
            if (bytes.Length > worker.Buffer.Length) return new Entry(5, null) { Slot = range.Section };
            bytes.Span.CopyTo(worker.Buffer.GetSpan());
            Ktx2Result result = Ktx2Job.Run(worker, bytes.Length, bits);
            Ktx2Origin? origin = set.Ktx2Loader is { } loader
                ? (Ktx2Origin?)Recipe(set, loader, image, range) ?? new GltfKtx2Origin(loader, set.Document, bytes)
                : null;
            try
            {
                origin?.Bind(result);
                return new Entry(0, result.ToChain(origin)) { Origin = origin, Slot = range.Section };
            }
            catch
            {
                // The entry never took the origin: return its document share before the failure propagates.
                origin?.Close();
                throw;
            }
        }
        catch (AssetFailure error) when (!token.IsCancellationRequested)
        {
            return new Entry(error.Status, null) { Slot = range.Section };
        }
    }

    /// <summary>
    /// The re-open recipe of <paramref name="image"/>: its sidecar file, the sidecar buffer, or the GLB's BIN chunk
    /// (byte range of the view), read again through the model's transport. <see langword="null"/> for data URIs and
    /// meshopt views, which only the document can serve. The URIs resolve exactly as the first read resolved them.
    /// </summary>
    private static GltfKtx2Recipe? Recipe(GltfResourceSet set, KTX2Loader loader, int image, GltfRange range)
    {
        if (set.Source is not { } model || set.Transport is not { } transport) return null;
        var root = set.Document.Layout.Root;
        var item = root["images"][image];
        if (item["uri"].Exists)
        {
            string uri = item["uri"].Text();
            return IsData(uri) ? null : new GltfKtx2Recipe(loader, transport, ModelAddress.Resolve(uri, model), Ktx2RecipeKind.File, 0, range.Length);
        }

        var view = root["bufferViews"][item["bufferView"].Int()];
        if (view["extensions"]["EXT_meshopt_compression"].Exists) return null;
        var buffer = root["buffers"][view["buffer"].Int()];
        if (!buffer["uri"].Exists) return new GltfKtx2Recipe(loader, transport, model, Ktx2RecipeKind.Glb, range.Offset, range.Length);
        string location = buffer["uri"].Text();
        return IsData(location)
            ? null
            : new GltfKtx2Recipe(loader, transport, ModelAddress.Resolve(location, model), Ktx2RecipeKind.Buffer, range.Offset, range.Length);

        static bool IsData(string uri) => uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase);
    }

    private static string Describe(uint format) => format switch
    {
        Ravia.Three.Interop.ThreeAbi.TexAstc4x4 => "ASTC 4x4",
        Ravia.Three.Interop.ThreeAbi.TexBc7 => "BC7",
        Ravia.Three.Interop.ThreeAbi.TexEtc2Rgba8 => "ETC2 RGBA8",
        _ => "RGBA8",
    };

    /// <summary>Frees the retained chains (textures still drawing them keep their GPU copies until purged).</summary>
    public void Dispose()
    {
        foreach (Entry entry in _images.Values)
        {
            entry.Chain?.Close();
            entry.Origin?.Close();
        }
    }

    private sealed class Entry(int status, CompressedChain? chain)
    {
        internal int Status { get; } = status;
        internal CompressedChain? Chain { get; } = chain;
        internal TextureSource? Source { get; set; }
        internal Ktx2Origin? Origin { get; init; }
        internal int Slot { get; init; }
        internal bool Warned { get; set; }
    }
}
