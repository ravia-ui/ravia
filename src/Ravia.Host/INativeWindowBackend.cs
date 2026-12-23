using Ravia.Bridge;
using Ravia.Gpu;

namespace Ravia.Host;

/// <summary>
/// Stack-only, zero-GC platform autorelease pool scope draining OS temporaries on disposal (<c>M9.0</c> <c>D1</c>).
/// </summary>
public readonly unsafe ref struct AutoreleasePoolScope
{
    private readonly nint _pool;
    private readonly delegate*<nint, void> _popCallback;

    /// <summary>
    /// Creates a no-op scope for non-Apple or test backends that do not manage native autorelease pools.
    /// Apple hosts must use the explicit function-pointer callback constructor
    /// <c>AutoreleasePoolScope(nint, delegate*&lt;nint, void&gt;)</c>.
    /// </summary>
    public AutoreleasePoolScope(nint pool)
    {
        _ = pool;
        _pool = 0;
        _popCallback = null;
    }

    /// <summary>
    /// Creates a zero-GC scope wrapping <paramref name="pool"/> drained via <paramref name="popCallback"/>
    /// on <see cref="Dispose"/> (<c>0</c> pool or <c>null</c> callback is a guaranteed no-op).
    /// </summary>
    public AutoreleasePoolScope(nint pool, delegate*<nint, void> popCallback)
    {
        _pool = popCallback == null ? 0 : pool;
        _popCallback = popCallback;
    }

    /// <summary>Pops the platform autorelease pool when active.</summary>
    public void Dispose()
    {
        if (_pool != 0 && _popCallback != null)
        {
            _popCallback(_pool);
        }
    }
}

/// <summary>Zero-GC callback delivering UTF-8 printable text input from the native OS event loop.</summary>
public delegate void TextInputCallback(ReadOnlySpan<byte> utf8);

/// <summary>
/// Zero-GC bridge between a native OS IME host (e.g., macOS <c>NSTextInputClient</c>) and
/// <see cref="FrameLoopController"/>.
/// </summary>
public interface IImeHostTarget
{
    /// <summary>Queries the focused <c>&lt;TextInput&gt;</c>'s IME focus, password, read-only, and marked state.</summary>
    ImeFocusState GetImeFocusState();

    /// <summary>Gets the view-local logical caret/marked rectangle for candidate window positioning.</summary>
    bool TryGetImeCaretRect(out float x, out float y, out float width, out float height);

    /// <summary>Returns the current selection range in UTF-16 code units.</summary>
    bool TryGetImeSelectionUtf16(out int locationUtf16, out int lengthUtf16);

    /// <summary>Returns the active IME marked text range in UTF-16 code units.</summary>
    bool TryGetImeMarkedRangeUtf16(out int locationUtf16, out int lengthUtf16);

    /// <summary>Copies a UTF-16 addressed substring from the focused <c>&lt;TextInput&gt;</c> into UTF-8 bytes.</summary>
    bool TryCopyImeSubstringUtf8(
        int locationUtf16,
        int lengthUtf16,
        Span<byte> destination,
        out int bytesWritten,
        out int actualLocationUtf16,
        out int actualLengthUtf16);

    /// <summary>Updates IME marked preedit text on the focused <c>&lt;TextInput&gt;</c>.</summary>
    bool HandleImeSetMarkedText(
        ReadOnlySpan<byte> utf8,
        int selectedLocationUtf16,
        int selectedLengthUtf16,
        int replaceLocationUtf16,
        int replaceLengthUtf16);

    /// <summary>Commits final IME text into the focused <c>&lt;TextInput&gt;</c>.</summary>
    bool HandleImeCommitText(
        ReadOnlySpan<byte> utf8,
        int replaceLocationUtf16,
        int replaceLengthUtf16);

    /// <summary>Commits the active IME marked text in-place.</summary>
    bool HandleImeUnmarkText();
}

/// <summary>
/// Thin platform window abstraction implemented natively per OS (AppKit + <c>CAMetalLayer</c> on macOS).
/// </summary>
public interface INativeWindowBackend : IDisposable
{
    /// <summary>Native GPU layer handle (e.g., <c>CAMetalLayer*</c> on macOS).</summary>
    nint NativeSurfaceHandle { get; }

    /// <summary>Optional sibling OS underlay backend for <c>&lt;NativeHost&gt;</c> and DRM <c>&lt;Video&gt;</c>.</summary>
    INativeHostBackend? NativeHostBackend => null;

