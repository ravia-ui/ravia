namespace Ravia.Audio;

/// <summary>
/// Pure decoded-size check for sound-effect clips. Android <c>SoundPool</c> silently truncates clips whose decoded 16-bit PCM
/// exceeds ~1 MiB, so the Android adapter fails fast with <see cref="SoundEffectLoadStatus.TooLarge"/> instead
/// (e.g. 6 s of 48 kHz stereo = 1,152,000 bytes). Use the streaming player for longer sounds.
/// </summary>
public static class SoundClipBudget
{
    /// <summary>Default decoded budget: 1 MiB of 16-bit PCM.</summary>
    public const long DefaultBudgetBytes = 1024 * 1024;

    /// <summary>Estimated decoded 16-bit PCM size: duration × rate × channels × 2.</summary>
    public static long EstimateDecodedBytes(long durationMicroseconds, int sampleRate, int channels)
    {
        if (durationMicroseconds <= 0 || sampleRate <= 0 || channels <= 0)
        {
            return 0;
        }

        return (long)Math.Ceiling(durationMicroseconds / 1_000_000.0 * sampleRate) * channels * 2;
    }

    /// <summary><c>true</c> when the clip fits <paramref name="budgetBytes"/> (unknown formats — zero values — are allowed).</summary>
    public static bool Fits(long durationMicroseconds, int sampleRate, int channels, long budgetBytes = DefaultBudgetBytes) =>
        EstimateDecodedBytes(durationMicroseconds, sampleRate, channels) <= budgetBytes;
}
