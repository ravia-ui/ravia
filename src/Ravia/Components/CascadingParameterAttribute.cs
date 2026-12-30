using System.Numerics;
using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Marks a property on a <see cref="RaviaComponent"/> to receive an ambient value cascaded from an
/// ancestor <c>&lt;CascadingValue&gt;</c> or root host scope (such as <see cref="ViewportInfo"/>)
/// with zero boxing and zero runtime reflection.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class CascadingParameterAttribute : Attribute
{
    /// <summary>Optional name matching a named <c>&lt;CascadingValue Name="..."&gt;</c> scope.</summary>
    public string? Name { get; set; }
}

internal static class CascadingTypeSlotRegistry
{
    private static int _nextId;

    internal static int Allocate() => Interlocked.Increment(ref _nextId) - 1;
}

internal static class CascadingTypeSlot<T>
{
    internal static readonly int Id = CascadingTypeSlotRegistry.Allocate();
    // This property of T is fixed. Rechecking assignability on every read can
    // allocate when CoreCLR has discarded its cast cache after assembly unload.
    internal static readonly bool IsLocalization = typeof(ILocalization).IsAssignableFrom(typeof(T));
}

internal interface ICascadingSlotStack
{
    int SlotKey { get; }
    uint CurrentTopVersion { get; }
    void Pop();
    void TouchForComponent(ComponentId ownerId, uint currentFrame);
    void PruneUnvisited(uint currentFrame);
    void ReleaseForComponent(ComponentId ownerId);
    void Clear();
}

internal sealed class CascadingSlotStack<T> : ICascadingSlotStack
{
    private const int InitialStackCapacity = 4;
    private const int InitialCallSiteCapacity = 4;

    private struct StackFrame
    {
        public T Value;
        public uint Version;
    }

    private struct CallSiteEntry
    {
        public bool Active;
        public ComponentId OwnerId;
        public uint CallSiteId;
        public uint StableKey;
        public T LastValue;
        public uint Version;
        public uint LastVisitedFrame;
    }

    private readonly CascadingContextStore _store;
    private StackFrame[] _stack = new StackFrame[InitialStackCapacity];
    private int _depth;
    private CallSiteEntry[] _callSites = new CallSiteEntry[InitialCallSiteCapacity];
    private int _callSiteCount;

    public CascadingSlotStack(CascadingContextStore store, int slotKey)
    {
        _store = store;
        SlotKey = slotKey;
    }

    public int SlotKey { get; }

    public uint CurrentTopVersion => _depth > 0 ? _stack[_depth - 1].Version : 0u;

    public void Push(
        ComponentId ownerId,
        uint callSiteId,
        uint stableKey,
        in T value,
        bool isFixed,
        uint currentFrame)
    {
        uint version = ResolveOrUpdateVersion(ownerId, callSiteId, stableKey, in value, isFixed, currentFrame);
        if (_depth == _stack.Length)
        {
            Array.Resize(ref _stack, _stack.Length * 2);
        }

        _stack[_depth++] = new StackFrame { Value = value, Version = version };
    }

    public void Pop()
    {
        if (_depth <= 0)
        {
            return;
        }

        _depth--;
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            _stack[_depth].Value = default!;
        }

