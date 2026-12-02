namespace Ravia;

/// <summary>
/// Keyspace discriminator preventing user imperative animation keys (e.g., <c>UseSpring(selfId, 1u)</c>)
/// from colliding with compiler-generated element <c>StableKey</c> transition or preset loop keys.
/// </summary>
internal enum AnimationSlotScope : byte
{
    Imperative = 0,
    Transition = 1,
    PresetLoop = 2,
}

/// <summary>
/// Fixed-size, zero-GC pre-allocated animation pool stepped strictly by vsync <c>deltaTime</c>,
/// supporting damped harmonic springs with velocity handoff, timed cubic-Bézier tweens,
/// looping curves with unmount/hide/background auto-pause, semantic <see cref="ColorToken"/>
/// interpolation, and lazy-slot declarative Tailwind transitions.
/// </summary>
/// <remarks>
/// Never allocates timers or managed heap objects on the render/animation hot path. Not thread-safe;
/// call only on the owning UI thread.
/// </remarks>
public sealed partial class AnimationPool
{
    /// <summary>Default fixed scalar slot capacity (<c>256</c> concurrent springs/tweens/loops).</summary>
    public const int DefaultCapacity = 256;

    /// <summary>Default fixed color slot capacity (<c>128</c> concurrent color transitions).</summary>
    public const int DefaultColorCapacity = 128;

    /// <summary>Default fixed declarative transition snapshot capacity (<c>256</c> transitioning elements).</summary>
    public const int DefaultSnapshotCapacity = 256;

    /// <summary>Maximum frame delta accepted per step (<c>50 ms</c>) to guard against sleep/debugger spikes.</summary>
    public const float MaxFrameDeltaSeconds = 0.05f;

    /// <summary>Maximum physics integration sub-step (<c>1/240 s</c>) for unconditional stability at 60/120 Hz.</summary>
    public const float MaxSubStepSeconds = 1f / 240f;

    private readonly AnimationSlot[] _slots;
    private readonly ColorAnimationSlot[] _colorSlots;
    private readonly TransitionSnapshotSlot[] _snapshotSlots;
    private int _allocatedCount;
    private int _activeCount;
    private int _allocatedColorCount;
    private int _activeColorCount;
    private int _allocatedSnapshotCount;
    private ulong _accessSeq;
    private uint _currentFrame;
    private bool _isPaused;

