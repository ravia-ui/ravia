namespace Ravia.Bridge;

/// <summary>Hardware/enrollment availability reported by <see cref="IBiometrics.GetCapabilityAsync"/>.</summary>
public enum BiometricAvailability : byte
{
    /// <summary>Biometric authentication is enrolled and ready to prompt.</summary>
    Available = 0,

    /// <summary>Biometric hardware is present, but no biometric credentials are enrolled.</summary>
    NotEnrolled = 1,

    /// <summary>Device has no biometric sensor hardware.</summary>
    NoHardware = 2,

    /// <summary>Biometrics are temporarily or permanently locked out due to failed attempts.</summary>
    LockedOut = 3,

    /// <summary>Biometrics are restricted by device policy or missing OS permission.</summary>
    Restricted = 4,

    /// <summary>Biometrics are unavailable on this host.</summary>
    Unavailable = 5,

    /// <summary>An OS error occurred while probing capability.</summary>
    Error = 6,
}

/// <summary>Biometric sensor modality reported by <see cref="BiometricCapability"/>.</summary>
public enum BiometricKind : byte
{
    /// <summary>No biometric sensor.</summary>
    None = 0,

    /// <summary>Apple Touch ID fingerprint sensor.</summary>
    TouchId = 1,

    /// <summary>Apple Face ID depth camera.</summary>
    FaceId = 2,

    /// <summary>Apple Optic ID iris recognition.</summary>
    OpticId = 3,

    /// <summary>Android fingerprint sensor.</summary>
    Fingerprint = 4,

    /// <summary>Android face recognition sensor.</summary>
    Face = 5,

    /// <summary>Android iris sensor.</summary>
    Iris = 6,

    /// <summary>Class 3 (Strong) Android biometric.</summary>
    StrongBiometric = 7,

    /// <summary>Class 2 (Weak) Android biometric.</summary>
    WeakBiometric = 8,

    /// <summary>OS passcode/PIN/pattern device credential fallback only.</summary>
    DeviceCredential = 9,
}

/// <summary>Structured biometric capability report from <see cref="IBiometrics.GetCapabilityAsync"/>.</summary>
public readonly record struct BiometricCapability(
    BiometricAvailability Availability,
    BiometricKind Kind,
    bool SupportsDeviceCredentialFallback,
    string? DiagnosticMessage = null)
{
    /// <summary>True when <see cref="Availability"/> is <see cref="BiometricAvailability.Available"/>.</summary>
    public bool IsAvailable => Availability == BiometricAvailability.Available;
}

/// <summary>Prompt configuration for <see cref="IBiometrics.AuthenticateAsync"/>.</summary>
/// <param name="Reason">Localized explanation shown to the user describing why authentication is requested.</param>
/// <param name="Title">Optional prompt dialog title (used on Android <c>BiometricPrompt</c>).</param>
/// <param name="Subtitle">Optional prompt dialog subtitle (used on Android <c>BiometricPrompt</c>).</param>
/// <param name="NegativeButtonText">Optional cancel/negative button text when device credential fallback is disabled.</param>
/// <param name="AllowDeviceCredentialFallback">When <c>true</c>, permits OS passcode/PIN/password fallback where supported by the OS.</param>
/// <param name="RequireConfirmation">When <c>true</c>, asks Android passive biometrics (e.g., face unlock) for explicit confirmation.</param>
public readonly record struct BiometricAuthRequest(
    string Reason,
    string? Title = null,
    string? Subtitle = null,
    string? NegativeButtonText = null,
    bool AllowDeviceCredentialFallback = true,
    bool RequireConfirmation = true)
{
    /// <summary>True when <see cref="Reason"/> is non-empty.</summary>
    public bool IsValid => !string.IsNullOrWhiteSpace(Reason);
}

/// <summary>Outcome status returned by <see cref="IBiometrics.AuthenticateAsync"/>.</summary>
public enum BiometricAuthStatus : byte
{
    /// <summary>User authenticated successfully.</summary>
    Succeeded = 0,

    /// <summary>User dismissed or cancelled the authentication prompt.</summary>
    UserCancelled = 1,

    /// <summary>User selected the app-defined fallback button.</summary>
    FallbackRequested = 2,

    /// <summary>Authentication failed (mismatch or too many invalid attempts).</summary>
    Failed = 3,

    /// <summary>Biometrics locked out by the OS.</summary>
    LockedOut = 4,

    /// <summary>No biometrics or device credentials enrolled.</summary>
    NotEnrolled = 5,

    /// <summary>Biometric authentication is unavailable on this host.</summary>
    Unavailable = 6,

    /// <summary>The <see cref="BiometricAuthRequest"/> was invalid (e.g., empty <see cref="BiometricAuthRequest.Reason"/>).</summary>
    InvalidRequest = 7,

    /// <summary>An unexpected OS error occurred.</summary>
    Error = 8,
}

/// <summary>Result returned by <see cref="IBiometrics.AuthenticateAsync"/>.</summary>
public readonly record struct BiometricAuthResult(
    BiometricAuthStatus Status,
    string? ErrorMessage = null)
{
    /// <summary>Pre-allocated succeeded authentication result.</summary>
    public static BiometricAuthResult Succeeded { get; } = new(BiometricAuthStatus.Succeeded);

    /// <summary>True when <see cref="Status"/> is <see cref="BiometricAuthStatus.Succeeded"/>.</summary>
    public bool IsSucceeded => Status == BiometricAuthStatus.Succeeded;
}

/// <summary>
/// Native OS biometric authentication capability (Apple <c>LAContext</c> Face ID / Touch ID on macOS and iOS,
/// Android API 28+ framework <c>BiometricPrompt</c> with zero AndroidX).
/// </summary>
public interface IBiometrics
{
    /// <summary>True when this host integrates native biometric authentication.</summary>
    bool IsSupported { get; }

    /// <summary>Queries hardware availability, biometric modality, and enrollment state without prompting the user.</summary>
    ValueTask<BiometricCapability> GetCapabilityAsync(CancellationToken cancellationToken = default);

    /// <summary>Prompts the user for native biometric (and optionally device credential) authentication.</summary>
    ValueTask<BiometricAuthResult> AuthenticateAsync(
        BiometricAuthRequest request,
        CancellationToken cancellationToken = default);
}
