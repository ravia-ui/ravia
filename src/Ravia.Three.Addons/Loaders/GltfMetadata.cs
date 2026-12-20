using System.Buffers.Binary;
using System.Text;
using Ravia.Three.Loaders;

namespace Ravia.Three.Addons.Loaders;

/// <summary>Cold-path typed view of the bounded native preorder table.</summary>
internal sealed class GltfMetadata
{
    private static readonly GltfMetadata Missing = new();
    private readonly byte _kind;
    private readonly double _number;
    private readonly string? _text;
    private readonly GltfMetadata[] _children = [];
    private readonly string[] _keys = [];

    private GltfMetadata() { }

    internal static GltfMetadata Read(GltfDocument document, ReadOnlySpan<byte> table)
    {
        GltfDocument.ValidateTable(table);
        return new GltfMetadata(document, ref table);
    }

    private GltfMetadata(GltfDocument doc, ref ReadOnlySpan<byte> data)
    {
        _kind = data[0];
        data = data[1..];
        if (_kind < 3) return;
        if (_kind is 3 or 4 or 8)
        {
            _number = _kind switch
            {
                3 => BinaryPrimitives.ReadUInt64LittleEndian(data),
                4 => BinaryPrimitives.ReadDoubleLittleEndian(data),
                _ => BinaryPrimitives.ReadInt64LittleEndian(data)
            };
            data = data[8..];
            return;
        }

        int n = BinaryPrimitives.ReadInt32LittleEndian(data);
        data = data[4..];
        if (_kind is 5 or 9)
        {
            doc.Reserve(32 + 2L * n);
            _text = Encoding.UTF8.GetString(data[..n]);
            data = data[n..];
            return;
        }

        doc.Reserve(64 + n * 96L);
        _children = new GltfMetadata[n];
        if (_kind == 7) _keys = new string[n];
        for (int i = 0; i < n; i++)
        {
            if (_kind == 7)
            {
                int bytes = BinaryPrimitives.ReadInt32LittleEndian(data[1..]);
                doc.Reserve(32 + 2L * bytes);
                _keys[i] = Encoding.UTF8.GetString(data.Slice(5, bytes));
                data = data[(5 + bytes)..];
            }

            _children[i] = new GltfMetadata(doc, ref data);
        }
    }

    internal int Count => _children.Length;
    internal bool Exists => !ReferenceEquals(this, Missing);
    internal string Key(int index) => _keys[index];
    internal GltfMetadata this[int i] => (uint)i < (uint)Count ? _children[i] : throw Invalid();
    internal GltfMetadata this[string key]
    {
        get
        {
            int i = Array.IndexOf(_keys, key);
            return i < 0 ? Missing : _children[i];
        }
    }

    internal string Text(string fallback = "") => !Exists ? fallback : _kind == 5 ? _text! : throw Invalid();
    internal bool Flag(bool fallback = false) => !Exists ? fallback : _kind is 1 or 2 ? _kind == 2 : throw Invalid();
    internal int Int(int fallback = -1) => !Exists ? fallback :
        _kind == 3 && _number <= int.MaxValue ? (int)_number : throw Invalid();
    internal float Float(float fallback = 0) => !Exists ? fallback :
        _kind is 3 or 4 or 8 && Math.Abs(_number) <= float.MaxValue ? (float)_number : throw Invalid();
    internal static AssetFailure Invalid() => new(3, string.Empty);
}

internal readonly record struct GltfRange(int Section, int Offset, int Length)
{
    internal ReadOnlyMemory<byte> Bytes(GltfDocument doc) => doc.Section(Section).Slice(Offset, Length);
}

internal sealed class GltfLayout
{
    internal readonly GltfRange[] Views;
    internal readonly GltfRange[] Images;
    internal readonly GltfMetadata Root;

