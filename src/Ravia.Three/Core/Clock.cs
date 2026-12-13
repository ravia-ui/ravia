// Ported from three.js r186 (src/core/Clock.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Time comes from Stopwatch.GetTimestamp (0 B) instead of performance.now(). three.js r183 deprecates Clock in
// favour of Timer and warns in the constructor; Ravia keeps Clock without the warning (plan A15).

using System.Diagnostics;

namespace Ravia.Three;

/// <summary>Keeps track of time (three.js <c>Clock</c>). Values are in seconds.</summary>
public sealed class Clock
{
    private readonly Func<double> _now;

    /// <summary>Constructs a clock; with <paramref name="autoStart"/> it starts on the first <see cref="GetDelta"/> call.</summary>
    public Clock(bool autoStart = true)
        : this(autoStart, TimeSource.Now)
    {
    }

    /// <summary>Test seam: a clock driven by <paramref name="now"/> (milliseconds).</summary>
    internal Clock(bool autoStart, Func<double> now)
    {
        AutoStart = autoStart;
        _now = now;
    }

    /// <summary>Whether the clock starts automatically when <see cref="GetDelta"/> is first called.</summary>
    public bool AutoStart { get; set; }

    /// <summary>The time (milliseconds, on the <see cref="Stopwatch"/> timeline) when <see cref="Start"/> was last called.</summary>
    public double StartTime { get; private set; }

    /// <summary>The time (milliseconds) of the last <see cref="Start"/>, <see cref="GetElapsedTime"/> or <see cref="GetDelta"/> call.</summary>
    public double OldTime { get; private set; }

    /// <summary>The total running time in seconds.</summary>
    public double ElapsedTime { get; private set; }

    /// <summary>Whether the clock is running.</summary>
    public bool Running { get; private set; }

    /// <summary>Starts the clock and resets <see cref="ElapsedTime"/>.</summary>
    public void Start()
    {
        StartTime = _now();
        OldTime = StartTime;
        ElapsedTime = 0;
        Running = true;
    }

    /// <summary>Stops the clock (and disables auto start).</summary>
    public void Stop()
    {
        GetElapsedTime();
        Running = false;
        AutoStart = false;
    }

    /// <summary>Returns the seconds elapsed since the clock started (updating it first).</summary>
    public double GetElapsedTime()
    {
        GetDelta();
        return ElapsedTime;
    }

    /// <summary>Returns the seconds elapsed since the last call (0 on the call that auto-starts the clock).</summary>
    public double GetDelta()
    {
        double diff = 0;

        if (AutoStart && !Running)
        {
            Start();
            return 0;
        }

        if (Running)
        {
            double newTime = _now();
            diff = (newTime - OldTime) / 1000;
            OldTime = newTime;
            ElapsedTime += diff;
        }

        return diff;
    }
}

/// <summary>The <c>performance.now()</c> equivalent: milliseconds on the <see cref="Stopwatch"/> timeline.</summary>
internal static class TimeSource
{
    /// <summary>A cached delegate for <see cref="GetMilliseconds"/> (no per-instance allocation).</summary>
    public static readonly Func<double> Now = GetMilliseconds;

    /// <summary>Returns <see cref="Stopwatch.GetTimestamp"/> in milliseconds.</summary>
    public static double GetMilliseconds() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
}
