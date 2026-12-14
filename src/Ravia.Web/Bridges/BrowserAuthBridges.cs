using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Ravia.Bridge;

namespace Ravia.Web.Bridges;

internal static class BrowserOperationIds
{
    private static int s_next;

    public static int Next()
    {
        int id = Interlocked.Increment(ref s_next);
        return id <= 0 ? Interlocked.Increment(ref s_next) : id;
    }
}

/// <summary>Flow mode for <see cref="BrowserWebAuthenticator"/>.</summary>
public enum BrowserAuthFlowMode : byte
{
    /// <summary>Opens a popup and falls back to same-tab navigation if the browser blocks the popup.</summary>
    PopupWithRedirectFallback = 0,

    /// <summary>Uses a popup window exclusively, failing with an error if blocked.</summary>
    PopupOnly = 1,

    /// <summary>Persists pending CSRF state in <c>sessionStorage</c> and navigates the active tab directly.</summary>
    RedirectOnly = 2,
}

/// <summary>Configuration options for <see cref="BrowserWebAuthenticator"/>.</summary>
/// <param name="Mode">Preferred OAuth popup / redirect flow mode.</param>
/// <param name="Timeout">Maximum time to wait for a popup callback (defaults to 5 minutes).</param>
/// <param name="ScrubUrlOnRedirect">When <c>true</c> (default), strips OAuth codes/tokens via <c>history.replaceState</c>.</param>
/// <param name="History">Optional <see cref="IBrowserHistory"/> kept in sync when scrubbing callback URLs.</param>
public readonly record struct BrowserWebAuthenticatorOptions(
    BrowserAuthFlowMode Mode = BrowserAuthFlowMode.PopupWithRedirectFallback,
    TimeSpan? Timeout = null,
    bool ScrubUrlOnRedirect = true,
    IBrowserHistory? History = null)
{
    /// <summary>Creates default web authenticator options (popup with redirect fallback and URL scrubbing enabled).</summary>
    public BrowserWebAuthenticatorOptions()
        : this(BrowserAuthFlowMode.PopupWithRedirectFallback, null, true, null)
    {
    }

    /// <summary>Effective popup timeout in milliseconds (clamped between 5 s and 15 min; defaults to 5 min).</summary>
    public int EffectiveTimeoutMs =>
        Timeout is { Ticks: > 0 } t
            ? (int)Math.Clamp(t.TotalMilliseconds, 5_000, 900_000)
            : 300_000;
}

/// <summary>Configuration options for <see cref="BrowserWebAuthnBiometrics"/>.</summary>
/// <param name="RpId">Optional WebAuthn Relying Party ID (defaults to current browser hostname).</param>
/// <param name="RpName">Optional WebAuthn Relying Party display name.</param>
/// <param name="ChallengeBase64Url">Optional server-issued Base64url challenge; generates random 32-byte challenge when omitted.</param>
/// <param name="AllowCredentialIds">Optional list of Base64url credential IDs permitted for assertion.</param>
/// <param name="AllowLocalPasskeyEnrollment">When <c>true</c>, creates a local origin-scoped platform credential via <c>navigator.credentials.create</c> if none is stored yet.</param>
public readonly record struct BrowserWebAuthnOptions(
    string? RpId = null,
    string? RpName = null,
    string? ChallengeBase64Url = null,
    string[]? AllowCredentialIds = null,
    bool AllowLocalPasskeyEnrollment = false);

/// <summary>
/// Pure C# OAuth2 / OIDC callback URL parser and token scrubber shared between
/// <see cref="BrowserWebAuthenticator"/> and <see cref="BrowserDeepLinkService"/>.
/// </summary>
public static class BrowserOAuthUrlScrubber
{
    private static readonly string[] s_sensitiveParams =
    [
        "code",
        "state",
        "access_token",
        "id_token",
        "token_type",
        "expires_in",
        "session_state",
        "error",
        "error_description",
        "error_uri",
    ];

