namespace Ravia;

/// <summary>
/// Pre-allocated, zero-GC pool of active SDF Material tap-ripples owned by <see cref="ComponentHost"/>.
/// Expands from normalized tap coordinates while pressed, fades cleanly on release/cancel, pauses in
/// background, and returns to <c>0.0%</c> idle CPU the instant all active ripples fade out.
/// </summary>
public sealed class RipplePool
{
    /// <summary>Default fixed concurrent ripple slot capacity (<c>32</c>).</summary>
    public const int DefaultCapacity = 32;

    /// <summary>Duration of the initial circular expansion phase in seconds (<c>220 ms</c>).</summary>
    public const float ExpandDurationSeconds = 0.22f;

    /// <summary>Duration of the initial opacity ramp-in in seconds (<c>75 ms</c>).</summary>
    public const float FadeInDurationSeconds = 0.075f;

    /// <summary>Duration of the post-release fade-out phase in seconds (<c>260 ms</c>).</summary>
    public const float FadeOutDurationSeconds = 0.26f;

    /// <summary>Peak ripple opacity multiplier while held (<c>0.22</c>).</summary>
    public const float DefaultMaxAlpha = 0.22f;

    /// <summary>Default anti-aliased edge feather in logical points.</summary>
    public const float DefaultSoftnessPt = 10f;

    private struct RippleSlot
    {
        public ComponentId OwnerId;
        public uint StableKey;
        public float OriginU;
        public float OriginV;
        public float MaxRadiusPt;
        public float ExpandElapsed;
        public float FadeOutElapsed;
        public float ReleaseAlpha;
        public float CurrentRadiusPt;
        public float CurrentAlpha;
        public bool IsHeld;
        public bool IsActive;
        public ulong Sequence;
    }

    private readonly RippleSlot[] _slots;
    private int _activeCount;
    private ulong _seq;
    private bool _isPaused;

