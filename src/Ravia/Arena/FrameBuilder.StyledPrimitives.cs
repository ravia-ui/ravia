using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Precomputed zero-GC <see cref="StyleTargetId"/> constants for built-in Ravia UI primitives.
/// </summary>
public static class PrimitiveStyleTargets
{
    /// <summary>Target identity for <c>&lt;Button&gt;</c> (<c>ravia/Button</c>).</summary>
    public static readonly StyleTargetId Button = StyleTargetId.ForPrimitive("Button");

    /// <summary>Target identity for <c>&lt;Text&gt;</c> (<c>ravia/Text</c>).</summary>
    public static readonly StyleTargetId Text = StyleTargetId.ForPrimitive("Text");

    /// <summary>Target identity for <c>&lt;Box&gt;</c> (<c>ravia/Box</c>).</summary>
    public static readonly StyleTargetId Box = StyleTargetId.ForPrimitive("Box");

    /// <summary>Target identity for <c>&lt;Row&gt;</c> (<c>ravia/Row</c>).</summary>
    public static readonly StyleTargetId Row = StyleTargetId.ForPrimitive("Row");

    /// <summary>Target identity for <c>&lt;Col&gt;</c> (<c>ravia/Col</c>).</summary>
    public static readonly StyleTargetId Col = StyleTargetId.ForPrimitive("Col");

    /// <summary>Target identity for <c>&lt;ScrollView&gt;</c> (<c>ravia/ScrollView</c>).</summary>
    public static readonly StyleTargetId ScrollView = StyleTargetId.ForPrimitive("ScrollView");

    /// <summary>Target identity for <c>&lt;TextInput&gt;</c> (<c>ravia/TextInput</c>).</summary>
    public static readonly StyleTargetId TextInput = StyleTargetId.ForPrimitive("TextInput");

    /// <summary>Target identity for <c>&lt;TextArea&gt;</c> (<c>ravia/TextArea</c>).</summary>
    public static readonly StyleTargetId TextArea = StyleTargetId.ForPrimitive("TextArea");

    /// <summary>Target identity for <c>&lt;Image&gt;</c> (<c>ravia/Image</c>).</summary>
    public static readonly StyleTargetId Image = StyleTargetId.ForPrimitive("Image");

    /// <summary>Target identity for <c>&lt;Icon&gt;</c> (<c>ravia/Icon</c>).</summary>
    public static readonly StyleTargetId Icon = StyleTargetId.ForPrimitive("Icon");

    /// <summary>Target identity for <c>&lt;Canvas&gt;</c> (<c>ravia/Canvas</c>).</summary>
    public static readonly StyleTargetId Canvas = StyleTargetId.ForPrimitive("Canvas");

    /// <summary>Target identity for <c>&lt;Video&gt;</c> (<c>ravia/Video</c>).</summary>
    public static readonly StyleTargetId Video = StyleTargetId.ForPrimitive("Video");

    /// <summary>Target identity for <c>&lt;MapView&gt;</c> (<c>ravia/MapView</c>).</summary>
    public static readonly StyleTargetId MapView = StyleTargetId.ForPrimitive("MapView");
}

