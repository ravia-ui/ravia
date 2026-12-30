using Android.Content;
using Android.OS;

namespace Ravia.Host.Android;

/// <summary>
/// Lifecycle-scoped <see cref="BroadcastReceiver"/> observing <see cref="PowerManager.ActionPowerSaveModeChanged"/>
/// while the host <see cref="Activity"/> is started (<c>0.0%</c> background idle CPU, zero extra permissions).
/// </summary>
internal sealed class AndroidPowerSaveReceiver : BroadcastReceiver
{
    private Action? _onPowerSaveChanged;
    private int _detached;

    public AndroidPowerSaveReceiver(Action onPowerSaveChanged)
    {
        ArgumentNullException.ThrowIfNull(onPowerSaveChanged);
        _onPowerSaveChanged = onPowerSaveChanged;
    }

    /// <summary>
    /// Detaches the managed callback without disposing the Java <see cref="BroadcastReceiver"/> peer
    /// so any already-queued broadcast dispatch becomes a safe no-op instead of crashing JNI peer resurrection.
    /// </summary>
    public void Detach()
    {
        Volatile.Write(ref _detached, 1);
        _onPowerSaveChanged = null;
    }

    public override void OnReceive(Context? context, Intent? intent)
    {
        _ = context;
        if (Volatile.Read(ref _detached) != 0)
        {
            return;
        }

        if (intent is not null &&
            string.Equals(intent.Action, PowerManager.ActionPowerSaveModeChanged, StringComparison.Ordinal))
        {
            _onPowerSaveChanged?.Invoke();
        }
    }
}
