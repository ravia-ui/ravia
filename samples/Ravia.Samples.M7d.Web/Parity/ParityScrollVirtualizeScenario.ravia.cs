namespace Ravia.Samples.M7d.Web.Parity;

/// <summary>Scenario 4 (<c>scroll-virtualize</c>): vertical/horizontal <c>&lt;ScrollView&gt;</c> and 100-item <c>&lt;Virtualize&gt;</c>.</summary>
public sealed partial class ParityScrollVirtualizeScenario : IParityScenarioComponent
{
    private readonly record struct ParityListItem(int Id, string Label);

    private static readonly ParityListItem[] s_items = BuildItems();

    private readonly ParityListItem[] _items = s_items;
    private int _ensureVisibleIndex = -1;
    private int _ensureVisibleKey;

    private void JumpToMiddle()
    {
        _ensureVisibleIndex = 40;
        _ensureVisibleKey++;
        StateHasChanged();
    }

    /// <inheritdoc />
    public string GetParityStateSummary() => $"ensureIdx={_ensureVisibleIndex};jumps={_ensureVisibleKey}";

    private static ParityListItem[] BuildItems()
    {
        var list = new ParityListItem[100];
        for (int i = 0; i < list.Length; i++)
        {
            list[i] = new ParityListItem(i, $"Virtual Row #{i + 1}");
        }

        return list;
    }
}
