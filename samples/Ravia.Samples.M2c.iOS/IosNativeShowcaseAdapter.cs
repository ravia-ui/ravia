using Ravia.Host.iOS;
using Ravia.Samples.M2c.Shared;

namespace Ravia.Samples.M2c.iOS;

/// <summary>
/// Live iOS UIKit <see cref="UIViewController"/> showcase adapter hosted via
/// <see cref="IosNativeViewAdapter{TProps}"/> (<c>UILabel</c> + <c>UISlider</c> + <c>UIButton</c>),
/// exercising full UIKit child view-controller containment and demand-driven <c>NotifyStateChanged()</c>.
/// </summary>
public sealed class IosNativeShowcaseAdapter : IosNativeViewAdapter<NativeShowcaseProps>
{
    private UIViewController? _controller;
    private UILabel? _statusLabel;
    private UISlider? _slider;
    private UIButton? _button;
    private int _taps;

    /// <inheritdoc />
    protected override IosNativeViewContent CreateIosContent()
    {
        var vc = new UIViewController();
        UIView root = vc.View!;
        root.BackgroundColor = UIColor.SecondarySystemBackground;

        var label = new UILabel
        {
            Text = "iOS UIViewController Overlay",
            TextColor = UIColor.Label,
            Lines = 0,
            TranslatesAutoresizingMaskIntoConstraints = false,
        };
        if (UIFont.BoldSystemFontOfSize(16f) is { } font)
        {
            label.Font = font;
        }

        var slider = new UISlider
        {
            MinValue = 0f,
            MaxValue = 100f,
            Value = 30f,
            TranslatesAutoresizingMaskIntoConstraints = false,
        };
        slider.ValueChanged += OnSliderChanged;

        var button = UIButton.FromType(UIButtonType.System);
        button.SetTitle("Native UIButton", UIControlState.Normal);
        button.TranslatesAutoresizingMaskIntoConstraints = false;
        button.TouchUpInside += OnButtonTapped;

        var stack = new UIStackView([label, slider, button])
        {
            Axis = UILayoutConstraintAxis.Vertical,
            Spacing = 12,
            Distribution = UIStackViewDistribution.Fill,
            TranslatesAutoresizingMaskIntoConstraints = false,
        };

        root.AddSubview(stack);
        NSLayoutConstraint.ActivateConstraints(
        [
            stack.LeadingAnchor.ConstraintEqualTo(root.LeadingAnchor, 16),
            stack.TrailingAnchor.ConstraintEqualTo(root.TrailingAnchor, -16),
            stack.TopAnchor.ConstraintEqualTo(root.TopAnchor, 16),
        ]);

        _controller = vc;
        _statusLabel = label;
        _slider = slider;
        _button = button;
        return IosNativeViewContent.FromViewController(vc);
    }

    /// <inheritdoc />
    protected override void OnPropsUpdated(in NativeShowcaseProps previous, in NativeShowcaseProps next, bool isInitial)
    {
        if (_statusLabel is not null && (isInitial || previous != next))
        {
            _statusLabel.Text = $"{next.Label} · progress={next.Progress}% · taps={_taps}";
        }

        if (_slider is not null && (isInitial || previous.Progress != next.Progress))
        {
            _slider.Value = next.Progress;
        }

        if (_slider is not null && (isInitial || previous.Enabled != next.Enabled))
        {
            _slider.Enabled = next.Enabled;
        }

        if (_button is not null && (isInitial || !string.Equals(previous.Label, next.Label, StringComparison.Ordinal)))
        {
            _button.SetTitle(next.Label, UIControlState.Normal);
        }

        if (_button is not null && (isInitial || previous.Enabled != next.Enabled))
        {
            _button.Enabled = next.Enabled;
        }
    }

    /// <inheritdoc />
    protected override void DisposeNativeView()
    {
        if (_slider is not null)
        {
            _slider.ValueChanged -= OnSliderChanged;
            _slider.Dispose();
            _slider = null;
        }

        if (_button is not null)
        {
            _button.TouchUpInside -= OnButtonTapped;
            _button.Dispose();
            _button = null;
        }

        _statusLabel?.Dispose();
        _statusLabel = null;
        _controller?.Dispose();
        _controller = null;
    }

    private void OnSliderChanged(object? sender, EventArgs e)
    {
        if (_statusLabel is not null && _slider is not null)
        {
            _statusLabel.Text = $"Slider={_slider.Value:F0}% · taps={_taps}";
        }

        NotifyStateChanged();
    }

    private void OnButtonTapped(object? sender, EventArgs e)
    {
        _taps++;
        if (_statusLabel is not null)
        {
            _statusLabel.Text = $"Native UIButton tapped ({_taps})";
        }

        NotifyStateChanged();
    }
}
