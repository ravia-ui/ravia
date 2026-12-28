// Ported from three.js r186 (src/animation/AnimationAction.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

using System.Numerics;
using Ravia.Three.Interop;

namespace Ravia.Three;

public sealed partial class AnimationAction
{
    /// <summary>With more rounds in one step, the way of r186 to get the time in the last one gives little more than a rounding error.</summary>
    private const double ExactRounds = 1L << 32;

    private double _effectiveWeight = 1;
    private double _effectiveTimeScale = 1;
    private double _loopCount = -1;
    private bool _pong;
    private double? _startTime;
    private double? _restoreTimeScale;
    private Ramp _fade;
    private Ramp _warp;

    /// <summary>
    /// A straight line over mixer time, for fades and warps. Its ends and its result have single precision, as in r186; late in a
    /// long session that decides on which side of a limit a value falls.
    /// </summary>
    private readonly struct Ramp(double now, double duration, double from, double to)
    {
        private readonly float _start = (float)now, _end = (float)(now + duration), _from = (float)from, _to = (float)to;

        internal readonly bool Active = true;

        /// <summary>Whether the value can still change when time goes in this direction. Backwards, it stops at the start.</summary>
        internal bool Moves(double time, double direction) => Active && (direction > 0 || time > _start);

        internal bool IsOver(double time) => time > _end;

        internal double At(double time)
        {
            if (time >= _end) return _to;
            if (time <= _start) return _from;
            double share = (time - _start) / ((double)_end - _start);
            return (float)((_from * (1 - share)) + (_to * share));
        }
    }

    /// <summary>Time in the clip after the last <see cref="Advance"/>, turned around in the "pong" rounds.</summary>
    internal double ClipTime { get; private set; }

    /// <summary>How smooth tracks go on at the ends of the clip.</summary>
    internal (uint Start, uint End) Endings { get; private set; }

    /// <summary>
    /// Whether the picture can still change without a call from outside. A disabled action never finishes its fade and a paused
    /// one never its warp, and a mixer that runs backwards stops a fade or a warp at its start, so none of them keeps a canvas awake.
    /// A clip of length 0 is a pose; it only needs time if it can finish.
    /// </summary>
    internal bool WantsFrames =>
        Enabled && (_startTime != null || _fade.Moves(Mixer.Time, Mixer.TimeScale) || (!Paused && (Clip.Duration > 0 || Ends) && Runs));

    /// <summary>Whether the clip moves on, or will when its warp has gone further.</summary>
    private bool Runs => _warp.Moves(Mixer.Time, Mixer.TimeScale) || TimeScale * (_warp.Active ? _warp.At(Mixer.Time) : 1) != 0;

    private bool Ends => Loop == AnimationLoop.Once || double.IsFinite(Repetitions);

    /// <summary>Moves on by <paramref name="delta"/> seconds of mixer time. True when the action has influence.</summary>
    internal bool Advance(double time, double delta, int direction)
    {
        if (!Enabled)
        {
            _effectiveWeight = 0;
            return false;
        }

        if (_startTime is { } start)
        {
            double running = Finite(time - start) * direction;
            if (running < 0 || direction == 0)
            {
                delta = 0;
            }
            else
            {
                _startTime = null;
                delta = direction * running;
            }
        }

        delta = Finite(delta * UpdateTimeScale(time));
        ClipTime = Finite(UpdateTime(delta));
        return UpdateWeight(time) > 0;
    }

    private double UpdateWeight(double time)
    {
        double weight = Enabled ? Weight : 0;
        if (Enabled && _fade.Active)
        {
            double value = _fade.At(time);
            weight *= value;
            if (_fade.IsOver(time))
            {
                _fade = default;
                if (value == 0) Enabled = false;
            }
        }

        return _effectiveWeight = weight;
    }

    private double UpdateTimeScale(double time)
    {
        double scale = Paused ? 0 : Finite(TimeScale);
        if (!Paused && _warp.Active)
        {
            scale = Finite(scale * _warp.At(time));
            if (_warp.IsOver(time))
            {
                if (scale == 0) Paused = true;
                else TimeScale = scale = Finite(_restoreTimeScale ?? scale);
                _warp = default;
                _restoreTimeScale = null;
            }
        }

        return _effectiveTimeScale = scale;
    }

    /// <summary>
    /// The nearest finite number. An infinite one would turn the time into NaN with the next step, for good; a single step with
    /// finite numbers never does.
    /// </summary>
    internal static double Finite(double value) => Math.Clamp(value, -double.MaxValue, double.MaxValue);

    private double UpdateTime(double delta)
    {
        double duration = Clip.Duration, time = Finite(Time + delta);
        bool pingPong = Loop == AnimationLoop.PingPong;
        if (delta == 0) return pingPong && _loopCount != -1 && _pong ? duration - time : time;
        return Loop == AnimationLoop.Once ? PlayOnce(time, delta, duration) : PlayAgain(time, delta, duration, pingPong);
    }

