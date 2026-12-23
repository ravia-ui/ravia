using System.Diagnostics.CodeAnalysis;

namespace Ravia.Bridge;

/// <summary>Opaque handle uniquely identifying an open host window within <see cref="IWindowManager"/>.</summary>
/// <param name="Value">Positive integer window identifier (<c>0</c> denotes invalid/unset).</param>
public readonly record struct WindowId(int Value)
{
    /// <summary>Sentinel unset window identifier.</summary>
    public static WindowId None => default;

    /// <summary>True when this identifier references a valid window.</summary>
    public bool IsValid => Value > 0;
}

/// <summary>Visual presentation state of a desktop host window.</summary>
public enum WindowState : byte
{
    /// <summary>Standard floating window.</summary>
    Normal = 0,

    /// <summary>Minimized to the Dock / taskbar.</summary>
    Minimized = 1,

    /// <summary>Zoomed / maximized to fill the current screen's visible frame.</summary>
    Maximized = 2,

    /// <summary>Native OS fullscreen space.</summary>
    Fullscreen = 3,
}

/// <summary>Titlebar chrome configuration for desktop host windows.</summary>
public enum WindowTitleBarStyle : byte
{
    /// <summary>Standard OS-managed titlebar above the content area.</summary>
    Default = 0,

    /// <summary>
    /// Full-size content view with transparent titlebar and native window controls inset over the top bar
    /// (macOS <c>NSWindowStyleMaskFullSizeContentView</c>).
    /// </summary>
    InsetCustom = 1,

    /// <summary>Borderless window with no OS titlebar chrome.</summary>
    Borderless = 2,
}

/// <summary>Application termination policy when windows close in multi-window desktop sessions.</summary>
public enum WindowShutdownMode : byte
{
    /// <summary>Exit the event loop only when the last open Ravia window closes (default).</summary>
    OnLastWindowClose = 0,

    /// <summary>When the primary window closes (after passing its close guard), close all remaining windows and exit.</summary>
    OnMainWindowClose = 1,
}

/// <summary>Logical screen-space position and size of a window in points.</summary>
public readonly record struct WindowBounds(float X, float Y, float Width, float Height);

/// <summary>Optional logical size constraints for a resizable window (<c>&lt;= 0</c> leaves an axis unconstrained).</summary>
public readonly record struct WindowConstraints(
    float MinWidth = 0f,
    float MinHeight = 0f,
    float MaxWidth = 0f,
    float MaxHeight = 0f);

/// <summary>Lifecycle phase of an OS Finder / Explorer file drag-and-drop interaction.</summary>
public enum FileDropPhase : byte
{
    /// <summary>Dragged files entered the window bounds.</summary>
    Enter = 0,

    /// <summary>Dragged files moved within the window bounds.</summary>
    Hover = 1,

    /// <summary>Dragged files exited the window bounds or the drag was cancelled (e.g., via Escape).</summary>
    Leave = 2,

    /// <summary>User released the dragged files over the window.</summary>
    Drop = 3,
}

/// <summary>File drag-and-drop payload delivered in top-left logical window coordinates.</summary>
/// <param name="Phase">Lifecycle phase of the drag session.</param>
/// <param name="LogicalX">Horizontal pointer coordinate in logical points from the window's left edge.</param>
/// <param name="LogicalY">Vertical pointer coordinate in logical points from the window's top edge.</param>
/// <param name="Paths">Resolved POSIX/OS file paths (empty for <see cref="FileDropPhase.Leave"/>).</param>
public readonly record struct FileDropEvent(
    FileDropPhase Phase,
    float LogicalX,
    float LogicalY,
    IReadOnlyList<string> Paths);

/// <summary>
/// Synchronous-fast-path + async close-guard contract mirroring <c>ICanDeactivate</c> without referencing
/// <c>Ravia.Navigation</c>. Every user close path (window close button, Escape, <see cref="IRaviaWindow.CloseAsync"/>,
/// Cmd+Q) consults this guard before closing the window.
/// </summary>
public interface IWindowCloseGuard
{
    /// <summary>
    /// Fast 0 B GC synchronous check invoked before allocating or scheduling async work.
    /// Return <c>true</c> to allow immediate closing; return <c>false</c> to defer to <see cref="CanCloseAsync"/>.
    /// </summary>
    bool CanCloseNow();

