using System.Globalization;
using Ravia.Controls;

namespace Ravia.A2Ui;

public sealed partial class A2UiSurface
{
    private void RenderButton(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiSurfaceState state,
        A2UiComponentRecord record,
        A2UiButtonProps props,
        A2UiSlotEntry slotEntry,
        ulong slotKey,
        string? scopePrefix,
        uint scopeStableHash,
        int renderDepth,
        scoped Span<ulong> visitedBits,
        uint stableKey,
        int modalTriggerSlot,
        ulong modalTriggerSlotKey)
    {
        bool disabled = !slotEntry.CachedChecksValid;
        bool isPrimary = string.Equals(props.Variant, "primary", StringComparison.OrdinalIgnoreCase);
        bool isBorderless = string.Equals(props.Variant, "borderless", StringComparison.OrdinalIgnoreCase);

        Style btnStyle = FrameBuilder.ButtonDefaultStyle with
        {
            MinWidth = Dimension.Px(44f),
            MinHeight = Dimension.Px(44f),
            Padding = new Edges(10f, 16f, 10f, 16f),
            BorderRadius = Corners.All(8f),
            BorderWidth = isBorderless ? 0f : isPrimary ? 1.5f : 1f,
            BorderColor = ColorToken.FromTheme(isPrimary ? ThemeColorId.Accent : ThemeColorId.BorderSubtle),
            Background = isPrimary
                ? ColorToken.FromTheme(ThemeColorId.AccentMuted)
                : isBorderless
                    ? ColorToken.Transparent
                    : ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            Flags = StyleFlags.RoleButton,
        };
        ApplyWeight(ref btnStyle, record.Weight);

        if (disabled)
        {
            var dimFx = new VisualEffect(0f, 0f, 1f, 1f, 0.55f);
            b.AttachVisualEffect(ref btnStyle, in dimFx);
        }

        InteractionFlags flags = disabled
            ? InteractionFlags.None
            : InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple;

        uint btnIdx = b.OpenButton(
            in btnStyle,
            selfId.Value,
            stableKey,
            flags,
            disabled ? ElementNode.NoEventSlot : ButtonEventSlot);
        AccessibilityStates btnStates = disabled ? AccessibilityStates.Disabled : AccessibilityStates.None;
        if (modalTriggerSlot >= 0 &&
            _slotCache.TryGet(modalTriggerSlotKey, out A2UiSlotEntry? modalTriggerEntry) &&
            modalTriggerEntry is not null)
        {
            btnStates |= modalTriggerEntry.IsModalOpen ? AccessibilityStates.Expanded : AccessibilityStates.Collapsed;
        }

        ApplyCommonNodeMetadata(ref b, btnIdx, selfId, stableKey, record, slotEntry, extraStates: btnStates);

        if (!disabled)
        {
            b.BindKeyedEvent(
                selfId,
                stableKey,
                ButtonEventSlot,
                UiEventKind.Click,
                new A2UiDispatchKey(slotKey, record.SlotIndex, 0, modalTriggerSlot, modalTriggerSlotKey),
                s_onButtonClick);
        }

        if (!string.IsNullOrEmpty(props.ChildId) && state.TryGetComponentSlot(props.ChildId, out int childSlot))
        {
            RenderComponentBySlot(ref b, selfId, state, childSlot, scopePrefix, scopeStableHash, renderDepth + 1, visitedBits, -1, 0UL);
        }

        b.CloseButton();
    }

