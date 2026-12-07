using System.Reflection;

namespace Ravia.A2Ui;

/// <summary>
/// Resource and recursion limits protecting <see cref="A2UiSession"/> and <see cref="A2UiSurface"/>
/// against untrusted or malformed agent streams.
/// </summary>
public sealed class A2UiLimits
{
    /// <summary>Default shared immutable-style limits instance.</summary>
    public static A2UiLimits Default { get; } = new();

    /// <summary>Maximum allowed UTF-8 byte length of a single incoming JSON message (default <c>2 MiB</c>).</summary>
    public int MaxMessageBytes { get; init; } = 2 * 1024 * 1024;

    /// <summary>Maximum allowed JSON nesting depth (default <c>64</c>).</summary>
    public int MaxJsonDepth { get; init; } = 64;

    /// <summary>Maximum active surfaces retained simultaneously in a single <see cref="A2UiSession"/> (default <c>32</c>).</summary>
    public int MaxActiveSurfaces { get; init; } = 32;

    /// <summary>Maximum components stored in a single surface (default <c>2,048</c>, safely under <c>FrameArena.MaxNodes</c>).</summary>
    public int MaxComponentsPerSurface { get; init; } = 2_048;

    /// <summary>Maximum live container/scalar nodes in a single surface's <see cref="A2UiDataModel"/> (default <c>8,192</c>).</summary>
    public int MaxDataNodesPerSurface { get; init; } = 8_192;

    /// <summary>Maximum component tree nesting depth during rendering (default <c>48</c>, under <c>FrameBuilder.MaxDepth = 64</c>).</summary>
    public int MaxRenderDepth { get; init; } = 48;

    /// <summary>Maximum array items expanded by a <c>ChildList</c> template (default <c>10,000</c>).</summary>
    public int MaxTemplateItems { get; init; } = 10_000;

    /// <summary>Maximum recursive depth when evaluating nested <c>@call</c> expressions (default <c>16</c>).</summary>
    public int MaxFunctionCallDepth { get; init; } = 16;

    /// <summary>Maximum queued background messages awaiting UI-thread <see cref="A2UiSession.FlushPending"/> (default <c>512</c>).</summary>
    public int MaxPendingMessages { get; init; } = 512;

    /// <summary>Maximum aggregate UTF-8 bytes retained in the background pending queue (default <c>8 MiB</c>).</summary>
    public long MaxPendingBytes { get; init; } = 8 * 1024 * 1024;

    /// <summary>Timeout applied to <c>regex</c> validation function execution (default <c>100 ms</c>).</summary>
    public TimeSpan RegexTimeout { get; init; } = TimeSpan.FromMilliseconds(100);
}

/// <summary>
/// Security policy governing media (<c>Image</c>, <c>Video</c>, <c>AudioPlayer</c>) and <c>openUrl</c> URLs.
/// Blocks <c>file://</c>, <c>javascript:</c>, <c>data:</c>, and raw local filesystem paths by default,
/// and supports NativeAOT-safe explicit <c>asset://{packageId}/{logicalPath}</c> package registration.
/// </summary>
public sealed class A2UiUrlPolicy
{
    private readonly Dictionary<string, Assembly> _assetPackages = new(StringComparer.Ordinal);
    private readonly bool _isReadOnly;

    /// <summary>Creates a mutable <see cref="A2UiUrlPolicy"/>.</summary>
    public A2UiUrlPolicy()
    {
    }

    private A2UiUrlPolicy(bool isReadOnly)
    {
        _isReadOnly = isReadOnly;
    }

    /// <summary>Default immutable strict policy allowing only <c>https://</c> and <c>http://</c>.</summary>
    public static A2UiUrlPolicy Default { get; } = new(isReadOnly: true);

    /// <summary>Whether <c>https://</c> URLs are permitted (default <c>true</c>).</summary>
    public bool AllowHttps { get; init; } = true;

