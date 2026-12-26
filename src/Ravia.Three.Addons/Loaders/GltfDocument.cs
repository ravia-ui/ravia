using System.Text.Json;
using System.Text.Json.Serialization;
using Ravia.Three.Loaders;

namespace Ravia.Three.Addons.Loaders;

/// <summary>Sanitized failure of a model request. The location never includes a query or credentials.</summary>
public sealed class GltfLoadException : Exception
{
    internal GltfLoadException(string code, string location, string pointer = "", int resourceIndex = -1)
        : base($"Model load failed ({code}) at {location}{pointer}.")
    {
        Code = code;
        Location = location;
        Pointer = pointer;
        ResourceIndex = resourceIndex;
    }

    /// <summary>Stable failure category.</summary>
    public string Code { get; }
    /// <summary>Sanitized source location.</summary>
    public string Location { get; }
    /// <summary>Document JSON pointer when available.</summary>
    public string Pointer { get; }
    /// <summary>Offending table index or -1.</summary>
    public int ResourceIndex { get; }

    /// <summary>A Limit only because other models or textures take the room now (<see cref="AssetFailure.Awaits"/>).</summary>
    internal long? Awaits { get; init; }
}

internal sealed record AssetDiagnostic(string Pointer, int Resource);
internal sealed record SectionInfo(string Kind, int Length, int Index);
internal sealed record ModelHeader(int Version, int Scenes, int Nodes, string[] Extensions, string[] Required, SectionInfo[] Sections);
[JsonSerializable(typeof(ModelHeader))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AssetDiagnostic))]
internal partial class AssetJson : JsonSerializerContext;

/// <summary>Validated immutable glTF 2.0 data. Dispose to release the retained document reservation.</summary>
public sealed class GltfDocument : IDisposable
{
    private readonly AssetBuffer[] _sections = [];
    private long _reserved;
    private readonly GltfDocument _root;
    private readonly Lock _gate = new();
    private bool[]? _released;
    private int _owners = 1;
    private int _disposed;

    private GltfDocument(GltfDocument root)
    {
        _root = root;
        _sections = root._sections;
        SceneCount = root.SceneCount;
        NodeCount = root.NodeCount;
        Warnings = root.Warnings;
        RequiredExtensions = root.RequiredExtensions;
        Layout = root.Layout;
        Interlocked.Increment(ref root._owners);
    }

    internal GltfDocument Share() => new(_root);

