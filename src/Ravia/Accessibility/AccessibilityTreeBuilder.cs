using System.Text;

namespace Ravia;

/// <summary>
/// On-demand semantic accessibility tree projector reading a laid-out <see cref="FrameArena"/>
/// and <see cref="ComponentHost"/> strictly when assistive technology queries the window
/// (<c>0 B</c> GC and <c>0%</c> CPU when inactive).
/// </summary>
public static class AccessibilityTreeBuilder
{
    private const ulong RootStableId = 1UL;
    private const ulong AnonymousIdBit = 1UL << 63;

    private readonly struct ClipRect
    {
        public readonly float MinX;
        public readonly float MinY;
        public readonly float MaxX;
        public readonly float MaxY;

        public ClipRect(float minX, float minY, float maxX, float maxY)
        {
            MinX = minX;
            MinY = minY;
            MaxX = maxX;
            MaxY = maxY;
        }

        public bool IsEmpty => MaxX <= MinX || MaxY <= MinY;

        public LayoutBox Intersect(in LayoutBox box)
        {
            if (!float.IsFinite(box.X) || !float.IsFinite(box.Y) ||
                !float.IsFinite(box.Width) || !float.IsFinite(box.Height) ||
                box.Width <= 0f || box.Height <= 0f)
            {
                return default;
            }

            float left = MathF.Max(MinX, box.X);
            float top = MathF.Max(MinY, box.Y);
            float right = MathF.Min(MaxX, box.X + box.Width);
            float bottom = MathF.Min(MaxY, box.Y + box.Height);
            if (right <= left || bottom <= top)
            {
                return default;
            }

            return new LayoutBox(left, top, right - left, bottom - top, box.ContentWidth, box.ContentHeight);
        }
    }

    private sealed class MutableNode
    {
        public ulong StableId;
        public int Index;
        public int ParentIndex;
        public uint ArenaNodeIndex;
        public uint ComponentId;
        public uint StableKey;
        public ushort EventSlotId;
        public AccessibilityRole Role;
        public AccessibilityActions Actions;
        public LayoutBox Bounds;
        public bool IsFocused;
        public bool IsReadOnly;
        public bool IsPassword;
        public bool IsOverlay;
        public string Label = string.Empty;
        public string? Value;
        public string? Placeholder;
        public int SelectedLocationUtf16;
        public int SelectedLengthUtf16;
        public AccessibilityStates States;
        public byte HeadingLevel;
        public AccessibilityTableCellInfo TableCellInfo;
        public List<int>? Children;
    }

    /// <summary>
    /// Projects a laid-out <paramref name="arena"/> into an <see cref="AccessibilityTree"/> snapshot.
    /// </summary>
    /// <param name="arena">Laid-out active <see cref="FrameArena"/>.</param>
    /// <param name="host">Owning <see cref="ComponentHost"/> supplying text-input and label metadata.</param>
    /// <param name="interaction">Active interaction snapshot providing focus state.</param>
    /// <param name="generation">Monotonic version stamp recorded on the returned tree.</param>
    public static AccessibilityTree Build(
        FrameArena arena,
        ComponentHost? host,
        in InteractionSnapshot interaction,
        uint generation = 0)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        uint rootArenaIdx = arena.RootNodeIndex;
        uint effectiveGen = generation != 0 ? generation : arena.ActiveGeneration;

        var viewportBounds = new LayoutBox(
            0f,
            0f,
            MathF.Max(0f, arena.LogicalWidth),
            MathF.Max(0f, arena.LogicalHeight),
            MathF.Max(0f, arena.LogicalWidth),
            MathF.Max(0f, arena.LogicalHeight));
        var viewportClip = new ClipRect(0f, 0f, viewportBounds.Width, viewportBounds.Height);

        var list = new List<MutableNode>(32);
        var byStableId = new Dictionary<ulong, int>(32);
        var usedIds = new HashSet<ulong> { RootStableId };
        int focusedNodeIndex = AccessibilityNode.NoneIndex;

        var windowRoot = new MutableNode
        {
            StableId = RootStableId,
            Index = 0,
            ParentIndex = AccessibilityNode.NoneIndex,
            ArenaNodeIndex = ElementNode.NoneIndex,
            Role = AccessibilityRole.Window,
            Bounds = viewportBounds,
            Label = string.Empty,
        };
        list.Add(windowRoot);
        byStableId[RootStableId] = 0;