    /// <summary>Whether <c>http://</c> URLs are permitted (default <c>true</c>).</summary>
    public bool AllowHttp { get; init; } = true;

    /// <summary>Optional custom resolver for <c>asset://</c> URIs invoked after registered package lookup.</summary>
    public Func<string, ImageSource>? AssetResolver { get; init; }

    /// <summary>Optional predicate to further restrict allowed <see cref="Uri"/> targets (e.g., host allowlists).</summary>
    public Func<Uri, bool>? CustomUriFilter { get; init; }

    /// <summary>
    /// Registers an embedded assembly asset package for NativeAOT-safe runtime <c>asset://{packageId}/{logicalPath}</c>
    /// resolution (blocking <c>..</c> path traversal and unregistered packages).
    /// </summary>
    public A2UiUrlPolicy RegisterAssetPackage(string packageId, Assembly assembly)
    {
        if (_isReadOnly)
        {
            throw new InvalidOperationException(
                "A2UiUrlPolicy.Default is immutable. Construct a new A2UiUrlPolicy instance before registering asset packages.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(packageId);
        ArgumentNullException.ThrowIfNull(assembly);
        _assetPackages[packageId] = assembly;
        return this;
    }

    /// <summary>
    /// Validates a navigation URL for <c>openUrl</c> (allows only configured network schemes; never <c>file://</c>,
    /// <c>javascript:</c>, <c>data:</c>, or <c>asset://</c>).
    /// </summary>
    public bool TryValidateNavigationUri(string? rawUrl, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return false;
        }

        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out Uri? parsed))
        {
            return false;
        }

        if (!IsAllowedNetworkScheme(parsed.Scheme))
        {
            return false;
        }

