namespace Ravia;

/// <summary>
/// Lazy-allocated, fixed-capacity zero-GC FLIP layout-motion table tracking <c>transition-layout</c>
/// targets across ping-pong <see cref="FrameArena"/> frames with scroll-offset immunity, nested FLIP
/// deduplication, memoized-child rebasing, and <c>0.0%</c> idle CPU upon settle.
/// </summary>
/// <remarks>
/// Internal backing arrays allocate lazily on the first <see cref="RegisterTarget"/> call so hosts
/// without <c>transition-layout</c> incur <c>0 B</c> memory overhead. Not thread-safe; call only on
/// the owning UI/render thread.
/// </remarks>
public sealed partial class FlipLayoutTable
{
    /// <summary>Default fixed capacity of concurrent FLIP-tracked elements (<c>256</c>).</summary>
    public const int DefaultCapacity = 256;

    /// <summary>Minimum position displacement in logical points required to trigger a FLIP glide.</summary>
    public const float DisplacementThresholdPt = 0.5f;

    /// <summary>Settling position threshold in logical points for FLIP spring/tween completion.</summary>
    public const float PositionEpsilonPt = 0.25f;

    /// <summary>Settling velocity threshold in logical points per second for FLIP springs.</summary>
    public const float VelocityEpsilonPtPerSec = 2.0f;

    private struct FlipSlot
    {
        public ComponentId OwnerId;
        public uint StableKey;
        public uint NodeIndex;
        public FlipLayoutSpec Spec;
        public bool InUse;
        public bool HasBaseline;
        public uint VisitedFrame;
        public float BaselineRelX;
        public float BaselineRelY;
        public float OffsetX;
        public float OffsetY;
        public double VelX;
        public double VelY;
        public float StartOffsetX;
        public float StartOffsetY;
        public float ElapsedSeconds;
        public bool IsActive;
        public bool NeedsSettleRestore;
        public bool HasBaseVisualSnapshot;
        public VisualEffect BaseVisualEffect;
        public bool BaseHadNoSnap;
    }

    private readonly int _capacity;
    private FlipSlot[]? _slots;
    private int[]? _nodeToSlot;
    private int[]? _touchedNodes;
    private int _inUseCount;
    private int _activeCount;
    private bool _isPaused;
    private bool _reducedMotion;

