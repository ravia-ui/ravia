using Ravia.Host.Android;
using Xunit;

namespace Ravia.Portable.Tests;

/// <summary>
/// Rules that post a frame callback again after Choreographer dropped it, as Samsung's build does for the first frame after
/// the app returns from the background. Linked from <c>Ravia.Host.Android.Core</c>.
/// </summary>
public sealed class AndroidFrameDeliveryWatchTests
{
    private const long Timeout = FrameDeliveryWatch.TimeoutMilliseconds;

    [Fact]
    public void LostCallback_IsPostedAgain_UntilItArrives()
    {
        FrameDeliveryWatch watch = default;
        long now = 1_000;
        long wait = watch.Posted(now);
        Assert.Equal(Timeout, wait);
        foreach (long expected in (long[])[200, 400, 800, 800, 800]) // retries slow down but never stop
        {
            now += wait;
            Assert.True(watch.Check(now, out long next));
            Assert.Equal(0, next);
            wait = watch.Posted(now);
            Assert.Equal(expected, wait);
        }

        watch.Delivered();
        Assert.False(watch.Check(now + wait, out long afterDelivery));
        Assert.Equal(0, afterDelivery);
        Assert.Equal(Timeout, watch.Posted(now + wait)); // the next loss is noticed quickly again
    }

    [Fact]
    public void Idle_KeepsNoCheckRunning()
    {
        FrameDeliveryWatch watch = default;
        _ = watch.Posted(0);
        watch.Delivered();
        Assert.False(watch.Check(Timeout, out long next));
        Assert.Equal(0, next);
        Assert.False(watch.Cancelled());
        Assert.Equal(Timeout, watch.Posted(5_000)); // the next frame starts a new check
    }

    [Fact]
    public void Animation_IsNeverPostedTwice_AndSharesOneCheck()
    {
        FrameDeliveryWatch watch = default;
        long nextCheck = 0;
        int checks = 0;
        for (long now = 0; now < 1_000; now += 8)
        {
            if (nextCheck != 0 && now >= nextCheck)
            {
                Assert.False(watch.Check(now, out long delay));
                nextCheck = delay == 0 ? 0 : now + delay;
                checks++;
            }

            watch.Delivered();
            long posted = watch.Posted(now);
            if (posted != 0)
            {
                Assert.Equal(0, nextCheck);
                nextCheck = now + posted;
            }
        }

        Assert.InRange(checks, 1, 11);
    }

    [Fact]
    public void DelayedCallback_IsNotLostBeforeItIsDue()
    {
        FrameDeliveryWatch watch = default;
        Assert.Equal(400 + Timeout, watch.Posted(0, callbackDelayMilliseconds: 400));
        Assert.False(watch.Check(400, out long next));
        Assert.Equal(Timeout, next);
        Assert.True(watch.Check(400 + Timeout, out _));
    }

    [Fact]
    public void DelayedCallback_ThatReplacesAnEarlierOne_KeepsItsOwnDeadline()
    {
        FrameDeliveryWatch watch = default;
        _ = watch.Posted(0);
        watch.Delivered();
        Assert.Equal(0, watch.Posted(10, callbackDelayMilliseconds: 500));
        Assert.False(watch.Check(Timeout, out long next));
        Assert.Equal(510, next);
    }

    [Fact]
    public void Cancelled_RemovesThePendingCheck_Once()
    {
        FrameDeliveryWatch watch = default;
        Assert.False(watch.Cancelled());
        _ = watch.Posted(0);
        Assert.True(watch.Cancelled());
        Assert.False(watch.Cancelled());
        Assert.False(watch.Check(1_000, out _));
    }

    [Fact]
    public void WarmFrames_AllocateNothing()
    {
        FrameDeliveryWatch watch = default;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1_000; i++)
        {
            _ = watch.Posted(i);
            _ = watch.Check(i, out _);
            watch.Delivered();
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
