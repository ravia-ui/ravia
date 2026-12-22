using System.Globalization;
using System.Text;

namespace Ravia.Testing;

/// <summary>
/// Deterministic visual and layout linter analyzing a laid-out <see cref="UiTreeSnapshot"/>,
/// <see cref="FrameArena"/>, <see cref="ITextMetricsProvider"/>, and <see cref="ThemePalette"/> across
/// 5 default rules (silent child overflow, unexpected text truncation, sibling interactive hit-rect overlap,
/// sub-44pt touch targets, and WCAG 2.1 AA text contrast) plus opt-in <see cref="VisualLintRule.DuplicateTarget"/>.
/// </summary>
public static class VisualLinter
{
    /// <summary>Runs enabled lint rules over <paramref name="tree"/> and returns a structured <see cref="VisualLintReport"/>.</summary>
    public static VisualLintReport Analyze(
        UiTreeSnapshot tree,
        FrameArena arena,
        ComponentHost? host,
        ITextMetricsProvider? textMetrics,
        in ThemePalette palette,
        VisualLintOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(arena);
        VisualLintOptions opts = options ?? VisualLintOptions.Default;

        if (opts.Rules == VisualLintRule.None)
        {
            return new VisualLintReport(Array.Empty<VisualLintViolation>());
        }

        ReadOnlySpan<ElementNode> arenaNodes = arena.ActiveNodes;
        bool checkDuplicates = (opts.Rules & VisualLintRule.DuplicateTarget) != 0;
        if (tree.Roots.Count == 0 && (!checkDuplicates || arenaNodes.IsEmpty))
        {
            return new VisualLintReport(Array.Empty<VisualLintViolation>());
        }

        var violations = new List<VisualLintViolation>();
        var interactiveByLayer = new Dictionary<int, List<InteractiveEntry>>();
        var ancestorMap = new Dictionary<uint, uint>();
        Dictionary<uint, UiTreeNode>? projectedByIndex = checkDuplicates ? new Dictionary<uint, UiTreeNode>() : null;

        for (int r = 0; r < tree.Roots.Count; r++)
        {
            WalkNode(
                tree.Roots[r],
                parent: null,
                tree,
                arena,
                arenaNodes,
                textMetrics,
                in palette,
                opts,
                violations,
                interactiveByLayer,
                ancestorMap,
                projectedByIndex);
        }

        if ((opts.Rules & VisualLintRule.InteractiveOverlap) != 0)
        {
            CheckInteractiveOverlap(interactiveByLayer, ancestorMap, opts, violations);
        }

        if (checkDuplicates && !arenaNodes.IsEmpty)
        {
            CheckDuplicateTargets(arena, arenaNodes, host, projectedByIndex, opts, violations);
        }

        return new VisualLintReport(violations);
    }

    private static void WalkNode(
        UiTreeNode node,
        UiTreeNode? parent,
        UiTreeSnapshot tree,
        FrameArena arena,
        ReadOnlySpan<ElementNode> arenaNodes,
        ITextMetricsProvider? textMetrics,
        in ThemePalette palette,
        VisualLintOptions opts,
        List<VisualLintViolation> violations,
        Dictionary<int, List<InteractiveEntry>> interactiveByLayer,
        Dictionary<uint, uint> ancestorMap,
        Dictionary<uint, UiTreeNode>? projectedByIndex)
    {
        if (node.ComponentId == DiagnosticsOverlayIds.SentinelComponentId)
        {
            return;
        }

        if (projectedByIndex is not null)
        {
            projectedByIndex[node.NodeIndex] = node;
        }

        if (parent is not null)
        {
            ancestorMap[node.NodeIndex] = parent.NodeIndex;
        }

        bool ignored = IsNodeIgnored(node, opts);
        if (!ignored && node.IsVisible && !node.IsOccludedByModal)
        {
            if (parent is not null && (opts.Rules & VisualLintRule.ChildOverflow) != 0)
            {
                CheckChildOverflow(node, parent, arenaNodes, opts, violations);
            }

            if ((opts.Rules & VisualLintRule.TextTruncation) != 0 &&
                node.Kind is ElementKind.Text or ElementKind.RichText &&
                !node.IsInsideTextInput &&
                !string.IsNullOrEmpty(node.Text))
            {
                CheckTextTruncation(node, tree, arena, arenaNodes, textMetrics, opts, violations);
            }

            if (node.IsInteractive && !IsOverlayScrollbarThumb(node, parent, arenaNodes))
            {
                if ((opts.Rules & VisualLintRule.TouchTargetSize) != 0 &&
                    (tree.InputModality == InputModality.Touch || opts.AlwaysCheckTouchTargets))
                {
                    CheckTouchTargetSize(node, opts, violations);
                }

                if ((opts.Rules & VisualLintRule.InteractiveOverlap) != 0 && !node.ClippedBounds.IsEmpty)
                {
                    if (!interactiveByLayer.TryGetValue(node.OverlayLayer, out List<InteractiveEntry>? list))
                    {
                        list = new List<InteractiveEntry>(8);
                        interactiveByLayer[node.OverlayLayer] = list;
                    }

                    list.Add(new InteractiveEntry(node));
                }
            }

            if ((opts.Rules & VisualLintRule.WcagContrast) != 0 &&
                node.Kind is ElementKind.Text or ElementKind.RichText &&
                !string.IsNullOrEmpty(node.Text))
            {
                CheckWcagContrast(node, arenaNodes, in palette, opts, violations);
            }
        }

        for (int i = 0; i < node.Children.Count; i++)
        {
            WalkNode(
                node.Children[i],
                parent: node,
                tree,
                arena,
                arenaNodes,
                textMetrics,
                in palette,
                opts,
                violations,
                interactiveByLayer,
                ancestorMap,
                projectedByIndex);
        }
    }

