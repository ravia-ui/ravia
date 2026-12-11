namespace Ravia.Learn.Snippets;

#region LaneBW2GenericsAndRtl
/// <summary>
/// Compile-checked runtime snippets for Lane B2 (<c>M7b.2</c>): generic <c>@inherits</c> base classes,
/// zero-boxing <see cref="RaviaParameterComparer"/> diffing, 2/3-arg <see cref="ValueTuple"/>
/// <see cref="FrameBuilder.BindKeyedEvent{TArg}"/> bindings, and logical RTL / per-side border
/// <see cref="StyleOverride"/> + <see cref="NodeLayoutPatch"/> composition.
/// </summary>
public abstract class LaneBW2SelectableBase<TItem> : RaviaComponent
    where TItem : IEquatable<TItem>
{
    /// <summary>Selected item value.</summary>
    [Parameter]
    public TItem? Selected { get; set; }

    /// <summary>Distinguishes unset value-type selections from <c>default(TItem)</c> without boxing.</summary>
    [Parameter]
    public bool HasSelection { get; set; } = true;

    /// <summary>Selection change callback.</summary>
    [Parameter]
    public RaviaCallback<TItem> SelectedChanged { get; set; }

    /// <summary>Zero-boxing equality check specialized per value type under NativeAOT.</summary>
    protected bool IsItemSelected(TItem candidate) =>
        HasSelection && EqualityComparer<TItem>.Default.Equals(Selected, candidate);
}

/// <summary>Helper snippets verifying Lane B2 runtime APIs stay compile-checked and AOT-clean.</summary>
public static class LaneBW2RuntimeSnippets
{
    private static readonly KeyedEventThunk<(int, int, int)> s_gridClick = static (_, _, in _) => { };

    /// <summary>Builds a logical RTL-aware <see cref="StyleOverride"/> with per-side border and physical text alignment.</summary>
    public static StyleOverride CreateRtlCardOverride(bool isRtl) =>
        StyleOverride.Empty
            .WithTextDirection(isRtl ? TextDirection.Rtl : TextDirection.Ltr)
            .WithBorderStart(4f, isRtl)
            .WithBorderBottom(2f)
            .WithTextAlign(TextAlign.Start, physical: false);

    /// <summary>Demonstrates zero-GC 3-argument <see cref="ValueTuple{T1, T2, T3}"/> keyed event binding.</summary>
    public static void BindMatrixCell(scoped ref FrameBuilder b, ComponentId ownerId, uint stableKey, int section, int row, int col) =>
        b.BindKeyedEvent(ownerId, stableKey, 1, UiEventKind.Click, new ValueTuple<int, int, int>(section, row, col), s_gridClick);
}
#endregion
