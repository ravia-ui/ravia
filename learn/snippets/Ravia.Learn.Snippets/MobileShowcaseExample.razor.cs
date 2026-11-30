using Ravia.Bridge;

namespace Ravia.Learn.Snippets;

#region MobileLifecycleAndHaptics
public partial class MobileShowcaseExample
{
    private string _draft = string.Empty;
    private string _status = "Foreground active.";

    private void PulseSuccess()
    {
        bool fired = Bridge.Haptics.Trigger(HapticFeedbackKind.Success);
        _status = fired ? "Haptic impulse delivered." : "Haptics unsupported on this host.";
        StateHasChanged();
    }

    private void HandleInput(in UiEvent e)
    {
        _draft = GetInputText(in e);
        StateHasChanged();
    }

    private void Send()
    {
        _ = Bridge.Haptics.Trigger(HapticFeedbackKind.ImpactLight);
        _status = $"Sent: {_draft}";
        _draft = string.Empty;
        StateHasChanged();
    }

    protected override void OnLifecycleChanged(AppLifecycleState state)
    {
        _status = $"Lifecycle: {state}";
        StateHasChanged();
    }

    protected override void OnMemoryPressure(MemoryPressureLevel level)
    {
        _status = $"Memory pressure: {level}";
        StateHasChanged();
    }
}
#endregion
