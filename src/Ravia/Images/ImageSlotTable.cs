namespace Ravia;

/// <summary>
/// Flat, zero-GC per-node <c>&lt;Image&gt;</c> state table mirroring <see cref="ScrollStateTable"/>
/// and <see cref="TextInputStateTable"/>. Resolves exact physical target buckets for <c>Percent</c>
/// and <c>Auto</c> sized images right after Taffy layout (eliminating Frame-1 double-decodes).
/// </summary>
public sealed class ImageSlotTable
{
    private const int InitialCapacity = 32;

    internal struct ImageSlot
    {
        public bool Active;
        public ComponentId OwnerId;
        public uint StableKey;
        public uint NodeIndex;
        public ushort EventSlotId;
        public ImageSource Source;
        public ImageDecodeConstraint Constraint;
        public ushort TargetBucketPx;
        public ushort TargetWidthPx;
        public ushort TargetHeightPx;
        public ushort LastBucketPx;
        public ushort LastWidthPx;
        public ushort LastHeightPx;
        public bool NeedsPostLayoutBucket;
        public uint LastVisitedFrame;
        public ImageHandle LastHandle;
        public ImageHandle PreviousHandle;
        public bool Gapless;
        public ImageLoadStatus LastNotifiedStatus;
        public bool IsVisibleInViewport;
        public bool WasAsyncLoad;
        public bool HasPresentedReady;
        public ImageHandle LastPlaceholderHandle;
        public bool CrossfadeActive;
        public ImageHandle CrossfadePlaceholderHandle;
        public bool CrossfadeIsSyntheticPlaceholder;
    }

    private ImageSlot[] _slots = new ImageSlot[InitialCapacity];
    private int _count;

    /// <summary>True when at least one active <c>&lt;Image&gt;</c> slot is tracked.</summary>
    public bool HasAnySlots => _count > 0;

