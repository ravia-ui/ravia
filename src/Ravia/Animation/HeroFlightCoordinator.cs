namespace Ravia;

/// <summary>
/// Lazy-allocated, fixed-capacity (<c>64</c>) zero-GC coordinator driving cross-route shared-element
/// <see cref="HeroKey"/> flights across <c>NavHost</c> Push, Pop, and interactive iOS swipe-back transitions.
/// </summary>
/// <remarks>
/// Uses GPU-only <see cref="NodeEffectFlags.HeroOverlay"/> (never <see cref="StyleFlags.OverlayPortal"/>)
/// so <c>taffy</c> layout, sibling positions, and <c>dstBox</c> stay 100% untouched. Call
/// <see cref="RestoreArenaAfterRender"/> inside a <c>finally</c> block immediately after GPU submission
/// so <see cref="FrameArena.PreviousNodes"/> stays pristine for subtree memoization and hit-testing.
/// </remarks>
public sealed class HeroFlightCoordinator
{
    /// <summary>Maximum concurrent tracked Hero targets across active routes (<c>64</c>).</summary>
    public const int DefaultCapacity = 64;

    private struct HeroSlot
    {
        public ComponentId OwnerId;
        public uint HeroKeyValue;
        public uint NodeIndex;
        public uint TransitionGeneration;
        public uint RouteLayerKey;
        public bool IsOutgoing;
        public float Progress;
        public bool TransitionActive;
        public uint VisitedFrame;
        public bool InUse;
    }

    private struct PatchedNodeBackup
    {
        public uint NodeIndex;
        public bool HadVisualEffect;
        public VisualEffect PrevVisualEffect;
        public bool PrevNoSnap;
        public bool SetHeroOverlay;
        public ushort PrevEffectIndex;
        public NodeEffectFlags PrevEffectFlags;
        public bool AllocatedNewEffectSlot;
    }

    private readonly int _capacity;
    private HeroSlot[]? _slots;
    private PatchedNodeBackup[]? _backups;
    private int _inUseCount;
    private int _backupCount;
    private bool _reducedMotion;

