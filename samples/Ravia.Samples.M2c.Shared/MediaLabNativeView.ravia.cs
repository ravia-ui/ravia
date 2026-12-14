namespace Ravia.Samples.M2c.Shared;

/// <summary>
/// Mobile Media Lab tab exercising <see cref="NativeView{TProps}"/> over
/// <see cref="Ravia.Bridge.NativeHostLayer.InteractiveOverlay"/> with real UIKit <c>UIViewController</c>
/// containment on iOS and Android <c>LinearLayout</c> + lifecycle tracking on Android.
/// </summary>
public partial class MediaLabNativeView
{
    private static readonly string[] s_labels =
    [
        "Pay $19.99",
        "Sign in with Passkey",
        "Verify Identity",
    ];

    private int _labelIndex;
    private NativeShowcaseProps _props = new(s_labels[0], 30, true);
    private bool _hidden;
    private bool _modalOpen;
    private bool _occluded;

    private void ToggleModal()
    {
        _modalOpen = !_modalOpen;
        StateHasChanged();
    }

    private void IncrementProgress()
    {
        int next = (_props.Progress + 10) % 110;
        _props = _props with { Progress = next };
        StateHasChanged();
    }

    private void CycleLabel()
    {
        _labelIndex = (_labelIndex + 1) % s_labels.Length;
        _props = _props with { Label = s_labels[_labelIndex] };
        StateHasChanged();
    }

    private void ToggleEnabled()
    {
        _props = _props with { Enabled = !_props.Enabled };
        StateHasChanged();
    }

    private void ToggleHidden()
    {
        _hidden = !_hidden;
        StateHasChanged();
    }

    private void HandleOcclusion(bool occluded)
    {
        _occluded = occluded;
        StateHasChanged();
    }
}
