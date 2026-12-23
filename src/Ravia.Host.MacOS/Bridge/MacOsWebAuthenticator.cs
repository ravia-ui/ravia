using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;

namespace Ravia.Host.MacOS.Bridge;

/// <summary>
/// NativeAOT-safe macOS <c>ASWebAuthenticationSession</c> implementation of <see cref="IWebAuthenticator"/>.
/// Lazily loads <c>AuthenticationServices.framework</c>, validates non-<c>http</c>/<c>https</c> callback
/// schemes, cancels cleanly on <see cref="CancellationToken"/> / <c>ShutdownToken</c>, and marshals
/// Objective-C session/provider release back to the AppKit main thread.
/// </summary>
internal sealed class MacOsWebAuthenticator : IWebAuthenticator, IDisposable
{
    private const string AuthServicesFrameworkPath =
        "/System/Library/Frameworks/AuthenticationServices.framework/AuthenticationServices";

    private static bool s_frameworkLoaded;
    private static bool s_providerClassRegistered;
    private static nint s_presentationWindowHandle;

    private readonly IBridgeHostContext _context;
    private readonly Lock _sessionsLock = new();
    private readonly List<SessionState> _activeSessions = new();
    private int _disposed;

    public MacOsWebAuthenticator(IBridgeHostContext context)
    {
        _context = context;
    }

    public bool IsSupported => OperatingSystem.IsMacOS() && ResolveWindowHandle() != 0;

    internal nint ResolveWindowHandle()
    {
        if (_context.WindowHandle != 0)
        {
            return _context.WindowHandle;
        }

        return _context is MacOsWindowManager.IMacOsPresentationAnchorProvider anchorProvider
            ? anchorProvider.ResolvePresentationWindowHandle()
            : 0;
    }

    /// <summary>
    /// Validates <paramref name="options"/> for Apple <c>ASWebAuthenticationSession</c>
    /// (requires valid HTTP(S) authorize URI and a custom non-HTTP(S) callback URL scheme).
    /// </summary>
    internal static bool ValidateOptions(in WebAuthenticatorOptions options, [MaybeNullWhen(true)] out string error)
    {
        if (!options.IsValid)
        {
            error = "WebAuthenticatorOptions requires an absolute HTTP(S) AuthorizeUri and an absolute CallbackUri.";
            return false;
        }

        string scheme = options.CallbackUri.Scheme;
        if (string.Equals(scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            error = "ASWebAuthenticationSession requires a custom callback URL scheme (not http/https).";
            return false;
        }

        error = null;
        return true;
    }

    public ValueTask<WebAuthenticatorResult> AuthenticateAsync(
        WebAuthenticatorOptions options,
        CancellationToken cancellationToken = default)
    {
        if (!IsSupported)
        {
            return ValueTask.FromResult(new WebAuthenticatorResult(
                WebAuthenticatorStatus.Unavailable,
                ErrorMessage: "macOS window handle is unavailable for ASWebAuthenticationSession."));
        }

        if (cancellationToken.IsCancellationRequested || _context.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new WebAuthenticatorResult(WebAuthenticatorStatus.Cancelled));
        }

        if (!ValidateOptions(in options, out string? error))
        {
            return ValueTask.FromResult(new WebAuthenticatorResult(WebAuthenticatorStatus.InvalidRequest, ErrorMessage: error));
        }

        return new ValueTask<WebAuthenticatorResult>(AuthenticateDeferredAsync(options, cancellationToken));
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        SessionState[] snapshot;
        lock (_sessionsLock)
        {
            snapshot = _activeSessions.Count > 0 ? _activeSessions.ToArray() : Array.Empty<SessionState>();
            _activeSessions.Clear();
        }

        for (int i = 0; i < snapshot.Length; i++)
        {
            snapshot[i].CancelSession();
        }
    }

