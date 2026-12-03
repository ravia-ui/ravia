namespace Ravia.Testing;

/// <summary>
/// Shared, wire-safe UI automation contract implemented in-process by <see cref="RaviaTestHost"/> (<c>M4c</c>)
/// and over JSON-RPC by <c>RaviaRemoteDriver</c> (<c>M4d</c>) so identical C# tests run both headlessly and
/// against live Desktop, iOS Simulator, and Android Emulator applications.
/// </summary>
public interface IRaviaDriver : IAsyncDisposable
{
    /// <summary>Finds the topmost visible, non-occluded element matching <c>TestId == <paramref name="key"/></c>, or <c>null</c>.</summary>
    Task<UiElementRef?> FindByKeyAsync(string key, CancellationToken ct = default);

    /// <summary>Finds all visible, non-occluded elements matching <c>TestId == <paramref name="key"/></c>.</summary>
    Task<IReadOnlyList<UiElementRef>> FindAllByKeyAsync(string key, CancellationToken ct = default);

    /// <summary>Finds the topmost visible, non-occluded element whose text matches <paramref name="text"/>, or <c>null</c>.</summary>
    Task<UiElementRef?> FindByTextAsync(
        string text,
        TextMatchMode matchMode = TextMatchMode.Exact,
        CancellationToken ct = default);

    /// <summary>Finds all visible, non-occluded elements whose text matches <paramref name="text"/>.</summary>
    Task<IReadOnlyList<UiElementRef>> FindAllByTextAsync(
        string text,
        TextMatchMode matchMode = TextMatchMode.Exact,
        CancellationToken ct = default);

    /// <summary>Finds the topmost visible, non-occluded element matching <c>AriaLabel == <paramref name="label"/></c>, or <c>null</c>.</summary>
    Task<UiElementRef?> FindByAriaLabelAsync(string label, CancellationToken ct = default);

    /// <summary>Finds the topmost visible, non-occluded element matching <paramref name="role"/> (and optional <paramref name="label"/>), or <c>null</c>.</summary>
    Task<UiElementRef?> FindByRoleAsync(
        AccessibilityRole role,
        string? label = null,
        CancellationToken ct = default);

    /// <summary>Dispatches a primary tap/click at the resolved center of <paramref name="target"/>.</summary>
    Task TapAsync(UiTarget target, CancellationToken ct = default);

    /// <summary>Dispatches a primary double-tap/double-click at the resolved center of <paramref name="target"/>.</summary>
    Task DoubleTapAsync(UiTarget target, CancellationToken ct = default);

    /// <summary>Dispatches a primary press-and-hold gesture at <paramref name="target"/> for <paramref name="duration"/> (default <c>550 ms</c>).</summary>
    Task LongPressAsync(UiTarget target, TimeSpan? duration = null, CancellationToken ct = default);

    /// <summary>Dispatches a secondary-button right-click (<c>OnContextMenu</c>) at <paramref name="target"/>.</summary>
    Task ContextMenuAsync(UiTarget target, CancellationToken ct = default);

    /// <summary>Drags linearly from <paramref name="from"/> to <paramref name="to"/> over <paramref name="steps"/> increments.</summary>
    Task DragAsync(
        UiPoint from,
        UiPoint to,
        int steps = 10,
        TimeSpan? duration = null,
        CancellationToken ct = default);

    /// <summary>Dispatches a two-finger pinch gesture around <paramref name="focalPoint"/> (throws <see cref="NotSupportedException"/> in <see cref="RaviaTestHost"/> until M5b multi-touch lands).</summary>
    Task PinchAsync(
        UiPoint focalPoint,
        float scaleDelta,
        int steps = 10,
        TimeSpan? duration = null,
        CancellationToken ct = default);

    /// <summary>Scrolls <paramref name="scrollable"/> in <paramref name="direction"/> until <paramref name="target"/> becomes visible and non-occluded.</summary>
    Task<UiElementRef> ScrollUntilVisibleAsync(
        UiTarget scrollable,
        UiTarget target,
        ScrollSearchDirection direction = ScrollSearchDirection.Down,
        float stepDistancePt = 160f,
        int maxScrolls = 30,
        CancellationToken ct = default);

    /// <summary>Focuses a writable <c>&lt;TextInput&gt;</c>/<c>&lt;TextArea&gt;</c> at <paramref name="target"/>, optionally clears existing text, and enters <paramref name="text"/>.</summary>
    Task EnterTextAsync(
        UiTarget target,
        string text,
        bool clearExisting = false,
        CancellationToken ct = default);

    /// <summary>Dispatches a keyboard key-down event with optional <paramref name="modifiers"/>.</summary>
    Task SendKeyAsync(
        KeyCode key,
        KeyModifiers modifiers = KeyModifiers.None,
        CancellationToken ct = default);

    /// <summary>Dispatches a system Back navigation action, returning <c>true</c> if consumed by the scene.</summary>
    Task<bool> BackAsync(CancellationToken ct = default);

    /// <summary>Updates viewport dimensions, DPI scale, optional <see cref="InputModality"/>, and optional <see cref="SafeAreaInsets"/>.</summary>
    Task SetViewportAsync(
        float logicalWidth,
        float logicalHeight,
        float dpiScale = 1f,
        InputModality? modality = null,
        SafeAreaInsets? safeArea = null,
        CancellationToken ct = default);

    /// <summary>Swaps the active theme preset (<see cref="RaviaThemeMode.Dark"/> or <see cref="RaviaThemeMode.Light"/>) in O(1).</summary>
    Task SetThemeAsync(RaviaThemeMode mode, CancellationToken ct = default);

    /// <summary>Advances/waits until pending updates, animations, UI continuations, and image decodes settle.</summary>
    Task<SettleResult> WaitForSettledAsync(SettleOptions? options = null, CancellationToken ct = default);

    /// <summary>Captures a complete projected visual tree and layout geometry snapshot.</summary>
    Task<UiTreeSnapshot> GetTreeAsync(CancellationToken ct = default);

    /// <summary>Returns all captured runtime errors recorded by the host/app since start or last clear.</summary>
    Task<IReadOnlyList<RuntimeErrorRecord>> GetRuntimeErrorsAsync(CancellationToken ct = default);

    /// <summary>Returns current frame, layout, GPU, and allocation telemetry.</summary>
    Task<FrameMetricsSnapshot> GetFrameMetricsAsync(CancellationToken ct = default);

    /// <summary>Renders and returns the current viewport as a straight <c>Rgba8Unorm</c> <see cref="RgbaImage"/>.</summary>
    Task<RgbaImage> CaptureScreenshotAsync(CancellationToken ct = default);

    /// <summary>Renders and returns the current viewport encoded as PNG bytes.</summary>
    Task<byte[]> CapturePngAsync(CancellationToken ct = default);
}
