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
        bool gapless = false,
        string? thumbHash = null,
        string? blurHash = null,
        int transitionMs = 0)
    {
        EnsureActive();

        Style imgStyle = style;
        if (fitOverride.HasValue)
        {
            imgStyle.ImageFit = fitOverride.Value;
        }

        int clampedTransitionMs = Math.Clamp(transitionMs, 0, 10_000);
        ImageHandle handle = ImageHandle.None;
        bool isReady = false;
        int slotIndex = -1;
        ImageHandle placeholderHandle = ImageHandle.None;
        bool placeholderIsSynthetic = false;
        bool hasCrossfade = false;
        float fadeAlpha = 1f;
        float phAspect = 0f;

        if (source.Kind == ImageSourceKind.NativeHandle && source.Handle.IsValid)
        {
            handle = source.Handle;
            isReady = true;
        }
        else if (_componentHost is not null &&
                 (!source.IsEmpty || !string.IsNullOrEmpty(thumbHash) || !string.IsNullOrEmpty(blurHash)))
        {
            bool hasFixedWidth = imgStyle.Width.Unit == DimensionUnit.Pixels && imgStyle.Width.Value > 0f;
            bool hasFixedHeight = imgStyle.Height.Unit == DimensionUnit.Pixels && imgStyle.Height.Value > 0f;
            bool needsPostLayout = !source.IsEmpty && !(hasFixedWidth && hasFixedHeight);
            float dpi = float.IsFinite(_arena.DpiScale) && _arena.DpiScale > 0f ? _arena.DpiScale : 1f;
            float maxFixedPhys = MathF.Max(imgStyle.Width.Value, imgStyle.Height.Value) * dpi;
            ImageCacheManager? images = _componentHost.Images;
            ushort immediateBucket = !source.IsEmpty && !needsPostLayout
                ? (images is not null
                    ? images.ComputeTargetPx(maxFixedPhys)
                    : ImageSlotTable.QuantizeBucket(maxFixedPhys))
                : (ushort)0;

            var ownerId = new ComponentId(componentId);
            uint effectiveKey = stableKey != 0 ? stableKey : (uint)(_nodeCount + 1);
            uint currentFrame = _componentHost.CurrentFrame;
            slotIndex = _componentHost.ImageSlots.AcquireForRender(
                ownerId,
                effectiveKey,
                eventSlotId,
                in source,
                in decodeConstraint,
                immediateBucket,
                needsPostLayout,
                currentFrame,
                gapless,
                out bool cancelCrossfade);

            if (cancelCrossfade)
            {
                _componentHost.Animations.CancelImageCrossfade(ownerId, effectiveKey);
            }

            ref ImageSlotTable.ImageSlot slot = ref _componentHost.ImageSlots.GetSlotRef(slotIndex);
            if (source.IsEmpty)
            {
                slot.PreviousHandle = ImageHandle.None;
                if (images is not null && (!string.IsNullOrEmpty(thumbHash) || !string.IsNullOrEmpty(blurHash)))
                {
                    placeholderHandle = images.ResolveOrDecodePlaceholder(thumbHash, blurHash, currentFrame, out phAspect);
                    placeholderIsSynthetic = placeholderHandle.IsValid;
                    slot.LastPlaceholderHandle = placeholderHandle;
                }
                else
                {
                    slot.LastPlaceholderHandle = ImageHandle.None;
                }
            }
            else
            {
                ushort queryBucket = slot.TargetBucketPx;
                ImageLookupResult lookup = default;
                if (queryBucket > 0 && images is not null)
                {
                    lookup = images.ResolveOrRequestFit(
                        in source,
                        slot.TargetWidthPx,
                        slot.TargetHeightPx,
                        queryBucket,
                        ownerId,
                        effectiveKey,
                        eventSlotId,
                        currentFrame);
                }

                if (lookup.Status == ImageLoadStatus.Ready && lookup.Handle.IsValid)
                {
                    handle = lookup.Handle;
                    isReady = true;

                    bool wasFirstAsyncCompletion = slot.WasAsyncLoad && !slot.HasPresentedReady;
                    if (wasFirstAsyncCompletion)
                    {
                        slot.WasAsyncLoad = false;
                        if (clampedTransitionMs > 0 && !_componentHost.Animations.ReducedMotion)
                        {
                            ImageHandle underlay;
                            bool isSynthetic;
                            if (gapless &&
                                slot.PreviousHandle.IsValid &&
                                images is not null &&
                                images.IsHandleLive(slot.PreviousHandle))
                            {
                                underlay = slot.PreviousHandle;
                                isSynthetic = false;
                            }
                            else if (images is not null &&
                                     (!string.IsNullOrEmpty(thumbHash) || !string.IsNullOrEmpty(blurHash)))
                            {
                                underlay = images.ResolveOrDecodePlaceholder(thumbHash, blurHash, currentFrame, out _);
                                isSynthetic = underlay.IsValid;
                            }
                            else
                            {
                                underlay = ImageHandle.None;
                                isSynthetic = false;
                            }

                            slot.CrossfadePlaceholderHandle = underlay;
                            slot.CrossfadeIsSyntheticPlaceholder = isSynthetic;
                            slot.CrossfadeActive = true;
                            _componentHost.Animations.StartImageCrossfade(ownerId, effectiveKey, clampedTransitionMs * 0.001f);
                        }
                    }

                    slot.HasPresentedReady = true;
                    slot.LastHandle = handle;
                    slot.PreviousHandle = ImageHandle.None;

                    if (slot.CrossfadeActive)
                    {
                        if (clampedTransitionMs <= 0 || _componentHost.Animations.ReducedMotion)
                        {
                            _componentHost.Animations.CancelImageCrossfade(ownerId, effectiveKey);
                            slot.CrossfadeActive = false;
                            slot.CrossfadePlaceholderHandle = ImageHandle.None;
                            slot.CrossfadeIsSyntheticPlaceholder = false;
                            slot.LastPlaceholderHandle = ImageHandle.None;
                        }
                        else
                        {
                            fadeAlpha = _componentHost.Animations.SampleImageCrossfade(ownerId, effectiveKey, out bool isAnimating);
                            if (!isAnimating)
                            {
                                slot.CrossfadeActive = false;
                                slot.CrossfadePlaceholderHandle = ImageHandle.None;
                                slot.CrossfadeIsSyntheticPlaceholder = false;
                                slot.LastPlaceholderHandle = ImageHandle.None;
                            }
                            else
                            {
                                hasCrossfade = true;
                                ImageHandle liveUnderlay = slot.CrossfadePlaceholderHandle;
                                if (liveUnderlay.IsValid && images is not null)
                                {
                                    if (slot.CrossfadeIsSyntheticPlaceholder)
                                    {
                                        if (!images.TouchPlaceholderHandle(liveUnderlay, currentFrame))
                                        {
                                            liveUnderlay = ImageHandle.None;
                                            slot.CrossfadePlaceholderHandle = ImageHandle.None;
                                            slot.CrossfadeIsSyntheticPlaceholder = false;
                                        }
                                    }
                                    else if (!images.IsHandleLive(liveUnderlay))
                                    {
                                        liveUnderlay = ImageHandle.None;
                                        slot.CrossfadePlaceholderHandle = ImageHandle.None;
                                    }
                                }
                                else
                                {
                                    liveUnderlay = ImageHandle.None;
                                }

                                placeholderHandle = liveUnderlay;
                                placeholderIsSynthetic = liveUnderlay.IsValid && slot.CrossfadeIsSyntheticPlaceholder;
                                slot.LastPlaceholderHandle = placeholderIsSynthetic ? liveUnderlay : ImageHandle.None;
                            }
                        }
                    }
                    else
                    {
                        slot.LastPlaceholderHandle = ImageHandle.None;
                    }
                }
                else if (lookup.Status == ImageLoadStatus.Failed)
                {
                    slot.WasAsyncLoad = false;
                    slot.PreviousHandle = ImageHandle.None;
                    if (slot.CrossfadeActive)
                    {
                        _componentHost.Animations.CancelImageCrossfade(ownerId, effectiveKey);
                        slot.CrossfadeActive = false;
                        slot.CrossfadePlaceholderHandle = ImageHandle.None;
                        slot.CrossfadeIsSyntheticPlaceholder = false;
                    }

                    if (images is not null && (!string.IsNullOrEmpty(thumbHash) || !string.IsNullOrEmpty(blurHash)))
                    {
                        placeholderHandle = images.ResolveOrDecodePlaceholder(thumbHash, blurHash, currentFrame, out phAspect);
                        placeholderIsSynthetic = placeholderHandle.IsValid;
                        slot.LastPlaceholderHandle = placeholderHandle;
                    }
                    else
                    {
                        slot.LastPlaceholderHandle = ImageHandle.None;
                    }
                }
                else
                {
                    if (queryBucket > 0 && lookup.Status == ImageLoadStatus.Loading && !slot.HasPresentedReady)
                    {
                        slot.WasAsyncLoad = true;
                    }

                    if (gapless &&
                        slot.PreviousHandle.IsValid &&
                        (images is null || images.IsHandleLive(slot.PreviousHandle)))
                    {
                        handle = slot.PreviousHandle;
                        isReady = true;
                        slot.LastPlaceholderHandle = ImageHandle.None;
                    }
                    else if (slot.HasPresentedReady &&
                             slot.LastHandle.IsValid &&
                             (images is null || images.IsHandleLive(slot.LastHandle)))
                    {
                        handle = slot.LastHandle;
                        isReady = true;
                        slot.LastPlaceholderHandle = ImageHandle.None;
                    }
                    else if (images is not null && (!string.IsNullOrEmpty(thumbHash) || !string.IsNullOrEmpty(blurHash)))
                    {
                        placeholderHandle = images.ResolveOrDecodePlaceholder(thumbHash, blurHash, currentFrame, out phAspect);
                        placeholderIsSynthetic = placeholderHandle.IsValid;
                        slot.LastPlaceholderHandle = placeholderHandle;
                    }
                    else
                    {
                        slot.LastPlaceholderHandle = ImageHandle.None;
                    }
                }
            }
        }

        // Apply Placeholder background while loading/errored, or fade it via 1 - t^3 during active cross-fade.
        if (!isReady)
        {
            if (placeholderBackground.IsVisible)
            {
                imgStyle.Background = placeholderBackground;
            }
        }
        else if (hasCrossfade &&
                 (!placeholderHandle.IsValid || placeholderIsSynthetic) &&
                 !style.Background.IsVisible &&
                 placeholderBackground.IsVisible)
        {
            float bgAlphaScale = Math.Clamp(1f - (fadeAlpha * fadeAlpha * fadeAlpha), 0f, 1f);
            imgStyle.Background = ScaleColorTokenAlpha(placeholderBackground, bgAlphaScale);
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

        if (nodeIdx != ElementNode.NoneIndex)
        {
            bool needExt = hasCrossfade || (!isReady && placeholderHandle.IsValid);
            bool autoAxis = (imgStyle.Width.Unit == DimensionUnit.Auto) ^ (imgStyle.Height.Unit == DimensionUnit.Auto);
            bool candidateAutoAspect =
                !isReady &&
                phAspect > 0f &&
                float.IsFinite(phAspect) &&
                autoAxis &&
                imgStyle.AspectRatio == AspectRatioPreset.None;

            if (needExt || candidateAutoAspect)
            {
                NodeExt ext = GetOrDefaultNodeExt(nodeIdx);
                bool extModified = false;

                if (hasCrossfade)
                {
                    ext.ImagePlaceholderHandle = placeholderHandle;
                    ext.ImageIsSyntheticPlaceholder = placeholderIsSynthetic;
                    ext.ImageCrossfadeAlpha = fadeAlpha;
                    extModified = true;
                }
                else if (!isReady && placeholderHandle.IsValid)
                {
                    ext.ImagePlaceholderHandle = placeholderHandle;
                    ext.ImageIsSyntheticPlaceholder = true;
                    ext.ClearImageCrossfade();
                    extModified = true;
                }

                if (candidateAutoAspect && !ext.HasCustomAspectRatio)
                {
                    bool hasDiagAspectOverride =
                        _componentHost is { HasDiagnosticsOverrides: true } &&
                        componentId != 0 &&
                        stableKey != 0 &&
                        _componentHost.TryGetDiagnosticsStyleOverride(componentId, stableKey, out StyleOverride diagPatch) &&
                        diagPatch.HasNodeExt &&
                        (diagPatch.NodeExt.Mask & NodeExtPatchMask.CustomAspectRatio) != 0;
                    if (!hasDiagAspectOverride)
                    {
                        ext.SetCustomAspectRatio(phAspect);
                        extModified = true;
                    }
                }

                if (extModified)
                {
                    _ = TryAttachNodeExt(nodeIdx, in ext);
                }
            }
        }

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

    private static ColorToken ScaleColorTokenAlpha(ColorToken token, float scale)
    {
        float clamped = Math.Clamp(scale, 0f, 1f);
        if (token.IsLiteral)
        {
            uint rgb = token.LiteralRgba8 & 0xFFFF_FF00u;
            byte baseAlpha = (byte)(token.LiteralRgba8 & 0xFFu);
            byte scaledAlpha = (byte)Math.Clamp((int)MathF.Round(baseAlpha * clamped), 0, 255);
            return ColorToken.FromHexRgba(rgb | scaledAlpha);
        }

        if (token.PaletteIndex < ThemePalette.SlotCount)
        {
            byte scaledAlpha = (byte)Math.Clamp((int)MathF.Round(token.ThemeAlphaMultiplier * clamped * 255f), 0, 255);
            return ColorToken.FromThemeSlot(token.PaletteIndex, scaledAlpha);
        }

        return ColorToken.Transparent;
    }
}