    /// <summary>
    /// Removes sensitive OAuth2/OIDC query and fragment parameters from <paramref name="url"/> while
    /// preserving unrelated query parameters and non-token hash anchors.
    /// </summary>
    public static bool TryScrubSensitiveParams(
        string? url,
        [MaybeNullWhen(false)] out string scrubbedUrl,
        out bool hadSensitiveParams)
    {
        hadSensitiveParams = false;
        if (string.IsNullOrWhiteSpace(url))
        {
            scrubbedUrl = null;
            return false;
        }

        int hashIdx = url.IndexOf('#');
        string beforeHash = hashIdx >= 0 ? url[..hashIdx] : url;
        string fragment = hashIdx >= 0 ? url[(hashIdx + 1)..] : string.Empty;

        int queryIdx = beforeHash.IndexOf('?');
        string pathPart = queryIdx >= 0 ? beforeHash[..queryIdx] : beforeHash;
        string query = queryIdx >= 0 ? beforeHash[(queryIdx + 1)..] : string.Empty;

        string cleanQuery = FilterParamList(query, out bool queryHadSensitive);
        string cleanFragment = fragment;
        bool fragmentHadSensitive = false;
        if (!string.IsNullOrEmpty(fragment) && fragment.Contains('='))
        {
            cleanFragment = FilterParamList(fragment, out fragmentHadSensitive);
        }

        hadSensitiveParams = queryHadSensitive || fragmentHadSensitive;
        if (!hadSensitiveParams)
        {
            scrubbedUrl = url;
            return true;
        }

        var sb = new StringBuilder(url.Length);
        sb.Append(pathPart);
        if (!string.IsNullOrEmpty(cleanQuery))
        {
            sb.Append('?').Append(cleanQuery);
        }

        if (!string.IsNullOrEmpty(cleanFragment))
        {
            sb.Append('#').Append(cleanFragment);
        }

        scrubbedUrl = sb.ToString();
        return true;
    }

