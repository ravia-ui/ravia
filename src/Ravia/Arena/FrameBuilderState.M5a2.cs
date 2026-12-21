namespace Ravia;

internal unsafe partial struct FrameBuilderState
{
    internal readonly uint ImageCropCount => _imageCropCount;
    internal readonly uint GradientCount => _gradientCount;

    /// <summary>
    /// Attaches a custom float aspect ratio (<c>width / height</c>) to <paramref name="nodeIndex"/>
    /// inside <see cref="NodeExt"/>, preserving any existing typography/crop/gradient metadata (0 B GC).
    /// </summary>
    internal bool TryAttachCustomAspectRatio(uint nodeIndex, float? aspectRatio)
    {
        EnsureActive();
        if (nodeIndex >= _nodeCount)
        {
            return false;
        }

        NodeExt ext = GetOrDefaultNodeExt(nodeIndex);
        ext.SetCustomAspectRatio(aspectRatio);
        return ext.IsDefault && _nodeExtIndices[nodeIndex] == 0
            ? true
            : TryAttachNodeExt(nodeIndex, in ext);
    }

    /// <summary>
    /// Attaches a sanitized <see cref="ImageCrop"/> side-table entry to <paramref name="nodeIndex"/>
    /// (0 B GC, triggers 0 <c>taffy</c> relayouts).
    /// </summary>
    internal bool TryAttachImageCrop(uint nodeIndex, in ImageCrop crop)
    {
        EnsureActive();
        if (nodeIndex >= _nodeCount)
        {
            return false;
        }

        ImageCrop sanitized = crop.Sanitize();
        if (sanitized.IsDefault)
        {
            ushort existingExtIdx = _nodeExtIndices[nodeIndex];
            if (existingExtIdx != 0 && existingExtIdx <= _nodeExtCount)
            {
                _nodeExts[existingExtIdx - 1].ImageCropIndex = 0;
            }

            return true;
        }

        NodeExt ext = GetOrDefaultNodeExt(nodeIndex);
        ushort existingCropIdx = ext.ImageCropIndex;
        if (existingCropIdx != 0 && existingCropIdx <= _imageCropCount)
        {
            _imageCrops[existingCropIdx - 1] = sanitized;
            return true;
        }

        if (_imageCropCount >= FrameArena.MaxImageCrops)
        {
            _truncated = true;
            return false;
        }

        _imageCrops[_imageCropCount] = sanitized;
        _imageCropCount++;
        _arena.SyncM5a2Counts(_imageCropCount, _gradientCount);
        ext.ImageCropIndex = (ushort)_imageCropCount;
        return TryAttachNodeExt(nodeIndex, in ext);
    }

    /// <summary>
    /// Attaches an active <see cref="GradientSpec"/> side-table entry to <paramref name="nodeIndex"/>,
    /// or clears any existing gradient when <paramref name="gradient"/> is inactive (0 B GC, 0 relayouts).
    /// </summary>
    internal bool TryAttachGradient(uint nodeIndex, in GradientSpec gradient)
    {
        EnsureActive();
        if (nodeIndex >= _nodeCount)
        {
            return false;
        }

        if (!gradient.IsActive)
        {
            ushort existingExtIdx = _nodeExtIndices[nodeIndex];
            if (existingExtIdx != 0 && existingExtIdx <= _nodeExtCount)
            {
                _nodeExts[existingExtIdx - 1].GradientIndex = 0;
            }

            return true;
        }

        NodeExt ext = GetOrDefaultNodeExt(nodeIndex);
        ushort existingGradIdx = ext.GradientIndex;
        if (existingGradIdx != 0 && existingGradIdx <= _gradientCount)
        {
            _gradients[existingGradIdx - 1] = gradient;
            return true;
        }

        if (_gradientCount >= FrameArena.MaxGradients)
        {
            _truncated = true;
            return false;
        }

        _gradients[_gradientCount] = gradient;
        _gradientCount++;
        _arena.SyncM5a2Counts(_imageCropCount, _gradientCount);
        ext.GradientIndex = (ushort)_gradientCount;
        return TryAttachNodeExt(nodeIndex, in ext);
    }

