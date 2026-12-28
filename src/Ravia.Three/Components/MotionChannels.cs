using System.Diagnostics;
using System.Numerics;
using Vec3 = System.Numerics.Vector3;

namespace Ravia.Three.Components;

/// <summary>
/// The properties of one canvas that are on their way to a new parameter value. The numbers live in small
/// <see cref="AnimationPool"/>s, so that finding one of them stays quick with many properties. 0 B per frame.
/// </summary>
internal sealed class MotionChannels(ThreeState state)
{
    /// <summary>How many properties can move at the same time. Further ones change at once.</summary>
    internal const int Limit = 384;
    private const int PoolSize = 32;
    private const int Channels = 3;

    private readonly AnimationPool?[] _pools = new AnimationPool?[Limit / PoolSize];
    private readonly uint[] _taken = new uint[Limit / PoolSize];
    private Mover[] _movers = new Mover[8];
    private bool _rested = true;
    private bool _warned;

    /// <summary>Number of moving properties.</summary>
    internal int Count { get; private set; }

    /// <summary>Sends a property to a value, from where it is now. False when there is no room.</summary>
    internal bool Move(in AnimatedProperty property, ReadOnlySpan<float> target, in Motion3D motion)
    {
        int index = IndexOf(property);
        bool again = false;
        if (index < 0)
        {
            if (!TryTake(out int place))
            {
                if (!_warned) Debug.WriteLine($"THREE.Motion3D: more than {Limit} properties move at the same time; the others change at once.");
                _warned = true;
                return false;
            }

            if (Count == _movers.Length) Array.Resize(ref _movers, Count * 2);
            index = Count++;
            Span<float> now = stackalloc float[Channels];
            property.Read(now[..property.Size]);
            _movers[index] = new Mover { Property = property, Place = place };
            Seed(_movers[index], motion, now);
        }
        else if (_movers[index].Motion.IsSpring != motion.IsSpring)
        {
            Span<float> now = stackalloc float[Channels];
            Follow(_movers[index], now);
            Seed(_movers[index], motion, now);
        }

        else
        {
            again = true;
        }

        ref Mover mover = ref _movers[index];
        mover.Motion = motion;
        mover.Target = new Vec3(target[0], target.Length > 1 ? target[1] : 0, target.Length > 1 ? target[2] : 0);
        if (again)
        {
            // Turn round now. Otherwise the next step still goes towards the old target.
            Span<float> shown = stackalloc float[Channels];
            Follow(mover, shown);
        }

        return true;
    }

    /// <summary>Ends the motion of a property because it gets another value. Whether clips may write over that is up to the caller.</summary>
    internal void Stop(in AnimatedProperty property)
    {
        int index = IndexOf(property);
        if (index >= 0) RemoveAt(index, handBack: false);
    }

    /// <summary>Ends all motion of an object or a material.</summary>
    internal void Stop(object owner)
    {
        for (int i = Count - 1; i >= 0; i--)
            if (_movers[i].Property.BelongsTo(owner)) RemoveAt(i);
    }

    /// <summary>Moves everything on and returns whether something still moves.</summary>
    internal bool Step(float delta, bool reducedMotion)
    {
        if (Count > 0)
        {
            // Nothing moved in the last frame, so the time since then does not count.
            if (_rested) delta = 0;
            foreach (AnimationPool? pool in _pools)
            {
                pool?.SetReducedMotion(reducedMotion);
                pool?.Step(delta);
            }

            Span<float> values = stackalloc float[Channels];
            for (int i = Count - 1; i >= 0; i--)
            {
                bool moving = Follow(_movers[i], values);
                if (!moving) _movers[i].Target.CopyTo(values);
                _movers[i].Property.Write(values[.._movers[i].Property.Size]);
                if (!moving) RemoveAt(i);
            }
        }

        _rested = Count == 0;
        return !_rested;
    }

    private int IndexOf(in AnimatedProperty property)
    {
        for (int i = 0; i < Count; i++)
            if (_movers[i].Property.Equals(property)) return i;
        return -1;
    }

    private bool TryTake(out int place)
    {
        for (int i = 0; i < _taken.Length; i++)
        {
            int free = BitOperations.TrailingZeroCount(~_taken[i]);
            if (free == PoolSize) continue;
            _taken[i] |= 1u << free;
            _pools[i] ??= new AnimationPool(PoolSize * Channels, colorCapacity: 1, snapshotCapacity: 1);
            place = (i * PoolSize) + free;
            return true;
        }

        place = -1;
        return false;
    }

    private void RemoveAt(int index, bool handBack = true)
    {
        int place = _movers[index].Place;
        AnimatedProperty property = _movers[index].Property;
        _taken[place / PoolSize] &= ~(1u << (place % PoolSize));
        _pools[place / PoolSize]!.ReleaseForComponent(Id(place));
        _movers[index] = _movers[--Count];
        _movers[Count] = default;
        if (handBack) state.HandBack(property);
    }

    private void Seed(in Mover mover, in Motion3D motion, ReadOnlySpan<float> values)
    {
        AnimationPool pool = _pools[mover.Place / PoolSize]!;
        SpringConfig config = motion.Config;
        for (int i = 0; i < mover.Property.Size; i++)
        {
            if (motion.IsSpring) pool.SetSpringValue(Id(mover.Place), (uint)i, values[i], config);
            else pool.SetTweenValue(Id(mover.Place), (uint)i, values[i]);
        }
    }

    private bool Follow(in Mover mover, Span<float> values)
    {
        AnimationPool pool = _pools[mover.Place / PoolSize]!;
        ComponentId id = Id(mover.Place);
        SpringConfig config = mover.Motion.Config;
        EasingCurve curve = mover.Motion.Curve;
        bool moving = false;
        for (int i = 0; i < mover.Property.Size; i++)
        {
            values[i] = mover.Motion.IsSpring
                ? pool.UseSpring(id, (uint)i, mover.Target[i], config, out bool animating)
                : pool.UseTween(id, (uint)i, mover.Target[i], mover.Motion.Seconds, curve, out animating);
            moving |= animating;
        }

        return moving;
    }

    private static ComponentId Id(int place) => new((ushort)((place % PoolSize) + 1), 1);

    private struct Mover
    {
        internal AnimatedProperty Property;
        internal Motion3D Motion;
        internal Vec3 Target;
        internal int Place;
    }
}
