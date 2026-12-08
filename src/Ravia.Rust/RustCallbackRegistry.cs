using System.Diagnostics.CodeAnalysis;

namespace Ravia.Rust;

/// <summary>
/// Fixed-capacity, ARM64-safe generational slot registry for routing <c>[UnmanagedCallersOnly]</c>
/// native Rust callbacks back to managed state with 0 bytes of GC allocation on <see cref="TryGet"/>.
/// </summary>
/// <typeparam name="TState">The reference-type callback state associated with a live FFI token.</typeparam>
public sealed class RustCallbackRegistry<TState> where TState : class
{
    /// <summary>Default maximum number of simultaneously active callback tokens.</summary>
    public const int DefaultCapacity = 256;

    private readonly SlotEntry?[] _slots;
    private readonly Lock _gate = new();
    private uint _nextGeneration;
    private int _scanCursor;

    /// <summary>
    /// Initializes a new callback registry with the given fixed <paramref name="capacity"/>.
    /// </summary>
    public RustCallbackRegistry(int capacity = DefaultCapacity)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "Registry capacity must be positive.");
        }

        _slots = new SlotEntry?[capacity];
    }

    /// <summary>Gets the maximum number of simultaneous callback registrations supported by this registry.</summary>
    public int Capacity => _slots.Length;

    /// <summary>
    /// Rents a non-zero generational token bound to <paramref name="state"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when all slots in the registry are occupied.</exception>
    public ulong Rent(TState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        lock (_gate)
        {
            int length = _slots.Length;
            int slotIndex = -1;
            for (int offset = 0; offset < length; offset++)
            {
                int candidate = (_scanCursor + offset) % length;
                if (_slots[candidate] is null)
                {
                    slotIndex = candidate;
                    break;
                }
            }

            if (slotIndex < 0)
            {
                throw new InvalidOperationException($"RustCallbackRegistry capacity ({length}) exhausted.");
            }

            _nextGeneration++;
            if (_nextGeneration == 0)
            {
                _nextGeneration = 1;
            }

            uint generation = _nextGeneration;
            Volatile.Write(ref _slots[slotIndex], new SlotEntry(generation, state));
            _scanCursor = (slotIndex + 1) % length;
            return ((ulong)generation << 32) | (uint)slotIndex;
        }
    }

    /// <summary>
    /// Performs a lock-free, 0-byte-GC, ARM64-safe atomic lookup of <paramref name="token"/>.
    /// Token <c>0</c> and stale/returned tokens always return <see langword="false"/>.
    /// </summary>
    public bool TryGet(ulong token, [NotNullWhen(true)] out TState? state)
    {
        if (token == 0)
        {
            state = null;
            return false;
        }

        uint generation = (uint)(token >> 32);
        uint index = (uint)token;
        if (generation == 0 || index >= (uint)_slots.Length)
        {
            state = null;
            return false;
        }

        SlotEntry? entry = Volatile.Read(ref _slots[(int)index]);
        if (entry is not null && entry.Generation == generation)
        {
            state = entry.State;
            return true;
        }

        state = null;
        return false;
    }

    /// <summary>
    /// Releases <paramref name="token"/> if it is still live with a matching generation.
    /// Returns <see langword="false"/> for token <c>0</c> or already-returned/stale tokens.
    /// </summary>
    public bool Return(ulong token)
    {
        if (token == 0)
        {
            return false;
        }

        uint generation = (uint)(token >> 32);
        uint index = (uint)token;
        if (generation == 0 || index >= (uint)_slots.Length)
        {
            return false;
        }

        lock (_gate)
        {
            SlotEntry? entry = _slots[(int)index];
            if (entry is null || entry.Generation != generation)
            {
                return false;
            }

            Volatile.Write(ref _slots[(int)index], null);
            return true;
        }
    }

    private sealed class SlotEntry(uint generation, TState state)
    {
        public uint Generation { get; } = generation;

        public TState State { get; } = state;
    }
}
