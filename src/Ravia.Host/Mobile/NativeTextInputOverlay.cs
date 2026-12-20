using System.Text;

namespace Ravia.Host;

/// <summary>
/// Platform seam implemented by bare mobile hosts (<c>Ravia.Host.iOS</c> <c>UITextField</c>/<c>UITextView</c>,
/// <c>Ravia.Host.Android</c> <c>EditText</c>) to manage the single lazily pooled native text-input overlay.
/// </summary>
public interface INativeTextInputOverlayHost : IDisposable
{
    /// <summary>
    /// True once at least one pooled native text-input control has been allocated (must remain <c>false</c>
    /// until the user focuses an editable text input or editor for the first time).
    /// </summary>
    bool IsOverlayAllocated { get; }

    /// <summary>
    /// Lazily allocates (at most once) and positions the pooled native text-input overlay over
    /// <paramref name="spec"/>. When <paramref name="updatedText"/> is <c>null</c>, the host updates
    /// geometry/styling/selection without overwriting the native control's text buffer.
    /// </summary>
    void ShowOrUpdate(in NativeTextInputOverlaySpec spec, string? updatedText, string? placeholder);

    /// <summary>
    /// Lazily allocates and positions the pooled native text-input overlay over <paramref name="spec"/>,
    /// optionally configuring transparent touch-pass-through IME proxy mode when <paramref name="isImeProxy"/>
    /// is <c>true</c> (for GPU-rendered WYSIWYG editors such as <c>&lt;RichTextEditor&gt;</c>).
    /// </summary>
    void ShowOrUpdate(in NativeTextInputOverlaySpec spec, string? updatedText, string? placeholder, bool isImeProxy) =>
        ShowOrUpdate(in spec, updatedText, placeholder);

    /// <summary>Hides the pooled native text-input overlay and dismisses the software keyboard.</summary>
    void Hide();
}

/// <summary>
/// Zero-GC steady-state coordinator bridging <see cref="FrameLoopController"/> and a single pooled
/// <see cref="INativeTextInputOverlayHost"/> on mobile hosts.
/// </summary>
public sealed class NativeTextInputOverlayCoordinator : IDisposable
{
    private readonly FrameLoopController _controller;
    private readonly INativeTextInputOverlayHost _host;
    private NativeTextInputOverlaySpec _lastSpec;
    private uint _lastSyncedRevision;
    private bool _lastIsImeProxy;
    private bool _isVisible;
    private bool _isSuppressingNativeCallbacks;
    private bool _suppressActivationDuringTouch;
    private bool _hasTouchDownFocusSnapshot;
    private uint _preTouchFocusedComponentId;
    private uint _preTouchFocusedStableKey;
    private bool _disposed;