    internal GltfLayout(GltfDocument doc, ModelHeader header)
    {
        Root = GltfMetadata.Read(doc, doc.Section(1).Span);
        var buffers = Root["buffers"];
        var views = Root["bufferViews"];
        var images = Root["images"];
        if (Root["scenes"].Count != header.Scenes || Root["nodes"].Count != header.Nodes) throw GltfMetadata.Invalid();
        CheckList(Root["extensionsUsed"], header.Extensions);
        CheckList(Root["extensionsRequired"], header.Required);
        doc.Reserve(256L + 16L * (buffers.Count + views.Count + images.Count));
        var slots = new int[buffers.Count];
        Views = new GltfRange[views.Count];
        Images = new GltfRange[images.Count];
        int next = 1;
        bool required = Array.IndexOf(header.Required, "EXT_meshopt_compression") >= 0;
        for (int i = 0; i < buffers.Count; i++)
        {
            if (next < header.Sections.Length && header.Sections[next] is { Kind: "buffer" } info && info.Index == i)
            {
                if (buffers[i]["byteLength"].Int() > info.Length || i != 0 && !buffers[i]["uri"].Exists)
                    throw GltfMetadata.Invalid();
                slots[i] = ++next;
            }
            else if (!required || buffers[i]["uri"].Exists) throw GltfMetadata.Invalid();
        }

        for (int i = 0; i < images.Count; i++)
        {
            if (!images[i]["uri"].Exists) continue;
            if (next >= header.Sections.Length || header.Sections[next] is not { Kind: "image" } info || info.Index != i)
                throw GltfMetadata.Invalid();
            Images[i] = new GltfRange(++next, 0, info.Length);
        }

        ReadOnlySpan<byte> packed = next < header.Sections.Length && header.Sections[next].Kind == "decoded"
            ? doc.Section(++next).Span : default;
        if (next != header.Sections.Length) throw GltfMetadata.Invalid();
        int count = packed.IsEmpty ? 0 : Word(packed, 0);
        if ((uint)count > (uint)views.Count || count == 0 && !packed.IsEmpty) throw GltfMetadata.Invalid();
        int end = checked(4 + 12 * count);
        int record = 0;
        for (int i = 0; i < views.Count; i++)
        {
            var v = views[i];
            int buffer = v["buffer"].Int();
            int offset = v["byteOffset"].Int(0);
            int length = v["byteLength"].Int();
            if (length <= 0 || (long)offset + length > buffers[buffer]["byteLength"].Int()) throw GltfMetadata.Invalid();
            var ext = v["extensions"]["EXT_meshopt_compression"];
            if (ext.Exists)
            {
                int at = 4 + 12 * record++;
                int start = checked(end + 15) & ~15;
                if (record > count || Word(packed, at) != i || Word(packed, at + 4) != start ||
                    Word(packed, at + 8) != length || length > packed.Length - start ||
                    packed[end..start].ContainsAnyExcept((byte)0) ||
                    (long)ext["count"].Int() * ext["byteStride"].Int() != length)
                    throw GltfMetadata.Invalid();
                Views[i] = new GltfRange(next, start, length);
                end = start + length;
                if (slots[buffer] == 0) slots[buffer] = -1;
            }
            else
            {
                if (slots[buffer] <= 0) throw GltfMetadata.Invalid();
                Views[i] = new GltfRange(slots[buffer], offset, length);
            }
        }

        if (record != count || count != 0 && end != packed.Length || Array.IndexOf(slots, 0) >= 0)
            throw GltfMetadata.Invalid();
        for (int i = 0; i < images.Count; i++)
        {
            if (Images[i].Section != 0) continue;
            int id = images[i]["bufferView"].Int();
            if ((uint)id >= (uint)Views.Length) throw GltfMetadata.Invalid();
            Images[i] = Views[id];
        }
    }

    private static int Word(ReadOnlySpan<byte> bytes, int offset)
    {
        if (offset > bytes.Length - 4) throw GltfMetadata.Invalid();
        return BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]);
    }

    private static void CheckList(GltfMetadata list, string[] expected)
    {
        if (list.Count != expected.Length) throw GltfMetadata.Invalid();
        for (int i = 0; i < expected.Length; i++)
            if (list[i].Text() != expected[i]) throw GltfMetadata.Invalid();
    }
}
