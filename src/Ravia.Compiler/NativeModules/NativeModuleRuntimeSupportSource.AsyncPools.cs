using System.Text;

namespace Ravia.Compiler.NativeModules;

internal static partial class NativeModuleRuntimeSupportSource
{
    private static void AppendAsyncPoolGeneric(StringBuilder sb)
    {
        sb.AppendLine("""
                [global::Microsoft.CodeAnalysis.Embedded]
                internal sealed class RaviaNativeAsyncPool<T>
                {
                    private const ulong OverflowBit = 1UL << 63;
                    private const uint StateFree = 0u;
                    private const uint StateActive = 1u;
                    private const uint StateCompleted = 2u;
                    private const uint StateConsumed = 3u;
                    private const uint StateCompleting = 4u;

                    private readonly PooledSlot[] _slots;
                    private readonly int[] _freeStack;
                    private readonly global::System.Threading.Lock _gate = new();
                    private int _freeTop;
                    private uint _nextGeneration;
                    private global::System.Collections.Concurrent.ConcurrentDictionary<ulong, OverflowEntry>? _overflow;
                    private long _nextOverflowId;

                    public RaviaNativeAsyncPool(int capacity)
                    {
                        _slots = new PooledSlot[capacity];
                        _freeStack = new int[capacity];
                        for (int i = 0; i < capacity; i++)
                        {
                            _slots[i] = new PooledSlot(this, i);
                            _freeStack[i] = capacity - 1 - i;
                        }

                        _freeTop = capacity;
                    }

                    public global::System.Threading.Tasks.ValueTask<T> Rent(global::System.Threading.CancellationToken cancellationToken, out ulong token)
                    {
                        if (cancellationToken.IsCancellationRequested)
                        {
                            token = 0UL;
                            return global::System.Threading.Tasks.ValueTask.FromCanceled<T>(cancellationToken);
                        }

                        PooledSlot? slot = null;
                        uint generation = 0u;
                        lock (_gate)
                        {
                            if (_freeTop > 0)
                            {
                                int idx = _freeStack[--_freeTop];
                                slot = _slots[idx];
                                _nextGeneration = (_nextGeneration + 1u) & 0x7FFF_FFFFu;
                                if (_nextGeneration == 0u)
                                {
                                    _nextGeneration = 1u;
                                }

                                generation = _nextGeneration;
                            }
                        }

                        if (slot is not null)
                        {
                            short version = slot.Activate(generation, cancellationToken);
                            token = ((ulong)generation << 32) | (uint)slot.Index;
                            return new global::System.Threading.Tasks.ValueTask<T>(slot, version);
                        }

                        return RentOverflow(cancellationToken, out token);
                    }

                    public bool TrySetResult(ulong token, T value)
                    {
                        if (token == 0UL)
                        {
                            return false;
                        }

                        if ((token & OverflowBit) != 0UL)
                        {
                            global::System.Collections.Concurrent.ConcurrentDictionary<ulong, OverflowEntry>? ov = global::System.Threading.Volatile.Read(ref _overflow);
                            if (ov is not null && ov.TryRemove(token, out OverflowEntry? entry))
                            {
                                entry.CompleteResult(value);
                                return true;
                            }

                            return false;
                        }

                        uint generation = (uint)(token >> 32);
                        int index = (int)(uint)token;
                        if (generation == 0u || (uint)index >= (uint)_slots.Length)
                        {
                            return false;
                        }

                        return _slots[index].TrySetResult(generation, value);
                    }

                    public bool TrySetException(ulong token, global::System.Exception error)
                    {
                        if (token == 0UL)
                        {
                            return false;
                        }

                        if ((token & OverflowBit) != 0UL)
                        {
                            global::System.Collections.Concurrent.ConcurrentDictionary<ulong, OverflowEntry>? ov = global::System.Threading.Volatile.Read(ref _overflow);
                            if (ov is not null && ov.TryRemove(token, out OverflowEntry? entry))
                            {
                                entry.CompleteException(error);
                                return true;
                            }

                            return false;
                        }

                        uint generation = (uint)(token >> 32);
                        int index = (int)(uint)token;
                        if (generation == 0u || (uint)index >= (uint)_slots.Length)
                        {
                            return false;
                        }

                        return _slots[index].TrySetException(generation, error);
                    }

                    public void Abandon(ulong token)
                    {
                        if (token == 0UL)
                        {
                            return;
                        }

                        if ((token & OverflowBit) != 0UL)
                        {
                            global::System.Collections.Concurrent.ConcurrentDictionary<ulong, OverflowEntry>? ov = global::System.Threading.Volatile.Read(ref _overflow);
                            if (ov is not null && ov.TryRemove(token, out OverflowEntry? entry))
                            {
                                entry.DisposeRegistration();
                            }

                            return;
                        }

                        uint generation = (uint)(token >> 32);
                        int index = (int)(uint)token;
                        if (generation != 0u && (uint)index < (uint)_slots.Length)
                        {
                            _slots[index].Abandon(generation);
                        }
                    }

                    private global::System.Threading.Tasks.ValueTask<T> RentOverflow(global::System.Threading.CancellationToken cancellationToken, out ulong token)
                    {
                        global::System.Collections.Concurrent.ConcurrentDictionary<ulong, OverflowEntry>? ov = global::System.Threading.Volatile.Read(ref _overflow);
                        if (ov is null)
                        {
                            var created = new global::System.Collections.Concurrent.ConcurrentDictionary<ulong, OverflowEntry>();
                            ov = global::System.Threading.Interlocked.CompareExchange(ref _overflow, created, null) ?? created;
                        }

                        ulong id = OverflowBit | ((ulong)global::System.Threading.Interlocked.Increment(ref _nextOverflowId) & ~OverflowBit);
                        var entry = new OverflowEntry(ov, id, cancellationToken);
                        ov[id] = entry;
                        entry.RegisterCancellation(cancellationToken);
                        token = id;
                        return new global::System.Threading.Tasks.ValueTask<T>(entry.Tcs.Task);
                    }

                    private void ReturnSlot(int index)
                    {
                        lock (_gate)
                        {
                            _freeStack[_freeTop++] = index;
                        }
                    }

                    private static ulong Pack(uint generation, uint state) => ((ulong)generation << 32) | state;

                    private sealed class OverflowEntry
                    {
                        private readonly global::System.Collections.Concurrent.ConcurrentDictionary<ulong, OverflowEntry> _map;
                        private readonly ulong _token;
                        private readonly global::System.Threading.CancellationToken _ct;
                        private global::System.Threading.CancellationTokenRegistration _reg;

                        public global::System.Threading.Tasks.TaskCompletionSource<T> Tcs { get; } =
                            new(global::System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);

                        public OverflowEntry(
                            global::System.Collections.Concurrent.ConcurrentDictionary<ulong, OverflowEntry> map,
                            ulong token,
                            global::System.Threading.CancellationToken ct)
                        {
                            _map = map;
                            _token = token;
                            _ct = ct;
                        }

                        public void RegisterCancellation(global::System.Threading.CancellationToken ct)
                        {
                            if (ct.CanBeCanceled)
                            {
                                try
                                {
                                    _reg = ct.UnsafeRegister(static state =>
                                    {
                                        var self = (OverflowEntry)state!;
                                        if (self._map.TryRemove(self._token, out OverflowEntry? removed))
                                        {
                                            removed.Tcs.TrySetCanceled(self._ct);
                                        }
                                    }, this);
                                }
                                catch
                                {
                                    _ = _map.TryRemove(_token, out _);
                                    throw;
                                }
                            }
                        }

                        public void CompleteResult(T value)
                        {
                            _reg.Unregister();
                            Tcs.TrySetResult(value);
                        }

                        public void CompleteException(global::System.Exception error)
                        {
                            _reg.Unregister();
                            Tcs.TrySetException(error);
                        }

                        public void DisposeRegistration()
                        {
                            _reg.Unregister();
                        }
                    }

                    private sealed class PooledSlot : global::System.Threading.Tasks.Sources.IValueTaskSource<T>
                    {
                        private readonly RaviaNativeAsyncPool<T> _pool;
                        private global::System.Threading.Tasks.Sources.ManualResetValueTaskSourceCore<T> _core;
                        private ulong _stateAndGen;
                        private uint _activeGeneration;
                        private short _expectedVersion;
                        private int _pendingReleases;
                        private bool _hasCancelReg;
                        private global::System.Threading.CancellationToken _ct;
                        private global::System.Threading.CancellationTokenRegistration _reg;

                        public int Index { get; }

                        public PooledSlot(RaviaNativeAsyncPool<T> pool, int index)
                        {
                            _pool = pool;
                            Index = index;
                            _core.RunContinuationsAsynchronously = true;
                        }

                        public short Activate(uint generation, global::System.Threading.CancellationToken ct)
                        {
                            short version = _core.Version;
                            _expectedVersion = version;
                            _activeGeneration = generation;
                            _hasCancelReg = ct.CanBeCanceled;
                            _ct = ct;
                            _reg = default;
                            global::System.Threading.Volatile.Write(ref _pendingReleases, ct.CanBeCanceled ? 2 : 1);
                            global::System.Threading.Volatile.Write(ref _stateAndGen, Pack(generation, StateActive));
                            if (ct.CanBeCanceled)
                            {
                                try
                                {
                                    _reg = ct.UnsafeRegister(static state => ((PooledSlot)state!).OnCancel(), this);
                                }
                                catch
                                {
                                    _reg = default;
                                    _ct = default;
                                    _hasCancelReg = false;
                                    _activeGeneration = 0u;
                                    global::System.Threading.Volatile.Write(ref _pendingReleases, 0);
                                    global::System.Threading.Volatile.Write(ref _stateAndGen, 0UL);
                                    _pool.ReturnSlot(Index);
                                    throw;
                                }

                                if (_reg == default && !ct.IsCancellationRequested)
                                {
                                    _hasCancelReg = false;
                                    ReleaseOwners(1);
                                }
                            }

                            return version;
                        }

                        public bool TrySetResult(uint generation, T value)
                        {
                            ulong expected = Pack(generation, StateActive);
                            ulong completing = Pack(generation, StateCompleting);
                            if (global::System.Threading.Interlocked.CompareExchange(ref _stateAndGen, completing, expected) != expected)
                            {
                                return false;
                            }

                            global::System.Threading.Interlocked.Increment(ref _pendingReleases);
                            try
                            {
                                _core.SetResult(value);
                            }
                            finally
                            {
                                global::System.Threading.Interlocked.CompareExchange(ref _stateAndGen, Pack(generation, StateCompleted), completing);
                                ReleaseOwners(1);
                            }

                            return true;
                        }

                        public bool TrySetException(uint generation, global::System.Exception error)
                        {
                            ulong expected = Pack(generation, StateActive);
                            ulong completing = Pack(generation, StateCompleting);
                            if (global::System.Threading.Interlocked.CompareExchange(ref _stateAndGen, completing, expected) != expected)
                            {
                                return false;
                            }

                            global::System.Threading.Interlocked.Increment(ref _pendingReleases);
                            try
                            {
                                _core.SetException(error);
                            }
                            finally
                            {
                                global::System.Threading.Interlocked.CompareExchange(ref _stateAndGen, Pack(generation, StateCompleted), completing);
                                ReleaseOwners(1);
                            }

                            return true;
                        }

                        public void Abandon(uint generation)
                        {
                            while (true)
                            {
                                ulong current = global::System.Threading.Volatile.Read(ref _stateAndGen);
                                uint gen = (uint)(current >> 32);
                                uint state = (uint)current;
                                if (gen != generation)
                                {
                                    return;
                                }

                                if (state == StateCompleting)
                                {
                                    global::System.Threading.Thread.SpinWait(1);
                                    continue;
                                }

                                if (state != StateActive && state != StateCompleted)
                                {
                                    return;
                                }

                                ulong desired = Pack(generation, StateConsumed);
                                if (global::System.Threading.Interlocked.CompareExchange(ref _stateAndGen, desired, current) == current)
                                {
                                    bool unregistered = _hasCancelReg && _reg.Unregister();
                                    ReleaseOwners(unregistered ? 2 : 1);
                                    return;
                                }
                            }
                        }

                        private void OnCancel()
                        {
                            try
                            {
                                uint gen = global::System.Threading.Volatile.Read(ref _activeGeneration);
                                ulong expected = Pack(gen, StateActive);
                                ulong completing = Pack(gen, StateCompleting);
                                if (global::System.Threading.Interlocked.CompareExchange(ref _stateAndGen, completing, expected) == expected)
                                {
                                    global::System.Threading.Interlocked.Increment(ref _pendingReleases);
                                    try
                                    {
                                        _core.SetException(new global::System.OperationCanceledException(_ct));
                                    }
                                    finally
                                    {
                                        global::System.Threading.Interlocked.CompareExchange(ref _stateAndGen, Pack(gen, StateCompleted), completing);
                                        ReleaseOwners(1);
                                    }
                                }
                            }
                            finally
                            {
                                ReleaseOwners(1);
                            }
                        }

                        public global::System.Threading.Tasks.Sources.ValueTaskSourceStatus GetStatus(short token)
                        {
                            ulong current = global::System.Threading.Volatile.Read(ref _stateAndGen);
                            uint state = (uint)current;
                            if (token != _expectedVersion || state == StateFree || state == StateConsumed)
                            {
                                return global::System.Threading.Tasks.Sources.ValueTaskSourceStatus.Faulted;
                            }

                            return _core.GetStatus(token);
                        }

                        public void OnCompleted(
                            global::System.Action<object?> continuation,
                            object? state,
                            short token,
                            global::System.Threading.Tasks.Sources.ValueTaskSourceOnCompletedFlags flags)
                        {
                            ulong current = global::System.Threading.Volatile.Read(ref _stateAndGen);
                            uint st = (uint)current;
                            if (token != _expectedVersion || (st != StateActive && st != StateCompleting && st != StateCompleted))
                            {
                                continuation(state);
                                return;
                            }

                            _core.OnCompleted(continuation, state, token, flags);
                        }

                        public T GetResult(short token)
                        {
                            while (true)
                            {
                                ulong current = global::System.Threading.Volatile.Read(ref _stateAndGen);
                                uint gen = (uint)(current >> 32);
                                uint state = (uint)current;
                                if (token != _expectedVersion
                                    || (state != StateCompleted && state != StateCompleting)
                                    || _core.GetStatus(token) == global::System.Threading.Tasks.Sources.ValueTaskSourceStatus.Pending)
                                {
                                    throw new global::System.InvalidOperationException("RaviaNativeAsyncPool ValueTask cannot be awaited more than once or before completion.");
                                }

                                ulong desired = Pack(gen, StateConsumed);
                                if (global::System.Threading.Interlocked.CompareExchange(ref _stateAndGen, desired, current) == current)
                                {
                                    break;
                                }

                                if (state == StateCompleting)
                                {
                                    continue;
                                }

                                throw new global::System.InvalidOperationException("RaviaNativeAsyncPool ValueTask cannot be awaited more than once.");
                            }

                            bool unregistered = _hasCancelReg && _reg.Unregister();
                            try
                            {
                                return _core.GetResult(token);
                            }
                            finally
                            {
                                ReleaseOwners(unregistered ? 2 : 1);
                            }
                        }

                        private void ReleaseOwners(int count)
                        {
                            if (global::System.Threading.Interlocked.Add(ref _pendingReleases, -count) == 0)
                            {
                                _reg = default;
                                _ct = default;
                                _hasCancelReg = false;
                                _activeGeneration = 0u;
                                _core.Reset();
                                global::System.Threading.Volatile.Write(ref _stateAndGen, 0UL);
                                _pool.ReturnSlot(Index);
                            }
                        }
                    }
                }

            """);
    }
}
