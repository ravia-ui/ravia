namespace Ravia.Samples.M1;

/// <summary>
/// Blazor-style <c>.razor.cs</c> code-behind paired with <c>CounterCard.razor</c>,
/// demonstrating zero-GC lifecycle hooks and interactive state invalidation.
/// </summary>
public partial class CounterCard
{
    private int _count;

    /// <summary>Card heading text.</summary>
    [Parameter]
    public string Title { get; set; } = "Interactive Counter";

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        _count = 0;
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        // Invoked once on mount and whenever Title changes (skipped when memoized).
    }

    private void Increment()
    {
        _count++;
        StateHasChanged();
    }

    private void Reset(in UiEvent e)
    {
        _ = e.StableKey;
        _count = 0;
        StateHasChanged();
    }
}
