using Android.Content;
using Android.Views;
using Ravia.Host.Android;
using Ravia.Samples.M2c.Shared;

namespace Ravia.Samples.M2c.Android;

/// <summary>
/// Live Android <see cref="LinearLayout"/> showcase adapter hosted via
/// <see cref="AndroidNativeViewAdapter{TProps}"/> (<see cref="TextView"/> + <see cref="SeekBar"/> +
/// <see cref="Button"/>), tracking Activity/overlay lifecycle transitions with zero AndroidX dependencies.
/// </summary>
public sealed class AndroidNativeShowcaseAdapter(IAndroidHostHooks? hooks)
    : AndroidNativeViewAdapter<NativeShowcaseProps>(hooks)
{
    private LinearLayout? _layout;
    private TextView? _label;
    private SeekBar? _seekBar;
    private Button? _button;
    private int _taps;
    private int _lifecycleEventCount;
    private AndroidNativeViewLifecycleEvent _lastLifecycleEvent;

    /// <summary>Total deduplicated lifecycle transitions observed by this adapter.</summary>
    public int LifecycleEventCount => _lifecycleEventCount;

    /// <inheritdoc />
    protected override View CreateAndroidView(Context context)
    {
        var layout = new LinearLayout(context)
        {
            Orientation = global::Android.Widget.Orientation.Vertical,
        };
        layout.SetPadding(32, 32, 32, 32);

        var label = new TextView(context)
        {
            Text = "Android LinearLayout Overlay",
            TextSize = 15f,
        };

        var seekBar = new SeekBar(context)
        {
            Max = 100,
            Progress = 30,
        };
        seekBar.ProgressChanged += OnSeekBarProgressChanged;

        var button = new Button(context)
        {
            Text = "Native Android Button",
        };
        button.Click += OnButtonClick;

        layout.AddView(label);
        layout.AddView(seekBar);
        layout.AddView(button);

        _layout = layout;
        _label = label;
        _seekBar = seekBar;
        _button = button;
        return layout;
    }

    /// <inheritdoc />
    protected override void OnPropsUpdated(in NativeShowcaseProps previous, in NativeShowcaseProps next, bool isInitial)
    {
        if (_label is not null && (isInitial || previous != next))
        {
            _label.Text = $"{next.Label} · progress={next.Progress}% · taps={_taps} · lifecycle={_lastLifecycleEvent} ({_lifecycleEventCount})";
        }

        if (_seekBar is not null && (isInitial || previous.Progress != next.Progress))
        {
            _seekBar.Progress = Math.Clamp(next.Progress, 0, 100);
        }

        if (_seekBar is not null && (isInitial || previous.Enabled != next.Enabled))
        {
            _seekBar.Enabled = next.Enabled;
        }

        if (_button is not null && (isInitial || !string.Equals(previous.Label, next.Label, StringComparison.Ordinal)))
        {
            _button.Text = next.Label;
        }

        if (_button is not null && (isInitial || previous.Enabled != next.Enabled))
        {
            _button.Enabled = next.Enabled;
        }
    }

    /// <inheritdoc />
    protected override void OnAndroidLifecycleEvent(AndroidNativeViewLifecycleEvent evt)
    {
        _lifecycleEventCount++;
        _lastLifecycleEvent = evt;
        if (_label is not null && evt != AndroidNativeViewLifecycleEvent.Destroyed)
        {
            _label.Text = $"Lifecycle={evt} (#{_lifecycleEventCount}) · taps={_taps}";
        }
    }

    /// <inheritdoc />
    protected override void DisposeNativeView()
    {
        if (_seekBar is not null)
        {
            _seekBar.ProgressChanged -= OnSeekBarProgressChanged;
            _seekBar.Dispose();
            _seekBar = null;
        }

        if (_button is not null)
        {
            _button.Click -= OnButtonClick;
            _button.Dispose();
            _button = null;
        }

        _label?.Dispose();
        _label = null;
        _layout?.Dispose();
        _layout = null;
    }

    private void OnSeekBarProgressChanged(object? sender, SeekBar.ProgressChangedEventArgs e)
    {
        if (!e.FromUser)
        {
            return;
        }

        if (_label is not null)
        {
            _label.Text = $"SeekBar={e.Progress}% · taps={_taps} · lifecycle={_lastLifecycleEvent}";
        }

        NotifyStateChanged();
    }

    private void OnButtonClick(object? sender, EventArgs e)
    {
        _taps++;
        if (_label is not null)
        {
            _label.Text = $"Native Android Button tapped ({_taps}) · lifecycle={_lastLifecycleEvent}";
        }

        NotifyStateChanged();
    }
}