        if (!nodes.IsEmpty && boxes.Length >= nodes.Length && rootArenaIdx < (uint)nodes.Length)
        {
            ReadOnlySpan<VisualEffect> effects = arena.ActiveVisualEffects;
            Transform2D identity = Transform2D.Identity;

            // Check for an active modal OverlayFocusTrap: when present, scope VoiceOver strictly to
            // the topmost visible focus-trapped overlay subtree (and any nested overlays inside it).
            if (arena.HasOverlays && HitTester.TryFindTopmostOverlay(
                arena,
                StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap,
                out HitTestMatch trapMatch))
            {
                var nestedOverlays = new List<uint>(4);
                WalkSubtree(
                    arena,
                    nodes,
                    boxes,
                    effects,
                    host,
                    in interaction,
                    trapMatch.NodeIndex,
                    parentSemanticIdx: 0,
                    in viewportClip,
                    in identity,
                    inOverlay: true,
                    allowRootOverlay: true,
                    pathHash: 0x9E37_79B9_7F4A_7C15UL,
                    nestedOverlays,
                    list,
                    byStableId,
                    usedIds,
                    ref focusedNodeIndex);

                for (int i = 0; i < nestedOverlays.Count; i++)
                {
                    uint ovIdx = nestedOverlays[i];
                    ulong ovHash = CombineHash(0xD6E8_FEB8_6659_FD93UL, (ulong)i + 1UL);
                    WalkSubtree(
                        arena,
                        nodes,
                        boxes,
                        effects,
                        host,
                        in interaction,
                        ovIdx,
                        parentSemanticIdx: 0,
                        in viewportClip,
                        in identity,
                        inOverlay: true,
                        allowRootOverlay: true,
                        pathHash: ovHash,
                        nestedOverlays,
                        list,
                        byStableId,
                        usedIds,
                        ref focusedNodeIndex);
                }
            }
            else
            {
                List<uint>? deferredOverlays = arena.HasOverlays ? new List<uint>(4) : null;
                WalkSubtree(
                    arena,
                    nodes,
                    boxes,
                    effects,
                    host,
                    in interaction,
                    rootArenaIdx,
                    parentSemanticIdx: 0,
                    in viewportClip,
                    in identity,
                    inOverlay: false,
                    allowRootOverlay: false,
                    pathHash: 0x9E37_79B9_7F4A_7C15UL,
                    deferredOverlays,
                    list,
                    byStableId,
                    usedIds,
                    ref focusedNodeIndex);

                if (deferredOverlays is not null)
                {
                    for (int i = 0; i < deferredOverlays.Count; i++)
                    {
                        uint ovIdx = deferredOverlays[i];
                        ulong ovHash = CombineHash(0xD6E8_FEB8_6659_FD93UL, (ulong)i + 1UL);
                        WalkSubtree(
                            arena,
                            nodes,
                            boxes,
                            effects,
                            host,
                            in interaction,
                            ovIdx,
                            parentSemanticIdx: 0,
                            in viewportClip,
                            in identity,
                            inOverlay: true,
                            allowRootOverlay: true,
                            pathHash: ovHash,
                            deferredOverlays,
                            list,
                            byStableId,
                            usedIds,
                            ref focusedNodeIndex);
                    }
                }
            }
        }

        var result = new AccessibilityNode[list.Count];
        for (int i = 0; i < list.Count; i++)
        {
            MutableNode m = list[i];
            result[i] = new AccessibilityNode(
                m.StableId,
                m.Index,
                m.ParentIndex,
                m.ArenaNodeIndex,
                m.ComponentId,
                m.StableKey,
                m.EventSlotId,
                m.Role,
                m.Actions,
                m.Bounds,
                m.IsFocused,
                m.IsReadOnly,
                m.IsPassword,
                m.IsOverlay,
                m.Label,
                m.Value,
                m.Placeholder,
                m.SelectedLocationUtf16,
                m.SelectedLengthUtf16,
                m.Children is { Count: > 0 } ? m.Children.ToArray() : Array.Empty<int>(),
                m.States,
                m.HeadingLevel,
                m.TableCellInfo);
        }

