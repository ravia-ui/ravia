namespace Ravia.Bridge;

/// <summary>Outcome status returned by <see cref="ISecureStore"/> operations.</summary>
public enum SecureStoreStatus : byte
{
    /// <summary>Operation succeeded.</summary>
    Ok = 0,

    /// <summary>No secret exists for the specified service/account pair.</summary>
    NotFound = 1,

    /// <summary>OS denied access or user cancelled authentication.</summary>
    AccessDenied = 2,

    /// <summary>Secure storage is unavailable on the current platform or host.</summary>
    Unavailable = 3,

    /// <summary>Platform secure store returned an unexpected error.</summary>
    Error = 4,
}

/// <summary>
/// Result returned by <see cref="ISecureStore.GetAsync"/>.
/// </summary>
/// <param name="Status">Operation status.</param>
/// <param name="Value">Retrieved secret string when <see cref="Status"/> is <see cref="SecureStoreStatus.Ok"/>.</param>
/// <param name="ErrorMessage">Optional diagnostic detail when <see cref="Status"/> indicates failure.</param>
public readonly record struct SecureStoreResult(
    SecureStoreStatus Status,
    string? Value = null,
    string? ErrorMessage = null)
{
    /// <summary>True when <see cref="Status"/> is <see cref="SecureStoreStatus.Ok"/>.</summary>
    public bool IsSuccess => Status == SecureStoreStatus.Ok;

    /// <summary>Creates a successful result carrying <paramref name="value"/>.</summary>
    public static SecureStoreResult Found(string value) => new(SecureStoreStatus.Ok, value);

    /// <summary>Shared not-found result.</summary>
    public static readonly SecureStoreResult Missing = new(SecureStoreStatus.NotFound);
}

/// <summary>
/// NativeAOT-safe OS credential/keychain storage abstraction (e.g., macOS Keychain Services <c>SecItem*</c>).
/// </summary>
public interface ISecureStore
{
    /// <summary>True when OS secure storage is supported on the active host.</summary>
    bool IsSupported { get; }

    /// <summary>Retrieves the secret stored for (<paramref name="service"/>, <paramref name="account"/>).</summary>
    ValueTask<SecureStoreResult> GetAsync(
        string service,
        string account,
        CancellationToken cancellationToken = default);

    /// <summary>Stores or updates (upserts) <paramref name="secret"/> for (<paramref name="service"/>, <paramref name="account"/>).</summary>
    ValueTask<SecureStoreStatus> SetAsync(
        string service,
        string account,
        string secret,
        CancellationToken cancellationToken = default);

    /// <summary>Removes the secret stored for (<paramref name="service"/>, <paramref name="account"/>).</summary>
    ValueTask<SecureStoreStatus> RemoveAsync(
        string service,
        string account,
        CancellationToken cancellationToken = default);
}
