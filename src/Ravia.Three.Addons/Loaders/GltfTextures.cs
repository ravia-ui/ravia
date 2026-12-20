using Ravia.Three.Loaders;
using static Ravia.Three.ThreeConstants;

namespace Ravia.Three.Addons.Loaders;

/// <summary>One encoded origin per unique section slice, with independent views per map use.</summary>
internal sealed class GltfTextures : IDisposable
{
    private readonly GltfResourceSet _set;
    private readonly GltfImageOrigin[] _origins;
    private readonly int[] _indices;
    private bool _published;

    internal GltfTextures(GltfResourceSet set, LoadingManager manager, CancellationToken token)
    {
        _set = set;
        var ranges = set.Document.Layout.Images;
        set.Charge(512 + 256L * ranges.Length);
        _indices = new int[ranges.Length];
        var unique = new Dictionary<GltfRange, int>(ranges.Length);
        var images = new List<GltfImageDecode>(ranges.Length);
        for (int i = 0; i < ranges.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var range = ranges[i];
            if (!unique.TryGetValue(range, out int id))
            {
                unique.Add(range, id = images.Count);
                images.Add(new GltfImageDecode(range.Bytes(set.Document), i));
            }

            _indices[i] = id;
        }

        set.Charge(128 + images.Count * GltfResourceSet.OriginBytes);
        _origins = new GltfImageOrigin[images.Count];
        try
        {
            GltfImageDecode.Decode(images.ToArray(), token);
            for (int i = 0; i < ranges.Length; i++)
            {
                int warnings = images[_indices[i]].Warnings;
                if ((warnings & 8) != 0) set.Warnings.Add($"Image {i} uses the high byte of each 16-bit channel.");
                if ((warnings & 16) != 0) set.Warnings.Add($"Image {i} contains unused zero padding in IDAT.");
            }

            for (int i = 0; i < images.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var lease = set.TransferOrigin();
                try { _origins[i] = new GltfImageOrigin(images[i], lease, manager); }
                catch { lease.Dispose(); throw; }
            }
        }
        catch
        {
            Dispose();
            foreach (var image in images) image.Dispose();
            throw;
        }
    }

    internal void Publish()
    {
        if (_published) return;
        _published = true;
        foreach (var origin in _origins) DecodeScheduler.PublishImported(origin.Source);
    }

    internal Texture? View(GltfMetadata info, bool srgb)
    {
        if (!info.Exists) return null;
        var root = _set.Document.Layout.Root;
        var item = root["textures"][info["index"].Int()];
        int image = item["source"].Int();
        if ((uint)image >= (uint)_indices.Length) throw GltfMetadata.Invalid();
        int id = item["sampler"].Int();
        var sampler = id < 0 ? item["sampler"] : root["samplers"][id];
        var transform = info["extensions"]["KHR_texture_transform"];
        _set.Charge(1024);
        var texture = new Texture
        {
            Name = item["name"].Text(),
            Source = _origins[_indices[image]].Source,
            FlipY = false,
            ColorSpace = srgb ? ColorSpace.SRGB : ColorSpace.NoColorSpace,
            Channel = transform["texCoord"].Int(info["texCoord"].Int(0)),
            WrapS = Wrap(sampler["wrapS"].Int(10497)),
            WrapT = Wrap(sampler["wrapT"].Int(10497)),
            MagFilter = Filter(sampler["magFilter"].Int(9729)),
            MinFilter = Filter(sampler["minFilter"].Int(9987))
        };
        _set.Textures.Add(texture);
        var offset = transform["offset"];
        var scale = transform["scale"];
        if (offset.Exists) texture.Offset.Set(offset[0].Float(), offset[1].Float());
        if (scale.Exists) texture.Repeat.Set(scale[0].Float(), scale[1].Float());
        texture.Rotation = transform["rotation"].Float();
        if (transform.Exists)
        {
            var (sin, cos) = MathF.SinCos(texture.Rotation);
            texture.MatrixAutoUpdate = false;
            texture.Matrix.Set(cos * texture.Repeat.X, -sin * texture.Repeat.Y, texture.Offset.X,
                sin * texture.Repeat.X, cos * texture.Repeat.Y, texture.Offset.Y, 0, 0, 1);
        }

        texture.NeedsUpdate = true;
        return texture;
    }

    private static int Wrap(int v) => v switch
    {
        10497 => RepeatWrapping,
        33071 => ClampToEdgeWrapping,
        33648 => MirroredRepeatWrapping,
        _ => throw GltfMetadata.Invalid()
    };

    private static int Filter(int v) => v switch
    {
        9728 => NearestFilter,
        9729 => LinearFilter,
        9984 => NearestMipmapNearestFilter,
        9985 => LinearMipmapNearestFilter,
        9986 => NearestMipmapLinearFilter,
        9987 => LinearMipmapLinearFilter,
        _ => throw GltfMetadata.Invalid()
    };

    public void Dispose()
    {
        foreach (var origin in _origins) origin?.Dispose();
    }
}
