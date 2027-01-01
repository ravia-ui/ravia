using System.Buffers.Binary;
using System.IO.Compression;

namespace Ravia.Tests.Images;

/// <summary>Helpers of the <c>ImagePipelineTests</c> cases, used by more than one suite.</summary>
internal static class ImagePipelineTestsSupport
{
    internal sealed class MockHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public MockHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(_responder(request));
    }

    internal static byte[] CreateSyntheticPng(int width, int height, byte[] solidRgba, bool noisy)
    {
        byte[] rgba = new byte[width * height * 4];
        uint rng = 0x1234_5678u;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            if (noisy)
            {
                rng ^= rng << 13;
                rng ^= rng >> 17;
                rng ^= rng << 5;
                rgba[i] = (byte)(rng & 0xFF);
                rgba[i + 1] = (byte)((rng >> 8) & 0xFF);
                rgba[i + 2] = (byte)((rng >> 16) & 0xFF);
                rgba[i + 3] = 255;
            }
            else
            {
                rgba[i] = solidRgba[0];
                rgba[i + 1] = solidRgba[1];
                rgba[i + 2] = solidRgba[2];
                rgba[i + 3] = solidRgba[3];
            }
        }

        using var ms = new MemoryStream();
        ms.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[0..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        WriteChunk(ms, "IHDR"u8, ihdr);

        using var idat = new MemoryStream();
        using (var zlib = new ZLibStream(idat, CompressionLevel.NoCompression, leaveOpen: true))
        {
            int stride = width * 4;
            for (int y = 0; y < height; y++)
            {
                zlib.WriteByte(0);
                zlib.Write(rgba, y * stride, stride);
            }
        }

        WriteChunk(ms, "IDAT"u8, idat.GetBuffer().AsSpan(0, (int)idat.Length));
        WriteChunk(ms, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return ms.ToArray();
    }

    internal static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buf, data.Length);
        output.Write(buf);
        output.Write(type);
        output.Write(data);

        uint crc = 0xFFFF_FFFFu;
        for (int i = 0; i < type.Length; i++)
        {
            crc ^= type[i];
            for (int b = 0; b < 8; b++) crc = (crc & 1u) != 0 ? (crc >> 1) ^ 0xEDB8_8320u : crc >> 1;
        }

        for (int i = 0; i < data.Length; i++)
        {
            crc ^= data[i];
            for (int b = 0; b < 8; b++) crc = (crc & 1u) != 0 ? (crc >> 1) ^ 0xEDB8_8320u : crc >> 1;
        }

        BinaryPrimitives.WriteUInt32BigEndian(buf, crc ^ 0xFFFF_FFFFu);
        output.Write(buf);
    }
}
