namespace Ravia.Testing.Devices;

/// <summary>Target mobile operating system for native OS permission-dialog automation.</summary>
public enum OsDialogPlatform
{
    /// <summary>Apple iOS Simulator or physical device (<c>simctl privacy</c> / <c>XCUITest</c>).</summary>
    Ios = 0,

    /// <summary>Android Emulator or physical device (<c>adb shell pm</c> / <c>uiautomator</c>).</summary>
    Android = 1,
}

/// <summary>Action to take on a native OS permission or system alert dialog.</summary>
public enum OsDialogAction
{
    /// <summary>Grant / accept the permission dialog.</summary>
    Allow = 0,

    /// <summary>Deny / decline the permission dialog.</summary>
    Deny = 1,

    /// <summary>Dismiss or cancel the dialog without granting.</summary>
    Dismiss = 2,

    /// <summary>Grant one-time permission ("Allow Once" / "Only this time").</summary>
    AllowOnce = 3,

    /// <summary>Grant foreground permission ("While using the app").</summary>
    WhileUsing = 4,
}

/// <summary>Request parameters for <see cref="IOsDialogHelper.HandlePermissionDialogAsync"/>.</summary>
public sealed record OsDialogRequest
{
    /// <summary>Target mobile platform (<see cref="OsDialogPlatform.Ios"/> or <see cref="OsDialogPlatform.Android"/>).</summary>
    public required OsDialogPlatform Platform { get; init; }

    /// <summary>Desired button or permission action.</summary>
    public required OsDialogAction Action { get; init; }

    /// <summary>Optional explicit button label to match (case-insensitive) instead of built-in OS defaults.</summary>
    public string? ButtonLabel { get; init; }

    /// <summary>Optional device serial (<c>adb -s</c>) or simulator UDID (<c>simctl</c> / <c>xcodebuild</c>; defaults to <c>booted</c> on iOS).</summary>
    public string? DeviceId { get; init; }

    /// <summary>Optional app bundle ID (iOS) or package name (Android) for deterministic <c>simctl privacy</c> / <c>pm grant</c> fast paths.</summary>
    public string? AppIdentifier { get; init; }

    /// <summary>Optional OS service (iOS, e.g., <c>camera</c>) or Android runtime permission (e.g., <c>android.permission.CAMERA</c>).</summary>
    public string? PermissionOrService { get; init; }

    /// <summary>Optional path to a prebuilt <c>.xctestrun</c> SpringBoard alert handler bundle for live iOS XCUITest automation.</summary>
    public string? XcTestRunPath { get; init; }
}

/// <summary>Structured outcome returned by <see cref="IOsDialogHelper.HandlePermissionDialogAsync"/>.</summary>
public sealed record OsDialogResult
{
    /// <summary><c>true</c> when the OS permission or alert dialog was handled successfully.</summary>
    public bool Handled { get; init; }

    /// <summary>Target platform that was automated.</summary>
    public OsDialogPlatform Platform { get; init; }

    /// <summary>Requested action.</summary>
    public OsDialogAction Action { get; init; }

    /// <summary>Execution strategy used (e.g., <c>uiautomator-tap</c>, <c>adb-pm-grant</c>, <c>simctl-privacy-grant</c>, <c>xcuitest-springboard</c>).</summary>
    public required string Strategy { get; init; }

    /// <summary>Matched dialog button label or granted permission/service name, when available.</summary>
    public string? MatchedButtonLabel { get; init; }

    /// <summary>Tapped physical screen X coordinate for <c>uiautomator-tap</c>, when applicable.</summary>
    public int? TapX { get; init; }

    /// <summary>Tapped physical screen Y coordinate for <c>uiautomator-tap</c>, when applicable.</summary>
    public int? TapY { get; init; }

    /// <summary>Optional diagnostic detail or setup hint when <see cref="Handled"/> is <c>false</c>.</summary>
    public string? DiagnosticMessage { get; init; }

    /// <summary>Summary of the primary OS CLI command invoked.</summary>
    public string? ExecutedCommand { get; init; }
}

/// <summary>Output captured from an external OS tool invocation (<c>adb</c>, <c>xcrun</c>, <c>xcodebuild</c>).</summary>
public sealed record OsDialogCommandOutput(int ExitCode, string StdOut, string StdErr);

/// <summary>Injectable process execution seam keeping <see cref="OsDialogAutomator"/> 100% unit-testable offline.</summary>
public interface IOsDialogCommandRunner
{
    /// <summary>Runs <paramref name="fileName"/> with exact <paramref name="arguments"/> and optional <paramref name="environmentVariables"/>.</summary>
    Task<OsDialogCommandOutput> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environmentVariables = null,
        CancellationToken ct = default);
}

/// <summary>Automates native iOS and Android OS permission dialogs in E2E tests and CLI workflows.</summary>
public interface IOsDialogHelper
{
    /// <summary>Attempts to grant, deny, or dismiss a native OS permission dialog according to <paramref name="request"/>.</summary>
    Task<OsDialogResult> HandlePermissionDialogAsync(OsDialogRequest request, CancellationToken ct = default);
}
