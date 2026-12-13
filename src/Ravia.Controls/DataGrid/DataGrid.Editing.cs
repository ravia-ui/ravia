using System.Text;

namespace Ravia.Controls;

/// <summary>
/// Inline cell editing (D17): a focus-trapped overlay positioned over the edited cell every render, holding a built-in
/// <c>TextInput</c> (select-all on focus) seeded from <see cref="CellTextProvider"/> or a custom
/// <see cref="EditorTemplate"/>. Enter / Shift+Enter commit and move down / up; Tab / Shift+Tab commit and move right /
/// left with wrap through the <see cref="IOverlayTabHandler"/> seam (built-in editor only: inside a custom template Tab
/// cycles focus within the template); Escape cancels; an outside press commits (<see cref="CommitOnClickOutside"/>).
/// A custom template stages its live text with <see cref="SetEditText"/> so outside-press and programmatic commits use
/// it (otherwise they commit the initial text). <see cref="ValidateCellEdit"/> errors keep the editor open. Sorting,
/// reordering, a <see cref="SortVersion"/> change or scrolling the cell out of view commit first
/// (<see cref="DataGridEditCommitReason.Programmatic"/>; an invalid value is then discarded).
/// </summary>
public sealed partial class DataGrid : IOverlayTabHandler
{
    private const uint EditorOverlayKey = 0x4447_454Fu; // 'DGEO'
    private const uint EditorInputKey = 0x4447_4549u; // 'DGEI'
    private const uint EditorErrorKey = 0x4447_4545u; // 'DGEE'
    private const ushort EditorSlotId = 6;
    private const ushort EditorInputSlotId = 7;
    private const float MinEditorWidthPt = 120f;
    private const float TouchEditorMinHeightPt = 44f;

    private bool _editing;
    private int _editDataRow = -1;
    private int _editDataCol = -1;
    private string? _editOldText;
    private string? _editPendingText;
    private string? _editError;
    private byte[] _editSeedUtf8 = new byte[64];
    private int _editSeedLength;
    private bool _editSeedPending;
    private int _editSortVersion;
    private bool _committing;
    private bool _editorKeepAlive;
    private bool _deferredEditCommit;
    private bool _deferredSelectionChanged;
    private bool _deferredDrainQueued;

    private static readonly RaviaCallbackDelegate s_drainDeferred = static o => ((DataGrid)o).DrainDeferredWork();

    /// <summary>True while the inline cell editor is open.</summary>
    public bool IsEditing => _editing;

    /// <summary>Data cell being edited, or <see cref="DataGridCell.None"/>.</summary>
    public DataGridCell EditingCell => _editing ? new DataGridCell(_editDataRow, _editDataCol) : DataGridCell.None;

    /// <summary>Current validation error shown by the editor (<c>null</c> when valid or closed).</summary>
    public string? EditError => _editing ? _editError : null;

    /// <summary>
    /// Opens the inline editor on data cell (<paramref name="dataRow"/>, <paramref name="dataColumn"/>), committing any
    /// open edit first. Returns <c>false</c> when the cell is out of range or not editable.
    /// </summary>
    public bool BeginEdit(int dataRow, int dataColumn)
    {
        if ((uint)dataRow >= (uint)SafeRowCount ||
            (uint)dataColumn >= (uint)SafeColumnCount ||
            (IsCellEditable is { } editable && !editable(dataRow, dataColumn)))
        {
            return false;
        }

        if (_editing && !CommitCore(DataGridEditCommitReason.Programmatic, ReadEditorText(), move: false))
        {
            CloseEditor();
        }

        _editing = true;
        _editDataRow = dataRow;
        _editDataCol = dataColumn;
        _editError = null;
        _editPendingText = null;
        _editSortVersion = SortVersion;
        _editOldText = CellTextProvider?.GetCellText(dataRow, dataColumn);
        string seed = _editOldText ?? string.Empty;
        int needed = Encoding.UTF8.GetMaxByteCount(seed.Length);
        if (_editSeedUtf8.Length < needed)
        {
            _editSeedUtf8 = new byte[DataGridRowLayout.GrowCapacity(needed)];
        }

        _editSeedLength = Encoding.UTF8.GetBytes(seed, _editSeedUtf8);
        _editSeedPending = true;
        if (SelectionMode != DataGridSelectionMode.None)
        {
            ApplySelection(DataGridCellRange.Single(dataRow, dataColumn));
        }

        ScrollCellIntoView(dataRow, dataColumn);
        StateHasChanged();
        return true;
    }