    [ExcludeFromCodeCoverage]
    private async Task<WebAuthenticatorResult> AuthenticateDeferredAsync(
        WebAuthenticatorOptions options,
        CancellationToken cancellationToken)
    {
        var state = new SessionState(this, _context);
        lock (_sessionsLock)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return new WebAuthenticatorResult(WebAuthenticatorStatus.Cancelled);
            }

            _activeSessions.Add(state);
        }

        try
        {
            CancellationTokenRegistration shutdownReg;
            try
            {
                shutdownReg = _context.ShutdownToken.Register(
                    static s => ((SessionState)s!).CancelSession(),
                    state);
            }
            catch (ObjectDisposedException)
            {
                return new WebAuthenticatorResult(WebAuthenticatorStatus.Cancelled);
            }

            using CancellationTokenRegistration ownedShutdownReg = shutdownReg;
            using CancellationTokenRegistration cancelReg = cancellationToken.CanBeCanceled
                ? cancellationToken.Register(static s => ((SessionState)s!).CancelSession(), state)
                : default;

            bool posted = _context.TryPostMainThreadAction(() =>
            {
                if (Volatile.Read(ref _disposed) != 0 ||
                    _context.ShutdownToken.IsCancellationRequested ||
                    cancellationToken.IsCancellationRequested)
                {
                    state.Complete(new WebAuthenticatorResult(WebAuthenticatorStatus.Cancelled));
                    return;
                }

                StartSessionOnMainThread(options, state);
            });

            if (!posted)
            {
                state.Complete(new WebAuthenticatorResult(WebAuthenticatorStatus.Cancelled));
            }

            return await state.Task.ConfigureAwait(false);
        }
        finally
        {
            RemoveActiveSession(state);
        }
    }

    private void RemoveActiveSession(SessionState state)
    {
        lock (_sessionsLock)
        {
            _ = _activeSessions.Remove(state);
        }
    }

    [ExcludeFromCodeCoverage]
    private unsafe void StartSessionOnMainThread(WebAuthenticatorOptions options, SessionState state)
    {
        // Resolve the active presentation window anchor BEFORE loading frameworks or allocating native
        // ASWebAuthenticationSession objects so a disappearing anchor returns Unavailable with zero leaks.
        nint windowHandle = ResolveWindowHandle();
        if (windowHandle == 0)
        {
            state.Complete(new WebAuthenticatorResult(
                WebAuthenticatorStatus.Unavailable,
                ErrorMessage: "macOS window handle is unavailable for ASWebAuthenticationSession."));
            return;
        }

        ObjCRuntime.EnsureFrameworksLoaded();
        if (!s_frameworkLoaded)
        {
            _ = NativeLibrary.TryLoad(AuthServicesFrameworkPath, out _);
            s_frameworkLoaded = true;
        }

        EnsurePresentationProviderRegistered();

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint sessionCls = ObjCRuntime.GetClass("ASWebAuthenticationSession");
            if (sessionCls == 0)
            {
                state.Complete(new WebAuthenticatorResult(
                    WebAuthenticatorStatus.Unavailable,
                    ErrorMessage: "ASWebAuthenticationSession class could not be loaded."));
                return;
            }

            nint nsUrlCls = ObjCRuntime.GetClass("NSURL");
            nint authUrl = ObjCRuntime.MsgSend_IntPtr_IntPtr(
                nsUrlCls,
                ObjCRuntime.RegisterSelector("URLWithString:"),
                ObjCRuntime.CreateNSString(options.AuthorizeUri.AbsoluteUri));
            nint schemeStr = ObjCRuntime.CreateNSString(options.CallbackUri.Scheme);

            delegate* unmanaged[Cdecl]<nint, nint, nint, void> invokePtr = &CompletionHandlerImp;
            nint block = ObjCBlock.CreateHeapBlock((nint)invokePtr, state);
            if (block == 0)
            {
                state.Complete(new WebAuthenticatorResult(WebAuthenticatorStatus.Error, ErrorMessage: "Failed to allocate completion block."));
                return;
            }

            nint alloc = ObjCRuntime.MsgSend_IntPtr(sessionCls, ObjCRuntime.RegisterSelector("alloc"));
            nint session = ObjCRuntime.MsgSend_IntPtr_IntPtr_IntPtr_IntPtr(
                alloc,
                ObjCRuntime.RegisterSelector("initWithURL:callbackURLScheme:completionHandler:"),
                authUrl,
                schemeStr,
                block);
            ObjCBlock.BlockRelease(block);

            if (session == 0)
            {
                state.Complete(new WebAuthenticatorResult(WebAuthenticatorStatus.Error, ErrorMessage: "Failed to initialize ASWebAuthenticationSession."));
                return;
            }

            state.AttachSession(session);

            nint providerCls = ObjCRuntime.GetClass("RaviaWebAuthPresentationProvider");
            nint provider = ObjCRuntime.MsgSend_IntPtr(
                ObjCRuntime.MsgSend_IntPtr(providerCls, ObjCRuntime.RegisterSelector("alloc")),
                ObjCRuntime.RegisterSelector("init"));
            state.AttachProvider(provider);
            s_presentationWindowHandle = windowHandle;

            ObjCRuntime.MsgSend_Void_IntPtr(session, ObjCRuntime.RegisterSelector("setPresentationContextProvider:"), provider);
            ObjCRuntime.MsgSend_Void_Bool(
                session,
                ObjCRuntime.RegisterSelector("setPrefersEphemeralWebBrowserSession:"),
                options.PreferEphemeralSession);

            bool started = ObjCRuntime.MsgSend_Bool(session, ObjCRuntime.RegisterSelector("start"));
            if (!started)
            {
                state.Complete(new WebAuthenticatorResult(WebAuthenticatorStatus.Error, ErrorMessage: "ASWebAuthenticationSession.start returned false."));
                state.ReleaseNativeOnMainThread();
            }
        }
        catch (Exception ex)
        {
            state.Complete(new WebAuthenticatorResult(WebAuthenticatorStatus.Error, ErrorMessage: ex.Message));
            state.ReleaseNativeOnMainThread();
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [ExcludeFromCodeCoverage]
    private static unsafe void EnsurePresentationProviderRegistered()
    {
        if (s_providerClassRegistered)
        {
            return;
        }

        nint nsObject = ObjCRuntime.GetClass("NSObject");
        nint cls = ObjCRuntime.AllocateClassPair(nsObject, "RaviaWebAuthPresentationProvider", 0);
        if (cls != 0)
        {
            delegate* unmanaged[Cdecl]<nint, nint, nint, nint> anchorImp = &PresentationAnchorImp;
            _ = ObjCRuntime.AddMethod(
                cls,
                ObjCRuntime.RegisterSelector("presentationAnchorForWebAuthenticationSession:"),
                (nint)anchorImp,
                "@@:@");
            ObjCRuntime.RegisterClassPair(cls);
        }

        s_providerClassRegistered = true;
    }

    [ExcludeFromCodeCoverage]
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint PresentationAnchorImp(nint self, nint cmd, nint session)
    {
        _ = self;
        _ = cmd;
        _ = session;
        return s_presentationWindowHandle;
    }

    [ExcludeFromCodeCoverage]
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void CompletionHandlerImp(nint blockPtr, nint callbackUrl, nint nsError)
    {
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            SessionState? state = ObjCBlock.TryGetContext<SessionState>(blockPtr);
            if (state is null)
            {
                return;
            }

            if (callbackUrl != 0)
            {
                string? raw = ObjCRuntime.ReadNSString(
                    ObjCRuntime.MsgSend_IntPtr(callbackUrl, ObjCRuntime.RegisterSelector("absoluteString")));
                if (!string.IsNullOrWhiteSpace(raw) && Uri.TryCreate(raw, UriKind.Absolute, out Uri? uri))
                {
                    state.Complete(WebAuthenticatorResult.Succeeded(uri));
                }
                else
                {
                    state.Complete(new WebAuthenticatorResult(WebAuthenticatorStatus.Error, ErrorMessage: "Invalid callback URI returned."));
                }
            }
            else if (nsError != 0)
            {
                nint code = ObjCRuntime.MsgSend_Nint(nsError, ObjCRuntime.RegisterSelector("code"));
                // ASWebAuthenticationSessionErrorCodeCanceledLogin == 1
                if (code == 1)
                {
                    state.Complete(new WebAuthenticatorResult(WebAuthenticatorStatus.Cancelled));
                }
                else
                {
                    string? desc = ObjCRuntime.ReadNSString(
                        ObjCRuntime.MsgSend_IntPtr(nsError, ObjCRuntime.RegisterSelector("localizedDescription")));
                    state.Complete(new WebAuthenticatorResult(WebAuthenticatorStatus.Error, ErrorMessage: desc ?? "Authentication failed."));
                }
            }
            else
            {
                state.Complete(new WebAuthenticatorResult(WebAuthenticatorStatus.Cancelled));
            }

            // Completion block runs on an arbitrary background queue; marshal ObjC release to main thread.
            state.ScheduleMainThreadRelease();
        }
        catch
        {
            // Never unwind managed exceptions across Objective-C block boundaries.
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [ExcludeFromCodeCoverage]
    private sealed class SessionState(MacOsWebAuthenticator owner, IBridgeHostContext context)
    {
        private readonly TaskCompletionSource<WebAuthenticatorResult> _tcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private nint _session;
        private nint _provider;

        public Task<WebAuthenticatorResult> Task => _tcs.Task;

        public void AttachSession(nint session) => Volatile.Write(ref _session, session);

        public void AttachProvider(nint provider) => Volatile.Write(ref _provider, provider);

        public void Complete(WebAuthenticatorResult result)
        {
            _ = _tcs.TrySetResult(result);
            owner.RemoveActiveSession(this);
        }

        public void CancelSession()
        {
            _ = _tcs.TrySetResult(new WebAuthenticatorResult(WebAuthenticatorStatus.Cancelled));
            owner.RemoveActiveSession(this);
            if (context.IsMainThread)
            {
                CancelAndReleaseOnMainThread();
                return;
            }

            if (!context.TryPostMainThreadAction(CancelAndReleaseOnMainThread))
            {
                // Host is already shutting down and main-thread queue is closed; release deterministically.
                ReleaseNativeOnMainThread();
            }
        }

        public void ScheduleMainThreadRelease()
        {
            if (context.IsMainThread)
            {
                ReleaseNativeOnMainThread();
                return;
            }

            if (!context.TryPostMainThreadAction(ReleaseNativeOnMainThread))
            {
                ReleaseNativeOnMainThread();
            }
        }

        private void CancelAndReleaseOnMainThread()
        {
            nint session = Volatile.Read(ref _session);
            if (session != 0)
            {
                ObjCRuntime.MsgSend_Void(session, ObjCRuntime.RegisterSelector("cancel"));
            }

            ReleaseNativeOnMainThread();
        }

        public void ReleaseNativeOnMainThread()
        {
            nint session = Interlocked.Exchange(ref _session, 0);
            nint provider = Interlocked.Exchange(ref _provider, 0);
            if (session == 0 && provider == 0)
            {
                return;
            }

            nint pool = ObjCRuntime.AutoreleasePoolPush();
            try
            {
                if (session != 0)
                {
                    ObjCRuntime.MsgSend_Void_IntPtr(session, ObjCRuntime.RegisterSelector("setPresentationContextProvider:"), 0);
                    ObjCRuntime.MsgSend_Void(session, ObjCRuntime.RegisterSelector("release"));
                }

                if (provider != 0)
                {
                    ObjCRuntime.MsgSend_Void(provider, ObjCRuntime.RegisterSelector("release"));
                }
            }
            finally
            {
                ObjCRuntime.AutoreleasePoolPop(pool);
            }
        }
    }
}
