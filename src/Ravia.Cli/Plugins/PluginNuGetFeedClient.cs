using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Ravia.Cli.Commands;

namespace Ravia.Cli.Plugins;

/// <summary>
/// Configured NuGet feed source resolved from <c>NuGet.Config</c> or explicit <c>--source</c> flags.
/// </summary>
/// <param name="Name">Source key name.</param>
/// <param name="Location">Raw local directory path or HTTP(S) v3 <c>index.json</c> location.</param>
/// <param name="DisplayLocation">Credential-redacted location safe for CLI output and JSON reports.</param>
/// <param name="IsLocal">True when backed by a local filesystem directory or NuGet global cache.</param>
/// <param name="Username">Optional in-memory HTTP basic authentication username (never persisted or logged).</param>
/// <param name="Password">Optional in-memory HTTP basic authentication password (never persisted or logged).</param>
/// <param name="CredentialError">Optional redacted error recorded when a non-Windows encrypted password cannot be decrypted.</param>
/// <param name="SourceMappingPatterns">Optional <c>&lt;packageSourceMapping&gt;</c> patterns assigned to this source.</param>
/// <param name="SourceMappingEnabled">True when <c>&lt;packageSourceMapping&gt;</c> filtering is active for this source set.</param>
public sealed record RaviaPluginFeedSource(
    string Name,
    string Location,
    string DisplayLocation,
    bool IsLocal,
    string? Username = null,
    string? Password = null,
    string? CredentialError = null,
    IReadOnlyList<string>? SourceMappingPatterns = null,
    bool SourceMappingEnabled = false);

/// <summary>
/// Lightweight package identity discovered during feed enumeration or candidate search.
/// </summary>
public sealed record RaviaPluginPackageIdentity(
    string Id,
    string Version,
    string SourceName,
    string SourceDisplayLocation,
    IReadOnlyList<string> Publishers,
    string? Description);

/// <summary>
/// Downloaded and inspected <c>.nupkg</c> package metadata including SHA-256 content hash,
/// <c>.nuspec</c> dependencies, and optional <c>ravia/ravia.plugin.json</c> manifest.
/// </summary>
public sealed record RaviaPluginResolvedPackage(
    string Id,
    string Version,
    string ContentHash,
    string SourceName,
    string SourceDisplayLocation,
    IReadOnlyList<string> Publishers,
    IReadOnlyList<string> NuspecDependencyIds,
    RaviaPluginManifestV1? Manifest,
    string? ManifestParseError);

/// <summary>
/// Exception thrown when querying a configured NuGet feed fails with an authentication (<c>401</c>/<c>403</c>),
/// server (<c>5xx</c>), transport, or encrypted-credential error (all URLs redacted).
/// </summary>
public sealed class RaviaPluginFeedException : Exception
{
    /// <summary>Initializes a new <see cref="RaviaPluginFeedException"/>.</summary>
    public RaviaPluginFeedException(string message, HttpStatusCode? statusCode = null, Exception? innerException = null)
        : base(PluginCredentialRedactor.RedactSecrets(message), innerException)
    {
        StatusCode = statusCode;
    }

    /// <summary>Optional HTTP status code associated with the failure.</summary>
    public HttpStatusCode? StatusCode { get; }
}

/// <summary>
/// NuGet feed resolution abstraction supporting local folder feeds, offline global package caches,
/// and NuGet v3 HTTP feeds with <c>NuGet.Config</c> and <c>&lt;packageSourceMapping&gt;</c> support.
/// </summary>
public interface IRaviaPluginFeedClient
{
    /// <summary>Returns ordered active feed sources for <paramref name="workspaceRoot"/>.</summary>
    Task<IReadOnlyList<RaviaPluginFeedSource>> GetConfiguredSourcesAsync(
        string workspaceRoot,
        IReadOnlyList<string>? explicitSources,
        bool offline,
        CancellationToken ct = default);

    /// <summary>Filters <paramref name="sources"/> for <paramref name="packageId"/> honoring <c>&lt;packageSourceMapping&gt;</c>.</summary>
    IReadOnlyList<RaviaPluginFeedSource> FilterSourcesForPackage(
        string packageId,
        IReadOnlyList<RaviaPluginFeedSource> sources,
        out bool blockedBySourceMapping);

    /// <summary>Enumerates all available versions for <paramref name="packageId"/> across <paramref name="sources"/>.</summary>
    Task<IReadOnlyList<RaviaPluginPackageIdentity>> ListVersionsAsync(
        string packageId,
        IReadOnlyList<RaviaPluginFeedSource> sources,
        CancellationToken ct = default);

