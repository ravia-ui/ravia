// Ported from three.js r186 (src/core/Timer.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Time comes from Stopwatch.GetTimestamp (0 B) instead of performance.now(). No page-visibility handling:
// connect(document)/disconnect()/dispose() are DOM-only and not ported (plan A15); a host that suspends should call
// Reset() on resume. Name clash: System.Threading.Timer (ImplicitUsings) — inside namespace Ravia.Three this type
// wins; elsewhere alias it (using Timer = Ravia.Three.Timer;).

namespace Ravia.Three;

/// <summary>
/// An alternative to <see cref="Clock"/> (three.js <c>Timer</c>): <see cref="Update"/> advances the state once per
/// simulation step, so <see cref="GetDelta"/>/<see cref="GetElapsed"/> return stable values within a step.
/// </summary>
public sealed class Timer
{
    private readonly Func<double> _now;
    private double _previousTime;
    private double _currentTime;
    private readonly double _startTime;
    private double _delta;
    private double _elapsed;
    private double _timescale = 1;

    /// <summary>Constructs a timer that starts now.</summary>
    public Timer()
        : this(TimeSource.Now)
    {
    }

    /// <summary>Test seam: a timer driven by <paramref name="now"/> (milliseconds).</summary>
    internal Timer(Func<double> now)
    {
        _now = now;
        _startTime = now();
    }

    /// <summary>Returns the time delta of the last <see cref="Update"/> in seconds (scaled by the timescale).</summary>
    public double GetDelta() => _delta / 1000;

    /// <summary>Returns the elapsed time in seconds: the sum of all deltas.</summary>
    public double GetElapsed() => _elapsed / 1000;

    /// <summary>Returns the timescale.</summary>
    public double GetTimescale() => _timescale;

    /// <summary>Sets the timescale that scales the time delta computed in <see cref="Update"/>.</summary>
    public Timer SetTimescale(double timescale)
    {
        _timescale = timescale;
        return this;
    }

    /// <summary>Resets the time computation for the current simulation step (the next delta starts from now).</summary>
    public Timer Reset()
    {
        _currentTime = _now() - _startTime;
        return this;
    }

    /// <summary>
    /// Updates the timer. <paramref name="timestampMs"/> is the current time in milliseconds on the
    /// <see cref="System.Diagnostics.Stopwatch"/> timeline (<c>Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency</c>);
    /// when omitted, the current time is read. Call once per simulation step, before querying.
    /// </summary>
    public Timer Update(double? timestampMs = null)
    {
        _previousTime = _currentTime;
        _currentTime = (timestampMs ?? _now()) - _startTime;

        _delta = (_currentTime - _previousTime) * _timescale;
        _elapsed += _delta; // _elapsed is the accumulation of all previous deltas

        return this;
    }
}
