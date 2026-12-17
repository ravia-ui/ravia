namespace Ravia;

/// <summary>
/// Logical-point safe-area and software keyboard (IME) insets supplied per frame by the active host
/// (e.g., iOS Dynamic Island / home indicator / keyboard frame, Android system bars / IME insets).
/// </summary>
/// <param name="Top">Top safe-area inset in logical points (status bar, notch, Dynamic Island).</param>
/// <param name="Right">Right safe-area inset in logical points (landscape cutouts).</param>
/// <param name="Bottom">Bottom chrome safe-area inset in logical points (home indicator / gesture bar).</param>
/// <param name="Left">Left safe-area inset in logical points (landscape cutouts).</param>
/// <param name="KeyboardBottom">Bottom overlap of the visible software keyboard / IME in logical points.</param>
public readonly record struct SafeAreaInsets(
    float Top = 0f,
    float Right = 0f,
    float Bottom = 0f,
    float Left = 0f,
    float KeyboardBottom = 0f)
{
    /// <summary>Zero safe-area and keyboard insets (desktop default).</summary>
    public static SafeAreaInsets Zero => default;

    /// <summary>
    /// Effective bottom clearance taking the larger of chrome <see cref="Bottom"/> and
    /// <see cref="KeyboardBottom"/> (used by Tailwind <c>pb-keyboard</c>).
    /// </summary>
    public float EffectiveBottom => MathF.Max(Bottom, KeyboardBottom);

    /// <summary>True when all inset values are zero.</summary>
    public bool IsZero =>
        Top <= 0f && Right <= 0f && Bottom <= 0f && Left <= 0f && KeyboardBottom <= 0f;

    /// <summary>Sanitizes raw OS inset values by clamping non-finite or negative values to <c>0</c>.</summary>
    public static SafeAreaInsets Sanitize(
        float top,
        float right,
        float bottom,
        float left,
        float keyboardBottom = 0f) =>
        new(
            ClampInset(top),
            ClampInset(right),
            ClampInset(bottom),
            ClampInset(left),
            ClampInset(keyboardBottom));

    /// <summary>Compares two <see cref="SafeAreaInsets"/> values within <paramref name="epsilon"/> logical points.</summary>
    public bool ApproximatelyEquals(in SafeAreaInsets other, float epsilon = 0.01f) =>
        MathF.Abs(Top - other.Top) <= epsilon &&
        MathF.Abs(Right - other.Right) <= epsilon &&
        MathF.Abs(Bottom - other.Bottom) <= epsilon &&
        MathF.Abs(Left - other.Left) <= epsilon &&
        MathF.Abs(KeyboardBottom - other.KeyboardBottom) <= epsilon;

    /// <inheritdoc />
    public bool Equals(SafeAreaInsets other) =>
        Top.Equals(other.Top) &&
        Right.Equals(other.Right) &&
        Bottom.Equals(other.Bottom) &&
        Left.Equals(other.Left) &&
        KeyboardBottom.Equals(other.KeyboardBottom);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(Top, Right, Bottom, Left, KeyboardBottom);

    private static float ClampInset(float value) =>
        float.IsFinite(value) && value > 0f ? value : 0f;
}
