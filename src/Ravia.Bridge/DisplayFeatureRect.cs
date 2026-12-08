namespace Ravia.Bridge;

/// <summary>Physical display occlusion or folding feature category reported by mobile OS hosts.</summary>
public enum DisplayFeatureKind : byte
{
    /// <summary>Flexible screen fold crease.</summary>
    Fold = 0,

    /// <summary>Physical dual-screen hinge separating display halves.</summary>
    Hinge = 1,

    /// <summary>Display cutout or camera notch occlusion region.</summary>
    Cutout = 2,
}

/// <summary>
/// Logical-point display occlusion or foldable hinge rectangle reported by host platform hooks
/// (e.g., Android Jetpack WindowManager <c>FoldingFeature</c> pushed into <c>IAndroidHostHooks</c>).
/// </summary>
/// <param name="X">Left edge in logical window points.</param>
/// <param name="Y">Top edge in logical window points.</param>
/// <param name="Width">Feature width in logical window points.</param>
/// <param name="Height">Feature height in logical window points.</param>
/// <param name="Kind">Physical feature category.</param>
public readonly record struct DisplayFeatureRect(
    float X,
    float Y,
    float Width,
    float Height,
    DisplayFeatureKind Kind)
{
    /// <summary>True when all coordinates are finite and dimensions are non-negative.</summary>
    public bool IsValid =>
        float.IsFinite(X) && float.IsFinite(Y) &&
        float.IsFinite(Width) && float.IsFinite(Height) &&
        Width >= 0f && Height >= 0f;
}