    /// <summary>
    /// Asynchronous confirmation check (e.g., showing an unsaved-changes dialog) invoked only when
    /// <see cref="CanCloseNow"/> returned <c>false</c>. Return <c>true</c> to proceed with closing,
    /// or <c>false</c> to keep the window open.
    /// </summary>
    ValueTask<bool> CanCloseAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Lightweight delegate-backed <see cref="IWindowCloseGuard"/> for bridging unsaved-document prompts or
/// <c>ICanDeactivate</c> checks without coupling <c>Ravia.Bridge</c> to <c>Ravia.Navigation</c>.
/// </summary>
public sealed class DelegateWindowCloseGuard : IWindowCloseGuard
{
    private readonly Func<bool>? _canCloseNow;
    private readonly Func<CancellationToken, ValueTask<bool>>? _canCloseAsync;

    /// <summary>Creates a delegate-backed window close guard.</summary>
    /// <param name="canCloseNow">Optional 0 B GC synchronous fast-path predicate (defaults to <c>false</c> when <paramref name="canCloseAsync"/> is supplied, else <c>true</c>).</param>
    /// <param name="canCloseAsync">Optional async confirmation callback invoked when <paramref name="canCloseNow"/> returns <c>false</c>.</param>
    public DelegateWindowCloseGuard(
        Func<bool>? canCloseNow = null,
        Func<CancellationToken, ValueTask<bool>>? canCloseAsync = null)
    {
        _canCloseNow = canCloseNow;
        _canCloseAsync = canCloseAsync;
    }

    /// <inheritdoc />
    public bool CanCloseNow() =>
        _canCloseNow is not null
            ? _canCloseNow()
            : _canCloseAsync is null;

    /// <inheritdoc />
    public ValueTask<bool> CanCloseAsync(CancellationToken cancellationToken = default) =>
        _canCloseAsync is not null
            ? _canCloseAsync(cancellationToken)
            : ValueTask.FromResult(CanCloseNow());
}

/// <summary>Creation options for opening a secondary window via <see cref="IWindowManager.OpenWindowAsync"/>.</summary>
public sealed record WindowCreateOptions(
    string Title = "Ravia Window",
    float LogicalWidth = 640f,
    float LogicalHeight = 480f,
    float MinLogicalWidth = 0f,
    float MinLogicalHeight = 0f,
    float MaxLogicalWidth = 0f,
    float MaxLogicalHeight = 0f,
    float? InitialX = null,
    float? InitialY = null,
    WindowState InitialState = WindowState.Normal,
    WindowTitleBarStyle TitleBarStyle = WindowTitleBarStyle.Default,
    bool Resizable = true,
    bool EnableFileDrop = false,
    bool CloseOnUnhandledEscape = false,
    IWindowCloseGuard? CloseGuard = null,
    WindowMaterial Material = WindowMaterial.None,
    bool EnableEdr = false)
{
    /// <summary>Convenience constraints struct projection.</summary>
    public WindowConstraints Constraints => new(MinLogicalWidth, MinLogicalHeight, MaxLogicalWidth, MaxLogicalHeight);
}

/// <summary>Handle to an individual desktop host window managed by <see cref="IWindowManager"/>.</summary>
public interface IRaviaWindow
{
    /// <summary>Unique identifier of this window.</summary>
    WindowId Id { get; }

    /// <summary>True if this is the primary application window.</summary>
    bool IsMainWindow { get; }

    /// <summary>True once the window has been closed and torn down.</summary>
    bool IsClosed { get; }

    /// <summary>
    /// Per-window <see cref="IBridgeHostContext"/> scoped to this window's own handles,
    /// <see cref="IHostWindowLifecycle"/>, <see cref="IBridgeHostContext.ShutdownToken"/>, and UI-thread queue
    /// (<c>null</c> on hosts that do not supply a window-scoped host context).
    /// </summary>
    IBridgeHostContext? HostContext => null;

    /// <summary>Current window title.</summary>
    string Title { get; }

    /// <summary>Current window presentation state.</summary>
    WindowState State { get; }

    /// <summary>Configured titlebar chrome style.</summary>
    WindowTitleBarStyle TitleBarStyle { get; }

    /// <summary>
    /// Top inset height in logical points occupied by native OS window controls under
    /// <see cref="WindowTitleBarStyle.InsetCustom"/> (<c>0</c> in fullscreen or standard titlebar modes).
    /// </summary>
    float TitleBarInsetHeight { get; }

    /// <summary>Current logical screen-space position and content size.</summary>
    WindowBounds LogicalBounds { get; }

    /// <summary>Current logical min/max size constraints.</summary>
    WindowConstraints Constraints { get; }

