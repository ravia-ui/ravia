namespace Ravia.Host;

/// <summary>
/// Decision produced by <see cref="MobileOverlayAppearancePolicy.EvaluateIosReloadInputViews"/>
/// governing whether UIKit's <c>ReloadInputViews()</c> should run immediately or be deferred
/// until active IME marked-text composition finishes (0 B GC).
/// </summary>
/// <param name="ReloadNow">
/// <c>true</c> when the host should invoke <c>ReloadInputViews()</c> immediately on the active first responder.
/// </param>
/// <param name="DeferUntilCompositionEnds">
/// <c>true</c> when an appearance-only keyboard trait update occurred while <c>MarkedTextRange != null</c>
/// and must be retried once composition completes without aborting uncommitted CJK/dead-key input.
/// </param>
public readonly record struct IosReloadInputViewsDecision(
    bool ReloadNow,
    bool DeferUntilCompositionEnds);

/// <summary>
/// Pure zero-GC appearance-transition policies shared by iOS and Android native text-input overlays
/// so overlay keyboard-appearance deferral, Android layout-param skip logic, and font-weight
/// normalization are unit-testable on desktop CI without mobile workloads (<c>M16d.2</c> / <c>D9b</c>).
/// </summary>
public static class MobileOverlayAppearancePolicy
{
    /// <summary>
    /// Evaluates whether an iOS <c>UITextField</c>/<c>UITextView</c> overlay should call
    /// <c>ReloadInputViews()</c> now or defer until IME composition finishes (0 B GC).
    /// </summary>
    /// <remarks>
    /// Non-appearance keyboard trait changes (e.g., <c>KeyboardType</c>, <c>ReturnKeyType</c>,
    /// <c>SecureTextEntry</c>) reload immediately when focused. Appearance-only changes
    /// (<c>KeyboardAppearance</c>) defer while <paramref name="hasMarkedText"/> is <c>true</c>
    /// so active CJK/dead-key composition is never aborted, and flush as soon as
    /// <paramref name="hasMarkedText"/> becomes <c>false</c> (even when <paramref name="traitsChanged"/>
    /// is <c>false</c> on that later sync).
    /// </remarks>
    public static IosReloadInputViewsDecision EvaluateIosReloadInputViews(
        bool isFirstResponder,
        bool traitsChanged,
        bool nonAppearanceTraitChanged,
        bool hasMarkedText,
        bool previouslyDeferred)
    {
        if (!isFirstResponder)
        {
            return new IosReloadInputViewsDecision(ReloadNow: false, DeferUntilCompositionEnds: false);
        }

        if (nonAppearanceTraitChanged)
        {
            return new IosReloadInputViewsDecision(ReloadNow: true, DeferUntilCompositionEnds: false);
        }

        if (hasMarkedText)
        {
            return new IosReloadInputViewsDecision(
                ReloadNow: false,
                DeferUntilCompositionEnds: traitsChanged || previouslyDeferred);
        }

        return new IosReloadInputViewsDecision(
            ReloadNow: traitsChanged || previouslyDeferred,
            DeferUntilCompositionEnds: false);
    }

    /// <summary>
    /// Returns <c>true</c> when Android <c>EditText</c> <c>FrameLayout.LayoutParams</c> must be
    /// reallocated/reassigned because this is the first layout pass or physical pixel bounds changed (0 B GC).
    /// Returns <c>false</c> on palette-only color switches with identical pixel bounds so Android skips
    /// redundant <c>LayoutParams</c> allocations and measure/layout passes.
    /// </summary>
    public static bool ShouldUpdateAndroidLayoutParams(
        bool hasLayoutOnce,
        int prevLeft,
        int prevTop,
        int prevWidth,
        int prevHeight,
        int nextLeft,
        int nextTop,
        int nextWidth,
        int nextHeight) =>
        !hasLayoutOnce ||
        prevLeft != nextLeft ||
        prevTop != nextTop ||
        prevWidth != nextWidth ||
        prevHeight != nextHeight;

    /// <summary>
    /// Normalizes a CSS/Ravia numeric font weight (<c>0</c> = unspecified/regular <c>400</c>) into
    /// Android's valid <c>[1, 1000]</c> range for <c>Typeface.Create(Typeface, int, bool)</c> (API 28+)
    /// and sets <paramref name="useBoldLegacyFallback"/> when the normalized weight is <c>&gt;= 600</c>
    /// for pre-API-28 <c>TypefaceStyle.Bold</c> fallback (0 B GC).
    /// </summary>
    public static int NormalizeAndroidFontWeight(ushort fontWeight, out bool useBoldLegacyFallback)
    {
        int normalized = fontWeight == 0 ? 400 : Math.Clamp((int)fontWeight, 1, 1000);
        useBoldLegacyFallback = normalized >= 600;
        return normalized;
    }
}
