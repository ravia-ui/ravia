#if EMBEDDED
using Android.Content.PM;
using Ravia.Host;
using Panel = Ravia.Host.Android.RaviaView;

namespace Ravia.Verification.Timeout;

/// <summary>Android activity for the timeout verification fixture.</summary>
[Activity(Label = "Timeout verification", Theme = "@android:style/Theme.Material.NoActionBar",
    MainLauncher = true, Exported = true, ConfigurationChanges = ConfigChanges.Orientation |
        ConfigChanges.ScreenSize | ConfigChanges.KeyboardHidden | ConfigChanges.UiMode |
        ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public sealed class EmbeddedActivity : Activity
{
    private FrameLayout? _container;
    private Panel? _panel;

    /// <inheritdoc />
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _container = new FrameLayout(this);
        _panel = Panel.Create<RecoveryRoot>(this, options: new RaviaViewOptions(EnableNativeHostUnderlay: true));
        _container.AddView(_panel, -1, -1);
        SetContentView(_container);
    }

    /// <inheritdoc />
    protected override void OnStop()
    {
        _panel?.Pause();
        base.OnStop();
    }

    /// <inheritdoc />
    protected override void OnStart()
    {
        base.OnStart();
        _panel?.Resume();
    }

    internal void Reattach()
    {
        if (_container is null || _panel is null) return;
        _container.RemoveView(_panel);
        _container.AddView(_panel, -1, -1);
    }

    /// <inheritdoc />
    protected override void OnDestroy()
    {
        _container?.RemoveView(_panel);
        _panel?.Dispose();
        _panel = null;
        _container?.Dispose();
        _container = null;
        base.OnDestroy();
    }
}
#endif
