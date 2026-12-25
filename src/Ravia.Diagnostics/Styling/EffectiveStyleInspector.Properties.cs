namespace Ravia.Diagnostics;

public static partial class EffectiveStyleInspector
{
    private static readonly ColorToken ShadowProbeSentinelA = ColorToken.FromHexRgba(0x112233FFu);
    private static readonly ColorToken ShadowProbeSentinelB = ColorToken.FromHexRgba(0x445566FFu);

    private sealed class PropertySlot
    {
        public DiagnosticsStyleDeclaration? Winner;
        public readonly List<DiagnosticsStyleDeclaration> Discarded = new(4);
        public bool HasSafetyOverride;
        public string? OverrideEffectiveValue;
    }

    private sealed class PropertyLedger
    {
        private readonly Dictionary<string, PropertySlot> _slots = new(StringComparer.Ordinal);
        private int _nextOrder;

        public int NextOrder() => _nextOrder++;

        public PropertySlot GetOrAdd(string propertyName)
        {
            if (!_slots.TryGetValue(propertyName, out PropertySlot? slot))
            {
                slot = new PropertySlot();
                _slots[propertyName] = slot;
            }

            return slot;
        }

        public bool TryGetSlot(string propertyName, out PropertySlot? slot) =>
            _slots.TryGetValue(propertyName, out slot);

        public void ApplyWinner(string propertyName, DiagnosticsStyleDeclaration decl, bool isSafety = false)
        {
            PropertySlot slot = GetOrAdd(propertyName);
            if (slot.Winner is { } prev)
            {
                string reason = $"Overridden by {FormatOriginBucketLabel(decl.Origin, decl.State, decl.Breakpoint)}";
                slot.Discarded.Add(prev with
                {
                    Status = StyleDeclarationStatus.Overridden,
                    Reason = reason,
                });
            }

            slot.Winner = decl with { Status = StyleDeclarationStatus.Applied, Reason = null };
            if (isSafety)
            {
                slot.HasSafetyOverride = true;
            }
        }

        public void AddDiscarded(string propertyName, DiagnosticsStyleDeclaration decl)
        {
            PropertySlot slot = GetOrAdd(propertyName);
            slot.Discarded.Add(decl);
        }

        public void DemoteWinnerForCapability(string propertyName, string reason, string fallbackEffectiveValue)
        {
            if (!_slots.TryGetValue(propertyName, out PropertySlot? slot) || slot.Winner is not { } prev)
            {
                return;
            }

            slot.Discarded.Add(prev with
            {
                Status = StyleDeclarationStatus.SkippedByCapability,
                Reason = reason,
            });
            slot.Winner = null;
            slot.HasSafetyOverride = true;
            slot.OverrideEffectiveValue = fallbackEffectiveValue;
        }

        public DiagnosticsStylePropertyEntry[] BuildSortedEntries()
        {
            if (_slots.Count == 0)
            {
                return Array.Empty<DiagnosticsStylePropertyEntry>();
            }

            var result = new DiagnosticsStylePropertyEntry[_slots.Count];
            int idx = 0;
            foreach (KeyValuePair<string, PropertySlot> kv in _slots)
            {
                PropertySlot slot = kv.Value;
                DiagnosticsStyleDeclaration[] discarded = slot.Discarded.Count == 0
                    ? Array.Empty<DiagnosticsStyleDeclaration>()
                    : slot.Discarded.ToArray();
                if (discarded.Length > 1)
                {
                    Array.Sort(discarded, static (a, b) => b.CascadeOrder.CompareTo(a.CascadeOrder));
                }

                string effectiveVal = slot.OverrideEffectiveValue
                    ?? slot.Winner?.FormattedValue
                    ?? DetermineNoWinnerEffectiveValue(discarded);

                result[idx++] = new DiagnosticsStylePropertyEntry(
                    kv.Key,
                    effectiveVal,
                    slot.HasSafetyOverride,
                    slot.Winner,
                    discarded);
            }

            Array.Sort(result, static (a, b) => string.CompareOrdinal(a.PropertyName, b.PropertyName));
            return result;
        }

        private static string DetermineNoWinnerEffectiveValue(DiagnosticsStyleDeclaration[] discarded)
        {
            if (discarded.Length > 0)
            {
                return discarded[0].Status switch
                {
                    StyleDeclarationStatus.StrippedByUnstyled => "(stripped by Unstyled)",
                    StyleDeclarationStatus.SkippedByCapability => "none (skipped by capability)",
                    StyleDeclarationStatus.IgnoredFallback => "(ignored fallback)",
                    _ => "none",
                };
            }

            return "none";
        }
    }

    private readonly struct StepMetadata
    {
        public readonly StyleOrigin Origin;
        public readonly StyleConditionBucket State;
        public readonly StyleBreakpointBucket Breakpoint;
        public readonly StyleRuleDebugInfo? DebugInfo;
        public readonly StyleScopeId ScopeId;
        public readonly StyleVariantId VariantId;
        public readonly StyleClassId ClassId;
        public readonly EffectiveStyleNameTable? Names;

        public StepMetadata(
            StyleOrigin origin,
            StyleConditionBucket state,
            StyleBreakpointBucket breakpoint,
            StyleRuleDebugInfo? debugInfo,
            StyleScopeId scopeId,
            StyleVariantId variantId,
            StyleClassId classId,
            EffectiveStyleNameTable? names)
        {
            Origin = origin;
            State = state;
            Breakpoint = breakpoint;
            DebugInfo = debugInfo;
            ScopeId = scopeId;
            VariantId = variantId;
            ClassId = classId;
            Names = names;
        }

        public DiagnosticsStyleDeclaration CreateDeclaration(
            int cascadeOrder,
            string formattedValue,
            bool isExplicitClear,
            StyleDeclarationStatus status = StyleDeclarationStatus.Applied,
            string? reason = null) =>
            new()
            {
                CascadeOrder = cascadeOrder,
                Origin = Origin,
                State = State,
                Breakpoint = Breakpoint,
                FormattedValue = formattedValue,
                IsExplicitClear = isExplicitClear,
                Status = status,
                Reason = reason,
                ScopeId = ScopeId.Value,
                ScopeName = Names?.GetScopeName(ScopeId),
                VariantId = VariantId.Value,
                VariantName = Names?.GetVariantName(VariantId),
                ClassId = ClassId.Value,
                ClassName = Names?.GetClassName(ClassId),
                SourceFile = DebugInfo?.SourceFile,
                Line = DebugInfo?.Line ?? 0,
                Column = DebugInfo?.Column ?? 0,
                SelectorText = DebugInfo?.SelectorText,
            };
    }

