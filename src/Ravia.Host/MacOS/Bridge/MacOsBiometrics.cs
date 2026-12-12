using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;

namespace Ravia.Host.MacOS.Bridge;

/// <summary>
/// NativeAOT-safe macOS <see cref="IBiometrics"/> backed by lazily loaded
/// <c>LocalAuthentication.framework</c> (<c>LAContext</c>) for Touch ID and macOS passcode fallback.
/// Immediately calls <see cref="ObjCBlock.BlockRelease"/> after handing the reply block to Objective-C
/// and invokes <c>invalidate</c> on cancellation.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class MacOsBiometrics(IBridgeHostContext hostContext) : IBiometrics
{
    private const string LocalAuthPath = "/System/Library/Frameworks/LocalAuthentication.framework/LocalAuthentication";

    // LAPolicy
    private const nint PolicyBiometrics = 1;
    private const nint PolicyDeviceOwnerAuthentication = 2;

    // LABiometryType
    private const nint BiometryTouchId = 1;
    private const nint BiometryFaceId = 2;
    private const nint BiometryOpticId = 4;

    private static bool s_frameworkLoaded;

    public bool IsSupported => OperatingSystem.IsMacOS();

    public ValueTask<BiometricCapability> GetCapabilityAsync(CancellationToken cancellationToken = default)
    {
        if (!IsSupported || cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new BiometricCapability(
                BiometricAvailability.Unavailable,
                BiometricKind.None,
                SupportsDeviceCredentialFallback: false));
        }

        if (!EnsureFrameworkLoaded())
        {
            return ValueTask.FromResult(new BiometricCapability(
                BiometricAvailability.Unavailable,
                BiometricKind.None,
                SupportsDeviceCredentialFallback: false,
                DiagnosticMessage: "LocalAuthentication.framework could not be loaded."));
        }

        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        nint ctx = CreateLaContext();
        if (ctx == 0)
        {
            return ValueTask.FromResult(new BiometricCapability(
                BiometricAvailability.Unavailable,
                BiometricKind.None,
                SupportsDeviceCredentialFallback: false));
        }

        try
        {
            return ValueTask.FromResult(QueryCapabilityOnContext(ctx));
        }
        finally
        {
            ObjCRuntime.MsgSend_Void(ctx, ObjCRuntime.RegisterSelector("release"));
        }
    }

    private static unsafe BiometricCapability QueryCapabilityOnContext(nint ctx)
    {
        nint selCanEval = ObjCRuntime.RegisterSelector("canEvaluatePolicy:error:");
        nint bioErr = 0;
        bool canBio = ObjCRuntime.MsgSend_Bool_Nint_IntPtrPtr(ctx, selCanEval, PolicyBiometrics, &bioErr);
        nint passErr = 0;
        bool canPass = ObjCRuntime.MsgSend_Bool_Nint_IntPtrPtr(ctx, selCanEval, PolicyDeviceOwnerAuthentication, &passErr);

        nint bioType = ObjCRuntime.MsgSend_Nint(ctx, ObjCRuntime.RegisterSelector("biometryType"));
        BiometricKind kind = bioType switch
        {
            BiometryTouchId => BiometricKind.TouchId,
            BiometryFaceId => BiometricKind.FaceId,
            BiometryOpticId => BiometricKind.OpticId,
            _ => BiometricKind.None,
        };

        if (canBio)
        {
            return new BiometricCapability(
                BiometricAvailability.Available,
                kind,
                SupportsDeviceCredentialFallback: canPass);
        }

        BiometricAvailability availability = MapAvailabilityError(bioErr);
        string? msg = ReadErrorDescription(bioErr != 0 ? bioErr : passErr);
        return new BiometricCapability(
            availability,
            kind,
            SupportsDeviceCredentialFallback: canPass,
            DiagnosticMessage: msg);
    }

    public ValueTask<BiometricAuthResult> AuthenticateAsync(
        BiometricAuthRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!request.IsValid)
        {
            return ValueTask.FromResult(new BiometricAuthResult(
                BiometricAuthStatus.InvalidRequest,
                "BiometricAuthRequest.Reason is required."));
        }

        if (!IsSupported)
        {
            return ValueTask.FromResult(new BiometricAuthResult(BiometricAuthStatus.Unavailable));
        }

        if (cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new BiometricAuthResult(BiometricAuthStatus.UserCancelled));
        }

        if (!EnsureFrameworkLoaded())
        {
            return ValueTask.FromResult(new BiometricAuthResult(
                BiometricAuthStatus.Unavailable,
                "LocalAuthentication.framework could not be loaded."));
        }

        return new ValueTask<BiometricAuthResult>(AuthenticateDeferredAsync(request, cancellationToken));
    }

    private async Task<BiometricAuthResult> AuthenticateDeferredAsync(
        BiometricAuthRequest request,
        CancellationToken cancellationToken)
    {
        nint ctx;
        nint policy = request.AllowDeviceCredentialFallback ? PolicyDeviceOwnerAuthentication : PolicyBiometrics;

        if (!TryPrepareAuthContext(request, policy, out ctx, out BiometricAuthResult preFailure))
        {
            return preFailure;
        }

        var tcs = new TaskCompletionSource<BiometricAuthResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ctxLock = new Lock();
        bool ctxReleased = false;

        void ReleaseContextOnce()
        {
            lock (ctxLock)
            {
                if (!ctxReleased && ctx != 0)
                {
                    ctxReleased = true;
                    ObjCRuntime.MsgSend_Void(ctx, ObjCRuntime.RegisterSelector("release"));
                }
            }
        }

        void InvalidateAndCancel()
        {
            lock (ctxLock)
            {
                if (!ctxReleased && ctx != 0)
                {
                    ObjCRuntime.MsgSend_Void(ctx, ObjCRuntime.RegisterSelector("invalidate"));
                }
            }

            _ = tcs.TrySetResult(new BiometricAuthResult(BiometricAuthStatus.UserCancelled));
        }

        CancellationTokenRegistration shutdownReg = default;
        try
        {
            shutdownReg = hostContext.ShutdownToken.Register(InvalidateAndCancel);
        }
        catch (ObjectDisposedException)
        {
            ReleaseContextOnce();
            return new BiometricAuthResult(BiometricAuthStatus.UserCancelled);
        }

        using CancellationTokenRegistration ownedShutdownReg = shutdownReg;
        using CancellationTokenRegistration cancelReg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(InvalidateAndCancel)
            : default;

        if (!TryDispatchEvaluatePolicy(ctx, policy, request.Reason, tcs))
        {
            ReleaseContextOnce();
            return new BiometricAuthResult(BiometricAuthStatus.Error, "Failed to allocate Objective-C reply block.");
        }

        try
        {
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            ReleaseContextOnce();
        }
    }

    private static unsafe bool TryPrepareAuthContext(
        BiometricAuthRequest request,
        nint policy,
        out nint ctx,
        out BiometricAuthResult failure)
    {
        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        ctx = CreateLaContext();
        if (ctx == 0)
        {
            failure = new BiometricAuthResult(BiometricAuthStatus.Unavailable);
            return false;
        }

        if (!string.IsNullOrWhiteSpace(request.NegativeButtonText))
        {
            nint nsCancel = ObjCRuntime.CreateNSString(request.NegativeButtonText);
            ObjCRuntime.MsgSend_Void_IntPtr(ctx, ObjCRuntime.RegisterSelector("setLocalizedCancelTitle:"), nsCancel);
        }

        nint preErr = 0;
        bool canEval = ObjCRuntime.MsgSend_Bool_Nint_IntPtrPtr(
            ctx,
            ObjCRuntime.RegisterSelector("canEvaluatePolicy:error:"),
            policy,
            &preErr);
        if (!canEval)
        {
            failure = MapAuthError(preErr);
            ObjCRuntime.MsgSend_Void(ctx, ObjCRuntime.RegisterSelector("release"));
            ctx = 0;
            return false;
        }

        failure = default;
        return true;
    }

    private static unsafe bool TryDispatchEvaluatePolicy(
        nint ctx,
        nint policy,
        string reason,
        TaskCompletionSource<BiometricAuthResult> tcs)
    {
        using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
        nint nsReason = ObjCRuntime.CreateNSString(reason);
        delegate* unmanaged[Cdecl]<nint, byte, nint, void> replyFn = &OnEvaluateReplyImp;
        nint replyBlock = ObjCBlock.CreateHeapBlock((nint)replyFn, tcs);
        if (replyBlock == 0)
        {
            return false;
        }

        try
        {
            ObjCRuntime.MsgSend_Void_Nint_IntPtr_IntPtr(
                ctx,
                ObjCRuntime.RegisterSelector("evaluatePolicy:localizedReason:reply:"),
                policy,
                nsReason,
                replyBlock);
            return true;
        }
        finally
        {
            // Release our +1 retain count immediately; LAContext independently retains the block until reply.
            ObjCBlock.BlockRelease(replyBlock);
        }
    }

    private static bool EnsureFrameworkLoaded()
    {
        if (Volatile.Read(ref s_frameworkLoaded))
        {
            return true;
        }

        ObjCRuntime.EnsureFrameworksLoaded();
        bool loaded = NativeLibrary.TryLoad(LocalAuthPath, out _);
        if (loaded)
        {
            Volatile.Write(ref s_frameworkLoaded, true);
        }

        return loaded;
    }

    private static nint CreateLaContext()
    {
        nint cls = ObjCRuntime.GetClass("LAContext");
        if (cls == 0)
        {
            return 0;
        }

        nint alloc = ObjCRuntime.MsgSend_IntPtr(cls, ObjCRuntime.RegisterSelector("alloc"));
        return alloc != 0 ? ObjCRuntime.MsgSend_IntPtr(alloc, ObjCRuntime.RegisterSelector("init")) : 0;
    }

    private static BiometricAvailability MapAvailabilityError(nint nsError)
    {
        if (nsError == 0)
        {
            return BiometricAvailability.Unavailable;
        }

        nint code = ObjCRuntime.MsgSend_Nint(nsError, ObjCRuntime.RegisterSelector("code"));
        return code switch
        {
            -7 => BiometricAvailability.NotEnrolled,
            -5 => BiometricAvailability.NotEnrolled,
            -6 => BiometricAvailability.NoHardware,
            -8 => BiometricAvailability.LockedOut,
            _ => BiometricAvailability.Unavailable,
        };
    }

    private static BiometricAuthResult MapAuthError(nint nsError)
    {
        if (nsError == 0)
        {
            return new BiometricAuthResult(BiometricAuthStatus.Failed);
        }

        nint code = ObjCRuntime.MsgSend_Nint(nsError, ObjCRuntime.RegisterSelector("code"));
        string? desc = ReadErrorDescription(nsError);
        BiometricAuthStatus status = code switch
        {
            -2 or -4 or -9 => BiometricAuthStatus.UserCancelled,
            -3 => BiometricAuthStatus.FallbackRequested,
            -1 => BiometricAuthStatus.Failed,
            -8 => BiometricAuthStatus.LockedOut,
            -7 or -5 => BiometricAuthStatus.NotEnrolled,
            -6 => BiometricAuthStatus.Unavailable,
            _ => BiometricAuthStatus.Error,
        };
        return new BiometricAuthResult(status, desc);
    }

    private static string? ReadErrorDescription(nint nsError)
    {
        if (nsError == 0)
        {
            return null;
        }

        nint desc = ObjCRuntime.MsgSend_IntPtr(nsError, ObjCRuntime.RegisterSelector("localizedDescription"));
        return ObjCRuntime.ReadNSString(desc);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnEvaluateReplyImp(nint blockPtr, byte success, nint nsError)
    {
        try
        {
            var tcs = ObjCBlock.TryGetContext<TaskCompletionSource<BiometricAuthResult>>(blockPtr);
            if (tcs is null)
            {
                return;
            }

            if (success != 0)
            {
                _ = tcs.TrySetResult(BiometricAuthResult.Succeeded);
            }
            else
            {
                using var pool = new AutoreleasePoolScope(ObjCRuntime.AutoreleasePoolPush());
                _ = tcs.TrySetResult(MapAuthError(nsError));
            }
        }
        catch
        {
            // Never unwind managed exceptions into LocalAuthentication.
        }
    }
}
