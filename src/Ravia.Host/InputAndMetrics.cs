using Ravia.Bridge;

namespace Ravia.Host;

/// <summary>Discriminant identifying the kind of host pointer input event.</summary>
public enum PointerEventKind : byte
{
    /// <summary>Pointer cursor moved (or dragged while pressed) within or across the window.</summary>
    Move = 0,

    /// <summary>Pointer button pressed.</summary>
    Down = 1,

    /// <summary>Pointer button released.</summary>
    Up = 2,

    /// <summary>Pointer cursor left the window content bounds.</summary>
    Leave = 3,

    /// <summary>Mouse wheel or trackpad scroll gesture.</summary>
    Scroll = 4,
}

/// <summary>Identifies which mouse/pointer button triggered a press or release event.</summary>
public enum PointerButton : byte
{
    /// <summary>No button (move, leave, or scroll).</summary>
    None = 0,

    /// <summary>Primary (left) pointer button.</summary>
    Primary = 1,

    /// <summary>Secondary (right) pointer button.</summary>
    Secondary = 2,

    /// <summary>Auxiliary (middle) pointer button.</summary>
    Auxiliary = 3,
}

/// <summary>
/// Zero-GC pointer and scroll input payload delivered from a native host backend into <see cref="FrameLoopController"/>.
/// </summary>
public readonly struct PointerInputEvent
{
    /// <summary>Pointer event discriminant.</summary>
    public readonly PointerEventKind Kind;

    /// <summary>Button involved in <see cref="PointerEventKind.Down"/> or <see cref="PointerEventKind.Up"/>.</summary>
    public readonly PointerButton Button;

    /// <summary>Active keyboard modifier bitflags.</summary>
    public readonly KeyModifiers Modifiers;

    /// <summary>Logical X coordinate relative to viewport top-left.</summary>
    public readonly float X;

    /// <summary>Logical Y coordinate relative to viewport top-left.</summary>
    public readonly float Y;

    /// <summary>Horizontal scroll delta in logical points.</summary>
    public readonly float ScrollDeltaX;

    /// <summary>Vertical scroll delta in logical points.</summary>
    public readonly float ScrollDeltaY;

    /// <summary>Trackpad/touch gesture phase for <see cref="PointerEventKind.Scroll"/> events.</summary>
    public readonly ScrollPhase ScrollPhase;

    /// <summary>True when <see cref="PointerEventKind.Scroll"/> carries pixel-precise trackpad deltas.</summary>
    public readonly bool Precise;

    /// <summary>OS click count for <see cref="PointerEventKind.Down"/> (<c>1</c> single, <c>2</c> double, <c>3+</c> triple).</summary>
    public readonly byte ClickCount;

    /// <summary>Input modality originating this pointer event (<see cref="InputModality.Pointer"/> or <see cref="InputModality.Touch"/>).</summary>
    public readonly InputModality Modality;

    /// <summary>Creates a <see cref="PointerInputEvent"/>.</summary>
    public PointerInputEvent(
        PointerEventKind kind,
        float x = 0f,
        float y = 0f,
        PointerButton button = PointerButton.None,
        KeyModifiers modifiers = KeyModifiers.None,
        float scrollDeltaX = 0f,
        float scrollDeltaY = 0f,
        ScrollPhase scrollPhase = ScrollPhase.None,
        bool precise = false,
        byte clickCount = 1,
        InputModality modality = InputModality.Pointer)
    {
        Kind = kind;
        Button = button;
        Modifiers = modifiers;
        X = x;
        Y = y;
        ScrollDeltaX = scrollDeltaX;
        ScrollDeltaY = scrollDeltaY;
        ScrollPhase = scrollPhase;
        Precise = precise;
        ClickCount = clickCount;
        Modality = modality;
    }
}

/// <summary>Discriminant identifying a raw mobile touch contact phase.</summary>
public enum TouchEventKind : byte
{
    /// <summary>Finger touched down on screen.</summary>
    Down = 0,

    /// <summary>Active finger moved on screen.</summary>
    Move = 1,

    /// <summary>Finger lifted from screen.</summary>
    Up = 2,

    /// <summary>OS cancelled the active touch sequence (e.g., system gesture or call interruption).</summary>
    Cancel = 3,
}