    /// <summary>Surface handle kind passed to <see cref="RaviaSurfaceDesc"/>.</summary>
    RaviaSurfaceKind SurfaceKind { get; }

    /// <summary>
    /// Borrowed two-slot native surface handle snapshot for <see cref="RaviaSurfaceDesc"/> creation
    /// (<c>M9.0</c> <c>D2</c>). Defaults to <see cref="SurfaceKind"/> paired with <see cref="NativeSurfaceHandle"/>
    /// and a zero secondary slot for existing Apple and Android hosts.
    /// </summary>
    RaviaNativeSurfaceHandle NativeSurfaceHandles => new(SurfaceKind, NativeSurfaceHandle, 0);

    /// <summary>Optional per-window <see cref="IBridgeHostContext"/> owned by this native backend (<c>M9.0</c> <c>D1</c>).</summary>
    IBridgeHostContext? BridgeHostContext => null;

    /// <summary>Attaches an optional <see cref="IExternalTextureHost"/> extension to this backend's host context (<c>M9.0</c> <c>D1</c>).</summary>
    void AttachExternalTextureHost(IExternalTextureHost? host)
    {
        _ = host;
    }

    /// <summary>Attaches an optional <see cref="FrameLoopController"/> for native overlay coordination (<c>M9.0</c> <c>D1</c>).</summary>
    void AttachNativeOverlayController(FrameLoopController? controller)
    {
        _ = controller;
    }

    /// <summary>Current per-window logical and physical viewport metrics.</summary>
    ViewportMetrics CurrentMetrics { get; }

    /// <summary>True once the user closed the window or requested exit (e.g., Cmd+Q).</summary>
    bool ShouldClose { get; }

    /// <summary>Registers resize/DPI and keyboard callbacks invoked synchronously from the OS event loop.</summary>
    void SetCallbacks(Action<ViewportMetrics>? onResize, Action<KeyCode>? onKeyDown);

    /// <summary>
    /// Registers resize/DPI, keyboard (with modifiers), pointer/scroll, and window-resign-key callbacks
    /// invoked synchronously from the OS event loop.
    /// </summary>
    void SetInputCallbacks(
        Action<ViewportMetrics>? onResize,
        Action<KeyCode, KeyModifiers>? onKeyDown,
        Action<PointerInputEvent>? onPointer,
        Action? onWindowResignKey = null);

    /// <summary>
    /// Registers resize/DPI, consuming key-down (<c>bool consumed</c>), zero-GC UTF-8 text input,
    /// pointer/scroll, and window-resign-key callbacks invoked synchronously from the OS event loop.
    /// </summary>
    void SetInteractiveCallbacks(
        Action<ViewportMetrics>? onResize,
        Func<KeyCode, KeyModifiers, bool>? onKeyDown,
        TextInputCallback? onTextInput,
        Action<PointerInputEvent>? onPointer,
        Action? onWindowResignKey = null)
    {
        _ = onTextInput;
        SetInputCallbacks(
            onResize,
            onKeyDown is null ? null : (k, m) => _ = onKeyDown(k, m),
            onPointer,
            onWindowResignKey);
    }

    /// <summary>
    /// Thread-safely wakes a sleeping <see cref="WaitAndPumpEvents"/> call (used strictly for
    /// cross-thread invalidations and <c>[MetadataUpdateHandler]</c> Hot Reload at 0.0% idle CPU).
    /// </summary>
    void PostWakeup();

    /// <summary>
    /// Blocks in the OS run loop at 0.0% CPU until an input/resize/wakeup event arrives (or until
    /// <paramref name="timeoutSeconds"/> elapses when specified), draining all pending events.
    /// </summary>
    void WaitAndPumpEvents(double? timeoutSeconds);

    /// <summary>Requests window shutdown cleanly.</summary>
    void RequestClose();

    /// <summary>
    /// Begins window teardown before scene unmount and presentation disposal (<c>M9.1D</c> <c>D4.2</c>):
    /// rejects new UI-thread posts, cancels the window's <see cref="IBridgeHostContext.ShutdownToken"/>,
    /// and publishes single-shot <see cref="HostWindowLifecycleEvent.Closing"/> while native OS handles
    /// remain valid for Step 4 presentation teardown.
    /// </summary>
    void BeginClosing() => RequestClose();

    /// <summary>True when this window backend has queued UI-thread actions waiting to drain (0 B GC).</summary>
    bool HasPendingMainThreadActions => false;

    /// <summary>Drains any queued per-window UI-thread actions on the owning UI thread.</summary>
    void DrainMainThreadActions() { }

