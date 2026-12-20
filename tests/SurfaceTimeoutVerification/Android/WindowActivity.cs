#if WINDOW_HOST
using Android.Content.PM;
using Ravia.Host;
using Ravia.Host.Android;

namespace Ravia.Verification.Timeout;

/// <summary>Android activity for the timeout verification fixture.</summary>
[Activity(Label = "Timeout verification", Theme = "@android:style/Theme.Material.NoActionBar",
    MainLauncher = true, Exported = true, ConfigurationChanges = ConfigChanges.Orientation |
        ConfigChanges.ScreenSize | ConfigChanges.KeyboardHidden | ConfigChanges.UiMode |
        ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public sealed class WindowActivity : AndroidRaviaActivity
{
    /// <inheritdoc />
    protected override bool EnableNativeHostUnderlay => true;
    /// <inheritdoc />
    protected override IRaviaScene CreateScene() => new ComponentScene<RecoveryRoot>(new RecoveryRoot());
}
#endif
