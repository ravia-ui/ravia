using System.Diagnostics;
using System.Runtime.CompilerServices;
using Ravia.Three.Components;

namespace Ravia.Three.Loaders;

/// <summary>One deadline across the managers attached to a canvas or standalone scheduler.</summary>
internal sealed class AssetPump
{
    private static readonly ConditionalWeakTable<object, AssetPump> Pumps = new();
    private readonly ThreeState? _state;
    private readonly Func<Action<long>, bool>? _next;
    private readonly Action<long> _drain;
    private readonly int _owner = Environment.CurrentManagedThreadId;
    private readonly Lock _gate = new();
    private readonly List<AssetDelivery> _pending = new(5);
    private long _last = long.MinValue;
    private bool _armed;
    private bool _requesting;
    private bool _draining;

    private AssetPump(ThreeState? state, Func<Action<long>, bool>? next)
    {
        _state = state;
        _next = next;
        _drain = Drain;
    }

    internal static AssetPump For(ThreeState state) => Pumps.GetValue(state, static key => new((ThreeState)key, null));

    // Delegates compare both method and target. Weak entries let standalone loops go
    // without pinning a scheduler (including separate conversions of static methods).
    [ThreadStatic] private static List<WeakReference<AssetPump>>? t_standalone;

    internal static AssetPump For(Func<Action<long>, bool> next)
    {
        var pumps = t_standalone ??= [];
        for (int i = pumps.Count - 1; i >= 0; i--)
        {
            if (!pumps[i].TryGetTarget(out var existing)) pumps.RemoveAt(i);
            else if (existing._next == next) return existing;
        }

        var pump = new AssetPump(null, next);
        pumps.Add(new WeakReference<AssetPump>(pump));
        return pump;
    }

    internal void Enqueue(AssetDelivery item)
    {
        if (Environment.CurrentManagedThreadId != _owner || _state?.IsDisposed == true || item.Abandoned)
        {
            item.Abandon();
            return;
        }

        lock (_gate)
        {
            if (item.Abandoned) return;
            _pending.Add(item);
        }

        if (!_draining) Arm();
    }

    internal void Remove(AssetDelivery item)
    {
        lock (_gate) _pending.Remove(item);
    }

    internal int Count
    {
        get { lock (_gate) return _pending.Count; }
    }

    private AssetDelivery? Take()
    {
        lock (_gate)
        {
            if (_pending.Count == 0) return null;
            var first = _pending[0];
            _pending.RemoveAt(0);
            return first;
        }
    }

    private void Arm()
    {
        if (_armed) return;
        _armed = true;
        if (_state is not null)
        {
            _state.AssetPump = this;
            _state.Invalidate();
            return;
        }

        _requesting = true;
        try
        {
            if (!_next!(_drain)) Reject();
        }
        catch (Exception)
        {
            Reject();
        }
        finally
        {
            _requesting = false;
        }
    }

    private void Reject()
    {
        _armed = false;
        while (Take() is { } item) item.Abandon();
    }

    internal void Drain(long serial)
    {
        if (_requesting || _draining || serial <= _last || Environment.CurrentManagedThreadId != _owner)
        {
            Reject();
            return;
        }

        _last = serial;
        _armed = false;
        _draining = true;
        long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 1000;
        int available = Count;
        while (available-- > 0 && Take() is { } item)
        {
            item.Deliver();
            if (Stopwatch.GetTimestamp() >= deadline) break;
        }

        _draining = false;
        if (Count != 0) Arm();
        else if (_state is not null) _state.AssetPump = null;
    }
}

internal abstract class AssetDelivery
{
    internal abstract bool Abandoned { get; }
    internal abstract void Abandon();
    internal abstract void Deliver();
}
