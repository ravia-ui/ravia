namespace Ravia;

internal unsafe partial struct FrameBuilderState
{
    internal readonly uint CanvasCommandCount => _canvasCommandCount;
    internal readonly uint CanvasPointCount => _canvasPointCount;
    internal readonly float ViewportWidth => _arena?.LogicalWidth ?? 0f;
    internal readonly float ViewportHeight => _arena?.LogicalHeight ?? 0f;

    /// <summary>
    /// Opens an <see cref="ElementKind.Canvas"/> container node, resolves settled layout dimensions
    /// (registering a layout-settle waiter for <c>RaviaOffscreenRenderer</c> and initial
    /// live layout parity), and returns a <see cref="CanvasDrawContext"/> ready for zero-GC drawing.
    /// </summary>
    internal CanvasDrawContext BeginCanvas(
        in Style style,
        out uint nodeIndex,
        out float settledWidth,
        out float settledHeight,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        EnsureActive();
        Style mergedStyle = style;
        NodeExt ext = default;
        ApplyDiagnosticsOverrideIfAny(componentId, stableKey, ref mergedStyle, ref ext, out bool modifiedNodeExt);

        nodeIndex = OpenContainer(
            in mergedStyle,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            skipDiagnosticsPatch: true,
            kind: ElementKind.Canvas);

        settledWidth = mergedStyle.Width.Unit == DimensionUnit.Pixels && float.IsFinite(mergedStyle.Width.Value) && mergedStyle.Width.Value > 0f
            ? mergedStyle.Width.Value
            : 0f;
        settledHeight = mergedStyle.Height.Unit == DimensionUnit.Pixels && float.IsFinite(mergedStyle.Height.Value) && mergedStyle.Height.Value > 0f
            ? mergedStyle.Height.Value
            : 0f;

        if (nodeIndex == ElementNode.NoneIndex)
        {
            return default;
        }

        if (modifiedNodeExt && !ext.IsDefault)
        {
            _ = TryAttachNodeExt(nodeIndex, in ext);
        }

        if (_componentHost is not null && componentId != 0)
        {
            var owner = new ComponentId(componentId);
            if (_componentHost.TryGetSettledLayoutSize(owner, out float measuredW, out float measuredH, stableKey))
            {
                settledWidth = measuredW;
                settledHeight = measuredH;
            }

            _componentHost.RegisterLayoutSettleWaiter(owner, nodeIndex, settledWidth, settledHeight, stableKey);
        }

        return new CanvasDrawContext(
            _canvasCommands,
            _canvasPoints,
            _gradients,
            _utf8Base,
            _arena,
            _generation,
            _canvasCommandCount,
            _canvasPointCount,
            _gradientCount,
            _utf8ByteCount);
    }

    /// <summary>
    /// Commits a <see cref="CanvasDrawContext"/>'s commands onto <paramref name="canvasNodeIndex"/>
    /// (auto-balancing any unclosed clips and transforms) while keeping the canvas container open for optional
    /// <c>.ravia</c> overlay children.
    /// </summary>
    internal void CommitCanvasCommands(uint canvasNodeIndex, scoped CanvasDrawContext ctx)
    {
        if (!ctx.IsActive)
        {
            if (ctx.Truncated)
            {
                _truncated = true;
            }

            return;
        }

        ctx.AutoBalanceClips();
        if (ctx.Truncated)
        {
            _truncated = true;
        }

        _canvasCommandCount = ctx.FinalCommandCount;
        _canvasPointCount = ctx.FinalPointCount;
        _gradientCount = ctx.FinalGradientCount;
        _utf8ByteCount = ctx.FinalUtf8ByteCount;
        _arena.SyncCounts(_nodeCount, _utf8ByteCount, _rootNodeIndex, _hasOverlays);
        _arena.SyncM5a2Counts(_imageCropCount, _gradientCount);
        _arena.SyncM5b1Counts(_canvasCommandCount, _canvasPointCount);

        uint emitted = ctx.EmittedCommandCount;
        if (emitted == 0 || canvasNodeIndex >= _nodeCount)
        {
            return;
        }

        NodeExt ext = GetOrDefaultNodeExt(canvasNodeIndex);
        ext.CanvasCmdStart = ctx.CommandStart;
        ext.CanvasCmdCount = emitted;
        _ = TryAttachNodeExt(canvasNodeIndex, in ext);
    }

    internal void EndCanvas() => CloseContainer();
}