    private static bool IsOverlayScrollbarThumb(
        UiTreeNode node,
        UiTreeNode? parent,
        ReadOnlySpan<ElementNode> arenaNodes)
    {
        if (parent is null || (parent.InteractionFlags & InteractionFlags.Scrollable) == 0)
        {
            return false;
        }

        if (node.NodeIndex >= (uint)arenaNodes.Length)
        {
            return false;
        }

        ref readonly ElementNode raw = ref arenaNodes[(int)node.NodeIndex];
        return raw.EventSlotId == ElementNode.NoEventSlot &&
            raw.Style.Background == ColorToken.FromTheme(ThemeColorId.ScrollbarThumb);
    }

    private static void CheckChildOverflow(
        UiTreeNode child,
        UiTreeNode parent,
        ReadOnlySpan<ElementNode> arenaNodes,
        VisualLintOptions opts,
        List<VisualLintViolation> violations)
    {
        // Skip ScrollView parents, OverlayPortal roots, internal TextInput/TextArea subtrees, and invisible parents.
        if ((parent.InteractionFlags & InteractionFlags.Scrollable) != 0 ||
            child.IsOverlay ||
            parent.IsTextInput ||
            parent.IsInsideTextInput ||
            child.IsInsideTextInput ||
            parent.TransformedBounds.IsEmpty)
        {
            return;
        }

        // Skip intentional GPU transform visuals (e.g., indeterminate ProgressBar slide, Slider thumb scale) inside Clip containers.
        if (!opts.CheckClippedAnimatedTransforms &&
            child.HasActiveTransform &&
            parent.Overflow == OverflowMode.Clip)
        {
            return;
        }

        bool scrollX = parent.Overflow == OverflowMode.Scroll;
        bool scrollY = scrollX;
        if (parent.NodeIndex < (uint)arenaNodes.Length)
        {
            ref readonly ElementNode rawParent = ref arenaNodes[(int)parent.NodeIndex];
            scrollX = rawParent.Style.Overflow == OverflowMode.Scroll;
            scrollY = rawParent.Style.OverflowY == OverflowAxis.Scroll ||
                (rawParent.Style.OverflowY == OverflowAxis.Inherit && scrollX);
        }

        float tol = MathF.Max(0f, opts.OverflowTolerancePt);
        UiRect p = parent.TransformedBounds;
        UiRect c = child.TransformedBounds;

        float leftOver = scrollX ? 0f : p.X - c.X;
        float topOver = scrollY ? 0f : p.Y - c.Y;
        float rightOver = scrollX ? 0f : c.Right - p.Right;
        float bottomOver = scrollY ? 0f : c.Bottom - p.Bottom;
        float maxOver = MathF.Max(MathF.Max(leftOver, topOver), MathF.Max(rightOver, bottomOver));

        if (maxOver > tol)
        {
            string edge = maxOver == rightOver ? "right"
                : maxOver == bottomOver ? "bottom"
                : maxOver == leftOver ? "left"
                : "top";
            violations.Add(new VisualLintViolation(
                VisualLintRule.ChildOverflow,
                child.NodeIndex,
                child.TestId,
                child.Text,
                c,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Child overflows non-scrolling parent node#{parent.NodeIndex} on {edge} edge by {maxOver:F1} pt (tolerance {tol:F1} pt)."),
                RelatedNodeIndex: parent.NodeIndex,
                RelatedTestId: parent.TestId));
        }
    }