    private static void RecordShadowStrippedStep(
        PropertyLedger ledger,
        in StyleOverride patch,
        StyleOrigin origin,
        StyleConditionBucket state,
        StyleBreakpointBucket bp,
        StyleRuleDebugInfo? debugInfo,
        StyleScopeId scopeId,
        StyleVariantId variantId,
        StyleClassId classId,
        EffectiveStyleNameTable? names,
        in ThemePalette palette)
    {
        var meta = new StepMetadata(origin, state, bp, debugInfo, scopeId, variantId, classId, names);
        RecordPatchChannels(
            ledger,
            in StyleOverride.None,
            in patch,
            in patch,
            in meta,
            in palette,
            isStrippedByUnstyled: true);
    }

    private static void RecordAppliedStep(
        PropertyLedger ledger,
        in StyleOverride beforeAcc,
        in StyleOverride step,
        in StyleOverride afterAcc,
        StyleOrigin origin,
        StyleConditionBucket state,
        StyleBreakpointBucket bp,
        StyleRuleDebugInfo? debugInfo,
        StyleScopeId scopeId,
        StyleVariantId variantId,
        StyleClassId classId,
        EffectiveStyleNameTable? names,
        in ThemePalette palette)
    {
        var meta = new StepMetadata(origin, state, bp, debugInfo, scopeId, variantId, classId, names);

        // Reconcile step-by-step destructive mutual exclusions BEFORE/ALONGSIDE applying new step declarations.
        ReconcileStepExclusions(ledger, in beforeAcc, in step, in afterAcc, in meta);

        RecordPatchChannels(
            ledger,
            in beforeAcc,
            in step,
            in afterAcc,
            in meta,
            in palette,
            isStrippedByUnstyled: false);
    }

    private static void ReconcileStepExclusions(
        PropertyLedger ledger,
        in StyleOverride beforeAcc,
        in StyleOverride step,
        in StyleOverride afterAcc,
        in StepMetadata meta)
    {
        // 1. Grid <-> Flex / FlexBasis <-> GridSpan mutual exclusions
        SupersedeIfDropped(ledger, "flex-basis", beforeAcc.Mask, afterAcc.Mask, StyleOverrideMask.FlexBasis, "cleared by grid-span", in meta);
        SupersedeIfDropped(ledger, "grid-column", beforeAcc.Mask, afterAcc.Mask, StyleOverrideMask.GridColSpan, "cleared by flex-basis", in meta);
        SupersedeIfDropped(ledger, "grid-row", beforeAcc.Mask, afterAcc.Mask, StyleOverrideMask.GridRowSpan, "cleared by flex-basis", in meta);
        SupersedeIfDropped(ledger, "flex-direction", beforeAcc.Mask, afterAcc.Mask, StyleOverrideMask.Direction, "cleared by display: grid", in meta);
        SupersedeIfDropped(ledger, "flex-wrap", beforeAcc.Mask, afterAcc.Mask, StyleOverrideMask.FlexWrap, "cleared by display: grid", in meta);

        // 2. Uniform border-width clears per-side borders (ClearPerSideBorders) for sides not explicitly set in this step
        bool clearsPerSide =
            ((step.Mask & StyleOverrideMask.BorderWidth) != 0 && !step.LayoutPatch.HasBorderSides) ||
            (step.HasLayoutPatch && (step.LayoutPatch.Mask & NodeLayoutPatchMask.ClearPerSideBorders) != 0);
        if (clearsPerSide)
        {
            NodeLayoutPatchMask stepLayoutMask = step.HasLayoutPatch ? step.LayoutPatch.Mask : NodeLayoutPatchMask.None;
            if ((stepLayoutMask & NodeLayoutPatchMask.BorderTop) == 0)
            {
                SupersedeActiveIfPresent(ledger, "border-top-width", "none (cleared by uniform border-width)", in meta);
            }

            if ((stepLayoutMask & NodeLayoutPatchMask.BorderRight) == 0)
            {
                SupersedeActiveIfPresent(ledger, "border-right-width", "none (cleared by uniform border-width)", in meta);
            }

            if ((stepLayoutMask & NodeLayoutPatchMask.BorderBottom) == 0)
            {
                SupersedeActiveIfPresent(ledger, "border-bottom-width", "none (cleared by uniform border-width)", in meta);
            }

            if ((stepLayoutMask & NodeLayoutPatchMask.BorderLeft) == 0)
            {
                SupersedeActiveIfPresent(ledger, "border-left-width", "none (cleared by uniform border-width)", in meta);
            }
        }

        // 3. Effects.ClearBackdrop clears backdrop-glass when step does not already specify BackdropGlass or ClearBackdropGlass
        if (step.HasEffects &&
            (step.Effects.Mask & NodeEffectPatchMask.ClearBackdrop) != 0 &&
            (step.FxPatch.Mask & (NodeFxPatchMask.BackdropGlass | NodeFxPatchMask.ClearBackdropGlass)) == 0 &&
            (beforeAcc.FxPatch.Mask & NodeFxPatchMask.BackdropGlass) != 0)
        {
            EmitProperty(ledger, "backdrop-glass", "none (cleared)", isExplicitClear: true, isStripped: false, in meta);
        }
    }