    /// <summary>
    /// Validates and commits the editor's current text — the built-in input, or a template's <see cref="SetEditText"/>
    /// text (<see cref="DataGridEditCommitReason.Programmatic"/>).
    /// </summary>
    public bool CommitEdit() =>
        _editing && CommitCore(DataGridEditCommitReason.Programmatic, ReadEditorText(), move: false);

    /// <summary>Validates and commits <paramref name="newText"/> (custom <see cref="EditorTemplate"/> editors).</summary>
    public bool CommitEdit(string newText) =>
        _editing && CommitCore(DataGridEditCommitReason.Programmatic, newText ?? string.Empty, move: false);

    /// <summary>
    /// Stages the current text of a custom <see cref="EditorTemplate"/> editor (call it from the template's input
    /// handler). Outside-press (<see cref="CommitOnClickOutside"/>) and programmatic commits — sorting, reordering,
    /// <see cref="SortVersion"/> changes, scrolling the cell out of view, <see cref="CommitEdit()"/> — then commit this
    /// text instead of the initial text. Ignored while no edit is open or for the built-in editor.
    /// </summary>
    public void SetEditText(string? text)
    {
        if (_editing && EditorTemplate.HasValue)
        {
            _editPendingText = text ?? string.Empty;
        }
    }

    /// <summary>Closes the editor without committing.</summary>
    public void CancelEdit()
    {
        if (_editing)
        {
            CloseEditor();
            StateHasChanged();
        }
    }

    /// <inheritdoc />
    bool IOverlayTabHandler.TryHandleOverlayTab(uint overlayStableKey, KeyModifiers modifiers)
    {
        // Custom templates keep the default in-trap Tab cycling (they may hold several focusable fields).
        if (!_editing || overlayStableKey != EditorOverlayKey || EditorTemplate.HasValue)
        {
            return false;
        }

        bool reverse = (modifiers & KeyModifiers.Shift) != 0;
        _ = CommitCore(reverse ? DataGridEditCommitReason.ShiftTab : DataGridEditCommitReason.Tab, ReadEditorText(), move: true);
        return true;
    }

    /// <summary>Commits an open edit when the app bumped <see cref="SortVersion"/> (called from <c>OnParametersSet</c>).</summary>
    private void CommitEditOnSortVersionChange()
    {
        if (_editing && SortVersion != _editSortVersion)
        {
            bool justOpened = _editSeedPending;
            _editSortVersion = SortVersion;
            if (!justOpened)
            {
                // An editor opened since the last render (e.g. BeginEdit(B) committing A, after which the app bumps
                // SortVersion for A's edit) only resyncs: committing would close B with a spurious OnCellEdit.
                CommitEditIfOpen();
            }
        }
    }

    /// <summary>
    /// Commits an open edit before a permutation change; an invalid value is discarded. Inside <c>Render</c> the commit
    /// is deferred to the post-frame drain so <see cref="OnCellEdit"/> / <see cref="ValidateCellEdit"/> never run
    /// re-entrantly mid-render (the auto-fit <see cref="OnColumnResize"/> notification is the one render-time callback).
    /// </summary>
    private void CommitEditIfOpen()
    {
        if (!_editing || _committing)
        {
            return;
        }

        if (_inRender)
        {
            _deferredEditCommit = true;
            return;
        }

        if (!CommitCore(DataGridEditCommitReason.Programmatic, ReadEditorText(), move: false))
        {
            // CommitCore only invalidates on a *new* error: a repeated one would leave the closed editor's overlay on
            // screen (e.g. from the post-frame drain, where nothing else re-renders the grid).
            CloseEditor();
            StateHasChanged();
        }
    }

