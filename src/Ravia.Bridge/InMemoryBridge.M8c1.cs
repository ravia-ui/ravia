using System.Diagnostics.CodeAnalysis;

namespace Ravia.Bridge;

/// <summary>
/// Deterministic in-memory <see cref="IRaviaWindow"/> simulating constraints, presentation state,
/// sync/async <see cref="IWindowCloseGuard"/> (with re-entrancy protection), and OS file drops.
/// </summary>
public sealed class InMemoryRaviaWindow : IRaviaWindow
{
    private readonly InMemoryWindowManager _manager;
    private readonly IWindowCloseGuard? _closeGuard;
    private readonly bool _closeOnUnhandledEscape;
    private bool _closeGuardInFlight;

    internal InMemoryRaviaWindow(
        InMemoryWindowManager manager,
        WindowId id,
        bool isMainWindow,
        WindowCreateOptions options,
        object? content)
    {
        _manager = manager;
        Id = id;
        IsMainWindow = isMainWindow;
        Title = options.Title;
        TitleBarStyle = options.TitleBarStyle;
        TitleBarInsetHeight = options.TitleBarStyle == WindowTitleBarStyle.InsetCustom ? 28f : 0f;
        Constraints = options.Constraints;
        EnableFileDrop = options.EnableFileDrop;
        Material = options.Material;
        IsEdrEnabled = options.EnableEdr;
        EdrHeadroom = 1f;
        _closeOnUnhandledEscape = options.CloseOnUnhandledEscape;
        _closeGuard = options.CloseGuard;
        Content = content;
        State = options.InitialState;
        LogicalBounds = ApplyConstraints(new WindowBounds(
            options.InitialX ?? 100f,
            options.InitialY ?? 100f,
            options.LogicalWidth,
            options.LogicalHeight), Constraints);
    }

    /// <summary>The content instance created by the <c>contentFactory</c>, if any.</summary>
    public object? Content { get; }

    /// <summary>Whether file-drop delivery is enabled on this window.</summary>
    public bool EnableFileDrop { get; }

    /// <summary>Whether unhandled Escape triggers a guarded close request.</summary>
    public bool CloseOnUnhandledEscape => _closeOnUnhandledEscape;

    /// <summary>Number of times <see cref="Focus"/> was called.</summary>
    public int FocusCount { get; private set; }

    /// <summary>Number of times <see cref="BeginDrag"/> was called.</summary>
    public int BeginDragCount { get; private set; }

    /// <inheritdoc />
    public WindowId Id { get; }

    /// <inheritdoc />
    public bool IsMainWindow { get; }

    /// <inheritdoc />
    public bool IsClosed { get; private set; }

    /// <inheritdoc />
    public string Title { get; private set; }

    /// <inheritdoc />
    public WindowState State { get; private set; }

    /// <inheritdoc />
    public WindowTitleBarStyle TitleBarStyle { get; }

    /// <inheritdoc />
    public float TitleBarInsetHeight { get; private set; }

    /// <inheritdoc />
    public WindowBounds LogicalBounds { get; private set; }

    /// <inheritdoc />
    public WindowConstraints Constraints { get; private set; }

    /// <inheritdoc />
    public WindowMaterial Material { get; private set; }

    /// <inheritdoc />
    public bool IsEdrEnabled { get; private set; }

    /// <inheritdoc />
    public float EdrHeadroom { get; private set; }

    /// <inheritdoc />
    public event Action<FileDropEvent>? FileDropped;

    /// <inheritdoc />
    public event Action<WindowState>? StateChanged;

    /// <inheritdoc />
    public event Action? Closed;