    private static void SupersedeIfDropped(
        PropertyLedger ledger,
        string propertyName,
        StyleOverrideMask beforeMask,
        StyleOverrideMask afterMask,
        StyleOverrideMask bit,
        string clearValue,
        in StepMetadata meta)
    {
        if ((beforeMask & bit) != 0 && (afterMask & bit) == 0)
        {
            SupersedeActiveIfPresent(ledger, propertyName, clearValue, in meta);
        }
    }

    private static void SupersedeActiveIfPresent(
        PropertyLedger ledger,
        string propertyName,
        string clearValue,
        in StepMetadata meta)
    {
        if (ledger.TryGetSlot(propertyName, out PropertySlot? slot) && slot?.Winner is not null)
        {
            DiagnosticsStyleDeclaration clearDecl = meta.CreateDeclaration(
                ledger.NextOrder(),
                clearValue,
                isExplicitClear: true);
            ledger.ApplyWinner(propertyName, clearDecl);
        }
    }

    private static void RecordPatchChannels(
        PropertyLedger ledger,
        in StyleOverride beforeAcc,
        in StyleOverride patch,
        in StyleOverride afterAcc,
        in StepMetadata meta,
        in ThemePalette palette,
        bool isStrippedByUnstyled)
    {
        StyleOverrideMask m = patch.Mask;
        if (m != StyleOverrideMask.None)
        {
            RecordCoreStyleMask(ledger, in beforeAcc, in patch, in afterAcc, m, in meta, in palette, isStrippedByUnstyled);
        }

        if (patch.HasNodeExt)
        {
            RecordNodeExtChannel(ledger, in patch.NodeExt, in meta, isStrippedByUnstyled);
        }

        if (patch.HasEffects)
        {
            RecordNodeEffectChannel(ledger, in beforeAcc, in patch, in afterAcc, in meta, in palette, isStrippedByUnstyled);
        }

        if (patch.HasLayoutPatch)
        {
            RecordNodeLayoutChannel(ledger, in patch.LayoutPatch, in meta, isStrippedByUnstyled);
        }

        if (patch.HasFxPatch)
        {
            RecordNodeFxChannel(ledger, in beforeAcc, in patch, in afterAcc, in meta, in palette, isStrippedByUnstyled);
        }

        // Emit cross-channel properties once per step (never duplicating or clobbering same-step declarations).
        RecordCombinedShadowChannel(ledger, in beforeAcc, in patch, in afterAcc, in meta, in palette, isStrippedByUnstyled);
        RecordCombinedAspectRatioChannel(ledger, in patch, in afterAcc, in meta, isStrippedByUnstyled);
        RecordCombinedTextAlignChannel(ledger, in patch, in afterAcc, in meta, isStrippedByUnstyled);
    }