    /// <summary>Creates a lazy-allocated <see cref="HeroFlightCoordinator"/>.</summary>
    public HeroFlightCoordinator(int capacity = DefaultCapacity)
    {
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "HeroFlightCoordinator capacity must be at least 1.");
        }

        _capacity = capacity;
    }

    /// <summary>True when OS reduced motion is active (Hero elements snap directly without mid-flight morphing).</summary>
    public bool ReducedMotion => _reducedMotion;

    /// <summary>Updates reduced-motion policy (0 B GC).</summary>
    public void SetReducedMotion(bool reducedMotion) => _reducedMotion = reducedMotion;

    /// <summary>Number of currently registered Hero target slots.</summary>
    public int TrackedCount => _inUseCount;

    /// <summary>True when at least one Hero target is registered on this host.</summary>
    public bool HasAnyTargets => _inUseCount > 0;

    /// <summary>
    /// True when at least one Hero target was visited or rebased on <paramref name="currentFrame"/>
    /// inside an active transition (and reduced motion is off).
    /// </summary>
    public bool HasActiveFlightTargets(uint currentFrame)
    {
        if (_reducedMotion || _inUseCount == 0 || _slots is null)
        {
            return false;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            ref readonly HeroSlot s = ref _slots[i];
            if (s.InUse && s.VisitedFrame == currentFrame && s.TransitionActive && s.Progress > 0.001f && s.Progress < 0.999f)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Registers or refreshes a <see cref="HeroKey"/> target during component rendering (0 B steady-state GC).</summary>
    internal void RegisterTarget(
        ComponentId ownerId,
        HeroKey heroKey,
        uint nodeIndex,
        in HeroRouteContext route,
        uint currentFrame)
    {
        if (!ownerId.IsValid || !heroKey.IsValid || nodeIndex >= FrameArena.MaxNodes)
        {
            return;
        }

        EnsureAllocated();
        HeroSlot[] slots = _slots!;

        // Duplicate HeroKey on same owner/route updates in-place (last-wins per route).
        int idx = -1;
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i].InUse &&
                slots[i].OwnerId == ownerId &&
                slots[i].HeroKeyValue == heroKey.Value)
            {
                idx = i;
                break;
            }
        }

        if (idx < 0)
        {
            for (int i = 0; i < slots.Length; i++)
            {
                if (!slots[i].InUse)
                {
                    idx = i;
                    break;
                }
            }

            if (idx < 0)
            {
                return;
            }

            _inUseCount++;
        }

        ref HeroSlot slot = ref slots[idx];
        slot.OwnerId = ownerId;
        slot.HeroKeyValue = heroKey.Value;
        slot.NodeIndex = nodeIndex;
        slot.TransitionGeneration = route.TransitionGeneration;
        slot.RouteLayerKey = route.RouteLayerKey;
        slot.IsOutgoing = route.IsOutgoing;
        slot.Progress = route.Progress;
        slot.TransitionActive = route.TransitionActive;
        slot.VisitedFrame = currentFrame;
        slot.InUse = true;
    }

    /// <summary>
    /// Rebases tracked Hero node indices for a memoized clean component and stamps the active
    /// <paramref name="route"/> context so memoized route frames (Push/Pop 2..N and Swipe-Back Frame 1)
    /// participate cleanly in shared-element flights (0 B GC).
    /// </summary>
    internal void RebaseForComponent(
        ComponentId ownerId,
        long nodeDelta,
        in HeroRouteContext route,
        uint currentFrame)
    {
        if (_inUseCount == 0 || _slots is null || !ownerId.IsValid)
        {
            return;
        }

        HeroSlot[] slots = _slots;
        for (int i = 0; i < slots.Length; i++)
        {
            ref HeroSlot slot = ref slots[i];
            if (!slot.InUse || slot.OwnerId != ownerId)
            {
                continue;
            }

            long rebased = slot.NodeIndex + nodeDelta;
            if ((ulong)rebased < FrameArena.MaxNodes)
            {
                slot.NodeIndex = (uint)rebased;
                slot.TransitionGeneration = route.TransitionGeneration;
                slot.RouteLayerKey = route.RouteLayerKey;
                slot.IsOutgoing = route.IsOutgoing;
                slot.Progress = route.Progress;
                slot.TransitionActive = route.TransitionActive;
                slot.VisitedFrame = currentFrame;
            }
        }
    }

    /// <summary>
    /// Prunes Hero slots owned by <paramref name="ownerId"/> that were NOT emitted during its
    /// non-memoized re-render on <paramref name="currentFrame"/> (retaining slots on idle/hidden routes).
    /// </summary>
    internal void PruneUnvisitedForComponent(ComponentId ownerId, uint currentFrame)
    {
        if (_inUseCount == 0 || _slots is null || !ownerId.IsValid)
        {
            return;
        }

        HeroSlot[] slots = _slots;
        for (int i = 0; i < slots.Length; i++)
        {
            ref HeroSlot slot = ref slots[i];
            if (slot.InUse && slot.OwnerId == ownerId && slot.VisitedFrame != currentFrame)
            {
                slot = default;
                _inUseCount--;
            }
        }
    }

    /// <summary>Releases all Hero targets owned by an unmounted component (0 B GC).</summary>
    public void ReleaseForComponent(ComponentId ownerId)
    {
        if (_inUseCount == 0 || _slots is null || !ownerId.IsValid)
        {
            return;
        }

        HeroSlot[] slots = _slots;
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i].InUse && slots[i].OwnerId == ownerId)
            {
                slots[i] = default;
                _inUseCount--;
            }
        }
    }

    internal void RollbackNodesFrom(uint minNodeIndex, uint currentFrame)
    {
        if (_inUseCount == 0 || _slots is null || currentFrame == 0)
        {
            return;
        }

        HeroSlot[] slots = _slots;
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i].InUse && slots[i].VisitedFrame == currentFrame && slots[i].NodeIndex >= minNodeIndex)
            {
                slots[i] = default;
                _inUseCount--;
            }
        }
    }

    /// <summary>Clears all Hero slots and pending backups (0 B GC).</summary>
    public void Clear()
    {
        if (_slots is not null && _inUseCount > 0)
        {
            Array.Clear(_slots, 0, _slots.Length);
        }

        _inUseCount = 0;
        _backupCount = 0;
    }

    /// <summary>
    /// Matches outgoing and incoming <see cref="HeroKey"/> pairs on <paramref name="currentFrame"/>,
    /// hides the source node (<c>opacity = 0</c>), hoists the destination node into Pass 2 via GPU-only
    /// <see cref="NodeEffectFlags.HeroOverlay"/>, and composes interpolated Translate+Scale onto the
    /// destination's base <see cref="VisualEffect"/> (0 B GC, 0 relayouts).
    /// </summary>
    public void ApplyPostLayout(FrameArena arena, uint currentFrame)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _backupCount = 0;
        if (_reducedMotion || _inUseCount < 2 || _slots is null || _backups is null || arena.NodeCount == 0)
        {
            return;
        }

        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        HeroSlot[] slots = _slots;

        // For each incoming (destination) Hero on the active transition frame, find the last-wins matching outgoing Hero.
        for (int dstI = 0; dstI < slots.Length; dstI++)
        {
            ref readonly HeroSlot dst = ref slots[dstI];
            if (!dst.InUse ||
                dst.VisitedFrame != currentFrame ||
                !dst.TransitionActive ||
                dst.IsOutgoing ||
                dst.NodeIndex >= (uint)boxes.Length)
            {
                continue;
            }

            float t = dst.Progress;
            if (t <= 0.001f || t >= 0.999f)
            {
                continue;
            }

            // Ensure last-wins if duplicate HeroKey exists on the same incoming route layer.
            bool superseded = false;
            for (int k = dstI + 1; k < slots.Length; k++)
            {
                ref readonly HeroSlot other = ref slots[k];
                if (other.InUse &&
                    other.VisitedFrame == currentFrame &&
                    other.TransitionActive &&
                    !other.IsOutgoing &&
                    other.TransitionGeneration == dst.TransitionGeneration &&
                    other.RouteLayerKey == dst.RouteLayerKey &&
                    other.HeroKeyValue == dst.HeroKeyValue)
                {
                    superseded = true;
                    break;
                }
            }

            if (superseded)
            {
                continue;
            }

            int srcI = -1;
            for (int j = 0; j < slots.Length; j++)
            {
                ref readonly HeroSlot candidate = ref slots[j];
                if (candidate.InUse &&
                    candidate.VisitedFrame == currentFrame &&
                    candidate.TransitionActive &&
                    candidate.IsOutgoing &&
                    candidate.TransitionGeneration == dst.TransitionGeneration &&
                    candidate.HeroKeyValue == dst.HeroKeyValue &&
                    candidate.RouteLayerKey != dst.RouteLayerKey &&
                    candidate.NodeIndex < (uint)boxes.Length)
                {
                    srcI = j; // last-wins
                }
            }

            if (srcI < 0)
            {
                continue;
            }

            ref readonly HeroSlot src = ref slots[srcI];
            if (src.NodeIndex == dst.NodeIndex)
            {
                continue;
            }

            LayoutBox srcBox = boxes[(int)src.NodeIndex];
            LayoutBox dstBox = boxes[(int)dst.NodeIndex];
            if (srcBox.Width <= 0.5f || srcBox.Height <= 0.5f || dstBox.Width <= 0.5f || dstBox.Height <= 0.5f)
            {
                continue;
            }

            if (_backupCount + 2 > _backups.Length)
            {
                break;
            }

            // 1. Read both base effects and hoist destination Hero into Pass 2 via GPU-only NODE_EFFECT_FLAG_HERO_OVERLAY.
            if (!arena.TryGetActiveVisualEffect(dst.NodeIndex, out VisualEffect dstBaseFx, out bool dstHadNoSnap) ||
                !arena.TryGetActiveVisualEffect(src.NodeIndex, out VisualEffect srcBaseFx, out bool srcHadNoSnap) ||
                !arena.TrySetHeroOverlayFlag(dst.NodeIndex, out ushort prevFxIdx, out NodeEffectFlags prevFlags, out bool allocSlot))
            {
                continue;
            }

            float srcCx = srcBox.X + (srcBox.Width * 0.5f);
            float srcCy = srcBox.Y + (srcBox.Height * 0.5f);
            float dstCx = dstBox.X + (dstBox.Width * 0.5f);
            float dstCy = dstBox.Y + (dstBox.Height * 0.5f);

            float curCx = srcCx + ((dstCx - srcCx) * t);
            float curCy = srcCy + ((dstCy - srcCy) * t);
            float ratioX = srcBox.Width / dstBox.Width;
            float ratioY = srcBox.Height / dstBox.Height;
            float flightScaleX = ratioX + ((1f - ratioX) * t);
            float flightScaleY = ratioY + ((1f - ratioY) * t);

            VisualEffect composed = new(
                translateX: (curCx - dstCx) + dstBaseFx.TranslateX,
                translateY: (curCy - dstCy) + dstBaseFx.TranslateY,
                scaleX: dstBaseFx.ScaleX * flightScaleX,
                scaleY: dstBaseFx.ScaleY * flightScaleY,
                opacity: dstBaseFx.Opacity,
                rotationRadians: dstBaseFx.RotationRadians,
                originX: 0.5f,
                originY: 0.5f);

            if (!arena.PatchNodeVisualEffect(dst.NodeIndex, in composed, setActiveMotionNoSnap: true))
            {
                arena.RestoreHeroOverlayFlag(dst.NodeIndex, prevFxIdx, prevFlags, allocSlot);
                continue;
            }

            // 2. Hide source Hero node (opacity = 0) so no double-image ghosts behind the flying element;
            //    if MaxVisualEffects is exhausted, roll back the destination hoist + visual patch atomically.
            VisualEffect hiddenFx = new(
                srcBaseFx.TranslateX,
                srcBaseFx.TranslateY,
                srcBaseFx.ScaleX,
                srcBaseFx.ScaleY,
                opacity: 0f,
                srcBaseFx.RotationRadians,
                srcBaseFx.OriginX,
                srcBaseFx.OriginY);
            if (!arena.PatchNodeVisualEffect(src.NodeIndex, in hiddenFx, srcHadNoSnap))
            {
                arena.RestoreHeroOverlayFlag(dst.NodeIndex, prevFxIdx, prevFlags, allocSlot);
                _ = arena.PatchNodeVisualEffect(dst.NodeIndex, in dstBaseFx, dstHadNoSnap);
                continue;
            }

            _backups[_backupCount++] = new PatchedNodeBackup
            {
                NodeIndex = dst.NodeIndex,
                HadVisualEffect = true,
                PrevVisualEffect = dstBaseFx,
                PrevNoSnap = dstHadNoSnap,
                SetHeroOverlay = true,
                PrevEffectIndex = prevFxIdx,
                PrevEffectFlags = prevFlags,
                AllocatedNewEffectSlot = allocSlot,
            };
            _backups[_backupCount++] = new PatchedNodeBackup
            {
                NodeIndex = src.NodeIndex,
                HadVisualEffect = true,
                PrevVisualEffect = srcBaseFx,
                PrevNoSnap = srcHadNoSnap,
                SetHeroOverlay = false,
            };
        }
    }

    /// <summary>
    /// Restores every Hero node patched by <see cref="ApplyPostLayout"/> in reverse order so
    /// <see cref="FrameArena.PreviousNodes"/> stays 100% pristine for memoization, hit-testing, and diagnostics.
    /// Must be invoked inside a <c>finally</c> block around <c>RenderFrame</c> (0 B GC).
    /// </summary>
    public void RestoreArenaAfterRender(FrameArena arena)
    {
        if (_backupCount == 0 || _backups is null || arena.IsDisposed)
        {
            _backupCount = 0;
            return;
        }

        // Restore in reverse order so newly allocated NodeEffectExt slots pop cleanly LIFO.
        for (int i = _backupCount - 1; i >= 0; i--)
        {
            ref readonly PatchedNodeBackup b = ref _backups[i];
            if (b.SetHeroOverlay)
            {
                arena.RestoreHeroOverlayFlag(b.NodeIndex, b.PrevEffectIndex, b.PrevEffectFlags, b.AllocatedNewEffectSlot);
            }

            if (b.HadVisualEffect)
            {
                _ = arena.PatchNodeVisualEffect(b.NodeIndex, in b.PrevVisualEffect, b.PrevNoSnap);
            }
        }

        _backupCount = 0;
    }

    private void EnsureAllocated()
    {
        if (_slots is not null)
        {
            return;
        }

        _slots = new HeroSlot[_capacity];
        _backups = new PatchedNodeBackup[_capacity * 2];
    }
}
