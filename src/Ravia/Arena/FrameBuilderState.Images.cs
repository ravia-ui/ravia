namespace Ravia;

internal unsafe partial struct FrameBuilderState
{
    internal uint Image(
        in Style style,
        in ImageSource source,
        ImageFit? fitOverride,
        ColorToken placeholderBackground,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId,
        string? altText = null,
        in ImageDecodeConstraint decodeConstraint = default,
        bool gapless = false)
    {
        EnsureActive();

        Style imgStyle = style;
        if (fitOverride.HasValue)
        {
            imgStyle.ImageFit = fitOverride.Value;
        }

        ImageHandle handle = ImageHandle.None;
        bool isReady = false;
        int slotIndex = -1;

        if (source.Kind == ImageSourceKind.NativeHandle && source.Handle.IsValid)
        {
            handle = source.Handle;
            isReady = true;
        }
        else if (_componentHost is not null && !source.IsEmpty)
        {
            bool hasFixedWidth = imgStyle.Width.Unit == DimensionUnit.Pixels && imgStyle.Width.Value > 0f;
            bool hasFixedHeight = imgStyle.Height.Unit == DimensionUnit.Pixels && imgStyle.Height.Value > 0f;
            bool needsPostLayout = !(hasFixedWidth && hasFixedHeight);
            float dpi = float.IsFinite(_arena.DpiScale) && _arena.DpiScale > 0f ? _arena.DpiScale : 1f;
            float maxFixedPhys = MathF.Max(imgStyle.Width.Value, imgStyle.Height.Value) * dpi;
            ushort immediateBucket = !needsPostLayout
                ? (_componentHost.Images is not null
                    ? _componentHost.Images.ComputeTargetPx(maxFixedPhys)
                    : ImageSlotTable.QuantizeBucket(maxFixedPhys))
                : (ushort)0;

            uint effectiveKey = stableKey != 0 ? stableKey : (uint)(_nodeCount + 1);
            slotIndex = _componentHost.ImageSlots.AcquireForRender(
                new ComponentId(componentId),
                effectiveKey,
                eventSlotId,
                in source,
                in decodeConstraint,
                immediateBucket,
                needsPostLayout,
                _componentHost.CurrentFrame,
                gapless);

            ref ImageSlotTable.ImageSlot slot = ref _componentHost.ImageSlots.GetSlotRef(slotIndex);
            ushort queryBucket = slot.TargetBucketPx;
            if (queryBucket > 0 && _componentHost.Images is not null)
            {
                ImageLookupResult lookup = _componentHost.Images.ResolveOrRequestFit(
                    in source,
                    slot.TargetWidthPx,
                    slot.TargetHeightPx,
                    queryBucket,
                    new ComponentId(componentId),
                    effectiveKey,
                    eventSlotId,
                    _componentHost.CurrentFrame);
                if (lookup.Status == ImageLoadStatus.Ready && lookup.Handle.IsValid)
                {
                    handle = lookup.Handle;
                    isReady = true;
                    slot.LastHandle = handle;
                    slot.PreviousHandle = ImageHandle.None;
                }
                else if (lookup.Status == ImageLoadStatus.Failed)
                {
                    slot.PreviousHandle = ImageHandle.None;
                }
                else if (gapless &&
                         slot.PreviousHandle.IsValid &&
                         _componentHost.Images.IsHandleLive(slot.PreviousHandle))
                {
                    handle = slot.PreviousHandle;
                    isReady = true;
                }
            }
            else if (gapless &&
                     slot.PreviousHandle.IsValid &&
                     (_componentHost.Images is null || _componentHost.Images.IsHandleLive(slot.PreviousHandle)))
            {
                handle = slot.PreviousHandle;
                isReady = true;
            }
        }

        // Apply Placeholder background strictly while loading/errored; once Ready, Class="bg-*" applies.
        if (!isReady && placeholderBackground.IsVisible)
        {
            imgStyle.Background = placeholderBackground;
        }

        uint nodeIdx = EmitNode(
            ElementKind.Image,
            in imgStyle,
            handle.Id,
            handle.Generation,
            componentId,
            stableKey,
            interaction,
            eventSlotId);

        if (slotIndex >= 0 && _componentHost is not null)
        {
            _componentHost.ImageSlots.GetSlotRef(slotIndex).NodeIndex = nodeIdx;
        }

        if (_componentHost is not null &&
            nodeIdx != ElementNode.NoneIndex &&
            (!string.IsNullOrEmpty(altText) || _componentHost.AccessibilityMetadata.Count > 0))
        {
            _componentHost.AccessibilityMetadata.SetLabel(
                new ComponentId(componentId),
                stableKey,
                nodeIdx,
                altText,
                _componentHost.CurrentFrame);
        }

        return nodeIdx;
    }
}
