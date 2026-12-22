using System.Globalization;
using System.Text;
using Ravia.Host;

namespace Ravia.Testing;

/// <summary>
/// Deterministic visual tree projector walking <see cref="FrameArena"/> in exact Pass-1 + Pass-2
/// <see cref="StyleFlags.OverlayPortal"/> order, mirroring <see cref="HitTester"/> and
/// <see cref="AccessibilityTreeBuilder"/> transform, clip, visibility, and modal focus-trap rules.
/// </summary>
public static class UiTreeProjector
{
    private const float OpacityVisibleEpsilon = 0.001f;

    /// <summary>
    /// Projects the laid-out <paramref name="arena"/>, <paramref name="host"/>, <paramref name="interaction"/>,
    /// and <paramref name="palette"/> into an immutable <see cref="UiTreeSnapshot"/>.
    /// </summary>
    public static UiTreeSnapshot Project(
        FrameArena arena,
        ComponentHost? host,
        in InteractionSnapshot interaction,
        in ThemePalette palette,
        ViewportMetrics viewport,
        FrameMetricsSnapshot metrics)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        ReadOnlySpan<VisualEffect> effects = arena.ActiveVisualEffects;
        uint rootIdx = arena.RootNodeIndex;

        ThemeColorRgba appBg = palette.GetColor(ThemeColorId.AppBackground);
        string appBgHex = FormatHexRgba(appBg);
        var viewportClip = new UiRect(0f, 0f, MathF.Max(0f, viewport.LogicalWidth), MathF.Max(0f, viewport.LogicalHeight));

        if (nodes.IsEmpty || boxes.Length < nodes.Length || rootIdx >= (uint)nodes.Length)
        {
            return new UiTreeSnapshot
            {
                LogicalWidth = viewport.LogicalWidth,
                LogicalHeight = viewport.LogicalHeight,
                PhysicalWidth = viewport.PhysicalWidth,
                PhysicalHeight = viewport.PhysicalHeight,
                DpiScale = viewport.DpiScale,
                InputModality = viewport.InitialModality,
                AppBackgroundHex = appBgHex,
                TotalNodeCount = 0,
                Metrics = metrics,
                Roots = Array.Empty<UiTreeNode>(),
            };
        }

        // Identify topmost visible modal OverlayFocusTrap (matches HitTester & AccessibilityTreeBuilder).
        uint modalOverlayRoot = ElementNode.NoneIndex;
        if (arena.HasOverlays && HitTester.TryFindTopmostOverlay(
            nodes,
            boxes,
            effects,
            rootIdx,
            StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap,
            out HitTestMatch trapMatch))
        {
            modalOverlayRoot = trapMatch.NodeIndex;
        }

        var pendingOverlays = new List<uint>(8);
        var overlayNodes = new List<(uint RootIndex, UiTreeNode Tree)>(8);
        int totalCount = 0;

        // Pass 1: Base tree (excluding OverlayPortal roots, queued in DFS order).
        var baseRoots = new List<UiTreeNode>(4);
        uint cursor = rootIdx;
        while (cursor != ElementNode.NoneIndex && cursor < (uint)nodes.Length)
        {
            UiTreeNode? projected = ProjectSubtree(
                arena,
                nodes,
                boxes,
                effects,
                host,
                in interaction,
                in palette,
                cursor,
                parentNodeIndex: null,
                viewportClip,
                Transform2D.Identity,
                appBg,
                overlayLayer: 0,
                allowRootOverlay: false,
                occludedByModal: modalOverlayRoot != ElementNode.NoneIndex,
                insideTextInput: false,
                insideEmptyTextInputWithPlaceholder: false,
                pendingOverlays,
                ref totalCount);
            if (projected is not null)
            {
                baseRoots.Add(projected);
            }

            cursor = nodes[(int)cursor].NextSiblingIndex;
        }

        // First collect all nested overlays in DFS paint order so we know which layer holds the modal trap.
        // We walk queued overlays sequentially; any nested overlay discovered during a portal walk appends to pendingOverlays.
        int modalLayerIndex = -1;
        for (int i = 0; i < pendingOverlays.Count; i++)
        {
            if (pendingOverlays[i] == modalOverlayRoot)
            {
                modalLayerIndex = i + 1;
            }
        }

