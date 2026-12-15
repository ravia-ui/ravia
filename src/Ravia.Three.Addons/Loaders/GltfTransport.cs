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
        if (image ? header is not ("data:image/png;base64" or "data:image/jpeg;base64")
            : header is not ("data:application/octet-stream;base64" or "data:application/gltf-buffer;base64"))
            throw InvalidData();
        if (!Convert.TryFromBase64Chars(descriptor.AsSpan(comma + 1), buffer.GetSpan(), out int length)) throw InvalidData();
        if (image)
        {
            var bytes = buffer.GetSpan()[..length];
            if (header == "data:image/png;base64" ? bytes is not [137, 80, 78, 71, ..] : bytes is not [255, 216, ..])
                throw InvalidData();
        }

        return length;
    }

    private static GltfLoadException InvalidData() => new("InvalidDataUri", "model");
}