    /// <summary>
    /// Attaches an explicit desktop <see cref="CursorStyle"/> to <paramref name="nodeIndex"/> inside
    /// <see cref="NodeExt"/> without affecting layout (0 B GC, 0 relayouts).
    /// </summary>
    internal bool TryAttachCursorStyle(uint nodeIndex, CursorStyle cursor)
    {
        EnsureActive();
        if (nodeIndex >= _nodeCount)
        {
            return false;
        }

        NodeExt ext = GetOrDefaultNodeExt(nodeIndex);
        ext.CursorStyle = cursor;
        return ext.IsDefault && _nodeExtIndices[nodeIndex] == 0
            ? true
            : TryAttachNodeExt(nodeIndex, in ext);
    }

    /// <summary>
    /// Uniform element-local post-emit attachment helper used by generated <c>.ravia</c> code for
    /// custom float <c>aspect-[w/h]</c>, GPU gradients, desktop mouse cursors, and <c>&lt;Image&gt;</c>/<c>&lt;SvgImage&gt;</c>
    /// focal/zoom crops (strictly isolated from inheritable typography <c>_nodeExtScopes</c>; 0 B GC).
    /// </summary>
    internal void AttachNodeVisuals(
        uint nodeIndex,
        float customAspectRatio,
        bool hasCustomAspectRatio,
        in GradientSpec gradient,
        bool hasGradient,
        bool clearGradient = false,
        CursorStyle cursor = CursorStyle.Auto,
        bool hasCursor = false)
    {
        EnsureActive();
        if (nodeIndex >= _nodeCount)
        {
            return;
        }

        if (hasCustomAspectRatio)
        {
            float? ratio = float.IsFinite(customAspectRatio) && customAspectRatio > 0f
                ? customAspectRatio
                : null;
            _ = TryAttachCustomAspectRatio(nodeIndex, ratio);
        }

        if (clearGradient)
        {
            GradientSpec none = GradientSpec.None;
            _ = TryAttachGradient(nodeIndex, in none);
        }
        else if (hasGradient && gradient.IsActive)
        {
            _ = TryAttachGradient(nodeIndex, in gradient);
        }

        if (hasCursor)
        {
            _ = TryAttachCursorStyle(nodeIndex, cursor);
        }

        // Preserve live diagnostics overrides (M4f) above base/compiled Class visuals (0 B GC).
        if (_componentHost is { HasDiagnosticsOverrides: true })
        {
            ref readonly ElementNode node = ref _nodes[nodeIndex];
            if (node.ComponentId != 0 &&
                node.StableKey != 0 &&
                _componentHost.TryGetDiagnosticsStyleOverride(node.ComponentId, node.StableKey, out StyleOverride diagPatch))
            {
                if (diagPatch.HasNodeExt && (diagPatch.NodeExt.Mask & NodeExtPatchMask.CustomAspectRatio) != 0)
                {
                    _ = TryAttachCustomAspectRatio(nodeIndex, diagPatch.NodeExt.CustomAspectRatio);
                }

                if (diagPatch.HasNodeExt && (diagPatch.NodeExt.Mask & NodeExtPatchMask.CursorStyle) != 0)
                {
                    byte rawCursor = (byte)(((ushort)(diagPatch.NodeExt.Flags & NodeExtFlags.CursorStyleMask)) >> 12);
                    CursorStyle diagCursor = rawCursor <= (byte)CursorStyle.ResizeNesw ? (CursorStyle)rawCursor : CursorStyle.Auto;
                    _ = TryAttachCursorStyle(nodeIndex, diagCursor);
                }

                if (diagPatch.HasGradient)
                {
                    GradientSpec diagGrad = diagPatch.GradientCleared ? GradientSpec.None : diagPatch.Gradient;
                    _ = TryAttachGradient(nodeIndex, in diagGrad);
                }
            }
        }
    }

    private readonly NodeExt GetOrDefaultNodeExt(uint nodeIndex)
    {
        ushort existingIdx = _nodeExtIndices[nodeIndex];
        return existingIdx != 0 && existingIdx <= _nodeExtCount
            ? _nodeExts[existingIdx - 1]
            : NodeExt.Default;
    }
}