        // Pass 2: Project each OverlayPortal in paint order (layers 1..N).
        // If modalOverlayRoot is nested inside another portal, update modalLayerIndex dynamically as discovered.
        for (int i = 0; i < pendingOverlays.Count; i++)
        {
            uint ovIdx = pendingOverlays[i];
            int layer = i + 1;
            if (ovIdx == modalOverlayRoot)
            {
                modalLayerIndex = layer;
            }

            bool isOccluded = modalOverlayRoot != ElementNode.NoneIndex &&
                              (modalLayerIndex < 0 || layer < modalLayerIndex);

            UiTreeNode? ovNode = ProjectSubtree(
                arena,
                nodes,
                boxes,
                effects,
                host,
                in interaction,
                in palette,
                ovIdx,
                parentNodeIndex: null,
                viewportClip,
                Transform2D.Identity,
                appBg,
                overlayLayer: layer,
                allowRootOverlay: true,
                occludedByModal: isOccluded,
                insideTextInput: false,
                insideEmptyTextInputWithPlaceholder: false,
                pendingOverlays,
                ref totalCount);

            if (ovNode is not null)
            {
                overlayNodes.Add((ovIdx, ovNode));
            }
        }

        // If modalOverlayRoot was nested inside an overlay discovered during Pass 2, mark earlier overlay layers occluded.
        if (modalOverlayRoot != ElementNode.NoneIndex && modalLayerIndex > 1)
        {
            for (int i = 0; i < overlayNodes.Count; i++)
            {
                if (overlayNodes[i].Tree.OverlayLayer < modalLayerIndex && !overlayNodes[i].Tree.IsOccludedByModal)
                {
                    overlayNodes[i] = (overlayNodes[i].RootIndex, MarkSubtreeOccluded(overlayNodes[i].Tree));
                }
            }
        }

        var allRoots = new List<UiTreeNode>(baseRoots.Count + overlayNodes.Count);
        allRoots.AddRange(baseRoots);
        for (int i = 0; i < overlayNodes.Count; i++)
        {
            allRoots.Add(overlayNodes[i].Tree);
        }