    /// <summary>Creates a lazy-allocated <see cref="FlipLayoutTable"/>.</summary>
    /// <param name="capacity">Maximum concurrent <c>transition-layout</c> elements (<c>&gt;= 1</c>).</param>
    public FlipLayoutTable(int capacity = DefaultCapacity)
    {
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "FlipLayoutTable capacity must be at least 1.");
        }

        _capacity = capacity;
    }

    /// <summary>Maximum concurrent FLIP-tracked elements supported by this table.</summary>
    public int Capacity => _capacity;

    /// <summary>Number of currently tracked <c>transition-layout</c> elements.</summary>
    public int TrackedCount => _inUseCount;

    /// <summary>Number of FLIP elements currently gliding toward their laid-out position.</summary>
    public int ActiveCount => _activeCount;

    /// <summary>True when at least one <c>transition-layout</c> slot is tracked (including stale slots awaiting committed-frame pruning).</summary>
    public bool HasAnyTargets => _inUseCount > 0;

    /// <summary>True when paused (e.g., <see cref="AppLifecycleState.Background"/>), freezing FLIP motion at 0% CPU.</summary>
    public bool IsPaused => _isPaused;

    /// <summary>True when OS reduced motion is active (FLIP targets snap immediately to layout).</summary>
    public bool ReducedMotion => _reducedMotion;

    /// <summary>True when unpaused and at least one FLIP glide is actively running.</summary>
    public bool HasActiveAnimations => !_isPaused && !_reducedMotion && _activeCount > 0;

    /// <summary>Pauses or resumes FLIP animation stepping without losing active offsets or velocity (0 B GC).</summary>
    public void SetPaused(bool paused) => _isPaused = paused;

    /// <summary>Enables or disables reduced-motion snapping, immediately settling any in-flight FLIP glides (0 B GC).</summary>
    public void SetReducedMotion(bool reducedMotion, IComponentHost? host = null)
    {
        if (_reducedMotion == reducedMotion)
        {
            return;
        }

        _reducedMotion = reducedMotion;
        if (!reducedMotion || _activeCount == 0 || _slots is null)
        {
            return;
        }

        FlipSlot[] slots = _slots;
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i].InUse && slots[i].IsActive)
            {
                ComponentId owner = slots[i].OwnerId;
                SettleSlot(ref slots[i]);
                host?.MarkComponentDirty(owner);
            }
        }
    }

    /// <summary>Returns <c>true</c> when at least one tracked FLIP target was emitted or rebased on <paramref name="currentFrame"/>.</summary>
    public bool HasCurrentFrameTargets(uint currentFrame)
    {
        if (_inUseCount == 0 || _slots is null)
        {
            return false;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].InUse && _slots[i].VisitedFrame == currentFrame)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Registers or refreshes a <c>transition-layout</c> target for the current render frame (0 B steady-state GC).
    /// </summary>
    public void RegisterTarget(
        ComponentId ownerId,
        uint stableKey,
        uint nodeIndex,
        in FlipLayoutSpec spec,
        uint currentFrame)
    {
        if (!ownerId.IsValid || stableKey == 0 || nodeIndex >= FrameArena.MaxNodes)
        {
            return;
        }

        EnsureAllocated();
        FlipSlot[] slots = _slots!;

        int idx = FindSlot(slots, ownerId, stableKey);
        if (idx < 0)
        {
            idx = FindFreeSlot(slots);
            if (idx < 0)
            {
                return;
            }

            ref FlipSlot created = ref slots[idx];
            created = default;
            created.OwnerId = ownerId;
            created.StableKey = stableKey;
            created.NodeIndex = nodeIndex;
            created.Spec = spec;
            created.InUse = true;
            created.VisitedFrame = currentFrame;
            _inUseCount++;
            return;
        }

        ref FlipSlot existing = ref slots[idx];
        existing.NodeIndex = nodeIndex;
        existing.Spec = spec;
        existing.VisitedFrame = currentFrame;
        // Freshly emitted node carries its true pre-FLIP VisualEffect; re-capture before patching.
        existing.HasBaseVisualSnapshot = false;
    }

    /// <summary>
    /// Advances active FLIP spring and cubic-Bézier animations by <paramref name="deltaTimeSeconds"/>
    /// and dirties owning components while in motion (including the final settle frame, 0 B GC).
    /// </summary>
    public bool Step(float deltaTimeSeconds, IComponentHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (_isPaused || _activeCount == 0 || _slots is null || !float.IsFinite(deltaTimeSeconds) || deltaTimeSeconds <= 0f)
        {
            return false;
        }

        float dt = Math.Clamp(deltaTimeSeconds, 0f, AnimationPool.MaxFrameDeltaSeconds);
        bool anyStepped = false;
        FlipSlot[] slots = _slots;

        for (int i = 0; i < slots.Length; i++)
        {
            ref FlipSlot slot = ref slots[i];
            if (!slot.InUse || !slot.IsActive)
            {
                continue;
            }

            if (slot.Spec.UseSpring)
            {
                StepSpringSlot(ref slot, dt);
            }
            else
            {
                StepTweenSlot(ref slot, dt);
            }

            host.MarkComponentDirty(slot.OwnerId);
            anyStepped = true;
        }

        return anyStepped;
    }

    internal void RollbackNodesFrom(uint minNodeIndex, uint currentFrame)
    {
        if (_inUseCount == 0 || _slots is null || currentFrame == 0)
        {
            return;
        }

        FlipSlot[] slots = _slots;
        for (int i = 0; i < slots.Length; i++)
        {
            ref FlipSlot slot = ref slots[i];
            if (slot.InUse && slot.VisitedFrame == currentFrame && slot.NodeIndex >= minNodeIndex)
            {
                if (slot.IsActive)
                {
                    _activeCount--;
                }

                slot = default;
                _inUseCount--;
            }
        }
    }

    /// <summary>Prunes FLIP slots not visited on <paramref name="currentFrame"/> (called once per committed frame, 0 B GC).</summary>
    public void PruneUnvisited(uint currentFrame)
    {
        if (_inUseCount == 0 || _slots is null)
        {
            return;
        }

        FlipSlot[] slots = _slots;
        for (int i = 0; i < slots.Length; i++)
        {
            ref FlipSlot slot = ref slots[i];
            if (!slot.InUse || slot.VisitedFrame == currentFrame)
            {
                continue;
            }

            if (slot.IsActive)
            {
                _activeCount--;
            }

            slot = default;
            _inUseCount--;
        }
    }

    /// <summary>
    /// Rebases tracked FLIP <see cref="ElementNode"/> indices for a memoized clean child component
    /// so clean siblings shifted by parent insertions/reorders still FLIP-glide on the same frame (0 B GC).
    /// </summary>
    public void RebaseForComponent(ComponentId ownerId, long nodeDelta, uint currentFrame)
    {
        if (_inUseCount == 0 || _slots is null || !ownerId.IsValid)
        {
            return;
        }

        FlipSlot[] slots = _slots;
        for (int i = 0; i < slots.Length; i++)
        {
            ref FlipSlot slot = ref slots[i];
            if (!slot.InUse || slot.OwnerId != ownerId)
            {
                continue;
            }

            long rebased = slot.NodeIndex + nodeDelta;
            if ((ulong)rebased < FrameArena.MaxNodes)
            {
                slot.NodeIndex = (uint)rebased;
                slot.VisitedFrame = currentFrame;
            }
        }
    }

    /// <summary>Releases all FLIP slots owned by an unmounted component (0 B GC).</summary>
    public void ReleaseForComponent(ComponentId ownerId)
    {
        if (_inUseCount == 0 || _slots is null || !ownerId.IsValid)
        {
            return;
        }

        FlipSlot[] slots = _slots;
        for (int i = 0; i < slots.Length; i++)
        {
            ref FlipSlot slot = ref slots[i];
            if (!slot.InUse || slot.OwnerId != ownerId)
            {
                continue;
            }

            if (slot.IsActive)
            {
                _activeCount--;
            }

            slot = default;
            _inUseCount--;
        }
    }

    /// <summary>Clears all tracked FLIP slots (0 B GC).</summary>
    public void Clear()
    {
        if (_slots is not null && _inUseCount > 0)
        {
            Array.Clear(_slots, 0, _slots.Length);
        }

        _inUseCount = 0;
        _activeCount = 0;
    }

    private void EnsureAllocated()
    {
        if (_slots is not null)
        {
            return;
        }

        _slots = new FlipSlot[_capacity];
        _nodeToSlot = new int[FrameArena.MaxNodes];
        Array.Fill(_nodeToSlot, -1);
        _touchedNodes = new int[_capacity];
    }

    private static int FindSlot(FlipSlot[] slots, ComponentId ownerId, uint stableKey)
    {
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i].InUse && slots[i].OwnerId == ownerId && slots[i].StableKey == stableKey)
            {
                return i;
            }
        }

        return -1;
    }

    private static int FindFreeSlot(FlipSlot[] slots)
    {
        for (int i = 0; i < slots.Length; i++)
        {
            if (!slots[i].InUse)
            {
                return i;
            }
        }

        return -1;
    }

    private void StepSpringSlot(ref FlipSlot slot, float dt)
    {
        SpringConfig cfg = slot.Spec.Spring.Sanitize();
        double stiffness = cfg.Stiffness;
        double damping = cfg.Damping;
        double invMass = 1.0 / cfg.Mass;
        double x = slot.OffsetX;
        double y = slot.OffsetY;
        double vx = slot.VelX;
        double vy = slot.VelY;

        float remaining = dt;
        while (remaining > 0f)
        {
            float subDt = MathF.Min(remaining, AnimationPool.MaxSubStepSeconds);
            remaining -= subDt;

            double ax = ((-stiffness * x) - (damping * vx)) * invMass;
            vx += ax * subDt;
            x += vx * subDt;

            double ay = ((-stiffness * y) - (damping * vy)) * invMass;
            vy += ay * subDt;
            y += vy * subDt;
        }

        if (Math.Abs(x) <= PositionEpsilonPt &&
            Math.Abs(y) <= PositionEpsilonPt &&
            Math.Abs(vx) <= VelocityEpsilonPtPerSec &&
            Math.Abs(vy) <= VelocityEpsilonPtPerSec)
        {
            SettleSlot(ref slot);
            return;
        }

        slot.OffsetX = (float)x;
        slot.OffsetY = (float)y;
        slot.VelX = vx;
        slot.VelY = vy;
    }

    private void StepTweenSlot(ref FlipSlot slot, float dt)
    {
        float duration = slot.Spec.DurationSeconds;
        if (duration <= 1e-5f)
        {
            SettleSlot(ref slot);
            return;
        }

        slot.ElapsedSeconds += dt;
        float progress = slot.ElapsedSeconds / duration;
        if (progress >= 1f)
        {
            SettleSlot(ref slot);
            return;
        }

        float eased = slot.Spec.Curve.Evaluate(progress);
        float remainingFactor = 1f - eased;
        slot.OffsetX = slot.StartOffsetX * remainingFactor;
        slot.OffsetY = slot.StartOffsetY * remainingFactor;
        slot.VelX = 0.0;
        slot.VelY = 0.0;
    }

    private void SettleSlot(ref FlipSlot slot)
    {
        slot.OffsetX = 0f;
        slot.OffsetY = 0f;
        slot.VelX = 0.0;
        slot.VelY = 0.0;
        slot.StartOffsetX = 0f;
        slot.StartOffsetY = 0f;
        slot.ElapsedSeconds = 0f;
        slot.NeedsSettleRestore = true;
        if (slot.IsActive)
        {
            slot.IsActive = false;
            _activeCount--;
        }
    }
}