    /// <summary>
    /// End of <c>Render</c>: queues one post-frame drain when render-time work (an edit commit, a re-expanded selection)
    /// was deferred. Nothing is queued in steady state (0 B).
    /// </summary>
    private void QueueDeferredWork(scoped ref FrameBuilder b)
    {
        if ((_deferredEditCommit || _deferredSelectionChanged) && !_deferredDrainQueued)
        {
            _deferredDrainQueued = true;
            if (DropDeferredDrainEnqueueForTest)
            {
                DropDeferredDrainEnqueueForTest = false;
                return;
            }

            b.EnqueuePostPruneCallback(new RaviaCallback(this, s_drainDeferred));
        }
    }

    /// <summary>
    /// Start of <c>Render</c>: a drain queued by an earlier render that never ran (the enqueue is a silent no-op without a
    /// component host or with a full post-prune queue) must not latch the deferred work forever, so the latch is
    /// released and the end of this render re-queues. A duplicate drain is harmless: the first one clears the flags.
    /// </summary>
    private void ReleaseStaleDeferredDrainLatch() => _deferredDrainQueued = false;

    /// <summary>Tests: simulates a dropped post-prune enqueue (no host / full queue) for the next deferred drain.</summary>
    internal bool DropDeferredDrainEnqueueForTest { get; set; }

    /// <summary>Tests: runs the post-frame drain with a deferred programmatic commit pending.</summary>
    internal void RunDeferredCommitDrainForTest()
    {
        _deferredEditCommit = true;
        DrainDeferredWork();
    }

    /// <summary>Post-frame drain: raises deferred <see cref="SelectionChanged"/> and runs a deferred programmatic commit.</summary>
    private void DrainDeferredWork()
    {
        _deferredDrainQueued = false;
        if (IsUnmounted)
        {
            _deferredSelectionChanged = false;
            _deferredEditCommit = false;
            return;
        }

        if (_deferredSelectionChanged)
        {
            _deferredSelectionChanged = false;
            SelectionChanged.Invoke(_selection);
        }

        if (_deferredEditCommit)
        {
            _deferredEditCommit = false;
            CommitEditIfOpen();
        }
    }

    private bool HasEditTrigger(DataGridEditTrigger trigger) => (EditTriggers & trigger) != 0;

    private string ReadEditorText()
    {
        if (EditorTemplate.HasValue)
        {
            return _editPendingText ?? _editOldText ?? string.Empty;
        }

        if (_editSeedPending || !TryGetInputUtf8(EditorInputKey, out ReadOnlySpan<byte> utf8))
        {
            return _editOldText ?? string.Empty;
        }

        return Encoding.UTF8.GetString(utf8);
    }

    private bool CommitCore(DataGridEditCommitReason reason, string text, bool move)
    {
        if (!_editing || _committing)
        {
            return false;
        }

        _committing = true;
        try
        {
            int dataRow = _editDataRow;
            int dataCol = _editDataCol;
            int displayRow = DisplayRowOf(dataRow);
            int displayCol = DisplayColOf(dataCol);
            var evt = new DataGridCellEditEvent(dataRow, dataCol, text, _editOldText, reason)
            {
                DisplayRowIndex = displayRow,
                DisplayColumnIndex = displayCol,
            };
            string? error = ValidateCellEdit?.Invoke(evt);
            if (error is not null)
            {
                if (!string.Equals(error, _editError, StringComparison.Ordinal))
                {
                    _editError = error;
                    StateHasChanged();
                }

                return false;
            }

            // Capture the move target as a DATA identity before the app mutates data / bumps SortVersion.
            DataGridCell target = move ? ComputeEditMoveTarget(reason, displayRow, displayCol) : DataGridCell.None;
            CloseEditor();
            OnCellEdit.Invoke(evt);
            InvalidateRowHeight(dataRow);
            if (target.IsValid && SelectionMode != DataGridSelectionMode.None)
            {
                ApplySelection(DataGridCellRange.Single(target.RowIndex, target.ColumnIndex));
                ScrollCellIntoView(target.RowIndex, target.ColumnIndex);
            }

            StateHasChanged();
            return true;
        }
        finally
        {
            _committing = false;
        }
    }

