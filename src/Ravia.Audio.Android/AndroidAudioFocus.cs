using System.Diagnostics.CodeAnalysis;
using Android.Content;
using Android.Media;
using Android.OS;

namespace Ravia.Audio.Android;

/// <summary>
/// Android audio focus as <see cref="IAudioSession"/>: <c>AudioFocusRequest</c> (API 26+) with focus codes mapped by the pure
/// <see cref="AudioFocusCodes"/>, plus an <c>ACTION_AUDIO_BECOMING_NOISY</c> receiver registered only while focus is held
/// (<c>RECEIVER_NOT_EXPORTED</c> on API 33+). Callbacks run on the main looper.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class AndroidAudioFocus : Java.Lang.Object, IAudioSession, AudioManager.IOnAudioFocusChangeListener
{
    // AudioDeviceInfo.TYPE_BLE_HEADSET / TYPE_BLE_SPEAKER (API 31); raw values keep the API-28 floor analyzer-clean.
    private const int TypeBleHeadset = 26;
    private const int TypeBleSpeaker = 27;

    private readonly AndroidAudioService _owner;
    private readonly Context _context;
    private readonly AudioManager? _audioManager;
    private readonly Handler _mainHandler = new(Looper.MainLooper!);
    private AudioFocusRequestClass? _request;
    private NoisyReceiver? _noisy;

    public AndroidAudioFocus(AndroidAudioService owner, Context context)
    {
        _owner = owner;
        _context = context;
        _audioManager = context.GetSystemService(Context.AudioService) as AudioManager;
    }

    public event Action<AudioInterruption>? Interrupted;

    public event Action<AudioRouteChange>? RouteChanged;

    /// <summary>Raw focus change (the service maps it through <see cref="AudioFocusPolicy.OnFocusChange"/> so a permanent loss never resumes).</summary>
    internal event Action<AudioFocusChange>? FocusChanged;

    public AudioSessionCategory Category { get; private set; } = AudioSessionCategory.SoloAmbient;

    public bool IsActive { get; private set; }

    /// <summary><c>true</c> when focus was requested implicitly by a player (abandoned when playback idles).</summary>
    public bool IsAutoActivated { get; private set; }

    public AudioOutputPort CurrentOutput => MapOutput(_audioManager);

    public ValueTask<bool> ActivateAsync(AudioSessionCategory category, AudioSessionOptions options = AudioSessionOptions.None, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        bool ok = Request(category, options);
        IsAutoActivated = false;
        return ValueTask.FromResult(ok);
    }

    /// <summary>Player-initiated focus request (<see cref="AndroidAudioOptions.AutoRequestFocus"/>).</summary>
    public bool ActivateForPlayback()
    {
        bool ok = Request(AudioSessionCategory.Playback, AudioSessionOptions.None);
        IsAutoActivated = ok;
        return ok;
    }

    public void Deactivate()
    {
        if (_request is not null && _audioManager is not null)
        {
            _ = _audioManager.AbandonAudioFocusRequest(_request);
        }

        _request = null;
        IsActive = false;
        IsAutoActivated = false;
        UnregisterNoisy();
    }

    public void OnAudioFocusChange(AudioFocus focusChange)
    {
        try
        {
            AudioFocusChange change = AudioFocusCodes.Map((int)focusChange);
            if (change == AudioFocusChange.Loss)
            {
                // Permanent loss: the focus is gone; stop listening for "noisy" until the next activation.
                IsActive = false;
                UnregisterNoisy();
            }

            FocusChanged?.Invoke(change);
            if (AudioFocusCodes.TryToInterruption(change, out AudioInterruption interruption))
            {
                Interrupted?.Invoke(interruption);
            }

            _owner.MainThread.RequestFrame();
        }
        catch (System.Exception)
        {
            // A managed exception escaping a Java callback aborts the process; app handlers run inside this one.
        }
    }

    internal void OnBecomingNoisy()
    {
        RouteChanged?.Invoke(new AudioRouteChange(AudioRouteChangeReason.OldDeviceUnavailable, MapOutput(_audioManager)));
        _owner.MainThread.RequestFrame();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Deactivate();
            _mainHandler.Dispose();
        }

        base.Dispose(disposing);
    }

    private bool Request(AudioSessionCategory category, AudioSessionOptions options)
    {
        if (_audioManager is null)
        {
            return false;
        }

        AudioFocus gain = category == AudioSessionCategory.Ambient || (options & AudioSessionOptions.DuckOthers) != 0
            ? AudioFocus.GainTransientMayDuck
            : AudioFocus.Gain;
        AudioUsageKind usage = category is AudioSessionCategory.PlayAndRecord or AudioSessionCategory.Record
            ? AudioUsageKind.VoiceCommunication
            : AudioUsageKind.Media;
        using AudioAttributes attributes = new AudioAttributes.Builder()
            .SetUsage(usage)!
            .SetContentType(AudioContentType.Music)!
            .Build()!;
        if (_request is not null)
        {
            _ = _audioManager.AbandonAudioFocusRequest(_request);
        }

        _request = new AudioFocusRequestClass.Builder(gain)
            .SetAudioAttributes(attributes)!
            .SetOnAudioFocusChangeListener(this, _mainHandler)!
            .Build()!;
        bool granted = _audioManager.RequestAudioFocus(_request) == AudioFocusRequest.Granted;
        if (granted)
        {
            Category = category;
            IsActive = true;
            RegisterNoisy();
        }

        return granted;
    }

    private void RegisterNoisy()
    {
        if (_noisy is not null)
        {
            return;
        }

        _noisy = new NoisyReceiver(this);
        using var filter = new IntentFilter(AudioManager.ActionAudioBecomingNoisy);
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            _ = _context.RegisterReceiver(_noisy, filter, ReceiverFlags.NotExported);
        }
        else
        {
            _ = _context.RegisterReceiver(_noisy, filter);
        }
    }

    private void UnregisterNoisy()
    {
        if (_noisy is null)
        {
            return;
        }

        _context.UnregisterReceiver(_noisy);
        _noisy.Dispose();
        _noisy = null;
    }

    private static AudioOutputPort MapOutput(AudioManager? manager)
    {
        AudioDeviceInfo[]? devices = manager?.GetDevices(GetDevicesTargets.Outputs);
        if (devices is null)
        {
            return AudioOutputPort.Unknown;
        }

        AudioOutputPort best = AudioOutputPort.Unknown;
        foreach (AudioDeviceInfo device in devices)
        {
            AudioOutputPort port = device.Type switch
            {
                AudioDeviceType.BluetoothA2dp or AudioDeviceType.BluetoothSco => AudioOutputPort.Bluetooth,
                (AudioDeviceType)TypeBleHeadset or (AudioDeviceType)TypeBleSpeaker => AudioOutputPort.Bluetooth,
                AudioDeviceType.WiredHeadphones or AudioDeviceType.WiredHeadset or AudioDeviceType.UsbHeadset => AudioOutputPort.Headphones,
                AudioDeviceType.UsbDevice or AudioDeviceType.UsbAccessory => AudioOutputPort.Usb,
                AudioDeviceType.Hdmi => AudioOutputPort.Hdmi,
                AudioDeviceType.BuiltinEarpiece => AudioOutputPort.BuiltInReceiver,
                AudioDeviceType.BuiltinSpeaker => AudioOutputPort.BuiltInSpeaker,
                _ => AudioOutputPort.Unknown,
            };

            // Routing priority: external outputs win over the built-in speaker/receiver.
            if (Rank(port) > Rank(best))
            {
                best = port;
            }
        }

        return best;
    }

    private static int Rank(AudioOutputPort port) => port switch
    {
        AudioOutputPort.Bluetooth => 5,
        AudioOutputPort.Headphones => 4,
        AudioOutputPort.Usb => 3,
        AudioOutputPort.Hdmi => 2,
        AudioOutputPort.BuiltInSpeaker => 1,
        _ => 0,
    };

    private sealed class NoisyReceiver(AndroidAudioFocus owner) : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent)
        {
            try
            {
                if (intent?.Action == AudioManager.ActionAudioBecomingNoisy)
                {
                    owner.OnBecomingNoisy();
                }
            }
            catch (System.Exception)
            {
                // A managed exception escaping a Java callback aborts the process; app handlers run inside this one.
            }
        }
    }
}