    internal GltfDocument(AssetWorker worker)
    {
        _root = this;
        worker.Seal();
        int count = worker.Call(6);
        if (count is < 2 or > 260) throw new AssetFailure(3, string.Empty);
        try
        {
            int directory = worker.Call(7);
            if (directory is <= 0 or > 65536) throw GltfMetadata.Invalid();
            Reserve(512L + 16L * count + 32L * directory);
            _sections = new AssetBuffer[count];
            Copy(0, directory);
            var header = JsonSerializer.Deserialize(_sections[0].GetSpan(), AssetJson.Default.ModelHeader)
                ?? throw new AssetFailure(3, string.Empty);
            Validate(header, count);
            for (int i = 1; i < count; i++) Copy(i, header.Sections[i - 1].Length);

            Layout = new GltfLayout(this, header);
            RequiredExtensions = Array.AsReadOnly(header.Required);
            SceneCount = header.Scenes;
            NodeCount = header.Nodes;
            var warnings = new List<string>();
            foreach (string extension in header.Extensions)
            {
                if (Array.IndexOf(header.Required, extension) >= 0 || extension is
                    "EXT_meshopt_compression" or "KHR_mesh_quantization" or "KHR_lights_punctual" or
                    "KHR_texture_transform" or "KHR_materials_emissive_strength" or "KHR_materials_clearcoat" or
                    "KHR_materials_sheen" or "KHR_materials_specular" or "KHR_materials_ior" or
                    "KHR_materials_unlit" or "KHR_materials_transmission" or "KHR_materials_volume" or
                    "KHR_texture_basisu") continue;
                Reserve(160L + extension.Length * 2L);
                warnings.Add($"Optional extension preserved without interpretation: {extension}");
            }

            void Copy(int index, int bytes)
            {
                if (bytes <= 0 || bytes != worker.Call(7, index)) throw new AssetFailure(3, string.Empty);
                Reserve(bytes + 128L);
                _sections[index] = new AssetBuffer(bytes);
                if (worker.Call(7, index, _sections[index].GetSpan()) != bytes) throw new AssetFailure(3, string.Empty);
            }

            Warnings = warnings.AsReadOnly();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // Preorder rows retain the complete glTF hierarchy, accessor layouts, links and
    // unknown extension payloads. Validate rows before publishing the immutable table.
    internal static void ValidateTable(ReadOnlySpan<byte> table)
    {
        if (table.IsEmpty || table[0] != 7) throw new AssetFailure(3, string.Empty);
        ReadValue(ref table, 0);
        if (!table.IsEmpty) throw new AssetFailure(3, string.Empty);
    }

    private static void ReadValue(ref ReadOnlySpan<byte> table, int depth)
    {
        if (table.IsEmpty || depth > 64) throw new AssetFailure(3, string.Empty);
        byte tag = table[0];
        table = table[1..];
        if (tag <= 2) return;
        if (tag is 3 or 4 or 8)
        {
            if (table.Length < 8 || tag == 4 &&
                !double.IsFinite(System.Buffers.Binary.BinaryPrimitives.ReadDoubleLittleEndian(table)))
                throw new AssetFailure(3, string.Empty);
            table = table[8..];
            return;
        }

        if (tag > 9 || table.Length < 4) throw new AssetFailure(3, string.Empty);
        int length = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(table);
        table = table[4..];
        if ((uint)length > (uint)table.Length) throw new AssetFailure(3, string.Empty);
        if (tag == 9)
        {
            var digits = table[..length];
            if (digits.StartsWith("-"u8)) digits = digits[1..];
            if (digits.IsEmpty || digits[0] == (byte)'0' || digits.ContainsAnyExceptInRange((byte)'0', (byte)'9'))
                throw new AssetFailure(3, string.Empty);
            table = table[length..];
            return;
        }

        if (tag == 5)
        {
            if (!System.Text.Unicode.Utf8.IsValid(table[..length])) throw new AssetFailure(3, string.Empty);
            table = table[length..];
            return;
        }

        for (int i = 0; i < length; i++)
        {
            if (tag == 7)
            {
                if (table.IsEmpty || table[0] != 5) throw new AssetFailure(3, string.Empty);
                ReadValue(ref table, depth + 1);
            }

            ReadValue(ref table, depth + 1);
        }
    }

    internal static void Validate(ModelHeader header, int count)
    {
        if (header.Version != 2) throw new AssetFailure(4, string.Empty);
        if (count is < 2 or > 260 || header.Scenes < 0 || header.Nodes is < 0 or > 16384 ||
            header.Sections is null || header.Extensions is null || header.Required is null || header.Sections.Length != count - 1)
            throw GltfMetadata.Invalid();

        int buffer = -1, image = -1;
        for (int i = 0; i < header.Sections.Length; i++)
        {
            var s = header.Sections[i];
            if (s is null || s.Length <= 0 || s.Index < 0) throw GltfMetadata.Invalid();
            if (i == 0)
            {
                if (s.Kind != "table-v1" || s.Index != 0) throw GltfMetadata.Invalid();
            }
            else if (s.Kind == "buffer" && image == -1 && s.Index > buffer) buffer = s.Index;
            else if (s.Kind == "image" && s.Index > image) image = s.Index;
            else if (s.Kind != "decoded" || s.Index != 0 || i != header.Sections.Length - 1)
                throw GltfMetadata.Invalid();
        }
    }

    internal GltfLayout Layout { get; }
    internal int SectionCount => _sections.Length;
    internal ReadOnlyMemory<byte> Section(int slot) => _sections[slot].Memory;

    /// <summary>
    /// Frees one buffer or image section that no reader needs any more (plan F3a-3 K12: converted accessors
    /// and KHR_texture_basisu bytes with a re-open recipe), returning its reservation. A later read of the slot fails closed (disposed). Slots 0
    /// and 1 (directory, table) are never freed; a second call is a no-op.
    /// </summary>
    internal void ReleaseSection(int slot)
    {
        GltfDocument root = _root;
        long amount;
        lock (root._gate)
        {
            if (slot < 2 || (uint)slot >= (uint)_sections.Length || Volatile.Read(ref root._reserved) == 0) return;
            root._released ??= new bool[_sections.Length];
            if (root._released[slot]) return;
            root._released[slot] = true;
            amount = _sections[slot].Length + 128L;
            Interlocked.Add(ref root._reserved, -amount);
            // Under the gate: the last Dispose (also under it) then never frees this section a second time.
            ((IDisposable)_sections[slot]).Dispose();
        }

        AssetWorker.Retained.Release(amount);
        F3Admission.Assets.Release(amount);
    }

    internal void Reserve(long amount)
    {
        if (!AssetWorker.Retained.TryReserve(amount)) throw new AssetFailure(5, string.Empty);
        if (!F3Admission.Assets.TryReserve(amount))
        {
            AssetWorker.Retained.Release(amount);
            throw new AssetFailure(5, string.Empty);
        }

        _reserved += amount;
    }

    /// <summary>Number of scenes in source order.</summary>
    public int SceneCount { get; }
    /// <summary>Number of declared nodes.</summary>
    public int NodeCount { get; }
    /// <summary>Supported required extensions, in source order.</summary>
    public IReadOnlyList<string> RequiredExtensions { get; }
    /// <summary>Optional extension diagnostics.</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Releases native document sections once.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0 || Interlocked.Decrement(ref _root._owners) != 0) return;
        long amount;
        GltfDocument root = _root;
        lock (root._gate)
        {
            amount = Interlocked.Exchange(ref root._reserved, 0);
            if (amount == 0) return;
            for (int i = 0; i < _sections.Length; i++)
            {
                if (root._released is { } released && released[i]) continue;
                ((IDisposable?)_sections[i])?.Dispose();
            }
        }

        AssetWorker.Retained.Release(amount);
        F3Admission.Assets.Release(amount);
    }
}
