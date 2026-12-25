namespace Ravia.Controls;

/// <summary>
/// Virtualized drag-to-reorder list: rows are picked up by a grip handle (pointer) or a long-press (touch),
/// follow the pointer in a GPU-translated proxy while the other rows slide out of the way (GPU springs, no relayout),
/// edge-auto-scroll the viewport, and survive being virtualized out mid-drag. Fully keyboard operable
/// (<c>Space</c>/<c>Enter</c> grab, <c>↑</c>/<c>↓</c> move one step, <c>Escape</c> restore, <c>Alt+↑/↓</c> quick move).
/// </summary>
/// <typeparam name="TItem">Item type.</typeparam>
/// <remarks>
/// The list never mutates <see cref="Items"/>: apply each <see cref="ReorderEvent"/> from <see cref="OnReorder"/>
/// (e.g. <see cref="ReorderEvent.ApplyTo{T}(IList{T})"/>) and re-render. Provide <see cref="KeySelector"/> for stable
/// identity (focus, springs and drag sessions follow keys rather than indexes). 0 B steady-state GC, 0% idle CPU.
/// </remarks>
[RaviaStyleTarget("ReorderableList")]
public sealed partial class ReorderableList<TItem> : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.ReorderableList;

    private const uint ScrollKey = 0x524C_5343u; // 'RLSC'
    private const uint VirtualizeKey = 0x524C_5654u; // 'RLVT'
    private const uint ContentKey = 0x524C_434Fu; // 'RLCO'
    private const uint DropKey = 0x524C_4450u; // 'RLDP'
    private const uint ProxyKey = 0x524C_5058u; // 'RLPX'
    private const uint KeySalt = 0x524C_4B59u; // 'RLKY'
    private const uint WrapSalt = 0x524C_5752u; // 'RLWR'
    private const uint DragSalt = 0x524C_4447u; // 'RLDG'
    private const uint DisplaceSalt = 0x524C_4453u; // 'RLDS'
    private const uint HandleSalt = 0x524C_4844u; // 'RLHD'
    private const ushort RowSlotId = 1;
    private const ushort DragSlotId = 2;
    private const ushort DropSlotId = 3;

    private static readonly SpringConfig DisplaceSpring = new(stiffness: 700f, damping: 52f, mass: 1f, positionEpsilon: 0.5f, velocityEpsilon: 4f);

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private int _ensureVisibleIndex = -1;
    private int _ensureVisibleKey;

    /// <summary>Items to render (never mutated by the list).</summary>
    [Parameter]
    public IReadOnlyList<TItem>? Items { get; set; }

    /// <summary>Row template; receives the item, its index and drag state.</summary>
    [Parameter]
    public RenderFragment<ReorderableItemContext<TItem>> ItemTemplate { get; set; }

    /// <summary>Optional stable identity selector (strongly recommended); rows fall back to index identity.</summary>
    [Parameter]
    public Func<TItem, string>? KeySelector { get; set; }

    /// <summary>Zero-GC callback invoked when a move is committed (drop or keyboard step).</summary>
    [Parameter]
    public RaviaCallback<ReorderEvent> OnReorder { get; set; }

    /// <summary>Zero-GC callback invoked with the source index when a pointer drag starts.</summary>
    [Parameter]
    public RaviaCallback<int> OnReorderStart { get; set; }

    /// <summary>Zero-GC callback invoked with the source index when a drag (or keyboard grab) is cancelled.</summary>
    [Parameter]
    public RaviaCallback<int> OnReorderCancel { get; set; }

    /// <summary>How rows are picked up (default <see cref="ReorderTrigger.Auto"/>: handle on pointer, long-press on touch).</summary>
    [Parameter]
    public ReorderTrigger Trigger { get; set; }

    /// <summary>Logical side of the grip handle (default <see cref="ReorderHandlePosition.Trailing"/>; mirrors under RTL).</summary>
    [Parameter]
    public ReorderHandlePosition HandlePosition { get; set; }

    /// <summary>Optional per-row predicate; rows returning <c>false</c> cannot be dragged or keyboard-moved.</summary>
    [Parameter]
    public Func<TItem, int, bool>? CanDrag { get; set; }

    /// <summary>Estimated row height used before rows are measured (default <c>56</c>).</summary>
    [Parameter]
    public float EstimatedItemHeight { get; set; } = 56f;

    /// <summary>Rows rendered beyond the viewport on each side (default <c>4</c>).</summary>
    [Parameter]
    public int Overscan { get; set; } = 4;

    /// <summary>Change to discard cached row measurements (e.g. after replacing <see cref="Items"/> wholesale).</summary>
    [Parameter]
    public int ResetKey { get; set; }

    /// <summary>Height of the top/bottom auto-scroll zones in logical points (default <c>48</c>).</summary>
    [Parameter]
    public float AutoScrollEdgePt { get; set; } = 48f;

    /// <summary>Maximum auto-scroll speed in points per second (default <c>900</c>).</summary>
    [Parameter]
    public float AutoScrollMaxSpeed { get; set; } = 900f;

    /// <summary>When <c>true</c> (default), keyboard grabs/moves are announced through the accessibility announcer when supported.</summary>
    [Parameter]
    public bool AnnounceReorder { get; set; } = true;

    /// <summary>When <c>true</c>, reordering is disabled (rows still render).</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Optional accessibility label for the list.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>ReorderableList.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>True while a pointer drag is in progress.</summary>
    public bool IsDragging => _dragging;

    /// <summary>Source index of the active pointer drag (or keyboard grab), or <c>-1</c>.</summary>
    public int DragIndex => _dragging ? _from : _kbGrabbed ? _kbIndex : -1;

    /// <summary>Cancels an active pointer drag or keyboard grab (the row animates back; <see cref="OnReorderCancel"/> fires).</summary>
    public void CancelDrag()
    {
        if (_dragging)
        {
            FinishPointerDrag(cancelled: true);
        }
        else if (_kbGrabbed)
        {
            KeyboardRestore();
        }
    }

    private int Count => Items?.Count ?? 0;

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out ViewportInfo next) && !_viewport.Equals(next))
        {
            _viewport = next;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        if (_dragging || _autoScrollV != 0f)
        {
            SetScrollAutoVelocity(ScrollKey, 0f, 0f);
        }

        base.OnUnmount();
    }

    private uint KeyHash(int index)
    {
        if (KeySelector is { } selector && Items is { } items && (uint)index < (uint)items.Count)
        {
            string? key = selector(items[index]);
            if (key is not null)
            {
                return RaviaKeys.Combine(KeySalt, key.AsSpan());
            }
        }

        return RaviaKeys.Combine(KeySalt, index + 1);
    }

    private static uint WrapKey(uint keyHash) => RaviaKeys.Combine(WrapSalt, keyHash);

    private static uint DragKey(uint keyHash) => RaviaKeys.Combine(DragSalt, keyHash);

    private static uint DisplaceKey(uint keyHash) => RaviaKeys.Combine(DisplaceSalt, keyHash);

    private bool RowCanDrag(int index)
    {
        if (Disabled || Items is not { } items || (uint)index >= (uint)items.Count)
        {
            return false;
        }

        return CanDrag is not { } predicate || predicate(items[index], index);
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        switch (slotId)
        {
            case DragSlotId:
                HandleDragSourceEvent(in e);
                break;
            case DropSlotId:
                HandleDropTargetEvent(in e);
                break;
            case RowSlotId:
                if (e.Kind == UiEventKind.KeyDown)
                {
                    HandleRowKey(e.StableKey, (KeyCode)e.KeyCode, e.ModifierFlags);
                }
                else if (e.Kind == UiEventKind.Blur && _kbGrabbed)
                {
                    // Losing focus while grabbed keeps the moves already committed and ends the grab.
                    _kbGrabbed = false;
                    StateHasChanged();
                }

                break;
        }
    }

    private void HandleDragSourceEvent(in UiEvent e)
    {
        if (e.Kind == UiEventKind.DragStart)
        {
            if (!TryGetActiveDragPayload(out ReorderDragToken token) || token.ListId != Id.Value || !RowCanDrag(token.Index))
            {
                return;
            }

            BeginPointerDrag(token.Index, e.PointerY);
        }
        else if (e.Kind == UiEventKind.DragEnd && _dragging)
        {
            FinishPointerDrag(cancelled: e.IsRepeat);
        }
    }

    private void HandleDropTargetEvent(in UiEvent e)
    {
        switch (e.Kind)
        {
            case UiEventKind.DragCanAccept:
                SetDragCanAcceptResult(TryGetActiveDragPayload(out ReorderDragToken token) && token.ListId == Id.Value);
                break;
            case UiEventKind.DragEnter:
            case UiEventKind.DragOver:
                if (_dragging && float.IsFinite(e.PointerY))
                {
                    _pointerY = e.PointerY;
                    _pointerOutside = false;
                    StateHasChanged();
                }

                break;
            case UiEventKind.DragLeave:
                if (_dragging && !_pointerOutside)
                {
                    // The last pointer Y freezes once the pointer leaves the list: stop edge auto-scroll until it re-enters.
                    _pointerOutside = true;
                    StateHasChanged();
                }

                break;
        }
    }
}