    /// <summary>Resets latched native pointer button state after input isolation changes (no-op on headless hosts).</summary>
    void ResetPointerButtons() { }

    /// <summary>Configured titlebar chrome style of this native window.</summary>
    WindowTitleBarStyle TitleBarStyle => WindowTitleBarStyle.Default;

    /// <summary>Resizes the window content area to logical dimensions (<paramref name="logicalWidth"/>, <paramref name="logicalHeight"/>).</summary>
    void SetContentSize(float logicalWidth, float logicalHeight)
    {
        _ = logicalWidth;
        _ = logicalHeight;
    }

    /// <summary>Registers native window lifecycle callbacks consumed by shared desktop window orchestration.</summary>
    void SetWindowLifecycleCallbacks(
        Action? onCloseRequested,
        Action<WindowState>? onStateChanged,
        Action? onBecameKey = null,
        Action? onPointerCancel = null,
        Action? onExpose = null)
    {
        _ = onCloseRequested;
        _ = onStateChanged;
        _ = onBecameKey;
        _ = onPointerCancel;
        _ = onExpose;
    }

    /// <summary>Registers application quit and custom-titlebar interactive hit-test callbacks.</summary>
    void SetQuitAndHitTestCallbacks(
        Action? onQuitRequested,
        Func<float, float, bool>? isInteractiveHitTest)
    {
        _ = onQuitRequested;
        _ = isInteractiveHitTest;
    }

    /// <summary>Registers a callback invoked on the UI thread when native system-material availability changes.</summary>
    void SetSystemMaterialAvailabilityChangedCallback(Action? onChanged)
    {
        _ = onChanged;
    }

    /// <summary>Enters a zero-allocation platform autorelease pool scope (disposed via <c>using</c>).</summary>
    AutoreleasePoolScope EnterAutoreleasePool();

    /// <summary>Registers the zero-GC IME host target for OS text-input composition (<c>NSTextInputClient</c> on macOS).</summary>
    void SetImeTarget(IImeHostTarget? target)
    {
        _ = target;
    }

    /// <summary>Discards any native OS marked-text composition session when focus or external state interrupts IME.</summary>
    void DiscardImeMarkedText()
    {
    }

    /// <summary>Registers the on-demand accessibility host target (macOS <c>NSAccessibility</c>).</summary>
    void SetAccessibilityTarget(IAccessibilityHostTarget? target)
    {
        _ = target;
    }

    /// <summary>Notifies the native accessibility bridge when layout, focus, or value changes (no-op while inactive).</summary>
    void NotifyAccessibilityChanged(AccessibilityNotificationKind kind)
    {
        _ = kind;
    }

    /// <summary>Enqueues an action to execute at the top level of the host UI event loop.</summary>
    void PostMainThreadAction(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        action();
    }

    /// <summary>Registers optional OS lifecycle and memory-pressure callbacks (primarily used by mobile hosts).</summary>
    void SetLifecycleCallbacks(
        Action<AppLifecycleState>? onLifecycleChanged,
        Action<MemoryPressureLevel>? onMemoryPressure)
    {
        _ = onLifecycleChanged;
        _ = onMemoryPressure;
    }

    /// <summary>Sets the active desktop OS mouse cursor shape (0 B GC; no-op on mobile/headless backends).</summary>
    void SetCursor(CursorStyle cursor)
    {
        _ = cursor;
    }

    /// <summary>
    /// Registers extended M5b.1 input callbacks: trackpad/touch pinch-rotate, <c>KeyUp</c>,
    /// live held-modifier changes, repeat-aware <c>KeyDown</c>, and active-scope shortcut peek.
    /// </summary>
    void SetExtendedInputCallbacks(
        Action<PinchInputEvent>? onPinch,
        Action<KeyCode, KeyModifiers>? onKeyUp,
        Action<KeyModifiers>? onModifiersChanged,
        Func<KeyCode, KeyModifiers, bool, bool>? onKeyDownWithRepeat = null,
        Func<KeyCode, KeyModifiers, bool, bool>? hasMatchingShortcut = null)
    {
        _ = onPinch;
        _ = onKeyUp;
        _ = onModifiersChanged;
        _ = onKeyDownWithRepeat;
        _ = hasMatchingShortcut;
    }

    /// <summary>Current OS accessibility and appearance preferences queried from the host platform.</summary>
    AccessibilityPreferences CurrentAccessibilityPreferences => AccessibilityPreferences.Default;