        _stack[_depth].Version = 0u;
    }

    public bool TryRead(out T value)
    {
        if (_depth > 0)
        {
            value = _stack[_depth - 1].Value;
            return true;
        }

        value = default!;
        return false;
    }

    public void TouchForComponent(ComponentId ownerId, uint currentFrame)
    {
        if (!ownerId.IsValid)
        {
            return;
        }

        for (int i = 0; i < _callSiteCount; i++)
        {
            ref CallSiteEntry e = ref _callSites[i];
            if (e.Active && e.OwnerId.Value == ownerId.Value)
            {
                e.LastVisitedFrame = currentFrame;
            }
        }
    }

    public void PruneUnvisited(uint currentFrame)
    {
        for (int i = 0; i < _callSiteCount; i++)
        {
            ref CallSiteEntry e = ref _callSites[i];
            if (e.Active && e.OwnerId.IsValid && e.LastVisitedFrame != currentFrame)
            {
                if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
                {
                    e.LastValue = default!;
                }

                e = default;
            }
        }
    }

    public void ReleaseForComponent(ComponentId ownerId)
    {
        if (!ownerId.IsValid)
        {
            return;
        }

        for (int i = 0; i < _callSiteCount; i++)
        {
            ref CallSiteEntry e = ref _callSites[i];
            if (e.Active && e.OwnerId.Value == ownerId.Value)
            {
                if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
                {
                    e.LastValue = default!;
                }

                e = default;
            }
        }
    }

    public void Clear()
    {
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            Array.Clear(_stack, 0, _depth);
            Array.Clear(_callSites, 0, _callSiteCount);
        }

        _depth = 0;
        _callSiteCount = 0;
    }

    private uint ResolveOrUpdateVersion(
        ComponentId ownerId,
        uint callSiteId,
        uint stableKey,
        in T value,
        bool isFixed,
        uint currentFrame)
    {
        int freeIdx = -1;
        for (int i = 0; i < _callSiteCount; i++)
        {
            ref CallSiteEntry e = ref _callSites[i];
            if (!e.Active)
            {
                if (freeIdx < 0)
                {
                    freeIdx = i;
                }

                continue;
            }

            if (e.OwnerId.Value == ownerId.Value &&
                e.CallSiteId == callSiteId &&
                e.StableKey == stableKey)
            {
                e.LastVisitedFrame = currentFrame;
                if (!isFixed && !RaviaParameterComparer.ValuesEqual(in e.LastValue, in value))
                {
                    e.LastValue = value;
                    e.Version = _store.NextVersion();
                }

                return e.Version;
            }
        }

        int idx = freeIdx >= 0 ? freeIdx : AllocateCallSiteSlot();
        uint initialVersion = _store.NextVersion();
        _callSites[idx] = new CallSiteEntry
        {
            Active = true,
            OwnerId = ownerId,
            CallSiteId = callSiteId,
            StableKey = stableKey,
            LastValue = value,
            Version = initialVersion,
            LastVisitedFrame = currentFrame,
        };
        return initialVersion;
    }

    private int AllocateCallSiteSlot()
    {
        if (_callSiteCount == _callSites.Length)
        {
            Array.Resize(ref _callSites, _callSites.Length * 2);
        }

        return _callSiteCount++;
    }
}

/// <summary>
/// Stack-only scope returned by <see cref="FrameBuilder.PushCascadingValue{T}"/> that pops the pushed
/// cascading value on <see cref="Dispose"/> with 0 B GC allocation.
/// </summary>
public ref struct CascadingValueScope<T>
{
    private readonly CascadingSlotStack<T>? _stack;
    private bool _disposed;

    internal CascadingValueScope(CascadingSlotStack<T>? stack)
    {
        _stack = stack;
        _disposed = false;
    }

    /// <summary>Pops this cascading value from the ambient context stack (0 B GC).</summary>
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _stack?.Pop();
        }
    }
}

/// <summary>
/// Zero-GC, zero-boxing ambient cascading value registry owned by <see cref="ComponentHost"/>.
/// Tracks per-call-site monotonic versions so sibling and nested <c>&lt;CascadingValue&gt;</c> scopes
/// never clobber each other and conditional removal invalidates memoized consumers immediately.
/// </summary>
internal sealed class CascadingContextStore
{
    private const ulong OverflowBitMask = 1UL << 63;

    private struct NamedSlotEntry
    {
        public int TypeId;
        public string Name;
        public ICascadingSlotStack Stack;
    }

    private ICascadingSlotStack?[] _unnamedByType = Array.Empty<ICascadingSlotStack?>();
    private NamedSlotEntry[] _named = Array.Empty<NamedSlotEntry>();
    private int _namedCount;
    private ICascadingSlotStack[] _slotsByKey = Array.Empty<ICascadingSlotStack>();
    private int _slotKeyCount;
    private uint _versionCounter;

    internal uint NextVersion()
    {
        unchecked
        {
            _versionCounter++;
            if (_versionCounter == 0)
            {
                _versionCounter = 1;
            }

            return _versionCounter;
        }
    }

    internal static ulong SlotKeyToBit(int slotKey) =>
        slotKey < 63 ? (1UL << slotKey) : OverflowBitMask;

    internal CascadingSlotStack<T> Push<T>(
        ComponentId ownerId,
        uint callSiteId,
        uint stableKey,
        in T value,
        string? name,
        bool isFixed,
        uint currentFrame)
    {
        CascadingSlotStack<T> stack = GetOrCreateSlot<T>(name);
        stack.Push(ownerId, callSiteId, stableKey, in value, isFixed, currentFrame);
        return stack;
    }