    /// <summary>Searches configured feeds for candidate packages matching <paramref name="queryOrAlias"/>.</summary>
    Task<IReadOnlyList<RaviaPluginPackageIdentity>> FindCandidatesAsync(
        string queryOrAlias,
        IReadOnlyList<RaviaPluginFeedSource> sources,
        CancellationToken ct = default);

    /// <summary>Fetches and safely inspects the exact <c>.nupkg</c> for (<paramref name="packageId"/>, <paramref name="exactVersion"/>).</summary>
    Task<RaviaPluginResolvedPackage?> FetchPackageAsync(
        string packageId,
        string exactVersion,
        IReadOnlyList<RaviaPluginFeedSource> sources,
        CancellationToken ct = default);
}

/// <summary>
/// Pure-BCL NuGet feed client reading <c>NuGet.Config</c> hierarchies, local flat/hierarchical <c>.nupkg</c>
/// directories, global NuGet caches, and HTTP v3 feeds (<c>PackageBaseAddress/3.0.0</c> + <c>SearchQueryService</c>)
/// with 1 MB decompression safety caps and strict credential redaction.
/// </summary>
public sealed partial class LocalAndHttpPluginFeedClient : IRaviaPluginFeedClient, IDisposable
{
    /// <summary>Maximum allowed decompressed size (1 MB) for <c>.nuspec</c> and <c>ravia/ravia.plugin.json</c> ZIP entries.</summary>
    public const int MaxZipEntryBytes = 1_048_576;

    private readonly HttpClient _httpClient;
    private readonly IDoctorEnvironment _env;
    private readonly Dictionary<string, V3ServiceIndex> _v3IndexCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Initializes a new <see cref="LocalAndHttpPluginFeedClient"/>.</summary>
    public LocalAndHttpPluginFeedClient(HttpMessageHandler? httpMessageHandler = null)
        : this(httpMessageHandler, environment: null)
    {
    }

    internal LocalAndHttpPluginFeedClient(
        HttpMessageHandler? httpMessageHandler,
        IDoctorEnvironment? environment)
    {
        _httpClient = httpMessageHandler is not null
            ? new HttpClient(httpMessageHandler, disposeHandler: false)
            : new HttpClient();
        _httpClient.Timeout = TimeSpan.FromSeconds(30);
        _env = environment ?? SystemDoctorEnvironment.Instance;
    }

    /// <inheritdoc />
    public void Dispose() => _httpClient.Dispose();

    /// <inheritdoc />
    public Task<IReadOnlyList<RaviaPluginFeedSource>> GetConfiguredSourcesAsync(
        string workspaceRoot,
        IReadOnlyList<string>? explicitSources,
        bool offline,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        IReadOnlyList<RaviaPluginFeedSource> sources = ReadConfiguredSources(workspaceRoot, explicitSources, offline, _env);
        return Task.FromResult(sources);
    }

