namespace Ravia.Controls;

/// <summary>
/// Cascaded zero-reflection overlay service provided by <see cref="OverlayHost"/> via
/// <c>[CascadingParameter] IOverlayService</c> for async dialogs, tablet-adaptive sheets,
/// confirmation prompts, and non-modal snackbars.
/// </summary>
public interface IOverlayService
{
    /// <summary>True when at least one active (non-closing) modal dialog or sheet is open.</summary>
    bool HasOpenModal { get; }

    /// <summary>True when an active (non-closing) pointer-anchored context menu is open.</summary>
    bool HasOpenContextMenu { get; }

    /// <summary>Opens a centered modal dialog and awaits its typed result.</summary>
    Task<OverlayResult<TResult>> ShowDialogAsync<TResult>(DialogOptions options, Func<RaviaComponent> factory);

    /// <summary>
    /// Opens an adaptive sheet (draggable spring-coupled bottom sheet on <see cref="WindowSizeClass.Compact"/>;
    /// centered dialog on <see cref="WindowSizeClass.Medium"/>/<see cref="WindowSizeClass.Expanded"/>) and awaits its typed result.
    /// </summary>
    Task<OverlayResult<TResult>> ShowSheetAsync<TResult>(SheetOptions options, Func<RaviaComponent> factory);

    /// <summary>Opens a built-in <see cref="ConfirmDialog"/> and awaits the user's boolean confirmation.</summary>
    Task<bool> ShowConfirmAsync(ConfirmDialogOptions options);

    /// <summary>
    /// Opens a viewport-clamped, 2-axis auto-flipping context menu at logical viewport coordinates
    /// (<paramref name="x"/>, <paramref name="y"/>) and awaits the selected <see cref="RaviaMenuItem.Id"/>
    /// (or <c>null</c> when dismissed via outside click, <c>Escape</c>, Back, or replacement).
    /// </summary>
    Task<string?> ShowContextMenuAsync(IReadOnlyList<RaviaMenuItem> items, float x, float y);

    /// <summary>Dismisses any currently open context menu, resolving its awaiting task with <c>null</c>.</summary>
    bool DismissContextMenu();

    /// <summary>Enqueues a non-modal <c>&lt;Snackbar&gt;</c> toast and returns its unique identifier.</summary>
    uint ShowSnackbar(SnackbarOptions options);

    /// <summary>Starts the exit animation for snackbar <paramref name="id"/>.</summary>
    bool DismissSnackbar(uint id);

    /// <summary>Dismisses the topmost active modal if dismissible (or unconditionally when <paramref name="force"/> is <c>true</c>).</summary>
    bool DismissTopModal(bool force = false);
}

/// <summary>
/// Thread-safe, observable controller coordinating modal dialogs, adaptive sheets, and snackbars
/// rendered by <see cref="OverlayHost"/>. Uses <see cref="Lock"/>-guarded state and zero-GC
/// pre-allocated snapshot copying so background snackbar timers never race UI rendering.
/// </summary>
public sealed class OverlayController : RaviaObservable, IOverlayService, IDisposable
{
    /// <summary>Default snackbar auto-dismiss duration (<c>3.5 s</c>).</summary>
    public static readonly TimeSpan DefaultSnackbarDuration = TimeSpan.FromMilliseconds(3500);

    private static readonly RaviaCallbackDelegate s_onModalExitComplete = static owner =>
    {
        var entry = (OverlayEntry)owner;
        entry.Owner.CompleteModalExit(entry);
    };

    private static readonly RaviaCallbackDelegate s_onSnackbarExitComplete = static owner =>
    {
        var entry = (SnackbarEntry)owner;
        entry.Owner.CompleteSnackbarExit(entry);
    };

    private static readonly RaviaCallbackDelegate<string> s_onContextMenuSelect = static (owner, actionId) =>
    {
        var entry = (ContextMenuEntry)owner;
        entry.Owner.CompleteContextMenu(entry, actionId);
    };

    private static readonly RaviaCallbackDelegate s_onContextMenuDismiss = static owner =>
    {
        var entry = (ContextMenuEntry)owner;
        entry.Owner.CompleteContextMenu(entry, selectedId: null);
    };

    private static readonly RaviaCallbackDelegate s_onContextMenuExitComplete = static owner =>
    {
        var entry = (ContextMenuEntry)owner;
        entry.Owner.CompleteContextMenuExit(entry);
    };

