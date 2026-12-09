using Ravia.Bridge;

namespace Ravia;

/// <summary>
/// Material / Apple tablet-first adaptive viewport width classification.
/// </summary>
public enum WindowSizeClass : byte
{
    /// <summary>Phone / narrow Split View (<c>Width &lt; 600</c> logical points).</summary>
    Compact = 0,

    /// <summary>Tablet portrait / foldable / half-screen (<c>600 &lt;= Width &lt; 840</c> logical points).</summary>
    Medium = 1,

    /// <summary>Tablet landscape / desktop (<c>Width &gt;= 840</c> logical points).</summary>
    Expanded = 2,
}

/// <summary>
/// Coarse adaptive viewport height classification for compact-height phone landscape or short-window layouts.
/// </summary>
public enum WindowHeightClass : byte
{
    /// <summary>Short viewport (<c>Height &lt; 600</c> logical points, e.g. phone landscape or split pane).</summary>
    Compact = 0,

    /// <summary>Standard viewport height (<c>Height &gt;= 600</c> logical points).</summary>
    Standard = 1,
}

/// <summary>Viewport aspect orientation.</summary>
public enum ViewportOrientation : byte
{
    /// <summary>Logical width is greater than or equal to logical height.</summary>
    Landscape = 0,

    /// <summary>Logical height is strictly greater than logical width.</summary>
    Portrait = 1,
}

/// <summary>Primary active input modality observed by the host window.</summary>
public enum InputModality : byte
{
    /// <summary>Mouse, trackpad, or stylus pointer precision input.</summary>
    Pointer = 0,

    /// <summary>Direct finger touch input (triggers larger touch targets).</summary>
    Touch = 1,
}

/// <summary>
/// Standard Tailwind responsive width breakpoint bitflags matching CSS <c>@media (min-width: ...)</c>
/// thresholds 1-to-1 for Phase-2 <c>Ravia.Web</c> parity.
/// </summary>
[Flags]
public enum ResponsiveBreakpoints : byte
{
    /// <summary>Viewport width below <c>640</c> logical points.</summary>
    None = 0,

    /// <summary>Viewport width <c>&gt;= 640</c> logical points (<c>sm:</c>).</summary>
    Sm = 1 << 0,

    /// <summary>Viewport width <c>&gt;= 768</c> logical points (<c>md:</c>).</summary>
    Md = 1 << 1,

    /// <summary>Viewport width <c>&gt;= 1024</c> logical points (<c>lg:</c>).</summary>
    Lg = 1 << 2,

    /// <summary>Viewport width <c>&gt;= 1280</c> logical points (<c>xl:</c>).</summary>
    Xl = 1 << 3,
}