    /// <inheritdoc />
    public IReadOnlyList<RaviaPluginFeedSource> FilterSourcesForPackage(
        string packageId,
        IReadOnlyList<RaviaPluginFeedSource> sources,
        out bool blockedBySourceMapping)
    {
        ArgumentNullException.ThrowIfNull(sources);
        blockedBySourceMapping = false;

        bool anyMappingActive = false;
        for (int i = 0; i < sources.Count; i++)
        {
            if (sources[i].SourceMappingEnabled)
            {
                anyMappingActive = true;
                break;
            }
        }

        if (!anyMappingActive)
        {
            return sources;
        }

        int bestScore = -1;
        var matched = new List<RaviaPluginFeedSource>();

        for (int i = 0; i < sources.Count; i++)
        {
            RaviaPluginFeedSource src = sources[i];
            if (src.SourceMappingPatterns is null || src.SourceMappingPatterns.Count == 0)
            {
                continue;
            }

            int srcBest = -1;
            for (int p = 0; p < src.SourceMappingPatterns.Count; p++)
            {
                int score = MatchPackageSourcePattern(packageId, src.SourceMappingPatterns[p]);
                if (score > srcBest)
                {
                    srcBest = score;
                }
            }

            if (srcBest < 0)
            {
                continue;
            }

            if (srcBest > bestScore)
            {
                bestScore = srcBest;
                matched.Clear();
                matched.Add(src);
            }
            else if (srcBest == bestScore)
            {
                matched.Add(src);
            }
        }

        if (matched.Count == 0)
        {
            blockedBySourceMapping = true;
            return Array.Empty<RaviaPluginFeedSource>();
        }

        return matched;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RaviaPluginPackageIdentity>> ListVersionsAsync(
        string packageId,
        IReadOnlyList<RaviaPluginFeedSource> sources,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageId);
        ArgumentNullException.ThrowIfNull(sources);

        var results = new List<RaviaPluginPackageIdentity>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < sources.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            RaviaPluginFeedSource source = sources[i];
            if (source.IsLocal)
            {
                List<RaviaPluginPackageIdentity> localVersions = ListLocalVersions(packageId, source);
                for (int j = 0; j < localVersions.Count; j++)
                {
                    if (seen.Add(localVersions[j].Version))
                    {
                        results.Add(localVersions[j]);
                    }
                }
            }
            else
            {
                List<RaviaPluginPackageIdentity> remoteVersions = await ListHttpV3VersionsAsync(packageId, source, ct).ConfigureAwait(false);
                for (int j = 0; j < remoteVersions.Count; j++)
                {
                    if (seen.Add(remoteVersions[j].Version))
                    {
                        results.Add(remoteVersions[j]);
                    }
                }
            }
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RaviaPluginPackageIdentity>> FindCandidatesAsync(
        string queryOrAlias,
        IReadOnlyList<RaviaPluginFeedSource> sources,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sources);
        if (string.IsNullOrWhiteSpace(queryOrAlias))
        {
            return Array.Empty<RaviaPluginPackageIdentity>();
        }

        var byId = new Dictionary<string, RaviaPluginPackageIdentity>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < sources.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            RaviaPluginFeedSource source = sources[i];
            List<RaviaPluginPackageIdentity> found = source.IsLocal
                ? FindLocalCandidates(queryOrAlias.Trim(), source)
                : await FindHttpV3CandidatesAsync(queryOrAlias.Trim(), source, ct).ConfigureAwait(false);

            for (int j = 0; j < found.Count; j++)
            {
                RaviaPluginPackageIdentity cand = found[j];
                if (!byId.TryGetValue(cand.Id, out RaviaPluginPackageIdentity? existing))
                {
                    byId[cand.Id] = cand;
                }
                else if (RaviaSemVer.TryParse(cand.Version, out RaviaSemVer candVer) &&
                         RaviaSemVer.TryParse(existing.Version, out RaviaSemVer existVer) &&
                         candVer.CompareTo(existVer) > 0)
                {
                    byId[cand.Id] = cand;
                }
            }
        }

