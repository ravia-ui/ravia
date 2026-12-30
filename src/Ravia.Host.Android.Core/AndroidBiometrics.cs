#if ANDROID
using Android.Content;
using Android.Content.PM;
using Android.Hardware.Biometrics;
using Android.OS;
using Java.Util.Concurrent;
#if RAVIA_BRIDGE_MAUI_ESSENTIALS
using Ravia.Host;

namespace Ravia.Bridge.MauiEssentials;
#else
using Ravia.Bridge;

namespace Ravia.Host;
#endif

/// <summary>
/// Bare platform Android API 28+ <see cref="IBiometrics"/> implementation backed directly by
/// <see cref="BiometricPrompt"/> (zero AndroidX, zero AppCompat, zero <c>Microsoft.Maui.Controls</c>),
/// linked across <c>Ravia.Host.Android</c> and <c>Ravia.Bridge.MauiEssentials</c>.
/// </summary>
internal sealed class AndroidBiometrics(
    IBridgeHostContext hostContext,
    Func<Activity?>? fallbackActivityResolver = null) : IBiometrics
{
    public bool IsSupported => OperatingSystem.IsAndroidVersionAtLeast(28);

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

        int sdkInt = (int)Build.VERSION.SdkInt;
        AndroidBiometricPromptConfig cfg = MobileBridgeMapping.SelectAndroidBiometricPromptConfig(
            sdkInt,
            allowDeviceCredentialFallback: true);
        if (!cfg.Supported)
        {
            return ValueTask.FromResult(new BiometricCapability(
                BiometricAvailability.Unavailable,
                BiometricKind.None,
                SupportsDeviceCredentialFallback: false,
                DiagnosticMessage: "Android BiometricPrompt requires API 28+."));
        }

        Context? context = ResolveContext();
        if (context is null)
        {
            return ValueTask.FromResult(new BiometricCapability(
                BiometricAvailability.Unavailable,
                BiometricKind.None,
                SupportsDeviceCredentialFallback: false,
                DiagnosticMessage: "Android Context is unavailable."));
        }

        BiometricKind hardwareKind = DetectHardwareKind(context.PackageManager);

        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            var manager = context.GetSystemService(Context.BiometricService) as BiometricManager;
            if (manager is null)
            {
                return ValueTask.FromResult(new BiometricCapability(
                    BiometricAvailability.NoHardware,
                    BiometricKind.None,
                    SupportsDeviceCredentialFallback: false));
            }

            BiometricCode code;
            bool supportsDeviceCredential;
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                AndroidBiometricPromptConfig bioOnly = MobileBridgeMapping.SelectAndroidBiometricPromptConfig(
                    sdkInt,
                    allowDeviceCredentialFallback: false);
                code = (BiometricCode)manager.CanAuthenticate(bioOnly.AllowedAuthenticatorsMask);
                BiometricCode withCred = (BiometricCode)manager.CanAuthenticate(cfg.AllowedAuthenticatorsMask);
                supportsDeviceCredential = withCred == BiometricCode.Success;
            }
            else
            {
#pragma warning disable CA1422 // Parameterless CanAuthenticate() is the only API available on Android 10 (API 29).
                code = (BiometricCode)manager.CanAuthenticate();
#pragma warning restore CA1422
                supportsDeviceCredential = true;
            }

            BiometricAvailability availability = MapBiometricCode(code);
            BiometricKind resolvedKind = hardwareKind != BiometricKind.None
                ? hardwareKind
                : (availability == BiometricAvailability.Available ? BiometricKind.StrongBiometric : BiometricKind.None);
            return ValueTask.FromResult(new BiometricCapability(
                availability,
                resolvedKind,
                SupportsDeviceCredentialFallback: supportsDeviceCredential));
        }

        // API 28 fallback: BiometricManager does not exist; inspect PackageManager hardware features.
        bool hasHardware = hardwareKind != BiometricKind.None;
        return ValueTask.FromResult(new BiometricCapability(
            hasHardware ? BiometricAvailability.Available : BiometricAvailability.NoHardware,
            hardwareKind,
            SupportsDeviceCredentialFallback: false));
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

        if (!OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            return ValueTask.FromResult(new BiometricAuthResult(
                BiometricAuthStatus.Unavailable,
                "Android BiometricPrompt requires API 28+."));
        }

        return new ValueTask<BiometricAuthResult>(AuthenticateDeferredAsync(request, cancellationToken));
    }

    private async Task<BiometricAuthResult> AuthenticateDeferredAsync(
        BiometricAuthRequest request,
        CancellationToken cancellationToken)
    {
        Activity? activity = ResolveActivity();
        if (activity is null || activity.IsFinishing || activity.IsDestroyed)
        {
            return new BiometricAuthResult(BiometricAuthStatus.Unavailable, "No active Android Activity is available.");
        }

        int sdkInt = (int)Build.VERSION.SdkInt;
        AndroidBiometricPromptConfig cfg = MobileBridgeMapping.SelectAndroidBiometricPromptConfig(
            sdkInt,
            request.AllowDeviceCredentialFallback);
        if (!cfg.Supported)
        {
            return new BiometricAuthResult(BiometricAuthStatus.Unavailable);
        }

        var tcs = new TaskCompletionSource<BiometricAuthResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var signal = new CancellationSignal();
        var signalLock = new Lock();
        bool signalDisposed = false;

        void DisposeSignalOnce()
        {
            lock (signalLock)
            {
                if (!signalDisposed)
                {
                    signalDisposed = true;
                    signal.Dispose();
                }
            }
        }

        void CancelPrompt()
        {
            lock (signalLock)
            {
                if (!signalDisposed)
                {
                    try
                    {
                        if (!signal.IsCanceled)
                        {
                            signal.Cancel();
                        }
                    }
                    catch
                    {
                        // Best-effort cancellation on Android CancellationSignal.
                    }
                }
            }

            _ = tcs.TrySetResult(new BiometricAuthResult(BiometricAuthStatus.UserCancelled));
        }

        CancellationTokenRegistration shutdownReg = default;
        try
        {
            shutdownReg = hostContext.ShutdownToken.Register(CancelPrompt);
        }
        catch (ObjectDisposedException)
        {
            DisposeSignalOnce();
            return new BiometricAuthResult(BiometricAuthStatus.UserCancelled);
        }

        using CancellationTokenRegistration ownedShutdownReg = shutdownReg;
        using CancellationTokenRegistration cancelReg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(CancelPrompt)
            : default;

        bool posted = hostContext.TryPostMainThreadAction(() =>
        {
            if (cancellationToken.IsCancellationRequested ||
                hostContext.ShutdownToken.IsCancellationRequested ||
                activity.IsFinishing ||
                activity.IsDestroyed)
            {
                _ = tcs.TrySetResult(new BiometricAuthResult(BiometricAuthStatus.UserCancelled));
                DisposeSignalOnce();
                return;
            }

            try
            {
                IExecutor? executor = activity.MainExecutor;
                if (executor is null)
                {
                    _ = tcs.TrySetResult(new BiometricAuthResult(BiometricAuthStatus.Unavailable, "Activity.MainExecutor is unavailable."));
                    DisposeSignalOnce();
                    return;
                }

                string title = string.IsNullOrWhiteSpace(request.Title) ? "Authenticate" : request.Title;
                using var builder = new BiometricPrompt.Builder(activity);
                _ = builder.SetTitle(title);
                if (!string.IsNullOrWhiteSpace(request.Subtitle))
                {
                    _ = builder.SetSubtitle(request.Subtitle);
                }

                _ = builder.SetDescription(request.Reason);

                if (OperatingSystem.IsAndroidVersionAtLeast(29))
                {
                    _ = builder.SetConfirmationRequired(request.RequireConfirmation);
                }

                if (OperatingSystem.IsAndroidVersionAtLeast(30) && cfg.UseAllowedAuthenticators)
                {
                    _ = builder.SetAllowedAuthenticators(cfg.AllowedAuthenticatorsMask);
                }
                else if (OperatingSystem.IsAndroidVersionAtLeast(29) && cfg.UseDeviceCredentialAllowedFlag)
                {
                    EnableLegacyDeviceCredentialFallback(builder);
                }

                if (cfg.RequiresNegativeButton)
                {
                    string negativeLabel = string.IsNullOrWhiteSpace(request.NegativeButtonText)
                        ? "Cancel"
                        : request.NegativeButtonText;
                    _ = builder.SetNegativeButton(
                        negativeLabel,
                        executor,
                        new NegativeButtonClickListener(tcs, DisposeSignalOnce));
                }

                using BiometricPrompt prompt = builder.Build();
                var callback = new RaviaBiometricAuthCallback(tcs, DisposeSignalOnce);
                lock (signalLock)
                {
                    if (signalDisposed || tcs.Task.IsCompleted || cancellationToken.IsCancellationRequested || hostContext.ShutdownToken.IsCancellationRequested)
                    {
                        _ = tcs.TrySetResult(new BiometricAuthResult(BiometricAuthStatus.UserCancelled));
                        return;
                    }

                    prompt.Authenticate(signal, executor, callback);
                }
            }
            catch (Exception ex)
            {
                _ = tcs.TrySetResult(new BiometricAuthResult(BiometricAuthStatus.Error, ex.Message));
                DisposeSignalOnce();
            }
        });

        if (!posted)
        {
            _ = tcs.TrySetResult(new BiometricAuthResult(BiometricAuthStatus.UserCancelled));
            DisposeSignalOnce();
        }

        BiometricAuthResult result = await tcs.Task.ConfigureAwait(false);
        DisposeSignalOnce();
        return result;
    }

    private Activity? ResolveActivity()
    {
        if (hostContext.TryGetHostExtension<IAndroidPlatformLifecycleSource>(out IAndroidPlatformLifecycleSource? lifecycle) &&
            lifecycle.CurrentActivityObject is Activity lifecycleActivity)
        {
            return lifecycleActivity;
        }

        return fallbackActivityResolver?.Invoke();
    }

    private Context? ResolveContext() =>
        ResolveActivity() ?? global::Android.App.Application.Context;

    private static BiometricKind DetectHardwareKind(PackageManager? pm)
    {
        if (pm is null)
        {
            return BiometricKind.None;
        }

        if (pm.HasSystemFeature(PackageManager.FeatureFingerprint))
        {
            return BiometricKind.Fingerprint;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            if (pm.HasSystemFeature(PackageManager.FeatureFace))
            {
                return BiometricKind.Face;
            }

            if (pm.HasSystemFeature(PackageManager.FeatureIris))
            {
                return BiometricKind.Iris;
            }
        }

        return BiometricKind.None;
    }

    [global::System.Runtime.Versioning.SupportedOSPlatform("android29.0")]
    private static BiometricAvailability MapBiometricCode(BiometricCode code) => code switch
    {
        BiometricCode.Success => BiometricAvailability.Available,
        BiometricCode.ErrorNoneEnrolled => BiometricAvailability.NotEnrolled,
        BiometricCode.ErrorNoHardware => BiometricAvailability.NoHardware,
        BiometricCode.ErrorHwUnavailable => BiometricAvailability.Unavailable,
        _ => BiometricAvailability.Unavailable,
    };

    [global::System.Runtime.Versioning.SupportedOSPlatform("android29.0")]
    private static void EnableLegacyDeviceCredentialFallback(BiometricPrompt.Builder builder)
    {
#pragma warning disable CA1422 // Required exclusively on Android 10 (API 29) where SetAllowedAuthenticators does not exist.
        _ = builder.SetDeviceCredentialAllowed(true);
#pragma warning restore CA1422
    }

    private static BiometricAuthStatus MapErrorCode(BiometricErrorCode code) => code switch
    {
        BiometricErrorCode.UserCanceled or BiometricErrorCode.Canceled => BiometricAuthStatus.UserCancelled,
        (BiometricErrorCode)13 => BiometricAuthStatus.FallbackRequested,
        BiometricErrorCode.Lockout or BiometricErrorCode.LockoutPermanent => BiometricAuthStatus.LockedOut,
        BiometricErrorCode.NoBiometrics or (BiometricErrorCode)14 => BiometricAuthStatus.NotEnrolled, // 14 = NoDeviceCredential (API 29+)
        BiometricErrorCode.HwNotPresent or BiometricErrorCode.HwUnavailable => BiometricAuthStatus.Unavailable,
        _ => BiometricAuthStatus.Error,
    };

    private sealed class NegativeButtonClickListener(
        TaskCompletionSource<BiometricAuthResult> tcs,
        Action onFinished) : Java.Lang.Object, IDialogInterfaceOnClickListener
    {
        public void OnClick(IDialogInterface? dialog, int which)
        {
            _ = tcs.TrySetResult(new BiometricAuthResult(BiometricAuthStatus.FallbackRequested));
            onFinished();
        }
    }

    private sealed class RaviaBiometricAuthCallback(
        TaskCompletionSource<BiometricAuthResult> tcs,
        Action onFinished) : BiometricPrompt.AuthenticationCallback
    {
        public override void OnAuthenticationSucceeded(BiometricPrompt.AuthenticationResult? result)
        {
            _ = tcs.TrySetResult(BiometricAuthResult.Succeeded);
            onFinished();
        }

        public override void OnAuthenticationError(BiometricErrorCode errorCode, Java.Lang.ICharSequence? errString)
        {
            _ = tcs.TrySetResult(new BiometricAuthResult(MapErrorCode(errorCode), errString?.ToString()));
            onFinished();
        }

        public override void OnAuthenticationFailed()
        {
            // Android BiometricPrompt keeps the sheet open for retries; terminal outcome arrives via Succeeded or Error.
        }
    }
}
#endif