    /// <summary>
    /// Creates a <see cref="NativeTextInputOverlayCoordinator"/>, enabling opt-in GPU text/caret
    /// suppression on <paramref name="controller"/> and registering post-render sync.
    /// </summary>
    public NativeTextInputOverlayCoordinator(
        FrameLoopController controller,
        INativeTextInputOverlayHost host)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(host);
        _controller = controller;
        _host = host;
        _controller.SetUseNativeTextInputOverlay(true);
        _controller.SuspendEditor = Suspend;
        _controller.SetAfterRenderSyncHandler(Sync);
    }

    /// <summary>True when the single pooled native overlay is currently shown over a focused input or editor.</summary>
    public bool IsVisible => _isVisible;

    /// <summary>True when the currently active overlay session is running in touch-pass-through IME proxy mode.</summary>
    public bool IsImeProxy => _isVisible && _lastIsImeProxy;

    /// <summary>Most recently synchronized overlay specification (<c>default</c> when hidden).</summary>
    public NativeTextInputOverlaySpec ActiveSpec => _lastSpec;

    /// <summary>
    /// Temporarily defers activating a newly focused input or editor while a mobile touch gesture
    /// is still within slop disambiguation, preventing accidental keyboard popups when scrolling over inputs.
    /// </summary>
    public bool SuppressActivationDuringTouch
    {
        get => _suppressActivationDuringTouch;
        set
        {
            if (_suppressActivationDuringTouch != value)
            {
                _suppressActivationDuringTouch = value;
                _controller.SetSuppressNativeOverlayActivation(value);
            }
        }
    }

    /// <summary>
    /// Records the pre-touch focused target and suppresses new keyboard activation when a primary touch
    /// finger contacts the screen (0 B GC).
    /// </summary>
    public void NotifyTouchDownBegin()
    {
        if (_disposed)
        {
            return;
        }

        _controller.GetFocusedTarget(out _preTouchFocusedComponentId, out _preTouchFocusedStableKey);
        _hasTouchDownFocusSnapshot = true;
        SuppressActivationDuringTouch = true;
    }

    /// <summary>
    /// Invoked when an active touch crosses touch slop into a scroll drag or cancels: blurs any
    /// newly focused custom <see cref="Ravia.Bridge.IMobileTextInputTarget"/> (such as an unfocused
    /// <c>&lt;RichTextEditor&gt;</c> touched at the start of a page scroll) so lifting the finger never
    /// raises the software keyboard after scrolling (0 B GC).
    /// </summary>
    public void NotifyTouchPromotedToDragOrCancel()
    {
        if (_disposed || !_hasTouchDownFocusSnapshot)
        {
            return;
        }

        _hasTouchDownFocusSnapshot = false;
        _controller.GetFocusedTarget(out uint curComp, out uint curKey);
        if (curComp != 0 &&
            curKey != 0 &&
            (curComp != _preTouchFocusedComponentId || curKey != _preTouchFocusedStableKey) &&
            _controller.IsCustomMobileTextInputTarget(curComp, curKey))
        {
            _ = _controller.HandleNativeOverlayBlur(curComp, curKey);
        }
    }

    /// <summary>Clears the touch-down focus snapshot upon non-drag tap release (0 B GC).</summary>
    public void NotifyTouchTapCompleted()
    {
        _hasTouchDownFocusSnapshot = false;
        SuppressActivationDuringTouch = false;
    }

    /// <summary>
    /// Synchronizes the pooled native overlay with the currently focused <c>&lt;TextInput&gt;</c>,
    /// <c>&lt;TextArea&gt;</c>, or <see cref="Ravia.Bridge.IMobileTextInputTarget"/>.
    /// Performs 0 host calls and 0 B GC allocation on steady-state frames with unchanged layout and revision.
    /// </summary>
    public void Sync()
    {
        if (_controller.InputBlocked) return;
        if (_disposed)
        {
            return;
        }

        if (!_controller.IsSurfaceAttached || _controller.CurrentLifecycleState == AppLifecycleState.Background)
        {
            HideIfVisible();
            return;
        }

        if (!_controller.TryGetNativeTextInputOverlaySpec(out NativeTextInputOverlaySpec spec, out bool isImeProxy) || !spec.IsActive)
        {
            HideIfVisible();
            return;
        }

        bool targetChanged = !_isVisible ||
            spec.ComponentId != _lastSpec.ComponentId ||
            spec.StableKey != _lastSpec.StableKey ||
            isImeProxy != _lastIsImeProxy;

        // Defer bringing up a brand-new native keyboard while a finger is still down before tap confirmation.
        if (_suppressActivationDuringTouch && targetChanged)
        {
            return;
        }

        if (_isVisible && !targetChanged && spec.MatchesTargetAndLayout(in _lastSpec))
        {
            return;
        }

        bool textChanged = targetChanged || spec.TextRevision != _lastSyncedRevision;
        string? updatedText = null;
        string? placeholder = null;
        if (textChanged && _controller.TryGetFocusedTextInputTextAndPlaceholder(out string text, out string? ph))
        {
            updatedText = text;
            placeholder = ph;
        }

        _isSuppressingNativeCallbacks = true;
        try
        {
            _host.ShowOrUpdate(in spec, updatedText, placeholder, isImeProxy);
            _isVisible = true;
            _lastSpec = spec;
            _lastIsImeProxy = isImeProxy;
            _lastSyncedRevision = spec.TextRevision;
            _controller.SetActiveNativeOverlayTarget(
                isImeProxy ? 0u : spec.ComponentId,
                isImeProxy ? 0u : spec.StableKey);
        }
        finally
        {
            _isSuppressingNativeCallbacks = false;
        }
    }

    /// <summary>
    /// Delivers a UTF-8 text and UTF-16 selection change from the native <c>UITextField</c>/<c>UITextView</c>/<c>EditText</c>
    /// without bouncing the text back to the native control unless the target bumped its revision for a structural resync (0 B GC for <c>TextInputBuffer</c>).
    /// </summary>
    public bool HandleNativeTextChanged(
        ReadOnlySpan<byte> utf8,
        int selectionStartUtf16,
        int selectionLengthUtf16)
    {
        if (_disposed || _controller.InputBlocked || _isSuppressingNativeCallbacks || !_isVisible)
        {
            return false;
        }

        bool handled = _controller.HandleNativeOverlayEdit(
            _lastSpec.ComponentId,
            _lastSpec.StableKey,
            utf8,
            selectionStartUtf16,
            selectionLengthUtf16,
            out uint newRevision);
        if (handled)
        {
            _lastSyncedRevision = newRevision;
            _lastSpec = new NativeTextInputOverlaySpec(
                _lastSpec.IsActive,
                _lastSpec.ComponentId,
                _lastSpec.StableKey,
                _lastSpec.X,
                _lastSpec.Y,
                _lastSpec.Width,
                _lastSpec.Height,
                _lastSpec.FontSize,
                _lastSpec.FontWeight,
                _lastSpec.IsPassword,
                _lastSpec.IsReadOnly,
                selectionStartUtf16,
                selectionLengthUtf16,
                newRevision,
                _lastSpec.TextColor,
                _lastSpec.PlaceholderColor,
                _lastSpec.IsMultiline,
                _lastSpec.AutofillContentType);
        }

        return handled;
    }

    /// <summary>
    /// Convenience overload encoding a native <see cref="string"/> into a stack-allocated UTF-8 buffer
    /// (for inputs up to 512 bytes) before calling <see cref="HandleNativeTextChanged(ReadOnlySpan{byte}, int, int)"/>.
    /// </summary>
    public bool HandleNativeTextChanged(
        string? text,
        int selectionStartUtf16,
        int selectionLengthUtf16)
    {
        if (string.IsNullOrEmpty(text))
        {
            return HandleNativeTextChanged(ReadOnlySpan<byte>.Empty, selectionStartUtf16, selectionLengthUtf16);
        }

        int byteCount = Encoding.UTF8.GetByteCount(text);
        if (byteCount <= 512)
        {
            Span<byte> stackBuf = stackalloc byte[byteCount];
            int written = Encoding.UTF8.GetBytes(text, stackBuf);
            return HandleNativeTextChanged(stackBuf[..written], selectionStartUtf16, selectionLengthUtf16);
        }

        byte[] heapBuf = Encoding.UTF8.GetBytes(text);
        return HandleNativeTextChanged(heapBuf, selectionStartUtf16, selectionLengthUtf16);
    }

    /// <summary>
    /// Delivers a selection-only cursor move (such as iOS spacebar trackpad or Android Gboard cursor glide)
    /// from the active native control to the focused target (0 B GC).
    /// </summary>
    public bool HandleNativeSelectionChanged(int selectionStartUtf16, int selectionLengthUtf16)
    {
        if (_disposed || _controller.InputBlocked || _isSuppressingNativeCallbacks || !_isVisible)
        {
            return false;
        }

        if (_lastSpec.SelectionStartUtf16 == selectionStartUtf16 &&
            _lastSpec.SelectionLengthUtf16 == selectionLengthUtf16)
        {
            return false;
        }

        bool handled = _controller.HandleNativeOverlaySelectionChanged(
            _lastSpec.ComponentId,
            _lastSpec.StableKey,
            selectionStartUtf16,
            selectionLengthUtf16);
        if (handled)
        {
            // Always record the native control's actual selection so that if a custom IME proxy clamped a
            // pre-sentinel 0 index back to >= 1 (even when _lastSpec was already 1), the next Sync() sees
            // spec.SelectionStartUtf16 (1) != _lastSpec.SelectionStartUtf16 (0) and pushes the clamp back.
            _lastSpec = new NativeTextInputOverlaySpec(
                _lastSpec.IsActive,
                _lastSpec.ComponentId,
                _lastSpec.StableKey,
                _lastSpec.X,
                _lastSpec.Y,
                _lastSpec.Width,
                _lastSpec.Height,
                _lastSpec.FontSize,
                _lastSpec.FontWeight,
                _lastSpec.IsPassword,
                _lastSpec.IsReadOnly,
                selectionStartUtf16,
                selectionLengthUtf16,
                _lastSpec.TextRevision,
                _lastSpec.TextColor,
                _lastSpec.PlaceholderColor,
                _lastSpec.IsMultiline,
                _lastSpec.AutofillContentType);
        }

        return handled;
    }

    /// <summary>
    /// Forwards a native blur (<c>DidEndEditing</c> / Android focus loss) scoped strictly to the
    /// currently synchronized target so tapping another control never clears the new focus.
    /// </summary>
    public bool HandleNativeBlur()
    {
        if (_disposed || _controller.InputBlocked || _isSuppressingNativeCallbacks || !_isVisible)
        {
            return false;
        }

        uint targetComp = _lastSpec.ComponentId;
        uint targetKey = _lastSpec.StableKey;
        HideIfVisible();
        return _controller.HandleNativeOverlayBlur(targetComp, targetKey);
    }

    /// <summary>Forwards a native soft-keyboard return/submit action to the focused input or editor.</summary>
    public bool HandleNativeSubmit()
    {
        if (_disposed || _controller.InputBlocked || _isSuppressingNativeCallbacks || !_isVisible)
        {
            return false;
        }

        return _controller.HandleNativeOverlaySubmit(_lastSpec.ComponentId, _lastSpec.StableKey);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _controller.SuspendEditor = null;
        _controller.SetAfterRenderSyncHandler(null);
        _controller.SetSuppressNativeOverlayActivation(false);
        _controller.SetUseNativeTextInputOverlay(false);
        HideIfVisible();
        _host.Dispose();
    }

    internal long EditingGeneration { get; private set; }

    private void Suspend()
    {
        EditingGeneration++;
        _hasTouchDownFocusSnapshot = false;
        SuppressActivationDuringTouch = false;
        HideIfVisible();
        _lastIsImeProxy = false;
        _lastSyncedRevision = 0;
    }

    private void HideIfVisible()
    {
        if (!_isVisible)
        {
            return;
        }

        _isVisible = false;
        _lastSpec = default;
        _lastIsImeProxy = false;
        _lastSyncedRevision = 0;
        _controller.SetActiveNativeOverlayTarget(0u, 0u);
        _isSuppressingNativeCallbacks = true;
        try
        {
            _host.Hide();
        }
        finally
        {
            _isSuppressingNativeCallbacks = false;
        }
    }
}