    private static void CheckTextTruncation(
        UiTreeNode node,
        UiTreeSnapshot tree,
        FrameArena arena,
        ReadOnlySpan<ElementNode> arenaNodes,
        ITextMetricsProvider? textMetrics,
        VisualLintOptions opts,
        List<VisualLintViolation> violations)
    {
        bool hasExplicitEllipsis = (node.StyleFlags & StyleFlags.TextEllipsis) != 0;
        if (hasExplicitEllipsis && !opts.FlagExplicitEllipsis)
        {
            return;
        }

        if (node.NodeIndex >= (uint)arenaNodes.Length)
        {
            return;
        }

        ref readonly ElementNode raw = ref arenaNodes[(int)node.NodeIndex];
        float border2 = MathF.Max(0f, raw.Style.BorderWidth) * 2f;
        float padH = MathF.Max(0f, raw.Style.Padding.Left) + MathF.Max(0f, raw.Style.Padding.Right);
        float padV = MathF.Max(0f, raw.Style.Padding.Top) + MathF.Max(0f, raw.Style.Padding.Bottom);
        float availW = MathF.Max(0f, node.Bounds.Width - padH - border2);
        float availH = MathF.Max(0f, node.Bounds.Height - padV - border2);

        if (availW <= 0.01f || availH <= 0.01f)
        {
            violations.Add(new VisualLintViolation(
                VisualLintRule.TextTruncation,
                node.NodeIndex,
                node.TestId,
                node.Text,
                node.TransformedBounds,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Non-empty text has collapsed inner layout area ({availW:F1}x{availH:F1} pt).")));
            return;
        }

        if (textMetrics is null)
        {
            return;
        }

        ReadOnlySpan<byte> utf8 = arena.GetNodeUtf8Text(in raw);
        if (utf8.IsEmpty)
        {
            return;
        }

        float fontSize = raw.Style.FontSize > 0f ? raw.Style.FontSize : 14f;
        float lineHeight = raw.Style.LineHeight > 0f ? raw.Style.LineHeight : MathF.Ceiling(fontSize * 1.35f);
        ushort weight = raw.Style.FontWeight > 0 ? raw.Style.FontWeight : (ushort)400;
        float dpi = tree.DpiScale > 0f ? tree.DpiScale : 1f;
        float tol = MathF.Max(0f, opts.TruncationTolerancePt);

        // Single-line measurement ONLY when TextNoWrap is explicitly set; otherwise wrap and check height overflow.
        if ((raw.Style.Flags & StyleFlags.TextNoWrap) != 0)
        {
            float measuredW = textMetrics.MeasureCaretX(utf8, utf8.Length, fontSize, lineHeight, weight, dpi);
            if (measuredW > availW + tol)
            {
                violations.Add(new VisualLintViolation(
                    VisualLintRule.TextTruncation,
                    node.NodeIndex,
                    node.TestId,
                    node.Text,
                    node.TransformedBounds,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Single-line text requires {measuredW:F1} pt width but only {availW:F1} pt is available (overshoot {measuredW - availW:F1} pt).")));
            }
        }
        else if (raw.Style.Overflow == OverflowMode.Clip ||
                 raw.Style.EffectiveOverflowY == OverflowMode.Clip ||
                 raw.Style.Height.Unit != DimensionUnit.Auto ||
                 raw.Style.MaxHeight.Unit != DimensionUnit.Auto)
        {
            MultilineCaretMetrics metrics = textMetrics.MeasureMultilineCaret(
                utf8,
                utf8.Length,
                availW,
                fontSize,
                lineHeight,
                weight,
                dpi);
            if (metrics.ContentHeight > availH + tol)
            {
                violations.Add(new VisualLintViolation(
                    VisualLintRule.TextTruncation,
                    node.NodeIndex,
                    node.TestId,
                    node.Text,
                    node.TransformedBounds,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Wrapped text requires {metrics.ContentHeight:F1} pt height at width {availW:F1} pt but only {availH:F1} pt is available (overshoot {metrics.ContentHeight - availH:F1} pt).")));
            }
        }
    }

    private static void CheckTouchTargetSize(
        UiTreeNode node,
        VisualLintOptions opts,
        List<VisualLintViolation> violations)
    {
        float minSize = MathF.Max(1f, opts.MinTouchTargetPt);
        UiRect bounds = node.TransformedBounds;
        if (bounds.Width + 0.01f < minSize || bounds.Height + 0.01f < minSize)
        {
            violations.Add(new VisualLintViolation(
                VisualLintRule.TouchTargetSize,
                node.NodeIndex,
                node.TestId,
                node.Text ?? node.AriaLabel,
                bounds,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Interactive touch target is {bounds.Width:F1}x{bounds.Height:F1} pt (< {minSize:F0}x{minSize:F0} pt minimum under InputModality.Touch).")));
        }
    }

    private static void CheckInteractiveOverlap(
        Dictionary<int, List<InteractiveEntry>> interactiveByLayer,
        Dictionary<uint, uint> ancestorMap,
        VisualLintOptions opts,
        List<VisualLintViolation> violations)
    {
        float tol = MathF.Max(0f, opts.OverlapTolerancePt);
        foreach (KeyValuePair<int, List<InteractiveEntry>> pair in interactiveByLayer)
        {
            List<InteractiveEntry> entries = pair.Value;
            for (int i = 0; i < entries.Count; i++)
            {
                UiTreeNode a = entries[i].Node;
                for (int j = i + 1; j < entries.Count; j++)
                {
                    UiTreeNode b = entries[j].Node;
                    if (IsAncestor(a.NodeIndex, b.NodeIndex, ancestorMap) ||
                        IsAncestor(b.NodeIndex, a.NodeIndex, ancestorMap))
                    {
                        continue;
                    }

                    UiRect inter = a.ClippedBounds.Intersect(b.ClippedBounds);
                    if (inter.Width > tol && inter.Height > tol)
                    {
                        violations.Add(new VisualLintViolation(
                            VisualLintRule.InteractiveOverlap,
                            a.NodeIndex,
                            a.TestId,
                            a.Text ?? a.AriaLabel,
                            inter,
                            string.Create(
                                CultureInfo.InvariantCulture,
                                $"Interactive element node#{a.NodeIndex} overlaps sibling/peer node#{b.NodeIndex} in layer {pair.Key} by {inter.Width:F1}x{inter.Height:F1} pt."),
                            RelatedNodeIndex: b.NodeIndex,
                            RelatedTestId: b.TestId));
                    }
                }
            }
        }
    }

    private static void CheckWcagContrast(
        UiTreeNode node,
        ReadOnlySpan<ElementNode> arenaNodes,
        in ThemePalette palette,
        VisualLintOptions opts,
        List<VisualLintViolation> violations)
    {
        if (node.IsPlaceholderText && !opts.CheckPlaceholders)
        {
            return;
        }

        if (node.EffectiveOpacity < 0.99f && !opts.CheckDisabledControls)
        {
            return;
        }

        if (node.NodeIndex >= (uint)arenaNodes.Length)
        {
            return;
        }

        ref readonly ElementNode raw = ref arenaNodes[(int)node.NodeIndex];
        ThemeColorRgba rawFg = palette.Resolve(raw.Style.TextColor);
        if (rawFg.A <= 0.001f)
        {
            return;
        }

        ThemeColorRgba effBg = TryParseHexRgba(node.EffectiveBackgroundHex, out ThemeColorRgba parsedBg)
            ? parsedBg
            : palette.GetColor(ThemeColorId.AppBackground);

        ThemeColorRgba effectiveFg = UiTreeProjector.CompositeOver(
            new ThemeColorRgba(rawFg.R, rawFg.G, rawFg.B, rawFg.A * node.EffectiveOpacity),
            effBg);

        double ratio = ComputeContrastRatio(effectiveFg, effBg);
        float fontSize = node.FontSize > 0f ? node.FontSize : 14f;
        bool isLargeText = fontSize >= 18f || (fontSize >= 14f && node.FontWeight >= 700);
        double minRatio = isLargeText ? opts.MinLargeTextContrast : opts.MinNormalTextContrast;

        if (ratio + 0.005 < minRatio)
        {
            violations.Add(new VisualLintViolation(
                VisualLintRule.WcagContrast,
                node.NodeIndex,
                node.TestId,
                node.Text,
                node.TransformedBounds,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Text contrast {ratio:F2}:1 is below WCAG AA {(isLargeText ? "large" : "normal")} threshold {minRatio:F1}:1 (fg={UiTreeProjector.FormatHexRgba(effectiveFg)}, bg={UiTreeProjector.FormatHexRgba(effBg)}).")));
        }
    }

    /// <summary>Computes the WCAG 2.1 contrast ratio between two opaque/composited sRGB colors in <c>[1, 21]</c>.</summary>
    public static double ComputeContrastRatio(ThemeColorRgba foreground, ThemeColorRgba background)
    {
        double l1 = ComputeRelativeLuminance(foreground);
        double l2 = ComputeRelativeLuminance(background);
        double lighter = Math.Max(l1, l2);
        double darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    /// <summary>Computes WCAG 2.1 relative luminance using the standard sRGB linearization threshold (<c>0.04045</c>).</summary>
    public static double ComputeRelativeLuminance(ThemeColorRgba color)
    {
        double r = LinearizeSrgb(color.R);
        double g = LinearizeSrgb(color.G);
        double b = LinearizeSrgb(color.B);
        return (0.2126 * r) + (0.7152 * g) + (0.0722 * b);
    }

    private static double LinearizeSrgb(float channel)
    {
        double c = Math.Clamp((double)channel, 0.0, 1.0);
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    private static bool TryParseHexRgba(string? hex, out ThemeColorRgba color)
    {
        if (hex is not null && hex.Length == 9 && hex[0] == '#' &&
            uint.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint packed))
        {
            color = ThemeColorRgba.FromHexRgba(packed);
            return true;
        }

        color = default;
        return false;
    }

    private static bool IsAncestor(uint candidateAncestor, uint nodeIndex, Dictionary<uint, uint> parentMap)
    {
        uint cursor = nodeIndex;
        int guard = 0;
        while (guard++ < FrameBuilder.MaxDepth + 8 && parentMap.TryGetValue(cursor, out uint parent))
        {
            if (parent == candidateAncestor)
            {
                return true;
            }

            cursor = parent;
        }

        return false;
    }

    private static bool IsNodeIgnored(UiTreeNode node, VisualLintOptions opts)
    {
        if (opts.IgnoredTestIds is not null && node.TestId is not null && opts.IgnoredTestIds.Contains(node.TestId))
        {
            return true;
        }

        return opts.IgnoreNode is not null && opts.IgnoreNode(node);
    }

    private static void CheckDuplicateTargets(
        FrameArena arena,
        ReadOnlySpan<ElementNode> arenaNodes,
        ComponentHost? host,
        Dictionary<uint, UiTreeNode>? projectedByIndex,
        VisualLintOptions opts,
        List<VisualLintViolation> violations)
    {
        ReadOnlySpan<LayoutBox> layoutBoxes = arena.ActiveLayoutBoxes;
        Span<byte> visibleBitsStorage = stackalloc byte[(FrameArena.MaxNodes + 7) >> 3];
        ReadOnlySpan<byte> visibleBits = BuildArenaVisibilityBitset(arenaNodes, visibleBitsStorage, out bool useBitset);

        var seen = new Dictionary<(uint ComponentId, uint StableKey), List<DuplicateTargetEntry>>();
        for (int i = 0; i < arenaNodes.Length; i++)
        {
            if (useBitset && (visibleBits[i >> 3] & (1 << (i & 7))) == 0)
            {
                continue;
            }

            ref readonly ElementNode raw = ref arenaNodes[i];
            if (!IsTrackedDuplicateTarget(in raw))
            {
                continue;
            }

            uint nodeIndex = (uint)i;
            UiTreeNode? projected = null;
            if (projectedByIndex is not null)
            {
                _ = projectedByIndex.TryGetValue(nodeIndex, out projected);
            }

            string? testId = projected?.TestId;
            string? ariaLabel = projected?.AriaLabel;
            NodeMetadataSnapshot meta = default;
            bool hasMeta = false;
            string? text = projected is not null ? (projected.Text ?? projected.AriaLabel) : null;
            if (projected is null && host is not null &&
                host.AccessibilityMetadata.TryGetNodeMetadata(nodeIndex, out meta))
            {
                hasMeta = true;
                testId = meta.TestId;
                ariaLabel = meta.Label;
                text = meta.Label;
            }

            if (text is null && raw.Kind is ElementKind.Text or ElementKind.RichText)
            {
                ReadOnlySpan<byte> utf8 = arena.GetNodeUtf8Text(in raw);
                if (!utf8.IsEmpty)
                {
                    text = Encoding.UTF8.GetString(utf8);
                }
            }

            UiRect bounds = ResolveDuplicateTargetBounds(projected, layoutBoxes, i);
            if (projected is not null)
            {
                if (IsNodeIgnored(projected, opts))
                {
                    continue;
                }
            }
            else
            {
                if (opts.IgnoredTestIds is not null && testId is not null && opts.IgnoredTestIds.Contains(testId))
                {
                    continue;
                }

                if (opts.IgnoreNode is not null)
                {
                    bool isTextInput = (raw.Style.Flags & StyleFlags.RoleTextInput) != 0;
                    bool isPassword = false;
                    bool isReadOnly = false;
                    string? fallbackText = text;
                    if (isTextInput && host is not null)
                    {
                        if (host.TextInputStates.TryGetInputMetadata(raw.ComponentId, raw.StableKey, out TextInputMetadataSnapshot inputMeta))
                        {
                            isPassword = inputMeta.IsPassword;
                            isReadOnly = inputMeta.IsReadOnly;
                        }

                        string rawVal = host.TextInputStates.GetTextString(raw.ComponentId, raw.StableKey);
                        fallbackText = rawVal.Length > 0
                            ? (isPassword ? new string('\u2022', rawVal.Length) : rawVal)
                            : string.Empty;
                    }

                    AccessibilityRole role = UiTreeProjector.ResolveRole(in raw, hasMeta, in meta, isTextInput, isPassword);
                    var fallbackNode = new UiTreeNode
                    {
                        NodeIndex = nodeIndex,
                        Kind = raw.Kind,
                        ComponentId = raw.ComponentId,
                        StableKey = raw.StableKey,
                        EventSlotId = raw.EventSlotId,
                        TestId = testId,
                        AriaLabel = ariaLabel,
                        Role = role,
                        Text = fallbackText,
                        Placeholder = hasMeta ? meta.Placeholder : null,
                        Bounds = bounds,
                        TransformedBounds = bounds,
                        ClippedBounds = bounds,
                        IsVisible = false,
                        IsInteractive = UiTreeProjector.ResolveIsInteractive(in raw),
                        InteractionFlags = raw.InteractionFlags,
                        IsTextInput = isTextInput,
                        IsPassword = isPassword,
                        IsReadOnly = isReadOnly,
                        IsOverlay = (raw.Style.Flags & StyleFlags.OverlayPortal) != 0,
                        Overflow = raw.Style.Overflow,
                        StyleFlags = raw.Style.Flags,
                    };
                    if (opts.IgnoreNode(fallbackNode))
                    {
                        continue;
                    }
                }
            }

            var key = (raw.ComponentId, raw.StableKey);
            var entry = new DuplicateTargetEntry(nodeIndex, raw.Kind, testId);
            if (!seen.TryGetValue(key, out List<DuplicateTargetEntry>? existing))
            {
                seen[key] = new List<DuplicateTargetEntry>(1) { entry };
                continue;
            }

            for (int p = 0; p < existing.Count; p++)
            {
                DuplicateTargetEntry prior = existing[p];
                violations.Add(new VisualLintViolation(
                    VisualLintRule.DuplicateTarget,
                    nodeIndex,
                    testId,
                    text,
                    bounds,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Duplicate target identity (ComponentId={raw.ComponentId}, StableKey={raw.StableKey}): node#{nodeIndex} ({raw.Kind}) collides with node#{prior.NodeIndex} ({prior.Kind})."),
                    RelatedNodeIndex: prior.NodeIndex,
                    RelatedTestId: prior.TestId));
            }

            existing.Add(entry);
        }
    }

    private static UiRect ResolveDuplicateTargetBounds(
        UiTreeNode? projected,
        ReadOnlySpan<LayoutBox> layoutBoxes,
        int nodeIndex)
    {
        if (projected is not null)
        {
            return projected.TransformedBounds.IsEmpty ? projected.Bounds : projected.TransformedBounds;
        }

        if (nodeIndex < layoutBoxes.Length)
        {
            ref readonly LayoutBox box = ref layoutBoxes[nodeIndex];
            return new UiRect(box.X, box.Y, box.Width, box.Height).Sanitize();
        }

        return UiRect.Empty;
    }

    private static bool IsTrackedDuplicateTarget(in ElementNode node) =>
        node.ComponentId != 0u &&
        node.ComponentId != DiagnosticsOverlayIds.SentinelComponentId &&
        node.StableKey != 0u &&
        (node.Style.Flags & StyleFlags.DisplayNone) == 0 &&
        (node.InteractionFlags != InteractionFlags.None ||
         node.EventSlotId != ElementNode.NoEventSlot ||
         node.Kind == ElementKind.Canvas);

    private static ReadOnlySpan<byte> BuildArenaVisibilityBitset(
        ReadOnlySpan<ElementNode> nodes,
        Span<byte> storage,
        out bool useBitset)
    {
        if (nodes.Length > FrameArena.MaxNodes || nodes.Length <= 1)
        {
            useBitset = false;
            return ReadOnlySpan<byte>.Empty;
        }

        int byteCount = (nodes.Length + 7) >> 3;
        Span<byte> bits = storage.Slice(0, byteCount);
        bits.Clear();

        Span<uint> stackNodes = stackalloc uint[FrameBuilder.MaxDepth + 1];
        Span<byte> stackHidden = stackalloc byte[FrameBuilder.MaxDepth + 1];
        int sp = 0;
        uint cur = 0u;
        bool ancestorHidden = false;
        uint expectedNext = 0u;

        while (true)
        {
            if (cur != expectedNext)
            {
                useBitset = false;
                return ReadOnlySpan<byte>.Empty;
            }

            expectedNext++;
            ref readonly ElementNode node = ref nodes[(int)cur];
            bool nodeHidden = ancestorHidden || (node.Style.Flags & StyleFlags.DisplayNone) != 0;
            if (!nodeHidden)
            {
                bits[(int)(cur >> 3)] |= (byte)(1 << (int)(cur & 7u));
            }

            bool hasChild = TryDecodeForwardArenaLink(node.FirstChildIndex, cur, nodes.Length, out uint firstChild, out bool invalidChild);
            bool hasSibling = TryDecodeForwardArenaLink(node.NextSiblingIndex, cur, nodes.Length, out uint nextSibling, out bool invalidSibling);
            if (invalidChild || invalidSibling)
            {
                useBitset = false;
                return ReadOnlySpan<byte>.Empty;
            }

            if (hasChild)
            {
                if (hasSibling)
                {
                    if (sp >= stackNodes.Length)
                    {
                        useBitset = false;
                        return ReadOnlySpan<byte>.Empty;
                    }

                    stackNodes[sp] = nextSibling;
                    stackHidden[sp] = ancestorHidden ? (byte)1 : (byte)0;
                    sp++;
                }

                cur = firstChild;
                ancestorHidden = nodeHidden;
                continue;
            }

            if (hasSibling)
            {
                cur = nextSibling;
                continue;
            }

            if (sp == 0)
            {
                break;
            }

            sp--;
            cur = stackNodes[sp];
            ancestorHidden = stackHidden[sp] != 0;
        }

        if (expectedNext != (uint)nodes.Length)
        {
            useBitset = false;
            return ReadOnlySpan<byte>.Empty;
        }

        useBitset = true;
        return bits;
    }

    private static bool TryDecodeForwardArenaLink(
        uint rawTargetIndex,
        uint currentIndex,
        int length,
        out uint targetIndex,
        out bool isInvalidLink)
    {
        if (rawTargetIndex == ElementNode.NoneIndex)
        {
            targetIndex = 0u;
            isInvalidLink = false;
            return false;
        }

        if (rawTargetIndex <= currentIndex)
        {
            targetIndex = 0u;
            isInvalidLink = true;
            return false;
        }

        if (rawTargetIndex >= (uint)length)
        {
            targetIndex = 0u;
            isInvalidLink = false;
            return false;
        }

        targetIndex = rawTargetIndex;
        isInvalidLink = false;
        return true;
    }

    private readonly struct InteractiveEntry(UiTreeNode node)
    {
        public readonly UiTreeNode Node = node;
    }

    private readonly struct DuplicateTargetEntry(uint nodeIndex, ElementKind kind, string? testId)
    {
        public readonly uint NodeIndex = nodeIndex;
        public readonly ElementKind Kind = kind;
        public readonly string? TestId = testId;
    }
}
