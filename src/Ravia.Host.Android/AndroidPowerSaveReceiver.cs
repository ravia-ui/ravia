using Android.Content;
using Android.OS;

namespace Ravia.Host.Android;

/// <summary>
/// Lifecycle-scoped <see cref="BroadcastReceiver"/> observing <see cref="PowerManager.ActionPowerSaveModeChanged"/>
/// while the host <see cref="Activity"/> is started (<c>0.0%</c> background idle CPU, zero extra permissions).
/// </summary>
internal sealed class AndroidPowerSaveReceiver : BroadcastReceiver
{
    private readonly Action _onPowerSaveChanged;

    public AndroidPowerSaveReceiver(Action onPowerSaveChanged)
    {
        ArgumentNullException.ThrowIfNull(onPowerSaveChanged);
        _onPowerSaveChanged = onPowerSaveChanged;
    }

    public override void OnReceive(Context? context, Intent? intent)
    {
        _ = context;
        if (intent is not null &&
            string.Equals(intent.Action, PowerManager.ActionPowerSaveModeChanged, StringComparison.Ordinal))
        {
            _onPowerSaveChanged();
        }
    }
}