    private readonly Lock _sync = new();
    private readonly IOverlayTimerScheduler _timerScheduler;
    private readonly List<OverlayEntry> _modals = new(4);
    private readonly List<SnackbarEntry> _snackbars = new(4);
    private ContextMenuEntry? _activeContextMenu;
    private uint _nextId = 1u;
    private bool _disposed;

    /// <summary>Creates an <see cref="OverlayController"/> with an optional injectable <paramref name="timerScheduler"/>.</summary>
    public OverlayController(IOverlayTimerScheduler? timerScheduler = null)
    {
        _timerScheduler = timerScheduler ?? ThreadPoolOverlayTimerScheduler.Instance;
    }

    /// <inheritdoc />
    public bool HasOpenModal
    {
        get
        {
            lock (_sync)
            {
                for (int i = _modals.Count - 1; i >= 0; i--)
                {
                    if (!_modals[i].IsClosing)
                    {
                        return true;
                    }
                }

                return false;
            }
        }
    }

    /// <inheritdoc />
    public bool HasOpenContextMenu
    {
        get
        {
            lock (_sync)
            {
                return _activeContextMenu is { IsClosing: false };
            }
        }
    }

    internal bool HasAnyContextMenuEntry
    {
        get
        {
            lock (_sync)
            {
                return _activeContextMenu is not null;
            }
        }
    }

    /// <summary>Number of currently displayed or exiting snackbars.</summary>
    public int SnackbarCount
    {
        get
        {
            lock (_sync)
            {
                return _snackbars.Count;
            }
        }
    }

    /// <inheritdoc />
    public Task<OverlayResult<TResult>> ShowDialogAsync<TResult>(DialogOptions options, Func<RaviaComponent> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (_disposed)
        {
            return Task.FromResult(OverlayResult<TResult>.Cancelled);
        }

        OverlayEntry<TResult> entry;
        ContextMenuEntry? dismissedContextMenu = null;
        lock (_sync)
        {
            if (_disposed)
            {
                return Task.FromResult(OverlayResult<TResult>.Cancelled);
            }

            if (_activeContextMenu is not null)
            {
                dismissedContextMenu = _activeContextMenu;
                _activeContextMenu = null;
            }

            uint id = NextIdLocked();
            entry = new OverlayEntry<TResult>(
                this,
                id,
                isSheet: false,
                options,
                default,
                factory,
                s_onModalExitComplete);
            _modals.Add(entry);
        }

        dismissedContextMenu?.TryComplete(null);
        NotifyChanged();
        return entry.Task;
    }

    /// <inheritdoc />
    public Task<OverlayResult<TResult>> ShowSheetAsync<TResult>(SheetOptions options, Func<RaviaComponent> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (_disposed)
        {
            return Task.FromResult(OverlayResult<TResult>.Cancelled);
        }

        OverlayEntry<TResult> entry;
        ContextMenuEntry? dismissedContextMenu = null;
        lock (_sync)
        {
            if (_disposed)
            {
                return Task.FromResult(OverlayResult<TResult>.Cancelled);
            }

            if (_activeContextMenu is not null)
            {
                dismissedContextMenu = _activeContextMenu;
                _activeContextMenu = null;
            }

            uint id = NextIdLocked();
            entry = new OverlayEntry<TResult>(
                this,
                id,
                isSheet: true,
                default,
                options,
                factory,
                s_onModalExitComplete);
            _modals.Add(entry);
        }

        dismissedContextMenu?.TryComplete(null);
        NotifyChanged();
        return entry.Task;
    }

    /// <inheritdoc />
    public Task<string?> ShowContextMenuAsync(IReadOnlyList<RaviaMenuItem> items, float x, float y)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (_disposed || items.Count == 0)
        {
            return Task.FromResult<string?>(null);
        }

        ContextMenuEntry entry;
        ContextMenuEntry? replaced;
        float safeX = float.IsFinite(x) ? x : 0f;
        float safeY = float.IsFinite(y) ? y : 0f;
        lock (_sync)
        {
            if (_disposed)
            {
                return Task.FromResult<string?>(null);
            }

            replaced = _activeContextMenu;
            uint id = NextIdLocked();
            entry = new ContextMenuEntry(
                this,
                id,
                items,
                safeX,
                safeY,
                s_onContextMenuSelect,
                s_onContextMenuDismiss,
                s_onContextMenuExitComplete);
            _activeContextMenu = entry;
        }