    /// <summary>
    /// True when at least one active, non-empty <c>Percent</c>/<c>Auto</c> <c>&lt;Image&gt;</c> slot
    /// is still awaiting its initial post-layout target bucket (<c>TargetBucketPx == 0</c>), requiring
    /// a bounded pre-present layout-settle pass so warm-cached images resolve on their first presented frame
    /// without a 1-frame placeholder flash.
    /// </summary>
    public bool HasPendingPostLayoutBucket
    {
        get
        {
            if (_count == 0)
            {
                return false;
            }

            for (int i = 0; i < _slots.Length; i++)
            {
                ref readonly ImageSlot slot = ref _slots[i];
                if (slot.Active &&
                    slot.NeedsPostLayoutBucket &&
                    slot.TargetBucketPx == 0 &&
                    !slot.Source.IsEmpty &&
                    slot.NodeIndex != ElementNode.NoneIndex)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Quantizes a requested physical longest-edge pixel size into stable power-of-two cache buckets
    /// (<c>128, 256, 512, 1024, 2048</c>) so live resize and springs never thrash the texture cache.
    /// </summary>
    public static ushort QuantizeBucket(float maxPhysicalPx)
    {
        if (!float.IsFinite(maxPhysicalPx) || maxPhysicalPx <= 128f)
        {
            return 128;
        }

        if (maxPhysicalPx <= 256f) return 256;
        if (maxPhysicalPx <= 512f) return 512;
        if (maxPhysicalPx <= 1024f) return 1024;
        return 2048;
    }

    internal int AcquireForRender(
        ComponentId ownerId,
        uint stableKey,
        ushort eventSlotId,
        in ImageSource source,
        in ImageDecodeConstraint constraint,
        ushort immediateBucketPx,
        bool needsPostLayoutBucket,
        uint currentFrame,
        bool gapless,
        out bool cancelCrossfade)
    {
        cancelCrossfade = false;
        ushort immW = 0;
        ushort immH = 0;
        ushort immEdge = 0;
        if (!needsPostLayoutBucket && immediateBucketPx > 0)
        {
            constraint.ResolveEffectiveBounds(immediateBucketPx, out immW, out immH, out immEdge);
        }

        int existingIdx = FindSlotIndex(ownerId.Value, stableKey);
        if (existingIdx >= 0)
        {
            ref ImageSlot existing = ref _slots[existingIdx];
            bool sourceChanged = existing.Source != source;
            bool constraintChanged = existing.Constraint != constraint;
            if (sourceChanged)
            {
                if (gapless)
                {
                    if (existing.LastHandle.IsValid)
                    {
                        existing.PreviousHandle = existing.LastHandle;
                    }
                }
                else
                {
                    existing.PreviousHandle = ImageHandle.None;
                }

                existing.Source = source;
                existing.Constraint = constraint;
                existing.LastHandle = ImageHandle.None;
                existing.LastNotifiedStatus = ImageLoadStatus.Idle;
                existing.WasAsyncLoad = false;
                existing.HasPresentedReady = false;
                existing.LastPlaceholderHandle = ImageHandle.None;
                existing.CrossfadeActive = false;
                existing.CrossfadePlaceholderHandle = ImageHandle.None;
                existing.CrossfadeIsSyntheticPlaceholder = false;
                cancelCrossfade = true;
                if (constraintChanged)
                {
                    existing.TargetBucketPx = 0;
                    existing.TargetWidthPx = 0;
                    existing.TargetHeightPx = 0;
                    existing.LastBucketPx = 0;
                    existing.LastWidthPx = 0;
                    existing.LastHeightPx = 0;
                }
            }
            else if (constraintChanged)
            {
                existing.Constraint = constraint;
                if (!gapless)
                {
                    existing.PreviousHandle = ImageHandle.None;
                }

                if (!existing.HasPresentedReady)
                {
                    existing.LastHandle = ImageHandle.None;
                    existing.WasAsyncLoad = false;
                    existing.CrossfadeActive = false;
                    existing.CrossfadePlaceholderHandle = ImageHandle.None;
                    existing.CrossfadeIsSyntheticPlaceholder = false;
                    cancelCrossfade = true;
                }

                existing.LastNotifiedStatus = ImageLoadStatus.Idle;
                existing.TargetBucketPx = 0;
                existing.TargetWidthPx = 0;
                existing.TargetHeightPx = 0;
                existing.LastBucketPx = 0;
                existing.LastWidthPx = 0;
                existing.LastHeightPx = 0;
            }
            else if (!gapless)
            {
                existing.PreviousHandle = ImageHandle.None;
            }

            existing.Gapless = gapless;

            existing.EventSlotId = eventSlotId;
            existing.NeedsPostLayoutBucket = needsPostLayoutBucket;
            if (!needsPostLayoutBucket && immEdge > 0)
            {
                existing.TargetBucketPx = immEdge;
                existing.TargetWidthPx = immW;
                existing.TargetHeightPx = immH;
                existing.LastBucketPx = immEdge;
                existing.LastWidthPx = immW;
                existing.LastHeightPx = immH;
            }
            else if (existing.TargetBucketPx == 0 && existing.LastBucketPx > 0)
            {
                existing.TargetBucketPx = existing.LastBucketPx;
                existing.TargetWidthPx = existing.LastWidthPx;
                existing.TargetHeightPx = existing.LastHeightPx;
            }

            existing.LastVisitedFrame = currentFrame;
            return existingIdx;
        }

        int freeIdx = -1;
        for (int i = 0; i < _slots.Length; i++)
        {
            if (!_slots[i].Active)
            {
                freeIdx = i;
                break;
            }
        }

        if (freeIdx < 0)
        {
            freeIdx = _slots.Length;
            Array.Resize(ref _slots, _slots.Length * 2);
        }

        _slots[freeIdx] = new ImageSlot
        {
            Active = true,
            OwnerId = ownerId,
            StableKey = stableKey,
            NodeIndex = ElementNode.NoneIndex,
            EventSlotId = eventSlotId,
            Source = source,
            Constraint = constraint,
            TargetBucketPx = needsPostLayoutBucket ? (ushort)0 : immEdge,
            TargetWidthPx = needsPostLayoutBucket ? (ushort)0 : immW,
            TargetHeightPx = needsPostLayoutBucket ? (ushort)0 : immH,
            LastBucketPx = needsPostLayoutBucket ? (ushort)0 : immEdge,
            LastWidthPx = needsPostLayoutBucket ? (ushort)0 : immW,
            LastHeightPx = needsPostLayoutBucket ? (ushort)0 : immH,
            NeedsPostLayoutBucket = needsPostLayoutBucket,
            LastVisitedFrame = currentFrame,
            Gapless = gapless,
            IsVisibleInViewport = true,
        };
        _count++;
        return freeIdx;
    }

    internal ref ImageSlot GetSlotRef(int slotIndex) => ref _slots[slotIndex];

    /// <summary>
    /// Synchronizes post-layout <see cref="LayoutBox"/> sizes for <c>Percent</c>/<c>Auto</c>
    /// <c>&lt;Image&gt;</c> nodes and enqueues async decodes at the exact physical bucket.
    /// </summary>
    public void SyncFromLayout(FrameArena arena, ComponentHost host, uint currentFrame) =>
        _ = SyncFromLayoutAndReportUpgrades(arena, host, currentFrame);

    /// <summary>
    /// Synchronizes post-layout <see cref="LayoutBox"/> sizes and returns <c>true</c> if any slot
    /// upgraded its target bucket or bound a newly ready handle (used by offscreen layout settle loops).
    /// </summary>
    public bool SyncFromLayoutAndReportUpgrades(FrameArena arena, ComponentHost host, uint currentFrame)
    {
        if (_count == 0)
        {
            host.Images?.SyncAnimatedSlotVisibility(this, currentFrame);
            return false;
        }

        ImageCacheManager? manager = host.Images;
        if (manager is null)
        {
            return false;
        }

        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        float dpi = float.IsFinite(arena.DpiScale) && arena.DpiScale > 0f ? arena.DpiScale : 1f;
        bool anyUpgraded = false;

        for (int i = 0; i < _slots.Length; i++)
        {
            ref ImageSlot slot = ref _slots[i];
            if (!slot.Active || slot.LastVisitedFrame != currentFrame)
            {
                continue;
            }

            // Keep active placeholders (including clean memoized child subtrees rebased onto currentFrame)
            // warm in the C# placeholder LRU without requiring ComponentHost.Controls.cs changes.
            if (slot.LastPlaceholderHandle.IsValid)
            {
                _ = manager.TouchPlaceholderHandle(slot.LastPlaceholderHandle, currentFrame);
            }

            if (slot.Source.IsEmpty)
            {
                continue;
            }

            uint idx = slot.NodeIndex;
            if (idx >= (uint)boxes.Length)
            {
                continue;
            }

            LayoutBox box = boxes[(int)idx];
            float maxPhys = MathF.Max(box.Width, box.Height) * dpi;
            ushort laidOutBucket;
            if (maxPhys <= 0.5f)
            {
                if (slot.TargetBucketPx != 0)
                {
                    continue;
                }

                // Auto-sized <Image> laid out as 0x0 before natural dimensions are known: kick off an
                // initial bounded decode so Taffy receives natural intrinsic aspect ratio on next frame.
                float fallbackPx = MathF.Min(MathF.Max(arena.LogicalWidth, arena.LogicalHeight) * dpi, 1024f);
                laidOutBucket = manager.ComputeTargetPx(fallbackPx > 0.5f ? fallbackPx : 512f);
            }
            else
            {
                laidOutBucket = manager.ComputeTargetPx(maxPhys);
            }

            slot.Constraint.ResolveEffectiveBounds(laidOutBucket, out ushort effW, out ushort effH, out ushort effEdge);
            bool boundsIncreased =
                effEdge > slot.TargetBucketPx ||
                effW > slot.TargetWidthPx ||
                effH > slot.TargetHeightPx;

            bool shouldUpgrade = slot.TargetBucketPx == 0 ||
                (slot.NeedsPostLayoutBucket &&
                 boundsIncreased &&
                 (manager.SynchronousMode || maxPhys > slot.TargetBucketPx * 1.25f));

            if (shouldUpgrade)
            {
                slot.TargetBucketPx = effEdge;
                slot.TargetWidthPx = effW;
                slot.TargetHeightPx = effH;
                slot.LastBucketPx = effEdge;
                slot.LastWidthPx = effW;
                slot.LastHeightPx = effH;
                anyUpgraded = true;
                ImageLookupResult result = manager.ResolveOrRequestFit(
                    in slot.Source,
                    effW,
                    effH,
                    effEdge,
                    slot.OwnerId,
                    slot.StableKey,
                    slot.EventSlotId,
                    currentFrame);
                if (result.Status == ImageLoadStatus.Loading && !slot.HasPresentedReady)
                {
                    slot.WasAsyncLoad = true;
                }
                else if (result.Status == ImageLoadStatus.Ready && result.Handle != slot.LastHandle)
                {
                    slot.LastHandle = result.Handle;
                    if (!slot.WasAsyncLoad || slot.HasPresentedReady)
                    {
                        slot.PreviousHandle = ImageHandle.None;
                    }

                    host.MarkComponentDirty(slot.OwnerId);
                }
            }
        }

        DispatchPendingStatusEvents(host, manager);
        UpdateSlotClipVisibility(arena, manager, currentFrame);
        return anyUpgraded;
    }

    internal bool IsHandleOrSourceVisible(
        ImageHandle handle,
        in ImageCacheManager.NaturalSizeKey sourceKey,
        uint currentFrame)
    {
        if (_count == 0)
        {
            return false;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            ref readonly ImageSlot slot = ref _slots[i];
            if (!slot.Active || slot.LastVisitedFrame != currentFrame || !slot.IsVisibleInViewport)
            {
                continue;
            }

            if (handle.IsValid && slot.LastHandle == handle)
            {
                return true;
            }

            if (slot.Source.Kind == sourceKey.Kind &&
                ReferenceEquals(slot.Source.ResourceOwner, sourceKey.ResourceOwner) &&
                string.Equals(slot.Source.Location, sourceKey.Location, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private struct ClipWalkFrame
    {
        public uint NodeIndex;
        public float MinX;
        public float MinY;
        public float MaxX;
        public float MaxY;
    }

    private void UpdateSlotClipVisibility(FrameArena arena, ImageCacheManager manager, uint currentFrame)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        uint root = arena.RootNodeIndex;
        if (nodes.IsEmpty || boxes.Length < nodes.Length || root >= (uint)nodes.Length)
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].Active)
                {
                    _slots[i].IsVisibleInViewport = false;
                }
            }

            manager.SyncAnimatedSlotVisibility(this, currentFrame);
            return;
        }

        float vpW = float.IsFinite(arena.LogicalWidth) && arena.LogicalWidth > 0f ? arena.LogicalWidth : float.MaxValue;
        float vpH = float.IsFinite(arena.LogicalHeight) && arena.LogicalHeight > 0f ? arena.LogicalHeight : float.MaxValue;

        // 512-byte stackalloc bitset (4096 bits == FrameArena.MaxNodes) + 128-entry tree-depth stack: 0 B GC.
        Span<ulong> visibleBits = stackalloc ulong[64];
        visibleBits.Clear();
        Span<ClipWalkFrame> stack = stackalloc ClipWalkFrame[128];
        int sp = 0;

        uint cur = root;
        float cMinX = 0f;
        float cMinY = 0f;
        float cMaxX = vpW;
        float cMaxY = vpH;

        while (cur != ElementNode.NoneIndex && cur < (uint)nodes.Length)
        {
            ref readonly ElementNode node = ref nodes[(int)cur];
            uint nextSib = node.NextSiblingIndex;

            if ((node.Style.Flags & StyleFlags.DisplayNone) == 0)
            {
                LayoutBox box = boxes[(int)cur];
                float bMinX = box.X;
                float bMinY = box.Y;
                float bMaxX = box.X + box.Width;
                float bMaxY = box.Y + box.Height;
                bool visible = box.Width > 0f &&
                               box.Height > 0f &&
                               bMaxX > cMinX &&
                               bMinX < cMaxX &&
                               bMaxY > cMinY &&
                               bMinY < cMaxY;
                if (visible)
                {
                    visibleBits[(int)(cur >> 6)] |= 1UL << (int)(cur & 63);
                }

                if (node.FirstChildIndex != ElementNode.NoneIndex && node.FirstChildIndex < (uint)nodes.Length)
                {
                    float childMinX = cMinX;
                    float childMinY = cMinY;
                    float childMaxX = cMaxX;
                    float childMaxY = cMaxY;
                    bool clipsX = node.Style.Overflow is OverflowMode.Clip or OverflowMode.Scroll;
                    bool clipsY = node.Style.OverflowY is OverflowAxis.Clip or OverflowAxis.Scroll ||
                                  (node.Style.OverflowY == OverflowAxis.Inherit && clipsX);
                    if (clipsX)
                    {
                        childMinX = MathF.Max(childMinX, bMinX);
                        childMaxX = MathF.Min(childMaxX, bMaxX);
                    }

                    if (clipsY)
                    {
                        childMinY = MathF.Max(childMinY, bMinY);
                        childMaxY = MathF.Min(childMaxY, bMaxY);
                    }

                    if (sp < stack.Length && nextSib != ElementNode.NoneIndex)
                    {
                        stack[sp++] = new ClipWalkFrame
                        {
                            NodeIndex = nextSib,
                            MinX = cMinX,
                            MinY = cMinY,
                            MaxX = cMaxX,
                            MaxY = cMaxY,
                        };
                    }

                    cur = node.FirstChildIndex;
                    cMinX = childMinX;
                    cMinY = childMinY;
                    cMaxX = childMaxX;
                    cMaxY = childMaxY;
                    continue;
                }
            }

            cur = nextSib;
            while (cur == ElementNode.NoneIndex && sp > 0)
            {
                ClipWalkFrame popped = stack[--sp];
                cur = popped.NodeIndex;
                cMinX = popped.MinX;
                cMinY = popped.MinY;
                cMaxX = popped.MaxX;
                cMaxY = popped.MaxY;
            }
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            ref ImageSlot slot = ref _slots[i];
            if (!slot.Active)
            {
                continue;
            }

            if (slot.LastVisitedFrame != currentFrame || slot.NodeIndex >= (uint)nodes.Length)
            {
                slot.IsVisibleInViewport = false;
                continue;
            }

            slot.IsVisibleInViewport =
                ((visibleBits[(int)(slot.NodeIndex >> 6)] >> (int)(slot.NodeIndex & 63)) & 1UL) != 0;
        }

        manager.SyncAnimatedSlotVisibility(this, currentFrame);
    }

    /// <summary>
    /// Dispatches <see cref="UiEventKind.ImageLoad"/> / <see cref="UiEventKind.ImageError"/> for active
    /// slots whose resolved cache status transitioned to <see cref="ImageLoadStatus.Ready"/> or
    /// <see cref="ImageLoadStatus.Failed"/>, using each slot's live <see cref="ImageSlot.EventSlotId"/>
    /// (Hot Reload safe and fires reliably on cache hits as well as async completions; 0 B GC).
    /// </summary>
    internal void DispatchPendingStatusEvents(ComponentHost host, ImageCacheManager manager)
    {
        if (_count == 0)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            if (!_slots[i].Active ||
                _slots[i].EventSlotId == ElementNode.NoEventSlot ||
                _slots[i].Source.IsEmpty ||
                _slots[i].TargetBucketPx == 0)
            {
                continue;
            }

            ImageLookupResult current = manager.TryLookupCurrent(
                in _slots[i].Source,
                _slots[i].TargetBucketPx,
                _slots[i].TargetWidthPx,
                _slots[i].TargetHeightPx);
            if ((current.Status == ImageLoadStatus.Ready || current.Status == ImageLoadStatus.Failed) &&
                _slots[i].LastNotifiedStatus != current.Status)
            {
                _slots[i].LastNotifiedStatus = current.Status;
                if (current.Status == ImageLoadStatus.Ready)
                {
                    _slots[i].LastHandle = current.Handle;
                    if (!(_slots[i].WasAsyncLoad && !_slots[i].HasPresentedReady))
                    {
                        _slots[i].PreviousHandle = ImageHandle.None;
                    }
                }
                else if (current.Status == ImageLoadStatus.Failed)
                {
                    _slots[i].PreviousHandle = ImageHandle.None;
                }

                ComponentId ownerId = _slots[i].OwnerId;
                ushort eventSlotId = _slots[i].EventSlotId;
                uint stableKey = _slots[i].StableKey;
                UiEventKind kind = current.Status == ImageLoadStatus.Ready
                    ? UiEventKind.ImageLoad
                    : UiEventKind.ImageError;
                _ = host.DispatchEvent(
                    ownerId,
                    eventSlotId,
                    new UiEvent(kind, stableKey: stableKey));
            }
            else if (current.Status == ImageLoadStatus.Loading && _slots[i].LastNotifiedStatus != ImageLoadStatus.Loading)
            {
                _slots[i].LastNotifiedStatus = ImageLoadStatus.Loading;
            }
        }
    }

    /// <summary>
    /// Clears stale placeholder or cross-fade underlay references matching an evicted GPU
    /// <paramref name="handle"/> and dirties affected owning components so clean memoized subtrees
    /// re-stage placeholders cleanly with <c>0.0%</c> idle CPU thereafter (0 B GC).
    /// </summary>
    internal void InvalidatePlaceholderHandle(ImageHandle handle, ComponentHost host)
    {
        if (_count == 0 || !handle.IsValid)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            ref ImageSlot slot = ref _slots[i];
            if (!slot.Active)
            {
                continue;
            }

            bool matched = false;
            if (slot.LastPlaceholderHandle == handle)
            {
                slot.LastPlaceholderHandle = ImageHandle.None;
                matched = true;
            }

            if (slot.CrossfadePlaceholderHandle == handle)
            {
                slot.CrossfadePlaceholderHandle = ImageHandle.None;
                slot.CrossfadeIsSyntheticPlaceholder = false;
                matched = true;
            }

            if (matched)
            {
                host.MarkComponentDirty(slot.OwnerId);
            }
        }
    }