    /// <summary>Updates the OS window title.</summary>
    void SetTitle(string title);

    /// <summary>Moves the window origin to logical screen coordinates (<paramref name="logicalX"/>, <paramref name="logicalY"/>).</summary>
    void SetPosition(float logicalX, float logicalY);

    /// <summary>Resizes the window content area to logical dimensions (<paramref name="logicalWidth"/>, <paramref name="logicalHeight"/>).</summary>
    void SetSize(float logicalWidth, float logicalHeight);

    /// <summary>Updates the window's min/max logical size constraints.</summary>
    void SetConstraints(WindowConstraints constraints);

    /// <summary>Minimizes the window to the OS dock/taskbar.</summary>
    void Minimize();

    /// <summary>Maximizes / zooms the window to fill the active screen.</summary>
    void Maximize();

    /// <summary>Restores a minimized, maximized, or fullscreen window to <see cref="WindowState.Normal"/>.</summary>
    void Restore();

    /// <summary>Enters or exits native OS fullscreen mode.</summary>
    void SetFullscreen(bool fullscreen);

    /// <summary>Brings the window to front and makes it key/focused.</summary>
    void Focus();

    /// <summary>Initiates a native OS interactive window drag (typically from a custom titlebar region).</summary>
    void BeginDrag();

    /// <summary>Currently active behind-window system material (defaults to <see cref="WindowMaterial.None"/>).</summary>
    WindowMaterial Material => WindowMaterial.None;

    /// <summary>Updates the behind-window system vibrancy material at runtime (no-op when unsupported).</summary>
    void SetMaterial(WindowMaterial material) => _ = material;

    /// <summary>True when Extended Dynamic Range (<c>Rgba16Float</c> / EDR) rendering is active on this window.</summary>
    bool IsEdrEnabled => false;

    /// <summary>Current display EDR headroom multiplier (<c>1.0</c> = SDR, <c>&gt; 1.0</c> = HDR/EDR headroom).</summary>
    float EdrHeadroom => 1f;

    /// <summary>
    /// Requests closing this window. Evaluates <see cref="IWindowCloseGuard"/> unless <paramref name="force"/> is <c>true</c>.
    /// Returns <c>true</c> if the window closed (or was already closed), or <c>false</c> if blocked by the guard.
    /// </summary>
    ValueTask<bool> CloseAsync(bool force = false, CancellationToken cancellationToken = default);

    /// <summary>Raised during OS file drag-and-drop when <see cref="WindowCreateOptions.EnableFileDrop"/> is enabled.</summary>
    event Action<FileDropEvent>? FileDropped;

    /// <summary>Raised whenever <see cref="State"/> transitions (Normal/Minimized/Maximized/Fullscreen).</summary>
    event Action<WindowState>? StateChanged;

    /// <summary>Raised once after the window has closed.</summary>
    event Action? Closed;
}

/// <summary>
/// Portable multi-window lifecycle manager accessible via <c>Bridge.Windows</c> without depending on <c>Ravia.Host</c>.
/// </summary>
public interface IWindowManager
{
    /// <summary>True when this host supports managing desktop windows.</summary>
    bool IsSupported { get; }

    /// <summary>Shutdown behavior when windows close.</summary>
    WindowShutdownMode ShutdownMode { get; }

    /// <summary>The primary application window, or <c>null</c> if closed or headless.</summary>
    IRaviaWindow? MainWindow { get; }

    /// <summary>Snapshot of currently open windows.</summary>
    IReadOnlyList<IRaviaWindow> Windows { get; }

    /// <summary>Looks up an open window by <paramref name="id"/>.</summary>
    bool TryGetWindow(WindowId id, [MaybeNullWhen(false)] out IRaviaWindow window);

    /// <summary>
    /// Opens a new secondary window hosting the content returned by <paramref name="contentFactory"/>
    /// (a <c>RaviaComponent</c> or <c>IRaviaScene</c> on desktop hosts), returning <c>null</c> if cancelled or unsupported.
    /// </summary>
    ValueTask<IRaviaWindow?> OpenWindowAsync(
        WindowCreateOptions options,
        Func<object> contentFactory,
        CancellationToken cancellationToken = default);

    /// <summary>Raised whenever a new window opens.</summary>
    event Action<IRaviaWindow>? WindowOpened;

    /// <summary>Raised whenever a window finishes closing.</summary>
    event Action<IRaviaWindow>? WindowClosed;
}