        replaced?.TryComplete(null);
        NotifyChanged();
        return entry.Task;
    }

    /// <inheritdoc />
    public bool DismissContextMenu()
    {
        ContextMenuEntry? current;
        lock (_sync)
        {
            current = _activeContextMenu;
        }

        if (current is null)
        {
            return false;
        }

        return CompleteContextMenu(current, selectedId: null);
    }

    /// <inheritdoc />
    public async Task<bool> ShowConfirmAsync(ConfirmDialogOptions options)
    {
        var dialogOpts = new DialogOptions(
            Title: options.Title,
            MaxWidth: 420f,
            Dismissible: options.Dismissible,
            ShowCloseButton: options.Dismissible);
        OverlayResult<bool> result = await ShowDialogAsync<bool>(
            dialogOpts,
            () => new ConfirmDialog { Options = options }).ConfigureAwait(false);
        return result.IsConfirmed && result.Value;
    }

    /// <inheritdoc />
    public uint ShowSnackbar(SnackbarOptions options)
    {
        if (_disposed)
        {
            return 0u;
        }

        SnackbarEntry entry;
        TimeSpan duration = options.Duration ?? DefaultSnackbarDuration;
        lock (_sync)
        {
            if (_disposed)
            {
                return 0u;
            }

            uint id = NextIdLocked();
            entry = new SnackbarEntry(this, id, options, s_onSnackbarExitComplete);
            _snackbars.Add(entry);
        }

        if (duration > TimeSpan.Zero)
        {
            uint capturedId = entry.Id;
            IDisposable timerHandle = _timerScheduler.ScheduleOnce(duration, () => DismissSnackbar(capturedId));
            bool disposeNow = false;
            lock (_sync)
            {
                if (_disposed || entry.IsClosing || !_snackbars.Contains(entry))
                {
                    disposeNow = true;
                }
                else
                {
                    entry.TimerHandle = timerHandle;
                }
            }

            if (disposeNow)
            {
                timerHandle.Dispose();
            }
        }

        NotifyChanged();
        return entry.Id;
    }

    /// <inheritdoc />
    public bool DismissSnackbar(uint id)
    {
        IDisposable? timerToDispose = null;
        bool changed = false;

        lock (_sync)
        {
            for (int i = 0; i < _snackbars.Count; i++)
            {
                SnackbarEntry s = _snackbars[i];
                if (s.Id == id)
                {
                    if (!s.IsClosing)
                    {
                        s.IsClosing = true;
                        timerToDispose = s.TimerHandle;
                        s.TimerHandle = null;
                        changed = true;
                    }

                    break;
                }
            }
        }

        timerToDispose?.Dispose();
        if (changed)
        {
            NotifyChanged();
        }

        return changed;
    }

    /// <inheritdoc />
    public bool DismissTopModal(bool force = false)
    {
        OverlayEntry? top = null;
        lock (_sync)
        {
            for (int i = _modals.Count - 1; i >= 0; i--)
            {
                if (!_modals[i].IsClosing)
                {
                    top = _modals[i];
                    break;
                }
            }
        }

        if (top is null || (!force && !top.Dismissible))
        {
            return false;
        }

        top.Cancel();
        return true;
    }

    internal bool TryBeginCloseModal(OverlayEntry entry)
    {
        bool changed = false;
        lock (_sync)
        {
            if (!entry.IsClosing && _modals.Contains(entry))
            {
                entry.IsClosing = true;
                changed = true;
            }
        }

        if (changed)
        {
            NotifyChanged();
        }

        return changed;
    }

    internal void CompleteModalExit(OverlayEntry entry)
    {
        bool removed;
        lock (_sync)
        {
            removed = _modals.Remove(entry);
        }

        if (removed)
        {
            NotifyChanged();
        }
    }

    internal void CompleteSnackbarExit(SnackbarEntry entry)
    {
        IDisposable? timer;
        bool removed;
        lock (_sync)
        {
            timer = entry.TimerHandle;
            entry.TimerHandle = null;
            removed = _snackbars.Remove(entry);
        }

        timer?.Dispose();
        if (removed)
        {
            NotifyChanged();
        }
    }

    internal bool CompleteContextMenu(ContextMenuEntry entry, string? selectedId)
    {
        bool changed = false;
        lock (_sync)
        {
            if (ReferenceEquals(_activeContextMenu, entry) && !entry.IsClosing)
            {
                entry.IsClosing = true;
                changed = true;
            }
        }

        entry.TryComplete(selectedId);
        if (changed)
        {
            NotifyChanged();
        }

        return changed;
    }

    internal void CompleteContextMenuExit(ContextMenuEntry entry)
    {
        bool removed = false;
        lock (_sync)
        {
            if (ReferenceEquals(_activeContextMenu, entry))
            {
                _activeContextMenu = null;
                removed = true;
            }
        }

        entry.TryComplete(null);
        if (removed)
        {
            NotifyChanged();
        }
    }

    internal void GetContextMenuSnapshot(out ContextMenuEntry? entry, out bool isClosing)
    {
        lock (_sync)
        {
            entry = _activeContextMenu;
            isClosing = entry is { IsClosing: true };
        }
    }

    /// <summary>
    /// Copies active/exiting modal and snackbar entries into caller-owned pre-allocated scratch arrays
    /// under lock so UI rendering allocates 0 B steady-state GC and never races background timers.
    /// </summary>
    internal void CopySnapshots(
        ref ModalSnapshot[] modalScratch,
        out int modalCount,
        ref SnackbarSnapshot[] snackbarScratch,
        out int snackbarCount)
    {
        lock (_sync)
        {
            modalCount = _modals.Count;
            if (modalScratch.Length < modalCount)
            {
                modalScratch = new ModalSnapshot[Math.Max(modalCount, modalScratch.Length * 2)];
            }

            for (int i = 0; i < modalCount; i++)
            {
                OverlayEntry m = _modals[i];
                modalScratch[i] = new ModalSnapshot(m, m.IsClosing);
            }

            for (int i = modalCount; i < modalScratch.Length && modalScratch[i].Entry is not null; i++)
            {
                modalScratch[i] = default;
            }

            snackbarCount = _snackbars.Count;
            if (snackbarScratch.Length < snackbarCount)
            {
                snackbarScratch = new SnackbarSnapshot[Math.Max(snackbarCount, snackbarScratch.Length * 2)];
            }

            for (int i = 0; i < snackbarCount; i++)
            {
                SnackbarEntry s = _snackbars[i];
                snackbarScratch[i] = new SnackbarSnapshot(s, s.IsClosing);
            }

            for (int i = snackbarCount; i < snackbarScratch.Length && snackbarScratch[i].Entry is not null; i++)
            {
                snackbarScratch[i] = default;
            }
        }
    }

    internal void ClearUnmountedContextMenu(ContextMenuEntry entry)
    {
        lock (_sync)
        {
            if (ReferenceEquals(_activeContextMenu, entry) && entry.IsClosing)
            {
                _activeContextMenu = null;
            }
        }
    }

    /// <summary>Cancels all pending modals and disposes active snackbar timers (called when <see cref="OverlayHost"/> unmounts).</summary>
    internal void CancelAllPending()
    {
        List<OverlayEntry>? modalsToCancel = null;
        List<IDisposable>? timersToDispose = null;
        ContextMenuEntry? contextMenuToCancel = null;

        lock (_sync)
        {
            if (_activeContextMenu is not null)
            {
                contextMenuToCancel = _activeContextMenu;
                _activeContextMenu = null;
            }

            if (_modals.Count > 0)
            {
                modalsToCancel = new List<OverlayEntry>(_modals);
                _modals.Clear();
            }

            if (_snackbars.Count > 0)
            {
                for (int i = 0; i < _snackbars.Count; i++)
                {
                    if (_snackbars[i].TimerHandle is { } timer)
                    {
                        timersToDispose ??= new List<IDisposable>();
                        timersToDispose.Add(timer);
                        _snackbars[i].TimerHandle = null;
                    }
                }

                _snackbars.Clear();
            }
        }

        if (timersToDispose is not null)
        {
            for (int i = 0; i < timersToDispose.Count; i++)
            {
                timersToDispose[i].Dispose();
            }
        }

        contextMenuToCancel?.TryComplete(null);

        if (modalsToCancel is not null)
        {
            for (int i = 0; i < modalsToCancel.Count; i++)
            {
                modalsToCancel[i].ForceCancelOnUnmount();
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        CancelAllPending();
    }

    private uint NextIdLocked()
    {
        uint id = _nextId++;
        if (id == 0u)
        {
            id = _nextId++;
        }

        return id;
    }
}