    /// <summary>Creates a fixed-size <see cref="RipplePool"/>.</summary>
    public RipplePool(int capacity = DefaultCapacity)
    {
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity));
        }

        _slots = new RippleSlot[capacity];
    }

    /// <summary>Number of currently active ripples.</summary>
    public int ActiveCount => _activeCount;

    /// <summary>True when unpaused and at least one ripple is currently expanding or fading.</summary>
    public bool HasActiveRipples => !_isPaused && _activeCount > 0;

    /// <summary>True when stepping is paused (e.g., <see cref="AppLifecycleState.Background"/>).</summary>
    public bool IsPaused => _isPaused;

    /// <summary>Pauses or resumes ripple stepping without losing active state (0 B GC).</summary>
    public void SetPaused(bool paused) => _isPaused = paused;

    /// <summary>
    /// Spawns a new expanding ripple targeting (<paramref name="ownerId"/>, <paramref name="stableKey"/>)
    /// at normalized box coordinates (<paramref name="originU"/>, <paramref name="originV"/>) (0 B GC).
    /// </summary>
    public void Trigger(
        ComponentId ownerId,
        uint stableKey,
        float originU,
        float originV,
        float maxRadiusPt,
        bool startHeld,
        ComponentHost? host = null)
    {
        if (!ownerId.IsValid || stableKey == 0)
        {
            return;
        }

        int idx = AcquireSlotIndex();
        ref RippleSlot slot = ref _slots[idx];
        bool wasActive = slot.IsActive;
        slot = new RippleSlot
        {
            OwnerId = ownerId,
            StableKey = stableKey,
            OriginU = float.IsFinite(originU) ? Math.Clamp(originU, 0f, 1f) : 0.5f,
            OriginV = float.IsFinite(originV) ? Math.Clamp(originV, 0f, 1f) : 0.5f,
            MaxRadiusPt = float.IsFinite(maxRadiusPt) && maxRadiusPt > 1f ? maxRadiusPt : 48f,
            ExpandElapsed = 0f,
            FadeOutElapsed = 0f,
            ReleaseAlpha = DefaultMaxAlpha,
            CurrentRadiusPt = 1f,
            CurrentAlpha = 0.04f,
            IsHeld = startHeld,
            IsActive = true,
            Sequence = ++_seq,
        };
        if (!wasActive)
        {
            _activeCount++;
        }

        host?.MarkComponentDirty(ownerId);
    }

    /// <summary>Releases any held ripples targeting (<paramref name="ownerId"/>, <paramref name="stableKey"/>) into fade-out (0 B GC).</summary>
    public void Release(ComponentId ownerId, uint stableKey, ComponentHost? host = null)
    {
        if (_activeCount == 0 || !ownerId.IsValid || stableKey == 0)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            ref RippleSlot slot = ref _slots[i];
            if (slot.IsActive && slot.IsHeld && slot.OwnerId == ownerId && slot.StableKey == stableKey)
            {
                slot.IsHeld = false;
                slot.FadeOutElapsed = 0f;
                slot.ReleaseAlpha = MathF.Max(slot.CurrentAlpha, DefaultMaxAlpha);
                host?.MarkComponentDirty(ownerId);
            }
        }
    }

    /// <summary>Releases all currently held ripples into fade-out (e.g., on pointer up/cancel or window resign-key).</summary>
    public void ReleaseAllHeld(ComponentHost? host = null)
    {
        if (_activeCount == 0)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            ref RippleSlot slot = ref _slots[i];
            if (slot.IsActive && slot.IsHeld)
            {
                slot.IsHeld = false;
                slot.FadeOutElapsed = 0f;
                slot.ReleaseAlpha = MathF.Max(slot.CurrentAlpha, DefaultMaxAlpha);
                host?.MarkComponentDirty(slot.OwnerId);
            }
        }
    }

    /// <summary>Advances all active ripples by <paramref name="deltaTimeSeconds"/> and dirties their owning components (0 B GC).</summary>
    public bool Step(float deltaTimeSeconds, ComponentHost host)
    {
        if (_isPaused || _activeCount == 0 || !float.IsFinite(deltaTimeSeconds) || deltaTimeSeconds <= 0f)
        {
            return false;
        }

        float dt = Math.Min(deltaTimeSeconds, AnimationPool.MaxFrameDeltaSeconds);
        bool anyStepped = false;

        for (int i = 0; i < _slots.Length; i++)
        {
            ref RippleSlot slot = ref _slots[i];
            if (!slot.IsActive)
            {
                continue;
            }

            if (!host.IsMounted(slot.OwnerId))
            {
                slot = default;
                _activeCount--;
                continue;
            }

            anyStepped = true;
            slot.ExpandElapsed += dt;
            float expandT = Math.Clamp(slot.ExpandElapsed / ExpandDurationSeconds, 0f, 1f);
            float easedExpand = EasingCurve.EaseOut.Evaluate(expandT);
            slot.CurrentRadiusPt = MathF.Max(1f, slot.MaxRadiusPt * easedExpand);

            if (slot.IsHeld)
            {
                float fadeInT = Math.Clamp(slot.ExpandElapsed / FadeInDurationSeconds, 0f, 1f);
                slot.CurrentAlpha = DefaultMaxAlpha * fadeInT;
            }
            else
            {
                slot.FadeOutElapsed += dt;
                float fadeOutT = Math.Clamp(slot.FadeOutElapsed / FadeOutDurationSeconds, 0f, 1f);
                float easedOut = EasingCurve.EaseOut.Evaluate(fadeOutT);
                slot.CurrentAlpha = slot.ReleaseAlpha * (1f - easedOut);
                if (fadeOutT >= 1f && expandT >= 1f)
                {
                    ComponentId finishedOwner = slot.OwnerId;
                    slot = default;
                    _activeCount--;
                    host.MarkComponentDirty(finishedOwner);
                    continue;
                }
            }

            host.MarkComponentDirty(slot.OwnerId);
        }

        return anyStepped;
    }

    /// <summary>
    /// Emits all active ripples matching (<paramref name="ownerId"/>, <paramref name="stableKey"/>) into
    /// <paramref name="dest"/> targeting <paramref name="targetNodeIndex"/> with <paramref name="color"/> (0 B GC).
    /// </summary>
    internal int CopyActiveForNode(
        ComponentId ownerId,
        uint stableKey,
        uint targetNodeIndex,
        ColorToken color,
        Span<RippleEffect> dest)
    {
        if (_activeCount == 0 || dest.IsEmpty || !ownerId.IsValid || stableKey == 0)
        {
            return 0;
        }

        int written = 0;
        for (int i = 0; i < _slots.Length && written < dest.Length; i++)
        {
            ref readonly RippleSlot slot = ref _slots[i];
            if (!slot.IsActive || slot.OwnerId != ownerId || slot.StableKey != stableKey)
            {
                continue;
            }

            if (slot.CurrentAlpha <= 0.001f || slot.CurrentRadiusPt <= 0f)
            {
                continue;
            }

            dest[written++] = new RippleEffect(
                targetNodeIndex,
                slot.OriginU,
                slot.OriginV,
                slot.CurrentRadiusPt,
                DefaultSoftnessPt,
                slot.CurrentAlpha,
                color);
        }

        return written;
    }

    /// <summary>Removes all ripples owned by <paramref name="ownerId"/> on unmount (0 B GC).</summary>
    public void RemoveComponent(ComponentId ownerId)
    {
        if (_activeCount == 0 || !ownerId.IsValid)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].IsActive && _slots[i].OwnerId == ownerId)
            {
                _slots[i] = default;
                _activeCount--;
            }
        }
    }

    /// <summary>Clears all active ripples (0 B GC).</summary>
    public void Clear()
    {
        Array.Clear(_slots);
        _activeCount = 0;
    }

    private int AcquireSlotIndex()
    {
        int oldestIdx = 0;
        ulong oldestSeq = ulong.MaxValue;
        for (int i = 0; i < _slots.Length; i++)
        {
            if (!_slots[i].IsActive)
            {
                return i;
            }

            if (_slots[i].Sequence < oldestSeq)
            {
                oldestSeq = _slots[i].Sequence;
                oldestIdx = i;
            }
        }

        return oldestIdx;
    }
}
