using System.Globalization;
using System.Text;
using Ravia.Controls;

namespace Ravia.A2Ui;

public sealed partial class A2UiSurface
{
    private void RenderChoicePicker(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiSurfaceState state,
        A2UiComponentRecord record,
        A2UiChoicePickerProps props,
        A2UiSlotEntry slotEntry,
        ulong slotKey,
        bool cacheDirty,
        string? scopePrefix,
        uint stableKey)
    {
        if (cacheDirty || slotEntry.CachedSelectOptions is null || slotEntry.CachedSelectOptions.Length != props.Options.Length)
        {
            var evalCtx = CreateEvalContext(state, scopePrefix, A2UiInvocationOrigin.PassiveExpression);
            string label = EvaluateToString(in props.Label, in evalCtx);
            slotEntry.CachedLabelString = label;
            A2UiSlotEntry.WriteUtf8(label, ref slotEntry.CachedLabelUtf8, ref slotEntry.CachedLabelUtf8Length);

            int optCount = props.Options.Length;
            var selectOpts = optCount == 0 ? Array.Empty<SelectOption>() : new SelectOption[optCount];
            var optUtf8 = optCount == 0 ? Array.Empty<byte[]>() : new byte[optCount][];
            for (int i = 0; i < optCount; i++)
            {
                A2UiDynamicValue optLblDyn = props.Options[i].Label;
                string optLbl = EvaluateToString(in optLblDyn, in evalCtx);
                if (string.IsNullOrEmpty(optLbl))
                {
                    optLbl = props.Options[i].Value;
                }

                selectOpts[i] = new SelectOption(props.Options[i].Value, optLbl);
                optUtf8[i] = Encoding.UTF8.GetBytes(optLbl);
            }

            slotEntry.CachedSelectOptions = selectOpts;
            slotEntry.CachedOptionLabelUtf8 = optUtf8;
            slotEntry.CachedSingleChoiceValue = ResolveSingleChoiceValue(state, in props.Value, scopePrefix);
            var selFlags = slotEntry.CachedOptionSelected;
            if (selFlags is null || selFlags.Length != optCount)
            {
                selFlags = optCount == 0 ? Array.Empty<bool>() : new bool[optCount];
                slotEntry.CachedOptionSelected = selFlags;
            }

            for (int i = 0; i < optCount; i++)
            {
                selFlags[i] = IsChoiceOptionSelected(state, in props.Value, props.Options[i].Value, scopePrefix);
            }
        }

        Style colStyle = global::Ravia.Style.Default with { Direction = FlexDirection.Column, GapRow = 6f };
        ApplyWeight(ref colStyle, record.Weight);
        uint rootIdx = b.OpenCol(in colStyle, selfId.Value, stableKey);
        ApplyCommonNodeMetadata(ref b, rootIdx, selfId, stableKey, record, slotEntry);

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

        bool isMulti = props.IsMultiSelect;
        bool isDropdown = !isMulti && string.Equals(props.DisplayStyle, "dropdown", StringComparison.OrdinalIgnoreCase);

        if (isDropdown)
        {
            string? selected = slotEntry.CachedSingleChoiceValue;
            uint callSiteId = unchecked((uint)(record.SlotIndex + 3000));
            if (!b.TryGetChild(selfId, callSiteId, stableKey, out Select? child, out ComponentId childId))
            {
                child = new Select();
                childId = b.MountChild(selfId, callSiteId, stableKey, child);
            }

            RaviaCallback<string?> cb = props.Value.IsPath
                ? slotEntry.GetOrCreateRelay(0, this, record.SlotIndex, scopePrefix, props.Value.Path!, slotKey).NullableStringCallback
                : default;

            bool changed = !ReferenceEquals(child.Options, slotEntry.CachedSelectOptions) ||
                           !string.Equals(child.Value, selected, StringComparison.Ordinal) ||
                           child.Searchable != props.Filterable ||
                           !string.Equals(child.AriaLabel, slotEntry.CachedA11yLabel ?? slotEntry.CachedLabelString, StringComparison.Ordinal) ||
                           !string.Equals(child.TestId, slotEntry.CachedTestId, StringComparison.Ordinal) ||
                           !child.ValueChanged.Equals(cb);

            if (changed)
            {
                child.Options = slotEntry.CachedSelectOptions;
                child.Value = selected;
                child.Searchable = props.Filterable;
                child.AriaLabel = slotEntry.CachedA11yLabel ?? slotEntry.CachedLabelString;
                child.TestId = slotEntry.CachedTestId;
                child.ValueChanged = cb;
            }

            b.RenderChild(child, childId, paramsChanged: changed);
        }
        else
        {
            if (props.Filterable)
            {
                uint filterKey = unchecked(stableKey ^ 0x4346_4C54u);
                Style filterStyle = global::Ravia.Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    MinHeight = Dimension.Px(34f),
                    Padding = new Edges(6f, 10f, 6f, 10f),
                    BorderRadius = Corners.All(6f),
                    BorderWidth = 1f,
                    BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                    Background = ColorToken.FromTheme(ThemeColorId.Surface),
                    TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                    FontSize = 13f,
                };
                _ = b.TextInputUtf8Sync(
                    in filterStyle,
                    ReadOnlySpan<byte>.Empty,
                    applySyncUtf8: false,
                    placeholderUtf8: "Filter options..."u8,
                    componentId: selfId.Value,
                    stableKey: filterKey,
                    eventSlotId: ChoiceFilterEventSlot);
                b.BindKeyedEvent(selfId, filterKey, ChoiceFilterEventSlot, UiEventKind.Input, new A2UiDispatchKey(slotKey, record.SlotIndex), s_onChoiceFilterChanged);
            }

            bool isChips = string.Equals(props.DisplayStyle, "chips", StringComparison.OrdinalIgnoreCase);
            Style listStyle = isChips
                ? global::Ravia.Style.Default with { Direction = FlexDirection.Row, FlexWrap = FlexWrap.Wrap, GapColumn = 6f, GapRow = 6f }
                : global::Ravia.Style.Default with { Direction = FlexDirection.Column, GapRow = 6f };

            _ = b.OpenBox(in listStyle);
            string filter = slotEntry.ChoiceFilterText;

            for (int i = 0; i < props.Options.Length; i++)
            {
                SelectOption opt = slotEntry.CachedSelectOptions![i];
                if (!string.IsNullOrEmpty(filter) &&
                    opt.Label.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0 &&
                    opt.Value.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                bool selected = slotEntry.CachedOptionSelected is not null && (uint)i < (uint)slotEntry.CachedOptionSelected.Length && slotEntry.CachedOptionSelected[i];
                uint optKey = ComputeStableKey(record.SlotIndex, unchecked((uint)slotKey), (uint)(0x4348_0000 + i));

                Style optStyle = isChips
                    ? global::Ravia.Style.Default with
                    {
                        Direction = FlexDirection.Row,
                        AlignItems = AlignItems.Center,
                        JustifyContent = JustifyContent.Center,
                        MinWidth = Dimension.Px(44f),
                        MinHeight = Dimension.Px(44f),
                        GapColumn = 6f,
                        Padding = new Edges(10f, 14f, 10f, 14f),
                        BorderRadius = Corners.All(22f),
                        BorderWidth = selected ? 1.5f : 1f,
                        BorderColor = ColorToken.FromTheme(selected ? ThemeColorId.Accent : ThemeColorId.BorderSubtle),
                        Background = ColorToken.FromTheme(selected ? ThemeColorId.AccentMuted : ThemeColorId.SurfaceElevated),
                    }
                    : global::Ravia.Style.Default with
                    {
                        Direction = FlexDirection.Row,
                        AlignItems = AlignItems.Center,
                        MinWidth = Dimension.Px(44f),
                        MinHeight = Dimension.Px(44f),
                        GapColumn = 8f,
                        Padding = new Edges(10f, 10f, 10f, 10f),
                        BorderRadius = Corners.All(6f),
                        Background = selected ? ColorToken.FromTheme(ThemeColorId.SurfaceElevated) : ColorToken.Transparent,
                    };

                uint optIdx = b.OpenButton(
                    in optStyle,
                    selfId.Value,
                    optKey,
                    InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple,
                    ChoiceToggleEventSlot);
                b.SetAccessibilityRole(optIdx, selfId.Value, optKey, AccessibilityRole.CheckBox);
                b.SetAccessibilityValue(optIdx, selfId.Value, optKey, selected ? "Checked"u8 : "Unchecked"u8);
                b.BindKeyedEvent(selfId, optKey, ChoiceToggleEventSlot, UiEventKind.Click, new A2UiDispatchKey(slotKey, record.SlotIndex, i), s_onChoiceToggle);

                if (!isChips)
                {
                    Style boxStyle = global::Ravia.Style.Default with
                    {
                        Width = Dimension.Px(16f),
                        Height = Dimension.Px(16f),
                        BorderRadius = Corners.All(isMulti ? 4f : 8f),
                        BorderWidth = 1f,
                        BorderColor = ColorToken.FromTheme(selected ? ThemeColorId.Accent : ThemeColorId.BorderSubtle),
                        Background = ColorToken.FromTheme(selected ? ThemeColorId.Accent : ThemeColorId.Surface),
                        JustifyContent = JustifyContent.Center,
                        AlignItems = AlignItems.Center,
                    };
                    _ = b.OpenBox(in boxStyle);
                    if (selected)
                    {
                        Style chkIco = global::Ravia.Style.Default with
                        {
                            Width = Dimension.Px(12f),
                            Height = Dimension.Px(12f),
                            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                        };
                        _ = b.Icon(in chkIco, RaviaIcon.Check);
                    }

                    b.CloseBox();
                }

                Style optTextStyle = global::Ravia.Style.Default with
                {
                    FontSize = 13f,
                    FontWeight = selected ? (ushort)600 : (ushort)400,
                    TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                };
                _ = b.Text(in optTextStyle, slotEntry.CachedOptionLabelUtf8![i]);
                b.CloseButton();
            }

            b.CloseBox();
        }

        EmitCheckErrorIfInvalid(ref b, selfId, stableKey, slotEntry);
        b.CloseCol();
    }

