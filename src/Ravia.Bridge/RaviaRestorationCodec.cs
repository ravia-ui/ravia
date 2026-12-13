using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Ravia.Bridge;

/// <summary>
/// Zero-reflection, deterministic TLV binary codec (<c>"RVRS"</c> v1) for <see cref="IRestorationState"/> snapshots.
/// All decode paths perform strict bounds validation and return <c>false</c> cleanly on truncated,
/// malformed, or oversized streams without throwing.
/// </summary>
public static class RaviaRestorationCodec
{
    /// <summary>Current binary format version.</summary>
    public const byte FormatVersion = 1;

    /// <summary>Fixed snapshot header size in bytes (<c>4B magic + 1B version + 4B bucketCount</c>).</summary>
    public const int HeaderBytes = 9;

    /// <summary>Fixed per-bucket framing overhead in bytes (<c>2B bucketIdLen + 2B entryCount</c>).</summary>
    public const int BucketFrameBytes = 4;

    /// <summary>Fixed per-entry framing overhead in bytes (<c>2B keyLen + 1B tag + 4B payloadLen</c>).</summary>
    public const int EntryFrameBytes = 7;

    /// <summary>Maximum allowed UTF-8 byte length for a bucket ID or entry key.</summary>
    public const int MaxKeyUtf8Bytes = 256;

    /// <summary>Maximum decoded bucket count permitted per snapshot to guard against malformed counts.</summary>
    public const int MaxBuckets = 256;

    /// <summary>Maximum decoded entry count permitted per bucket.</summary>
    public const int MaxEntriesPerBucket = 1024;

    internal enum ValueTag : byte
    {
        String = 1,
        Int32 = 2,
        Int64 = 3,
        Single = 4,
        Double = 5,
        Boolean = 6,
        Bytes = 7,
        StringList = 8,
    }

    internal readonly struct DecodedEntry
    {
        public readonly ValueTag Tag;
        public readonly byte[] Payload;

        public DecodedEntry(ValueTag tag, byte[] payload)
        {
            Tag = tag;
            Payload = payload;
        }
    }

    /// <summary>Computes the framing overhead of a bucket header given its UTF-8 ID byte length.</summary>
    public static int EstimateBucketOverhead(int bucketIdUtf8Bytes) => BucketFrameBytes + bucketIdUtf8Bytes;

    /// <summary>Computes the framing overhead of an entry given its UTF-8 key byte length and payload byte length.</summary>
    public static int EstimateEntryOverhead(int keyUtf8Bytes, int payloadBytes) => EntryFrameBytes + keyUtf8Bytes + payloadBytes;