    private void RenderTextField(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiSurfaceState state,
        A2UiComponentRecord record,
        A2UiTextFieldProps props,
        A2UiSlotEntry slotEntry,
        ulong slotKey,
        bool cacheDirty,
        string? scopePrefix,
        uint stableKey)
    {
        bool externalSync = false;
        if (cacheDirty)
        {
            var evalCtx = CreateEvalContext(state, scopePrefix, A2UiInvocationOrigin.PassiveExpression);
            string label = EvaluateToString(in props.Label, in evalCtx);
            slotEntry.CachedLabelString = label;
            A2UiSlotEntry.WriteUtf8(label, ref slotEntry.CachedLabelUtf8, ref slotEntry.CachedLabelUtf8Length);

            string placeholder = EvaluateToString(in props.Placeholder, in evalCtx);
            slotEntry.CachedPlaceholderString = placeholder;
            A2UiSlotEntry.WriteUtf8(placeholder, ref slotEntry.CachedPlaceholderUtf8, ref slotEntry.CachedPlaceholderUtf8Length);

            string value = EvaluateToString(in props.Value, in evalCtx);
            bool isSelfWrite = slotEntry.HasSyncedOnce && slotEntry.LastSyncedDataVersion == state.Version;
            if (!slotEntry.HasSyncedOnce || (!isSelfWrite && !string.Equals(slotEntry.CachedPrimaryString, value, StringComparison.Ordinal)))
            {
                slotEntry.CachedPrimaryString = value;
                slotEntry.CachedTextAreaValue = value;
                A2UiSlotEntry.WriteUtf8(value, ref slotEntry.CachedPrimaryUtf8, ref slotEntry.CachedPrimaryUtf8Length);
                externalSync = true;
                slotEntry.HasSyncedOnce = true;
                slotEntry.LastSyncedDataVersion = state.Version;
            }
        }

        Style outerStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 4f,
        };
        ApplyWeight(ref outerStyle, record.Weight);

        _ = b.OpenCol(in outerStyle);

        if (slotEntry.CachedLabelUtf8Length > 0)
        {
            Style lblStyle = global::Ravia.Style.Default with
            {
                FontSize = 13f,
                FontWeight = 500,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            };
            _ = b.Text(in lblStyle, slotEntry.LabelUtf8Span);
        }

        bool isLongText = string.Equals(props.Variant, "longText", StringComparison.OrdinalIgnoreCase);
        bool isObscured = string.Equals(props.Variant, "obscured", StringComparison.OrdinalIgnoreCase);
        bool isNumber = string.Equals(props.Variant, "number", StringComparison.OrdinalIgnoreCase);

        Style inputStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            MinHeight = Dimension.Px(isLongText ? 88f : 44f),
            Padding = new Edges(10f, 12f, 10f, 12f),
            BorderRadius = Corners.All(8f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(slotEntry.CachedChecksValid ? ThemeColorId.BorderSubtle : ThemeColorId.Danger),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            FontSize = 14f,
        };

        uint inputIdx;
        if (isLongText)
        {
            inputIdx = b.TextArea(
                in inputStyle,
                value: slotEntry.CachedTextAreaValue,
                hasControlledValue: externalSync,
                placeholderUtf8: slotEntry.PlaceholderUtf8Span,
                rows: 4,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: stableKey,
                eventSlotId: TextAreaEventSlot);
            b.BindKeyedEvent(selfId, stableKey, TextAreaEventSlot, UiEventKind.Input, new A2UiDispatchKey(slotKey, record.SlotIndex), s_onTextAreaChanged);
        }
        else
        {
            AutofillContentType autofill = isObscured ? AutofillContentType.Password : AutofillContentType.None;
            inputIdx = b.TextInputUtf8Sync(
                in inputStyle,
                syncUtf8: slotEntry.PrimaryUtf8Span,
                applySyncUtf8: externalSync,
                placeholderUtf8: slotEntry.PlaceholderUtf8Span,
                isPassword: isObscured,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: stableKey,
                eventSlotId: TextFieldEventSlot,
                autofill: autofill);
            b.BindKeyedEvent(selfId, stableKey, TextFieldEventSlot, UiEventKind.Input, new A2UiDispatchKey(slotKey, record.SlotIndex, isNumber ? 1 : 0), s_onTextFieldChanged);
        }

