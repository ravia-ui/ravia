using Ravia.Three.Loaders;

namespace Ravia.Three.Addons.Loaders;

internal readonly record struct ModelAddress(string Package, string Path, Uri? Remote)
{
    internal string Location => Remote?.GetLeftPart(UriPartial.Path) ?? $"asset://{Package}/{Path}";

    internal static ModelAddress Resolve(string raw, ModelAddress? parent = null)
    {
        if (raw.Length is 0 or > 8192 || raw.StartsWith('/') || raw.Contains('\\') ||
            raw.Contains('#') || raw.Any(char.IsControl) || raw != raw.Trim())
            throw Invalid();

        int delimiter = raw.IndexOf("://", StringComparison.Ordinal);
        string package = parent?.Package ?? string.Empty;
        Uri? origin = parent?.Remote;
        string path = raw;
        if (delimiter > 0)
        {
            int slash = raw.IndexOf('/', delimiter + 3);
            if (slash < 0) throw Invalid();
            string authority = raw[(delimiter + 3)..slash];
            if (authority.Length == 0 || authority.IndexOfAny(['%', '@', '?']) >= 0) throw Invalid();
            path = raw[(slash + 1)..];
            if (raw.StartsWith("asset://", StringComparison.OrdinalIgnoreCase))
            {
                if (authority is "." or ".." || authority.Contains(':') || origin is not null ||
                    (parent.HasValue && !string.Equals(authority, package, StringComparison.OrdinalIgnoreCase)))
                    throw Invalid();
                package = authority;
            }
            else
            {
                if (!Uri.TryCreate(raw, UriKind.Absolute, out var remote) ||
                    remote.Scheme is not ("http" or "https") || remote.UserInfo.Length != 0 ||
                    (parent.HasValue && (origin is null || origin.Scheme != remote.Scheme ||
                        origin.IdnHost != remote.IdnHost || origin.Port != remote.Port))) throw Invalid();
                origin = remote;
            }
        }
        else
        {
            if (parent is null || raw.Contains(':')) throw Invalid();
            string previous = parent.Value.Path;
            path = previous[..(previous.LastIndexOf('/') + 1)] + raw;
        }

        int query = path.IndexOf('?');
        if (query >= 0)
        {
            if (origin is null) throw Invalid();
            path = path[..query];
        }

        var parts = new List<string>();
        foreach (string segment in path.Split('/'))
        {
            if (segment == ".") continue;
            if (segment == "..")
            {
                if (parts.Count == 0) throw Invalid();
                parts.RemoveAt(parts.Count - 1);
                continue;
            }

            string decoded = Uri.UnescapeDataString(segment);
            if (decoded is "" or "." or ".." || decoded.IndexOfAny(['/', '\\', '%', ':', '?', '#']) >= 0 ||
                decoded.Any(char.IsControl)) throw Invalid();
            parts.Add(decoded);
        }

        if (parts.Count == 0) throw Invalid();
        if (origin is not null && delimiter < 0)
        {
            var resolved = new Uri(origin, raw);
            if (resolved.Scheme != origin.Scheme || resolved.IdnHost != origin.IdnHost || resolved.Port != origin.Port)
                throw Invalid();
            origin = resolved;
        }

        return new ModelAddress(package, string.Join('/', parts), origin);
    }

    private static GltfLoadException Invalid() => new("InvalidSource", "model");
}

internal sealed class GltfTransport(ModelAssetOpen assets, HttpClient? http)
{
    internal async Task<int> ReadAsync(ModelAddress address, AssetBuffer buffer, Action<int> received, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            if (address.Remote is not { } uri)
            {
                using var input = assets(address.Package, address.Path) ?? throw new GltfLoadException("MissingAsset", address.Location);
                return await ReadStreamAsync(input, buffer, received, timeout.Token).ConfigureAwait(false);
            }

            if (http is null) throw new GltfLoadException("HttpDisabled", address.Location);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (response.RequestMessage?.RequestUri != uri || !response.IsSuccessStatusCode)
                throw new GltfLoadException("HttpFailure", address.Location);
            using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            return await ReadStreamAsync(stream, buffer, received, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new GltfLoadException("Timeout", address.Location);
        }
    }