/// <summary>
/// Deterministic in-memory <see cref="INativeTextInputOverlayHost"/> verifying lazy single-pool allocation
/// (<see cref="AllocationCount"/> <c>&lt;= 1</c>), layout/selection updates, multiline/proxy mode transitions,
/// and zero-echo text synchronization.
/// </summary>
public sealed class InMemoryTextInputOverlayHost : INativeTextInputOverlayHost
{
    private Action? _onHideSimulatedCallback;

    /// <inheritdoc />
    public bool IsOverlayAllocated { get; private set; }

    /// <summary>Total number of pooled overlay instances ever allocated (must never exceed <c>1</c>).</summary>
    public int AllocationCount { get; private set; }

    /// <summary>True while the pooled overlay is currently shown.</summary>
    public bool IsVisible { get; private set; }

    /// <summary>True when the most recent <see cref="ShowOrUpdate(in NativeTextInputOverlaySpec, string?, string?, bool)"/> call enabled IME proxy mode.</summary>
    public bool CurrentIsImeProxy { get; private set; }

    /// <summary>Total number of <c>ShowOrUpdate</c> invocations.</summary>
    public int ShowOrUpdateCount { get; private set; }

    /// <summary>Total number of <c>ShowOrUpdate</c> invocations with <see cref="NativeTextInputOverlaySpec.IsMultiline"/> enabled.</summary>
    public int MultilineShowCount { get; private set; }

