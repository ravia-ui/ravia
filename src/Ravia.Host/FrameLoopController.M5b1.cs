namespace Ravia.Host;

public sealed partial class FrameLoopController
{
    private CursorStyle _currentCursor = CursorStyle.Default;
    private Action<CursorStyle>? _onCursorChanged;
    private bool _hasLastPointerPos;
    private float _lastPointerX;
    private float _lastPointerY;

    /// <summary>Effective desktop mouse <see cref="CursorStyle"/> resolved at the latest pointer location.</summary>
    public CursorStyle CurrentCursor => _currentCursor;

    /// <summary>True when a pending 2D pan gesture has <c>GestureEager</c> enabled.</summary>
    public bool HasPendingEagerPan => !InputBlocked && _scene.HasPendingEagerPan;

    /// <summary>True while a 2D pan gesture is actively tracking pointer/touch movement.</summary>
    public bool HasActivePan => !InputBlocked && _scene.HasActivePan;

    /// <summary>True while a <c>&lt;Draggable&gt;</c> source is armed and awaiting drag activation.</summary>
    public bool HasPendingDrag => !InputBlocked && _scene.HasPendingDrag;

    /// <summary>True while an in-app <c>&lt;Draggable&gt;</c> drag session is active.</summary>
    public bool HasActiveDrag => !InputBlocked && _scene.HasActiveDrag;

    /// <summary>Remaining seconds until the next demand-driven gesture timer fires, or <c>-1</c> when idle.</summary>
    public float NextGestureTimerDelaySeconds
    {
        get
        {
            if (InputBlocked) return -1f;
            float sceneDelay = _scene.NextGestureTimerDelaySeconds;
            if (!RaviaDiagnosticsRegistry.IsSupported || _diagnosticsSession is null)
            {
                return sceneDelay;
            }

            float diagDelay = _diagnosticsSession.NextDiagnosticsGestureDelaySeconds;
            if (diagDelay < 0f)
            {
                return sceneDelay;
            }

            return sceneDelay < 0f ? diagDelay : MathF.Min(sceneDelay, diagDelay);
        }
    }

    /// <summary>Registers a host callback invoked whenever <see cref="CurrentCursor"/> transitions (0 B steady-state GC).</summary>
    public void SetCursorChangedHandler(Action<CursorStyle>? handler) => _onCursorChanged = handler;

    /// <summary>Dispatches a 2-finger touch or trackpad pinch/scale/rotate event to the scene.</summary>
    public bool HandlePinchEvent(in PinchInputEvent e)
    {
        if (InputBlocked) return true;
        UpdateActiveInputModality(e.Modality);
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnPinchEvent(in e, _arena, ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <summary>Dispatches a key-up event to the scene and merges invalidations.</summary>
    public bool HandleKeyUp(KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (InputBlocked) return true;
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnKeyUp(key, modifiers, ref invalidation, _arena);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <summary>Notifies the scene of a live held-modifier transition (e.g., macOS <c>FlagsChanged</c>).</summary>
    public bool HandleModifiersChanged(KeyModifiers modifiers)
    {
        if (InputBlocked) return true;
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnModifiersChanged(modifiers, ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <summary>Read-only peek checking whether an active <c>&lt;ShortcutScope&gt;</c> matches the chord.</summary>
    public bool HasMatchingShortcut(KeyCode key, KeyModifiers modifiers, bool isRepeat = false) =>
        !InputBlocked && _scene.HasMatchingShortcut(key, modifiers, isRepeat, _arena);

    /// <summary>Advances demand-driven gesture timers (<c>OnLongPress</c>, long-press drag, diagnostics 3-finger hold) by <paramref name="deltaTimeSeconds"/>.</summary>
    public bool TickGestureTimers(float deltaTimeSeconds)
    {
        if (InputBlocked) return false;
        bool diagTriggered = false;
        if (RaviaDiagnosticsRegistry.IsSupported && _diagnosticsSession is not null)
        {
            diagTriggered = _diagnosticsSession.TickDiagnosticsGesture(deltaTimeSeconds, this);
            if (diagTriggered)
            {
                CancelActiveTouchForDiagnostics();
            }
        }

        SceneInvalidation invalidation = default;
        bool handled = _scene.TickGestureTimers(_arena, deltaTimeSeconds, ref invalidation);
        MergeInvalidation(in invalidation);
        if (handled && _hasLastPointerPos)
        {
            SyncCursorAt(_lastPointerX, _lastPointerY);
        }

        return diagTriggered || handled;
    }

    /// <summary>Re-evaluates and applies the desktop cursor at (<paramref name="logicalX"/>, <paramref name="logicalY"/>).</summary>
    public void SyncCursorAt(float logicalX, float logicalY)
    {
        if (InputBlocked) return;
        _hasLastPointerPos = true;
        _lastPointerX = logicalX;
        _lastPointerY = logicalY;
        ApplyResolvedCursor(_scene.ResolveCursor(_arena, logicalX, logicalY));
    }

    private void SyncCursorForPointerEvent(in PointerInputEvent e)
    {
        if (e.Modality != InputModality.Pointer)
        {
            return;
        }

        if (e.Kind == PointerEventKind.Leave)
        {
            _hasLastPointerPos = false;
            ApplyResolvedCursor(CursorStyle.Default);
            return;
        }

        if (e.Kind is PointerEventKind.Move or PointerEventKind.Down or PointerEventKind.Up or PointerEventKind.Scroll)
        {
            SyncCursorAt(e.X, e.Y);
        }
    }

    private void ResetCursorToDefault()
    {
        _hasLastPointerPos = false;
        ApplyResolvedCursor(CursorStyle.Default);
    }

    private void ApplyResolvedCursor(CursorStyle next)
    {
        if (_currentCursor == next)
        {
            return;
        }

        _currentCursor = next;
        _onCursorChanged?.Invoke(next);
    }
}
