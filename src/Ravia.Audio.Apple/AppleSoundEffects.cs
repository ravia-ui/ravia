using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Ravia.Audio.Apple;

/// <summary>
/// <c>AVAudioEngine</c> sound effects (Swift <c>RaviaSoundEffectsEngine</c>): a pool of player → varispeed voices, clips decoded
/// once to the engine format, lazy engine start on the first play and a one-shot stop 2 s after the last voice (0% idle CPU).
/// <see cref="Play"/> is a single blittable native call (0 B).
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class AppleSoundEffects : ISoundEffects, IDisposable
{
    private readonly AppleAudioService _owner;
    private ulong _handle;

    public AppleSoundEffects(AppleAudioService owner) => _owner = owner;

    public int MaxPolyphony => Math.Clamp(_owner.Options.MaxPolyphony, 1, 32);

    public int ActiveVoices => _handle == 0 ? 0 : AppleAudioNativeMethods.SfxActiveVoices(_handle);

    /// <summary><c>true</c> while the SFX <c>AVAudioEngine</c> runs (diagnostics: idle-stop verification).</summary>
    public bool IsEngineRunning => _handle != 0 && AppleAudioNativeMethods.SfxIsEngineRunning(_handle) != 0;

    public async ValueTask<SoundEffectLoadResult> LoadAsync(AudioClipSource source, CancellationToken ct = default)
    {
        if (source.Validate() != SoundEffectLoadStatus.Loaded || !source.TryGetLocalPath(out string path))
        {
            return new SoundEffectLoadResult(SoundEffectLoadStatus.NotFound, SoundEffectId.None);
        }

        _owner.MainThread.CaptureCurrentContext();
        ulong handle = EnsureEngine();
        byte[] utf8 = Encoding.UTF8.GetBytes(path);

        // Decoding can take tens of milliseconds: keep it off the UI thread.
        int result = await Task.Run(() => Load(handle, utf8), ct).ConfigureAwait(true);
        return result > 0
            ? new SoundEffectLoadResult(SoundEffectLoadStatus.Loaded, new SoundEffectId(result))
            : new SoundEffectLoadResult(AppleAudioNativeMethods.MapLoadError(result), SoundEffectId.None);
    }

    public bool Play(SoundEffectId id, float volume = 1f, float rate = 1f)
    {
        ulong handle = _handle;
        if (handle == 0 || !id.IsValid)
        {
            return false;
        }

        int steal = _owner.Options.VoicePolicy == SoundEffectVoicePolicy.StealOldest ? 1 : 0;
        return AppleAudioNativeMethods.SfxPlay(handle, id.Value, volume, rate, steal) != 0;
    }

    public void StopAll()
    {
        if (_handle != 0)
        {
            AppleAudioNativeMethods.SfxStopAll(_handle);
        }
    }

    public void Unload(SoundEffectId id)
    {
        if (_handle != 0 && id.IsValid)
        {
            AppleAudioNativeMethods.SfxUnload(_handle, id.Value);
        }
    }

    public void Dispose()
    {
        ulong handle = _handle;
        _handle = 0;
        if (handle != 0)
        {
            AppleAudioNativeMethods.SfxDestroy(handle);
        }
    }

    private static unsafe int Load(ulong handle, byte[] utf8)
    {
        fixed (byte* p = utf8)
        {
            return AppleAudioNativeMethods.SfxLoad(handle, p, utf8.Length);
        }
    }

    private ulong EnsureEngine()
    {
        if (_handle == 0)
        {
            int idleMs = (int)Math.Clamp(_owner.Options.SoundEffectIdleTimeout.TotalMilliseconds, 100, 60_000);
            _handle = AppleAudioNativeMethods.SfxCreate(MaxPolyphony, idleMs);
        }

        return _handle;
    }
}
