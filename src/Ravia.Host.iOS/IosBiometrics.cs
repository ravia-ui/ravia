#if IOS
using LocalAuthentication;
using Ravia.Bridge;

namespace Ravia.Host;

/// <summary>
/// Shared NativeAOT-safe iOS <see cref="IBiometrics"/> implementation backed directly by
/// <see cref="LAContext"/> (Face ID / Touch ID / Optic ID), linked across <c>Ravia.Host.iOS</c>
/// and <c>Ravia.Bridge.MauiEssentials</c> with zero <c>Microsoft.Maui.Controls</c>.
/// </summary>
internal sealed class IosBiometrics(IBridgeHostContext hostContext) : IBiometrics
{
    public bool IsSupported => true;

    public ValueTask<BiometricCapability> GetCapabilityAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new BiometricCapability(
                BiometricAvailability.Unavailable,
                BiometricKind.None,
                SupportsDeviceCredentialFallback: false,
                DiagnosticMessage: "Cancelled."));
        }

        using var context = new LAContext();
        bool canBiometrics = context.CanEvaluatePolicy(LAPolicy.DeviceOwnerAuthenticationWithBiometrics, out NSError? bioError);
        bool canPasscode = context.CanEvaluatePolicy(LAPolicy.DeviceOwnerAuthentication, out NSError? passcodeError);
        BiometricKind kind = MapBiometryType(context.BiometryType);

        if (canBiometrics)
        {
            return ValueTask.FromResult(new BiometricCapability(
                BiometricAvailability.Available,
                kind,
                SupportsDeviceCredentialFallback: canPasscode));
        }

        BiometricAvailability availability = MapAvailability(bioError);
        string? diag = bioError?.LocalizedDescription ?? passcodeError?.LocalizedDescription;
        return ValueTask.FromResult(new BiometricCapability(
            availability,
            kind,
            SupportsDeviceCredentialFallback: canPasscode,
            DiagnosticMessage: diag));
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

        if (cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new BiometricAuthResult(BiometricAuthStatus.UserCancelled));
        }

        return new ValueTask<BiometricAuthResult>(AuthenticateDeferredAsync(request, cancellationToken));
    }

    private async Task<BiometricAuthResult> AuthenticateDeferredAsync(
        BiometricAuthRequest request,
        CancellationToken cancellationToken)
    {
        using var context = new LAContext();
        if (!string.IsNullOrWhiteSpace(request.NegativeButtonText))
        {
            context.LocalizedCancelTitle = request.NegativeButtonText;
        }

        LAPolicy policy = request.AllowDeviceCredentialFallback
            ? LAPolicy.DeviceOwnerAuthentication
            : LAPolicy.DeviceOwnerAuthenticationWithBiometrics;

        if (!context.CanEvaluatePolicy(policy, out NSError? preError))
        {
            return MapError(preError);
        }

        var tcs = new TaskCompletionSource<BiometricAuthResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        void InvalidateAndCancel()
        {
            _ = tcs.TrySetResult(new BiometricAuthResult(BiometricAuthStatus.UserCancelled));
            try
            {
                context.Invalidate();
            }
            catch
            {
                // Best-effort cancellation on already-completed LAContext.
            }
        }

        CancellationTokenRegistration shutdownReg = default;
        try
        {
            shutdownReg = hostContext.ShutdownToken.Register(InvalidateAndCancel);
        }
        catch (ObjectDisposedException)
        {
            return new BiometricAuthResult(BiometricAuthStatus.UserCancelled);
        }

        using CancellationTokenRegistration ownedShutdownReg = shutdownReg;
        using CancellationTokenRegistration cancelReg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(InvalidateAndCancel)
            : default;

        context.EvaluatePolicy(policy, request.Reason, (success, error) =>
        {
            if (success)
            {
                _ = tcs.TrySetResult(BiometricAuthResult.Succeeded);
            }
            else
            {
                _ = tcs.TrySetResult(MapError(error));
            }
        });

        return await tcs.Task.ConfigureAwait(false);
    }

    private static BiometricKind MapBiometryType(LABiometryType type) => type switch
    {
        LABiometryType.TouchId => BiometricKind.TouchId,
        LABiometryType.FaceId => BiometricKind.FaceId,
        _ => (long)type == 4L ? BiometricKind.OpticId : BiometricKind.None,
    };

    private static BiometricAvailability MapAvailability(NSError? error)
    {
        if (error is null)
        {
            return BiometricAvailability.Unavailable;
        }

        return (LAStatus)(long)error.Code switch
        {
            LAStatus.BiometryNotEnrolled => BiometricAvailability.NotEnrolled,
            LAStatus.BiometryNotAvailable => BiometricAvailability.NoHardware,
            LAStatus.BiometryLockout => BiometricAvailability.LockedOut,
            LAStatus.PasscodeNotSet => BiometricAvailability.NotEnrolled,
            _ => BiometricAvailability.Unavailable,
        };
    }

    private static BiometricAuthResult MapError(NSError? error)
    {
        if (error is null)
        {
            return new BiometricAuthResult(BiometricAuthStatus.Failed);
        }

        string? msg = error.LocalizedDescription;
        BiometricAuthStatus status = (LAStatus)(long)error.Code switch
        {
            LAStatus.UserCancel or LAStatus.SystemCancel or LAStatus.AppCancel => BiometricAuthStatus.UserCancelled,
            LAStatus.UserFallback => BiometricAuthStatus.FallbackRequested,
            LAStatus.AuthenticationFailed => BiometricAuthStatus.Failed,
            LAStatus.BiometryLockout => BiometricAuthStatus.LockedOut,
            LAStatus.BiometryNotEnrolled or LAStatus.PasscodeNotSet => BiometricAuthStatus.NotEnrolled,
            LAStatus.BiometryNotAvailable => BiometricAuthStatus.Unavailable,
            _ => BiometricAuthStatus.Error,
        };
        return new BiometricAuthResult(status, msg);
    }
}
#endif