    /// <inheritdoc />
    public void SetTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (!IsClosed)
        {
            Title = title;
        }
    }

    /// <inheritdoc />
    public void SetPosition(float logicalX, float logicalY)
    {
        if (!IsClosed)
        {
            LogicalBounds = LogicalBounds with { X = logicalX, Y = logicalY };
        }
    }

    /// <inheritdoc />
    public void SetSize(float logicalWidth, float logicalHeight)
    {
        if (!IsClosed)
        {
            LogicalBounds = ApplyConstraints(LogicalBounds with { Width = logicalWidth, Height = logicalHeight }, Constraints);
        }
    }

    /// <inheritdoc />
    public void SetConstraints(WindowConstraints constraints)
    {
        if (!IsClosed)
        {
            Constraints = constraints;
            LogicalBounds = ApplyConstraints(LogicalBounds, constraints);
        }
    }

    /// <inheritdoc />
    public void Minimize() => SetState(WindowState.Minimized);

    /// <inheritdoc />
    public void Maximize() => SetState(WindowState.Maximized);

    /// <inheritdoc />
    public void Restore() => SetState(WindowState.Normal);

    /// <inheritdoc />
    public void SetFullscreen(bool fullscreen)
    {
        SetState(fullscreen ? WindowState.Fullscreen : WindowState.Normal);
        TitleBarInsetHeight = !fullscreen && TitleBarStyle == WindowTitleBarStyle.InsetCustom ? 28f : 0f;
    }

    /// <inheritdoc />
    public void Focus()
    {
        if (!IsClosed)
        {
            FocusCount++;
        }
    }

    /// <inheritdoc />
    public void BeginDrag()
    {
        if (!IsClosed)
        {
            BeginDragCount++;
        }
    }

    /// <inheritdoc />
    public void SetMaterial(WindowMaterial material)
    {
        if (!IsClosed)
        {
            Material = material;
        }
    }

    /// <summary>Simulates a live display EDR headroom update (clamped to <c>[1.0, 16.0]</c>).</summary>
    public void SimulateEdrHeadroom(float headroom)
    {
        if (IsClosed)
        {
            return;
        }

        EdrHeadroom = !float.IsFinite(headroom) || headroom <= 1f
            ? 1f
            : Math.Clamp(headroom, 1f, 16f);
    }

    /// <summary>Simulates an unhandled Escape key press respecting <see cref="CloseOnUnhandledEscape"/> and <see cref="IWindowCloseGuard"/>.</summary>
    public ValueTask<bool> SimulateUnhandledEscapeAsync(CancellationToken cancellationToken = default) =>
        _closeOnUnhandledEscape ? CloseAsync(force: false, cancellationToken) : ValueTask.FromResult(false);

    /// <summary>Simulates an OS file-drop event when <see cref="EnableFileDrop"/> is <c>true</c>.</summary>
    public void SimulateFileDrop(FileDropEvent evt)
    {
        if (!IsClosed && EnableFileDrop)
        {
            FileDropped?.Invoke(evt);
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> CloseAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        if (IsClosed)
        {
            return ValueTask.FromResult(true);
        }

        if (!force && IsMainWindow && _manager.ShutdownMode == WindowShutdownMode.OnMainWindowClose)
        {
            return _manager.CloseMainWindowGuardedAsync(this, cancellationToken);
        }

        if (force || CanCloseNowFastPath())
        {
            CompleteClose(forceChildTeardown: force);
            return ValueTask.FromResult(true);
        }

        if (_closeGuardInFlight)
        {
            return ValueTask.FromResult(false);
        }

        return EvaluateAsyncGuardAsync(cancellationToken);
    }

    internal bool CanCloseNowFastPath() =>
        IsClosed || _closeGuard is null || _closeGuard.CanCloseNow();

    internal ValueTask<bool> EvaluateCloseGuardOnlyAsync(CancellationToken cancellationToken)
    {
        if (IsClosed || CanCloseNowFastPath())
        {
            return ValueTask.FromResult(true);
        }

        if (_closeGuardInFlight)
        {
            return ValueTask.FromResult(false);
        }

        return EvaluateGuardOnlyCoreAsync(cancellationToken);
    }

    private async ValueTask<bool> EvaluateGuardOnlyCoreAsync(CancellationToken cancellationToken)
    {
        _closeGuardInFlight = true;
        try
        {
            return await _closeGuard!.CanCloseAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _closeGuardInFlight = false;
        }
    }

    private async ValueTask<bool> EvaluateAsyncGuardAsync(CancellationToken cancellationToken)
    {
        _closeGuardInFlight = true;
        try
        {
            bool allow = await _closeGuard!.CanCloseAsync(cancellationToken).ConfigureAwait(false);
            if (!allow || IsClosed)
            {
                return false;
            }

            CompleteClose(forceChildTeardown: false);
            return true;
        }
        finally
        {
            _closeGuardInFlight = false;
        }
    }

    internal void CompleteClose(bool forceChildTeardown = false)
    {
        if (IsClosed)
        {
            return;
        }

        IsClosed = true;
        _manager.NotifyWindowClosed(this, forceChildTeardown);
        Closed?.Invoke();
    }

    private void SetState(WindowState next)
    {
        if (IsClosed || State == next)
        {
            return;
        }

        State = next;
        StateChanged?.Invoke(next);
    }

    private static WindowBounds ApplyConstraints(WindowBounds bounds, WindowConstraints c)
    {
        float w = bounds.Width;
        float h = bounds.Height;
        if (c.MinWidth > 0f && w < c.MinWidth)
        {
            w = c.MinWidth;
        }

        if (c.MinHeight > 0f && h < c.MinHeight)
        {
            h = c.MinHeight;
        }

        if (c.MaxWidth > 0f && w > c.MaxWidth)
        {
            w = c.MaxWidth;
        }

        if (c.MaxHeight > 0f && h > c.MaxHeight)
        {
            h = c.MaxHeight;
        }

        return bounds with { Width = w, Height = h };
    }
}