    /// <summary>Total number of <c>ShowOrUpdate</c> invocations that pushed a non-null text string.</summary>
    public int TextPushCount { get; private set; }

    /// <summary>Total number of <c>ShowOrUpdate</c> invocations that updated UTF-16 selection while <c>updatedText</c> was <c>null</c>.</summary>
    public int SelectionOnlySyncCount { get; private set; }

    /// <summary>Total number of <see cref="Hide"/> invocations.</summary>
    public int HideCount { get; private set; }

    /// <summary>True once <see cref="Dispose"/> has been called.</summary>
    public bool IsDisposed { get; private set; }

    /// <summary>Most recent specification passed to <c>ShowOrUpdate</c>.</summary>
    public NativeTextInputOverlaySpec CurrentSpec { get; private set; }

    /// <summary>Current text held by the simulated native control.</summary>
    public string CurrentText { get; private set; } = string.Empty;

    /// <summary>Current UTF-16 selection start held by the simulated native control.</summary>
    public int CurrentSelectionStartUtf16 { get; private set; }

    /// <summary>Current UTF-16 selection length held by the simulated native control.</summary>
    public int CurrentSelectionLengthUtf16 { get; private set; }

    /// <summary>Current placeholder held by the simulated native control.</summary>
    public string? CurrentPlaceholder { get; private set; }