/// <summary>
/// Zero-GC cascaded adaptive viewport descriptor automatically provided at the root of every
/// <see cref="ComponentHost"/> render pass. Intentionally omits raw 1px <c>Width</c>/<c>Height</c> so
/// <c>[CascadingParameter] ViewportInfo</c> consumers remain memoized during smooth desktop window
/// resizing until a real breakpoint, size class, orientation, modality, DPI, or safe-area change occurs.
/// </summary>
public readonly struct ViewportInfo : IEquatable<ViewportInfo>
{
    /// <summary>Material / Apple adaptive width classification (<c>600</c> / <c>840</c> pt thresholds).</summary>
    public readonly WindowSizeClass SizeClass;

    /// <summary>Adaptive height classification (<c>&lt; 600</c> pt <see cref="WindowHeightClass.Compact"/>, <c>&gt;= 600</c> pt <see cref="WindowHeightClass.Standard"/>).</summary>
    public readonly WindowHeightClass HeightClass;

    /// <summary>Current viewport orientation (<see cref="ViewportOrientation.Portrait"/> or <see cref="ViewportOrientation.Landscape"/>).</summary>
    public readonly ViewportOrientation Orientation;

    /// <summary>Most recently active input modality (<see cref="InputModality.Pointer"/> or <see cref="InputModality.Touch"/>).</summary>
    public readonly InputModality InputModality;

    /// <summary>Active Tailwind width breakpoint bitflags (<c>sm: 640</c>, <c>md: 768</c>, <c>lg: 1024</c>, <c>xl: 1280</c>).</summary>
    public readonly ResponsiveBreakpoints Breakpoints;

    /// <summary>Per-window DPI backing scale factor.</summary>
    public readonly float DpiScale;

    /// <summary>Active OS safe-area and software keyboard insets.</summary>
    public readonly SafeAreaInsets SafeArea;

    /// <summary>True when a primary separating foldable display feature (<see cref="DisplayFeatureKind.Fold"/> or <see cref="DisplayFeatureKind.Hinge"/>) is active.</summary>
    public readonly bool HasDisplayFeature;

    /// <summary>Primary separating foldable display feature rectangle in logical window points (valid when <see cref="HasDisplayFeature"/> is <c>true</c>).</summary>
    public readonly DisplayFeatureRect DisplayFeature;

    /// <summary>Creates a <see cref="ViewportInfo"/> snapshot.</summary>
    public ViewportInfo(
        WindowSizeClass sizeClass,
        ViewportOrientation orientation,
        InputModality inputModality,
        ResponsiveBreakpoints breakpoints,
        float dpiScale,
        SafeAreaInsets safeArea,
        bool hasDisplayFeature = false,
        DisplayFeatureRect displayFeature = default,
        WindowHeightClass heightClass = WindowHeightClass.Standard)
    {
        SizeClass = sizeClass;
        HeightClass = heightClass;
        Orientation = orientation;
        InputModality = inputModality;
        Breakpoints = breakpoints;
        DpiScale = dpiScale;
        SafeArea = safeArea;
        HasDisplayFeature = hasDisplayFeature && displayFeature.IsValid;
        DisplayFeature = HasDisplayFeature ? displayFeature : default;
    }

    /// <summary>Computes a <see cref="ViewportInfo"/> from logical viewport dimensions, DPI, safe area, input modality, and optional foldable display feature (0 B GC).</summary>
    public static ViewportInfo Create(
        float logicalWidth,
        float logicalHeight,
        float dpiScale,
        in SafeAreaInsets safeArea,
        InputModality inputModality = InputModality.Pointer,
        bool hasDisplayFeature = false,
        DisplayFeatureRect displayFeature = default)
    {
        WindowSizeClass sizeClass = ComputeSizeClass(logicalWidth);
        WindowHeightClass heightClass = ComputeHeightClass(logicalHeight);
        ViewportOrientation orientation = logicalHeight > logicalWidth
            ? ViewportOrientation.Portrait
            : ViewportOrientation.Landscape;
        ResponsiveBreakpoints breakpoints = ComputeBreakpoints(logicalWidth);
        return new ViewportInfo(
            sizeClass,
            orientation,
            inputModality,
            breakpoints,
            dpiScale,
            safeArea,
            hasDisplayFeature,
            displayFeature,
            heightClass);
    }

    /// <summary>Computes <see cref="WindowSizeClass"/> from logical width (<c>&lt; 600</c> Compact, <c>600..839</c> Medium, <c>&gt;= 840</c> Expanded).</summary>
    public static WindowSizeClass ComputeSizeClass(float logicalWidth)
    {
        if (logicalWidth >= 840f)
        {
            return WindowSizeClass.Expanded;
        }

        return logicalWidth >= 600f ? WindowSizeClass.Medium : WindowSizeClass.Compact;
    }

    /// <summary>Computes <see cref="WindowHeightClass"/> from logical height (<c>&lt; 600</c> Compact, <c>&gt;= 600</c> Standard).</summary>
    public static WindowHeightClass ComputeHeightClass(float logicalHeight) =>
        logicalHeight >= 600f ? WindowHeightClass.Standard : WindowHeightClass.Compact;

    /// <summary>Computes active Tailwind <see cref="ResponsiveBreakpoints"/> from logical width.</summary>
    public static ResponsiveBreakpoints ComputeBreakpoints(float logicalWidth)
    {
        ResponsiveBreakpoints bp = ResponsiveBreakpoints.None;
        if (logicalWidth >= 640f) bp |= ResponsiveBreakpoints.Sm;
        if (logicalWidth >= 768f) bp |= ResponsiveBreakpoints.Md;
        if (logicalWidth >= 1024f) bp |= ResponsiveBreakpoints.Lg;
        if (logicalWidth >= 1280f) bp |= ResponsiveBreakpoints.Xl;
        return bp;
    }

    /// <summary>
    /// Packs all 6 responsive width thresholds (<c>600, 640, 768, 840, 1024, 1280</c>), orientation,
    /// and the <c>600 pt</c> height threshold into a single deterministic bitmask for
    /// <see cref="FrameArena.BreakpointEpoch"/> invalidation (0 B GC).
    /// </summary>
    public static uint ComputeBreakpointEpochMask(float logicalWidth, float logicalHeight)
    {
        uint mask = 0u;
        if (logicalWidth >= 600f) mask |= 1u << 0;
        if (logicalWidth >= 640f) mask |= 1u << 1;
        if (logicalWidth >= 768f) mask |= 1u << 2;
        if (logicalWidth >= 840f) mask |= 1u << 3;
        if (logicalWidth >= 1024f) mask |= 1u << 4;
        if (logicalWidth >= 1280f) mask |= 1u << 5;
        if (logicalHeight > logicalWidth) mask |= 1u << 6;
        if (logicalHeight >= 600f) mask |= 1u << 7;
        return mask;
    }

    /// <summary>True when <paramref name="breakpoint"/> is active on this viewport.</summary>
    public bool HasBreakpoint(ResponsiveBreakpoints breakpoint) =>
        (Breakpoints & breakpoint) == breakpoint;

    /// <inheritdoc />
    public bool Equals(ViewportInfo other) =>
        SizeClass == other.SizeClass &&
        HeightClass == other.HeightClass &&
        Orientation == other.Orientation &&
        InputModality == other.InputModality &&
        Breakpoints == other.Breakpoints &&
        MathF.Round(DpiScale * 1000f).Equals(MathF.Round(other.DpiScale * 1000f)) &&
        SafeArea.Equals(other.SafeArea) &&
        HasDisplayFeature == other.HasDisplayFeature &&
        (!HasDisplayFeature || DisplayFeature.Equals(other.DisplayFeature));

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ViewportInfo other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(SizeClass);
        hash.Add(HeightClass);
        hash.Add(Orientation);
        hash.Add(InputModality);
        hash.Add(Breakpoints);
        hash.Add(MathF.Round(DpiScale * 1000f));
        hash.Add(SafeArea);
        hash.Add(HasDisplayFeature);
        if (HasDisplayFeature)
        {
            hash.Add(DisplayFeature);
        }

        return hash.ToHashCode();
    }

    /// <summary>Equality operator.</summary>
    public static bool operator ==(ViewportInfo left, ViewportInfo right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(ViewportInfo left, ViewportInfo right) => !left.Equals(right);
}
