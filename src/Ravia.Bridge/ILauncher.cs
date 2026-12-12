namespace Ravia.Bridge;

/// <summary>Outcome of an <see cref="ILauncher"/> open request.</summary>
public enum LauncherStatus : byte
{
    /// <summary>The URI or file was handed off to the OS handler.</summary>
    Opened = 0,

    /// <summary>No installed OS handler can open the target URI or file.</summary>
    CannotOpen = 1,

    /// <summary>The URI or file path was malformed or empty.</summary>
    InvalidUri = 2,

    /// <summary>The request was cancelled via <see cref="CancellationToken"/>.</summary>
    Cancelled = 3,

    /// <summary>Launcher bridge is unavailable on this host.</summary>
    Unavailable = 4,

    /// <summary>An unexpected OS error occurred while opening the target.</summary>
    Error = 5,
}

/// <summary>Result returned by <see cref="ILauncher.OpenAsync"/> and <see cref="ILauncher.OpenFileAsync"/>.</summary>
/// <param name="Status">Structured outcome status.</param>
/// <param name="ErrorMessage">Optional diagnostic error message when <paramref name="Status"/> is not <see cref="LauncherStatus.Opened"/>.</param>
public readonly record struct LauncherResult(
    LauncherStatus Status,
    string? ErrorMessage = null)
{
    /// <summary>Pre-allocated successful launch result.</summary>
    public static LauncherResult Opened { get; } = new(LauncherStatus.Opened);

    /// <summary>True when <see cref="Status"/> is <see cref="LauncherStatus.Opened"/>.</summary>
    public bool IsOpened => Status == LauncherStatus.Opened;
}

/// <summary>
/// Native OS URI and file launcher capability (external browser, mailto, tel, custom schemes, and default file viewers).
/// </summary>
public interface ILauncher
{
    /// <summary>True when this host supports launching external URIs or files.</summary>
    bool IsSupported { get; }

    /// <summary>Checks whether the OS has a registered handler capable of opening <paramref name="uri"/>.</summary>
    ValueTask<bool> CanOpenAsync(Uri uri, CancellationToken cancellationToken = default);

    /// <summary>Opens <paramref name="uri"/> using the OS default handler.</summary>
    ValueTask<LauncherResult> OpenAsync(Uri uri, CancellationToken cancellationToken = default);

    /// <summary>Opens a local file at <paramref name="filePath"/> using the OS default application.</summary>
    ValueTask<LauncherResult> OpenFileAsync(string filePath, CancellationToken cancellationToken = default);
}