/// <summary>Deterministic in-memory <see cref="IWindowManager"/> test double.</summary>
public sealed class InMemoryWindowManager : IWindowManager
{
    private readonly List<InMemoryRaviaWindow> _windows = new();
    private int _nextId = 1;
    private InMemoryRaviaWindow? _mainWindow;
    private bool _coordinatedCloseInFlight;

    /// <inheritdoc />
    public bool IsSupported { get; set; } = true;

    /// <inheritdoc />
    public WindowShutdownMode ShutdownMode { get; set; } = WindowShutdownMode.OnLastWindowClose;

    /// <inheritdoc />
    public IRaviaWindow? MainWindow => _mainWindow is { IsClosed: false } ? _mainWindow : null;

    /// <inheritdoc />
    public IReadOnlyList<IRaviaWindow> Windows => _windows;

    /// <summary>True once the shutdown policy condition has been satisfied after at least one window opened.</summary>
    public bool HasExited { get; private set; }

    /// <inheritdoc />
    public event Action<IRaviaWindow>? WindowOpened;

    /// <inheritdoc />
    public event Action<IRaviaWindow>? WindowClosed;

    /// <summary>Creates and registers the primary window for multi-window tests.</summary>
    public InMemoryRaviaWindow CreateMainWindow(WindowCreateOptions? options = null, object? content = null)
    {
        var opts = options ?? new WindowCreateOptions(Title: "Main", CloseOnUnhandledEscape: true);
        var win = new InMemoryRaviaWindow(this, new WindowId(_nextId++), isMainWindow: true, opts, content);
        _mainWindow = win;
        HasExited = false;
        _windows.Add(win);
        WindowOpened?.Invoke(win);
        return win;
    }

    /// <inheritdoc />
    public bool TryGetWindow(WindowId id, [MaybeNullWhen(false)] out IRaviaWindow window)
    {
        for (int i = 0; i < _windows.Count; i++)
        {
            if (_windows[i].Id == id)
            {
                window = _windows[i];
                return true;
            }
        }

        window = null;
        return false;
    }

    /// <inheritdoc />
    public ValueTask<IRaviaWindow?> OpenWindowAsync(
        WindowCreateOptions options,
        Func<object> contentFactory,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(contentFactory);
        if (!IsSupported || cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult<IRaviaWindow?>(null);
        }

        bool isMain = _mainWindow is null && _windows.Count == 0;
        object content = contentFactory();
        var win = new InMemoryRaviaWindow(this, new WindowId(_nextId++), isMain, options, content);
        if (isMain)
        {
            _mainWindow = win;
        }

        HasExited = false;
        _windows.Add(win);
        WindowOpened?.Invoke(win);
        return ValueTask.FromResult<IRaviaWindow?>(win);
    }

    /// <summary>
    /// Simulates an application-wide Quit request (e.g., macOS <c>Cmd+Q</c> / Quit menu), running every open
    /// window's <see cref="IWindowCloseGuard"/> and aborting shutdown if any guard rejects closing.
    /// </summary>
    public ValueTask<bool> RequestQuitAsync(CancellationToken cancellationToken = default)
    {
        if (_windows.Count == 0)
        {
            HasExited = true;
            return ValueTask.FromResult(true);
        }

        if (AllOpenWindowsCanCloseNow())
        {
            CloseAllOpenWindowsSync();
            return ValueTask.FromResult(true);
        }

        return EvaluateCoordinatedCloseAsync(cancellationToken);
    }