/// <summary>
/// Zero-GC mobile touch contact payload delivered from iOS/Android hosts into <c>TouchScrollGestureRecognizer</c>.
/// </summary>
public readonly struct TouchInputEvent
{
    /// <summary>Touch contact phase.</summary>
    public readonly TouchEventKind Kind;

    /// <summary>Platform-assigned pointer/finger identifier.</summary>
    public readonly int PointerId;

    /// <summary>View-local logical X coordinate in points.</summary>
    public readonly float X;

    /// <summary>View-local logical Y coordinate in points.</summary>
    public readonly float Y;

    /// <summary>Monotonic event timestamp in seconds (used for fling velocity estimation).</summary>
    public readonly double TimestampSeconds;

    /// <summary>Creates a <see cref="TouchInputEvent"/>.</summary>
    public TouchInputEvent(
        TouchEventKind kind,
        int pointerId,
        float x,
        float y,
        double timestampSeconds)
    {
        Kind = kind;
        PointerId = pointerId;
        X = x;
        Y = y;
        TimestampSeconds = timestampSeconds;
    }
}

/// <summary>
/// Zero-GC multi-touch or trackpad pinch/scale/rotate gesture payload delivered into <see cref="FrameLoopController"/>.
/// </summary>
public readonly struct PinchInputEvent
{
    /// <summary>Continuous gesture phase.</summary>
    public readonly GesturePhase Phase;

    /// <summary>Focal point logical X coordinate in viewport space.</summary>
    public readonly float FocalX;

    /// <summary>Focal point logical Y coordinate in viewport space.</summary>
    public readonly float FocalY;

    /// <summary>Per-update multiplicative scale delta (<c>1.0</c> = no change; positive finite).</summary>
    public readonly float ScaleDelta;

    /// <summary>Cumulative multiplicative scale relative to <see cref="GesturePhase.Began"/> (<c>1.0</c> at start).</summary>
    public readonly float CumulativeScale;

    /// <summary>Per-update clockwise rotation delta in radians.</summary>
    public readonly float RotationDeltaRadians;

    /// <summary>Cumulative clockwise rotation in radians relative to <see cref="GesturePhase.Began"/>.</summary>
    public readonly float CumulativeRotationRadians;

    /// <summary>Focal-point horizontal pan delta in logical points.</summary>
    public readonly float DeltaX;

    /// <summary>Focal-point vertical pan delta in logical points.</summary>
    public readonly float DeltaY;

    /// <summary>Active keyboard modifier bitflags.</summary>
    public readonly KeyModifiers Modifiers;

    /// <summary>Input modality originating this pinch event.</summary>
    public readonly InputModality Modality;

    /// <summary>Alias for <see cref="ScaleDelta"/> mapped to <see cref="UiEvent.Scale"/>.</summary>
    public float Scale => ScaleDelta;

    /// <summary>Alias for <see cref="RotationDeltaRadians"/> mapped to <see cref="UiEvent.RotationRadians"/>.</summary>
    public float RotationRadians => RotationDeltaRadians;

    /// <summary>Creates a <see cref="PinchInputEvent"/>.</summary>
    public PinchInputEvent(
        GesturePhase phase,
        float focalX,
        float focalY,
        float scaleDelta = 1f,
        float rotationDeltaRadians = 0f,
        float deltaX = 0f,
        float deltaY = 0f,
        KeyModifiers modifiers = KeyModifiers.None,
        InputModality modality = InputModality.Touch,
        float cumulativeScale = 0f,
        float cumulativeRotationRadians = 0f)
    {
        Phase = phase;
        FocalX = focalX;
        FocalY = focalY;
        ScaleDelta = scaleDelta;
        CumulativeScale = cumulativeScale > 0f ? cumulativeScale : scaleDelta;
        RotationDeltaRadians = rotationDeltaRadians;
        CumulativeRotationRadians = cumulativeRotationRadians;
        DeltaX = deltaX;
        DeltaY = deltaY;
        Modifiers = modifiers;
        Modality = modality;
    }
}