    /// <summary>Registers a callback invoked on the UI thread whenever OS accessibility or dark/light appearance preferences change.</summary>
    void SetAccessibilityPreferencesCallback(Action<AccessibilityPreferences>? onChanged)
    {
        _ = onChanged;
    }

    /// <summary>Registers a callback invoked whenever OS file drag-and-drop events arrive on this window.</summary>
    void SetFileDropCallback(Action<FileDropEvent>? onFileDrop)
    {
        _ = onFileDrop;
    }

    /// <summary>Top inset height in logical points reserved for native titlebar chrome under <see cref="WindowTitleBarStyle.InsetCustom"/>.</summary>
    float TitleBarInsetHeight => 0f;

    /// <summary>Current presentation state of this native window.</summary>
    WindowState WindowState => WindowState.Normal;

    /// <summary>Current logical screen-space position and content dimensions of this window.</summary>
    WindowBounds LogicalBounds => new(0f, 0f, CurrentMetrics.LogicalWidth, CurrentMetrics.LogicalHeight);

    /// <summary>Updates the OS window title.</summary>
    void SetTitle(string title) => _ = title;

    /// <summary>Moves the window origin to logical screen coordinates (<paramref name="logicalX"/>, <paramref name="logicalY"/>).</summary>
    void SetPosition(float logicalX, float logicalY)
    {
        _ = logicalX;
        _ = logicalY;
    }

    /// <summary>Applies logical min/max size constraints to the window.</summary>
    void SetConstraints(WindowConstraints constraints) => _ = constraints;

    /// <summary>Minimizes the window.</summary>
    void Minimize() { }

    /// <summary>Maximizes / zooms the window.</summary>
    void Maximize() { }

    /// <summary>Restores the window to <see cref="WindowState.Normal"/>.</summary>
    void Restore() { }

    /// <summary>Enters or exits native OS fullscreen mode.</summary>
    void SetFullscreen(bool fullscreen) => _ = fullscreen;

    /// <summary>Brings the window to front and gives it keyboard focus.</summary>
    void Focus() { }

    /// <summary>Starts a native OS interactive window drag.</summary>
    void BeginDrag() { }

    /// <summary>Active OS-native window backdrop vibrancy material.</summary>
    WindowMaterial CurrentMaterial => WindowMaterial.None;

    /// <summary>Updates the OS-native window backdrop vibrancy material (no-op when unsupported).</summary>
    void SetWindowMaterial(WindowMaterial material) => _ = material;

    /// <summary>True when the host OS supports native <see cref="SystemMaterial"/> underlay surfaces.</summary>
    bool IsSystemMaterialSupported => false;

    /// <summary>
    /// Optional platform <see cref="ISystemMaterialProvider"/> supplying region-scoped behind-window
    /// vibrancy underlay surfaces for <c>&lt;SystemMaterial&gt;</c> components (ready for <c>M9</c> Mica/Wayland).
    /// </summary>
    ISystemMaterialProvider? SystemMaterialProvider => null;

    /// <summary>
    /// True when window-level <see cref="CurrentMaterial"/> is non-<see cref="WindowMaterial.None"/>,
    /// supported, enabled, and not degraded by accessibility preferences.
    /// </summary>
    bool IsWindowMaterialActive => false;

    /// <summary>
    /// Enables or disables behind-window system materials on this window backend in response to
    /// <see cref="RenderCapabilities.SystemMaterial"/> transitions (<c>M13</c>/<c>M14</c> contract).
    /// </summary>
    void SetSystemMaterialCapabilityEnabled(bool enabled) => _ = enabled;

    /// <summary>
    /// Enables or disables Extended Dynamic Range presentation on this window backend in response to
    /// <see cref="RenderCapabilities.ExtendedDynamicRange"/> transitions (<c>M13</c>/<c>M14</c> contract).
    /// </summary>
    void SetEdrCapabilityEnabled(bool enabled) => _ = enabled;

    /// <summary>True when Extended Dynamic Range (<c>Rgba16Float</c> / HDR headroom) presentation is active on this window.</summary>
    bool IsEdrEnabled => false;

    /// <summary>Current display EDR headroom multiplier (<c>1.0</c> = standard SDR).</summary>
    float CurrentEdrHeadroom => 1.0f;

    /// <summary>Registers a callback invoked on the UI thread whenever the display EDR headroom multiplier changes.</summary>
    void SetEdrHeadroomChangedCallback(Action<float>? onChanged)
    {
        _ = onChanged;
    }
}
