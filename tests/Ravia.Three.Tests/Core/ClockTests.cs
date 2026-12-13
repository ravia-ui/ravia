// Ported from three.js r186 (test/unit/src/core/Clock.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// The mocked performance.now() is the internal Clock(autoStart, now) test seam. Instancing is folded into the
// Ravia additions (defaults). Timer tests below are written from src/core/Timer.js (three.js has no Timer suite).

using Xunit;

namespace Ravia.Three.Tests.Core;

public sealed class ClockTests
{
    private sealed class MockPerformance
    {
        public double DeltaTime { get; private set; }

        public void Next(double delta) => DeltaTime += delta;

        public double Now() => DeltaTime;
    }

    [Fact]
    public void ClockWithPerformance()
    {
        var performance = new MockPerformance();
        var clock = new Clock(false, performance.Now);

        clock.Start();

        performance.Next(123);
        Assert.Equal(0.123, clock.GetElapsedTime(), 1e-9);

        performance.Next(100);
        Assert.Equal(0.223, clock.GetElapsedTime(), 1e-9);

        clock.Stop();

        performance.Next(1000);
        Assert.Equal(0.223, clock.GetElapsedTime(), 1e-9);
    }

    // ---- Ravia additions ----------------------------------------------------------------------------------------

    [Fact]
    public void Defaults()
    {
        var clock = new Clock();
        Assert.True(clock.AutoStart);
        Assert.False(clock.Running);
        Assert.Equal(0, clock.ElapsedTime);
        Assert.False(new Clock(false).AutoStart);
    }

    [Fact]
    public void AutoStartOnFirstGetDelta()
    {
        var performance = new MockPerformance();
        performance.Next(500);
        var clock = new Clock(true, performance.Now);

        Assert.Equal(0, clock.GetDelta());
        Assert.True(clock.Running);
        Assert.Equal(500, clock.StartTime);

        performance.Next(16);
        Assert.Equal(0.016, clock.GetDelta(), 1e-9);
        Assert.Equal(516, clock.OldTime);
        performance.Next(4);
        Assert.Equal(0.004, clock.GetDelta(), 1e-9);
        Assert.Equal(0.020, clock.ElapsedTime, 1e-9);

        clock.Stop();
        Assert.False(clock.AutoStart);
        performance.Next(4);
        Assert.Equal(0, clock.GetDelta());
    }

    [Fact]
    public void NotStartedWithoutAutoStartReturnsZero()
    {
        var clock = new Clock(false);
        Assert.Equal(0, clock.GetDelta());
        Assert.False(clock.Running);
    }

    [Fact]
    public void RealTimeSourceAdvances()
    {
        var clock = new Clock();
        clock.Start();
        Thread.Sleep(2);
        Assert.True(clock.GetElapsedTime() > 0);
    }

    [Fact]
    public void TimerUpdateWithTimestamps()
    {
        var performance = new MockPerformance();
        performance.Next(1000);
        var timer = new Timer(performance.Now);

        Assert.Equal(0, timer.GetDelta());
        Assert.Equal(0, timer.GetElapsed());

        timer.Update(1016);
        Assert.Equal(0.016, timer.GetDelta(), 1e-9);
        Assert.Equal(0.016, timer.GetElapsed(), 1e-9);

        // getDelta/getElapsed are stable within a step
        Assert.Equal(0.016, timer.GetDelta(), 1e-9);

        timer.Update(1048);
        Assert.Equal(0.032, timer.GetDelta(), 1e-9);
        Assert.Equal(0.048, timer.GetElapsed(), 1e-9);
    }

    [Fact]
    public void TimerTimescaleScalesDeltas()
    {
        var performance = new MockPerformance();
        var timer = new Timer(performance.Now);
        Assert.Equal(1, timer.GetTimescale());

        timer.SetTimescale(0.5).Update(100);
        Assert.Equal(0.5, timer.GetTimescale());
        Assert.Equal(0.05, timer.GetDelta(), 1e-9);
        Assert.Equal(0.05, timer.GetElapsed(), 1e-9);
    }

    [Fact]
    public void TimerUpdateWithoutTimestampReadsTheTimeSource()
    {
        var performance = new MockPerformance();
        var timer = new Timer(performance.Now);
        performance.Next(20);
        timer.Update();
        Assert.Equal(0.020, timer.GetDelta(), 1e-9);
    }

    [Fact]
    public void TimerResetStartsTheNextDeltaFromNow()
    {
        var performance = new MockPerformance();
        var timer = new Timer(performance.Now);
        timer.Update();

        // long pause (e.g. app suspended), then reset before the next step
        performance.Next(10_000);
        timer.Reset();
        performance.Next(16);
        timer.Update();
        Assert.Equal(0.016, timer.GetDelta(), 1e-9);
        Assert.Equal(0.016, timer.GetElapsed(), 1e-9);
    }

    [Fact]
    public void TimerRealTimeSource()
    {
        var timer = new Timer();
        Thread.Sleep(2);
        timer.Update();
        Assert.True(timer.GetDelta() > 0);
    }
}