    private double PlayOnce(double time, double delta, double duration)
    {
        if (_loopCount == -1)
        {
            _loopCount = 0;
            _pong = false;
            SetEndings(atStart: true, atEnd: true, pingPong: false);
        }

        if (time >= 0 && time < duration) return Time = time;
        Time = time = time < 0 ? 0 : duration;
        Finish(delta);
        return time;
    }

    private double PlayAgain(double time, double delta, double duration, bool pingPong)
    {
        // A clip with one key is a pose. It has no rounds to count, so a limited number of them is over at once.
        if (!(duration > 0))
        {
            if (Ends) Finish(delta);
            return Time = 0;
        }

        // Whether the count is odd. It stays exact when the count itself is too large for that.
        bool pong = _pong;
        double rounds = _loopCount;
        if (rounds == -1)
        {
            // Backwards, the first step over the start counts as a round.
            pong = delta < 0;
            if (!pong)
            {
                rounds = 0;
                SetEndings(atStart: true, atEnd: Repetitions == 0, pingPong);
            }
            else
            {
                SetEndings(atStart: Repetitions == 0, atEnd: true, pingPong);
            }
        }

        if (time >= duration || time < 0)
        {
            double loopDelta = Finite(Math.Floor(time / duration));
            double rest = time - (duration * loopDelta);
            bool odd = loopDelta % 2 != 0;
            if (Math.Abs(loopDelta) >= ExactRounds || !double.IsFinite(rest) || !double.IsFinite(Time + delta)) (rest, loopDelta, odd) = Wrap(Finite(Time), delta, duration);
            time = rest;
            pong ^= odd;
            rounds = Finite(rounds + Math.Abs(loopDelta));
            double pending = Repetitions - rounds;
            if (pending <= 0)
            {
                Time = time = delta > 0 ? duration : 0;
                Finish(delta);
            }
            else
            {
                bool last = pending == 1, atStart = last && delta < 0;
                SetEndings(atStart, last && !atStart, pingPong);
                _loopCount = rounds;
                _pong = pong;
                Time = time;
                Mixer.Report(new AnimationEvent(this, delta < 0 ? -1 : 1, loopDelta));
            }
        }
        else
        {
            _loopCount = rounds;
            _pong = pong;
            Time = time;
        }

        return pingPong && pong ? duration - time : time;
    }

    /// <summary>
    /// Where a step ends in its round, over how many rounds it goes, and whether that number is odd. Exact for all finite numbers;
    /// what no double can hold becomes the nearest one. The numbers are whole multiples of the smallest double, up to 2,098 bits
    /// long. Such steps are so rare that the memory for that does not matter.
    /// </summary>
    private static (double Time, double Rounds, bool Odd) Wrap(double time, double step, double duration)
    {
        const int Smallest = -1074;
        BigInteger round = Exact(duration), rounds = BigInteger.DivRem(Exact(time) + Exact(step), round, out BigInteger rest);
        if (rest.Sign < 0)
        {
            rest += round;
            rounds--;
        }

        return (Nearest(rest, Smallest), Finite(Nearest(rounds, 0)), !rounds.IsEven);

        static BigInteger Exact(double value)
        {
            long bits = BitConverter.DoubleToInt64Bits(value), digits = bits & ((1L << 52) - 1);
            int exponent = (int)(bits >> 52) & 0x7FF;
            if (exponent > 0) digits |= 1L << 52;
            BigInteger result = (BigInteger)digits << Math.Max(0, exponent - 1);
            return value < 0 ? -result : result;
        }

        static double Nearest(BigInteger value, int exponent)
        {
            BigInteger size = BigInteger.Abs(value);
            int more = (int)Math.Max(0, size.GetBitLength() - 64);
            ulong digits = (ulong)(size >> more);
            // The last of the 64 bits also stands for all behind it, so that a number just over the middle is rounded up.
            if (more > 0 && (size & ((BigInteger.One << more) - 1)) != 0) digits |= 1;
            return Math.CopySign(Math.ScaleB(digits, exponent + more), value.Sign);
        }
    }

    private void Finish(double delta)
    {
        if (ClampWhenFinished) Paused = true;
        else Enabled = false;
        Mixer.Report(new AnimationEvent(this, delta < 0 ? -1 : 1, 0));
    }

    private void SetEndings(bool atStart, bool atEnd, bool pingPong)
    {
        Endings = pingPong ? (ThreeAnimation.ZeroSlope, ThreeAnimation.ZeroSlope) : (Ending(atStart, ZeroSlopeAtStart), Ending(atEnd, ZeroSlopeAtEnd));

        static uint Ending(bool stops, bool flat) =>
            !stops ? ThreeAnimation.WrapAround : flat ? ThreeAnimation.ZeroSlope : ThreeAnimation.ZeroCurvature;
    }
}
