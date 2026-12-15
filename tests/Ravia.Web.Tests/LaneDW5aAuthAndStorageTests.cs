using System.Text;
using Ravia.Bridge;
using Ravia.Web.Bridges;
using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneDW5aAuthAndStorageTests
{
    // MF-1: OIDC PKCE popup, redirect pending state, COOP severance, CSRF, and URL scrubbing
    [Fact]
    public async Task OidcPkce_Popup_RedirectPendingState_CoopSeverance_Csrf_And_UrlScrubbing()
    {
        var interop = new InMemoryBrowserInteropBridge { CrossOriginIsolated = true };
        var history = new BrowserHistoryBridge(interop);
        var auth = new BrowserWebAuthenticator(
            interop,
            new BrowserWebAuthenticatorOptions(
                Mode: BrowserAuthFlowMode.PopupWithRedirectFallback,
                Timeout: TimeSpan.FromSeconds(30),
                ScrubUrlOnRedirect: true,
                History: history));

        var authorizeUri = new Uri("https://idp.example/authorize?client_id=ravia&response_type=code&state=csrf-token-123");
        var callbackUri = new Uri("https://app.ravia.example/auth/callback");
        var options = new WebAuthenticatorOptions(authorizeUri, callbackUri);

        // 1. Rejects spoofed origin callback.
        interop.OAuthPopupOutcome = "ok:https://evil.example/auth/callback?code=stolen&state=csrf-token-123";
        WebAuthenticatorResult spoofed = await auth.AuthenticateAsync(options);
        Assert.Equal(WebAuthenticatorStatus.Error, spoofed.Status);
        Assert.Contains("origin", spoofed.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        // 2. Rejects mismatched CSRF state.
        interop.OAuthPopupOutcome = "ok:https://app.ravia.example/auth/callback?code=abc&state=wrong-state";
        WebAuthenticatorResult badState = await auth.AuthenticateAsync(options);
        Assert.Equal(WebAuthenticatorStatus.Error, badState.Status);
        Assert.Contains("CSRF", badState.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        // 3. Succeeds on valid popup callback (COOP mode active via BroadcastChannel) and extracts code.
        interop.OAuthPopupOutcome = "ok:https://app.ravia.example/auth/callback?code=pkce-code-99&state=csrf-token-123";
        WebAuthenticatorResult ok = await auth.AuthenticateAsync(options);
        Assert.Equal(WebAuthenticatorStatus.Success, ok.Status);
        Assert.True(ok.TryGetQueryParameter("code", out string? code));
        Assert.Equal("pkce-code-99", code);

        // 4. CancellationToken cancels in-flight op via CancelPendingOperation(opId).
        var pendingTcs = new TaskCompletionSource<string>();
        interop.CustomOAuthPopupHandler = _ => new ValueTask<string>(pendingTcs.Task);
        using var cts = new CancellationTokenSource();
        ValueTask<WebAuthenticatorResult> inflight = auth.AuthenticateAsync(options, cts.Token);
        cts.Cancel();
        pendingTcs.SetResult("cancelled");
        WebAuthenticatorResult cancelled = await inflight;
        Assert.Equal(WebAuthenticatorStatus.Cancelled, cancelled.Status);
        Assert.NotEmpty(interop.CancelledOperationIds);
        interop.CustomOAuthPopupHandler = null;

        // 5. Popup blocked -> persists ravia.auth.pending in sessionStorage & navigates same tab.
        interop.OAuthPopupBlocked = true;
        WebAuthenticatorResult redirected = await auth.AuthenticateAsync(options);
        Assert.Equal(WebAuthenticatorStatus.Cancelled, redirected.Status);
        Assert.Single(interop.NavigatedUrls);
        Assert.Equal(authorizeUri.AbsoluteUri, interop.NavigatedUrls[0]);
        Assert.NotNull(interop.SessionStorageGetItem(BrowserWebAuthenticator.PendingRedirectStorageKey));

        // 6. Tab reloads at callback URL with tokens + unrelated query param & hash anchor ->
        //    verifies persisted CSRF state and immediately scrubs tokens via IBrowserHistory.ReplaceState.
        interop.OAuthPopupBlocked = false;
        interop.SimulateTabReload();
        interop.SimulateLocationHref("https://app.ravia.example/auth/callback?tab=settings&code=redir-77&state=csrf-token-123&access_token=secret#section");
        Assert.True(auth.TryConsumePendingRedirect(callbackUri, expectedState: null, out WebAuthenticatorResult resumed));
        Assert.Equal(WebAuthenticatorStatus.Success, resumed.Status);
        Assert.True(resumed.TryGetQueryParameter("code", out string? redirCode));
        Assert.Equal("redir-77", redirCode);
        Assert.Null(interop.SessionStorageGetItem(BrowserWebAuthenticator.PendingRedirectStorageKey));
        Assert.Equal("/auth/callback?tab=settings#section", history.CurrentUrl);
        Assert.DoesNotContain("code=", interop.HistoryGetCurrentUrl(), StringComparison.Ordinal);
        Assert.DoesNotContain("access_token=", interop.HistoryGetCurrentUrl(), StringComparison.Ordinal);

        // 7. Invalid request & timeout & PopupOnly blocked paths.
        WebAuthenticatorResult invalid = await auth.AuthenticateAsync(default);
        Assert.Equal(WebAuthenticatorStatus.InvalidRequest, invalid.Status);
        interop.OAuthPopupOutcome = "timeout";
        Assert.Equal(WebAuthenticatorStatus.Error, (await auth.AuthenticateAsync(options)).Status);
        var popupOnly = new BrowserWebAuthenticator(interop, new BrowserWebAuthenticatorOptions(BrowserAuthFlowMode.PopupOnly));
        interop.OAuthPopupBlocked = true;
        Assert.Equal(WebAuthenticatorStatus.Error, (await popupOnly.AuthenticateAsync(options)).Status);
    }

    [Fact]
    public async Task OAuth_LoginCsrf_FailClosed_ReloadedStateResume_And_CallbackPathBoundary()
    {
        var interop = new InMemoryBrowserInteropBridge();
        var history = new BrowserHistoryBridge(interop);
        var auth = new BrowserWebAuthenticator(
            interop,
            new BrowserWebAuthenticatorOptions(
                Mode: BrowserAuthFlowMode.PopupWithRedirectFallback,
                Timeout: TimeSpan.FromSeconds(30),
                ScrubUrlOnRedirect: true,
                History: history));

        var callbackUri = new Uri("https://app.ravia.example/auth/callback");

        // 1. Unsolicited ?code=attacker with NO pending record and NO expectedState -> fail closed (false, never succeeds).
        interop.SimulateLocationHref("https://app.ravia.example/auth/callback?code=attacker");
        Assert.False(auth.TryConsumePendingRedirect(callbackUri, expectedState: null, out WebAuthenticatorResult unsolicitedNoState));
        Assert.Equal(WebAuthenticatorStatus.Cancelled, unsolicitedNoState.Status);

        // 2. Unsolicited ?code=attacker&state=forged with NO pending record -> scrubs URL and returns CSRF Error.
        interop.SimulateLocationHref("https://app.ravia.example/auth/callback?code=attacker&state=forged");
        Assert.True(auth.TryConsumePendingRedirect(callbackUri, expectedState: null, out WebAuthenticatorResult unsolicitedWithState));
        Assert.Equal(WebAuthenticatorStatus.Error, unsolicitedWithState.Status);
        Assert.Contains("CSRF", unsolicitedWithState.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("code=", interop.HistoryGetCurrentUrl(), StringComparison.Ordinal);

        // 3. Corrupt pending record fails closed with Error and scrubs URL.
        interop.TrySessionStorageSetItem(BrowserWebAuthenticator.PendingRedirectStorageKey, "corrupt-record");
        interop.SimulateLocationHref("https://app.ravia.example/auth/callback?code=abc&state=s1");
        Assert.True(auth.TryConsumePendingRedirect(callbackUri, expectedState: null, out WebAuthenticatorResult corruptRes));
        Assert.Equal(WebAuthenticatorStatus.Error, corruptRes.Status);
        Assert.Null(interop.SessionStorageGetItem(BrowserWebAuthenticator.PendingRedirectStorageKey));

        // 4. Redirect initiated for /auth/callback -> /auth/callback-evil MUST NOT match or consume pending state!
        interop.OAuthPopupBlocked = true;
        var origAuthorize = new Uri("https://idp.example/authorize?response_type=code&state=orig-state-42");
        Assert.Equal(WebAuthenticatorStatus.Cancelled, (await auth.AuthenticateAsync(new WebAuthenticatorOptions(origAuthorize, callbackUri))).Status);
        Assert.NotNull(interop.SessionStorageGetItem(BrowserWebAuthenticator.PendingRedirectStorageKey));

        interop.SimulateLocationHref("https://app.ravia.example/auth/callback-evil?code=evil&state=orig-state-42");
        Assert.False(auth.TryConsumePendingRedirect(callbackUri, expectedState: null, out _));
        Assert.NotNull(interop.SessionStorageGetItem(BrowserWebAuthenticator.PendingRedirectStorageKey));

        // 5. Tab resumes at /auth/callback/done (valid path segment child) and calls AuthenticateAsync with a newly
        //    generated state -> TryConsumePendingRedirect prefers valid persistedState ("orig-state-42") and succeeds!
        interop.OAuthPopupBlocked = false;
        interop.SimulateTabReload();
        interop.SimulateLocationHref("https://app.ravia.example/auth/callback/done?code=resumed-99&state=orig-state-42");
        var freshAuthorize = new Uri("https://idp.example/authorize?response_type=code&state=fresh-random-state");
        WebAuthenticatorResult resumed = await auth.AuthenticateAsync(new WebAuthenticatorOptions(freshAuthorize, callbackUri));
        Assert.Equal(WebAuthenticatorStatus.Success, resumed.Status);
        Assert.True(resumed.TryGetQueryParameter("code", out string? resumedCode));
        Assert.Equal("resumed-99", resumedCode);
        Assert.Null(interop.SessionStorageGetItem(BrowserWebAuthenticator.PendingRedirectStorageKey));
        Assert.DoesNotContain("code=", interop.HistoryGetCurrentUrl(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SecureStore_KeySeparatorCollision_And_PersistentIdbUnavailable()
    {
        var interop = new InMemoryBrowserInteropBridge();
        var sessionStore = new BrowserSecureStore(interop, new BrowserSecureStoreOptions(BrowserSecureStoreMode.SessionEncrypted));
        var persistentStore = new BrowserSecureStore(interop, new BrowserSecureStoreOptions(BrowserSecureStoreMode.PersistentIndexedDb));

        // 0. Cold GetAsync / RemoveAsync on an empty store returns NotFound without minting a tab session key.
        Assert.Equal(SecureStoreStatus.NotFound, (await sessionStore.GetAsync("cold", "missing")).Status);
        Assert.Equal(SecureStoreStatus.NotFound, await sessionStore.RemoveAsync("cold", "missing"));
        Assert.Null(interop.SessionStorageGetItem("ravia.sec.__tab"));

        // 1. Key separator ":" prevents ("a.b", "c") from colliding with ("a", "b.c") in both modes.
        Assert.Equal(SecureStoreStatus.Ok, await sessionStore.SetAsync("a.b", "c", "val-ab-c"));
        Assert.Equal(SecureStoreStatus.Ok, await sessionStore.SetAsync("a", "b.c", "val-a-bc"));
        Assert.Equal("val-ab-c", (await sessionStore.GetAsync("a.b", "c")).Value);
        Assert.Equal("val-a-bc", (await sessionStore.GetAsync("a", "b.c")).Value);

        Assert.Equal(SecureStoreStatus.Ok, await persistentStore.SetAsync("a.b", "c", "p-ab-c"));
        Assert.Equal(SecureStoreStatus.Ok, await persistentStore.SetAsync("a", "b.c", "p-a-bc"));
        Assert.Equal("p-ab-c", (await persistentStore.GetAsync("a.b", "c")).Value);
        Assert.Equal("p-a-bc", (await persistentStore.GetAsync("a", "b.c")).Value);

        // 2. PersistentIndexedDb fails closed to Unavailable when IndexedDB is unavailable/blocked.
        interop.IndexedDbAvailable = false;
        Assert.Equal(SecureStoreStatus.Unavailable, (await persistentStore.GetAsync("a.b", "c")).Status);
        Assert.Equal(SecureStoreStatus.Unavailable, await persistentStore.SetAsync("a.b", "c", "new"));
        Assert.Equal(SecureStoreStatus.Unavailable, await persistentStore.RemoveAsync("a.b", "c"));
    }

    [Fact]
    public async Task WebAuthn_Options_Enrollment_And_OpIdCancellation()
    {
        var interop = new InMemoryBrowserInteropBridge();
        var bio = new BrowserWebAuthnBiometrics(
            interop,
            new BrowserWebAuthnOptions(
                RpId: "app.ravia.example",
                RpName: "Ravia",
                ChallengeBase64Url: "AQIDBA",
                AllowCredentialIds: ["cred-1"],
                AllowLocalPasskeyEnrollment: true));

        Assert.True((await bio.GetCapabilityAsync()).IsAvailable);
        Assert.True((await bio.AuthenticateAsync(new BiometricAuthRequest("Approve transfer"))).IsSucceeded);

        interop.WebAuthnOutcome = "not_enrolled";
        Assert.Equal(BiometricAuthStatus.NotEnrolled, (await bio.AuthenticateAsync(new BiometricAuthRequest("Verify"))).Status);
        interop.WebAuthnOutcome = "locked_out";
        Assert.Equal(BiometricAuthStatus.LockedOut, (await bio.AuthenticateAsync(new BiometricAuthRequest("Verify"))).Status);

        var tcs = new TaskCompletionSource<string>();
        interop.CustomWebAuthnHandler = _ => new ValueTask<string>(tcs.Task);
        using var cts = new CancellationTokenSource();
        ValueTask<BiometricAuthResult> pending = bio.AuthenticateAsync(new BiometricAuthRequest("Cancel me"), cts.Token);
        cts.Cancel();
        tcs.SetResult("cancelled");
        Assert.Equal(BiometricAuthStatus.UserCancelled, (await pending).Status);
        Assert.NotEmpty(interop.CancelledOperationIds);
    }

    // MF-2: ISecureStore tab-keyed SessionEncrypted, IDB-blocked orphaned wipe, PersistentIndexedDb, arg exceptions & fail-closed
    [Fact]
    public async Task SecureStore_TabKeyedSession_IdbBlockedWipe_PersistentIdb_ArgGuards_And_FailClosed()
    {
        var interop = new InMemoryBrowserInteropBridge();
        var sessionStore = new BrowserSecureStore(interop, new BrowserSecureStoreOptions(BrowserSecureStoreMode.SessionEncrypted));
        Assert.True(sessionStore.IsSupported);
        Assert.Equal(BrowserSecureStoreMode.SessionEncrypted, sessionStore.Mode);

        // 1. Argument validation matches InMemorySecureStore verbatim.
        await Assert.ThrowsAnyAsync<ArgumentException>(async () => await sessionStore.GetAsync("", "acc"));
        await Assert.ThrowsAnyAsync<ArgumentException>(async () => await sessionStore.GetAsync("svc", " "));
        await Assert.ThrowsAnyAsync<ArgumentException>(async () => await sessionStore.SetAsync(" ", "acc", "sec"));
        await Assert.ThrowsAsync<ArgumentNullException>(async () => await sessionStore.SetAsync("svc", "acc", null!));
        await Assert.ThrowsAnyAsync<ArgumentException>(async () => await sessionStore.RemoveAsync("svc", ""));

        // 2. Round-trip survives F5 reload / same-tab OIDC redirect via ravia.sec.__tab + IDB tabKeys ring.
        Assert.Equal(SecureStoreStatus.Ok, await sessionStore.SetAsync("auth", "pkce_verifier", "verifier-xyz"));
        interop.SimulateTabReload();
        SecureStoreResult afterReload = await sessionStore.GetAsync("auth", "pkce_verifier");
        Assert.True(afterReload.IsSuccess);
        Assert.Equal("verifier-xyz", afterReload.Value);

        // 3. Evaporates cleanly on tab close.
        interop.SimulateTabClose();
        SecureStoreResult afterClose = await sessionStore.GetAsync("auth", "pkce_verifier");
        Assert.Equal(SecureStoreStatus.NotFound, afterClose.Status);

        // 4. IDB-blocked private mode: wipes orphaned sessionStorage ciphertexts on reload -> NotFound (never zombie Error).
        interop.IndexedDbAvailable = false;
        Assert.Equal(SecureStoreStatus.Ok, await sessionStore.SetAsync("auth", "ephemeral", "temp-123"));
        Assert.Equal("temp-123", (await sessionStore.GetAsync("auth", "ephemeral")).Value);
        interop.SimulateTabReload();
        SecureStoreResult afterBlockedReload = await sessionStore.GetAsync("auth", "ephemeral");
        Assert.Equal(SecureStoreStatus.NotFound, afterBlockedReload.Status);

        // 5. PersistentIndexedDb survives tab close and supports remove.
        interop.IndexedDbAvailable = true;
        var persistent = new BrowserSecureStore(interop, new BrowserSecureStoreOptions(BrowserSecureStoreMode.PersistentIndexedDb));
        Assert.Equal(SecureStoreStatus.Ok, await persistent.SetAsync("vault", "api_key", "key-999"));
        interop.SimulateTabClose();
        SecureStoreResult persisted = await persistent.GetAsync("vault", "api_key");
        Assert.True(persisted.IsSuccess);
        Assert.Equal("key-999", persisted.Value);
        Assert.Equal(SecureStoreStatus.Ok, await persistent.RemoveAsync("vault", "api_key"));
        Assert.Equal(SecureStoreStatus.NotFound, await persistent.RemoveAsync("vault", "api_key"));

        // 6. Quota error & cancellation.
        interop.SimulateSecureStoreQuotaExceeded = true;
        Assert.Equal(SecureStoreStatus.Error, await persistent.SetAsync("vault", "big", "data"));
        interop.SimulateSecureStoreQuotaExceeded = false;
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Equal(SecureStoreStatus.AccessDenied, (await persistent.GetAsync("vault", "api_key", cts.Token)).Status);
        Assert.Equal(SecureStoreStatus.AccessDenied, await persistent.SetAsync("vault", "api_key", "x", cts.Token));
        Assert.Equal(SecureStoreStatus.AccessDenied, await persistent.RemoveAsync("vault", "api_key", cts.Token));

        // 7. Fail-closed on insecure HTTP context (!crypto.subtle) -> Unavailable, zero plaintext fallback.
        interop.SecureCryptoAvailable = false;
        Assert.False(sessionStore.IsSupported);
        Assert.Equal(SecureStoreStatus.Unavailable, await sessionStore.SetAsync("auth", "token", "secret"));
        Assert.Equal(SecureStoreStatus.Unavailable, (await sessionStore.GetAsync("auth", "token")).Status);
        Assert.Equal(SecureStoreStatus.Unavailable, await sessionStore.RemoveAsync("auth", "token"));
    }

    // MF-5: IRestorationState synchronous sessionStorage & localStorage reload round-trip, pagehide flush, and corrupt recovery
    [Fact]
    public void RestorationState_SyncSessionAndLocalStorage_PageHideFlush_ReloadRoundTrip_And_CorruptRecovery()
    {
        var interop = new InMemoryBrowserInteropBridge();

        // 1. Default mode: sessionStorage + pagehide flush (zero unload / beforeunload touched).
        using (var source1 = new BrowserRestorationHostSource(interop))
        using (var state1 = new HostRestorationState(source1, source1.Options))
        {
            Assert.True(state1.IsSupported);
            Assert.Equal(1, interop.ActivePageLifecycleListenerCount);
            Assert.False(interop.IsBeforeUnloadAttached);

            using IDisposable p = state1.RegisterParticipant("editor", static w =>
            {
                _ = w.TrySetString("draft", "Hello Web Restoration");
                _ = w.TrySetInt32("cursor", 14);
            });
            interop.SimulatePageHide();
        }

        // Disposing HostRestorationState / source detaches the pagehide listener cleanly (0% idle CPU).
        Assert.Equal(0, interop.ActivePageLifecycleListenerCount);

        // 2. Simulate tab reload -> synchronous TakeInitialSnapshot restores one-shot bucket.
        interop.SimulateTabReload();
        using (var source2 = new BrowserRestorationHostSource(interop))
        using (var state2 = new HostRestorationState(source2, source2.Options))
        {
            Assert.True(state2.HasRestoredState);
            Assert.True(state2.TryConsumeBucket("editor", out IRestorationReader? reader));
            Assert.True(reader.TryGetString("draft", out string? draft));
            Assert.Equal("Hello Web Restoration", draft);
            Assert.True(reader.TryGetInt32("cursor", out int cursor));
            Assert.Equal(14, cursor);
            Assert.False(state2.TryConsumeBucket("editor", out IRestorationReader? secondRead));
            Assert.Null(secondRead);

            state2.Clear();
            Assert.Null(interop.SessionStorageGetItem(source2.StorageKey));
        }

        // 3. PersistAcrossDesktopLaunches = true uses synchronous localStorage and survives tab close!
        var persistentOpts = new BrowserRestorationOptions(
            StorageKey: "ravia.restoration.persist",
            Restoration: new RestorationOptions(MaxTotalBytes: 8192, PersistAcrossDesktopLaunches: true));
        using (var source3 = new BrowserRestorationHostSource(interop, persistentOpts))
        using (var state3 = new HostRestorationState(source3, source3.Options))
        {
            using IDisposable p = state3.RegisterParticipant("nav", static w => _ = w.TrySetString("route", "/reports/42"));
            interop.SimulateVisibilityChange(hidden: true);
        }

        interop.SimulateTabClose();
        using (var source4 = new BrowserRestorationHostSource(interop, persistentOpts))
        using (var state4 = new HostRestorationState(source4, source4.Options))
        {
            Assert.True(state4.TryConsumeBucket("nav", out IRestorationReader? navReader));
            Assert.True(navReader.TryGetString("route", out string? route));
            Assert.Equal("/reports/42", route);
        }

        // 4. Corrupt Base64 & truncated RVRS bytes degrade cleanly without throwing.
        interop.TrySessionStorageSetItem("ravia.restoration.corrupt", "!!!not-valid-base64!!!");
        using (var corruptSrc = new BrowserRestorationHostSource(interop, new BrowserRestorationOptions("ravia.restoration.corrupt")))
        using (var corruptState = new HostRestorationState(corruptSrc, corruptSrc.Options))
        {
            Assert.False(corruptState.HasRestoredState);
        }

        interop.TrySessionStorageSetItem("ravia.restoration.trunc", Convert.ToBase64String(Encoding.ASCII.GetBytes("RVRS")));
        using (var truncSrc = new BrowserRestorationHostSource(interop, new BrowserRestorationOptions("ravia.restoration.trunc")))
        using (var truncState = new HostRestorationState(truncSrc, truncSrc.Options))
        {
            Assert.False(truncState.HasRestoredState);
        }
    }

    [Fact]
    public void Preferences_SuiteIsolation_KeyValidation_Quota_And_AppDirectories()
    {
        var interop = new InMemoryBrowserInteropBridge();
        var prefs = new BrowserPreferences(interop);

        // Key validation matches MauiEssentialsPreferences.
        Assert.ThrowsAny<ArgumentException>(() => prefs.ContainsKey(""));
        Assert.ThrowsAny<ArgumentException>(() => prefs.SetString("", "v"));
        Assert.ThrowsAny<ArgumentException>(() => prefs.Remove(""));

        // Default suite Clear(null) MUST NOT wipe named suites, and dotted suite names stay isolated.
        prefs.SetString("k", "default-val");
        prefs.SetString("k", "suite-a", sharedName: "team");
        prefs.SetString("k", "suite-b", sharedName: "team.sub");
        prefs.Clear(sharedName: null);
        Assert.False(prefs.ContainsKey("k"));
        Assert.Equal("suite-a", prefs.GetString("k", null, "team"));
        Assert.Equal("suite-b", prefs.GetString("k", null, "team.sub"));
        prefs.Clear(sharedName: "team");
        Assert.False(prefs.ContainsKey("k", "team"));
        Assert.Equal("suite-b", prefs.GetString("k", null, "team.sub"));

        // Quota exceeded & private-mode handling never throw.
        interop.LocalStorageQuotaBytes = 4;
        prefs.SetString("big", "1234567890");
        Assert.False(prefs.LastWriteSucceeded);
        interop.LocalStorageAvailable = false;
        Assert.False(prefs.IsSupported);

        // IAppDirectories virtual OPFS paths & honest GetSharedContainerPath == null.
        var dirs = new BrowserAppDirectories(interop);
        Assert.True(dirs.IsSupported);
        Assert.True(dirs.IsOpfsAvailable);
        Assert.Equal("/opfs/app-data", dirs.AppDataDirectory);
        Assert.Equal("/opfs/cache", dirs.CacheDirectory);
        Assert.Equal("/opfs/tmp", dirs.TempDirectory);
        Assert.Null(dirs.DocumentsDirectory);
        Assert.False(dirs.TrySetExcludeFromBackup("/opfs/app-data", true));
        Assert.Null(dirs.GetSharedContainerPath("group.dev.ravia.app"));
        Assert.Null(dirs.GetSharedContainerPath("../bad"));
    }
}
