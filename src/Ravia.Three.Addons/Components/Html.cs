using Ravia.Three.Components;

namespace Ravia.Three.Addons.Components;

/// <summary>
/// Shows Ravia content at a point of the 3D scene (drei <c>&lt;Html center&gt;</c>): the content is centred on the projected
/// <see cref="Object3DElement.Position"/> of its parent object and follows it one UI frame behind the 3D image. It is drawn
/// over the 3D view and hidden behind the camera and outside the view.
/// </summary>
/// <remarks>
/// A canvas shows at most 64 labels. Hidden labels keep their state. Style scopes around the label apply to its content;
/// cascading values provided inside the canvas do not reach it.
/// </remarks>
public sealed class Html : Object3DElement
{
    private readonly Object3D _anchor = new();
    private int _slot = -1;
    private uint _sequence;
    private uint _epoch;

    /// <summary>
    /// Hides the label while an opaque mesh is between it and the camera (drei <c>occlude</c>). The mesh the label belongs to
    /// never hides it. At most 8 labels of a canvas use this; the others are always shown.
    /// </summary>
    [Parameter]
    public bool Occlude { get; set; }

    /// <summary>
    /// Scales the content with its distance from the camera (drei <c>distanceFactor</c>); <see langword="null"/> keeps its size.
    /// It must be finite and greater than zero.
    /// </summary>
    [Parameter]
    public float? DistanceFactor { get; set; }

    /// <summary>
    /// Whether the content takes clicks, touches and focus. By default they pass through to the 3D view, and buttons in the
    /// content do nothing.
    /// </summary>
    [Parameter]
    public bool Interactive { get; set; }

    /// <summary>Test id of the box around the content.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <inheritdoc />
    protected override Object3D? Target => _anchor;

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        bool changed = base.ApplyCascadingParameters(ref b);

        // Changes with every canvas render, so a label in a memoized component registers again each time.
        _ = b.TryReadCascadingValue(name: null, out OverlayEpoch epoch);
        _epoch = epoch.Value;
        return changed;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        if (State is not { IsDisposed: false } state) return;
        if (!ChildContent.HasValue)
        {
            Unregister(state);
            return;
        }

        _slot = state.EnsureOverlay().SetHtml(_slot, ref _sequence, _anchor, ChildContent, b.CaptureStyleScopeChain(), _epoch,
            DistanceFactor, Occlude, Interactive, TestId);
    }

    /// <inheritdoc />
    private protected override void OnStateChanging(ThreeState? previous, ThreeState? next)
    {
        base.OnStateChanging(previous, next);
        Unregister(previous);
    }

    private void Unregister(ThreeState? state)
    {
        state?.Overlay?.RemoveHtml(_slot, _sequence);
        _slot = -1;
        _sequence = 0;
    }
}
