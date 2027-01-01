using Ravia.Audio;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneDW3aAudioTests</c> cases, used by more than one suite.</summary>
internal static class LaneDW3aAudioTestsSupport
{
    internal sealed class CountingSink : IAudioCaptureSink
    {
        public int LastBytes { get; private set; }

        public AudioBufferInfo LastInfo { get; private set; }

        public void OnBuffer(ReadOnlySpan<byte> interleavedPcm, in AudioBufferInfo info)
        {
            LastBytes = interleavedPcm.Length;
            LastInfo = info;
        }
    }
}