    private void RenderDateTimeInput(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        A2UiSurfaceState state,
        A2UiComponentRecord record,
        A2UiDateTimeInputProps props,
        A2UiSlotEntry slotEntry,
        ulong slotKey,
        bool cacheDirty,
        string? scopePrefix,
        uint stableKey)
    {
        bool timeExternalSync = false;
        if (cacheDirty)
        {
            var evalCtx = CreateEvalContext(state, scopePrefix, A2UiInvocationOrigin.PassiveExpression);
            string label = EvaluateToString(in props.Label, in evalCtx);
            slotEntry.CachedLabelString = label;
            A2UiSlotEntry.WriteUtf8(label, ref slotEntry.CachedLabelUtf8, ref slotEntry.CachedLabelUtf8Length);

            slotEntry.CachedMinDate = TryParseIsoDateOnly(props.Min);
            slotEntry.CachedMaxDate = TryParseIsoDateOnly(props.Max);

            string iso = EvaluateToString(in props.Value, in evalCtx);
            bool isSelfWrite = slotEntry.HasSyncedOnce && slotEntry.LastSyncedDataVersion == state.Version;
            if (!slotEntry.HasSyncedOnce || (!isSelfWrite && !string.Equals(slotEntry.CachedPrimaryString, iso, StringComparison.Ordinal)))
            {
                slotEntry.CachedPrimaryString = iso;
                ParseIsoDateAndTime(iso, out DateOnly? parsedDate, out string? parsedTime);
                slotEntry.CachedDateOnly = parsedDate;
                A2UiSlotEntry.WriteUtf8(parsedTime, ref slotEntry.CachedTimeUtf8, ref slotEntry.CachedTimeUtf8Length);
                timeExternalSync = true;
                slotEntry.HasSyncedOnce = true;
                slotEntry.LastSyncedDataVersion = state.Version;
            }
        }

        Style colStyle = global::Ravia.Style.Default with { Direction = FlexDirection.Column, GapRow = 4f };
        ApplyWeight(ref colStyle, record.Weight);
        _ = b.OpenCol(in colStyle);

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

        Style rowStyle = global::Ravia.Style.Default with { Direction = FlexDirection.Row, AlignItems = AlignItems.Center, GapColumn = 8f };
        _ = b.OpenRow(in rowStyle);

        if (props.EnableDate)
        {
            uint callSiteId = unchecked((uint)(record.SlotIndex + 4000));
            if (!b.TryGetChild(selfId, callSiteId, stableKey, out DatePicker? child, out ComponentId childId))
            {
                child = new DatePicker();
                childId = b.MountChild(selfId, callSiteId, stableKey, child);
            }

            RaviaCallback<DateOnly?> cb = props.Value.IsPath
                ? slotEntry.GetOrCreateRelay(0, this, record.SlotIndex, scopePrefix, props.Value.Path!, slotKey).DateCallback
                : default;

            DateOnly? minDate = slotEntry.CachedMinDate;
            DateOnly? maxDate = slotEntry.CachedMaxDate;

            bool changed = child.Value != slotEntry.CachedDateOnly ||
                           child.MinDate != minDate ||
                           child.MaxDate != maxDate ||
                           !string.Equals(child.AriaLabel, slotEntry.CachedA11yLabel ?? slotEntry.CachedLabelString, StringComparison.Ordinal) ||
                           !string.Equals(child.TestId, slotEntry.CachedTestId, StringComparison.Ordinal) ||
                           !child.ValueChanged.Equals(cb);

            if (changed)
            {
                child.Value = slotEntry.CachedDateOnly;
                child.MinDate = minDate;
                child.MaxDate = maxDate;
                child.AriaLabel = slotEntry.CachedA11yLabel ?? slotEntry.CachedLabelString;
                child.TestId = slotEntry.CachedTestId;
                child.ValueChanged = cb;
            }

            b.RenderChild(child, childId, paramsChanged: changed);
        }

        if (props.EnableTime)
        {
            uint timeKey = unchecked(stableKey ^ 0x5449_4D45u);
            Style timeStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(96f),
                MinHeight = Dimension.Px(44f),
                Padding = new Edges(10f, 10f, 10f, 10f),
                BorderRadius = Corners.All(8f),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                FontSize = 14f,
            };
            uint timeIdx = b.TextInputUtf8Sync(
                in timeStyle,
                syncUtf8: slotEntry.TimeUtf8Span,
                applySyncUtf8: timeExternalSync,
                placeholderUtf8: "HH:mm"u8,
                componentId: selfId.Value,
                stableKey: timeKey,
                eventSlotId: TimeFieldEventSlot);
            b.BindKeyedEvent(selfId, timeKey, TimeFieldEventSlot, UiEventKind.Input, new A2UiDispatchKey(slotKey, record.SlotIndex), s_onTimeFieldChanged);
            if (!props.EnableDate)
            {
                ApplyCommonNodeMetadata(ref b, timeIdx, selfId, timeKey, record, slotEntry);
            }
        }