    internal bool TryRead<T>(string? name, out T value, out int slotKey)
    {
        CascadingSlotStack<T> stack = GetOrCreateSlot<T>(name);
        slotKey = stack.SlotKey;
        return stack.TryRead(out value);
    }

    internal ulong TryGetUnnamedSlotBit<T>()
    {
        int typeId = CascadingTypeSlot<T>.Id;
        if ((uint)typeId >= (uint)_unnamedByType.Length)
        {
            return 0UL;
        }

        ICascadingSlotStack? stack = _unnamedByType[typeId];
        return stack is null ? 0UL : SlotKeyToBit(stack.SlotKey);
    }

    internal ulong ComputeFingerprint(ulong mask)
    {
        if (mask == 0UL)
        {
            return 0UL;
        }

        ulong hash = 14695981039346656037UL;
        ulong lowBits = mask & ~OverflowBitMask;
        while (lowBits != 0UL)
        {
            int bit = BitOperations.TrailingZeroCount(lowBits);
            lowBits &= lowBits - 1UL;
            uint ver = bit < _slotKeyCount ? _slotsByKey[bit].CurrentTopVersion : 0u;
            hash = Mix(hash, (uint)bit, ver);
        }

        if ((mask & OverflowBitMask) != 0UL)
        {
            for (int i = 63; i < _slotKeyCount; i++)
            {
                hash = Mix(hash, (uint)i, _slotsByKey[i].CurrentTopVersion);
            }
        }

        return hash == 0UL ? 1UL : hash;
    }

    internal void TouchForComponent(ComponentId ownerId, uint currentFrame)
    {
        for (int i = 0; i < _slotKeyCount; i++)
        {
            _slotsByKey[i].TouchForComponent(ownerId, currentFrame);
        }
    }

    internal void PruneUnvisited(uint currentFrame)
    {
        for (int i = 0; i < _slotKeyCount; i++)
        {
            _slotsByKey[i].PruneUnvisited(currentFrame);
        }
    }

    internal void ReleaseForComponent(ComponentId ownerId)
    {
        for (int i = 0; i < _slotKeyCount; i++)
        {
            _slotsByKey[i].ReleaseForComponent(ownerId);
        }
    }

    internal void Clear()
    {
        for (int i = 0; i < _slotKeyCount; i++)
        {
            _slotsByKey[i].Clear();
        }
    }

    private CascadingSlotStack<T> GetOrCreateSlot<T>(string? name)
    {
        int typeId = CascadingTypeSlot<T>.Id;
        if (string.IsNullOrEmpty(name))
        {
            if (typeId >= _unnamedByType.Length)
            {
                int newLen = _unnamedByType.Length == 0 ? 4 : _unnamedByType.Length;
                while (newLen <= typeId)
                {
                    newLen *= 2;
                }

                Array.Resize(ref _unnamedByType, newLen);
            }

            if (_unnamedByType[typeId] is CascadingSlotStack<T> existing)
            {
                return existing;
            }

            int key = AllocateSlotKey();
            var created = new CascadingSlotStack<T>(this, key);
            _unnamedByType[typeId] = created;
            _slotsByKey[key] = created;
            return created;
        }

        for (int i = 0; i < _namedCount; i++)
        {
            if (_named[i].TypeId == typeId && string.Equals(_named[i].Name, name, StringComparison.Ordinal))
            {
                return (CascadingSlotStack<T>)_named[i].Stack;
            }
        }

        int namedKey = AllocateSlotKey();
        var namedStack = new CascadingSlotStack<T>(this, namedKey);
        _slotsByKey[namedKey] = namedStack;
        if (_namedCount == _named.Length)
        {
            Array.Resize(ref _named, _named.Length == 0 ? 4 : _named.Length * 2);
        }

        _named[_namedCount++] = new NamedSlotEntry
        {
            TypeId = typeId,
            Name = name,
            Stack = namedStack,
        };
        return namedStack;
    }

    private int AllocateSlotKey()
    {
        int key = _slotKeyCount++;
        if (key >= _slotsByKey.Length)
        {
            Array.Resize(ref _slotsByKey, _slotsByKey.Length == 0 ? 4 : _slotsByKey.Length * 2);
        }

        return key;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Mix(ulong hash, uint slotKey, uint version)
    {
        hash ^= slotKey;
        hash *= 1099511628211UL;
        hash ^= version;
        hash *= 1099511628211UL;
        return hash;
    }
}