public unsafe ref partial struct FrameBuilder
{
    private static readonly StyleOverride DefaultButtonBaseVisual = BuildButtonVisualOverride(ThemeColorId.Surface);
    private static readonly StyleOverride DefaultButtonHoverVisual = BuildButtonVisualOverride(ThemeColorId.SurfaceHover);
    private static readonly StyleOverride DefaultButtonPressedVisual = BuildButtonVisualOverride(ThemeColorId.SurfaceElevated);
    private static readonly StyleOverride DefaultTextVisual = StyleOverride.Empty.WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary));

    /// <summary>
    /// Opens a style-resolved <c>&lt;Row&gt;</c> container targeting <see cref="PrimitiveStyleTargets.Row"/>,
    /// applying visual defaults, active provider rules, scopes, variant, public class, and local overrides (0 B GC).
    /// </summary>
    public uint OpenStyledRow(
        in Style structuralBase,
        in StyleOverride visualDefaults,
        in StyleOverride localOverride,
        uint componentId = 0,
        uint stableKey = 0,
        StyleVariantId variant = default,
        StyleClassId publicClass = default,
        bool unstyled = false,
        StyleConditionFlags conditions = StyleConditionFlags.None,
        StyleBreakpointBucket breakpoint = StyleBreakpointBucket.None,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        RippleColorMode rippleColorMode = RippleColorMode.Auto)
    {
        StyleOverride resolved = ResolvePrimitiveOverride(
            PrimitiveStyleTargets.Row, in visualDefaults, in localOverride, variant, publicClass, unstyled, conditions, breakpoint);
        uint savedFxCount = _state.VisualEffectCount;
        Style finalStyle = _state.BuildStyle(in structuralBase, in resolved);
        uint idx = _state.OpenRow(in finalStyle, componentId, stableKey, interaction, eventSlotId, rippleColorMode);
        if (idx == ElementNode.NoneIndex)
        {
            _state.RollbackVisualEffectCount(savedFxCount);
            return idx;
        }

        if (resolved.HasAny)
        {
            _state.ApplyStyleChannels(idx, in resolved);
        }

        return idx;
    }

    /// <summary>
    /// Opens a style-resolved <c>&lt;Col&gt;</c> container targeting <see cref="PrimitiveStyleTargets.Col"/> (0 B GC).
    /// </summary>
    public uint OpenStyledCol(
        in Style structuralBase,
        in StyleOverride visualDefaults,
        in StyleOverride localOverride,
        uint componentId = 0,
        uint stableKey = 0,
        StyleVariantId variant = default,
        StyleClassId publicClass = default,
        bool unstyled = false,
        StyleConditionFlags conditions = StyleConditionFlags.None,
        StyleBreakpointBucket breakpoint = StyleBreakpointBucket.None,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        RippleColorMode rippleColorMode = RippleColorMode.Auto)
    {
        StyleOverride resolved = ResolvePrimitiveOverride(
            PrimitiveStyleTargets.Col, in visualDefaults, in localOverride, variant, publicClass, unstyled, conditions, breakpoint);
        uint savedFxCount = _state.VisualEffectCount;
        Style finalStyle = _state.BuildStyle(in structuralBase, in resolved);
        uint idx = _state.OpenCol(in finalStyle, componentId, stableKey, interaction, eventSlotId, rippleColorMode);
        if (idx == ElementNode.NoneIndex)
        {
            _state.RollbackVisualEffectCount(savedFxCount);
            return idx;
        }

        if (resolved.HasAny)
        {
            _state.ApplyStyleChannels(idx, in resolved);
        }

        return idx;
    }

    /// <summary>
    /// Opens a style-resolved <c>&lt;Box&gt;</c> container targeting <see cref="PrimitiveStyleTargets.Box"/> (0 B GC).
    /// </summary>
    public uint OpenStyledBox(
        in Style structuralBase,
        in StyleOverride visualDefaults,
        in StyleOverride localOverride,
        uint componentId = 0,
        uint stableKey = 0,
        StyleVariantId variant = default,
        StyleClassId publicClass = default,
        bool unstyled = false,
        StyleConditionFlags conditions = StyleConditionFlags.None,
        StyleBreakpointBucket breakpoint = StyleBreakpointBucket.None,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        RippleColorMode rippleColorMode = RippleColorMode.Auto)
    {
        StyleOverride resolved = ResolvePrimitiveOverride(
            PrimitiveStyleTargets.Box, in visualDefaults, in localOverride, variant, publicClass, unstyled, conditions, breakpoint);
        uint savedFxCount = _state.VisualEffectCount;
        Style finalStyle = _state.BuildStyle(in structuralBase, in resolved);
        uint idx = _state.OpenBox(in finalStyle, componentId, stableKey, interaction, eventSlotId, rippleColorMode);
        if (idx == ElementNode.NoneIndex)
        {
            _state.RollbackVisualEffectCount(savedFxCount);
            return idx;
        }

        if (resolved.HasAny)
        {
            _state.ApplyStyleChannels(idx, in resolved);
        }

        return idx;
    }

    /// <summary>
    /// Emits a style-resolved leaf <c>&lt;Box&gt;</c> targeting <see cref="PrimitiveStyleTargets.Box"/> (0 B GC).
    /// </summary>
    public uint StyledBox(
        in Style structuralBase,
        in StyleOverride visualDefaults,
        in StyleOverride localOverride,
        uint componentId = 0,
        uint stableKey = 0,
        StyleVariantId variant = default,
        StyleClassId publicClass = default,
        bool unstyled = false,
        StyleConditionFlags conditions = StyleConditionFlags.None,
        StyleBreakpointBucket breakpoint = StyleBreakpointBucket.None,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        RippleColorMode rippleColorMode = RippleColorMode.Auto)
    {
        StyleOverride resolved = ResolvePrimitiveOverride(
            PrimitiveStyleTargets.Box, in visualDefaults, in localOverride, variant, publicClass, unstyled, conditions, breakpoint);
        uint savedFxCount = _state.VisualEffectCount;
        Style finalStyle = _state.BuildStyle(in structuralBase, in resolved);
        uint idx = _state.Box(in finalStyle, componentId, stableKey, interaction, eventSlotId, rippleColorMode);
        if (idx == ElementNode.NoneIndex)
        {
            _state.RollbackVisualEffectCount(savedFxCount);
            return idx;
        }

        if (resolved.HasAny)
        {
            _state.ApplyStyleChannels(idx, in resolved);
        }

        return idx;
    }

    /// <summary>
    /// Opens a style-resolved <c>&lt;Button&gt;</c> container targeting <see cref="PrimitiveStyleTargets.Button"/> (0 B GC).
    /// </summary>
    public uint OpenStyledButton(
        in Style structuralBase,
        in StyleOverride visualDefaults,
        in StyleOverride localOverride,
        uint componentId = 0,
        uint stableKey = 0,
        StyleVariantId variant = default,
        StyleClassId publicClass = default,
        bool unstyled = false,
        StyleConditionFlags conditions = StyleConditionFlags.None,
        StyleBreakpointBucket breakpoint = StyleBreakpointBucket.None,
        InteractionFlags interaction = InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
        ushort eventSlotId = ElementNode.NoEventSlot,
        bool applyDefaultFocusRing = true,
        RippleColorMode rippleColorMode = RippleColorMode.Auto)
    {
        StyleOverride resolved = ResolvePrimitiveOverride(
            PrimitiveStyleTargets.Button, in visualDefaults, in localOverride, variant, publicClass, unstyled, conditions, breakpoint);
        uint savedFxCount = _state.VisualEffectCount;
        Style finalStyle = _state.BuildStyle(in structuralBase, in resolved);
        uint idx = _state.OpenButton(in finalStyle, componentId, stableKey, interaction, eventSlotId, applyDefaultFocusRing, rippleColorMode);
        if (idx == ElementNode.NoneIndex)
        {
            _state.RollbackVisualEffectCount(savedFxCount);
            return idx;
        }

        if (resolved.HasAny)
        {
            _state.ApplyStyleChannels(idx, in resolved);
        }

        return idx;
    }

    /// <summary>
    /// Emits a style-resolved UTF-8 <c>&lt;Text&gt;</c> node targeting <see cref="PrimitiveStyleTargets.Text"/> (0 B GC).
    /// </summary>
    public uint StyledText(
        ReadOnlySpan<byte> utf8Text,
        uint componentId = 0,
        uint stableKey = 0,
        StyleVariantId variant = default,
        StyleClassId publicClass = default,
        bool unstyled = false,
        StyleConditionFlags conditions = StyleConditionFlags.None,
        StyleBreakpointBucket breakpoint = StyleBreakpointBucket.None,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        StyleOverride resolved = ResolvePrimitiveOverride(
            PrimitiveStyleTargets.Text, in DefaultTextVisual, StyleOverride.None, variant, publicClass, unstyled, conditions, breakpoint);
        uint savedFxCount = _state.VisualEffectCount;
        Style finalStyle = _state.BuildStyle(Style.Default, in resolved);
        uint idx = _state.Text(in finalStyle, utf8Text, componentId, stableKey, interaction, eventSlotId);
        if (idx == ElementNode.NoneIndex)
        {
            _state.RollbackVisualEffectCount(savedFxCount);
            return idx;
        }

        if (resolved.HasAny)
        {
            _state.ApplyStyleChannels(idx, in resolved);
        }

        return idx;
    }

    /// <summary>
    /// Emits a style-resolved UTF-8 <c>&lt;Text&gt;</c> node targeting <see cref="PrimitiveStyleTargets.Text"/>
    /// with an explicit <paramref name="localOverride"/> (0 B GC).
    /// </summary>
    public uint StyledText(
        ReadOnlySpan<byte> utf8Text,
        in StyleOverride localOverride,
        uint componentId = 0,
        uint stableKey = 0,
        StyleVariantId variant = default,
        StyleClassId publicClass = default,
        bool unstyled = false,
        StyleConditionFlags conditions = StyleConditionFlags.None,
        StyleBreakpointBucket breakpoint = StyleBreakpointBucket.None,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        StyleOverride resolved = ResolvePrimitiveOverride(
            PrimitiveStyleTargets.Text, in DefaultTextVisual, in localOverride, variant, publicClass, unstyled, conditions, breakpoint);
        uint savedFxCount = _state.VisualEffectCount;
        Style finalStyle = _state.BuildStyle(Style.Default, in resolved);
        uint idx = _state.Text(in finalStyle, utf8Text, componentId, stableKey, interaction, eventSlotId);
        if (idx == ElementNode.NoneIndex)
        {
            _state.RollbackVisualEffectCount(savedFxCount);
            return idx;
        }

        if (resolved.HasAny)
        {
            _state.ApplyStyleChannels(idx, in resolved);
        }

        return idx;
    }

    /// <summary>
    /// Emits a style-resolved interpolated UTF-8 <c>&lt;Text&gt;</c> node targeting <see cref="PrimitiveStyleTargets.Text"/> (0 B GC).
    /// </summary>
    public uint StyledText(
        [InterpolatedStringHandlerArgument("")] scoped ArenaInterpolatedStringHandler handler,
        uint componentId = 0,
        uint stableKey = 0,
        StyleVariantId variant = default,
        StyleClassId publicClass = default,
        bool unstyled = false,
        StyleConditionFlags conditions = StyleConditionFlags.None,
        StyleBreakpointBucket breakpoint = StyleBreakpointBucket.None,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        StyleOverride resolved = ResolvePrimitiveOverride(
            PrimitiveStyleTargets.Text, in DefaultTextVisual, StyleOverride.None, variant, publicClass, unstyled, conditions, breakpoint);
        uint savedFxCount = _state.VisualEffectCount;
        Style finalStyle = _state.BuildStyle(Style.Default, in resolved);
        uint idx;
        try
        {
            idx = _state.Text(in finalStyle, handler, componentId, stableKey, interaction, eventSlotId);
        }
        catch
        {
            _state.RollbackVisualEffectCount(savedFxCount);
            throw;
        }

        if (idx == ElementNode.NoneIndex)
        {
            _state.RollbackVisualEffectCount(savedFxCount);
            return idx;
        }

        if (resolved.HasAny)
        {
            _state.ApplyStyleChannels(idx, in resolved);
        }

        return idx;
    }

    private readonly StyleOverride ResolvePrimitiveOverride(
        StyleTargetId target,
        in StyleOverride visualDefaults,
        in StyleOverride localOverride,
        StyleVariantId variant,
        StyleClassId publicClass,
        bool unstyled,
        StyleConditionFlags conditions,
        StyleBreakpointBucket breakpoint)
    {
        StyleBreakpointBucket effectiveBp = breakpoint;
        if (effectiveBp == StyleBreakpointBucket.None &&
            _state.ActiveStyleProviderRaw is { } provider &&
            ((!unstyled && provider.HasTarget(target)) || (publicClass.IsValid && provider.HasPublicClass(publicClass))))
        {
            effectiveBp = _state.ReadActiveBreakpointBucket();
        }

        ComponentStyleContext ctx = _state.GetComponentStyle(target, variant, unstyled, conditions, effectiveBp);
        return ctx.ResolveRoot(in visualDefaults, in localOverride, publicClass, out _);
    }

    private uint EmitStyledButtonSpan(
        scoped ReadOnlySpan<byte> label,
        uint key,
        in StyleOverride localOverride,
        StyleVariantId variant,
        StyleClassId publicClass,
        bool unstyled)
    {
        _state.EnsureActive();
        uint effectiveKey = _state.RequireOwnerAndResolveKey(key, out ComponentId owner);

        bool utf8Overflow = !label.IsEmpty &&
                            (uint)label.Length > (uint)FrameArena.Utf8CapacityBytes - _state.Utf8ByteCount;
        if (utf8Overflow || !CanEmitButtonPair(in _state))
        {
            _state.MarkTruncated();
            return ElementNode.NoneIndex;
        }

        ResolveStyledButtonStyles(
            ref _state,
            owner,
            effectiveKey,
            in localOverride,
            variant,
            publicClass,
            unstyled,
            out Style buttonStyle,
            out StyleOverride resolved,
            out Style labelStyle,
            out bool applyFocusRing);

        uint buttonIndex = _state.OpenButton(
            in buttonStyle,
            owner.Value,
            effectiveKey,
            InteractionPresets.Button,
            ElementNode.SimpleEventSlot,
            applyDefaultFocusRing: applyFocusRing);
        try
        {
            if (buttonIndex != ElementNode.NoneIndex && resolved.HasAny)
            {
                _state.ApplyStyleChannels(buttonIndex, in resolved);
            }

            uint labelIndex = _state.Text(in labelStyle, label, 0u, 0u, InteractionFlags.None, ElementNode.NoEventSlot);
            ApplyButtonLabelTypographyExt(ref _state, labelIndex, in resolved);
        }
        finally
        {
            _state.CloseContainer();
        }

        return buttonIndex;
    }

    private uint EmitStyledButtonHandler(
        scoped ArenaInterpolatedStringHandler label,
        uint key,
        in StyleOverride localOverride,
        StyleVariantId variant,
        StyleClassId publicClass,
        bool unstyled)
    {
        _state.EnsureActive();
        uint effectiveKey = _state.RequireOwnerAndResolveKey(key, out ComponentId owner);

        if (_state.CanAcceptText && !label.MatchesCursor(in _state))
        {
            throw new InvalidOperationException("ArenaInterpolatedStringHandler does not match the active FrameBuilder cursor.");
        }

        if (label.Overflowed || !CanEmitButtonPair(in _state))
        {
            _state.MarkTruncated();
            return ElementNode.NoneIndex;
        }

        ResolveStyledButtonStyles(
            ref _state,
            owner,
            effectiveKey,
            in localOverride,
            variant,
            publicClass,
            unstyled,
            out Style buttonStyle,
            out StyleOverride resolved,
            out Style labelStyle,
            out bool applyFocusRing);

        uint buttonIndex = _state.OpenButton(
            in buttonStyle,
            owner.Value,
            effectiveKey,
            InteractionPresets.Button,
            ElementNode.SimpleEventSlot,
            applyDefaultFocusRing: applyFocusRing);
        try
        {
            if (buttonIndex != ElementNode.NoneIndex && resolved.HasAny)
            {
                _state.ApplyStyleChannels(buttonIndex, in resolved);
            }

            uint labelIndex = _state.Text(in labelStyle, label, 0u, 0u, InteractionFlags.None, ElementNode.NoEventSlot);
            ApplyButtonLabelTypographyExt(ref _state, labelIndex, in resolved);
        }
        finally
        {
            _state.CloseContainer();
        }

        return buttonIndex;
    }

    private static void ResolveStyledButtonStyles(
        ref FrameBuilderState state,
        ComponentId owner,
        uint effectiveKey,
        in StyleOverride localOverride,
        StyleVariantId variant,
        StyleClassId publicClass,
        bool unstyled,
        out Style buttonStyle,
        out StyleOverride resolved,
        out Style labelStyle,
        out bool applyFocusRing)
    {
        bool suppressed = state.IsInteractionSuppressed;
        InteractionState interaction = suppressed
            ? default
            : new InteractionState(
                isHovered: state.IsHovered(owner.Value, effectiveKey),
                isPressed: state.IsPressed(owner.Value, effectiveKey),
                isFocused: state.IsFocused(owner.Value, effectiveKey),
                showFocusRing: state.ShouldShowFocusRing(owner.Value, effectiveKey));

        applyFocusRing = !suppressed;
        bool isTouch = ResolveIsTouch(in state);
        StyleConditionFlags conditions = StyleConditionFlagsHelper.FromInteraction(in interaction);
        StyleBreakpointBucket breakpoint = state.ActiveStyleProviderRaw is { } provider &&
            ((!unstyled && provider.HasTarget(PrimitiveStyleTargets.Button)) || (publicClass.IsValid && provider.HasPublicClass(publicClass)))
            ? state.ReadActiveBreakpointBucket()
            : StyleBreakpointBucket.None;

        ComponentStyleContext ctx = state.GetComponentStyle(
            PrimitiveStyleTargets.Button,
            variant,
            unstyled,
            conditions,
            breakpoint);

        ref readonly StyleOverride visualDefaults = ref DefaultButtonBaseVisual;
        if (interaction.IsPressed)
        {
            visualDefaults = ref DefaultButtonPressedVisual;
        }
        else if (interaction.IsHovered)
        {
            visualDefaults = ref DefaultButtonHoverVisual;
        }

        resolved = ctx.ResolveRoot(in visualDefaults, in localOverride, publicClass, out _);

        Style structural = ButtonDefaultStyle with
        {
            MinHeight = Dimension.Px(isTouch ? 44f : 36f),
            MinWidth = isTouch ? Dimension.Px(44f) : Dimension.Auto,
            FlexShrink = 0f,
        };
        buttonStyle = state.BuildStyle(in structural, in resolved);

        // Safety layer (applied last, including when unstyled): enforce touch minima without shrinking larger MinWidth/MinHeight or Percent dimensions.
        if (isTouch)
        {
            if (buttonStyle.MinHeight.Unit == DimensionUnit.Auto ||
                (buttonStyle.MinHeight.Unit == DimensionUnit.Pixels && !(buttonStyle.MinHeight.Value >= 44f)))
            {
                buttonStyle.MinHeight = Dimension.Px(44f);
            }

            if (buttonStyle.MinWidth.Unit == DimensionUnit.Auto ||
                (buttonStyle.MinWidth.Unit == DimensionUnit.Pixels && !(buttonStyle.MinWidth.Value >= 44f)))
            {
                buttonStyle.MinWidth = Dimension.Px(44f);
            }
        }

        labelStyle = Style.Default with
        {
            FontSize = buttonStyle.FontSize > 0f ? buttonStyle.FontSize : 13f,
            FontWeight = buttonStyle.FontWeight > 0 ? buttonStyle.FontWeight : (ushort)600,
            LineHeight = buttonStyle.LineHeight,
            TextColor = (resolved.Mask & StyleOverrideMask.TextColor) != 0
                ? buttonStyle.TextColor
                : ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
    }

    private static void ApplyButtonLabelTypographyExt(ref FrameBuilderState state, uint labelIndex, in StyleOverride resolved)
    {
        if (labelIndex == ElementNode.NoneIndex || !resolved.HasNodeExt)
        {
            return;
        }

        NodeExtPatch src = resolved.NodeExt;
        NodeExtPatchMask typoMask = src.Mask & ~(NodeExtPatchMask.CustomAspectRatio | NodeExtPatchMask.CursorStyle);
        if (typoMask == NodeExtPatchMask.None)
        {
            return;
        }

        var labelPatch = new NodeExtPatch(typoMask, src.FontFamilyId, src.Flags, src.LetterSpacingPx);
        NodeExt labelExt = default;
        labelPatch.ApplyTo(ref labelExt);
        _ = state.TryAttachNodeExt(labelIndex, in labelExt);
    }

    private static StyleOverride BuildButtonVisualOverride(ThemeColorId background) =>
        StyleOverride.Empty
            .WithPadding(new Edges(8f, 14f, 8f, 14f))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
            .WithBorderRadius(Corners.All(8f))
            .WithBackground(ColorToken.FromTheme(background))
            .WithFontSize(13f)
            .WithFontWeight(600)
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.TextPrimary));
}