        return new AccessibilityTree(effectiveGen, result, focusedNodeIndex, byStableId);
    }

    private static void WalkSubtree(
        FrameArena arena,
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes,
        ReadOnlySpan<VisualEffect> effects,
        ComponentHost? host,
        in InteractionSnapshot interaction,
        uint nodeIdx,
        int parentSemanticIdx,
        in ClipRect clip,
        in Transform2D parentTransform,
        bool inOverlay,
        bool allowRootOverlay,
        ulong pathHash,
        List<uint>? overlays,
        List<MutableNode> output,
        Dictionary<ulong, int> byStableId,
        HashSet<ulong> usedIds,
        ref int focusedNodeIndex)
    {
        if (nodeIdx >= (uint)nodes.Length)
        {
            return;
        }

        ref readonly ElementNode node = ref nodes[(int)nodeIdx];
        ref readonly LayoutBox rawBox = ref boxes[(int)nodeIdx];

        if ((node.Style.Flags & StyleFlags.DisplayNone) != 0 ||
            node.ComponentId == DiagnosticsOverlayIds.SentinelComponentId)
        {
            return;
        }

        if ((node.Style.Flags & StyleFlags.OverlayPortal) != 0 && !allowRootOverlay)
        {
            overlays?.Add(nodeIdx);
            return;
        }

        Transform2D nodeTransform = effects.IsEmpty
            ? parentTransform
            : parentTransform.ComposeNode(in node, in rawBox, effects);
        if (!effects.IsEmpty && (nodeTransform.IsInvisible || nodeTransform.IsCollapsed))
        {
            return;
        }

        LayoutBox transformedBox = rawBox;
        if (!nodeTransform.IsGeometricIdentity)
        {
            float tx, ty, tw, th;
            if (node.Kind == ElementKind.NativeHost)
            {
                nodeTransform.TransformUnrotatedBox(rawBox.X, rawBox.Y, rawBox.Width, rawBox.Height, out tx, out ty, out tw, out th);
            }
            else
            {
                nodeTransform.TransformRect(rawBox.X, rawBox.Y, rawBox.Width, rawBox.Height, out tx, out ty, out tw, out th);
            }

            transformedBox = new LayoutBox(tx, ty, tw, th, rawBox.ContentWidth, rawBox.ContentHeight);
        }

        LayoutBox clippedBox = clip.Intersect(in transformedBox);
        bool isClippedOut = clippedBox.Width <= 0f || clippedBox.Height <= 0f;

        // Determine explicit metadata if present.
        string? explicitLabel = null;
        string? placeholder = null;
        bool hasRoleOverride = false;
        AccessibilityRole roleOverride = default;
        string? explicitValue = null;
        AccessibilityStates states = AccessibilityStates.None;
        byte rawHeadingLevel = 0;
        bool hasTableInfo = false;
        AccessibilityTableCellInfo tableInfo = default;
        if (host is not null)
        {
            _ = host.AccessibilityMetadata.TryGetFullMetadataForNode(
                nodeIdx,
                out explicitLabel,
                out placeholder,
                out hasRoleOverride,
                out roleOverride,
                out explicitValue);
            _ = host.AccessibilityMetadata.TryGetV2MetadataForNode(
                nodeIdx,
                out states,
                out rawHeadingLevel,
                out hasTableInfo,
                out tableInfo);
        }

        // Classify semantic significance.
        bool isOverlayNode = (node.Style.Flags & StyleFlags.OverlayPortal) != 0;
        bool isButton = (node.Style.Flags & StyleFlags.RoleButton) != 0;
        bool isTextInput = (node.Style.Flags & StyleFlags.RoleTextInput) != 0 ||
            (node.ComponentId != 0 && node.StableKey != 0 &&
             host is not null && host.TextInputStates.Contains(node.ComponentId, node.StableKey));
        bool isScrollArea = (node.Style.Flags & StyleFlags.RoleScrollArea) != 0;
        bool isText = node.Kind is ElementKind.Text or ElementKind.RichText;
        bool isImage = node.Kind == ElementKind.Image;
        bool isIcon = node.Kind == ElementKind.Icon;
        bool isGpuViewport = node.Kind is ElementKind.GpuViewport or ElementKind.Video or ElementKind.NativeHost;
        bool isClickableCustom = !isButton && !isTextInput && !isScrollArea && !isOverlayNode && !isGpuViewport &&
            (node.InteractionFlags & InteractionFlags.Clickable) != 0 &&
            node.EventSlotId != ElementNode.NoEventSlot;
        bool hasExplicitLabel = !string.IsNullOrWhiteSpace(explicitLabel);
        bool isSemanticIcon = isIcon && (hasExplicitLabel || isClickableCustom);
        bool isSemanticViewport = isGpuViewport &&
            (hasExplicitLabel ||
             (node.InteractionFlags & (InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.PointerMove)) != 0);

        bool isSemantic = hasRoleOverride || isButton || isTextInput || isScrollArea || isOverlayNode ||
            isText || isImage || isSemanticIcon || isClickableCustom || isSemanticViewport || hasExplicitLabel;

        // Skip empty text leaves or decorative images with no Alt/AriaLabel and no interaction.
        if (isText && !hasExplicitLabel && node.TextUtf8Length == 0)
        {
            isSemantic = false;
        }

        if (isImage && !hasExplicitLabel && (node.InteractionFlags & InteractionFlags.Clickable) == 0)
        {
            // Still expose images if visible with non-zero bounds; decorative empty boxes are skipped.
            if (isClippedOut)
            {
                isSemantic = false;
            }
        }

        bool isFocused = node.ComponentId != 0 && node.StableKey != 0 &&
            interaction.IsFocused(node.ComponentId, node.StableKey);

        // Fully clipped-out nodes are omitted from VoiceOver unless they currently hold focus.
        if (isClippedOut && !isFocused)
        {
            // Still collect nested OverlayPortal descendants (overlays escape ancestor clips!).
            if (overlays is not null && node.FirstChildIndex != ElementNode.NoneIndex)
            {
                CollectDeferredOverlays(nodes, boxes, effects, node.FirstChildIndex, in nodeTransform, overlays);
            }

            return;
        }

        int nextParentSemantic = parentSemanticIdx;
        bool descendChildren = true;

        if (isSemantic)
        {
            AccessibilityRole role = ResolveRole(
                in node,
                isButton,
                isTextInput,
                isScrollArea,
                isOverlayNode,
                isClickableCustom,
                host,
                out bool isPassword,
                out bool isReadOnly,
                out string? textValue,
                out int selLocUtf16,
                out int selLenUtf16);

            if (hasRoleOverride)
            {
                role = roleOverride;
            }

            if (role is not (AccessibilityRole.TextInput or AccessibilityRole.SecureTextInput) &&
                explicitValue is not null)
            {
                textValue = explicitValue;
            }

            string label = ResolveLabel(
                arena,
                nodes,
                nodeIdx,
                in node,
                role,
                explicitLabel,
                placeholder);

            AccessibilityActions actions = AccessibilityRoleStates.ApplyStateRestrictions(
                ComputeActions(in node, role, isReadOnly),
                states);
            byte headingLevel = AccessibilityRoleStates.NormalizeHeadingLevel(role, rawHeadingLevel);
            ulong stableId = DeriveStableId(node.ComponentId, node.StableKey, pathHash, usedIds);

            int semIdx = output.Count;
            var semNode = new MutableNode
            {
                StableId = stableId,
                Index = semIdx,
                ParentIndex = parentSemanticIdx,
                ArenaNodeIndex = nodeIdx,
                ComponentId = node.ComponentId,
                StableKey = node.StableKey,
                EventSlotId = node.EventSlotId,
                Role = role,
                Actions = actions,
                Bounds = isClippedOut ? transformedBox : clippedBox,
                IsFocused = isFocused,
                IsReadOnly = isReadOnly,
                IsPassword = isPassword,
                IsOverlay = inOverlay || isOverlayNode,
                Label = label,
                Value = textValue,
                Placeholder = placeholder,
                SelectedLocationUtf16 = selLocUtf16,
                SelectedLengthUtf16 = selLenUtf16,
                States = states,
                HeadingLevel = headingLevel,
                TableCellInfo = hasTableInfo ? tableInfo : default,
            };

            output.Add(semNode);
            byStableId[stableId] = semIdx;
            output[parentSemanticIdx].Children ??= new List<int>(4);
            output[parentSemanticIdx].Children!.Add(semIdx);

            if (isFocused)
            {
                focusedNodeIndex = semIdx;
            }

            nextParentSemantic = semIdx;

            // Leaf semantic controls (including Heading and Link) suppress internal quads/labels so
            // assistive tech does not double-announce content. Dialog/Table/TableRow/TableCell/TabList/SpinButton
            // remain containers so children remain individually navigable.
            if (AccessibilityRoleStates.IsLeafSemanticRole(role))
            {
                descendChildren = false;
            }
        }

        if (!descendChildren)
        {
            if (overlays is not null && node.FirstChildIndex != ElementNode.NoneIndex)
            {
                CollectDeferredOverlays(nodes, boxes, effects, node.FirstChildIndex, in nodeTransform, overlays);
            }

            return;
        }

        ClipRect childClip = ComputeContentClip(in clip, in node.Style, in transformedBox, in nodeTransform);
        if (childClip.IsEmpty)
        {
            if (overlays is not null && node.FirstChildIndex != ElementNode.NoneIndex)
            {
                CollectDeferredOverlays(nodes, boxes, effects, node.FirstChildIndex, in nodeTransform, overlays);
            }

            return;
        }

        uint childIdx = node.FirstChildIndex;
        ulong siblingOrdinal = 0;
        while (childIdx != ElementNode.NoneIndex && childIdx < (uint)nodes.Length)
        {
            ulong childHash = CombineHash(pathHash, ++siblingOrdinal);
            WalkSubtree(
                arena,
                nodes,
                boxes,
                effects,
                host,
                in interaction,
                childIdx,
                nextParentSemantic,
                in childClip,
                in nodeTransform,
                inOverlay: inOverlay || isOverlayNode,
                allowRootOverlay: false,
                childHash,
                overlays,
                output,
                byStableId,
                usedIds,
                ref focusedNodeIndex);
            childIdx = nodes[(int)childIdx].NextSiblingIndex;
        }
    }

    private static void CollectDeferredOverlays(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes,
        ReadOnlySpan<VisualEffect> effects,
        uint firstChildIdx,
        in Transform2D parentTransform,
        List<uint> overlays)
    {
        uint idx = firstChildIdx;
        while (idx != ElementNode.NoneIndex && idx < (uint)nodes.Length)
        {
            ref readonly ElementNode n = ref nodes[(int)idx];
            if ((n.Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                idx = n.NextSiblingIndex;
                continue;
            }

            if ((n.Style.Flags & StyleFlags.OverlayPortal) != 0)
            {
                overlays.Add(idx);
            }
            else if (n.FirstChildIndex != ElementNode.NoneIndex)
            {
                Transform2D nextTransform = effects.IsEmpty
                    ? parentTransform
                    : parentTransform.ComposeNode(in n, in boxes[(int)idx], effects);
                if (effects.IsEmpty || (!nextTransform.IsInvisible && !nextTransform.IsCollapsed))
                {
                    CollectDeferredOverlays(nodes, boxes, effects, n.FirstChildIndex, in nextTransform, overlays);
                }
            }

            idx = n.NextSiblingIndex;
        }
    }

    private static AccessibilityRole ResolveRole(
        in ElementNode node,
        bool isButton,
        bool isTextInput,
        bool isScrollArea,
        bool isOverlayNode,
        bool isClickableCustom,
        ComponentHost? host,
        out bool isPassword,
        out bool isReadOnly,
        out string? textValue,
        out int selLocUtf16,
        out int selLenUtf16)
    {
        isPassword = false;
        isReadOnly = false;
        textValue = null;
        selLocUtf16 = 0;
        selLenUtf16 = 0;

        if (isTextInput)
        {
            TextInputStateTable.TextInputSlot? slot = host?.TextInputStates.TryGetSlot(node.ComponentId, node.StableKey);
            if (slot is not null)
            {
                isPassword = slot.IsPassword;
                isReadOnly = slot.IsReadOnly;
                if (isPassword)
                {
                    // Never expose plaintext password bytes to assistive technology; expose bullet mask only.
                    int scalars = slot.Buffer.CountScalarsUpTo(slot.Buffer.LengthBytes);
                    textValue = scalars > 0 ? new string('\u2022', scalars) : string.Empty;
                    int startScalar = slot.Buffer.CountScalarsUpTo(slot.Buffer.SelectionStart);
                    int endScalar = slot.Buffer.CountScalarsUpTo(slot.Buffer.SelectionEnd);
                    selLocUtf16 = startScalar;
                    selLenUtf16 = Math.Max(0, endScalar - startScalar);
                }
                else
                {
                    textValue = slot.Buffer.GetString();
                    ReadOnlySpan<byte> utf8 = slot.Buffer.Utf8Span;
                    int startUtf16 = TextInputBuffer.Utf8ByteToUtf16Index(utf8, slot.Buffer.SelectionStart);
                    int endUtf16 = TextInputBuffer.Utf8ByteToUtf16Index(utf8, slot.Buffer.SelectionEnd);
                    selLocUtf16 = startUtf16;
                    selLenUtf16 = Math.Max(0, endUtf16 - startUtf16);
                }
            }
            else
            {
                textValue = string.Empty;
            }

            return isPassword ? AccessibilityRole.SecureTextInput : AccessibilityRole.TextInput;
        }

        if (isButton || isClickableCustom)
        {
            return AccessibilityRole.Button;
        }

        if (isScrollArea)
        {
            return AccessibilityRole.ScrollArea;
        }

        if (isOverlayNode)
        {
            return (node.Style.Flags & StyleFlags.OverlayOccludesPointer) != 0
                ? AccessibilityRole.Popover
                : AccessibilityRole.Tooltip;
        }

        if (node.Kind is ElementKind.Text or ElementKind.RichText)
        {
            return AccessibilityRole.StaticText;
        }

        if (node.Kind == ElementKind.Image || node.Kind == ElementKind.Icon)
        {
            return AccessibilityRole.Image;
        }

        return AccessibilityRole.Group;
    }

    private static string ResolveLabel(
        FrameArena arena,
        ReadOnlySpan<ElementNode> nodes,
        uint nodeIdx,
        in ElementNode node,
        AccessibilityRole role,
        string? explicitLabel,
        string? placeholder)
    {
        if (!string.IsNullOrWhiteSpace(explicitLabel))
        {
            return explicitLabel;
        }

        if (role == AccessibilityRole.StaticText)
        {
            ReadOnlySpan<byte> utf8 = arena.GetNodeUtf8Text(in node);
            return utf8.IsEmpty ? string.Empty : Encoding.UTF8.GetString(utf8);
        }

        if (AccessibilityRoleStates.CollectsDescendantTextLabel(role))
        {
            return CollectDescendantText(arena, nodes, nodeIdx);
        }

        if (role is AccessibilityRole.TextInput or AccessibilityRole.SecureTextInput)
        {
            return placeholder ?? string.Empty;
        }

        return string.Empty;
    }

    private static string CollectDescendantText(
        FrameArena arena,
        ReadOnlySpan<ElementNode> nodes,
        uint rootIdx)
    {
        StringBuilder? sb = null;
        AppendDescendantText(arena, nodes, nodes[(int)rootIdx].FirstChildIndex, ref sb);
        return sb is null ? string.Empty : sb.ToString();
    }

    private static void AppendDescendantText(
        FrameArena arena,
        ReadOnlySpan<ElementNode> nodes,
        uint firstChildIdx,
        ref StringBuilder? sb)
    {
        uint idx = firstChildIdx;
        while (idx != ElementNode.NoneIndex && idx < (uint)nodes.Length)
        {
            ref readonly ElementNode n = ref nodes[(int)idx];
            if ((n.Style.Flags & (StyleFlags.OverlayPortal | StyleFlags.DisplayNone)) == 0)
            {
                if (n.Kind is ElementKind.Text or ElementKind.RichText && n.TextUtf8Length > 0)
                {
                    ReadOnlySpan<byte> utf8 = arena.GetNodeUtf8Text(in n);
                    if (!utf8.IsEmpty)
                    {
                        sb ??= new StringBuilder(32);
                        if (sb.Length > 0)
                        {
                            sb.Append(' ');
                        }

                        sb.Append(Encoding.UTF8.GetString(utf8));
                    }
                }
                else if (n.FirstChildIndex != ElementNode.NoneIndex)
                {
                    AppendDescendantText(arena, nodes, n.FirstChildIndex, ref sb);
                }
            }

            idx = n.NextSiblingIndex;
        }
    }

    private static AccessibilityActions ComputeActions(
        in ElementNode node,
        AccessibilityRole role,
        bool isReadOnly)
    {
        AccessibilityActions actions = AccessibilityActions.None;
        if ((node.InteractionFlags & InteractionFlags.Focusable) != 0)
        {
            actions |= AccessibilityActions.Focus;
        }

        if (AccessibilityRoleStates.SupportsPressAction(role, node.EventSlotId) &&
            (node.InteractionFlags & InteractionFlags.Clickable) != 0)
        {
            actions |= AccessibilityActions.Press;
        }

        if (role is AccessibilityRole.TextInput or AccessibilityRole.SecureTextInput && !isReadOnly)
        {
            actions |= AccessibilityActions.SetValue;
        }

        if (role == AccessibilityRole.Slider &&
            node.EventSlotId != ElementNode.NoEventSlot &&
            (node.InteractionFlags & InteractionFlags.KeyInput) != 0)
        {
            actions |= AccessibilityActions.Increment | AccessibilityActions.Decrement;
        }

        return actions;
    }

    private static ulong DeriveStableId(
        uint componentId,
        uint stableKey,
        ulong pathHash,
        HashSet<ulong> usedIds)
    {
        ulong candidate = componentId != 0 && stableKey != 0
            ? (((ulong)componentId << 32) | stableKey) & ~AnonymousIdBit
            : AnonymousIdBit | (pathHash & ~AnonymousIdBit);

        if (candidate <= RootStableId)
        {
            candidate = AnonymousIdBit | 2UL;
        }

        while (!usedIds.Add(candidate))
        {
            candidate = AnonymousIdBit | (CombineHash(candidate, 0x9E37_79B9_7F4A_7C15UL) & ~AnonymousIdBit);
            if (candidate <= RootStableId)
            {
                candidate = AnonymousIdBit | 3UL;
            }
        }

        return candidate;
    }

    private static ulong CombineHash(ulong a, ulong b)
    {
        unchecked
        {
            ulong h = a ^ (b + 0x9E37_79B9_7F4A_7C15UL + (a << 6) + (a >> 2));
            h ^= h >> 30;
            h *= 0xBF58_476D_1CE4_E5B9UL;
            h ^= h >> 27;
            h *= 0x94D0_49BB_1331_11EBUL;
            return h ^ (h >> 31);
        }
    }

    private static ClipRect ComputeContentClip(in ClipRect incoming, in Style style, in LayoutBox box, in Transform2D transform)
    {
        bool clipX = style.EffectiveOverflowX != OverflowMode.Visible;
        bool clipY = style.EffectiveOverflowY != OverflowMode.Visible;
        if (!clipX && !clipY)
        {
            return incoming;
        }

        float border = float.IsFinite(style.BorderWidth) && style.BorderWidth > 0f ? style.BorderWidth : 0f;
        float scaledBorder = border * MathF.Min(transform.ScaleX, transform.ScaleY);
        float minX = incoming.MinX;
        float maxX = incoming.MaxX;
        float minY = incoming.MinY;
        float maxY = incoming.MaxY;

        if (clipX)
        {
            float left = box.X + scaledBorder;
            float right = MathF.Max(left, box.X + box.Width - scaledBorder);
            minX = MathF.Max(minX, left);
            maxX = MathF.Max(minX, MathF.Min(maxX, right));
        }

        if (clipY)
        {
            float top = box.Y + scaledBorder;
            float bottom = MathF.Max(top, box.Y + box.Height - scaledBorder);
            minY = MathF.Max(minY, top);
            maxY = MathF.Max(minY, MathF.Min(maxY, bottom));
        }

        return new ClipRect(minX, minY, maxX, maxY);
    }
}