    private DataGridCell ComputeEditMoveTarget(DataGridEditCommitReason reason, int displayRow, int displayCol)
    {
        int rows = SafeRowCount;
        int cols = SafeColumnCount;
        int r = displayRow;
        int c = displayCol;
        switch (reason)
        {
            case DataGridEditCommitReason.Enter:
                r = Math.Min(rows - 1, r + 1);
                break;
            case DataGridEditCommitReason.ShiftEnter:
                r = Math.Max(0, r - 1);
                break;
            case DataGridEditCommitReason.Tab:
                if (c < cols - 1)
                {
                    c++;
                }
                else if (r < rows - 1)
                {
                    c = 0;
                    r++;
                }

                break;
            case DataGridEditCommitReason.ShiftTab:
                if (c > 0)
                {
                    c--;
                }
                else if (r > 0)
                {
                    c = cols - 1;
                    r--;
                }

                break;
        }

        return new DataGridCell(DataRowAt(r), DataColAt(c));
    }

    private void CloseEditor()
    {
        _editing = false;
        _editError = null;
        _editPendingText = null;
        _editSeedPending = false;
        _editDataRow = -1;
        _editDataCol = -1;
    }

    private void HandleEditorEvent(in UiEvent e)
    {
        if (!_editing || e.Kind != UiEventKind.Close)
        {
            return;
        }

        if ((KeyCode)e.KeyCode == KeyCode.Escape)
        {
            CancelEdit();
            return;
        }

        if (!CommitOnClickOutside)
        {
            CancelEdit();
            return;
        }

        _ = CommitCore(DataGridEditCommitReason.ClickOutside, ReadEditorText(), move: false);
    }

    private void HandleEditorInputEvent(in UiEvent e)
    {
        if (!_editing)
        {
            return;
        }

        switch (e.Kind)
        {
            case UiEventKind.Focus:
                if (TryGetInputUtf8(EditorInputKey, out ReadOnlySpan<byte> utf8))
                {
                    _ = SetInputSelection(EditorInputKey, 0, utf8.Length);
                }

                break;
            case UiEventKind.Submit:
                bool shift = ((KeyModifiers)e.Modifiers & KeyModifiers.Shift) != 0;
                _ = CommitCore(shift ? DataGridEditCommitReason.ShiftEnter : DataGridEditCommitReason.Enter, ReadEditorText(), move: true);
                break;
            case UiEventKind.Input when _editError is not null:
                _editError = null;
                StateHasChanged();
                break;
        }
    }

