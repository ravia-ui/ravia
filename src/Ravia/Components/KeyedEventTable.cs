using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Named static thunk invoked by <see cref="KeyedEventTable"/> for compiler-lowered captured-key
/// event lambdas (such as <c>OnClick="() => Vm.Select(item.Id)"</c>) with 0 B GC and zero boxing.
/// </summary>
/// <typeparam name="TArg">Type of the single captured key argument.</typeparam>
/// <param name="owner">Owning <see cref="RaviaComponent"/> instance.</param>
/// <param name="arg">Captured key value bound during the most recent render.</param>
/// <param name="e">Immutable UI event payload passed by <c>in</c> reference.</param>
public delegate void KeyedEventThunk<TArg>(object owner, TArg arg, in UiEvent e);

internal static class KeyedEventTypeSlotRegistry
{
    private static int _nextId;

    internal static int Allocate() => Interlocked.Increment(ref _nextId) - 1;
}

internal static class KeyedEventTypeSlot<TArg>
{
    internal static readonly int Id = KeyedEventTypeSlotRegistry.Allocate();
}

internal interface IKeyedEventSlot
{
    int Capacity { get; }
    void Invoke(int valueIndex, object owner, in UiEvent e);
    void Release(int valueIndex);
    void Clear();
}

internal sealed class KeyedEventSlot<TArg> : IKeyedEventSlot
{
    private const int InitialCapacity = 8;

    private struct Item
    {
        public bool InUse;
        public int NextFree;
        public TArg Arg;
        public KeyedEventThunk<TArg>? Thunk;
    }

    private Item[] _items = new Item[InitialCapacity];
    private int _count;
    private int _freeHead = -1;

    public int Capacity => _items.Length;

    public int Store(TArg arg, KeyedEventThunk<TArg> thunk)
    {
        int idx;
        if (_freeHead >= 0)
        {
            idx = _freeHead;
            _freeHead = _items[idx].NextFree;
        }
        else
        {
            if (_count == _items.Length)
            {
                Array.Resize(ref _items, _items.Length * 2);
            }

            idx = _count++;
        }

        _items[idx] = new Item
        {
            InUse = true,
            NextFree = -1,
            Arg = arg,
            Thunk = thunk,
        };
        return idx;
    }

    public void Update(int valueIndex, TArg arg, KeyedEventThunk<TArg> thunk)
    {
        ref Item item = ref _items[valueIndex];
        item.Arg = arg;
        item.Thunk = thunk;
    }

    public void Invoke(int valueIndex, object owner, in UiEvent e)
    {
        if ((uint)valueIndex >= (uint)_count)
        {
            return;
        }

        ref readonly Item item = ref _items[valueIndex];
        if (item.InUse && item.Thunk is not null)
        {
            item.Thunk(owner, item.Arg, in e);
        }
    }

    public void Release(int valueIndex)
    {
        if ((uint)valueIndex >= (uint)_count || !_items[valueIndex].InUse)
        {
            return;
        }

        ref Item item = ref _items[valueIndex];
        item.InUse = false;
        item.Thunk = null;
        if (RuntimeHelpers.IsReferenceOrContainsReferences<TArg>())
        {
            item.Arg = default!;
        }

        item.NextFree = _freeHead;
        _freeHead = valueIndex;
    }

    public void Clear()
    {
        if (RuntimeHelpers.IsReferenceOrContainsReferences<TArg>())
        {
            Array.Clear(_items, 0, _count);
        }
        else
        {
            for (int i = 0; i < _count; i++)
            {
                _items[i].InUse = false;
                _items[i].Thunk = null;
            }
        }

        _count = 0;
        _freeHead = -1;
    }
}