    internal ValueTask<bool> CloseMainWindowGuardedAsync(InMemoryRaviaWindow mainWindow, CancellationToken cancellationToken)
    {
        if (mainWindow.IsClosed)
        {
            return ValueTask.FromResult(true);
        }

        if (AllOpenWindowsCanCloseNow())
        {
            CloseAllOpenWindowsSync();
            return ValueTask.FromResult(true);
        }

        return EvaluateCoordinatedCloseAsync(cancellationToken);
    }

    private bool AllOpenWindowsCanCloseNow()
    {
        for (int i = 0; i < _windows.Count; i++)
        {
            if (!_windows[i].IsClosed && !_windows[i].CanCloseNowFastPath())
            {
                return false;
            }
        }

        return true;
    }

    private void CloseAllOpenWindowsSync()
    {
        for (int i = _windows.Count - 1; i >= 0; i--)
        {
            _windows[i].CompleteClose(forceChildTeardown: false);
        }
    }

    private async ValueTask<bool> EvaluateCoordinatedCloseAsync(CancellationToken cancellationToken)
    {
        if (_coordinatedCloseInFlight)
        {
            return false;
        }

        _coordinatedCloseInFlight = true;
        try
        {
            InMemoryRaviaWindow[] snapshot = _windows.ToArray();
            for (int i = 0; i < snapshot.Length; i++)
            {
                InMemoryRaviaWindow win = snapshot[i];
                if (win.IsClosed)
                {
                    continue;
                }

                bool allow = await win.EvaluateCloseGuardOnlyAsync(cancellationToken).ConfigureAwait(false);
                if (!allow)
                {
                    return false;
                }
            }

            for (int i = snapshot.Length - 1; i >= 0; i--)
            {
                snapshot[i].CompleteClose(forceChildTeardown: false);
            }

            return true;
        }
        finally
        {
            _coordinatedCloseInFlight = false;
        }
    }

    internal void NotifyWindowClosed(InMemoryRaviaWindow window, bool forceChildTeardown = false)
    {
        _windows.Remove(window);
        WindowClosed?.Invoke(window);

        if (forceChildTeardown && window.IsMainWindow && ShutdownMode == WindowShutdownMode.OnMainWindowClose)
        {
            InMemoryRaviaWindow[] remaining = _windows.ToArray();
            for (int i = 0; i < remaining.Length; i++)
            {
                remaining[i].CompleteClose(forceChildTeardown: false);
            }
        }

        if (_windows.Count == 0)
        {
            HasExited = true;
        }
    }
}

/// <summary>Recorded announcement entry in <see cref="InMemoryAccessibilityAnnouncer"/>.</summary>
public readonly record struct RecordedAnnouncement(
    string Message,
    AccessibilityAnnouncementPriority Priority);

/// <summary>Deterministic in-memory <see cref="IAccessibilityAnnouncer"/> test double.</summary>
public sealed class InMemoryAccessibilityAnnouncer : IAccessibilityAnnouncer
{
    private readonly List<RecordedAnnouncement> _announcements = new();

    /// <inheritdoc />
    public bool IsSupported { get; set; } = true;

    /// <summary>All non-whitespace announcements recorded in order.</summary>
    public IReadOnlyList<RecordedAnnouncement> Announcements => _announcements;

    /// <summary>Clears recorded announcements.</summary>
    public void Clear() => _announcements.Clear();

    /// <inheritdoc />
    public void Announce(string message, AccessibilityAnnouncementPriority priority = AccessibilityAnnouncementPriority.Polite)
    {
        if (!IsSupported || string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        _announcements.Add(new RecordedAnnouncement(message, priority));
    }
}

public sealed partial class InMemoryRaviaBridge
{
    /// <summary>Strongly typed in-memory multi-window manager double.</summary>
    public InMemoryWindowManager Windows { get; } = new();

    /// <summary>Strongly typed in-memory accessibility announcer double.</summary>
    public InMemoryAccessibilityAnnouncer AccessibilityAnnouncer { get; } = new();

    IWindowManager IRaviaBridge.Windows => _services.Windows;
    IAccessibilityAnnouncer IRaviaBridge.AccessibilityAnnouncer => _services.AccessibilityAnnouncer;
}