    /// <summary>Renders the editor overlay over the edited cell (rect recomputed every render).</summary>
    private void RenderEditor(scoped ref FrameBuilder b, ComponentId selfId, float scrollX, float scrollY)
    {
        if (!_editing)
        {
            if (_editorKeepAlive && !EditorTemplate.HasValue)
            {
                // Kept alive under DisplayNone after the first edit so the text-input state survives open/close (0 B GC).
                Style hidden = global::Ravia.Style.Default with { Flags = StyleFlags.DisplayNone };
                _ = b.OpenBox(in hidden);
                _ = b.TextInputUtf8Sync(
                    in hidden,
                    ReadOnlySpan<byte>.Empty,
                    applySyncUtf8: false,
                    componentId: selfId.Value,
                    stableKey: EditorInputKey,
                    eventSlotId: EditorInputSlotId,
                    applyDefaultFocusRing: false);
                b.CloseBox();
            }

            return;
        }

        _editorKeepAlive = true;
        int displayRow = DisplayRowOf(_editDataRow);
        int displayCol = DisplayColOf(_editDataCol);
        float cellX = GetColumnLeft(displayCol) - scrollX;
        float cellY = RowTop(displayRow) - scrollY;
        float cellW = GetColumnWidth(displayCol);
        float cellH = RowHeightAt(displayRow);
        bool touch = _viewport.InputModality == InputModality.Touch;
        float inputH = touch ? MathF.Max(cellH, TouchEditorMinHeightPt) : cellH;
        float width = MathF.Max(cellW, MinEditorWidthPt);
        float x = _settledBodyBox.X + cellX;
        float y = _settledBodyBox.Y + cellY;

        Style portalStyle = global::Ravia.Style.Default with
        {
            Inset = new Edges(y, float.NaN, float.NaN, x),
            Width = Dimension.Px(width),
            Direction = FlexDirection.Column,
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            BorderRadius = Corners.All(4f),
            ShadowBlur = 8f,
            ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
        };
        _ = b.OpenOverlay(
            in portalStyle,
            OverlayPlacement.ViewportPoint,
            offsetPx: 0,
            dismissOnOutsideClick: true,
            trapFocus: true,
            occludesPointer: false,
            componentId: selfId.Value,
            stableKey: EditorOverlayKey,
            interaction: InteractionFlags.None,
            eventSlotId: EditorSlotId);

        bool hasError = _editError is not null;
        if (EditorTemplate.HasValue)
        {
            var ctx = new DataGridEditorContext(_editDataRow, _editDataCol, _editOldText, this);
            EditorTemplate.Invoke(ref b, in ctx, RaviaKeys.Combine(EditorOverlayKey, 1u));
            MarkEditorSeeded();
        }
        else
        {
            Style inputStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(inputH),
                Padding = new Edges(0f, 8f, 0f, 8f),
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderWidth = 2f,
                BorderColor = ColorToken.FromTheme(hasError ? ThemeColorId.Danger : ThemeColorId.Accent),
                BorderRadius = Corners.All(4f),
            };
            uint inputIdx = b.TextInputUtf8Sync(
                in inputStyle,
                _editSeedUtf8.AsSpan(0, _editSeedLength),
                applySyncUtf8: _editSeedPending,
                componentId: selfId.Value,
                stableKey: EditorInputKey,
                eventSlotId: EditorInputSlotId,
                applyDefaultFocusRing: false);
            b.SetAccessibilityLabel(inputIdx, selfId.Value, EditorInputKey, "Edit cell");
            if (hasError)
            {
                b.SetAccessibilityState(inputIdx, selfId.Value, EditorInputKey, AccessibilityStates.Invalid);
            }

            b.SetTestId(inputIdx, selfId.Value, EditorInputKey, "datagrid-editor");
            MarkEditorSeeded();
        }

        if (hasError)
        {
            Style errStyle = global::Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                Padding = new Edges(4f, 8f, 4f, 8f),
                FontSize = 12f,
                FontWeight = 500,
                TextColor = ColorToken.FromTheme(ThemeColorId.Danger),
            };
            uint errIdx = b.Text(in errStyle, $"{_editError}", selfId.Value, EditorErrorKey);
            b.SetAccessibilityRole(errIdx, selfId.Value, EditorErrorKey, AccessibilityRole.Status);
        }

        b.CloseOverlay();
    }

    /// <summary>First render of a freshly opened editor: the seed is applied and the edit's SortVersion baseline is taken.</summary>
    private void MarkEditorSeeded()
    {
        if (_editSeedPending)
        {
            _editSeedPending = false;
            _editSortVersion = SortVersion;
        }
    }

    /// <summary>Commits when the edited cell scrolled fully out of the body viewport (call before emitting the editor).</summary>
    private void CommitIfEditedCellScrolledOut(float scrollX, float scrollY, float bodyVpW, float bodyVpH)
    {
        if (!_editing || _editSeedPending)
        {
            return;
        }

        int displayRow = DisplayRowOf(_editDataRow);
        int displayCol = DisplayColOf(_editDataCol);
        float top = RowTop(displayRow) - scrollY;
        float left = GetColumnLeft(displayCol) - scrollX;
        if (top + RowHeightAt(displayRow) <= 0f || top >= bodyVpH || left + GetColumnWidth(displayCol) <= 0f || left >= bodyVpW)
        {
            CommitEditIfOpen();
        }
    }
}
