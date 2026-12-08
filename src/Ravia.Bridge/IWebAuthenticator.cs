using System.Diagnostics.CodeAnalysis;

namespace Ravia.Bridge;

/// <summary>
/// Configuration options for <see cref="IWebAuthenticator.AuthenticateAsync"/> (OAuth2 / OIDC PKCE).
/// </summary>
/// <param name="AuthorizeUri">Absolute HTTP(S) authorization endpoint URI.</param>
/// <param name="CallbackUri">Absolute callback redirect URI (custom scheme on macOS/iOS/Android).</param>
/// <param name="PreferEphemeralSession">
/// When <c>true</c>, requests an ephemeral browser session that does not share persistent cookies
/// (e.g., Apple <c>ASWebAuthenticationSession.prefersEphemeralWebBrowserSession</c>).
/// </param>
public readonly record struct WebAuthenticatorOptions(
    Uri AuthorizeUri,
    Uri CallbackUri,
    bool PreferEphemeralSession = false)
{
    /// <summary>True when both <see cref="AuthorizeUri"/> and <see cref="CallbackUri"/> are valid absolute URIs.</summary>
    public bool IsValid =>
        AuthorizeUri is { IsAbsoluteUri: true } &&
        (string.Equals(AuthorizeUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(AuthorizeUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)) &&
        CallbackUri is { IsAbsoluteUri: true } &&
        !string.IsNullOrWhiteSpace(CallbackUri.Scheme);
}

/// <summary>Outcome status returned by <see cref="IWebAuthenticator.AuthenticateAsync"/>.</summary>
public enum WebAuthenticatorStatus : byte
{
    /// <summary>Authentication completed and returned a callback URI.</summary>
    Success = 0,

    /// <summary>User dismissed the authentication sheet or the call was cancelled.</summary>
    Cancelled = 1,

    /// <summary>Web authentication is unavailable on the current platform or host.</summary>
    Unavailable = 2,

    /// <summary>Request options were invalid (e.g., missing/non-HTTP authorize URI or unsupported callback scheme).</summary>
    InvalidRequest = 3,

    /// <summary>Platform authentication session failed.</summary>
    Error = 4,
}

/// <summary>
/// Outcome returned by <see cref="IWebAuthenticator.AuthenticateAsync"/>.
/// </summary>
/// <param name="Status">Authentication outcome status.</param>
/// <param name="CallbackUri">Callback redirect URI returned on <see cref="WebAuthenticatorStatus.Success"/>.</param>
/// <param name="ErrorMessage">Optional diagnostic message on failure.</param>
public readonly record struct WebAuthenticatorResult(
    WebAuthenticatorStatus Status,
    Uri? CallbackUri = null,
    string? ErrorMessage = null)
{
    /// <summary>Creates a successful result carrying <paramref name="callbackUri"/>.</summary>
    public static WebAuthenticatorResult Succeeded(Uri callbackUri)
    {
        ArgumentNullException.ThrowIfNull(callbackUri);
        return new WebAuthenticatorResult(WebAuthenticatorStatus.Success, callbackUri);
    }

    /// <summary>
    /// Extracts a URL-decoded parameter named <paramref name="name"/> from <see cref="CallbackUri"/>'s
    /// query string (falling back to URL fragment parameters such as implicit OAuth tokens).
    /// </summary>
    public bool TryGetQueryParameter(
        string name,
        [MaybeNullWhen(false)] out string value)
    {
        value = null;
        if (string.IsNullOrEmpty(name) || CallbackUri is null)
        {
            return false;
        }

        if (TryExtractParameter(CallbackUri.Query, '?', name, out string? found))
        {
            value = found;
            return true;
        }

        if (TryExtractParameter(CallbackUri.Fragment, '#', name, out string? fragmentFound))
        {
            value = fragmentFound;
            return true;
        }

        return false;
    }

    private static bool TryExtractParameter(
        string raw,
        char leadingPrefix,
        string name,
        [MaybeNullWhen(false)] out string value)
    {
        value = null;
        if (string.IsNullOrEmpty(raw))
        {
            return false;
        }

        ReadOnlySpan<char> span = raw.AsSpan();
        if (span.Length > 0 && span[0] == leadingPrefix)
        {
            span = span[1..];
        }

        while (!span.IsEmpty)
        {
            int amp = span.IndexOf('&');
            ReadOnlySpan<char> pair = amp >= 0 ? span[..amp] : span;
            span = amp >= 0 ? span[(amp + 1)..] : ReadOnlySpan<char>.Empty;
            if (pair.IsEmpty)
            {
                continue;
            }

            int eq = pair.IndexOf('=');
            ReadOnlySpan<char> rawKey = eq >= 0 ? pair[..eq] : pair;
            ReadOnlySpan<char> rawVal = eq >= 0 ? pair[(eq + 1)..] : ReadOnlySpan<char>.Empty;
            string decodedKey = DecodeComponent(rawKey);
            if (string.Equals(decodedKey, name, StringComparison.Ordinal))
            {
                value = DecodeComponent(rawVal);
                return true;
            }
        }

        return false;
    }

    private static string DecodeComponent(ReadOnlySpan<char> raw)
    {
        if (raw.IsEmpty)
        {
            return string.Empty;
        }

        string text = raw.Contains('+') ? raw.ToString().Replace('+', ' ') : raw.ToString();
        return Uri.UnescapeDataString(text);
    }
}

/// <summary>
/// NativeAOT-safe browser authentication session capability (OAuth2 / OIDC PKCE via
/// <c>ASWebAuthenticationSession</c> on Apple or Chrome Custom Tabs on Android).
/// </summary>
public interface IWebAuthenticator
{
    /// <summary>True when web authentication sessions are supported on the active host.</summary>
    bool IsSupported { get; }

    /// <summary>Starts an interactive web authentication flow and awaits the callback URI.</summary>
    ValueTask<WebAuthenticatorResult> AuthenticateAsync(
        WebAuthenticatorOptions options,
        CancellationToken cancellationToken = default);
}
