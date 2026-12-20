namespace Ravia.Host;

public sealed partial class FrameLoopController
{
    private TouchScrollGestureRecognizer? _activeTouchRecognizer;

    /// <summary>Cancels active pointer press/hover/capture without firing click or blurring focus.</summary>
    public bool HandlePointerCancel()
    {
        if (InputBlocked) return true;
        if (RaviaDiagnosticsRegistry.IsSupported && _diagnosticsSession is not null)
        {
            _diagnosticsSession.OnPointerCancel();
        }

        SceneInvalidation invalidation = default;
        bool handled = _scene.OnPointerCancel(ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <summary>Launches a mobile touch fling velocity at (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public bool HandleTouchFling(float x, float y, float velocityX, float velocityY)
    {
        if (InputBlocked) return true;
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnTouchFling(x, y, velocityX, velocityY, _arena, ref invalidation);
        MergeInvalidation(invalidation);
        return handled;
    }

    /// <summary>Arrests active scroll momentum on any moving scrollable container under (<paramref name="x"/>, <paramref name="y"/>) on touch-down.</summary>
    public bool HandleTouchDownStopScrollMomentum(float x, float y)
    {
        if (InputBlocked) return true;
        SceneInvalidation invalidation = default;
        bool stopped = _scene.OnTouchDownStopScrollMomentum(x, y, _arena, ref invalidation);
        MergeInvalidation(in invalidation);
        return stopped;
    }

    /// <summary>Enables or disables opt-in mobile pooled native <c>&lt;TextInput&gt;</c> overlay suppression on the scene.</summary>
    public void SetUseNativeTextInputOverlay(bool enabled) => _scene.SetUseNativeTextInputOverlay(enabled);

    /// <summary>Temporarily suppresses mobile native <c>&lt;TextInput&gt;</c> focus activation and GPU text hiding during touch-slop disambiguation.</summary>
    public void SetSuppressNativeOverlayActivation(bool suppress)
    {
        SceneInvalidation invalidation = default;
        _scene.SetSuppressNativeOverlayActivation(suppress, ref invalidation);
        MergeInvalidation(in invalidation);
    }

    /// <summary>Records the currently visible pooled native mobile <c>&lt;TextInput&gt;</c> overlay target (<c>0, 0</c> when hidden).</summary>
    public void SetActiveNativeOverlayTarget(uint componentId, uint stableKey)
    {
        SceneInvalidation invalidation = default;
        _scene.SetActiveNativeOverlayTarget(componentId, stableKey, ref invalidation);
        MergeInvalidation(in invalidation);
    }

    /// <summary>Registers an optional callback invoked after each full render (used by <c>NativeTextInputOverlayCoordinator</c>).</summary>
    public void SetAfterRenderSyncHandler(Action? handler) => _afterRenderSync = handler;

    /// <summary>Queries the zero-GC <see cref="NativeTextInputOverlaySpec"/> for the focused <c>&lt;TextInput&gt;</c>.</summary>
    public bool TryGetNativeTextInputOverlaySpec(out NativeTextInputOverlaySpec spec)
    {
        if (InputBlocked)
        {
            spec = default;
            return false;
        }

        return _scene.TryGetNativeTextInputOverlaySpec(in _activePalette, out spec);
    }

    /// <summary>
    /// Queries the zero-GC <see cref="NativeTextInputOverlaySpec"/> and <paramref name="isImeProxy"/> mode
    /// for the focused <c>&lt;TextInput&gt;</c>, <c>&lt;TextArea&gt;</c>, or <see cref="Ravia.Bridge.IMobileTextInputTarget"/>.
    /// </summary>
    public bool TryGetNativeTextInputOverlaySpec(out NativeTextInputOverlaySpec spec, out bool isImeProxy)
    {
        if (InputBlocked)
        {
            spec = default; isImeProxy = default;
            return false;
        }

        return _scene.TryGetNativeTextInputOverlaySpec(in _activePalette, out spec, out isImeProxy);
    }

    /// <summary>Reads the currently focused (<paramref name="componentId"/>, <paramref name="stableKey"/>) interaction target (0 B GC).</summary>
    public void GetFocusedTarget(out uint componentId, out uint stableKey)
    {
        if (InputBlocked)
        {
            componentId = default; stableKey = default;
            return;
        }

        _scene.GetFocusedAccessibilityTarget(out componentId, out stableKey);
    }

    /// <summary>
    /// Returns <c>true</c> when (<paramref name="componentId"/>, <paramref name="stableKey"/>) belongs to a mounted
    /// <see cref="Ravia.Bridge.IMobileTextInputTarget"/> rather than a <c>TextInputStateTable</c> slot (0 B GC).
    /// </summary>
    public bool IsCustomMobileTextInputTarget(uint componentId, uint stableKey) =>
        !InputBlocked && _scene.IsCustomMobileTextInputTarget(componentId, stableKey);

    /// <summary>Decodes focused <c>&lt;TextInput&gt;</c> text and optional placeholder strictly on target switch or revision mismatch.</summary>
    public bool TryGetFocusedTextInputTextAndPlaceholder(out string text, out string? placeholder)
    {
        if (InputBlocked)
        {
            text = string.Empty; placeholder = default;
            return false;
        }

        return _scene.TryGetFocusedTextInputTextAndPlaceholder(out text, out placeholder);
    }

    /// <summary>Applies a UTF-8 edit from the pooled native mobile text-input overlay.</summary>
    public bool HandleNativeOverlayEdit(
        uint componentId,
        uint stableKey,
        ReadOnlySpan<byte> utf8,
        int selectionStartUtf16,
        int selectionLengthUtf16,
        out uint newRevision)
    {
        newRevision = 0;
        if (InputBlocked) return false;
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnNativeOverlayEdit(
            componentId,
            stableKey,
            utf8,
            selectionStartUtf16,
            selectionLengthUtf16,
            out newRevision,
            ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <summary>Applies a selection-only cursor move from the pooled native mobile text-input overlay (0 B GC).</summary>
    public bool HandleNativeOverlaySelectionChanged(
        uint componentId,
        uint stableKey,
        int selectionStartUtf16,
        int selectionLengthUtf16)
    {
        if (InputBlocked) return false;
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnNativeOverlaySelectionChanged(
            componentId,
            stableKey,
            selectionStartUtf16,
            selectionLengthUtf16,
            ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <summary>Handles a target-scoped blur from the pooled native mobile text-input overlay.</summary>
    public bool HandleNativeOverlayBlur(uint componentId, uint stableKey)
    {
        if (InputBlocked) return false;
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnNativeOverlayBlur(componentId, stableKey, ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <summary>Handles a return/submit key from the pooled native mobile text-input overlay.</summary>
    public bool HandleNativeOverlaySubmit(uint componentId, uint stableKey)
    {
        if (InputBlocked) return false;
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnNativeOverlaySubmit(componentId, stableKey, ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <summary>Marks the scene dirty for a full rebuild and Flexbox relayout on the next step.</summary>
    public void MarkDirty()
    {
        _layoutDirty = true;
    }

    /// <summary>Queues an O(1) theme palette swap without marking layout dirty unless color transitions are active.</summary>
    public void SwapThemePalette(in ThemePalette palette) => ApplyThemePalette(in palette);

    /// <summary>Dispatches a key-down event with <see cref="KeyModifiers.None"/> to the scene.</summary>
    public bool HandleKeyDown(KeyCode key) => HandleKeyDown(key, KeyModifiers.None, isRepeat: false);

    /// <summary>Dispatches a key-down event with <paramref name="modifiers"/> to the scene and merges invalidations.</summary>
    public bool HandleKeyDown(KeyCode key, KeyModifiers modifiers) => HandleKeyDown(key, modifiers, isRepeat: false);

    /// <summary>Dispatches a key-down event with <paramref name="modifiers"/> and repeat state to the scene.</summary>
    public bool HandleKeyDown(KeyCode key, KeyModifiers modifiers, bool isRepeat)
    {
        if (InputBlocked) return true;
        if (RaviaDiagnosticsRegistry.IsSupported && _diagnosticsSession is not null && _diagnosticsSession.HandleKeyDown(key, modifiers, isRepeat, this))
        {
            return true;
        }

        SceneInvalidation invalidation = default;
        bool handled = _scene.OnKeyDown(key, modifiers, ref invalidation, _arena, isRepeat);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <summary>Dispatches printable UTF-8 text input to the scene and merges invalidations.</summary>
    public bool HandleTextInput(ReadOnlySpan<byte> utf8)
    {
        if (InputBlocked) return true;
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnTextInput(utf8, _arena, ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <inheritdoc />
    public ImeFocusState GetImeFocusState() => InputBlocked ? default : _scene.GetImeFocusState();

    /// <inheritdoc />
    public bool TryGetImeCaretRect(out float x, out float y, out float width, out float height)
    {
        if (InputBlocked)
        {
            x = default; y = default; width = default; height = default;
            return false;
        }

        return _scene.TryGetImeCaretRect(out x, out y, out width, out height);
    }

    /// <inheritdoc />
    public bool TryGetImeSelectionUtf16(out int locationUtf16, out int lengthUtf16)
    {
        if (InputBlocked)
        {
            locationUtf16 = default; lengthUtf16 = default;
            return false;
        }

        return _scene.TryGetImeSelectionUtf16(out locationUtf16, out lengthUtf16);
    }

    /// <inheritdoc />
    public bool TryGetImeMarkedRangeUtf16(out int locationUtf16, out int lengthUtf16)
    {
        if (InputBlocked)
        {
            locationUtf16 = default; lengthUtf16 = default;
            return false;
        }

        return _scene.TryGetImeMarkedRangeUtf16(out locationUtf16, out lengthUtf16);
    }

    /// <inheritdoc />
    public bool TryCopyImeSubstringUtf8(
        int locationUtf16,
        int lengthUtf16,
        Span<byte> destination,
        out int bytesWritten,
        out int actualLocationUtf16,
        out int actualLengthUtf16)
    {
        if (InputBlocked)
        {
            bytesWritten = default; actualLocationUtf16 = default; actualLengthUtf16 = default;
            return false;
        }

        return _scene.TryCopyImeSubstringUtf8(
            locationUtf16,
            lengthUtf16,
            destination,
            out bytesWritten,
            out actualLocationUtf16,
            out actualLengthUtf16);
    }

    /// <inheritdoc />
    public bool HandleImeSetMarkedText(
        ReadOnlySpan<byte> utf8,
        int selectedLocationUtf16,
        int selectedLengthUtf16,
        int replaceLocationUtf16,
        int replaceLengthUtf16)
    {
        if (InputBlocked) return true;
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnImeSetMarkedText(
            utf8,
            selectedLocationUtf16,
            selectedLengthUtf16,
            replaceLocationUtf16,
            replaceLengthUtf16,
            ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <inheritdoc />
    public bool HandleImeCommitText(
        ReadOnlySpan<byte> utf8,
        int replaceLocationUtf16,
        int replaceLengthUtf16)
    {
        if (InputBlocked) return true;
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnImeCommitText(utf8, replaceLocationUtf16, replaceLengthUtf16, ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <inheritdoc />
    public bool HandleImeUnmarkText()
    {
        if (InputBlocked) return true;
        SceneInvalidation invalidation = default;
        bool handled = _scene.OnImeUnmarkText(ref invalidation);
        MergeInvalidation(in invalidation);
        return handled;
    }

    /// <summary>Registers the host callback discarding OS IME marked text when focus/programmatic edits interrupt composition.</summary>
    public void SetDiscardImeHandler(Action? handler) => _scene.SetDiscardImeHandler(handler);

    /// <summary>Dispatches a pointer or scroll event to the scene against the active laid-out arena.</summary>
    public bool HandlePointerEvent(in PointerInputEvent e)
    {
        if (e.Modality == InputModality.Touch ? InputBlocked : FilterPointer(e.Kind, e.Button)) return true;
        return DispatchFilteredPointer(in e);
    }

    // AppKit tracks the physical button before translating Control-click into secondary.
    internal bool DispatchFilteredPointer(in PointerInputEvent e)
    {
        if (InputBlocked) return true;
        UpdateActiveInputModality(e.Modality);
        if (RaviaDiagnosticsRegistry.IsSupported && _diagnosticsSession is not null && _diagnosticsSession.InterceptPointerEvent(in e, this, _arena))
        {
            return true;
        }

        SceneInvalidation invalidation = default;
        bool handled = _scene.OnPointerEvent(in e, _arena, ref invalidation);
        MergeInvalidation(in invalidation);
        SyncCursorForPointerEvent(in e);
        return handled;
    }

    /// <summary>
    /// Forwards a raw multi-touch event to the attached diagnostics session when
    /// <see cref="RaviaDiagnosticsRegistry.IsSupported"/> is <c>true</c> (0 B GC).
    /// Returns <c>true</c> when a diagnostics gesture triggered and active app touch gestures should reset.
    /// </summary>
    public bool HandleTouchEvent(in TouchInputEvent e)
    {
        if (InputBlocked) return true;
        if (RaviaDiagnosticsRegistry.IsSupported && _diagnosticsSession is not null)
        {
            return _diagnosticsSession.InterceptTouchEvent(in e, this);
        }

        return false;
    }

    internal void SetActiveTouchRecognizer(TouchScrollGestureRecognizer recognizer) =>
        _activeTouchRecognizer = recognizer;

    internal void CancelActiveTouchForDiagnostics()
    {
        if (_activeTouchRecognizer is not null)
        {
            _activeTouchRecognizer.Reset();
        }
        else
        {
            _ = HandlePointerCancel();
        }
    }

    /// <summary>Notifies the scene that the host window resigned key focus.</summary>
    public void HandleWindowResignKey()
    {
        ResetHeldInput();
        if (_isolated) return;
        SceneInvalidation invalidation = default;
        _scene.OnWindowResignKey(ref invalidation);
        MergeInvalidation(in invalidation);
        ResetCursorToDefault();
    }
}