/// <summary>
/// Flat, zero-GC, zero-boxing, frame-pruned table mapping keyed UI events
/// (<see cref="ComponentId"/>, <c>stableKey</c>, <c>eventSlotId</c>, <see cref="UiEventKind"/>)
/// to typed captured arguments and named static thunks. Recycles pruned/unmounted slots via
/// per-type free lists so dynamic list edits never grow memory unboundedly.
/// </summary>
public sealed class KeyedEventTable
{
    private const int InitialBindingCapacity = 8;

    private struct BindingEntry
    {
        public bool Active;
        public ComponentId OwnerId;
        public uint StableKey;
        public ushort SlotId;
        public UiEventKind EventKind;
        public int TypeSlotId;
        public int ValueIndex;
        public uint LastVisitedFrame;
        public ulong LastBindSeq;
    }

    private BindingEntry[] _bindings = Array.Empty<BindingEntry>();
    private int _bindingCount;
    private ulong _bindSeq;
    private IKeyedEventSlot?[] _typeSlots = Array.Empty<IKeyedEventSlot?>();

    internal ulong CurrentBindSeq => _bindSeq;

    /// <summary>Number of currently active bound keyed event entries.</summary>
    public int ActiveCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < _bindingCount; i++)
            {
                if (_bindings[i].Active)
                {
                    n++;
                }
            }

            return n;
        }
    }

    /// <summary>Returns the current backing capacity of the generic slot for <typeparamref name="TArg"/> (for regression tests).</summary>
    internal int GetTypeSlotCapacity<TArg>()
    {
        int typeId = KeyedEventTypeSlot<TArg>.Id;
        return typeId < _typeSlots.Length && _typeSlots[typeId] is { } slot ? slot.Capacity : 0;
    }

    /// <summary>Binds or updates a typed captured-key event argument for the active render frame (0 B steady-state GC, zero boxing).</summary>
    internal void Bind<TArg>(
        ComponentId ownerId,
        uint stableKey,
        ushort slotId,
        UiEventKind kind,
        TArg arg,
        KeyedEventThunk<TArg> thunk,
        uint currentFrame)
    {
        if (!ownerId.IsValid || slotId == 0 || thunk is null)
        {
            return;
        }

        int typeId = KeyedEventTypeSlot<TArg>.Id;
        KeyedEventSlot<TArg> typeSlot = GetOrCreateTypeSlot<TArg>(typeId);

        int freeBinding = -1;
        for (int i = 0; i < _bindingCount; i++)
        {
            ref BindingEntry b = ref _bindings[i];
            if (!b.Active)
            {
                if (freeBinding < 0)
                {
                    freeBinding = i;
                }

                continue;
            }

            if (b.OwnerId.Value == ownerId.Value &&
                b.StableKey == stableKey &&
                b.SlotId == slotId &&
                b.EventKind == kind)
            {
                if (b.TypeSlotId == typeId)
                {
                    typeSlot.Update(b.ValueIndex, arg, thunk);
                }
                else
                {
                    ReleaseTypeValue(b.TypeSlotId, b.ValueIndex);
                    b.TypeSlotId = typeId;
                    b.ValueIndex = typeSlot.Store(arg, thunk);
                }

                b.LastVisitedFrame = currentFrame;
                b.LastBindSeq = ++_bindSeq;
                return;
            }
        }

        int idx = freeBinding >= 0 ? freeBinding : AllocateBindingSlot();
        int valueIndex = typeSlot.Store(arg, thunk);
        _bindings[idx] = new BindingEntry
        {
            Active = true,
            OwnerId = ownerId,
            StableKey = stableKey,
            SlotId = slotId,
            EventKind = kind,
            TypeSlotId = typeId,
            ValueIndex = valueIndex,
            LastVisitedFrame = currentFrame,
            LastBindSeq = ++_bindSeq,
        };
    }

    /// <summary>Invokes the bound keyed event thunk matching <paramref name="e"/> (0 B GC, zero boxing).</summary>
    internal bool TryInvoke(ComponentId ownerId, object ownerInstance, ushort slotId, in UiEvent e)
    {
        for (int i = 0; i < _bindingCount; i++)
        {
            ref readonly BindingEntry b = ref _bindings[i];
            if (b.Active &&
                b.OwnerId.Value == ownerId.Value &&
                b.StableKey == e.StableKey &&
                b.SlotId == slotId &&
                b.EventKind == e.Kind)
            {
                int typeId = b.TypeSlotId;
                if ((uint)typeId < (uint)_typeSlots.Length && _typeSlots[typeId] is { } slot)
                {
                    slot.Invoke(b.ValueIndex, ownerInstance, in e);
                    return true;
                }

                return false;
            }
        }

        return false;
    }

    /// <summary>Marks all keyed event bindings authored by a memoized component as visited for <paramref name="currentFrame"/>.</summary>
    internal void TouchForComponent(ComponentId componentId, uint currentFrame)
    {
        for (int i = 0; i < _bindingCount; i++)
        {
            ref BindingEntry b = ref _bindings[i];
            if (b.Active && b.OwnerId.Value == componentId.Value)
            {
                b.LastVisitedFrame = currentFrame;
            }
        }
    }

    /// <summary>Releases all bindings authored by <paramref name="componentId"/> on unmount and recycles their value slots.</summary>
    internal void ReleaseForComponent(ComponentId componentId)
    {
        for (int i = 0; i < _bindingCount; i++)
        {
            ref BindingEntry b = ref _bindings[i];
            if (b.Active && b.OwnerId.Value == componentId.Value)
            {
                ReleaseTypeValue(b.TypeSlotId, b.ValueIndex);
                b = default;
            }
        }
    }

    /// <summary>Prunes bindings not visited during <paramref name="currentFrame"/> and recycles their value slots.</summary>
    internal void PruneUnvisited(uint currentFrame)
    {
        for (int i = 0; i < _bindingCount; i++)
        {
            ref BindingEntry b = ref _bindings[i];
            if (b.Active && b.LastVisitedFrame != currentFrame)
            {
                ReleaseTypeValue(b.TypeSlotId, b.ValueIndex);
                b = default;
            }
        }
    }

    internal void RollbackFromBindSeq(ulong bindSeqBefore)
    {
        for (int i = 0; i < _bindingCount; i++)
        {
            ref BindingEntry b = ref _bindings[i];
            if (b.Active && b.LastBindSeq > bindSeqBefore)
            {
                ReleaseTypeValue(b.TypeSlotId, b.ValueIndex);
                b = default;
            }
        }
    }

    /// <summary>Clears all bindings and typed slots.</summary>
    internal void Clear()
    {
        Array.Clear(_bindings, 0, _bindingCount);
        _bindingCount = 0;
        for (int i = 0; i < _typeSlots.Length; i++)
        {
            _typeSlots[i]?.Clear();
        }
    }

    private KeyedEventSlot<TArg> GetOrCreateTypeSlot<TArg>(int typeId)
    {
        if (typeId >= _typeSlots.Length)
        {
            int newLen = _typeSlots.Length == 0 ? 4 : _typeSlots.Length;
            while (newLen <= typeId)
            {
                newLen *= 2;
            }

            Array.Resize(ref _typeSlots, newLen);
        }

        if (_typeSlots[typeId] is KeyedEventSlot<TArg> existing)
        {
            return existing;
        }

        var created = new KeyedEventSlot<TArg>();
        _typeSlots[typeId] = created;
        return created;
    }

    private void ReleaseTypeValue(int typeSlotId, int valueIndex)
    {
        if ((uint)typeSlotId < (uint)_typeSlots.Length)
        {
            _typeSlots[typeSlotId]?.Release(valueIndex);
        }
    }

    private int AllocateBindingSlot()
    {
        if (_bindingCount == _bindings.Length)
        {
            Array.Resize(ref _bindings, _bindings.Length == 0 ? InitialBindingCapacity : _bindings.Length * 2);
        }

        return _bindingCount++;
    }
}