        if (CustomUriFilter is not null && !CustomUriFilter(parsed))
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    /// <summary>
    /// Validates a media URL (<c>Video</c> or <c>AudioPlayer</c>) against allowed network schemes.
    /// Rejects <c>file://</c>, <c>javascript:</c>, <c>data:</c>, and raw local filesystem paths.
    /// </summary>
    public bool TryValidateMediaUrl(string? rawUrl, out string? validatedUrl)
    {
        validatedUrl = null;
        if (TryValidateNavigationUri(rawUrl, out Uri? uri) && uri is not null)
        {
            validatedUrl = uri.AbsoluteUri;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Resolves an <c>Image</c> URL into a safe <see cref="ImageSource"/>: allows registered
    /// <c>asset://{packageId}/{logicalPath}</c> embedded resources or validated <c>http(s)://</c> URIs,
    /// rejecting <c>file://</c>, <c>data:</c>, <c>javascript:</c>, path traversal, and raw local paths.
    /// </summary>
    public bool TryResolveImageSource(string? rawUrl, out ImageSource source)
    {
        source = ImageSource.None;
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return false;
        }

        string trimmed = rawUrl.Trim();
        if (trimmed.StartsWith("asset://", StringComparison.OrdinalIgnoreCase))
        {
            return TryResolveAssetUri(trimmed, out source);
        }

        if (TryValidateNavigationUri(trimmed, out Uri? uri) && uri is not null)
        {
            source = ImageSource.FromUri(uri.AbsoluteUri);
            return true;
        }

        return false;
    }

    private bool TryResolveAssetUri(string assetUri, out ImageSource source)
    {
        source = ImageSource.None;
        string remainder = assetUri.Substring("asset://".Length);
        int slashIdx = remainder.IndexOf('/');
        if (slashIdx <= 0 || slashIdx >= remainder.Length - 1)
        {
            return false;
        }

        string packageId = remainder.Substring(0, slashIdx);
        string logicalPath = remainder.Substring(slashIdx + 1);
        if (ContainsUnsafePathSegment(logicalPath))
        {
            return false;
        }

        if (_assetPackages.TryGetValue(packageId, out Assembly? assembly))
        {
            source = ImageSource.FromEmbedded(assembly, logicalPath);
            return !source.IsEmpty;
        }

        if (AssetResolver is not null)
        {
            ImageSource resolved = AssetResolver(assetUri);
            if (!resolved.IsEmpty && resolved.Kind != ImageSourceKind.File)
            {
                source = resolved;
                return true;
            }
        }

        return false;
    }

    private bool IsAllowedNetworkScheme(string scheme) =>
        (AllowHttps && string.Equals(scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) ||
        (AllowHttp && string.Equals(scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase));

    private static bool ContainsUnsafePathSegment(string path)
    {
        if (path.IndexOf('\\') >= 0 || path.IndexOf('\0') >= 0)
        {
            return true;
        }

        ReadOnlySpan<char> span = path.AsSpan();
        while (!span.IsEmpty)
        {
            int next = span.IndexOf('/');
            ReadOnlySpan<char> seg = next < 0 ? span : span.Slice(0, next);
            if (seg.IsEmpty || seg.SequenceEqual("..") || seg.SequenceEqual("."))
            {
                return true;
            }

            if (next < 0)
            {
                break;
            }

            span = span.Slice(next + 1);
        }

        return false;
    }
}

/// <summary>
/// Optional pluggable adapter allowing apps (or <c>Ravia.A2Ui.Video</c>) to render native media controls
/// for A2UI Basic Catalog <c>Video</c> and <c>AudioPlayer</c> components without coupling <c>Ravia.A2Ui</c>
/// to media decoding libraries.
/// </summary>
public interface IA2UiMediaAdapter
{
    /// <summary>
    /// Renders an A2UI <c>Video</c> component for a URL already validated by <see cref="A2UiUrlPolicy"/>.
    /// Return <c>true</c> if rendered; return <c>false</c> to fall back to the built-in media card.
    /// </summary>
    bool TryRenderVideo(
        scoped ref FrameBuilder b,
        ComponentId ownerId,
        uint stableKey,
        string validatedUrl,
        string? title,
        in Style containerStyle);

    /// <summary>
    /// Renders an A2UI <c>AudioPlayer</c> component for a URL already validated by <see cref="A2UiUrlPolicy"/>.
    /// Return <c>true</c> if rendered; return <c>false</c> to fall back to the built-in audio transport card.
    /// </summary>
    bool TryRenderAudio(
        scoped ref FrameBuilder b,
        ComponentId ownerId,
        uint stableKey,
        string validatedUrl,
        string? description,
        in Style containerStyle);
}

/// <summary>
/// Host configuration options passed to <see cref="A2UiSurface"/>.
/// </summary>
public sealed class A2UiSurfaceOptions
{
    /// <summary>Default options instance using strict <see cref="A2UiUrlPolicy.Default"/>.</summary>
    public static A2UiSurfaceOptions Default { get; } = new();

    /// <summary>URL security policy applied to <c>Image</c>, <c>Video</c>, <c>AudioPlayer</c>, and <c>openUrl</c>.</summary>
    public A2UiUrlPolicy UrlPolicy { get; init; } = A2UiUrlPolicy.Default;

    /// <summary>Optional handler invoked by the user-activated <c>openUrl</c> Basic Catalog action and Markdown links.</summary>
    public Func<Uri, bool>? OpenUrlHandler { get; init; }

    /// <summary>Optional native media adapter (e.g., <c>RaviaVideoMediaAdapter</c>) for <c>Video</c> and <c>AudioPlayer</c>.</summary>
    public IA2UiMediaAdapter? MediaAdapter { get; set; }

    /// <summary>Optional prefix prepended to component <c>id</c> when emitting <c>TestId</c> metadata.</summary>
    public string? TestIdPrefix { get; init; }

    /// <summary>Default virtualized list viewport max height in logical points when a vertical template list has no explicit height (default <c>360 pt</c>).</summary>
    public float DefaultListMaxHeight { get; init; } = 360f;
}
