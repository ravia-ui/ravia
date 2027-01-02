using Ravia.Host.Android;
using Xunit;

namespace Ravia.Video.Tests;

/// <summary>
/// Unit proofs for F5 (<see cref="AndroidPendingSeekState"/>, linked directly from
/// <c>src/Ravia.Video.Android/AndroidPendingSeekState.cs</c>): preserves pre-prepare seeks until
/// <c>OnPrepared</c>, discards them on source replacement / error / disposal, clamps cleanly,
/// and allocates 0 B GC. Hardware <c>MediaPlayer.SeekTo</c> execution remains device-only.
/// </summary>
public sealed class AndroidVideoSeekStateTests
{
    [Fact]
    public void SeekBeforePrepared_IsPreserved_AndConsumedOnceOnPrepared()
    {
        var state = default(AndroidPendingSeekState);

        Assert.False(state.TryPrepareSeek(disposed: false, hasMediaPlayer: true, prepared: false, 4.25, 0.0, out _, out _));
        Assert.True(state.HasPending);

        Assert.True(state.TryConsumeOnPrepared(durationSeconds: 12.0, out double clamped, out long seekMs));
        Assert.False(state.HasPending);
        Assert.Equal(4.25, clamped);
        Assert.Equal(4250L, seekMs);

        // Consuming a second time is a no-op.
        Assert.False(state.TryConsumeOnPrepared(durationSeconds: 12.0, out _, out _));
    }

    [Fact]
    public void MultipleSeeksBeforePrepared_KeepOnlyTheLatestValidTarget_AndClampToPreparedDuration()
    {
        var state = default(AndroidPendingSeekState);

        Assert.False(state.TryPrepareSeek(false, true, false, 2.0, 0.0, out _, out _));
        Assert.False(state.TryPrepareSeek(false, true, false, 99.0, 0.0, out _, out _));
        // Non-finite seeks must not clobber an existing valid pending seek.
        Assert.False(state.TryPrepareSeek(false, true, false, double.NaN, 0.0, out _, out _));
        Assert.False(state.TryPrepareSeek(false, true, false, double.PositiveInfinity, 0.0, out _, out _));
        Assert.True(state.HasPending);

        Assert.True(state.TryConsumeOnPrepared(durationSeconds: 10.5, out double clamped, out long seekMs));
        Assert.Equal(10.5, clamped);
        Assert.Equal(10_500L, seekMs);
        Assert.False(state.HasPending);
    }

    [Theory]
    [InlineData(-5.0, 12.0, 0.0, 0L)]
    [InlineData(3.3336, 12.0, 3.3336, 3334L)]
    [InlineData(4.5, 0.0, 4.5, 4500L)]
    [InlineData(25.0, 12.0, 12.0, 12_000L)]
    public void PreparedSeek_AppliesImmediately_AndClampsCleanly(
        double requestedSeconds,
        double durationSeconds,
        double expectedSeconds,
        long expectedMs)
    {
        var state = default(AndroidPendingSeekState);

        Assert.True(state.TryPrepareSeek(false, true, prepared: true, requestedSeconds, durationSeconds, out double clamped, out long seekMs));
        Assert.False(state.HasPending);
        Assert.Equal(expectedSeconds, clamped);
        Assert.Equal(expectedMs, seekMs);
    }

    [Fact]
    public void SourceReplacementAndDisposal_DiscardPendingSeek_AndRejectLaterSeeks()
    {
        var state = default(AndroidPendingSeekState);

        // Seek queued while source A is preparing.
        Assert.False(state.TryPrepareSeek(false, true, false, 6.0, 0.0, out _, out _));
        Assert.True(state.HasPending);

        // Source B replaces source A -> ReleasePlayer() calls Clear() -> old seek must NOT reach source B.
        state.Clear();
        Assert.False(state.HasPending);
        Assert.False(state.TryConsumeOnPrepared(durationSeconds: 15.0, out _, out _));

        // Missing MediaPlayer or disposed player ignores seeks.
        Assert.False(state.TryPrepareSeek(disposed: false, hasMediaPlayer: false, prepared: false, 3.0, 0.0, out _, out _));
        Assert.False(state.HasPending);
        Assert.False(state.TryPrepareSeek(disposed: true, hasMediaPlayer: true, prepared: false, 3.0, 0.0, out _, out _));
        Assert.False(state.TryPrepareSeek(disposed: true, hasMediaPlayer: true, prepared: true, 3.0, 10.0, out _, out _));
        Assert.False(state.HasPending);
    }

    [Fact]
    public void HugeFiniteSeek_DoesNotOverflowMilliseconds_AndAllocatesZeroGc()
    {
        var state = default(AndroidPendingSeekState);
        Assert.True(state.TryPrepareSeek(false, true, prepared: true, 1e30, 0.0, out _, out long hugeMs));
        Assert.True(hugeMs > 0);

        long before = GC.GetAllocatedBytesForCurrentThread();
        long sum = 0;
        for (int i = 0; i < 200; i++)
        {
            _ = state.TryPrepareSeek(false, true, prepared: false, i * 0.1, 0.0, out _, out _);
            if (state.TryConsumeOnPrepared(10.0, out _, out long ms))
            {
                sum += ms;
            }

            if (state.TryPrepareSeek(false, true, prepared: true, i * 0.1, 10.0, out _, out long immediateMs))
            {
                sum += immediateMs;
            }

            state.Clear();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(sum > 0);
    }
}