    internal static bool IsValidKey(string? key, out int utf8ByteCount)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            utf8ByteCount = 0;
            return false;
        }

        utf8ByteCount = Encoding.UTF8.GetByteCount(key);
        return utf8ByteCount is > 0 and <= MaxKeyUtf8Bytes;
    }

    internal static byte[] EncodePayloadInt32(int value)
    {
        byte[] buf = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(buf, value);
        return buf;
    }

    internal static byte[] EncodePayloadInt64(long value)
    {
        byte[] buf = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(buf, value);
        return buf;
    }

    internal static byte[] EncodePayloadSingle(float value)
    {
        byte[] buf = new byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(buf, value);
        return buf;
    }

    internal static byte[] EncodePayloadDouble(double value)
    {
        byte[] buf = new byte[8];
        BinaryPrimitives.WriteDoubleLittleEndian(buf, value);
        return buf;
    }

    internal static byte[] EncodePayloadBoolean(bool value) => [value ? (byte)1 : (byte)0];

    internal static int MeasureStringListPayload(IReadOnlyList<string> values)
    {
        long total = 4;
        for (int i = 0; i < values.Count; i++)
        {
            string item = values[i] ?? string.Empty;
            total += 4L + Encoding.UTF8.GetByteCount(item);
            if (total > int.MaxValue)
            {
                return int.MaxValue;
            }
        }

        return (int)total;
    }

    internal static byte[] EncodePayloadStringList(IReadOnlyList<string> values, int exactByteLength)
    {
        byte[] buf = new byte[exactByteLength];
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(0, 4), values.Count);
        int offset = 4;
        for (int i = 0; i < values.Count; i++)
        {
            string item = values[i] ?? string.Empty;
            int written = Encoding.UTF8.GetBytes(item.AsSpan(), buf.AsSpan(offset + 4));
            BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(offset, 4), written);
            offset += 4 + written;
        }

        return buf;
    }

    internal static byte[] EncodeBuckets(
        IReadOnlyList<(string BucketId, Dictionary<string, DecodedEntry> Entries)> buckets,
        int totalBytes)
    {
        byte[] buffer = new byte[totalBytes];
        buffer[0] = (byte)'R';
        buffer[1] = (byte)'V';
        buffer[2] = (byte)'R';
        buffer[3] = (byte)'S';
        buffer[4] = FormatVersion;
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(5, 4), buckets.Count);

        int offset = HeaderBytes;
        for (int i = 0; i < buckets.Count; i++)
        {
            (string bucketId, Dictionary<string, DecodedEntry> entries) = buckets[i];
            int idBytes = Encoding.UTF8.GetBytes(bucketId.AsSpan(), buffer.AsSpan(offset + 2));
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset, 2), (ushort)idBytes);
            offset += 2 + idBytes;

            BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset, 2), (ushort)entries.Count);
            offset += 2;

            foreach (KeyValuePair<string, DecodedEntry> kv in entries)
            {
                int keyBytes = Encoding.UTF8.GetBytes(kv.Key.AsSpan(), buffer.AsSpan(offset + 2));
                BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset, 2), (ushort)keyBytes);
                offset += 2 + keyBytes;

                buffer[offset++] = (byte)kv.Value.Tag;
                byte[] payload = kv.Value.Payload;
                BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset, 4), payload.Length);
                offset += 4;

                if (payload.Length > 0)
                {
                    Buffer.BlockCopy(payload, 0, buffer, offset, payload.Length);
                    offset += payload.Length;
                }
            }
        }

        return buffer;
    }

    /// <summary>
    /// Validates whether <paramref name="data"/> is a structurally valid <c>"RVRS"</c> v1 snapshot
    /// within <paramref name="maxTotalBytes"/>.
    /// </summary>
    public static bool IsValidSnapshot(ReadOnlySpan<byte> data, int maxTotalBytes = RestorationOptions.MaxAllowedTotalBytes)
    {
        bool ok = TryDecodeBuckets(data, maxTotalBytes, out Dictionary<string, RestorationBucketReader>? decoded);
        _ = decoded;
        return ok;
    }

    internal static bool TryDecodeBuckets(
        ReadOnlySpan<byte> data,
        int maxTotalBytes,
        [MaybeNullWhen(false)] out Dictionary<string, RestorationBucketReader> buckets)
    {
        buckets = null;
        if (data.Length < HeaderBytes || data.Length > maxTotalBytes)
        {
            return false;
        }

        if (data[0] != (byte)'R' || data[1] != (byte)'V' || data[2] != (byte)'R' || data[3] != (byte)'S')
        {
            return false;
        }

        if (data[4] != FormatVersion)
        {
            return false;
        }

        int bucketCount = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(5, 4));
        if (bucketCount < 0 || bucketCount > MaxBuckets)
        {
            return false;
        }

        var result = new Dictionary<string, RestorationBucketReader>(bucketCount, StringComparer.Ordinal);
        int offset = HeaderBytes;

        for (int b = 0; b < bucketCount; b++)
        {
            if (offset + 2 > data.Length)
            {
                return false;
            }

            int bucketIdLen = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));
            offset += 2;
            if (bucketIdLen <= 0 || bucketIdLen > MaxKeyUtf8Bytes || offset + bucketIdLen + 2 > data.Length)
            {
                return false;
            }

            string bucketId = Encoding.UTF8.GetString(data.Slice(offset, bucketIdLen));
            offset += bucketIdLen;

            int entryCount = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));
            offset += 2;
            if (entryCount > MaxEntriesPerBucket)
            {
                return false;
            }

            var entries = new Dictionary<string, DecodedEntry>(entryCount, StringComparer.Ordinal);
            for (int e = 0; e < entryCount; e++)
            {
                if (offset + 2 > data.Length)
                {
                    return false;
                }

                int keyLen = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));
                offset += 2;
                if (keyLen <= 0 || keyLen > MaxKeyUtf8Bytes || offset + keyLen + 5 > data.Length)
                {
                    return false;
                }

                string key = Encoding.UTF8.GetString(data.Slice(offset, keyLen));
                offset += keyLen;

                byte rawTag = data[offset++];
                if (rawTag < (byte)ValueTag.String || rawTag > (byte)ValueTag.StringList)
                {
                    return false;
                }

                int payloadLen = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset, 4));
                offset += 4;
                if (payloadLen < 0 || payloadLen > data.Length - offset)
                {
                    return false;
                }

                ReadOnlySpan<byte> payloadSpan = data.Slice(offset, payloadLen);
                if (!ValidateTagPayload((ValueTag)rawTag, payloadSpan))
                {
                    return false;
                }

                byte[] payload = payloadLen == 0 ? Array.Empty<byte>() : payloadSpan.ToArray();
                offset += payloadLen;

                entries[key] = new DecodedEntry((ValueTag)rawTag, payload);
            }

            result[bucketId] = new RestorationBucketReader(entries);
        }

        if (offset != data.Length)
        {
            return false;
        }

        buckets = result;
        return true;
    }

    private static bool ValidateTagPayload(ValueTag tag, ReadOnlySpan<byte> payload) =>
        tag switch
        {
            ValueTag.String => true,
            ValueTag.Int32 => payload.Length == 4,
            ValueTag.Int64 => payload.Length == 8,
            ValueTag.Single => payload.Length == 4,
            ValueTag.Double => payload.Length == 8,
            ValueTag.Boolean => payload.Length == 1 && payload[0] <= 1,
            ValueTag.Bytes => true,
            ValueTag.StringList => ValidateStringListPayload(payload),
            _ => false,
        };

    private static bool ValidateStringListPayload(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 4)
        {
            return false;
        }

        int count = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(0, 4));
        if (count < 0 || count > MaxEntriesPerBucket)
        {
            return false;
        }

        int offset = 4;
        for (int i = 0; i < count; i++)
        {
            if (offset + 4 > payload.Length)
            {
                return false;
            }

            int itemLen = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(offset, 4));
            offset += 4;
            if (itemLen < 0 || itemLen > payload.Length - offset)
            {
                return false;
            }

            offset += itemLen;
        }

        return offset == payload.Length;
    }

    internal sealed class RestorationBucketReader : IRestorationReader
    {
        private readonly Dictionary<string, DecodedEntry> _entries;

        public RestorationBucketReader(Dictionary<string, DecodedEntry> entries)
        {
            _entries = entries;
        }

        public bool ContainsKey(string key) => !string.IsNullOrEmpty(key) && _entries.ContainsKey(key);

        public bool TryGetString(string key, [MaybeNullWhen(false)] out string value)
        {
            if (!string.IsNullOrEmpty(key) &&
                _entries.TryGetValue(key, out DecodedEntry entry) &&
                entry.Tag == ValueTag.String)
            {
                value = Encoding.UTF8.GetString(entry.Payload);
                return true;
            }

            value = null;
            return false;
        }

        public bool TryGetInt32(string key, out int value)
        {
            if (!string.IsNullOrEmpty(key) &&
                _entries.TryGetValue(key, out DecodedEntry entry) &&
                entry.Tag == ValueTag.Int32 &&
                entry.Payload.Length == 4)
            {
                value = BinaryPrimitives.ReadInt32LittleEndian(entry.Payload);
                return true;
            }

            value = 0;
            return false;
        }

        public bool TryGetInt64(string key, out long value)
        {
            if (!string.IsNullOrEmpty(key) &&
                _entries.TryGetValue(key, out DecodedEntry entry) &&
                entry.Tag == ValueTag.Int64 &&
                entry.Payload.Length == 8)
            {
                value = BinaryPrimitives.ReadInt64LittleEndian(entry.Payload);
                return true;
            }

            value = 0;
            return false;
        }

        public bool TryGetSingle(string key, out float value)
        {
            if (!string.IsNullOrEmpty(key) &&
                _entries.TryGetValue(key, out DecodedEntry entry) &&
                entry.Tag == ValueTag.Single &&
                entry.Payload.Length == 4)
            {
                value = BinaryPrimitives.ReadSingleLittleEndian(entry.Payload);
                return true;
            }

            value = 0f;
            return false;
        }

        public bool TryGetDouble(string key, out double value)
        {
            if (!string.IsNullOrEmpty(key) &&
                _entries.TryGetValue(key, out DecodedEntry entry) &&
                entry.Tag == ValueTag.Double &&
                entry.Payload.Length == 8)
            {
                value = BinaryPrimitives.ReadDoubleLittleEndian(entry.Payload);
                return true;
            }

            value = 0.0;
            return false;
        }

        public bool TryGetBoolean(string key, out bool value)
        {
            if (!string.IsNullOrEmpty(key) &&
                _entries.TryGetValue(key, out DecodedEntry entry) &&
                entry.Tag == ValueTag.Boolean &&
                entry.Payload.Length == 1)
            {
                value = entry.Payload[0] != 0;
                return true;
            }

            value = false;
            return false;
        }

        public bool TryGetBytes(string key, [MaybeNullWhen(false)] out byte[] value)
        {
            if (!string.IsNullOrEmpty(key) &&
                _entries.TryGetValue(key, out DecodedEntry entry) &&
                entry.Tag == ValueTag.Bytes)
            {
                byte[] copy = entry.Payload.Length == 0 ? Array.Empty<byte>() : (byte[])entry.Payload.Clone();
                value = copy;
                return true;
            }

            value = null;
            return false;
        }

        public bool TryGetStringList(string key, [MaybeNullWhen(false)] out string[] value)
        {
            if (!string.IsNullOrEmpty(key) &&
                _entries.TryGetValue(key, out DecodedEntry entry) &&
                entry.Tag == ValueTag.StringList &&
                entry.Payload.Length >= 4)
            {
                ReadOnlySpan<byte> payload = entry.Payload;
                int count = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(0, 4));
                string[] items = count == 0 ? Array.Empty<string>() : new string[count];
                int offset = 4;
                for (int i = 0; i < count; i++)
                {
                    int len = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(offset, 4));
                    offset += 4;
                    items[i] = len == 0 ? string.Empty : Encoding.UTF8.GetString(payload.Slice(offset, len));
                    offset += len;
                }

                value = items;
                return true;
            }

            value = null;
            return false;
        }
    }
}