        List<RaviaPluginPackageIdentity> ordered = byId.Values.ToList();
        ordered.Sort(static (a, b) => string.CompareOrdinal(a.Id, b.Id));
        return ordered;
    }

    /// <inheritdoc />
    public async Task<RaviaPluginResolvedPackage?> FetchPackageAsync(
        string packageId,
        string exactVersion,
        IReadOnlyList<RaviaPluginFeedSource> sources,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageId);
        ArgumentException.ThrowIfNullOrWhiteSpace(exactVersion);
        ArgumentNullException.ThrowIfNull(sources);

        for (int i = 0; i < sources.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            RaviaPluginFeedSource source = sources[i];
            RaviaPluginResolvedPackage? resolved = source.IsLocal
                ? FetchLocalPackage(packageId, exactVersion, source)
                : await FetchHttpV3PackageAsync(packageId, exactVersion, source, ct).ConfigureAwait(false);

            if (resolved is not null)
            {
                return resolved;
            }
        }

        return null;
    }

    private async Task<List<RaviaPluginPackageIdentity>> ListHttpV3VersionsAsync(
        string packageId,
        RaviaPluginFeedSource source,
        CancellationToken ct)
    {
        V3ServiceIndex index = await GetV3ServiceIndexAsync(source, ct).ConfigureAwait(false);
        string idLower = packageId.ToLowerInvariant();
        string url = $"{index.PackageBaseAddress}{Uri.EscapeDataString(idLower)}/index.json";

        using HttpResponseMessage response = await SendGetAsync(url, source, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return new List<RaviaPluginPackageIdentity>();
        }

        EnsureSuccessOrThrow(response, url, source);
        string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using JsonDocument doc = ParseFeedJsonOrThrow(json, url, source);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new RaviaPluginFeedException(
                $"NuGet feed '{source.Name}' ({PluginCredentialRedactor.SanitizeFeedSourceForDisplay(url)}) returned a non-object JSON payload.");
        }

        var versions = new List<RaviaPluginPackageIdentity>();
        if (doc.RootElement.TryGetProperty("versions", out JsonElement versionsElem) &&
            versionsElem.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in versionsElem.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                string? v = item.GetString();
                if (!string.IsNullOrWhiteSpace(v))
                {
                    versions.Add(new RaviaPluginPackageIdentity(
                        packageId,
                        v,
                        source.Name,
                        source.DisplayLocation,
                        Array.Empty<string>(),
                        null));
                }
            }
        }

        return versions;
    }

    private async Task<List<RaviaPluginPackageIdentity>> FindHttpV3CandidatesAsync(
        string query,
        RaviaPluginFeedSource source,
        CancellationToken ct)
    {
        V3ServiceIndex index = await GetV3ServiceIndexAsync(source, ct).ConfigureAwait(false);
        if (string.IsNullOrEmpty(index.SearchQueryService))
        {
            return new List<RaviaPluginPackageIdentity>();
        }

        string sep = index.SearchQueryService.Contains('?', StringComparison.Ordinal) ? "&" : "?";
        string url = $"{index.SearchQueryService}{sep}q={Uri.EscapeDataString(query)}&prerelease=true&take=20";

        using HttpResponseMessage response = await SendGetAsync(url, source, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return new List<RaviaPluginPackageIdentity>();
        }

        EnsureSuccessOrThrow(response, url, source);
        string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using JsonDocument doc = ParseFeedJsonOrThrow(json, url, source);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new RaviaPluginFeedException(
                $"NuGet feed '{source.Name}' ({PluginCredentialRedactor.SanitizeFeedSourceForDisplay(url)}) returned a non-object JSON payload.");
        }

        var results = new List<RaviaPluginPackageIdentity>();
        if (doc.RootElement.TryGetProperty("data", out JsonElement dataElem) &&
            dataElem.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in dataElem.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string? id = TryGetStringProperty(item, "id");
                string? ver = TryGetStringProperty(item, "version");
                string? desc = TryGetStringProperty(item, "description");
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(ver))
                {
                    continue;
                }

                var pubs = new List<string>();
                ReadPublishersFromJson(item, "authors", pubs);
                ReadPublishersFromJson(item, "owners", pubs);

                results.Add(new RaviaPluginPackageIdentity(
                    id,
                    ver,
                    source.Name,
                    source.DisplayLocation,
                    pubs,
                    desc));
            }
        }

        return results;
    }

    private async Task<RaviaPluginResolvedPackage?> FetchHttpV3PackageAsync(
        string packageId,
        string exactVersion,
        RaviaPluginFeedSource source,
        CancellationToken ct)
    {
        V3ServiceIndex index = await GetV3ServiceIndexAsync(source, ct).ConfigureAwait(false);
        string idLower = packageId.ToLowerInvariant();
        string verLower = exactVersion.ToLowerInvariant();
        string url = $"{index.PackageBaseAddress}{Uri.EscapeDataString(idLower)}/{Uri.EscapeDataString(verLower)}/{Uri.EscapeDataString(idLower)}.{Uri.EscapeDataString(verLower)}.nupkg";

        using HttpResponseMessage response = await SendGetAsync(url, source, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        EnsureSuccessOrThrow(response, url, source);
        byte[] bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        RaviaPluginResolvedPackage pkg;
        try
        {
            pkg = InspectNupkgBytes(bytes, source.Name, source.DisplayLocation);
        }
        catch (InvalidDataException ex)
        {
            throw new RaviaPluginFeedException(
                $"NuGet feed '{source.Name}' ({PluginCredentialRedactor.SanitizeFeedSourceForDisplay(url)}) returned a corrupt package archive: {PluginCredentialRedactor.RedactSecrets(ex.Message)}",
                innerException: ex);
        }

        if (string.IsNullOrEmpty(pkg.ManifestParseError) &&
            (!string.Equals(pkg.Id, packageId, StringComparison.OrdinalIgnoreCase) ||
             !string.Equals(pkg.Version, exactVersion, StringComparison.Ordinal)))
        {
            return pkg with
            {
                ManifestParseError = $"Package .nuspec identity ({pkg.Id} {pkg.Version}) does not match requested package ({packageId} {exactVersion}).",
            };
        }

        return pkg;
    }

    private async Task<V3ServiceIndex> GetV3ServiceIndexAsync(RaviaPluginFeedSource source, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(source.CredentialError))
        {
            throw new RaviaPluginFeedException(source.CredentialError);
        }

        if (_v3IndexCache.TryGetValue(source.Location, out V3ServiceIndex? cached))
        {
            return cached;
        }

        using HttpResponseMessage response = await SendGetAsync(source.Location, source, ct).ConfigureAwait(false);
        EnsureSuccessOrThrow(response, source.Location, source);

        string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using JsonDocument doc = ParseFeedJsonOrThrow(json, source.Location, source);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new RaviaPluginFeedException(
                $"NuGet v3 service index at '{source.DisplayLocation}' returned a non-object JSON payload.");
        }

        string? packageBase = null;
        string? searchUrl = null;
        if (doc.RootElement.TryGetProperty("resources", out JsonElement resources) &&
            resources.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement res in resources.EnumerateArray())
            {
                if (res.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string? type = TryGetStringProperty(res, "@type");
                string? id = TryGetStringProperty(res, "@id");
                if (string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                if (packageBase is null && type.StartsWith("PackageBaseAddress/3.0.0", StringComparison.OrdinalIgnoreCase))
                {
                    packageBase = id.EndsWith('/') ? id : id + "/";
                }
                else if (type.StartsWith("SearchQueryService/3.5.0", StringComparison.OrdinalIgnoreCase))
                {
                    searchUrl = id;
                }
                else if (searchUrl is null && type.StartsWith("SearchQueryService", StringComparison.OrdinalIgnoreCase))
                {
                    searchUrl = id;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(packageBase))
        {
            throw new RaviaPluginFeedException(
                $"NuGet v3 service index at '{source.DisplayLocation}' does not advertise PackageBaseAddress/3.0.0.");
        }

        var resolved = new V3ServiceIndex(packageBase, searchUrl);
        _v3IndexCache[source.Location] = resolved;
        return resolved;
    }

    private async Task<HttpResponseMessage> SendGetAsync(string url, RaviaPluginFeedSource source, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(source.CredentialError))
        {
            throw new RaviaPluginFeedException(source.CredentialError);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrEmpty(source.Username) || !string.IsNullOrEmpty(source.Password))
        {
            string rawCreds = $"{source.Username ?? string.Empty}:{source.Password ?? string.Empty}";
            string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(rawCreds));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", encoded);
        }

        try
        {
            return await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new RaviaPluginFeedException(
                $"Failed to contact NuGet feed '{source.Name}' ({PluginCredentialRedactor.SanitizeFeedSourceForDisplay(url)}): {PluginCredentialRedactor.RedactSecrets(ex.Message)}",
                ex.StatusCode,
                ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new RaviaPluginFeedException(
                $"Timed out contacting NuGet feed '{source.Name}' ({PluginCredentialRedactor.SanitizeFeedSourceForDisplay(url)}).",
                null,
                ex);
        }
    }

    private static void EnsureSuccessOrThrow(HttpResponseMessage response, string url, RaviaPluginFeedSource source)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        string safeUrl = PluginCredentialRedactor.SanitizeFeedSourceForDisplay(url);
        int code = (int)response.StatusCode;
        string hint = response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
            ? " Check NuGet.Config <packageSourceCredentials> or feed authentication."
            : string.Empty;
        throw new RaviaPluginFeedException(
            $"NuGet feed '{source.Name}' ({safeUrl}) returned HTTP {code} ({response.StatusCode}).{hint}",
            response.StatusCode);
    }

    private static string? TryGetStringProperty(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out JsonElement el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;

    private static JsonDocument ParseFeedJsonOrThrow(string json, string url, RaviaPluginFeedSource source)
    {
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new RaviaPluginFeedException(
                $"NuGet feed '{source.Name}' ({PluginCredentialRedactor.SanitizeFeedSourceForDisplay(url)}) returned malformed JSON: {PluginCredentialRedactor.RedactSecrets(ex.Message)}",
                innerException: ex);
        }
    }


    private static void ReadPublishersFromJson(JsonElement item, string propertyName, List<string> target)
    {
        if (!item.TryGetProperty(propertyName, out JsonElement prop))
        {
            return;
        }

        if (prop.ValueKind == JsonValueKind.String)
        {
            AddSplitPublishers(prop.GetString(), target);
        }
        else if (prop.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement el in prop.EnumerateArray())
            {
                AddSplitPublishers(el.GetString(), target);
            }
        }
    }


    private sealed record V3ServiceIndex(string PackageBaseAddress, string? SearchQueryService);
}