    /// <summary>Extracts a URL-decoded parameter from <paramref name="uri"/>'s query or fragment.</summary>
    public static bool TryExtractParameter(Uri uri, string name, [MaybeNullWhen(false)] out string value)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return WebAuthenticatorResult.Succeeded(uri).TryGetQueryParameter(name, out value);
    }

    /// <summary>Returns <c>true</c> if <paramref name="name"/> is a sensitive OAuth/OIDC callback parameter.</summary>
    public static bool IsSensitiveParameterName(ReadOnlySpan<char> name)
    {
        for (int i = 0; i < s_sensitiveParams.Length; i++)
        {
            if (name.Equals(s_sensitiveParams[i].AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string FilterParamList(string raw, out bool removedAny)
    {
        removedAny = false;
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(raw.Length);
        ReadOnlySpan<char> span = raw.AsSpan();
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
            ReadOnlySpan<char> keySpan = eq >= 0 ? pair[..eq] : pair;
            string decodedKey = Uri.UnescapeDataString(keySpan.Contains('+') ? keySpan.ToString().Replace('+', ' ') : keySpan.ToString());
            if (IsSensitiveParameterName(decodedKey.AsSpan()))
            {
                removedAny = true;
                continue;
            }

            if (sb.Length > 0)
            {
                sb.Append('&');
            }

            sb.Append(pair);
        }

        return sb.ToString();
    }
}

/// <summary>
/// Browser <see cref="IWebAuthenticator"/> implementing OIDC PKCE popup and same-tab redirect flows
/// with strict <c>event.origin</c> &amp; CSRF <c>state</c> validation, <c>COOP</c>-safe <c>BroadcastChannel</c>
/// completion, <c>sessionStorage</c> pending-state persistence across same-tab redirects, and immediate
/// <see cref="IBrowserHistory.ReplaceState"/> URL token scrubbing.
/// </summary>
public sealed class BrowserWebAuthenticator : IWebAuthenticator
{
    /// <summary><c>sessionStorage</c> key storing pending same-tab OAuth redirect CSRF state across navigation.</summary>
    public const string PendingRedirectStorageKey = "ravia.auth.pending";
    private const long PendingRedirectTtlMs = 10 * 60 * 1000;

    private readonly IBrowserAuthInterop _interop;
    private readonly BrowserWebAuthenticatorOptions _options;

    /// <summary>Creates a <see cref="BrowserWebAuthenticator"/> backed by <paramref name="interop"/>.</summary>
    public BrowserWebAuthenticator(
        IBrowserAuthInterop interop,
        BrowserWebAuthenticatorOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
        _options = options ?? new BrowserWebAuthenticatorOptions();
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported;

    /// <summary>
    /// Inspects the current browser location for a pending same-tab OAuth redirect callback matching
    /// <paramref name="expectedCallbackUri"/>, validates persisted CSRF <c>state</c>, and scrubs
    /// sensitive query/fragment tokens from browser history immediately.
    /// </summary>
    public bool TryConsumePendingRedirect(
        Uri expectedCallbackUri,
        string? expectedState,
        out WebAuthenticatorResult result)
    {
        ArgumentNullException.ThrowIfNull(expectedCallbackUri);
        result = new WebAuthenticatorResult(WebAuthenticatorStatus.Cancelled);

        if (!_interop.IsSupported)
        {
            return false;
        }

        string currentHref = _interop.GetFullLocationHref();
        if (!Uri.TryCreate(currentHref, UriKind.Absolute, out Uri? currentUri))
        {
            return false;
        }

        if (!MatchesCallbackTarget(currentUri, expectedCallbackUri))
        {
            return false;
        }

        if (!BrowserOAuthUrlScrubber.TryScrubSensitiveParams(currentHref, out string? scrubbedFull, out bool hadSensitive) || !hadSensitive)
        {
            return false;
        }

        PendingStateStatus pendingStatus = ReadAndConsumePendingState(expectedCallbackUri, out string? persistedState);

        if (pendingStatus == PendingStateStatus.Expired)
        {
            if (_options.ScrubUrlOnRedirect && scrubbedFull is not null)
            {
                ScrubBrowserLocation(scrubbedFull);
            }

            result = new WebAuthenticatorResult(WebAuthenticatorStatus.Error, ErrorMessage: "Pending OAuth redirect session expired.");
            return true;
        }

        if (pendingStatus == PendingStateStatus.Invalid)
        {
            if (_options.ScrubUrlOnRedirect && scrubbedFull is not null)
            {
                ScrubBrowserLocation(scrubbedFull);
            }

            result = new WebAuthenticatorResult(WebAuthenticatorStatus.Error, ErrorMessage: "Invalid pending OAuth redirect state.");
            return true;
        }

        // Prefer valid persistedState (captured before NavigateSameTab) over a newly generated expectedState.
        string? requiredState = pendingStatus == PendingStateStatus.Valid && !string.IsNullOrEmpty(persistedState)
            ? persistedState
            : expectedState;

        bool callbackHasState = BrowserOAuthUrlScrubber.TryExtractParameter(currentUri, "state", out string? callbackState) &&
            !string.IsNullOrEmpty(callbackState);

        if (pendingStatus == PendingStateStatus.Absent && string.IsNullOrEmpty(requiredState))
        {
            // Fail closed against Login CSRF: never succeed when no pending redirect was initiated and no expectedState was supplied.
            if (callbackHasState)
            {
                if (_options.ScrubUrlOnRedirect && scrubbedFull is not null)
                {
                    ScrubBrowserLocation(scrubbedFull);
                }

                result = new WebAuthenticatorResult(WebAuthenticatorStatus.Error, ErrorMessage: "Missing pending OAuth redirect state (CSRF check failed).");
                return true;
            }

            return false;
        }

        if (_options.ScrubUrlOnRedirect && scrubbedFull is not null)
        {
            ScrubBrowserLocation(scrubbedFull);
        }

        if (!ValidateCsrfState(currentUri, requiredState, out string? stateError))
        {
            result = new WebAuthenticatorResult(WebAuthenticatorStatus.Error, ErrorMessage: stateError);
            return true;
        }

        result = WebAuthenticatorResult.Succeeded(currentUri);
        return true;
    }

    /// <inheritdoc />
    public async ValueTask<WebAuthenticatorResult> AuthenticateAsync(
        WebAuthenticatorOptions options,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new WebAuthenticatorResult(WebAuthenticatorStatus.Cancelled);
        }

        if (!options.IsValid)
        {
            return new WebAuthenticatorResult(WebAuthenticatorStatus.InvalidRequest, ErrorMessage: "Valid absolute HTTP(S) AuthorizeUri and CallbackUri are required.");
        }

        if (!_interop.IsSupported)
        {
            return new WebAuthenticatorResult(WebAuthenticatorStatus.Unavailable);
        }

        string? expectedState = BrowserOAuthUrlScrubber.TryExtractParameter(options.AuthorizeUri, "state", out string? extractedState)
            ? extractedState
            : null;

        if (TryConsumePendingRedirect(options.CallbackUri, expectedState, out WebAuthenticatorResult pendingResult))
        {
            return pendingResult;
        }

        if (_options.Mode == BrowserAuthFlowMode.RedirectOnly)
        {
            PersistPendingRedirectState(expectedState, options.CallbackUri);
            _interop.NavigateSameTab(options.AuthorizeUri.AbsoluteUri);
            return new WebAuthenticatorResult(WebAuthenticatorStatus.Cancelled, ErrorMessage: "Navigated current tab for OAuth redirect.");
        }

        string expectedOrigin = options.CallbackUri.GetLeftPart(UriPartial.Authority);
        string callbackPathPrefix = options.CallbackUri.AbsolutePath;
        int opId = BrowserOperationIds.Next();
        using CancellationTokenRegistration cancelReg = cancellationToken.UnsafeRegister(
            static state =>
            {
                (IBrowserAuthInterop interop, int id) = ((IBrowserAuthInterop, int))state!;
                interop.CancelPendingOperation(id);
            },
            (_interop, opId));

        string raw = await _interop.StartOAuthPopupAsync(
            opId,
            options.AuthorizeUri.AbsoluteUri,
            expectedOrigin,
            callbackPathPrefix,
            _options.EffectiveTimeoutMs).ConfigureAwait(false);

        if (cancellationToken.IsCancellationRequested ||
            string.Equals(raw, "cancelled", StringComparison.Ordinal) ||
            string.Equals(raw, "closed", StringComparison.Ordinal))
        {
            return new WebAuthenticatorResult(WebAuthenticatorStatus.Cancelled);
        }

        if (string.Equals(raw, "popup_blocked", StringComparison.Ordinal))
        {
            if (_options.Mode == BrowserAuthFlowMode.PopupWithRedirectFallback)
            {
                PersistPendingRedirectState(expectedState, options.CallbackUri);
                _interop.NavigateSameTab(options.AuthorizeUri.AbsoluteUri);
                return new WebAuthenticatorResult(WebAuthenticatorStatus.Cancelled, ErrorMessage: "Popup blocked; navigated current tab for OAuth redirect.");
            }

            return new WebAuthenticatorResult(WebAuthenticatorStatus.Error, ErrorMessage: "Browser blocked the authentication popup.");
        }

        if (string.Equals(raw, "timeout", StringComparison.Ordinal))
        {
            return new WebAuthenticatorResult(WebAuthenticatorStatus.Error, ErrorMessage: "Authentication timed out.");
        }

        if (!raw.StartsWith("ok:", StringComparison.Ordinal))
        {
            string msg = raw.StartsWith("error:", StringComparison.Ordinal) ? raw[6..] : raw;
            return new WebAuthenticatorResult(WebAuthenticatorStatus.Error, ErrorMessage: string.IsNullOrWhiteSpace(msg) ? "Authentication failed." : msg);
        }

        string callbackUrl = raw[3..];
        if (!Uri.TryCreate(callbackUrl, UriKind.Absolute, out Uri? callbackUri))
        {
            return new WebAuthenticatorResult(WebAuthenticatorStatus.Error, ErrorMessage: "Invalid OAuth callback URI.");
        }

        if (!MatchesCallbackTarget(callbackUri, options.CallbackUri))
        {
            return new WebAuthenticatorResult(WebAuthenticatorStatus.Error, ErrorMessage: "OAuth callback origin or path mismatch.");
        }

        if (!ValidateCsrfState(callbackUri, expectedState, out string? csrfError))
        {
            return new WebAuthenticatorResult(WebAuthenticatorStatus.Error, ErrorMessage: csrfError);
        }

        return WebAuthenticatorResult.Succeeded(callbackUri);
    }

    private enum PendingStateStatus : byte
    {
        Absent = 0,
        Valid = 1,
        Expired = 2,
        Invalid = 3,
    }

    private static bool MatchesCallbackTarget(Uri candidate, Uri expected)
    {
        if (!string.Equals(candidate.GetLeftPart(UriPartial.Authority), expected.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string candPath = candidate.AbsolutePath;
        string expPath = expected.AbsolutePath;
        if (string.Equals(candPath, expPath, StringComparison.Ordinal))
        {
            return true;
        }

        if (expPath.EndsWith('/'))
        {
            return candPath.StartsWith(expPath, StringComparison.Ordinal);
        }

        return candPath.StartsWith(expPath, StringComparison.Ordinal) &&
            candPath.Length > expPath.Length &&
            candPath[expPath.Length] == '/';
    }

    private static bool ValidateCsrfState(Uri callbackUri, string? expectedState, [MaybeNullWhen(true)] out string error)
    {
        bool hasActual = BrowserOAuthUrlScrubber.TryExtractParameter(callbackUri, "state", out string? actualState) &&
            !string.IsNullOrEmpty(actualState);

        if (string.IsNullOrEmpty(expectedState))
        {
            if (hasActual)
            {
                error = "Unexpected OAuth state parameter (CSRF check failed).";
                return false;
            }

            error = null;
            return true;
        }

        if (!hasActual || !string.Equals(actualState, expectedState, StringComparison.Ordinal))
        {
            error = "OAuth state mismatch (CSRF check failed).";
            return false;
        }

        error = null;
        return true;
    }

    private void PersistPendingRedirectState(string? state, Uri callbackUri)
    {
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string payload = string.Concat(state ?? string.Empty, "\n", callbackUri.AbsoluteUri, "\n", nowMs.ToString(CultureInfo.InvariantCulture));
        _ = _interop.TrySessionStorageSetItem(PendingRedirectStorageKey, payload);
    }

    private PendingStateStatus ReadAndConsumePendingState(Uri expectedCallbackUri, out string? persistedState)
    {
        persistedState = null;
        string? raw = _interop.SessionStorageGetItem(PendingRedirectStorageKey);
        if (string.IsNullOrEmpty(raw))
        {
            return PendingStateStatus.Absent;
        }

        string[] parts = raw.Split('\n');
        if (parts.Length < 3 || !Uri.TryCreate(parts[1], UriKind.Absolute, out Uri? storedCallback))
        {
            _interop.SessionStorageRemoveItem(PendingRedirectStorageKey);
            return PendingStateStatus.Invalid;
        }

        // Verify callback target match BEFORE consuming so a record for another callback path is not deleted.
        if (!MatchesCallbackTarget(expectedCallbackUri, storedCallback))
        {
            return PendingStateStatus.Absent;
        }

        _interop.SessionStorageRemoveItem(PendingRedirectStorageKey);

        if (!long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long savedMs))
        {
            return PendingStateStatus.Invalid;
        }

        long ageMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - savedMs;
        if (ageMs > PendingRedirectTtlMs || ageMs < -60_000)
        {
            return PendingStateStatus.Expired;
        }

        persistedState = string.IsNullOrEmpty(parts[0]) ? null : parts[0];
        return PendingStateStatus.Valid;
    }

    private void ScrubBrowserLocation(string scrubbedAbsoluteUrl)
    {
        string relative = Uri.TryCreate(scrubbedAbsoluteUrl, UriKind.Absolute, out Uri? parsed)
            ? parsed.PathAndQuery + parsed.Fragment
            : scrubbedAbsoluteUrl;
        if (_options.History is not null)
        {
            _options.History.ReplaceState(relative);
        }
        else
        {
            _interop.HistoryReplaceState(relative, string.Empty, 0);
        }
    }
}

/// <summary>Browser <see cref="IBiometrics"/> backed by WebAuthn platform authenticators with cancellable prompts and optional local passkey enrollment.</summary>
public sealed class BrowserWebAuthnBiometrics : IBiometrics
{
    private readonly IBrowserAuthInterop _interop;
    private readonly BrowserWebAuthnOptions _options;

    /// <summary>Creates a <see cref="BrowserWebAuthnBiometrics"/> backed by <paramref name="interop"/>.</summary>
    public BrowserWebAuthnBiometrics(IBrowserInteropBridge interop)
        : this((IBrowserAuthInterop)interop, default)
    {
    }

    /// <summary>Creates a <see cref="BrowserWebAuthnBiometrics"/> backed by <paramref name="interop"/> and <paramref name="options"/>.</summary>
    public BrowserWebAuthnBiometrics(IBrowserAuthInterop interop, BrowserWebAuthnOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(interop);
        _interop = interop;
        _options = options;
    }

    /// <inheritdoc />
    public bool IsSupported => _interop.IsSupported;

    /// <inheritdoc />
    public async ValueTask<BiometricCapability> GetCapabilityAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || !_interop.IsSupported)
        {
            return new BiometricCapability(BiometricAvailability.Unavailable, BiometricKind.None, false);
        }

        bool available = await _interop.IsWebAuthnAvailableAsync().ConfigureAwait(false);
        return available
            ? new BiometricCapability(BiometricAvailability.Available, BiometricKind.StrongBiometric, true)
            : new BiometricCapability(BiometricAvailability.NotEnrolled, BiometricKind.None, false);
    }

    /// <inheritdoc />
    public async ValueTask<BiometricAuthResult> AuthenticateAsync(
        BiometricAuthRequest request,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new BiometricAuthResult(BiometricAuthStatus.UserCancelled);
        }

        if (!request.IsValid)
        {
            return new BiometricAuthResult(BiometricAuthStatus.InvalidRequest, "Reason is required.");
        }

        if (!_interop.IsSupported)
        {
            return new BiometricAuthResult(BiometricAuthStatus.Unavailable);
        }

        int opId = BrowserOperationIds.Next();
        using CancellationTokenRegistration cancelReg = cancellationToken.UnsafeRegister(
            static state =>
            {
                (IBrowserAuthInterop interop, int id) = ((IBrowserAuthInterop, int))state!;
                interop.CancelPendingOperation(id);
            },
            (_interop, opId));

        string? allowCsv = _options.AllowCredentialIds is { Length: > 0 }
            ? string.Join(',', _options.AllowCredentialIds)
            : null;

        string outcome = await _interop.AuthenticateWebAuthnExAsync(
            opId,
            request.Reason,
            _options.RpId,
            _options.RpName,
            _options.ChallengeBase64Url,
            allowCsv,
            request.AllowDeviceCredentialFallback,
            _options.AllowLocalPasskeyEnrollment).ConfigureAwait(false);

        if (cancellationToken.IsCancellationRequested)
        {
            return new BiometricAuthResult(BiometricAuthStatus.UserCancelled);
        }

        return outcome switch
        {
            "succeeded" => BiometricAuthResult.Succeeded,
            "cancelled" => new BiometricAuthResult(BiometricAuthStatus.UserCancelled),
            "unavailable" => new BiometricAuthResult(BiometricAuthStatus.Unavailable),
            "not_enrolled" => new BiometricAuthResult(BiometricAuthStatus.NotEnrolled),
            "locked_out" => new BiometricAuthResult(BiometricAuthStatus.LockedOut),
            "failed" => new BiometricAuthResult(BiometricAuthStatus.Failed),
            _ => new BiometricAuthResult(BiometricAuthStatus.Error, outcome),
        };
    }
}