    /// <summary>Creates a fixed-size <see cref="AnimationPool"/>.</summary>
    /// <param name="capacity">Fixed number of scalar animation slots (<c>&gt;= 1</c>).</param>
    /// <param name="colorCapacity">Fixed number of color animation slots (<c>&gt;= 1</c>).</param>
    /// <param name="snapshotCapacity">Fixed number of declarative transition snapshot slots (<c>&gt;= 1</c>).</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when any capacity is less than 1.</exception>
    public AnimationPool(
        int capacity = DefaultCapacity,
        int colorCapacity = DefaultColorCapacity,
        int snapshotCapacity = DefaultSnapshotCapacity)
    {
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "AnimationPool capacity must be at least 1.");
        }

        if (colorCapacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(colorCapacity), "Color animation capacity must be at least 1.");
        }

        if (snapshotCapacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(snapshotCapacity), "Transition snapshot capacity must be at least 1.");
        }

        _slots = new AnimationSlot[capacity];
        _colorSlots = new ColorAnimationSlot[colorCapacity];
        _snapshotSlots = new TransitionSnapshotSlot[snapshotCapacity];
    }

    /// <summary>Total fixed capacity of scalar animation slots.</summary>
    public int Capacity => _slots.Length;

    /// <summary>Number of currently allocated scalar slots (active + settled).</summary>
    public int AllocatedCount => _allocatedCount;

    /// <summary>Number of currently animating scalar and color slots (when <c>0</c>, the host returns to <c>0.0%</c> idle CPU).</summary>
    public int ActiveCount => _activeCount + _activeColorCount;

    /// <summary>True when paused (e.g., <see cref="AppLifecycleState.Background"/>), freezing elapsed phases with 0 CPU.</summary>
    public bool IsPaused => _isPaused;

    /// <summary>True when unpaused and at least one scalar or color animation is currently active.</summary>
    public bool HasActiveAnimations => !_isPaused && (_activeCount > 0 || _activeColorCount > 0);

    /// <summary>True when at least one <see cref="ColorToken"/> transition is actively interpolating (even while paused/backgrounded so theme swaps still invalidate owners).</summary>
    public bool HasActiveColorAnimations => _activeColorCount > 0;

    /// <summary>Pauses or resumes animation stepping without losing elapsed phase or velocity (0 B GC).</summary>
    public void SetPaused(bool paused) => _isPaused = paused;

    /// <summary>Records the active render frame counter for unvisited loop/transition pruning (0 B GC).</summary>
    public void BeginFrame(uint frameId) => _currentFrame = frameId;

    /// <summary>
    /// Reads or retargets the keyed spring owned by <paramref name="ownerId"/> with zero GC allocation.
    /// </summary>
    public float UseSpring(
        ComponentId ownerId,
        uint key,
        float target,
        in SpringConfig config,
        out bool isAnimating) =>
        UseSpringCore(ownerId, AnimationSlotScope.Imperative, key, channel: 0, target, in config, pruneOnUnvisited: false, out isAnimating);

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
        int idx = FindSlot(ownerId, AnimationSlotScope.Imperative, key, channel: 0);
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
        slot = default;
        slot.OwnerId = ownerId;
        slot.Scope = AnimationSlotScope.Imperative;
        slot.Kind = AnimationSlotKind.Spring;
        slot.Key = key;
        slot.Value = value;
        slot.Target = value;
        slot.SpringConfig = cfg;
        slot.LastAccessSeq = seq;
        slot.VisitedFrame = _currentFrame;
        slot.IsAllocated = true;
    }

    /// <summary>
    /// Injects <paramref name="velocity"/> (units/sec) onto an existing imperative spring slot without resetting its position (0 B GC).
    /// </summary>
    public void SetSpringVelocity(ComponentId ownerId, uint key, float velocity)
    {
        if (!ownerId.IsValid || !float.IsFinite(velocity))
        {
            return;
        }

        int idx = FindSlot(ownerId, AnimationSlotScope.Imperative, key, channel: 0);
        if (idx < 0)
        {
            return;
        }

        ref AnimationSlot slot = ref _slots[idx];
        slot.Velocity = velocity;
        slot.LastAccessSeq = ++_accessSeq;
        slot.VisitedFrame = _currentFrame;
        SpringConfig cfg = slot.SpringConfig.Sanitize();
        bool moving = Math.Abs(slot.Value - slot.Target) > cfg.PositionEpsilon ||
                      Math.Abs(slot.Velocity) > cfg.VelocityEpsilon;
        if (moving && !slot.IsActive)
        {
            slot.IsActive = true;
            _activeCount++;
        }
    }

    /// <summary>
    /// Launches or interrupts an imperative spring from <paramref name="fromValue"/> toward <paramref name="target"/>
    /// carrying <paramref name="initialVelocity"/> (gesture-release velocity handoff, 0 B GC).
    /// </summary>
    public void KickSpring(
        ComponentId ownerId,
        uint key,
        float fromValue,
        float target,
        float initialVelocity,
        in SpringConfig config)
    {
        if (!ownerId.IsValid || !float.IsFinite(fromValue) || !float.IsFinite(target) || !float.IsFinite(initialVelocity))
        {
            return;
        }

        SpringConfig cfg = config.Sanitize();
        ulong seq = ++_accessSeq;
        int idx = FindSlot(ownerId, AnimationSlotScope.Imperative, key, channel: 0);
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

        bool active = Math.Abs((double)fromValue - target) > cfg.PositionEpsilon ||
                      Math.Abs((double)initialVelocity) > cfg.VelocityEpsilon;

        ref AnimationSlot slot = ref _slots[idx];
        slot = default;
        slot.OwnerId = ownerId;
        slot.Scope = AnimationSlotScope.Imperative;
        slot.Kind = AnimationSlotKind.Spring;
        slot.Key = key;
        slot.Value = active ? fromValue : target;
        slot.Target = target;
        slot.Velocity = active ? initialVelocity : 0.0;
        slot.SpringConfig = cfg;
        slot.LastAccessSeq = seq;
        slot.VisitedFrame = _currentFrame;
        slot.IsActive = active;
        slot.IsAllocated = true;
        if (active)
        {
            _activeCount++;
        }
    }

    /// <summary>
    /// Reads or smoothly retargets a timed cubic-Bézier tween owned by <paramref name="ownerId"/> (0 B GC).
    /// </summary>
    public float UseTween(
        ComponentId ownerId,
        uint key,
        float target,
        float durationSeconds,
        in EasingCurve curve,
        out bool isAnimating) =>
        UseTweenCore(ownerId, AnimationSlotScope.Imperative, key, channel: 0, target, durationSeconds, in curve, pruneOnUnvisited: false, out isAnimating);

    /// <summary>Reads or smoothly retargets a timed cubic-Bézier tween owned by <paramref name="ownerId"/> (0 B GC).</summary>
    public float UseTween(
        ComponentId ownerId,
        uint key,
        float target,
        float durationSeconds,
        in EasingCurve curve) =>
        UseTween(ownerId, key, target, durationSeconds, in curve, out _);

    /// <summary>Sets a tween's initial or snapped value immediately without animating (0 B GC).</summary>
    public void SetTweenValue(ComponentId ownerId, uint key, float value)
    {
        if (!ownerId.IsValid || !float.IsFinite(value))
        {
            return;
        }

        ulong seq = ++_accessSeq;
        int idx = FindSlot(ownerId, AnimationSlotScope.Imperative, key, channel: 0);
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
        slot = default;
        slot.OwnerId = ownerId;
        slot.Scope = AnimationSlotScope.Imperative;
        slot.Kind = AnimationSlotKind.Tween;
        slot.Key = key;
        slot.StartValue = value;
        slot.Value = value;
        slot.Target = value;
        slot.LastAccessSeq = seq;
        slot.VisitedFrame = _currentFrame;
        slot.IsAllocated = true;
    }

    /// <summary>
    /// Reads a continuous looping value between <paramref name="from"/> and <paramref name="to"/>
    /// with automatic pruning when unvisited or unmounted and auto-pause when backgrounded (0 B GC).
    /// </summary>
    public float UseLoop(
        ComponentId ownerId,
        uint key,
        float from,
        float to,
        float periodSeconds,
        in EasingCurve curve,
        LoopMode mode,
        out bool isAnimating)
    {
        if (!ownerId.IsValid || !float.IsFinite(from) || !float.IsFinite(to))
        {
            isAnimating = false;
            return float.IsFinite(from) ? from : 0f;
        }

        float phase = UseLoopPhaseCore(ownerId, AnimationSlotScope.Imperative, key, channel: 0, periodSeconds, mode, out isAnimating);
        float eased = curve.Evaluate(phase);
        return from + ((to - from) * eased);
    }

    /// <summary>Reads a continuous looping value between <paramref name="from"/> and <paramref name="to"/> (0 B GC).</summary>
    public float UseLoop(
        ComponentId ownerId,
        uint key,
        float from,
        float to,
        float periodSeconds,
        in EasingCurve curve,
        LoopMode mode) =>
        UseLoop(ownerId, key, from, to, periodSeconds, in curve, mode, out _);

    /// <summary>
    /// Reads a normalized <c>[0, 1]</c> loop phase for <paramref name="ownerId"/> (automatically
    /// pruned when unvisited/unmounted and paused when backgrounded, 0 B GC).
    /// </summary>
    public float UseLoopPhase(
        ComponentId ownerId,
        uint key,
        float periodSeconds,
        LoopMode mode,
        out bool isAnimating) =>
        UseLoopPhaseCore(ownerId, AnimationSlotScope.Imperative, key, channel: 0, periodSeconds, mode, out isAnimating);

    /// <summary>
    /// Reads a normalized <c>[0, 1]</c> loop phase for <paramref name="ownerId"/> (automatically
    /// pruned when unvisited/unmounted and paused when backgrounded, 0 B GC).
    /// </summary>
    public float UseLoopPhase(
        ComponentId ownerId,
        uint key,
        float periodSeconds,
        LoopMode mode) =>
        UseLoopPhaseCore(ownerId, AnimationSlotScope.Imperative, key, channel: 0, periodSeconds, mode, out _);

    /// <summary>
    /// Advances all active springs, tweens, loops, and color transitions by <paramref name="deltaTimeSeconds"/>
    /// and marks owning components dirty on <paramref name="host"/> (0 B GC).
    /// </summary>
    public bool Step(float deltaTimeSeconds, IComponentHost? host = null)
    {
        if (_isPaused || (_activeCount <= 0 && _activeColorCount <= 0) ||
            !float.IsFinite(deltaTimeSeconds) || deltaTimeSeconds <= 0f)
        {
            return false;
        }

        float dt = Math.Clamp(deltaTimeSeconds, 0f, MaxFrameDeltaSeconds);
        int subSteps = Math.Max(1, (int)MathF.Ceiling(dt / MaxSubStepSeconds));
        double subDt = (double)dt / subSteps;
        bool anyStepped = false;

        if (_activeCount > 0)
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                ref AnimationSlot slot = ref _slots[i];
                if (!slot.IsAllocated || !slot.IsActive)
                {
                    continue;
                }

                anyStepped = true;
                switch (slot.Kind)
                {
                    case AnimationSlotKind.Spring:
                        StepSpringSlot(ref slot, subSteps, subDt);
                        break;
                    case AnimationSlotKind.Tween:
                        StepTweenSlot(ref slot, dt);
                        break;
                    case AnimationSlotKind.Loop:
                        StepLoopSlot(ref slot, dt);
                        break;
                }

                host?.MarkComponentDirty(slot.OwnerId);
            }
        }

        if (_activeColorCount > 0)
        {
            anyStepped |= StepColorSlots(dt, host);
        }

        return anyStepped;
    }

    /// <summary>Touches all animation and transition slots owned by a memoized component so they survive pruning (0 B GC).</summary>
    public void TouchForComponent(ComponentId ownerId, uint currentFrame)
    {
        if (!ownerId.IsValid)
        {
            return;
        }

        if (_allocatedCount > 0)
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].IsAllocated && _slots[i].OwnerId == ownerId)
                {
                    _slots[i].VisitedFrame = currentFrame;
                }
            }
        }

        TouchColorAndSnapshotSlots(ownerId, currentFrame);
    }

    /// <summary>
    /// Prunes unvisited looping slots, declarative transition snapshots, and transition-owned child
    /// slots not visited during <paramref name="currentFrame"/> so hidden elements return immediately to 0.0% idle CPU (0 B GC).
    /// </summary>
    public int PruneUnvisited(uint currentFrame)
    {
        if (currentFrame == 0)
        {
            return 0;
        }

        int pruned = 0;
        if (_allocatedCount > 0)
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                ref AnimationSlot slot = ref _slots[i];
                if (!slot.IsAllocated || !slot.PruneOnUnvisited || slot.VisitedFrame == currentFrame)
                {
                    continue;
                }

                if (slot.IsActive)
                {
                    _activeCount--;
                }

                slot = default;
                _allocatedCount--;
                pruned++;
            }
        }

        pruned += PruneUnvisitedColorAndSnapshotSlots(currentFrame);
        return pruned;
    }

    /// <summary>Releases all scalar, color, and transition snapshot slots owned by <paramref name="ownerId"/> on unmount.</summary>
    public int ReleaseForComponent(ComponentId ownerId)
    {
        if (!ownerId.IsValid)
        {
            return 0;
        }

        int released = 0;
        if (_allocatedCount > 0)
        {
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
        }

        released += ReleaseColorAndSnapshotSlotsForComponent(ownerId);
        return released;
    }

    /// <summary>Clears all allocated and active scalar, color, and transition snapshot slots.</summary>
    public void Clear()
    {
        Array.Clear(_slots);
        Array.Clear(_colorSlots);
        Array.Clear(_snapshotSlots);
        _allocatedCount = 0;
        _activeCount = 0;
        _allocatedColorCount = 0;
        _activeColorCount = 0;
        _allocatedSnapshotCount = 0;
    }

    private float UseSpringCore(
        ComponentId ownerId,
        AnimationSlotScope scope,
        uint key,
        byte channel,
        float target,
        in SpringConfig config,
        bool pruneOnUnvisited,
        out bool isAnimating)
    {
        if (!ownerId.IsValid || !float.IsFinite(target))
        {
            isAnimating = false;
            return float.IsFinite(target) ? target : 0f;
        }

        SpringConfig cfg = config.Sanitize();
        ulong seq = ++_accessSeq;
        int idx = FindSlot(ownerId, scope, key, channel);
        if (idx >= 0)
        {
            ref AnimationSlot slot = ref _slots[idx];
            slot.LastAccessSeq = seq;
            slot.VisitedFrame = _currentFrame;
            slot.Kind = AnimationSlotKind.Spring;
            slot.SpringConfig = cfg;
            slot.PruneOnUnvisited = pruneOnUnvisited;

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
            isAnimating = false;
            return target;
        }

        ref AnimationSlot created = ref _slots[freeIdx];
        created = default;
        created.OwnerId = ownerId;
        created.Scope = scope;
        created.Kind = AnimationSlotKind.Spring;
        created.Channel = channel;
        created.Key = key;
        created.Value = target;
        created.Target = target;
        created.SpringConfig = cfg;
        created.LastAccessSeq = seq;
        created.VisitedFrame = _currentFrame;
        created.PruneOnUnvisited = pruneOnUnvisited;
        created.IsAllocated = true;

        isAnimating = false;
        return target;
    }

    private float UseTweenCore(
        ComponentId ownerId,
        AnimationSlotScope scope,
        uint key,
        byte channel,
        float target,
        float durationSeconds,
        in EasingCurve curve,
        bool pruneOnUnvisited,
        out bool isAnimating)
    {
        if (!ownerId.IsValid || !float.IsFinite(target))
        {
            isAnimating = false;
            return float.IsFinite(target) ? target : 0f;
        }

        float dur = float.IsFinite(durationSeconds) && durationSeconds > 0f ? durationSeconds : 0f;
        ulong seq = ++_accessSeq;
        int idx = FindSlot(ownerId, scope, key, channel);
        if (idx >= 0)
        {
            ref AnimationSlot slot = ref _slots[idx];
            slot.LastAccessSeq = seq;
            slot.VisitedFrame = _currentFrame;
            slot.Kind = AnimationSlotKind.Tween;
            slot.Curve = curve;
            slot.PruneOnUnvisited = pruneOnUnvisited;

            if (Math.Abs((double)target - slot.Target) > 1e-5)
            {
                if (dur <= 0f)
                {
                    slot.StartValue = target;
                    slot.Value = target;
                    slot.Target = target;
                    slot.Elapsed = 0f;
                    slot.Duration = 0f;
                    if (slot.IsActive)
                    {
                        slot.IsActive = false;
                        _activeCount--;
                    }
                }
                else
                {
                    slot.StartValue = slot.Value;
                    slot.Target = target;
                    slot.Elapsed = 0f;
                    slot.Duration = dur;
                    if (!slot.IsActive)
                    {
                        slot.IsActive = true;
                        _activeCount++;
                    }
                }
            }

            isAnimating = slot.IsActive;
            return (float)slot.Value;
        }

        int freeIdx = AcquireSlotIndex();
        if (freeIdx < 0)
        {
            isAnimating = false;
            return target;
        }

        ref AnimationSlot created = ref _slots[freeIdx];
        created = default;
        created.OwnerId = ownerId;
        created.Scope = scope;
        created.Kind = AnimationSlotKind.Tween;
        created.Channel = channel;
        created.Key = key;
        created.StartValue = target;
        created.Value = target;
        created.Target = target;
        created.Duration = dur;
        created.Curve = curve;
        created.LastAccessSeq = seq;
        created.VisitedFrame = _currentFrame;
        created.PruneOnUnvisited = pruneOnUnvisited;
        created.IsAllocated = true;

        isAnimating = false;
        return target;
    }

    private float UseLoopPhaseCore(
        ComponentId ownerId,
        AnimationSlotScope scope,
        uint key,
        byte channel,
        float periodSeconds,
        LoopMode mode,
        out bool isAnimating)
    {
        if (!ownerId.IsValid)
        {
            isAnimating = false;
            return 0f;
        }

        if (!float.IsFinite(periodSeconds) || periodSeconds <= 0f)
        {
            int existing = FindSlot(ownerId, scope, key, channel);
            if (existing >= 0)
            {
                ReleaseSlotAt(existing);
            }

            isAnimating = false;
            return 0f;
        }

        ulong seq = ++_accessSeq;
        int idx = FindSlot(ownerId, scope, key, channel);
        if (idx >= 0)
        {
            ref AnimationSlot slot = ref _slots[idx];
            slot.LastAccessSeq = seq;
            slot.VisitedFrame = _currentFrame;
            slot.Kind = AnimationSlotKind.Loop;
            slot.Duration = periodSeconds;
            slot.LoopMode = mode;
            slot.PruneOnUnvisited = true;
            if (!slot.IsActive && mode != LoopMode.Once)
            {
                slot.IsActive = true;
                _activeCount++;
            }

            isAnimating = slot.IsActive && !_isPaused;
            return (float)slot.Value;
        }

        int freeIdx = AcquireSlotIndex();
        if (freeIdx < 0)
        {
            isAnimating = false;
            return 0f;
        }

        ref AnimationSlot created = ref _slots[freeIdx];
        created = default;
        created.OwnerId = ownerId;
        created.Scope = scope;
        created.Kind = AnimationSlotKind.Loop;
        created.Channel = channel;
        created.Key = key;
        created.Duration = periodSeconds;
        created.LoopMode = mode;
        created.LastAccessSeq = seq;
        created.VisitedFrame = _currentFrame;
        created.PruneOnUnvisited = true;
        created.IsActive = true;
        created.IsAllocated = true;
        _activeCount++;

        isAnimating = !_isPaused;
        return 0f;
    }

    private void StepSpringSlot(ref AnimationSlot slot, int subSteps, double subDt)
    {
        SpringConfig cfg = slot.SpringConfig.Sanitize();
        double x = slot.Value;
        double v = slot.Velocity;
        double target = slot.Target;
        double stiffness = cfg.Stiffness;
        double damping = cfg.Damping;
        double invMass = 1.0 / cfg.Mass;

        for (int s = 0; s < subSteps; s++)
        {
            double displacement = x - target;
            double accel = ((-stiffness * displacement) - (damping * v)) * invMass;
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
    }

    private void StepTweenSlot(ref AnimationSlot slot, float dt)
    {
        slot.Elapsed += dt;
        if (slot.Duration <= 0f || slot.Elapsed >= slot.Duration)
        {
            slot.Value = slot.Target;
            slot.Elapsed = slot.Duration;
            slot.IsActive = false;
            _activeCount--;
            return;
        }

        float t = Math.Clamp(slot.Elapsed / slot.Duration, 0f, 1f);
        float eased = slot.Curve.Evaluate(t);
        slot.Value = slot.StartValue + ((slot.Target - slot.StartValue) * eased);
    }

    private void StepLoopSlot(ref AnimationSlot slot, float dt)
    {
        if (slot.Duration <= 0f)
        {
            slot.Value = 0.0;
            slot.IsActive = false;
            _activeCount--;
            return;
        }

        slot.Elapsed += dt;
        switch (slot.LoopMode)
        {
            case LoopMode.Once:
                if (slot.Elapsed >= slot.Duration)
                {
                    slot.Elapsed = slot.Duration;
                    slot.Value = 1.0;
                    slot.IsActive = false;
                    _activeCount--;
                }
                else
                {
                    slot.Value = Math.Clamp(slot.Elapsed / slot.Duration, 0f, 1f);
                }

                break;

            case LoopMode.PingPong:
                float cycle = slot.Duration * 2f;
                float mod = slot.Elapsed % cycle;
                slot.Elapsed = mod;
                slot.Value = mod <= slot.Duration
                    ? mod / slot.Duration
                    : 1f - ((mod - slot.Duration) / slot.Duration);
                break;

            default: // LoopMode.Repeat
                float wrapped = slot.Elapsed % slot.Duration;
                slot.Elapsed = wrapped;
                slot.Value = wrapped / slot.Duration;
                break;
        }
    }

    private int FindSlot(ComponentId ownerId, AnimationSlotScope scope, uint key, byte channel)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            ref readonly AnimationSlot slot = ref _slots[i];
            if (slot.IsAllocated &&
                slot.OwnerId == ownerId &&
                slot.Scope == scope &&
                slot.Key == key &&
                slot.Channel == channel)
            {
                return i;
            }
        }

        return -1;
    }

    private void ReleaseSlotAt(int idx)
    {
        if (idx < 0 || idx >= _slots.Length || !_slots[idx].IsAllocated)
        {
            return;
        }

        if (_slots[idx].IsActive)
        {
            _activeCount--;
        }

        _slots[idx] = default;
        _allocatedCount--;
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

    private enum AnimationSlotKind : byte
    {
        Spring = 0,
        Tween = 1,
        Loop = 2,
    }

    private struct AnimationSlot
    {
        public ComponentId OwnerId;
        public AnimationSlotScope Scope;
        public AnimationSlotKind Kind;
        public byte Channel;
        public LoopMode LoopMode;
        public uint Key;
        public double StartValue;
        public double Value;
        public double Target;
        public double Velocity;
        public float Elapsed;
        public float Duration;
        public SpringConfig SpringConfig;
        public EasingCurve Curve;
        public ulong LastAccessSeq;
        public uint VisitedFrame;
        public bool PruneOnUnvisited;
        public bool IsActive;
        public bool IsAllocated;
    }
}