        return new UiTreeSnapshot
        {
            LogicalWidth = viewport.LogicalWidth,
            LogicalHeight = viewport.LogicalHeight,
            PhysicalWidth = viewport.PhysicalWidth,
            PhysicalHeight = viewport.PhysicalHeight,
            DpiScale = viewport.DpiScale,
            InputModality = viewport.InitialModality,
            AppBackgroundHex = appBgHex,
            TotalNodeCount = totalCount,
            Metrics = metrics,
            Roots = allRoots,
        };
    }

    private static UiTreeNode? ProjectSubtree(
        FrameArena arena,
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes,
        ReadOnlySpan<VisualEffect> effects,
        ComponentHost? host,
        in InteractionSnapshot interaction,
        in ThemePalette palette,
        uint nodeIndex,
        uint? parentNodeIndex,
        UiRect clipRect,
        Transform2D parentTransform,
        ThemeColorRgba parentEffectiveBg,
        int overlayLayer,
        bool allowRootOverlay,
        bool occludedByModal,
        bool insideTextInput,
        bool insideEmptyTextInputWithPlaceholder,
        List<uint> pendingOverlays,
        ref int totalCount)
    {
        if (nodeIndex >= (uint)nodes.Length)
        {
            return null;
        }

        ref readonly ElementNode node = ref nodes[(int)nodeIndex];
        bool isDisplayNone = (node.Style.Flags & StyleFlags.DisplayNone) != 0;
        if (isDisplayNone || node.ComponentId == DiagnosticsOverlayIds.SentinelComponentId)
        {
            return null;
        }

        bool isOverlayPortal = (node.Style.Flags & StyleFlags.OverlayPortal) != 0;
        if (isOverlayPortal && !allowRootOverlay)
        {
            if (!parentTransform.IsInvisible && !parentTransform.IsCollapsed)
            {
                pendingOverlays.Add(nodeIndex);
            }

            return null;
        }

        LayoutBox rawBox = boxes[(int)nodeIndex];
        Transform2D composed = parentTransform.ComposeNode(in node, in rawBox, effects);
        float effOpacity = Math.Clamp(composed.Opacity, 0f, 1f);
        bool hasActiveTransform = HasNonIdentityTransform(in node, effects);

        composed.TransformRect(
            rawBox.X,
            rawBox.Y,
            rawBox.Width,
            rawBox.Height,
            out float tx,
            out float ty,
            out float tw,
            out float th);

        var rawRect = new UiRect(rawBox.X, rawBox.Y, rawBox.Width, rawBox.Height).Sanitize();
        var transformedRect = new UiRect(tx, ty, tw, th).Sanitize();
        UiRect clippedRect = clipRect.Intersect(transformedRect);

        bool isVisible = effOpacity > OpacityVisibleEpsilon && !transformedRect.IsEmpty && !clippedRect.IsEmpty;

        // Resolve own background & composite over parent effective background,
        // accounting for M6c/M13/M14 degraded backdrop & FX_LAYER_FILL fallbacks.
        ColorToken effectiveBgToken = ResolveProjectedBackgroundToken(arena, nodeIndex, in node);
        ThemeColorRgba ownBg = palette.Resolve(effectiveBgToken);
        ThemeColorRgba effectiveBg = ownBg.A > 0f
            ? CompositeOver(new ThemeColorRgba(ownBg.R, ownBg.G, ownBg.B, ownBg.A * effOpacity), parentEffectiveBg)
            : parentEffectiveBg;
        string? ownBgHex = ownBg.A > 0f ? FormatHexRgba(ownBg) : null;
        string effBgHex = FormatHexRgba(effectiveBg);

        string? textColorHex = null;
        if (node.Kind is ElementKind.Text or ElementKind.RichText || node.Kind == ElementKind.Icon || (node.Style.Flags & StyleFlags.RoleTextInput) != 0)
        {
            ThemeColorRgba tc = palette.Resolve(node.Style.TextColor);
            if (tc.A > 0f)
            {
                textColorHex = FormatHexRgba(tc);
            }
        }

        // Metadata lookup (TestId, AriaLabel, Placeholder, RoleOverride, Value).
        NodeMetadataSnapshot meta = default;
        bool hasMeta = host is not null && host.AccessibilityMetadata.TryGetNodeMetadata(nodeIndex, out meta);

        bool isTextInput = (node.Style.Flags & StyleFlags.RoleTextInput) != 0;
        bool isPassword = false;
        bool isReadOnly = false;
        string? text = null;
        string? placeholder = hasMeta ? meta.Placeholder : null;
        bool nextInsideEmptyPlaceholder = insideEmptyTextInputWithPlaceholder;

        if (isTextInput && host is not null)
        {
            if (host.TextInputStates.TryGetInputMetadata(node.ComponentId, node.StableKey, out TextInputMetadataSnapshot inputMeta))
            {
                isPassword = inputMeta.IsPassword;
                isReadOnly = inputMeta.IsReadOnly;
            }

            string rawVal = host.TextInputStates.GetTextString(node.ComponentId, node.StableKey);
            if (rawVal.Length > 0)
            {
                text = isPassword ? new string('\u2022', rawVal.Length) : rawVal;
                nextInsideEmptyPlaceholder = false;
            }
            else
            {
                text = string.Empty;
                nextInsideEmptyPlaceholder = !string.IsNullOrEmpty(placeholder);
            }
        }
        else if (node.Kind is ElementKind.Text or ElementKind.RichText)
        {
            ReadOnlySpan<byte> utf8 = arena.GetNodeUtf8Text(in node);
            if (!utf8.IsEmpty)
            {
                text = Encoding.UTF8.GetString(utf8);
            }
        }

        bool isPlaceholderText = insideTextInput && node.Kind == ElementKind.Text && insideEmptyTextInputWithPlaceholder;

        AccessibilityRole role = ResolveRole(in node, hasMeta, in meta, isTextInput, isPassword);
        bool isInteractive = ResolveIsInteractive(in node);
        bool isFocused = node.ComponentId != 0 && node.StableKey != 0 &&
                         interaction.FocusedComponentId == node.ComponentId &&
                         interaction.FocusedStableKey == node.StableKey;
        bool isHovered = node.ComponentId != 0 && node.StableKey != 0 &&
                         interaction.HoveredComponentId == node.ComponentId &&
                         interaction.HoveredStableKey == node.StableKey;
        bool isPressed = node.ComponentId != 0 && node.StableKey != 0 &&
                         interaction.PressedComponentId == node.ComponentId &&
                         interaction.PressedStableKey == node.StableKey;

        // Compute per-axis child clip rect matching HitTester.ComputeContentClip.
        bool clipX = node.Style.EffectiveOverflowX != OverflowMode.Visible;
        bool clipY = node.Style.EffectiveOverflowY != OverflowMode.Visible;
        UiRect childClip = clipRect;
        if (clipX && clipY)
        {
            childClip = clippedRect;
        }
        else if (clipX)
        {
            float left = MathF.Max(clipRect.X, transformedRect.X);
            float right = MathF.Min(clipRect.Right, transformedRect.Right);
            childClip = right > left
                ? new UiRect(left, clipRect.Y, right - left, clipRect.Height)
                : UiRect.Empty;
        }
        else if (clipY)
        {
            float top = MathF.Max(clipRect.Y, transformedRect.Y);
            float bottom = MathF.Min(clipRect.Bottom, transformedRect.Bottom);
            childClip = bottom > top
                ? new UiRect(clipRect.X, top, clipRect.Width, bottom - top)
                : UiRect.Empty;
        }

        bool nextInsideTextInput = insideTextInput || isTextInput;
        List<UiTreeNode>? children = null;
        uint childIdx = node.FirstChildIndex;
        while (childIdx != ElementNode.NoneIndex && childIdx < (uint)nodes.Length)
        {
            UiTreeNode? childNode = ProjectSubtree(
                arena,
                nodes,
                boxes,
                effects,
                host,
                in interaction,
                in palette,
                childIdx,
                parentNodeIndex: nodeIndex,
                childClip,
                composed,
                effectiveBg,
                overlayLayer,
                allowRootOverlay: false,
                occludedByModal,
                nextInsideTextInput,
                nextInsideEmptyPlaceholder,
                pendingOverlays,
                ref totalCount);

            if (childNode is not null)
            {
                children ??= new List<UiTreeNode>(4);
                children.Add(childNode);
            }

            childIdx = nodes[(int)childIdx].NextSiblingIndex;
        }

        float scrollOffsetX = float.IsFinite(node.ScrollOffsetX) ? node.ScrollOffsetX : 0f;
        float scrollOffsetY = float.IsFinite(node.ScrollOffsetY) ? node.ScrollOffsetY : 0f;
        if ((node.InteractionFlags & InteractionFlags.Scrollable) != 0 &&
            scrollOffsetX == 0f &&
            scrollOffsetY == 0f &&
            node.FirstChildIndex != ElementNode.NoneIndex &&
            node.FirstChildIndex < (uint)nodes.Length)
        {
            ref readonly ElementNode innerContent = ref nodes[(int)node.FirstChildIndex];
            if (float.IsFinite(innerContent.ScrollOffsetX))
            {
                scrollOffsetX = innerContent.ScrollOffsetX;
            }

            if (float.IsFinite(innerContent.ScrollOffsetY))
            {
                scrollOffsetY = innerContent.ScrollOffsetY;
            }
        }

        totalCount++;
        return new UiTreeNode
        {
            NodeIndex = nodeIndex,
            ParentNodeIndex = parentNodeIndex,
            Kind = node.Kind,
            ComponentId = node.ComponentId,
            StableKey = node.StableKey,
            EventSlotId = node.EventSlotId,
            TestId = hasMeta ? meta.TestId : null,
            AriaLabel = hasMeta ? meta.Label : null,
            Role = role,
            Text = text,
            Placeholder = placeholder,
            Value = hasMeta ? meta.Value : null,
            Bounds = rawRect,
            TransformedBounds = transformedRect,
            ClippedBounds = clippedRect,
            ContentWidth = float.IsFinite(rawBox.ContentWidth) ? rawBox.ContentWidth : 0f,
            ContentHeight = float.IsFinite(rawBox.ContentHeight) ? rawBox.ContentHeight : 0f,
            IsVisible = isVisible,
            IsOccludedByModal = occludedByModal,
            IsInteractive = isInteractive,
            InteractionFlags = node.InteractionFlags,
            IsFocused = isFocused,
            IsHovered = isHovered,
            IsPressed = isPressed,
            IsTextInput = isTextInput,
            IsInsideTextInput = insideTextInput,
            IsPassword = isPassword,
            IsReadOnly = isReadOnly,
            IsPlaceholderText = isPlaceholderText,
            HasActiveTransform = hasActiveTransform,
            IsOverlay = isOverlayPortal,
            OverlayLayer = overlayLayer,
            EffectiveOpacity = effOpacity,
            FontSize = float.IsFinite(node.Style.FontSize) ? node.Style.FontSize : 0f,
            FontWeight = node.Style.FontWeight,
            Overflow = node.Style.Overflow,
            StyleFlags = node.Style.Flags,
            TextColorHex = textColorHex,
            BackgroundColorHex = ownBgHex,
            EffectiveBackgroundHex = effBgHex,
            ScrollOffsetX = scrollOffsetX,
            ScrollOffsetY = scrollOffsetY,
            Children = children is null ? Array.Empty<UiTreeNode>() : children,
        };
    }

    private static UiTreeNode MarkSubtreeOccluded(UiTreeNode node)
    {
        IReadOnlyList<UiTreeNode> updatedChildren = node.Children;
        if (node.Children.Count > 0)
        {
            var list = new UiTreeNode[node.Children.Count];
            for (int i = 0; i < node.Children.Count; i++)
            {
                list[i] = MarkSubtreeOccluded(node.Children[i]);
            }

            updatedChildren = list;
        }

        return new UiTreeNode
        {
            NodeIndex = node.NodeIndex,
            ParentNodeIndex = node.ParentNodeIndex,
            Kind = node.Kind,
            ComponentId = node.ComponentId,
            StableKey = node.StableKey,
            EventSlotId = node.EventSlotId,
            TestId = node.TestId,
            AriaLabel = node.AriaLabel,
            Role = node.Role,
            Text = node.Text,
            Placeholder = node.Placeholder,
            Value = node.Value,
            Bounds = node.Bounds,
            TransformedBounds = node.TransformedBounds,
            ClippedBounds = node.ClippedBounds,
            ContentWidth = node.ContentWidth,
            ContentHeight = node.ContentHeight,
            IsVisible = node.IsVisible,
            IsOccludedByModal = true,
            IsInteractive = node.IsInteractive,
            InteractionFlags = node.InteractionFlags,
            IsFocused = node.IsFocused,
            IsHovered = node.IsHovered,
            IsPressed = node.IsPressed,
            IsTextInput = node.IsTextInput,
            IsInsideTextInput = node.IsInsideTextInput,
            IsPassword = node.IsPassword,
            IsReadOnly = node.IsReadOnly,
            IsPlaceholderText = node.IsPlaceholderText,
            HasActiveTransform = node.HasActiveTransform,
            IsOverlay = node.IsOverlay,
            OverlayLayer = node.OverlayLayer,
            EffectiveOpacity = node.EffectiveOpacity,
            FontSize = node.FontSize,
            FontWeight = node.FontWeight,
            Overflow = node.Overflow,
            StyleFlags = node.StyleFlags,
            TextColorHex = node.TextColorHex,
            BackgroundColorHex = node.BackgroundColorHex,
            EffectiveBackgroundHex = node.EffectiveBackgroundHex,
            ScrollOffsetX = node.ScrollOffsetX,
            ScrollOffsetY = node.ScrollOffsetY,
            Children = updatedChildren,
        };
    }

    internal static bool ResolveIsInteractive(in ElementNode node) =>
        (node.InteractionFlags & (InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput)) != 0;

    internal static AccessibilityRole ResolveRole(
        in ElementNode node,
        bool hasMeta,
        in NodeMetadataSnapshot meta,
        bool isTextInput,
        bool isPassword)
    {
        if (hasMeta && meta.HasRoleOverride)
        {
            return meta.RoleOverride;
        }

        if (isTextInput)
        {
            return isPassword ? AccessibilityRole.SecureTextInput : AccessibilityRole.TextInput;
        }

        if (node.Kind is ElementKind.Text or ElementKind.RichText)
        {
            return AccessibilityRole.StaticText;
        }

        if (node.Kind == ElementKind.Image)
        {
            return AccessibilityRole.Image;
        }

        if ((node.Style.Flags & StyleFlags.OverlayPortal) != 0)
        {
            return AccessibilityRole.Popover;
        }

        if ((node.InteractionFlags & InteractionFlags.Scrollable) != 0)
        {
            return AccessibilityRole.ScrollArea;
        }

        if ((node.InteractionFlags & InteractionFlags.Clickable) != 0)
        {
            return AccessibilityRole.Button;
        }

        return AccessibilityRole.Group;
    }

    private static bool HasNonIdentityTransform(in ElementNode node, ReadOnlySpan<VisualEffect> effects)
    {
        uint idx = node.Style.VisualEffectIndex;
        if (idx == 0 || idx > (uint)effects.Length)
        {
            return false;
        }

        ref readonly VisualEffect fx = ref effects[(int)(idx - 1)];
        return MathF.Abs(fx.TranslateX) > 0.001f ||
               MathF.Abs(fx.TranslateY) > 0.001f ||
               MathF.Abs(fx.ScaleX - 1f) > 0.001f ||
               MathF.Abs(fx.ScaleY - 1f) > 0.001f ||
               MathF.Abs(fx.RotationRadians) > 0.0001f;
    }

    internal static ColorToken ResolveProjectedBackgroundToken(FrameArena arena, uint nodeIndex, in ElementNode node)
    {
        ColorToken baseBg = node.Style.Background;
        RenderCapabilities caps = arena.ActiveCapabilities;
        bool reducedTransparency = arena.AccessibilityPreferences.ShouldDegradeGlass;
        bool hasEffect = arena.TryGetNodeEffect(nodeIndex, out NodeEffectExt fx);
        ReadOnlySpan<GpuFxDescriptor> fxs = arena.GetNodeFxDescriptors(nodeIndex);

        if (hasEffect && (fx.Flags & NodeEffectFlags.BackdropActive) != 0)
        {
            bool hasRequestedGlass = false;
            bool useSurfaceFallback = false;
            for (int i = 0; i < fxs.Length; i++)
            {
                ref readonly GpuFxDescriptor d = ref fxs[i];
                if (d.LayerMode == GpuFxLayerMode.Backdrop &&
                    d.Kind is GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass &&
                    float.IsFinite(d.Intensity) &&
                    d.Intensity > 1e-4f)
                {
                    hasRequestedGlass = true;
                    if ((d.Flags & GpuFxFlags.ThemeAwareFallback) != 0)
                    {
                        useSurfaceFallback = true;
                    }
                }
            }

            bool hasActiveSat = (fx.Flags & NodeEffectFlags.HasBackdropSaturation) != 0 &&
                float.IsFinite(fx.BackdropSaturation) &&
                MathF.Abs(fx.BackdropSaturation - 1f) > 1e-4f;
            bool requestedBlur = fx.BackdropBlurPx > 0f ||
                hasActiveSat ||
                (fx.Flags & NodeEffectFlags.BackdropFallbackSolid) != 0;

            if (requestedBlur || hasRequestedGlass)
            {
                bool hasBlurCap = (caps & RenderCapabilities.BackdropBlur) != 0;
                bool hasActiveGlass = hasRequestedGlass && (caps & RenderCapabilities.LiquidGlass) != 0;
                bool degradeBackdrop = reducedTransparency
                    || (fx.Flags & NodeEffectFlags.BackdropFallbackSolid) != 0
                    || (!hasBlurCap && !hasActiveGlass)
                    || (hasRequestedGlass && !hasActiveGlass && fx.BackdropBlurPx <= 0f && !hasActiveSat);
                if (degradeBackdrop)
                {
                    ColorToken degraded = ResolveDegradedBackdropToken(in fx, baseBg, useSurfaceFallback);
                    if (degraded.IsVisible)
                    {
                        return degraded;
                    }
                }
            }
        }

        if (!baseBg.IsVisible && !fxs.IsEmpty)
        {
            for (int i = 0; i < fxs.Length; i++)
            {
                ref readonly GpuFxDescriptor d = ref fxs[i];
                if (d.LayerMode != GpuFxLayerMode.Fill ||
                    d.Kind is GpuFxKind.None or GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass ||
                    !float.IsFinite(d.Intensity) ||
                    d.Intensity <= 1e-4f ||
                    (d.Flags & GpuFxFlags.ThemeAwareFallback) == 0)
                {
                    continue;
                }

                RenderCapabilities req = GetRequiredCapabilityForFxKind(d.Kind);
                if (req != RenderCapabilities.None && (caps & req) == 0)
                {
                    return d.Color0.IsVisible ? d.Color0 : ColorToken.FromTheme(ThemeColorId.Surface);
                }
            }
        }

        return baseBg;
    }

    private static ColorToken ResolveDegradedBackdropToken(in NodeEffectExt fx, ColorToken baseBg, bool useSurfaceFallback)
    {
        if (fx.BackdropFallbackColor.IsVisible)
        {
            return fx.BackdropFallbackColor;
        }

        if (!baseBg.IsVisible)
        {
            return useSurfaceFallback ? ColorToken.FromTheme(ThemeColorId.Surface) : baseBg;
        }

        if (baseBg.IsLiteral)
        {
            uint curA = baseBg.LiteralRgba8 & 0xFFu;
            uint boostedA = Math.Max(curA, 240u);
            return ColorToken.FromHexRgba((baseBg.LiteralRgba8 & 0xFFFF_FF00u) | boostedA);
        }

        if (baseBg.HasThemeAlphaScale)
        {
            uint curA = baseBg.LiteralRgba8 & ColorToken.ThemeAlphaMask;
            uint boostedA = Math.Max(curA, 240u);
            return new ColorToken(baseBg.PaletteIndex, 0, ColorToken.ThemeAlphaScaleFlag | boostedA);
        }

        return baseBg;
    }

    internal static RenderCapabilities GetRequiredCapabilityForFxKind(GpuFxKind kind) => kind switch
    {
        GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass => RenderCapabilities.LiquidGlass,
        GpuFxKind.MeshGradient => RenderCapabilities.MeshGradient,
        GpuFxKind.DitherGrain => RenderCapabilities.DitherAndGrain,
        GpuFxKind.Shimmer or GpuFxKind.BorderBeam or GpuFxKind.RingGlow => RenderCapabilities.ShimmerAndBeam,
        >= GpuFxKind.LiquidMetal and <= GpuFxKind.Sparkles => RenderCapabilities.ProceduralFx,
        _ => RenderCapabilities.None,
    };

    internal static ThemeColorRgba CompositeOver(ThemeColorRgba src, ThemeColorRgba dst)
    {
        float sa = Math.Clamp(src.A, 0f, 1f);
        float da = Math.Clamp(dst.A, 0f, 1f);
        float outA = sa + (da * (1f - sa));
        if (outA <= 1e-6f)
        {
            return default;
        }

        float inv = 1f / outA;
        return new ThemeColorRgba(
            ((src.R * sa) + (dst.R * da * (1f - sa))) * inv,
            ((src.G * sa) + (dst.G * da * (1f - sa))) * inv,
            ((src.B * sa) + (dst.B * da * (1f - sa))) * inv,
            outA);
    }

    internal static string FormatHexRgba(ThemeColorRgba color) =>
        string.Create(CultureInfo.InvariantCulture, $"#{color.ToHexRgba():X8}");
}