    private static void RecordCoreStyleMask(
        PropertyLedger ledger,
        in StyleOverride beforeAcc,
        in StyleOverride patch,
        in StyleOverride afterAcc,
        StyleOverrideMask m,
        in StepMetadata meta,
        in ThemePalette palette,
        bool isStripped)
    {
        ref readonly Style v = ref patch.Values;
        if ((m & StyleOverrideMask.Direction) != 0)
        {
            EmitProperty(ledger, "flex-direction", FormatFlexDirection(v.Direction), false, isStripped, in meta);

            // Style.Direction and Style.GridColumns share the same underlying byte; when flex-col/flex-row
            // overwrites an active fixed-column grid without clearing DisplayGrid, report the actual resolved track count.
            if (!isStripped &&
                (m & StyleOverrideMask.GridLayout) == 0 &&
                (afterAcc.Mask & StyleOverrideMask.GridLayout) != 0 &&
                afterAcc.Values.IsGrid &&
                !afterAcc.Values.IsGridAutoFit &&
                beforeAcc.Values.GridColumns != afterAcc.Values.GridColumns)
            {
                EmitProperty(ledger, "grid-template-columns", FormatGridLayout(in afterAcc.Values), false, false, in meta);
            }
        }
        if ((m & StyleOverrideMask.JustifyContent) != 0) EmitProperty(ledger, "justify-content", FormatJustifyContent(v.JustifyContent), false, isStripped, in meta);
        if ((m & StyleOverrideMask.AlignItems) != 0) EmitProperty(ledger, "align-items", FormatAlignItems(v.AlignItems), false, isStripped, in meta);
        if ((m & StyleOverrideMask.FlexWrap) != 0) EmitProperty(ledger, "flex-wrap", FormatFlexWrap(v.FlexWrap), false, isStripped, in meta);
        if ((m & StyleOverrideMask.Position) != 0) EmitProperty(ledger, "position", FormatPositionMode(v.Position), false, isStripped, in meta);
        if ((m & StyleOverrideMask.Overflow) != 0) EmitProperty(ledger, "overflow", FormatOverflowMode(v.Overflow), false, isStripped, in meta);
        if ((m & StyleOverrideMask.OverflowY) != 0) EmitProperty(ledger, "overflow-y", FormatOverflowAxis(v.OverflowY), false, isStripped, in meta);
        if ((m & StyleOverrideMask.FontWeight) != 0) EmitProperty(ledger, "font-weight", FormatUInt(v.FontWeight), false, isStripped, in meta);
        if ((m & StyleOverrideMask.Width) != 0) EmitProperty(ledger, "width", FormatDimension(v.Width), v.Width.Unit == DimensionUnit.Auto, isStripped, in meta);
        if ((m & StyleOverrideMask.Height) != 0) EmitProperty(ledger, "height", FormatDimension(v.Height), v.Height.Unit == DimensionUnit.Auto, isStripped, in meta);
        if ((m & StyleOverrideMask.MinWidth) != 0) EmitProperty(ledger, "min-width", FormatDimension(v.MinWidth), v.MinWidth.Unit == DimensionUnit.Auto, isStripped, in meta);
        if ((m & StyleOverrideMask.MinHeight) != 0) EmitProperty(ledger, "min-height", FormatDimension(v.MinHeight), v.MinHeight.Unit == DimensionUnit.Auto, isStripped, in meta);
        if ((m & StyleOverrideMask.MaxWidth) != 0) EmitProperty(ledger, "max-width", FormatDimension(v.MaxWidth), v.MaxWidth.Unit == DimensionUnit.Auto, isStripped, in meta);
        if ((m & StyleOverrideMask.MaxHeight) != 0) EmitProperty(ledger, "max-height", FormatDimension(v.MaxHeight), v.MaxHeight.Unit == DimensionUnit.Auto, isStripped, in meta);
        if ((m & StyleOverrideMask.PaddingTop) != 0) EmitProperty(ledger, "padding-top", FormatPx(v.Padding.Top), v.Padding.Top == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.PaddingRight) != 0) EmitProperty(ledger, "padding-right", FormatPx(v.Padding.Right), v.Padding.Right == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.PaddingBottom) != 0) EmitProperty(ledger, "padding-bottom", FormatPx(v.Padding.Bottom), v.Padding.Bottom == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.PaddingLeft) != 0) EmitProperty(ledger, "padding-left", FormatPx(v.Padding.Left), v.Padding.Left == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.MarginTop) != 0) EmitProperty(ledger, "margin-top", FormatPx(v.Margin.Top), v.Margin.Top == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.MarginRight) != 0) EmitProperty(ledger, "margin-right", FormatPx(v.Margin.Right), v.Margin.Right == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.MarginBottom) != 0) EmitProperty(ledger, "margin-bottom", FormatPx(v.Margin.Bottom), v.Margin.Bottom == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.MarginLeft) != 0) EmitProperty(ledger, "margin-left", FormatPx(v.Margin.Left), v.Margin.Left == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.InsetTop) != 0) EmitProperty(ledger, "inset-top", FormatPx(v.Inset.Top), v.Inset.Top == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.InsetRight) != 0) EmitProperty(ledger, "inset-right", FormatPx(v.Inset.Right), v.Inset.Right == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.InsetBottom) != 0) EmitProperty(ledger, "inset-bottom", FormatPx(v.Inset.Bottom), v.Inset.Bottom == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.InsetLeft) != 0) EmitProperty(ledger, "inset-left", FormatPx(v.Inset.Left), v.Inset.Left == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.FlexGrow) != 0) EmitProperty(ledger, "flex-grow", FormatFloat(v.FlexGrow), v.FlexGrow == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.FlexShrink) != 0) EmitProperty(ledger, "flex-shrink", FormatFloat(v.FlexShrink), v.FlexShrink == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.FlexBasis) != 0) EmitProperty(ledger, "flex-basis", FormatDimension(v.FlexBasis), v.FlexBasis.Unit == DimensionUnit.Auto, isStripped, in meta);
        if ((m & StyleOverrideMask.GapRow) != 0) EmitProperty(ledger, "row-gap", FormatPx(v.GapRow), v.GapRow == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.GapColumn) != 0) EmitProperty(ledger, "column-gap", FormatPx(v.GapColumn), v.GapColumn == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.RadiusTopLeft) != 0) EmitProperty(ledger, "border-top-left-radius", FormatPx(v.BorderRadius.TopLeft), v.BorderRadius.TopLeft == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.RadiusTopRight) != 0) EmitProperty(ledger, "border-top-right-radius", FormatPx(v.BorderRadius.TopRight), v.BorderRadius.TopRight == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.RadiusBottomRight) != 0) EmitProperty(ledger, "border-bottom-right-radius", FormatPx(v.BorderRadius.BottomRight), v.BorderRadius.BottomRight == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.RadiusBottomLeft) != 0) EmitProperty(ledger, "border-bottom-left-radius", FormatPx(v.BorderRadius.BottomLeft), v.BorderRadius.BottomLeft == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.BorderWidth) != 0) EmitProperty(ledger, "border-width", FormatPx(v.BorderWidth), v.BorderWidth == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.FontSize) != 0) EmitProperty(ledger, "font-size", FormatPx(v.FontSize), false, isStripped, in meta);
        if ((m & StyleOverrideMask.LineHeight) != 0) EmitProperty(ledger, "line-height", FormatPx(v.LineHeight), v.LineHeight == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.Background) != 0) EmitProperty(ledger, "background", FormatColorToken(v.Background, in palette), !v.Background.IsVisible, isStripped, in meta);
        if ((m & StyleOverrideMask.BorderColor) != 0) EmitProperty(ledger, "border-color", FormatColorToken(v.BorderColor, in palette), !v.BorderColor.IsVisible, isStripped, in meta);
        if ((m & StyleOverrideMask.TextColor) != 0) EmitProperty(ledger, "text-color", FormatColorToken(v.TextColor, in palette), !v.TextColor.IsVisible, isStripped, in meta);

        if ((m & StyleOverrideMask.ImageFit) != 0) EmitProperty(ledger, "object-fit", FormatImageFit(v.ImageFit), false, isStripped, in meta);
        if ((m & StyleOverrideMask.TextNoWrap) != 0) EmitProperty(ledger, "text-nowrap", (v.Flags & StyleFlags.TextNoWrap) != 0 ? "nowrap" : "normal", (v.Flags & StyleFlags.TextNoWrap) == 0, isStripped, in meta);
        if ((m & StyleOverrideMask.TextEllipsis) != 0) EmitProperty(ledger, "text-ellipsis", (v.Flags & StyleFlags.TextEllipsis) != 0 ? "ellipsis" : "clip", (v.Flags & StyleFlags.TextEllipsis) == 0, isStripped, in meta);
        if ((m & StyleOverrideMask.DisplayNone) != 0) EmitProperty(ledger, "display", v.IsDisplayNone ? "none" : "flex", false, isStripped, in meta);
        if ((m & StyleOverrideMask.Opacity) != 0) EmitProperty(ledger, "opacity", FormatFloat(patch.VisualEffect.Opacity), false, isStripped, in meta);
        if ((m & StyleOverrideMask.TranslateX) != 0) EmitProperty(ledger, "translate-x", FormatPx(patch.VisualEffect.TranslateX), patch.VisualEffect.TranslateX == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.TranslateY) != 0) EmitProperty(ledger, "translate-y", FormatPx(patch.VisualEffect.TranslateY), patch.VisualEffect.TranslateY == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.ScaleX) != 0) EmitProperty(ledger, "scale-x", FormatFloat(patch.VisualEffect.ScaleX), false, isStripped, in meta);
        if ((m & StyleOverrideMask.ScaleY) != 0) EmitProperty(ledger, "scale-y", FormatFloat(patch.VisualEffect.ScaleY), false, isStripped, in meta);
        if ((m & StyleOverrideMask.TransformOrigin) != 0) EmitProperty(ledger, "transform-origin", FormatTransformOrigin(patch.VisualEffect.OriginX, patch.VisualEffect.OriginY), false, isStripped, in meta);
        if ((m & StyleOverrideMask.Rotation) != 0) EmitProperty(ledger, "rotate", FormatRotation(patch.VisualEffect.RotationRadians), patch.VisualEffect.RotationRadians == 0f, isStripped, in meta);
        if ((m & StyleOverrideMask.GridLayout) != 0)
        {
            ref readonly Style gridSrc = ref (isStripped ? ref v : ref afterAcc.Values);
            EmitProperty(ledger, "grid-template-columns", FormatGridLayout(in gridSrc), !gridSrc.IsGrid, isStripped, in meta);
        }
        if ((m & StyleOverrideMask.GridColSpan) != 0) EmitProperty(ledger, "grid-column", FormatGridSpan(v.GridColSpan), v.GridColSpan == 0, isStripped, in meta);
        if ((m & StyleOverrideMask.GridRowSpan) != 0) EmitProperty(ledger, "grid-row", FormatGridSpan(v.GridRowSpan), v.GridRowSpan == 0, isStripped, in meta);
        if ((m & StyleOverrideMask.Gradient) != 0) EmitProperty(ledger, "background-gradient", patch.GradientCleared ? "none (cleared)" : FormatGradient(in patch.Gradient, in palette), patch.GradientCleared, isStripped, in meta);
    }

    private static void RecordNodeExtChannel(PropertyLedger ledger, in NodeExtPatch ext, in StepMetadata meta, bool isStripped)
    {
        NodeExtPatchMask em = ext.Mask;
        if ((em & NodeExtPatchMask.FontFamilyId) != 0) EmitProperty(ledger, "font-family", $"family#{ext.FontFamilyId}", ext.FontFamilyId == 0, isStripped, in meta);
        if ((em & NodeExtPatchMask.Italic) != 0) EmitProperty(ledger, "font-style", (ext.Flags & NodeExtFlags.Italic) != 0 ? "italic" : "normal", (ext.Flags & NodeExtFlags.Italic) == 0, isStripped, in meta);
        if ((em & NodeExtPatchMask.TabularNums) != 0) EmitProperty(ledger, "font-variant-numeric", (ext.Flags & NodeExtFlags.TabularNums) != 0 ? "tabular-nums" : "normal", (ext.Flags & NodeExtFlags.TabularNums) == 0, isStripped, in meta);
        if ((em & NodeExtPatchMask.IgnoreTextScale) != 0) EmitProperty(ledger, "ignore-text-scale", (ext.Flags & NodeExtFlags.IgnoreTextScale) != 0 ? "true" : "false", false, isStripped, in meta);
        if ((em & NodeExtPatchMask.TextOverflow) != 0) EmitProperty(ledger, "text-overflow", FormatTextOverflow((TextOverflow)(((ushort)ext.Flags & (ushort)NodeExtFlags.TextOverflowMask) >> 5)), false, isStripped, in meta);
        if ((em & NodeExtPatchMask.Underline) != 0) EmitProperty(ledger, "text-decoration-underline", (ext.Flags & NodeExtFlags.Underline) != 0 ? "underline" : "none", (ext.Flags & NodeExtFlags.Underline) == 0, isStripped, in meta);
        if ((em & NodeExtPatchMask.Strikethrough) != 0) EmitProperty(ledger, "text-decoration-line-through", (ext.Flags & NodeExtFlags.Strikethrough) != 0 ? "line-through" : "none", (ext.Flags & NodeExtFlags.Strikethrough) == 0, isStripped, in meta);
        if ((em & NodeExtPatchMask.LetterSpacingPx) != 0) EmitProperty(ledger, "letter-spacing", FormatPx(ext.LetterSpacingPx), ext.LetterSpacingPx == 0f, isStripped, in meta);
        if ((em & NodeExtPatchMask.CursorStyle) != 0) EmitProperty(ledger, "cursor", FormatCursorStyle((CursorStyle)(((ushort)ext.Flags & (ushort)NodeExtFlags.CursorStyleMask) >> 12)), false, isStripped, in meta);
    }

    private static void RecordNodeEffectChannel(
        PropertyLedger ledger,
        in StyleOverride beforeAcc,
        in StyleOverride patch,
        in StyleOverride afterAcc,
        in StepMetadata meta,
        in ThemePalette palette,
        bool isStripped)
    {
        NodeEffectPatchMask fxm = patch.Effects.Mask;
        if ((fxm & (NodeEffectPatchMask.BackdropBlur | NodeEffectPatchMask.BackdropSaturation | NodeEffectPatchMask.BackdropFallbackColor | NodeEffectPatchMask.BackdropFallbackSolid | NodeEffectPatchMask.ClearBackdrop)) != 0)
        {
            bool cleared = (fxm & NodeEffectPatchMask.ClearBackdrop) != 0 && (fxm & NodeEffectPatchMask.BackdropBlur) == 0;
            EmitProperty(ledger, "backdrop-blur", cleared ? "none (cleared)" : FormatBackdropBlur(in afterAcc.Effects, in palette), cleared, isStripped, in meta);
        }

        if ((fxm & (NodeEffectPatchMask.ForegroundBlur | NodeEffectPatchMask.ClearForegroundBlur)) != 0)
        {
            bool cleared = (fxm & NodeEffectPatchMask.ClearForegroundBlur) != 0 && (fxm & NodeEffectPatchMask.ForegroundBlur) == 0;
            EmitProperty(ledger, "blur", cleared ? "none (cleared)" : FormatPx(patch.Effects.ForegroundBlurPx), cleared, isStripped, in meta);
        }

        if ((fxm & (NodeEffectPatchMask.RingShadow | NodeEffectPatchMask.RingColor | NodeEffectPatchMask.RingColorFallback)) != 0)
        {
            bool activeAfter = (afterAcc.Effects.Mask & NodeEffectPatchMask.RingShadow) != 0 && afterAcc.Effects.RingShadow.SpreadPx > 0f;
            bool isFallbackOrTintNoOp = !isStripped &&
                (fxm & NodeEffectPatchMask.RingShadow) == 0 &&
                (!activeAfter || afterAcc.Effects.RingShadow.Equals(beforeAcc.Effects.RingShadow));
            if (isFallbackOrTintNoOp)
            {
                EmitIgnoredFallback(ledger, "ring", FormatColorToken(patch.Effects.RingShadow.Color, in palette), "Ring color tint or fallback did not modify active ring", in meta);
            }
            else
            {
                bool cleared = (fxm & NodeEffectPatchMask.RingShadow) != 0 && afterAcc.Effects.RingShadow.SpreadPx <= 0f;
                EmitProperty(ledger, "ring", cleared ? "none (cleared)" : FormatRing(in afterAcc.Effects.RingShadow, in palette), cleared, isStripped, in meta);
            }
        }
    }

    private static void RecordNodeLayoutChannel(PropertyLedger ledger, in NodeLayoutPatch lp, in StepMetadata meta, bool isStripped)
    {
        NodeLayoutPatchMask lm = lp.Mask;
        if ((lm & NodeLayoutPatchMask.TextDirection) != 0) EmitProperty(ledger, "direction", FormatTextDirection(lp.Direction), false, isStripped, in meta);
        if ((lm & NodeLayoutPatchMask.BorderTop) != 0) EmitProperty(ledger, "border-top-width", FormatPx(NodeLayoutExt.DecodePx16(lp.BorderTopPx16)), lp.BorderTopPx16 == 0, isStripped, in meta);
        if ((lm & NodeLayoutPatchMask.BorderRight) != 0) EmitProperty(ledger, "border-right-width", FormatPx(NodeLayoutExt.DecodePx16(lp.BorderRightPx16)), lp.BorderRightPx16 == 0, isStripped, in meta);
        if ((lm & NodeLayoutPatchMask.BorderBottom) != 0) EmitProperty(ledger, "border-bottom-width", FormatPx(NodeLayoutExt.DecodePx16(lp.BorderBottomPx16)), lp.BorderBottomPx16 == 0, isStripped, in meta);
        if ((lm & NodeLayoutPatchMask.BorderLeft) != 0) EmitProperty(ledger, "border-left-width", FormatPx(NodeLayoutExt.DecodePx16(lp.BorderLeftPx16)), lp.BorderLeftPx16 == 0, isStripped, in meta);
    }

    private static void RecordCombinedShadowChannel(
        PropertyLedger ledger,
        in StyleOverride beforeAcc,
        in StyleOverride patch,
        in StyleOverride afterAcc,
        in StepMetadata meta,
        in ThemePalette palette,
        bool isStripped)
    {
        const StyleOverrideMask shadowGeomMask =
            StyleOverrideMask.ShadowOffsetX | StyleOverrideMask.ShadowOffsetY | StyleOverrideMask.ShadowBlur | StyleOverrideMask.ShadowSpread;
        StyleOverrideMask m = patch.Mask;
        bool hasInlineShadow = (m & (shadowGeomMask | StyleOverrideMask.ShadowColor)) != 0;
        bool hasExtraShadow = patch.HasEffects &&
            (patch.Effects.Mask & (NodeEffectPatchMask.ExtraShadows | NodeEffectPatchMask.ClearExtraShadows)) != 0;
        if (!hasInlineShadow && !hasExtraShadow)
        {
            return;
        }

        bool onlyShadowColor = !hasExtraShadow && (m & shadowGeomMask) == 0 && (m & StyleOverrideMask.ShadowColor) != 0;
        if (!isStripped &&
            onlyShadowColor &&
            (beforeAcc.Mask & StyleOverrideMask.ShadowColor) != 0 &&
            beforeAcc.Values.ShadowColor.IsVisible &&
            afterAcc.Values.ShadowColor.Equals(beforeAcc.Values.ShadowColor) &&
            IsShadowColorFallbackViaMergeProbe(in patch))
        {
            EmitIgnoredFallback(ledger, "shadow", FormatColorToken(patch.Values.ShadowColor, in palette), "Implicit fallback shadow color preserved existing visible shadow color", in meta);
            return;
        }

        StyleOverride src = isStripped ? patch : afterAcc;
        bool hasActiveInline = src.Values.ShadowBlur > 0f || src.Values.ShadowColor.IsVisible;
        bool hasActiveExtra = src.HasEffects &&
            (src.Effects.Mask & NodeEffectPatchMask.ExtraShadows) != 0 &&
            src.Effects.ExtraShadowCount > 0;
        bool inlineCleared = hasInlineShadow && (m & StyleOverrideMask.ShadowBlur) != 0 && patch.Values.ShadowBlur <= 0f && !patch.Values.ShadowColor.IsVisible;
        bool extraCleared = hasExtraShadow &&
            (patch.Effects.Mask & NodeEffectPatchMask.ClearExtraShadows) != 0 &&
            (patch.Effects.Mask & NodeEffectPatchMask.ExtraShadows) == 0;

        if (!hasActiveInline && !hasActiveExtra && (inlineCleared || extraCleared))
        {
            EmitProperty(ledger, "shadow", "none (cleared)", isExplicitClear: true, isStripped, in meta);
            return;
        }

        string formatted;
        if (hasActiveInline && hasActiveExtra)
        {
            formatted = $"{FormatOuterShadow(in src.Values, in patch.Values, cleared: false, in palette)} (+{src.Effects.ExtraShadowCount} extra)";
        }
        else if (hasActiveInline)
        {
            formatted = FormatOuterShadow(in src.Values, in patch.Values, cleared: false, in palette);
        }
        else if (hasActiveExtra)
        {
            formatted = $"multi-shadow({src.Effects.ExtraShadowCount} extra)";
        }
        else
        {
            formatted = FormatOuterShadow(in src.Values, in patch.Values, cleared: inlineCleared, in palette);
        }

        EmitProperty(ledger, "shadow", formatted, isExplicitClear: false, isStripped, in meta);
    }

    private static void RecordCombinedAspectRatioChannel(
        PropertyLedger ledger,
        in StyleOverride patch,
        in StyleOverride afterAcc,
        in StepMetadata meta,
        bool isStripped)
    {
        bool hasPreset = (patch.Mask & StyleOverrideMask.AspectRatio) != 0;
        bool hasCustom = patch.HasNodeExt && (patch.NodeExt.Mask & NodeExtPatchMask.CustomAspectRatio) != 0;
        if (!hasPreset && !hasCustom)
        {
            return;
        }

        StyleOverride src = isStripped ? patch : afterAcc;
        float custom = src.HasNodeExt && (src.NodeExt.Mask & NodeExtPatchMask.CustomAspectRatio) != 0
            ? src.NodeExt.CustomAspectRatio
            : 0f;
        if (custom > 0f)
        {
            EmitProperty(ledger, "aspect-ratio", FormatFloat(custom), isExplicitClear: false, isStripped, in meta);
            return;
        }

        AspectRatioPreset preset = (src.Mask & StyleOverrideMask.AspectRatio) != 0
            ? src.Values.AspectRatio
            : AspectRatioPreset.None;
        EmitProperty(ledger, "aspect-ratio", FormatAspectRatioPreset(preset), preset == AspectRatioPreset.None, isStripped, in meta);
    }

    private static void RecordCombinedTextAlignChannel(
        PropertyLedger ledger,
        in StyleOverride patch,
        in StyleOverride afterAcc,
        in StepMetadata meta,
        bool isStripped)
    {
        bool hasAlign = patch.HasNodeExt && (patch.NodeExt.Mask & NodeExtPatchMask.TextAlign) != 0;
        bool hasPhysical = patch.HasLayoutPatch && (patch.LayoutPatch.Mask & NodeLayoutPatchMask.TextAlignPhysical) != 0;
        if (!hasAlign && !hasPhysical)
        {
            return;
        }

        StyleOverride src = isStripped ? patch : afterAcc;
        bool srcHasAlign = src.HasNodeExt && (src.NodeExt.Mask & NodeExtPatchMask.TextAlign) != 0;
        bool srcHasPhysical = src.HasLayoutPatch && (src.LayoutPatch.Mask & NodeLayoutPatchMask.TextAlignPhysical) != 0;
        string formatted;
        if (srcHasAlign)
        {
            string alignText = FormatTextAlign((TextAlign)(((ushort)src.NodeExt.Flags & (ushort)NodeExtFlags.TextAlignMask) >> 3));
            formatted = srcHasPhysical
                ? $"{alignText} ({(src.LayoutPatch.IsTextAlignPhysical ? "physical" : "logical")})"
                : alignText;
        }
        else
        {
            formatted = src.LayoutPatch.IsTextAlignPhysical ? "physical" : "logical";
        }

        EmitProperty(ledger, "text-align", formatted, isExplicitClear: false, isStripped, in meta);
    }

    private static void RecordNodeFxChannel(
        PropertyLedger ledger,
        in StyleOverride beforeAcc,
        in StyleOverride patch,
        in StyleOverride afterAcc,
        in StepMetadata meta,
        in ThemePalette palette,
        bool isStripped)
    {
        NodeFxPatchMask tfx = patch.FxPatch.Mask;
        if ((tfx & (NodeFxPatchMask.BackdropGlass | NodeFxPatchMask.ClearBackdropGlass)) != 0)
        {
            bool cleared = (tfx & NodeFxPatchMask.ClearBackdropGlass) != 0 && (tfx & NodeFxPatchMask.BackdropGlass) == 0;
            EmitProperty(ledger, "backdrop-glass", cleared ? "none (cleared)" : FormatBackdropGlass(in afterAcc.FxPatch), cleared, isStripped, in meta);
        }

        if ((tfx & (NodeFxPatchMask.InnerShadow | NodeFxPatchMask.ClearInnerShadow | NodeFxPatchMask.InnerShadowColor | NodeFxPatchMask.InnerShadowColorFallback)) != 0)
        {
            bool tintOnly = (tfx & (NodeFxPatchMask.InnerShadow | NodeFxPatchMask.ClearInnerShadow)) == 0;
            bool activeAfter = (afterAcc.FxPatch.Mask & NodeFxPatchMask.InnerShadow) != 0;
            if (!isStripped && tintOnly && (!activeAfter || afterAcc.FxPatch.InnerShadow.Equals(beforeAcc.FxPatch.InnerShadow)))
            {
                EmitIgnoredFallback(ledger, "inner-shadow", FormatColorToken(patch.FxPatch.InnerShadow.Color, in palette), "Inner-shadow color tint or fallback did not modify an active inner shadow", in meta);
            }
            else
            {
                bool cleared = (tfx & NodeFxPatchMask.ClearInnerShadow) != 0 && (tfx & NodeFxPatchMask.InnerShadow) == 0;
                EmitProperty(ledger, "inner-shadow", cleared ? "none (cleared)" : FormatInnerShadow(in afterAcc.FxPatch.InnerShadow, in palette), cleared, isStripped, in meta);
            }
        }

        if ((tfx & (NodeFxPatchMask.Dither | NodeFxPatchMask.ClearDither)) != 0)
        {
            bool cleared = (tfx & NodeFxPatchMask.ClearDither) != 0 && (tfx & NodeFxPatchMask.Dither) == 0;
            EmitProperty(ledger, "dither", cleared ? "none (cleared)" : "ign-8bit", cleared, isStripped, in meta);
        }

        if ((tfx & (NodeFxPatchMask.Grain | NodeFxPatchMask.ClearGrain)) != 0)
        {
            bool cleared = (tfx & NodeFxPatchMask.ClearGrain) != 0 && (tfx & NodeFxPatchMask.Grain) == 0;
            EmitProperty(ledger, "grain", cleared ? "none (cleared)" : $"grain({FormatFloat(afterAcc.FxPatch.GrainIntensity)})", cleared, isStripped, in meta);
        }

        if ((tfx & (NodeFxPatchMask.Shimmer | NodeFxPatchMask.ClearShimmer | NodeFxPatchMask.ShimmerColor | NodeFxPatchMask.ShimmerColorFallback)) != 0)
        {
            bool tintOnly = (tfx & (NodeFxPatchMask.Shimmer | NodeFxPatchMask.ClearShimmer)) == 0;
            bool activeAfter = (afterAcc.FxPatch.Mask & NodeFxPatchMask.Shimmer) != 0;
            if (!isStripped && tintOnly && (!activeAfter || afterAcc.FxPatch.ShimmerColor.Equals(beforeAcc.FxPatch.ShimmerColor)))
            {
                EmitIgnoredFallback(ledger, "shimmer", FormatColorToken(patch.FxPatch.ShimmerColor, in palette), "Shimmer color tint or fallback did not modify an active shimmer", in meta);
            }
            else
            {
                bool cleared = (tfx & NodeFxPatchMask.ClearShimmer) != 0 && (tfx & NodeFxPatchMask.Shimmer) == 0;
                EmitProperty(ledger, "shimmer", cleared ? "none (cleared)" : FormatShimmer(in afterAcc.FxPatch, in palette), cleared, isStripped, in meta);
            }
        }

        if ((tfx & (NodeFxPatchMask.RingGlow | NodeFxPatchMask.ClearRingGlow | NodeFxPatchMask.RingGlowColor | NodeFxPatchMask.RingGlowColorFallback)) != 0)
        {
            bool tintOnly = (tfx & (NodeFxPatchMask.RingGlow | NodeFxPatchMask.ClearRingGlow)) == 0;
            bool activeAfter = (afterAcc.FxPatch.Mask & NodeFxPatchMask.RingGlow) != 0;
            if (!isStripped && tintOnly && (!activeAfter || afterAcc.FxPatch.RingGlowColor.Equals(beforeAcc.FxPatch.RingGlowColor)))
            {
                EmitIgnoredFallback(ledger, "ring-glow", FormatColorToken(patch.FxPatch.RingGlowColor, in palette), "Ring-glow color tint or fallback did not modify an active ring glow", in meta);
            }
            else
            {
                bool cleared = (tfx & NodeFxPatchMask.ClearRingGlow) != 0 && (tfx & NodeFxPatchMask.RingGlow) == 0;
                EmitProperty(ledger, "ring-glow", cleared ? "none (cleared)" : FormatRingGlow(in afterAcc.FxPatch, in palette), cleared, isStripped, in meta);
            }
        }
    }

    private static void EmitProperty(
        PropertyLedger ledger,
        string propertyName,
        string formattedValue,
        bool isExplicitClear,
        bool isStripped,
        in StepMetadata meta)
    {
        if (isStripped)
        {
            DiagnosticsStyleDeclaration stripped = meta.CreateDeclaration(
                ledger.NextOrder(),
                formattedValue,
                isExplicitClear,
                StyleDeclarationStatus.StrippedByUnstyled,
                StrippedByUnstyledReason);
            ledger.AddDiscarded(propertyName, stripped);
            return;
        }

        DiagnosticsStyleDeclaration decl = meta.CreateDeclaration(
            ledger.NextOrder(),
            formattedValue,
            isExplicitClear,
            StyleDeclarationStatus.Applied);
        ledger.ApplyWinner(propertyName, decl);
    }

    private static void EmitIgnoredFallback(
        PropertyLedger ledger,
        string propertyName,
        string formattedValue,
        string reason,
        in StepMetadata meta)
    {
        DiagnosticsStyleDeclaration ignored = meta.CreateDeclaration(
            ledger.NextOrder(),
            formattedValue,
            isExplicitClear: false,
            StyleDeclarationStatus.IgnoredFallback,
            reason);
        ledger.AddDiscarded(propertyName, ignored);
    }

    /// <summary>
    /// Detects internal <c>ShadowColorIsFallback</c> strictly via public <see cref="StyleOverride.Merge"/>
    /// by merging <paramref name="step"/> onto two distinct visible sentinel shadow colors.
    /// </summary>
    private static bool IsShadowColorFallbackViaMergeProbe(in StyleOverride step)
    {
        Style baseStyleA = Style.Default with { ShadowColor = ShadowProbeSentinelA };
        Style baseStyleB = Style.Default with { ShadowColor = ShadowProbeSentinelB };
        var probeA = new StyleOverride(in baseStyleA, StyleOverrideMask.ShadowColor);
        var probeB = new StyleOverride(in baseStyleB, StyleOverrideMask.ShadowColor);
        StyleOverride mergedA = StyleOverride.Merge(in probeA, in step);
        StyleOverride mergedB = StyleOverride.Merge(in probeB, in step);
        return mergedA.Values.ShadowColor.Equals(ShadowProbeSentinelA) &&
               mergedB.Values.ShadowColor.Equals(ShadowProbeSentinelB);
    }
}