    /// <summary>Optional hook invoked synchronously during <see cref="Hide"/> (tests OS focus-transfer blur races).</summary>
    public void SetOnHideCallback(Action? callback) => _onHideSimulatedCallback = callback;

    /// <inheritdoc />
    public void ShowOrUpdate(in NativeTextInputOverlaySpec spec, string? updatedText, string? placeholder) =>
        ShowOrUpdate(in spec, updatedText, placeholder, isImeProxy: false);

    /// <inheritdoc />
    public void ShowOrUpdate(in NativeTextInputOverlaySpec spec, string? updatedText, string? placeholder, bool isImeProxy)
    {
        if (!IsOverlayAllocated)
        {
            IsOverlayAllocated = true;
            AllocationCount++;
        }

        IsVisible = true;
        CurrentIsImeProxy = isImeProxy;
        ShowOrUpdateCount++;
        if (spec.IsMultiline)
        {
            MultilineShowCount++;
        }

        CurrentSpec = spec;
        if (updatedText is not null)
        {
            CurrentText = updatedText;
            CurrentPlaceholder = placeholder;
            CurrentSelectionStartUtf16 = Math.Clamp(spec.SelectionStartUtf16, 0, updatedText.Length);
            CurrentSelectionLengthUtf16 = Math.Clamp(spec.SelectionLengthUtf16, 0, updatedText.Length - CurrentSelectionStartUtf16);
            TextPushCount++;
        }
        else if (CurrentSelectionStartUtf16 != spec.SelectionStartUtf16 ||
                 CurrentSelectionLengthUtf16 != spec.SelectionLengthUtf16)
        {
            CurrentSelectionStartUtf16 = Math.Max(0, spec.SelectionStartUtf16);
            CurrentSelectionLengthUtf16 = Math.Max(0, spec.SelectionLengthUtf16);
            SelectionOnlySyncCount++;
        }
    }

    /// <inheritdoc />
    public void Hide()
    {
        IsVisible = false;
        CurrentIsImeProxy = false;
        HideCount++;
        _onHideSimulatedCallback?.Invoke();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        IsDisposed = true;
        IsVisible = false;
        CurrentIsImeProxy = false;
    }
}
