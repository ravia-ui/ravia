using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Ravia.Cli.Plugins;

namespace Ravia.Tools.Tests.Fixtures;

internal sealed class RecordingPluginFeedClient : IRaviaPluginFeedClient
{
    private readonly IRaviaPluginFeedClient _inner;

    public RecordingPluginFeedClient(IRaviaPluginFeedClient inner)
    {
        _inner = inner;
    }

    public ConcurrentQueue<(string Id, string Version)> FetchedPackages { get; } = new();
    public ConcurrentQueue<string> ListedPackages { get; } = new();
    public ConcurrentQueue<string> SearchedQueries { get; } = new();

    public Task<IReadOnlyList<RaviaPluginFeedSource>> GetConfiguredSourcesAsync(
        string workspaceRoot,
        IReadOnlyList<string>? explicitSources,
        bool offline,
        CancellationToken ct = default) =>
        _inner.GetConfiguredSourcesAsync(workspaceRoot, explicitSources, offline, ct);

    public IReadOnlyList<RaviaPluginFeedSource> FilterSourcesForPackage(
        string packageId,
        IReadOnlyList<RaviaPluginFeedSource> sources,
        out bool blockedBySourceMapping) =>
        _inner.FilterSourcesForPackage(packageId, sources, out blockedBySourceMapping);

    public Task<IReadOnlyList<RaviaPluginPackageIdentity>> ListVersionsAsync(
        string packageId,
        IReadOnlyList<RaviaPluginFeedSource> sources,
        CancellationToken ct = default)
    {
        ListedPackages.Enqueue(packageId);
        return _inner.ListVersionsAsync(packageId, sources, ct);
    }

    public Task<IReadOnlyList<RaviaPluginPackageIdentity>> FindCandidatesAsync(
        string queryOrAlias,
        IReadOnlyList<RaviaPluginFeedSource> sources,
        CancellationToken ct = default)
    {
        SearchedQueries.Enqueue(queryOrAlias);
        return _inner.FindCandidatesAsync(queryOrAlias, sources, ct);
    }

    public Task<RaviaPluginResolvedPackage?> FetchPackageAsync(
        string packageId,
        string exactVersion,
        IReadOnlyList<RaviaPluginFeedSource> sources,
        CancellationToken ct = default)
    {
        FetchedPackages.Enqueue((packageId, exactVersion));
        return _inner.FetchPackageAsync(packageId, exactVersion, sources, ct);
    }
}

internal sealed class M9PluginHttpV3TestHandler : HttpMessageHandler
{
    private readonly string _feedDir;
    private readonly Dictionary<string, HttpStatusCode> _forcedStatusByHost = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Func<HttpResponseMessage>> _forcedResponseByPathContains = new(StringComparer.OrdinalIgnoreCase);

    public M9PluginHttpV3TestHandler(string feedDir)
    {
        _feedDir = feedDir;
    }

    public ConcurrentQueue<Uri> RequestedUris { get; } = new();
    public ConcurrentQueue<string?> AuthorizationHeaders { get; } = new();

    public void ForceStatusForHost(string host, HttpStatusCode status) => _forcedStatusByHost[host] = status;

    public void ForceResponseForPathContaining(string substring, Func<HttpResponseMessage> factory) =>
        _forcedResponseByPathContains[substring] = factory;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Uri uri = request.RequestUri!;
        RequestedUris.Enqueue(uri);
        AuthorizationHeaders.Enqueue(request.Headers.Authorization?.ToString());

        if (_forcedStatusByHost.TryGetValue(uri.Host, out HttpStatusCode forced))
        {
            return Task.FromResult(new HttpResponseMessage(forced));
        }