    /// <summary>Updates cached node indices when a memoized component subtree is copied into the active arena.</summary>
    public void RebaseForComponent(ComponentId ownerId, long nodeDelta, uint currentFrame)
    {
        if (_count == 0)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            ref ImageSlot slot = ref _slots[i];
            if (!slot.Active || slot.OwnerId != ownerId)
            {
                continue;
            }

            slot.LastVisitedFrame = currentFrame;
            if (slot.NodeIndex != ElementNode.NoneIndex)
            {
                long next = slot.NodeIndex + nodeDelta;
                slot.NodeIndex = next >= 0 && next < FrameArena.MaxNodes ? (uint)next : ElementNode.NoneIndex;
            }
        }
    }

    /// <summary>Removes slots not visited during <paramref name="currentFrame"/>.</summary>
    public void PruneUnvisited(uint currentFrame)
    {
        if (_count == 0)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Active && _slots[i].LastVisitedFrame != currentFrame)
            {
                _slots[i] = default;
                _count--;
            }
        }
    }

    /// <summary>Releases all image slots owned by <paramref name="ownerId"/>.</summary>
    public void ReleaseForComponent(ComponentId ownerId)
    {
        if (_count == 0)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Active && _slots[i].OwnerId == ownerId)
            {
                _slots[i] = default;
                _count--;
            }
        }
    }

    internal void RollbackNodesFrom(uint minNodeIndex, uint currentFrame)
    {
        if (_count == 0 || currentFrame == 0)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Active &&
                _slots[i].LastVisitedFrame == currentFrame &&
                _slots[i].NodeIndex != ElementNode.NoneIndex &&
                _slots[i].NodeIndex >= minNodeIndex)
            {
                _slots[i] = default;
                _count--;
            }
        }
    }

    /// <summary>Clears all slots.</summary>
    public void Clear()
    {
        Array.Clear(_slots);
        _count = 0;
    }

    private int FindSlotIndex(uint ownerId, uint stableKey)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Active && _slots[i].OwnerId.Value == ownerId && _slots[i].StableKey == stableKey)
            {
                return i;
            }
        }

        return -1;
    }
}
