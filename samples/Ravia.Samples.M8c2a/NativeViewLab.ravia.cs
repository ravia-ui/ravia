namespace Ravia.Samples.M8c2a;

/// <summary>
/// Interactive Tab 6 showcase for <see cref="NativeView{TProps}"/> and <see cref="MacOsNativeControlAdapter"/>
/// demonstrating 0 B steady-state prop diffing, AppKit Field Editor preservation, Popover occlusion fallback,
/// and <see cref="NativeView{TProps}.ViewKey"/> swapping.
/// </summary>
public partial class NativeViewLab
{
    private const string MissingViewKey = "m8c2a.unregistered";

    private static readonly string[] s_titles =
    [
        "Pay $19.99 (AppKit)",
        "Authorize Passkey (AppKit)",
        "Confirm Order (AppKit)",
    ];

    private int _titleIndex;
    private NativeControlProps _props = new(s_titles[0], 42.0, true);
    private bool _hidden;
    private bool _modalOpen;
    private bool _occluded;
    private bool _useUnregisteredKey;
    private int _modalClicks;
    private int _raviaClicks;
    private int _attachCount;
    private int _detachCount;
    private string _raviaNote = string.Empty;

    private string ActiveViewKey => _useUnregisteredKey ? MissingViewKey : MacOsNativeControlAdapter.ViewKey;

    private void ToggleModal()
    {
        _modalOpen = !_modalOpen;
        StateHasChanged();
    }

    private void IncrementModalClicks()
    {
        _modalClicks++;
        StateHasChanged();
    }

    private void CountRavia()
    {
        _raviaClicks++;
        StateHasChanged();
    }

    private void BumpSlider()
    {
        double next = (_props.SliderValue + 15.0) % 105.0;
        _props = _props with { SliderValue = next };
        StateHasChanged();
    }

    private void CycleTitle()
    {
        _titleIndex = (_titleIndex + 1) % s_titles.Length;
        _props = _props with { Title = s_titles[_titleIndex] };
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

    private void ToggleViewKey()
    {
        _useUnregisteredKey = !_useUnregisteredKey;
        StateHasChanged();
    }

    private void HandleOcclusion(bool occluded)
    {
        _occluded = occluded;
        StateHasChanged();
    }

    private void HandleAttached()
    {
        _attachCount++;
        if (_attachCount > 1)
        {
            StateHasChanged();
        }
    }

    private void HandleDetached()
    {
        _detachCount++;
        StateHasChanged();
    }
}
