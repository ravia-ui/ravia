using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia.Audio.Apple;

/// <summary>
/// iOS <c>AVAudioSession</c> (category + activation, interruption / route-change / media-services-reset notifications on the
/// main queue). On macOS there is no audio session: activation succeeds as a no-op and no notifications are raised.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed unsafe class AppleAudioSession : IAudioSession, IDisposable
{
    private readonly AudioMainThread _main;
    private GCHandle _self;
    private AudioSessionCategory _category = AudioSessionCategory.SoloAmbient;

    public AppleAudioSession(AudioMainThread main)
    {
        _main = main;
        _self = GCHandle.Alloc(this);
        AppleAudioNativeMethods.SessionSetObserver(
            (nint)(delegate* unmanaged[Cdecl]<nint, int, int, int, int, void>)&OnSessionEvent,
            GCHandle.ToIntPtr(_self));
    }

    public event Action<AudioInterruption>? Interrupted;

    public event Action<AudioRouteChange>? RouteChanged;

    public AudioSessionCategory Category => IsActive ? _category : (AudioSessionCategory)AppleAudioNativeMethods.SessionCategory();

    public bool IsActive { get; private set; }

    public AudioOutputPort CurrentOutput => (AudioOutputPort)AppleAudioNativeMethods.SessionCurrentOutput();

    public ValueTask<bool> ActivateAsync(AudioSessionCategory category, AudioSessionOptions options = AudioSessionOptions.None, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        bool ok = AppleAudioNativeMethods.SessionActivate((int)category, (int)options) != 0;
        if (ok)
        {
            _category = category;
            IsActive = true;
        }

        return ValueTask.FromResult(ok);
    }

    public void Deactivate()
    {
        if (IsActive)
        {
            IsActive = false;
            _ = AppleAudioNativeMethods.SessionDeactivate();
        }
    }

    public void Dispose()
    {
        AppleAudioNativeMethods.SessionSetObserver(0, 0);
        if (_self.IsAllocated)
        {
            _self.Free();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnSessionEvent(nint userData, int kind, int a, int b, int c)
    {
        try
        {
            if (userData == 0 || GCHandle.FromIntPtr(userData).Target is not AppleAudioSession self)
            {
                return;
            }

            switch (kind)
            {
                case 0:
                    var interruption = new AudioInterruption(
                        a == 0 ? AudioInterruptionKind.Began : AudioInterruptionKind.Ended,
                        ShouldResume: b != 0,
                        WasSuspended: c != 0);
                    self.Interrupted?.Invoke(interruption);
                    break;
                case 1:
                    self.RouteChanged?.Invoke(new AudioRouteChange((AudioRouteChangeReason)a, (AudioOutputPort)b));
                    break;
                case 2:
                    // Media services were reset: the OS dropped the session; the Swift engines rebuild themselves.
                    self.IsActive = false;
                    self.RouteChanged?.Invoke(new AudioRouteChange(AudioRouteChangeReason.ConfigurationChange, AudioOutputPort.Unknown));
                    break;
            }

            self._main.RequestFrame();
        }
        catch
        {
            // Never unwind managed exceptions across the C ABI boundary (app handlers run inside this callback).
        }
    }
}