        ApplyCommonNodeMetadata(
            ref b,
            inputIdx,
            selfId,
            stableKey,
            record,
            slotEntry,
            extraStates: slotEntry.CachedChecksValid ? AccessibilityStates.None : AccessibilityStates.Invalid,
            fallbackLabel: slotEntry.CachedLabelString);
        EmitCheckErrorIfInvalid(ref b, selfId, stableKey, slotEntry);
        b.CloseCol();
    }

    private void RenderCheckBox(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiSurfaceState state,
        A2UiComponentRecord record,
        A2UiCheckBoxProps props,
        A2UiSlotEntry slotEntry,
        ulong slotKey,
        bool cacheDirty,
        string? scopePrefix,
        uint stableKey)
    {
        if (cacheDirty)
        {
            var evalCtx = CreateEvalContext(state, scopePrefix, A2UiInvocationOrigin.PassiveExpression);
            slotEntry.CachedLabelString = EvaluateToString(in props.Label, in evalCtx);
            A2UiFunctionResult valRes = A2UiExpressionEvaluator.Evaluate(in props.Value, in evalCtx);
            slotEntry.CachedBoolValue = !valRes.HasError && valRes.ToBoolean(state.DataModel);
        }

        bool isChecked = slotEntry.CachedBoolValue;

        Style colStyle = global::Ravia.Style.Default with { Direction = FlexDirection.Column, GapRow = 4f };
        ApplyWeight(ref colStyle, record.Weight);
        uint colKey = unchecked(stableKey ^ 0x434F_4C00u);
        uint colIdx = b.OpenCol(in colStyle, selfId.Value, colKey);
        if (!slotEntry.CachedChecksValid)
        {
            b.SetAccessibilityRole(colIdx, selfId.Value, colKey, AccessibilityRole.Group);
            string groupLabel = !string.IsNullOrEmpty(slotEntry.CachedA11yLabel)
                ? slotEntry.CachedA11yLabel
                : (!string.IsNullOrEmpty(slotEntry.CachedLabelString) ? slotEntry.CachedLabelString : "Checkbox");
            b.SetAccessibilityLabel(colIdx, selfId.Value, colKey, groupLabel);
            b.SetAccessibilityState(colIdx, selfId.Value, colKey, AccessibilityStates.Invalid);
        }

        uint callSiteId = unchecked((uint)(record.SlotIndex + 1000));
        if (!b.TryGetChild(selfId, callSiteId, stableKey, out Checkbox? child, out ComponentId childId))
        {
            child = new Checkbox();
            childId = b.MountChild(selfId, callSiteId, stableKey, child);
        }

        RaviaCallback<bool> cb = props.Value.IsPath
            ? slotEntry.GetOrCreateRelay(0, this, record.SlotIndex, scopePrefix, props.Value.Path!, slotKey).BoolCallback
            : default;

        string? cbAriaLabel = !string.IsNullOrEmpty(slotEntry.CachedA11yLabel) ? slotEntry.CachedA11yLabel : slotEntry.CachedLabelString;
        bool changed = child.Value != isChecked ||
                       !string.Equals(child.Label, slotEntry.CachedLabelString, StringComparison.Ordinal) ||
                       !string.Equals(child.AriaLabel, cbAriaLabel, StringComparison.Ordinal) ||
                       !string.Equals(child.TestId, slotEntry.CachedTestId, StringComparison.Ordinal) ||
                       !child.ValueChanged.Equals(cb);

        if (changed)
        {
            child.Value = isChecked;
            child.Label = slotEntry.CachedLabelString;
            child.AriaLabel = cbAriaLabel;
            child.TestId = slotEntry.CachedTestId;
            child.ValueChanged = cb;
        }

        b.RenderChild(child, childId, paramsChanged: changed);
        EmitCheckErrorIfInvalid(ref b, selfId, stableKey, slotEntry);
        b.CloseCol();
    }

    private void RenderSlider(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiSurfaceState state,
        A2UiComponentRecord record,
        A2UiSliderProps props,
        A2UiSlotEntry slotEntry,
        ulong slotKey,
        bool cacheDirty,
        string? scopePrefix,
        uint stableKey)
    {
        if (cacheDirty)
        {
            var evalCtx = CreateEvalContext(state, scopePrefix, A2UiInvocationOrigin.PassiveExpression);
            string label = EvaluateToString(in props.Label, in evalCtx);
            slotEntry.CachedLabelString = label;
            A2UiSlotEntry.WriteUtf8(label, ref slotEntry.CachedLabelUtf8, ref slotEntry.CachedLabelUtf8Length);
            A2UiFunctionResult valRes = A2UiExpressionEvaluator.Evaluate(in props.Value, in evalCtx);
            slotEntry.CachedNumberValue = !valRes.HasError && valRes.Value.TryGetNumber(out double num) ? num : props.Min;
        }

        double currentVal = slotEntry.CachedNumberValue;

        // Map A2UI v1.0 `steps` interval count to Ravia.Controls.Slider.Step (double).
        double computedStep = props.Steps > 0d && props.Max > props.Min
            ? (props.Max - props.Min) / props.Steps
            : 0d;

        Style colStyle = global::Ravia.Style.Default with { Direction = FlexDirection.Column, GapRow = 4f };
        ApplyWeight(ref colStyle, record.Weight);
        uint colKey = unchecked(stableKey ^ 0x434F_4C00u);
        uint colIdx = b.OpenCol(in colStyle, selfId.Value, colKey);
        if (!slotEntry.CachedChecksValid)
        {
            b.SetAccessibilityRole(colIdx, selfId.Value, colKey, AccessibilityRole.Group);
            string groupLabel = !string.IsNullOrEmpty(slotEntry.CachedA11yLabel)
                ? slotEntry.CachedA11yLabel
                : (!string.IsNullOrEmpty(slotEntry.CachedLabelString) ? slotEntry.CachedLabelString : "Slider");
            b.SetAccessibilityLabel(colIdx, selfId.Value, colKey, groupLabel);
            b.SetAccessibilityState(colIdx, selfId.Value, colKey, AccessibilityStates.Invalid);
        }

        if (slotEntry.CachedLabelUtf8Length > 0)
        {
            Style lblStyle = global::Ravia.Style.Default with
            {
                FontSize = 13f,
                FontWeight = 500,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            };
            _ = b.Text(in lblStyle, slotEntry.LabelUtf8Span);
        }

        uint callSiteId = unchecked((uint)(record.SlotIndex + 2000));
        if (!b.TryGetChild(selfId, callSiteId, stableKey, out Slider? child, out ComponentId childId))
        {
            child = new Slider();
            childId = b.MountChild(selfId, callSiteId, stableKey, child);
        }

        RaviaCallback<double> cb = props.Value.IsPath
            ? slotEntry.GetOrCreateRelay(0, this, record.SlotIndex, scopePrefix, props.Value.Path!, slotKey).DoubleCallback
            : default;

        bool changed = BitConverter.DoubleToInt64Bits(child.Value) != BitConverter.DoubleToInt64Bits(currentVal) ||
                       BitConverter.DoubleToInt64Bits(child.Min) != BitConverter.DoubleToInt64Bits(props.Min) ||
                       BitConverter.DoubleToInt64Bits(child.Max) != BitConverter.DoubleToInt64Bits(props.Max) ||
                       BitConverter.DoubleToInt64Bits(child.Step) != BitConverter.DoubleToInt64Bits(computedStep) ||
                       !child.ShowValueLabel ||
                       !string.Equals(child.AriaLabel, slotEntry.CachedA11yLabel ?? slotEntry.CachedLabelString, StringComparison.Ordinal) ||
                       !string.Equals(child.TestId, slotEntry.CachedTestId, StringComparison.Ordinal) ||
                       !child.ValueChanged.Equals(cb);

        if (changed)
        {
            child.Value = currentVal;
            child.Min = props.Min;
            child.Max = props.Max;
            child.Step = computedStep;
            child.ShowValueLabel = true;
            child.AriaLabel = slotEntry.CachedA11yLabel ?? slotEntry.CachedLabelString;
            child.TestId = slotEntry.CachedTestId;
            child.ValueChanged = cb;
        }

        b.RenderChild(child, childId, paramsChanged: changed);
        EmitCheckErrorIfInvalid(ref b, selfId, stableKey, slotEntry);
        b.CloseCol();
    }

    private void HandleButtonClick(in A2UiDispatchKey key, in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click) return;
        A2UiSurfaceState? state = _handle?.State;
        if (state is null || (uint)key.ComponentSlot >= (uint)state.ComponentCount)
        {
            return;
        }

        A2UiComponentRecord rec = state.GetComponentBySlot(key.ComponentSlot);
        string? scopePrefix = null;
        if (_slotCache.TryGet(key.SlotKey, out A2UiSlotEntry? entry) && entry is not null)
        {
            scopePrefix = entry.ScopePrefix;
        }

        // Re-evaluate @checks live before dispatching so data-model mutations before re-render cannot bypass validation.
        if (rec.Checks is { Length: > 0 })
        {
            var checkCtx = CreateEvalContext(state, scopePrefix, A2UiInvocationOrigin.PassiveExpression);
            if (!A2UiExpressionEvaluator.EvaluateChecks(rec.Checks, in checkCtx, out _))
            {
                return;
            }
        }

        // Open enclosing Modal if this Button is acting as its trigger.
        if (key.ModalTriggerSlot >= 0 &&
            _slotCache.TryGet(key.ModalTriggerSlotKey, out A2UiSlotEntry? modalEntry) &&
            modalEntry is not null)
        {
            modalEntry.IsModalOpen = true;
            StateHasChanged();
        }

        if (rec.Props is A2UiButtonProps btnProps && btnProps.Action is not null)
        {
            ExecuteAction(state, rec, btnProps.Action, scopePrefix);
        }
    }

    private void HandleTextFieldChanged(in A2UiDispatchKey key, in UiEvent e)
    {
        if (e.Kind != UiEventKind.Input) return;
        A2UiSurfaceState? state = _handle?.State;
        if (state is null || (uint)key.ComponentSlot >= (uint)state.ComponentCount)
        {
            return;
        }

        A2UiComponentRecord rec = state.GetComponentBySlot(key.ComponentSlot);
        if (rec.Props is not A2UiTextFieldProps tf || !tf.Value.IsPath)
        {
            return;
        }

        string text = GetInputText(in e);
        string? scopePrefix = null;
        if (_slotCache.TryGet(key.SlotKey, out A2UiSlotEntry? entry) && entry is not null)
        {
            entry.CachedPrimaryString = text;
            A2UiSlotEntry.WriteUtf8(text, ref entry.CachedPrimaryUtf8, ref entry.CachedPrimaryUtf8Length);
            scopePrefix = entry.ScopePrefix;
        }

        // For numeric variant, store number when parseable without clobbering partial edits like "-" or "12.".
        A2UiValue nextVal = key.SubIndex == 1 &&
                            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedNum) &&
                            double.IsFinite(parsedNum) &&
                            !text.EndsWith('.')
            ? A2UiValue.FromNumber(parsedNum)
            : A2UiValue.FromString(text);

        uint ver = WriteDataScalarFromUi(tf.Value.Path!, in nextVal, scopePrefix);
        if (ver != 0u && _slotCache.TryGet(key.SlotKey, out A2UiSlotEntry? syncedEntry) && syncedEntry is not null)
        {
            syncedEntry.LastSyncedDataVersion = ver;
        }
    }

    private void HandleTextAreaChanged(in A2UiDispatchKey key, in UiEvent e)
    {
        if (e.Kind != UiEventKind.Input) return;
        A2UiSurfaceState? state = _handle?.State;
        if (state is null || (uint)key.ComponentSlot >= (uint)state.ComponentCount)
        {
            return;
        }

        A2UiComponentRecord rec = state.GetComponentBySlot(key.ComponentSlot);
        if (rec.Props is not A2UiTextFieldProps tf || !tf.Value.IsPath)
        {
            return;
        }

        string text = GetInputText(in e);
        string? scopePrefix = null;
        if (_slotCache.TryGet(key.SlotKey, out A2UiSlotEntry? entry) && entry is not null)
        {
            entry.CachedPrimaryString = text;
            entry.CachedTextAreaValue = text;
            A2UiSlotEntry.WriteUtf8(text, ref entry.CachedPrimaryUtf8, ref entry.CachedPrimaryUtf8Length);
            scopePrefix = entry.ScopePrefix;
        }

        uint ver = WriteDataScalarFromUi(tf.Value.Path!, A2UiValue.FromString(text), scopePrefix);
        if (ver != 0u && _slotCache.TryGet(key.SlotKey, out A2UiSlotEntry? syncedEntry) && syncedEntry is not null)
        {
            syncedEntry.LastSyncedDataVersion = ver;
        }
    }
}
