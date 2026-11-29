namespace Ravia;

/// <summary>
/// Fixed-size, zero-GC pre-allocated spring animation pool stepped strictly by vsync <c>deltaTime</c>
/// with interruptible velocity-preserving retargeting, settled-slot LRU eviction, and auto-sleep.
/// </summary>
/// <remarks>
/// Never allocates timers or managed heap objects on the render/animation hot path. Not thread-safe;
/// call only on the owning UI thread.
/// </remarks>
public sealed class AnimationPool
{
    /// <summary>Default fixed slot capacity (<c>128</c> concurrent springs).</summary>
    public const int DefaultCapacity = 128;

    /// <summary>Maximum frame delta accepted per step (<c>50 ms</c>) to guard against sleep/debugger spikes.</summary>
    public const float MaxFrameDeltaSeconds = 0.05f;

    /// <summary>Maximum physics integration sub-step (<c>1/240 s</c>) for unconditional stability at 60/120 Hz.</summary>
    public const float MaxSubStepSeconds = 1f / 240f;

    private readonly AnimationSlot[] _slots;
    private int _allocatedCount;
    private int _activeCount;
    private ulong _accessSeq;

    /// <summary>Creates a fixed-size <see cref="AnimationPool"/>.</summary>
    /// <param name="capacity">Fixed number of animation slots (<c>&gt;= 1</c>).</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="capacity"/> is less than 1.</exception>
    public AnimationPool(int capacity = DefaultCapacity)
    {
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "AnimationPool capacity must be at least 1.");
        }

        _slots = new AnimationSlot[capacity];
        _allocatedCount = 0;
        _activeCount = 0;
        _accessSeq = 0;
    }

    /// <summary>Total fixed capacity of this pool.</summary>
    public int Capacity => _slots.Length;

    /// <summary>Number of currently allocated slots (active + settled).</summary>
    public int AllocatedCount => _allocatedCount;

    /// <summary>Number of slots currently animating (when <c>0</c>, the host returns to <c>0.0%</c> idle CPU).</summary>
    public int ActiveCount => _activeCount;

    /// <summary>True when at least one spring slot is still in motion.</summary>
    public bool HasActiveAnimations => _activeCount > 0;

    /// <summary>
    /// Reads or retargets the keyed spring owned by <paramref name="ownerId"/> with zero GC allocation.
    /// </summary>
    /// <param name="ownerId">Owning mounted component identifier.</param>
    /// <param name="key">Component-local spring key.</param>
    /// <param name="target">Desired target value.</param>
    /// <param name="config">Spring stiffness/damping parameters (sanitized if default/invalid).</param>
    /// <param name="isAnimating"><c>true</c> while the spring is still converging toward <paramref name="target"/>.</param>
    /// <returns>Current interpolated spring value.</returns>
    public float UseSpring(
        ComponentId ownerId,
        uint key,
        float target,
        in SpringConfig config,
        out bool isAnimating)
    {
        if (!ownerId.IsValid || !float.IsFinite(target))
        {
            isAnimating = false;
            return float.IsFinite(target) ? target : 0f;
        }

        SpringConfig cfg = config.Sanitize();
        ulong seq = ++_accessSeq;
        int idx = FindSlot(ownerId, key);
        if (idx >= 0)
        {
            ref AnimationSlot slot = ref _slots[idx];
            slot.LastAccessSeq = seq;
            slot.Config = cfg;

            if (Math.Abs((double)target - slot.Target) > cfg.PositionEpsilon)
            {
                slot.Target = target;
                if (!slot.IsActive)
                {
                    slot.IsActive = true;
                    _activeCount++;
                }
            }

            isAnimating = slot.IsActive;
            return (float)slot.Value;
        }

        int freeIdx = AcquireSlotIndex();
        if (freeIdx < 0)
        {
            // All slots are simultaneously active; gracefully snap to target without crashing or allocating.
            isAnimating = false;
            return target;
        }

        ref AnimationSlot created = ref _slots[freeIdx];
        created.OwnerId = ownerId;
        created.Key = key;
        created.Value = target;
        created.Target = target;
        created.Velocity = 0f;
        created.Config = cfg;
        created.LastAccessSeq = seq;
        created.IsActive = false;
        created.IsAllocated = true;

        isAnimating = false;
        return target;
    }

    /// <summary>
    /// Sets a spring's initial or snapped value immediately without animation (useful for mount-in transitions or resets).
    /// </summary>
    public void SetSpringValue(ComponentId ownerId, uint key, float value, in SpringConfig config)
    {
        if (!ownerId.IsValid || !float.IsFinite(value))
        {
            return;
        }

        SpringConfig cfg = config.Sanitize();
        ulong seq = ++_accessSeq;
        int idx = FindSlot(ownerId, key);
        if (idx < 0)
        {
            idx = AcquireSlotIndex();
            if (idx < 0)
            {
                return;
            }
        }
        else if (_slots[idx].IsActive)
        {
            _slots[idx].IsActive = false;
            _activeCount--;
        }

        ref AnimationSlot slot = ref _slots[idx];
        slot.OwnerId = ownerId;
        slot.Key = key;
        slot.Value = value;
        slot.Target = value;
        slot.Velocity = 0f;
        slot.Config = cfg;
        slot.LastAccessSeq = seq;
        slot.IsActive = false;
        slot.IsAllocated = true;
    }

    /// <summary>
    /// Advances all active springs by <paramref name="deltaTimeSeconds"/> using sub-stepped semi-implicit Euler
    /// integration and marks owning components dirty on <paramref name="host"/>.
    /// </summary>
    /// <returns><c>true</c> if any active spring stepped (including settling frames); otherwise <c>false</c>.</returns>
    public bool Step(float deltaTimeSeconds, IComponentHost? host = null)
    {
        if (_activeCount <= 0 || !float.IsFinite(deltaTimeSeconds) || deltaTimeSeconds <= 0f)
        {
            return false;
        }

        float dt = Math.Clamp(deltaTimeSeconds, 0f, MaxFrameDeltaSeconds);
        int subSteps = Math.Max(1, (int)MathF.Ceiling(dt / MaxSubStepSeconds));
        double subDt = (double)dt / subSteps;
        bool anyStepped = false;

        for (int i = 0; i < _slots.Length; i++)
        {
            ref AnimationSlot slot = ref _slots[i];
            if (!slot.IsAllocated || !slot.IsActive)
            {
                continue;
            }

            anyStepped = true;
            SpringConfig cfg = slot.Config.Sanitize();
            double x = slot.Value;
            double v = slot.Velocity;
            double target = slot.Target;
            double stiffness = cfg.Stiffness;
            double damping = cfg.Damping;
            double invMass = 1.0 / cfg.Mass;

            for (int s = 0; s < subSteps; s++)
            {
                double displacement = x - target;
                double accel = (-stiffness * displacement - damping * v) * invMass;
                v += accel * subDt;
                x += v * subDt;

                if (!double.IsFinite(x) || !double.IsFinite(v) || Math.Abs(x) > float.MaxValue)
                {
                    x = target;
                    v = 0.0;
                    break;
                }
            }

            if (Math.Abs(x - target) <= cfg.PositionEpsilon &&
                Math.Abs(v) <= cfg.VelocityEpsilon)
            {
                slot.Value = target;
                slot.Velocity = 0.0;
                slot.IsActive = false;
                _activeCount--;
            }
            else
            {
                slot.Value = x;
                slot.Velocity = v;
            }

            host?.MarkComponentDirty(slot.OwnerId);
        }

        return anyStepped;
    }

    /// <summary>
    /// Releases all spring slots owned by <paramref name="ownerId"/> when that component unmounts.
    /// </summary>
    /// <returns>Number of released slots.</returns>
    public int ReleaseForComponent(ComponentId ownerId)
    {
        if (!ownerId.IsValid || _allocatedCount == 0)
        {
            return 0;
        }

        int released = 0;
        for (int i = 0; i < _slots.Length; i++)
        {
            ref AnimationSlot slot = ref _slots[i];
            if (!slot.IsAllocated || slot.OwnerId != ownerId)
            {
                continue;
            }

            if (slot.IsActive)
            {
                _activeCount--;
            }

            slot = default;
            _allocatedCount--;
            released++;
        }

        return released;
    }

    /// <summary>Clears all allocated and active spring slots.</summary>
    public void Clear()
    {
        Array.Clear(_slots);
        _allocatedCount = 0;
        _activeCount = 0;
    }

    private int FindSlot(ComponentId ownerId, uint key)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            ref readonly AnimationSlot slot = ref _slots[i];
            if (slot.IsAllocated && slot.OwnerId == ownerId && slot.Key == key)
            {
                return i;
            }
        }

        return -1;
    }

    private int AcquireSlotIndex()
    {
        if (_allocatedCount < _slots.Length)
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].IsAllocated)
                {
                    _allocatedCount++;
                    return i;
                }
            }
        }

        // Pool full: evict the least-recently-accessed settled (!IsActive) slot with 0 B GC.
        int victim = -1;
        ulong oldestSeq = ulong.MaxValue;
        for (int i = 0; i < _slots.Length; i++)
        {
            ref readonly AnimationSlot slot = ref _slots[i];
            if (slot.IsAllocated && !slot.IsActive && slot.LastAccessSeq < oldestSeq)
            {
                oldestSeq = slot.LastAccessSeq;
                victim = i;
            }
        }

        return victim;
    }

    private struct AnimationSlot
    {
        public ComponentId OwnerId;
        public uint Key;
        public double Value;
        public double Target;
        public double Velocity;
        public SpringConfig Config;
        public ulong LastAccessSeq;
        public bool IsActive;
        public bool IsAllocated;
    }
}