    /// <summary>
    /// Reads exactly <paramref name="length"/> bytes at <paramref name="start"/> of <paramref name="address"/> into
    /// the start of <paramref name="buffer"/> (plan F3a-3 K12 re-open: only the image's range, never the whole file
    /// per image). HTTP asks for the range and skips to it when the server ignores the request. With
    /// <paramref name="whole"/> the file must be exactly <paramref name="length"/> bytes long. A short or longer file
    /// throws <see cref="AssetFailure"/> status 3 (changed); a range larger than the buffer status 5.
    /// </summary>
    internal async Task ReadRangeAsync(
        ModelAddress address, AssetBuffer buffer, long start, int length, bool whole, CancellationToken token)
    {
        if (start < 0 || length <= 0 || (whole && start != 0)) throw new AssetFailure(3, string.Empty);
        if (length > buffer.Length) throw new AssetFailure(5, string.Empty);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            if (address.Remote is not { } uri)
            {
                using var input = assets(address.Package, address.Path) ?? throw new GltfLoadException("MissingAsset", address.Location);
                if (input.CanSeek)
                {
                    if (whole ? input.Length != length : input.Length < start + length) throw new AssetFailure(3, string.Empty);
                    input.Seek(start, SeekOrigin.Begin);
                    await ReadExactAsync(input, buffer, 0, length, whole, timeout.Token).ConfigureAwait(false);
                }
                else
                {
                    await ReadExactAsync(input, buffer, start, length, whole, timeout.Token).ConfigureAwait(false);
                }

                return;
            }

            if (http is null) throw new GltfLoadException("HttpDisabled", address.Location);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            if (!whole) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(start, start + length - 1);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (response.RequestMessage?.RequestUri != uri || !response.IsSuccessStatusCode)
                throw new GltfLoadException("HttpFailure", address.Location);
            // 206 must carry exactly the requested range; 200 (range ignored) streams the file from its start.
            bool partial = response.StatusCode == System.Net.HttpStatusCode.PartialContent;
            if (partial && (response.Content.Headers.ContentRange is not { } range ||
                    range.From != start || range.To != start + length - 1))
                throw new AssetFailure(3, string.Empty);
            long skip = partial ? 0 : start;

            using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            await ReadExactAsync(stream, buffer, skip, length, whole || partial, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new GltfLoadException("Timeout", address.Location);
        }
    }

    /// <summary>Skips <paramref name="skip"/> bytes, then reads exactly <paramref name="length"/>; with <paramref name="end"/> the stream must end there.</summary>
    private static async Task ReadExactAsync(Stream stream, AssetBuffer buffer, long skip, int length, bool end, CancellationToken token)
    {
        while (skip > 0)
        {
            int bytes = await stream.ReadAsync(buffer.Memory[..(int)Math.Min(65536, Math.Min(skip, buffer.Length))], token).ConfigureAwait(false);
            if (bytes == 0) throw new AssetFailure(3, string.Empty);
            skip -= bytes;
        }

        int read = 0;
        while (read < length)
        {
            int bytes = await stream.ReadAsync(buffer.Memory.Slice(read, Math.Min(65536, length - read)), token).ConfigureAwait(false);
            if (bytes == 0) throw new AssetFailure(3, string.Empty);
            read += bytes;
        }

        if (end && await stream.ReadAsync(new byte[1], token).ConfigureAwait(false) != 0) throw new AssetFailure(3, string.Empty);
    }

    private static async Task<int> ReadStreamAsync(Stream stream, AssetBuffer buffer, Action<int> received, CancellationToken token)
    {
        int length = 0;
        while (length < buffer.Length)
        {
            token.ThrowIfCancellationRequested();
            int bytes = await stream.ReadAsync(buffer.Memory.Slice(length, Math.Min(65536, buffer.Length - length)), token).ConfigureAwait(false);
            if (bytes == 0) return length;
            length += bytes;
            received(bytes);
        }

        throw new AssetFailure(5, string.Empty);
    }

    internal static int Decode(string descriptor, int start, AssetBuffer buffer)
    {
        int comma = descriptor.IndexOf(',', start);
        if (comma < 0 || comma - start > 64) throw InvalidData();
        string header = descriptor[start..comma];
        bool image = descriptor.StartsWith("image\n", StringComparison.Ordinal);
        if (image ? header is not ("data:image/png;base64" or "data:image/jpeg;base64" or "data:image/ktx2;base64")
            : header is not ("data:application/octet-stream;base64" or "data:application/gltf-buffer;base64"))
            throw InvalidData();
        if (!Convert.TryFromBase64Chars(descriptor.AsSpan(comma + 1), buffer.GetSpan(), out int length)) throw InvalidData();
        if (image)
        {
            var bytes = buffer.GetSpan()[..length];
            bool valid = header switch
            {
                "data:image/png;base64" => bytes is [137, 80, 78, 71, ..],
                "data:image/jpeg;base64" => bytes is [255, 216, ..],
                _ => GltfKtx2Images.IsKtx2(bytes),
            };
            if (!valid) throw InvalidData();
        }

        return length;
    }

    private static GltfLoadException InvalidData() => new("InvalidDataUri", "model");
}