/// <summary>
/// Per-window logical and physical viewport metrics (never stored as a static global).
/// </summary>
public readonly record struct ViewportMetrics(
    float LogicalWidth,
    float LogicalHeight,
    float DpiScale,
    uint PhysicalWidth,
    uint PhysicalHeight,
    SafeAreaInsets SafeArea = default,
    InputModality InitialModality = InputModality.Pointer,
    DisplayFeatureRect PrimaryDisplayFeature = default,
    bool HasDisplayFeature = false)
{
    /// <summary>Creates viewport metrics computing snapped physical pixel dimensions from logical size and DPI.</summary>
    public static ViewportMetrics FromLogical(
        float logicalWidth,
        float logicalHeight,
        float dpiScale,
        SafeAreaInsets safeArea = default,
        InputModality initialModality = InputModality.Pointer,
        DisplayFeatureRect primaryDisplayFeature = default,
        bool hasDisplayFeature = false)
    {
        float safeScale = dpiScale > 0f && float.IsFinite(dpiScale) ? dpiScale : 1f;
        float safeW = float.IsFinite(logicalWidth) ? MathF.Max(1f, logicalWidth) : 1f;
        float safeH = float.IsFinite(logicalHeight) ? MathF.Max(1f, logicalHeight) : 1f;
        uint physW = (uint)MathF.Max(1f, MathF.Round(safeW * safeScale, MidpointRounding.AwayFromZero));
        uint physH = (uint)MathF.Max(1f, MathF.Round(safeH * safeScale, MidpointRounding.AwayFromZero));
        SafeAreaInsets sanitized = SafeAreaInsets.Sanitize(
            safeArea.Top,
            safeArea.Right,
            safeArea.Bottom,
            safeArea.Left,
            safeArea.KeyboardBottom);
        bool validFeature = hasDisplayFeature && primaryDisplayFeature.IsValid;
        return new ViewportMetrics(
            safeW,
            safeH,
            safeScale,
            physW,
            physH,
            sanitized,
            initialModality,
            validFeature ? primaryDisplayFeature : default,
            validFeature);
    }

    /// <summary>Returns a copy of these metrics with sanitized <paramref name="safeArea"/> insets.</summary>
    public ViewportMetrics WithSafeArea(SafeAreaInsets safeArea) =>
        this with
        {
            SafeArea = SafeAreaInsets.Sanitize(
                safeArea.Top,
                safeArea.Right,
                safeArea.Bottom,
                safeArea.Left,
                safeArea.KeyboardBottom),
        };

    /// <summary>
    /// Deterministically selects the primary separating <see cref="DisplayFeatureKind.Hinge"/> (preferred)
    /// or <see cref="DisplayFeatureKind.Fold"/> from <paramref name="features"/> (ignoring <see cref="DisplayFeatureKind.Cutout"/>
    /// which feeds <see cref="SafeArea"/>) and returns an updated <see cref="ViewportMetrics"/> (0 B GC).
    /// </summary>
    public ViewportMetrics WithDisplayFeatures(ReadOnlySpan<DisplayFeatureRect> features)
    {
        bool found = SelectPrimarySeparatingFeature(features, out DisplayFeatureRect primary);
        return this with
        {
            PrimaryDisplayFeature = found ? primary : default,
            HasDisplayFeature = found,
        };
    }

    /// <summary>
    /// Selects the primary separating foldable display feature (<see cref="DisplayFeatureKind.Hinge"/> preferred over
    /// <see cref="DisplayFeatureKind.Fold"/>; ignores <see cref="DisplayFeatureKind.Cutout"/> and invalid rects).
    /// </summary>
    public static bool SelectPrimarySeparatingFeature(
        ReadOnlySpan<DisplayFeatureRect> features,
        out DisplayFeatureRect primary)
    {
        primary = default;
        bool hasFold = false;
        DisplayFeatureRect firstFold = default;
        for (int i = 0; i < features.Length; i++)
        {
            DisplayFeatureRect f = features[i];
            if (!f.IsValid)
            {
                continue;
            }

            if (f.Kind == DisplayFeatureKind.Hinge)
            {
                primary = f;
                return true;
            }

            if (f.Kind == DisplayFeatureKind.Fold && !hasFold)
            {
                hasFold = true;
                firstFold = f;
            }
        }

        if (hasFold)
        {
            primary = firstFold;
            return true;
        }

        return false;
    }
}

/// <summary>
/// Zero-allocation invalidation collector passed by <c>ref</c> to scene input handlers.
/// </summary>
public struct SceneInvalidation
{
    private bool _layoutDirty;
    private bool _themeDirty;
    private ThemePalette _pendingPalette;

    /// <summary>True when scene layout/nodes must be rebuilt on the next frame.</summary>
    public readonly bool LayoutDirty => _layoutDirty;

    /// <summary>True when the GPU <see cref="ThemePalette"/> UBO must be updated.</summary>
    public readonly bool ThemeDirty => _themeDirty;

    /// <summary>Pending theme palette to upload when <see cref="ThemeDirty"/> is true.</summary>
    public readonly ThemePalette PendingPalette => _pendingPalette;

    /// <summary>Requests a full scene rebuild and Flexbox relayout on the next frame.</summary>
    public void MarkDirty()
    {
        _layoutDirty = true;
    }

    /// <summary>
    /// Requests an O(1) GPU <see cref="ThemePalette"/> uniform swap without triggering Flexbox relayout.
    /// </summary>
    public void SwapThemePalette(in ThemePalette palette)
    {
        _pendingPalette = palette;
        _themeDirty = true;
    }
}