        foreach (KeyValuePair<string, Func<HttpResponseMessage>> kvp in _forcedResponseByPathContains)
        {
            if (uri.AbsoluteUri.Contains(kvp.Key, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(kvp.Value());
            }
        }

        string baseUrl = $"{uri.Scheme}://{uri.Authority}";
        string path = uri.AbsolutePath;

        if (path.EndsWith("/v3/index.json", StringComparison.OrdinalIgnoreCase))
        {
            string indexJson = $$"""
                {
                  "version": "3.0.0",
                  "resources": [
                    { "@id": "{{baseUrl}}/v3-flatcontainer/", "@type": "PackageBaseAddress/3.0.0" },
                    { "@id": "{{baseUrl}}/v3/search", "@type": "SearchQueryService/3.5.0" }
                  ]
                }
                """;
            return Task.FromResult(JsonResponse(indexJson));
        }

        if (path.Equals("/v3/search", StringComparison.OrdinalIgnoreCase))
        {
            string query = ParseQueryParam(uri.Query, "q") ?? string.Empty;
            using var client = new LocalAndHttpPluginFeedClient();
            var src = new RaviaPluginFeedSource("http-v3", _feedDir, baseUrl, IsLocal: true);
            IReadOnlyList<RaviaPluginPackageIdentity> matches = client.FindCandidatesAsync(query, [src], cancellationToken).GetAwaiter().GetResult();

            var sb = new StringBuilder();
            sb.Append("{\"data\":[");
            for (int i = 0; i < matches.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(',');
                }

                RaviaPluginPackageIdentity m = matches[i];
                sb.Append("{\"id\":");
                sb.Append(JsonSerializer.Serialize(m.Id));
                sb.Append(",\"version\":");
                sb.Append(JsonSerializer.Serialize(m.Version));
                sb.Append(",\"authors\":");
                sb.Append(JsonSerializer.Serialize(string.Join(", ", m.Publishers)));
                sb.Append(",\"description\":");
                sb.Append(JsonSerializer.Serialize(m.Description ?? string.Empty));
                sb.Append('}');
            }

            sb.Append("]}");
            return Task.FromResult(JsonResponse(sb.ToString()));
        }

        if (path.StartsWith("/v3-flatcontainer/", StringComparison.OrdinalIgnoreCase))
        {
            string rel = path["/v3-flatcontainer/".Length..];
            string[] parts = rel.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && string.Equals(parts[1], "index.json", StringComparison.OrdinalIgnoreCase))
            {
                string pkgId = Uri.UnescapeDataString(parts[0]);
                using var client = new LocalAndHttpPluginFeedClient();
                var src = new RaviaPluginFeedSource("http-v3", _feedDir, baseUrl, IsLocal: true);
                IReadOnlyList<RaviaPluginPackageIdentity> versions = client.ListVersionsAsync(pkgId, [src], cancellationToken).GetAwaiter().GetResult();
                if (versions.Count == 0)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                }

                string json = "{\"versions\":[" + string.Join(',', versions.Select(static v => JsonSerializer.Serialize(v.Version))) + "]}";
                return Task.FromResult(JsonResponse(json));
            }

            if (parts.Length == 3 && parts[2].EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase))
            {
                string pkgId = Uri.UnescapeDataString(parts[0]);
                string pkgVer = Uri.UnescapeDataString(parts[1]);
                foreach (string file in Directory.EnumerateFiles(_feedDir, "*.nupkg", SearchOption.AllDirectories))
                {
                    RaviaPluginResolvedPackage pkg = LocalAndHttpPluginFeedClient.InspectNupkgFile(file, "http-v3", baseUrl);
                    if (string.Equals(pkg.Id, pkgId, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(pkg.Version, pkgVer, StringComparison.OrdinalIgnoreCase))
                    {
                        byte[] bytes = File.ReadAllBytes(file);
                        var resp = new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new ByteArrayContent(bytes),
                        };
                        return Task.FromResult(resp);
                    }
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    private static string? ParseQueryParam(string rawQuery, string key)
    {
        string trimmed = rawQuery.StartsWith('?') ? rawQuery[1..] : rawQuery;
        string[] pairs = trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < pairs.Length; i++)
        {
            int eq = pairs[i].IndexOf('=');
            if (eq > 0 && string.Equals(pairs[i][..eq], key, StringComparison.OrdinalIgnoreCase))
            {
                return Uri.UnescapeDataString(pairs[i][(eq + 1)..]);
            }
        }

        return null;
    }
}
