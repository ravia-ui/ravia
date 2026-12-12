namespace Ravia.Controls;

public sealed partial class Select
{
    private void SyncSelectedSetFromParameter()
    {
        _selectedSet.Clear();
        IReadOnlyList<string>? values = SelectedValues;
        if (values is null)
        {
            return;
        }

        for (int i = 0; i < values.Count; i++)
        {
            string? val = values[i];
            if (val is not null)
            {
                _selectedSet.Add(val);
            }
        }
    }

    private void ToggleMultiValue(string value)
    {
        if (!_selectedSet.Remove(value))
        {
            _selectedSet.Add(value);
        }

        IReadOnlyList<string> snapshot = BuildSelectedSnapshot();
        SelectedValues = snapshot;
        SelectedValuesChanged.Invoke(snapshot);
        StateHasChanged();
    }

    private void ClearSelection()
    {
        if (MultiSelect)
        {
            ClosePopover();
            if (_selectedSet.Count > 0)
            {
                _selectedSet.Clear();
                string[] empty = Array.Empty<string>();
                SelectedValues = empty;
                SelectedValuesChanged.Invoke(empty);
            }

            StateHasChanged();
            return;
        }

        ClosePopover();
        ValueChanged.Invoke(null);
        StateHasChanged();
    }

    private string[] BuildSelectedSnapshot()
    {
        int count = _selectedSet.Count;
        if (count == 0)
        {
            return Array.Empty<string>();
        }

        string[] result = new string[count];
        int written = 0;
        IReadOnlyList<SelectOption>? options = Options;
        if (options is not null)
        {
            for (int i = 0; i < options.Count && written < count; i++)
            {
                string val = options[i].Value;
                if (_selectedSet.Contains(val))
                {
                    result[written++] = val;
                }
            }
        }

        if (written < count)
        {
            // Preserve any selected values not present in Options (rare caller-supplied state).
            IReadOnlyList<string>? prev = SelectedValues;
            if (prev is not null)
            {
                for (int i = 0; i < prev.Count && written < count; i++)
                {
                    string v = prev[i];
                    if (_selectedSet.Contains(v) && Array.IndexOf(result, v, 0, written) < 0)
                    {
                        result[written++] = v;
                    }
                }
            }

            if (written < count)
            {
                foreach (string v in _selectedSet)
                {
                    if (Array.IndexOf(result, v, 0, written) < 0 && written < count)
                    {
                        result[written++] = v;
                    }
                }
            }
        }

        return written == count ? result : result[..written];
    }

    private void EmitTriggerAccessibilityValue(
        scoped ref FrameBuilder b,
        uint triggerIdx,
        ComponentId selfId,
        in SelectOption? singleSelected)
    {
        if (MultiSelect)
        {
            if (_selectedSet.Count == 0)
            {
                b.SetAccessibilityValue(triggerIdx, selfId.Value, TriggerKey, ReadOnlySpan<byte>.Empty);
                return;
            }

            Span<byte> buf = stackalloc byte[32];
            if (System.Buffers.Text.Utf8Formatter.TryFormat(_selectedSet.Count, buf, out int written))
            {
                ReadOnlySpan<byte> suffix = " selected"u8;
                if (written + suffix.Length <= buf.Length)
                {
                    suffix.CopyTo(buf[written..]);
                    written += suffix.Length;
                }

                b.SetAccessibilityValue(triggerIdx, selfId.Value, TriggerKey, buf[..written]);
            }

            return;
        }

        if (singleSelected.HasValue)
        {
            Span<byte> valBuf = stackalloc byte[128];
            int valLen = PickerThunks.EncodeUtf8Prefix(singleSelected.Value.Label, valBuf);
            b.SetAccessibilityValue(triggerIdx, selfId.Value, TriggerKey, valBuf[..valLen]);
        }
        else
        {
            b.SetAccessibilityValue(triggerIdx, selfId.Value, TriggerKey, ReadOnlySpan<byte>.Empty);
        }
    }

    private void RenderMultiSelectSummary(scoped ref FrameBuilder b)
    {
        Style leftRow = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            FlexWrap = FlexWrap.Wrap,
            GapColumn = 4f,
            GapRow = 4f,
        };
        _ = b.OpenBox(in leftRow);

