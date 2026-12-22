using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Win32.SafeHandles;

namespace Ravia.Samples.M10.Shared;

/// <summary>
/// The SciFiHelmet model for routes 32 and 33 (plan m10c F3a-3 K13): Khronos glTF-Sample-Assets, CC0-1.0, with its four
/// textures reduced to 1024² ASTC 4×4 KTX2 (<c>Assets/SciFiHelmet-astc.md</c>). Each app head packages the one committed
/// GLB next to the app, not as an embedded resource, so the bytes are read from storage and never stay in memory.
/// <para>On phones <c>GLTFLoader</c> refuses any single file of 8 MiB or more, and this GLB is 8.8 MiB. The routes therefore
/// open it as a <c>.gltf</c> and two <c>.bin</c> files, which are byte ranges of the same GLB: nothing is copied or changed.</para>
/// </summary>
public static class SciFiHelmet
{
    /// <summary>The model's file name, a self-contained GLB.</summary>
    public const string File = "SciFiHelmet-astc.glb";

    /// <summary>The package-relative URI the loaders open.</summary>
    public const string Uri = "asset://SciFiHelmet/helmet.gltf";

    /// <summary>Returns the GLB's path on this device; the Android head replaces it to unpack its asset first.</summary>
    public static Func<string> Locate { get; set; } = static () => Path.Combine(AppContext.BaseDirectory, File);

    // PublicationOnly: a failure (no file yet, a full disk) is not remembered, so the next open tries again.
    private static readonly Lazy<Parts> s_parts = new(static () => Split(Locate()), LazyThreadSafetyMode.PublicationOnly);

    private sealed record Parts(byte[] Gltf, long Bin, int Middle, int End);

    /// <summary>Opens a part of the model for the glTF and KTX2 loaders (any other path is absent).</summary>
    public static Stream? Open(string package, string path)
    {
        Parts parts = s_parts.Value;
        return path switch
        {
            "helmet.gltf" => new MemoryStream(parts.Gltf, writable: false),
            "helmet-0.bin" => new Slice(Locate(), parts.Bin, parts.Middle),
            "helmet-1.bin" => new Slice(Locate(), parts.Bin + parts.Middle, parts.End - parts.Middle),
            _ => null,
        };
    }

    /// <summary>Describes the GLB's binary chunk as two buffers, cut where the second image starts.</summary>
    /// <exception cref="InvalidDataException">The file is not a GLB that can be cut there.</exception>
    private static Parts Split(string path)
    {
        using FileStream file = System.IO.File.OpenRead(path);
        Span<byte> header = stackalloc byte[20];
        file.ReadExactly(header);
        int length = BinaryPrimitives.ReadInt32LittleEndian(header[12..]);
        if (!header.StartsWith("glTF"u8) || !header[16..].SequenceEqual("JSON"u8) || length <= 0 || length > file.Length - 28)
            throw Bad(path, "it is not a binary glTF file");
        var text = new byte[length];
        file.ReadExactly(text);
        (byte[] gltf, int middle, int end) = Split(text, path);
        if (28L + length + end > file.Length) throw Bad(path, "its binary chunk is shorter than the buffer");
        return new Parts(gltf, 28L + length, middle, end);
    }

    /// <summary>
    /// Rewrites a GLB's JSON to two buffers, <c>helmet-0.bin</c> and <c>helmet-1.bin</c>, cut at the second image. Returns the
    /// new JSON, the cut and the end of the binary chunk's data.
    /// </summary>
    /// <exception cref="InvalidDataException">There is no second image, the cut is not 4-byte aligned, or a view crosses it.</exception>
    public static (byte[] Gltf, int Middle, int End) Split(byte[] glbJson, string name = File)
    {
        JsonNode json = JsonNode.Parse(glbJson)!;
        if (json["bufferViews"] is not JsonArray views || json["images"] is not JsonArray { Count: > 1 } images ||
            (int?)images[1]!["bufferView"] is not { } second || (uint)second >= (uint)views.Count)
            throw Bad(name, "it has no second image in a buffer view");
        int end = (int?)json["buffers"]?[0]?["byteLength"] ?? 0;
        int middle = Offset(views[second]!);
        if (middle <= 0 || middle >= end || middle % 4 != 0) throw Bad(name, $"the second image starts at {middle}, which is no 4-byte aligned cut");
        for (int i = 0; i < views.Count; i++)
        {
            JsonNode view = views[i]!;
            int offset = Offset(view);
            long stop = offset + (long)((int?)view["byteLength"] ?? 0);
            if (offset < 0 || stop > end || (offset < middle && stop > middle)) throw Bad(name, $"buffer view {i} crosses the cut or the end");
            if (offset < middle) continue;
            view["buffer"] = 1;
            view["byteOffset"] = offset - middle;
        }

        json["buffers"] = new JsonArray(
            new JsonObject { ["byteLength"] = middle, ["uri"] = "helmet-0.bin" },
            new JsonObject { ["byteLength"] = end - middle, ["uri"] = "helmet-1.bin" });
        return (Encoding.UTF8.GetBytes(json.ToJsonString()), middle, end);

        // glTF: a missing byteOffset is 0.
        static int Offset(JsonNode view) => (int?)view["byteOffset"] ?? 0;
    }

    private static InvalidDataException Bad(string name, string why) => new($"{Path.GetFileName(name)} cannot be split for phones: {why}.");

    /// <summary>A seekable, read-only byte range of a file.</summary>
    private sealed class Slice(string path, long start, long length) : Stream
    {
        private readonly SafeFileHandle _file = System.IO.File.OpenHandle(path);

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position
        {
            get;
            set
            {
                ArgumentOutOfRangeException.ThrowIfNegative(value);
                field = value;
            }
        }


        public override int Read(Span<byte> buffer)
        {
            long left = Math.Max(0, length - Position);
            int read = RandomAccess.Read(_file, buffer[..(int)Math.Min(buffer.Length, left)], start + Position);
            Position += read;
            return read;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        // The loaders read on a worker thread, so a synchronous read is enough.
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            cancellationToken.IsCancellationRequested ? ValueTask.FromCanceled<int>(cancellationToken) : new(Read(buffer.Span));

        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => checked(Position + offset),
            _ => checked(length + offset),
        };

        public override void Flush() { }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            _file.Dispose();
            base.Dispose(disposing);
        }
    }
}