        b.CloseRow();
        EmitCheckErrorIfInvalid(ref b, selfId, stableKey, slotEntry);
        b.CloseCol();
    }

    private string? ResolveSingleChoiceValue(A2UiSurfaceState state, in A2UiDynamicValue dyn, string? scopePrefix)
    {
        var evalCtx = CreateEvalContext(state, scopePrefix, A2UiInvocationOrigin.PassiveExpression);
        A2UiFunctionResult res = A2UiExpressionEvaluator.Evaluate(in dyn, in evalCtx);
        if (res.HasError || res.Value.IsNullOrUndefined)
        {
            return null;
        }

        if (res.Value.Kind == A2UiValueKind.Array &&
            state.DataModel.TryGetArrayItem(res.Value.ContainerHandle, 0, out A2UiValue first))
        {
            return first.ToDisplayString();
        }

        return res.Value.ToDisplayString();
    }

    private bool IsChoiceOptionSelected(A2UiSurfaceState state, in A2UiDynamicValue dyn, string optionValue, string? scopePrefix)
    {
        var evalCtx = CreateEvalContext(state, scopePrefix, A2UiInvocationOrigin.PassiveExpression);
        A2UiFunctionResult res = A2UiExpressionEvaluator.Evaluate(in dyn, in evalCtx);
        if (res.HasError || res.Value.IsNullOrUndefined)
        {
            return false;
        }

        if (res.Value.Kind == A2UiValueKind.Array)
        {
            int len = state.DataModel.GetArrayLength(res.Value.ContainerHandle);
            for (int i = 0; i < len; i++)
            {
                if (state.DataModel.TryGetArrayItem(res.Value.ContainerHandle, i, out A2UiValue item) &&
                    string.Equals(item.StringValue, optionValue, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        return string.Equals(res.Value.StringValue, optionValue, StringComparison.Ordinal);
    }

    private void HandleChoiceToggle(in A2UiDispatchKey key, in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click) return;
        A2UiSurfaceState? state = _handle?.State;
        if (state is null || (uint)key.ComponentSlot >= (uint)state.ComponentCount) return;

        A2UiComponentRecord rec = state.GetComponentBySlot(key.ComponentSlot);
        if (rec.Props is not A2UiChoicePickerProps cp || !cp.Value.IsPath || (uint)key.SubIndex >= (uint)cp.Options.Length)
        {
            return;
        }

        string optVal = cp.Options[key.SubIndex].Value;
        string path = cp.Value.Path!;
        string? scopePrefix = _slotCache.TryGet(key.SlotKey, out A2UiSlotEntry? entry) ? entry?.ScopePrefix : null;

        if (cp.IsMultiSelect)
        {
            var current = new List<string>(4);
            if (state.DataModel.TryGetValue(path, out A2UiValue existing, out _, scopePrefix) && existing.Kind == A2UiValueKind.Array)
            {
                int len = state.DataModel.GetArrayLength(existing.ContainerHandle);
                for (int i = 0; i < len; i++)
                {
                    if (state.DataModel.TryGetArrayItem(existing.ContainerHandle, i, out A2UiValue item) &&
                        !string.IsNullOrEmpty(item.StringValue))
                    {
                        current.Add(item.StringValue);
                    }
                }
            }

            int found = current.IndexOf(optVal);
            if (found >= 0)
            {
                current.RemoveAt(found);
            }
            else if (!cp.MaxAllowedSelections.HasValue || current.Count < cp.MaxAllowedSelections.Value)
            {
                current.Add(optVal);
            }

            if (state.DataModel.TrySetStringArray(path, current.ToArray(), out _, scopePrefix))
            {
                state.BumpVersion();
                Session?.NotifySurfaceChangedFromUi(state.SurfaceId);
                StateHasChanged();
            }
        }
        else
        {
            // Preserve array shape if existing data-model path was already an array; otherwise write scalar string.
            bool existingIsArray = state.DataModel.TryGetValue(path, out A2UiValue existing, out _, scopePrefix) &&
                                   existing.Kind == A2UiValueKind.Array;
            if (existingIsArray)
            {
                string[] single = [optVal];
                if (state.DataModel.TrySetStringArray(path, single, out _, scopePrefix))
                {
                    state.BumpVersion();
                    Session?.NotifySurfaceChangedFromUi(state.SurfaceId);
                    StateHasChanged();
                }
            }
            else
            {
                WriteDataScalarFromUi(path, A2UiValue.FromString(optVal), scopePrefix);
            }
        }
    }

    private void HandleChoiceFilterChanged(in A2UiDispatchKey key, in UiEvent e)
    {
        if (e.Kind != UiEventKind.Input) return;
        if (_slotCache.TryGet(key.SlotKey, out A2UiSlotEntry? entry) && entry is not null)
        {
            string filter = GetInputText(in e);
            if (!string.Equals(entry.ChoiceFilterText, filter, StringComparison.Ordinal))
            {
                entry.ChoiceFilterText = filter;
                StateHasChanged();
            }
        }
    }

    internal void WriteDateOnlyFromUi(ulong slotKey, int componentSlot, string targetPath, DateOnly? date, string? scopePrefix)
    {
        A2UiSurfaceState? state = _handle?.State;
        if (state is null || (uint)componentSlot >= (uint)state.ComponentCount) return;

        A2UiComponentRecord rec = state.GetComponentBySlot(componentSlot);
        bool enableTime = rec.Props is A2UiDateTimeInputProps dtp && dtp.EnableTime;
        string? timePart = null;
        if (_slotCache.TryGet(slotKey, out A2UiSlotEntry? entry) && entry is not null)
        {
            entry.CachedDateOnly = date;
            if (enableTime && entry.CachedTimeUtf8 is not null && entry.CachedTimeUtf8Length > 0)
            {
                timePart = Encoding.UTF8.GetString(entry.CachedTimeUtf8, 0, entry.CachedTimeUtf8Length);
            }
        }

        string formatted = ComposeIsoDateTime(date, enableTime ? timePart : null, includeDate: true, includeTime: enableTime);
        uint ver = WriteDataScalarFromUi(targetPath, A2UiValue.FromString(formatted), scopePrefix);
        if (ver != 0u && _slotCache.TryGet(slotKey, out A2UiSlotEntry? syncedDateEntry) && syncedDateEntry is not null)
        {
            syncedDateEntry.CachedPrimaryString = formatted;
            syncedDateEntry.LastSyncedDataVersion = ver;
        }
    }

    private void HandleTimeFieldChanged(in A2UiDispatchKey key, in UiEvent e)
    {
        if (e.Kind != UiEventKind.Input) return;
        A2UiSurfaceState? state = _handle?.State;
        if (state is null || (uint)key.ComponentSlot >= (uint)state.ComponentCount) return;

        A2UiComponentRecord rec = state.GetComponentBySlot(key.ComponentSlot);
        if (rec.Props is not A2UiDateTimeInputProps dtp || !dtp.Value.IsPath) return;

        string timeText = GetInputText(in e);
        DateOnly? datePart = null;
        string? scopePrefix = null;
        if (_slotCache.TryGet(key.SlotKey, out A2UiSlotEntry? entry) && entry is not null)
        {
            datePart = entry.CachedDateOnly;
            scopePrefix = entry.ScopePrefix;
            A2UiSlotEntry.WriteUtf8(timeText, ref entry.CachedTimeUtf8, ref entry.CachedTimeUtf8Length);
        }

        string formatted = ComposeIsoDateTime(dtp.EnableDate ? datePart : null, timeText, dtp.EnableDate, dtp.EnableTime);
        uint ver = WriteDataScalarFromUi(dtp.Value.Path!, A2UiValue.FromString(formatted), scopePrefix);
        if (ver != 0u && _slotCache.TryGet(key.SlotKey, out A2UiSlotEntry? syncedTimeEntry) && syncedTimeEntry is not null)
        {
            syncedTimeEntry.CachedPrimaryString = formatted;
            syncedTimeEntry.LastSyncedDataVersion = ver;
        }
    }

    internal static void ParseIsoDateAndTime(string? iso, out DateOnly? date, out string? time)
    {
        date = null;
        time = null;
        if (string.IsNullOrWhiteSpace(iso))
        {
            return;
        }

        string trimmed = iso.Trim();
        int tIdx = trimmed.IndexOf('T');
        if (tIdx > 0)
        {
            date = TryParseIsoDateOnly(trimmed.Substring(0, tIdx));
            string rest = trimmed.Substring(tIdx + 1);
            time = rest.Length >= 5 ? rest.Substring(0, 5) : rest;
            return;
        }

        if (trimmed.Length >= 10 && trimmed[4] == '-' && trimmed[7] == '-')
        {
            date = TryParseIsoDateOnly(trimmed.Substring(0, 10));
            return;
        }

        if (trimmed.Length >= 4 && trimmed.IndexOf(':') > 0)
        {
            time = trimmed.Length >= 5 ? trimmed.Substring(0, 5) : trimmed;
        }
    }

    private static DateOnly? TryParseIsoDateOnly(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (DateOnly.TryParseExact(text.AsSpan().Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly d))
        {
            return d;
        }

        return null;
    }

    internal static string ComposeIsoDateTime(DateOnly? date, string? time, bool includeDate, bool includeTime)
    {
        string dStr = date.HasValue ? date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty;
        string tStr = string.IsNullOrWhiteSpace(time) ? string.Empty : time.Trim();

        if (includeDate && includeTime)
        {
            if (dStr.Length > 0 && tStr.Length > 0) return dStr + "T" + tStr;
            if (dStr.Length > 0) return dStr;
            return tStr;
        }

        return includeDate ? dStr : tStr;
    }
}
