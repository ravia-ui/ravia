namespace Ravia.Rendering.Tests.Components;

public partial class TestCodeBehind : IDisposable
{
    private int _localCount;

    [Parameter]
    public string Heading { get; set; } = "Default";

    public int InitializedCount { get; private set; }

    public int ParametersSetCount { get; private set; }

    public int UnmountCount { get; private set; }

    public int DisposeCount { get; private set; }

    public List<string> LifecycleLog { get; } = [];

    public bool CallStateHasChangedInInit { get; set; }

    public string? HeadingSeenInInit { get; private set; }

    protected override void OnInitialized()
    {
        InitializedCount++;
        HeadingSeenInInit = Heading;
        LifecycleLog.Add("OnInitialized");
        if (CallStateHasChangedInInit)
        {
            StateHasChanged();
        }
    }

    protected override void OnParametersSet()
    {
        ParametersSetCount++;
        LifecycleLog.Add("OnParametersSet");
    }

    public override void OnUnmount()
    {
        UnmountCount++;
        LifecycleLog.Add("OnUnmount");
    }

    public void Dispose()
    {
        DisposeCount++;
        LifecycleLog.Add("Dispose");
    }

    public void BumpExternally()
    {
        _localCount++;
        StateHasChanged();
    }

    private void Increment()
    {
        _localCount++;
        StateHasChanged();
    }
}
