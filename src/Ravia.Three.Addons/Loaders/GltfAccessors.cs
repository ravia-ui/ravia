using System.Buffers.Binary;

namespace Ravia.Three.Addons.Loaders;

/// <summary>Original attribute layout, including interleaved byte stride and sparse replacement count.</summary>
public sealed record GltfAttribute(string Semantic, int Accessor, int ComponentType, int Components,
    int Count, bool Normalized, int ByteOffset, int ByteStride, int SparseCount, IReadOnlyList<float> Values);

/// <summary>Named target with its attribute deltas in canonical vertex order.</summary>
public sealed record GltfMorphTarget(string Name, IReadOnlyList<GltfAttribute> Attributes);

/// <summary>Reads unaligned little-endian lanes from a validated document, applying sparse replacements last.</summary>
internal sealed class GltfAccessors(GltfResourceSet resources, CancellationToken token)
{
    private readonly GltfDocument _document = resources.Document;
    private readonly Dictionary<int, float[]> _cache = [];

    private static int Lanes(GltfMetadata a) => a["type"].Text() switch
    {
        "SCALAR" => 1,
        "VEC2" => 2,
        "VEC3" => 3,
        "VEC4" => 4,
        "MAT4" => 16,
        _ => throw GltfMetadata.Invalid()
    };

    private static int Bytes(int type) => type switch
    {
        5120 or 5121 => 1,
        5122 or 5123 => 2,
        5125 or 5126 => 4,
        _ => throw GltfMetadata.Invalid()
    };

    private static float Read(ReadOnlySpan<byte> p, int type, bool normalized)
    {
        float value = type switch
        {
            5120 => unchecked((sbyte)p[0]),
            5121 => p[0],
            5122 => BinaryPrimitives.ReadInt16LittleEndian(p),
            5123 => BinaryPrimitives.ReadUInt16LittleEndian(p),
            5125 => BinaryPrimitives.ReadUInt32LittleEndian(p),
            5126 => BinaryPrimitives.ReadSingleLittleEndian(p),
            _ => throw GltfMetadata.Invalid()
        };
        return !normalized ? value : type switch
        {
            5120 => MathF.Max(-1, value / 127),
            5121 => value / 255,
            5122 => MathF.Max(-1, value / 32767),
            5123 => value / 65535,
            _ => throw GltfMetadata.Invalid()
        };
    }

    private ReadOnlySpan<byte> Bytes(GltfMetadata item) =>
        _document.Layout.Views[item["bufferView"].Int()].Bytes(_document).Span[item["byteOffset"].Int(0)..];

    private int Stride(GltfMetadata a)
    {
        int packed = Lanes(a) * Bytes(a["componentType"].Int());
        int view = a["bufferView"].Int();
        return view < 0 ? packed : _document.Layout.Root["bufferViews"][view]["byteStride"].Int(packed);
    }

    internal float[] Values(int index)
    {
        token.ThrowIfCancellationRequested();
        if (_cache.TryGetValue(index, out var cached)) return cached;
        var a = _document.Layout.Root["accessors"][index];
        int type = a["componentType"].Int(), count = a["count"].Int(), lanes = Lanes(a);
        bool normalized = a["normalized"].Flag();
        int width = Bytes(type);
        resources.Charge(192 + 4L * count * lanes);
        float[] values = new float[checked(count * lanes)];
        if (a["bufferView"].Exists)
        {
            var bytes = Bytes(a);
            int stride = Stride(a);
            for (int i = 0; i < count; i++)
            {
                if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
                for (int j = 0; j < lanes; j++)
                    values[i * lanes + j] = Read(bytes[(i * stride + j * width)..], type, normalized);
            }
        }

        var sparse = a["sparse"];
        if (sparse.Exists)
        {
            int idType = sparse["indices"]["componentType"].Int();
            var ids = Bytes(sparse["indices"]);
            var data = Bytes(sparse["values"]);
            int n = sparse["count"].Int();
            for (int i = 0; i < n; i++)
            {
                if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
                int id = checked((int)Read(ids[(i * Bytes(idType))..], idType, false));
                if ((uint)id >= (uint)count) throw GltfMetadata.Invalid();
                for (int j = 0; j < lanes; j++)
                    values[id * lanes + j] = Read(data[((i * lanes + j) * width)..], type, normalized);
            }
        }

        _cache.Add(index, values);
        return values;
    }

    internal GltfAttribute Attribute(string semantic, int index, int[]? expand, BufferGeometry? geometry)
    {
        var a = _document.Layout.Root["accessors"][index];
        int lanes = Lanes(a);
        float[] data = Values(index);
        if (expand is not null)
        {
            resources.Charge(32 + 4L * lanes * expand.Length);
            var flat = new float[checked(expand.Length * lanes)];
            for (int i = 0; i < expand.Length; i++)
            {
                if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
                data.AsSpan(expand[i] * lanes, lanes).CopyTo(flat.AsSpan(i * lanes));
            }

            data = flat;
        }

        string? name = semantic switch
        {
            "POSITION" => "position",
            "NORMAL" => "normal",
            "TANGENT" => "tangent",
            "TEXCOORD_0" => "uv",
            "TEXCOORD_1" => "uv1",
            "COLOR_0" => "color",
            "JOINTS_0" => "skinIndex",
            "WEIGHTS_0" => "skinWeight",
            _ => null
        };
        resources.Charge(512);
        if (geometry is not null && name is not null)
        {
            // Editable render attributes must not mutate source values shared by other primitives.
            resources.Charge(32 + 4L * data.Length);
            geometry.SetAttribute(name, new Float32BufferAttribute((float[])data.Clone(), lanes));
        }

        return new GltfAttribute(semantic, index, a["componentType"].Int(), lanes, a["count"].Int(),
            a["normalized"].Flag(), a["byteOffset"].Int(0), Stride(a), a["sparse"]["count"].Int(0), Array.AsReadOnly(data));
    }
}
