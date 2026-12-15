// Ravia addition (plan m10b F2b D7/D9): reads the encoded bytes of an ImageSource into unmanaged memory (no LOH
// byte[]), the input of ravia_image_decode_fit.
using System.Buffers;
using System.Text;

namespace Ravia.Three;

/// <summary>
/// Reads the encoded bytes of an <see cref="ImageSource"/> into an <see cref="UnmanagedByteBuffer"/> for decoding
/// (plan F2b D7): Embedded (the public <see cref="ImageSource.ResourceAssembly"/> manifest stream), File
/// (<see cref="LocalFileImageFetcher"/>), Memory, SvgMarkup (UTF-8) and Uri (the injected fetcher only).
/// </summary>
internal static class ImageBytesReader
{
    private const int ChunkSize = 16 * 1024;

    private static readonly LocalFileImageFetcher s_files = new();

    /// <summary>
    /// Throws <see cref="ArgumentException"/> for sources a texture loader cannot read (<c>None</c>,
    /// <c>NativeHandle</c>, <c>Custom</c> or an empty source).
    /// </summary>
    internal static void Validate(in ImageSource source, string paramName)
    {
        switch (source.Kind)
        {
            case ImageSourceKind.Embedded or ImageSourceKind.File or ImageSourceKind.Uri or ImageSourceKind.Memory
                or ImageSourceKind.SvgMarkup when !source.IsEmpty:
                return;
            default:
                throw new ArgumentException(
                    $"A texture cannot be loaded from an ImageSource of kind {source.Kind} (use embedded, file, memory, SVG or URI sources).",
                    paramName);
        }
    }

    /// <summary>Reads the bytes (worker thread); throws when the source is missing, too large or unsupported.</summary>
    internal static async Task<UnmanagedByteBuffer> ReadAsync(ImageSource source, IImageFetcher? fetcher, int maxBytes, CancellationToken ct)
    {
        UnmanagedByteBuffer? buffer = source.Kind switch
        {
            ImageSourceKind.Embedded => await ReadEmbeddedAsync(source, maxBytes, ct).ConfigureAwait(false),
            ImageSourceKind.File => await s_files.FetchAsync(source, maxBytes, ct).ConfigureAwait(false),
            ImageSourceKind.Memory => Copy(source.Bytes.Span, maxBytes),
            ImageSourceKind.SvgMarkup => CopyUtf8(source.SvgMarkup ?? string.Empty, maxBytes),
            ImageSourceKind.Uri when fetcher is not null => await fetcher.FetchAsync(source, maxBytes, ct).ConfigureAwait(false),
            ImageSourceKind.Uri => throw new InvalidOperationException(
                "A URI texture needs a TextureLoader created with an IImageFetcher (e.g. Ravia.Host's HttpImageFetcher)."),
            _ => throw new ArgumentException($"Unsupported image source kind {source.Kind}.", nameof(source)),
        };

        if (ct.IsCancellationRequested)
        {
            buffer?.Dispose();
            ct.ThrowIfCancellationRequested();
        }

        return buffer ?? throw new FileNotFoundException($"The image '{source.Location}' could not be read.");
    }

    private static async Task<UnmanagedByteBuffer?> ReadEmbeddedAsync(ImageSource source, int maxBytes, CancellationToken ct)
    {
        Stream? stream = source.ResourceAssembly?.GetManifestResourceStream(source.Location!);
        if (stream is null)
        {
            return null;
        }

        await using (stream.ConfigureAwait(false))
        {
            var buffer = new UnmanagedByteBuffer(stream.CanSeek ? (int)Math.Min(stream.Length, maxBytes) : ChunkSize);
            byte[] chunk = ArrayPool<byte>.Shared.Rent(ChunkSize);
            try
            {
                while (true)
                {
                    int read = await stream.ReadAsync(chunk.AsMemory(0, ChunkSize), ct).ConfigureAwait(false);
                    if (read <= 0)
                    {
                        break;
                    }

                    if (!buffer.TryAppend(chunk.AsSpan(0, read), maxBytes))
                    {
                        buffer.Dispose();
                        return null;
                    }
                }
            }
            catch
            {
                buffer.Dispose();
                throw;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(chunk);
            }

            if (buffer.Length == 0)
            {
                buffer.Dispose();
                return null;
            }

            return buffer;
        }
    }

    private static UnmanagedByteBuffer? Copy(ReadOnlySpan<byte> bytes, int maxBytes)
    {
        if (bytes.IsEmpty || bytes.Length > maxBytes)
        {
            return null;
        }

        var buffer = new UnmanagedByteBuffer(bytes.Length);
        _ = buffer.TryAppend(bytes, maxBytes);
        return buffer;
    }

    private static UnmanagedByteBuffer? CopyUtf8(string markup, int maxBytes)
    {
        int length = Encoding.UTF8.GetByteCount(markup);
        if (length == 0 || length > maxBytes)
        {
            return null;
        }

        var buffer = new UnmanagedByteBuffer(length);
        int written = Encoding.UTF8.GetBytes(markup, buffer.GetWritableSpan(length));
        buffer.SetLength(written);
        return buffer;
    }
}
