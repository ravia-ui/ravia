using Ravia;

namespace StyledConsumerApp;

public sealed partial class MainView : RaviaComponent
{
    public const string LocalLabel = "Packed local";

    private int _clicks;

    public int Clicks => _clicks;

    private void Increment()
    {
        _clicks++;
        StateHasChanged();
    }
}