        int selectedCount = _selectedSet.Count;
        if (selectedCount == 0)
        {
            string placeholder = Placeholder ?? "Select...";
            Style txtStyle = global::Ravia.Style.Default with
            {
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextMuted),
                FlexGrow = 1f,
                FlexShrink = 1f,
                MinWidth = Dimension.Px(0f),
                Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
            };
            _ = b.Text(in txtStyle, $"{placeholder}");
            b.CloseBox();
            return;
        }

        int maxChips = MaxVisibleChips > 0 ? MaxVisibleChips : 3;
        int emitted = 0;
        IReadOnlyList<SelectOption>? options = Options;
        if (options is not null)
        {
            for (int i = 0; i < options.Count && emitted < maxChips; i++)
            {
                SelectOption opt = options[i];
                if (_selectedSet.Contains(opt.Value))
                {
                    EmitSummaryPill(ref b, opt.Label);
                    emitted++;
                }
            }
        }
        else if (SelectedValues is { } rawVals)
        {
            for (int i = 0; i < rawVals.Count && emitted < maxChips; i++)
            {
                EmitSummaryPill(ref b, rawVals[i]);
                emitted++;
            }
        }

        int overflow = selectedCount - emitted;
        if (overflow > 0)
        {
            Style overflowPill = global::Ravia.Style.Default with
            {
                Padding = new Edges(2f, 7f, 2f, 7f),
                BorderRadius = Corners.All(999f),
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                FlexShrink = 0f,
            };
            _ = b.OpenBox(in overflowPill);
            Style overflowText = global::Ravia.Style.Default with
            {
                FontSize = 11f,
                FontWeight = 600,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
                Flags = StyleFlags.TextNoWrap,
            };
            _ = b.Text(in overflowText, $"+{overflow}");
            b.CloseBox();
        }

        b.CloseBox();
    }

    private static void EmitSummaryPill(scoped ref FrameBuilder b, string label)
    {
        Style pill = global::Ravia.Style.Default with
        {
            Padding = new Edges(2f, 8f, 2f, 8f),
            BorderRadius = Corners.All(999f),
            Background = ColorToken.FromTheme(ThemeColorId.AccentMuted),
            MaxWidth = Dimension.Px(120f),
            FlexShrink = 0f,
        };
        _ = b.OpenBox(in pill);
        Style text = global::Ravia.Style.Default with
        {
            FontSize = 12f,
            FontWeight = 500,
            TextColor = ColorToken.FromTheme(ThemeColorId.BadgeText),
            Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
        };
        _ = b.Text(in text, $"{label}");
        b.CloseBox();
    }

    private static void RenderMultiCheckboxIndicator(scoped ref FrameBuilder b, bool isSelected, bool isDisabled)
    {
        Style box = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(16f),
            Height = Dimension.Px(16f),
            BorderRadius = Corners.All(4f),
            Background = ColorToken.FromTheme(isSelected ? ThemeColorId.Accent : ThemeColorId.Surface),
            BorderWidth = isSelected ? 0f : 1.5f,
            BorderColor = ColorToken.FromTheme(isDisabled ? ThemeColorId.BorderSubtle : ThemeColorId.BorderStrong),
            JustifyContent = JustifyContent.Center,
            AlignItems = AlignItems.Center,
            FlexShrink = 0f,
        };
        _ = b.OpenBox(in box);
        if (isSelected)
        {
            Style chk = global::Ravia.Style.Default with
            {
                Width = Dimension.Px(12f),
                Height = Dimension.Px(12f),
                TextColor = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.Icon(in chk, RaviaIcon.Check);
        }

        b.CloseBox();
    }

    private void OpenAdaptiveSheet()
    {
        if (_sheetOpen || _overlayService is null)
        {
            return;
        }

        _sheetOpen = true;
        StateHasChanged();

        IReadOnlyList<SelectOption>? capturedOptions = Options;
        string? capturedValue = Value;
        bool capturedMulti = MultiSelect;
        IReadOnlyList<string>? capturedValues = capturedMulti ? BuildSelectedSnapshot() : null;
        bool capturedSearchable = Searchable;
        bool capturedClearable = Clearable;
        string title = SheetTitle ?? Placeholder ?? "Select";
        IOverlayService service = _overlayService;

        RunAsync(async () =>
        {
            try
            {
                OverlayResult<SelectSheetResult> result = await service.ShowSheetAsync<SelectSheetResult>(
                    new SheetOptions(title, CompactHeightFraction: 0.6f),
                    () => new SelectSheetModal
                    {
                        Options = capturedOptions,
                        SelectedValue = capturedValue,
                        MultiSelect = capturedMulti,
                        SelectedValues = capturedValues,
                        Searchable = capturedSearchable,
                        Clearable = capturedClearable,
                    }).ConfigureAwait(true);

                if (IsUnmounted)
                {
                    return;
                }

                if (result.IsConfirmed)
                {
                    if (capturedMulti)
                    {
                        IReadOnlyList<string> nextList = result.Value.Cleared
                            ? Array.Empty<string>()
                            : (result.Value.Values ?? Array.Empty<string>());
                        _selectedSet.Clear();
                        for (int i = 0; i < nextList.Count; i++)
                        {
                            _selectedSet.Add(nextList[i]);
                        }

                        SelectedValues = nextList;
                        SelectedValuesChanged.Invoke(nextList);
                    }
                    else
                    {
                        string? next = result.Value.Cleared ? null : result.Value.Value;
                        if (!string.Equals(next, Value, StringComparison.Ordinal))
                        {
                            ValueChanged.Invoke(next);
                        }
                    }
                }
            }
            finally
            {
                _sheetOpen = false;
                if (!IsUnmounted)
                {
                    StateHasChanged();
                }
            }
        });
    }
}
