namespace Ravia.Controls;

/// <summary>
/// Unconstrained generic radio group coordinating mutually exclusive <see cref="RadioButton{TValue}"/>
/// selections via a <see cref="ComponentId"/>-persisted <see cref="RadioGroupCoordinator{TValue}"/>
/// (immune to partial sibling memoization on hover), group-relative node-ordered selection-relative
/// keyboard arrow/<c>Home</c>/<c>End</c> navigation with RTL mirroring, and <see cref="AccessibilityRole.Group"/>
/// semantics (0 B steady-state GC).
/// </summary>
/// <typeparam name="TValue">Option value type (unconstrained so C# <c>enum</c>s work directly).</typeparam>
/// <remarks>
/// Comparisons use <see cref="EqualityComparer{T}.Default"/>, which is 100% zero-boxing in .NET 11 NativeAOT
/// for <c>enum</c>s, primitive value types, <see cref="string"/>, reference types (<c>class</c>/<c>record</c>),
/// and <c>record struct</c> / custom <c>struct : IEquatable&lt;T&gt;</c> types. A plain user <c>struct</c>
/// that does <b>not</b> implement <see cref="IEquatable{T}"/> falls back to <see cref="ValueType.Equals(object?)"/>
/// and allocates a boxed copy — prefer <c>enum</c> or <c>record struct</c> / <c>struct : IEquatable&lt;T&gt;</c>
/// for zero-GC custom value types.
/// </remarks>
[RaviaStyleTarget("RadioGroup")]
public sealed class RadioGroup<TValue> : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.RadioGroup;

    private const uint GroupKey = 0x5244_4750u; // 'RDGP'
    private const uint ScopeCascadeSite = 1u;

    private readonly RadioGroupCoordinator<TValue> _coordinator;
    private uint _scopeGen;
    private TValue _lastScopeValue = default!;
    private bool _lastScopeDisabled;
    private Orientation _lastScopeOrientation;
    private bool _lastScopeRtl;
    private bool _hasScope;

    /// <summary>Creates a <see cref="RadioGroup{TValue}"/> control.</summary>
    public RadioGroup()
    {
        _coordinator = new RadioGroupCoordinator<TValue>(this);
    }

    /// <summary>Currently selected option value.</summary>
    [Parameter]
    public TValue Value { get; set; } = default!;

    /// <summary>Zero-GC callback invoked when selection changes (supports <c>@bind-Value</c>).</summary>
    [Parameter]
    public RaviaCallback<TValue> ValueChanged { get; set; }

    /// <summary>Layout axis and arrow-key direction (default <see cref="Orientation.Vertical"/>).</summary>
    [Parameter]
    public Orientation Orientation { get; set; } = Orientation.Vertical;

    /// <summary>When <c>true</c>, disables all descendant <see cref="RadioButton{TValue}"/> items.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Optional explicit accessibility label for the radio group.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>RadioGroup.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Child content containing <see cref="RadioButton{TValue}"/> items.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Number of currently registered <see cref="RadioButton{TValue}"/> entries in this group.</summary>
    internal int RegisteredCount => _coordinator.Count;

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        bool isRtl = b.IsRtl;
        _coordinator.SyncGroupState(Value, Disabled);

        if (!_hasScope ||
            !EqualityComparer<TValue>.Default.Equals(_lastScopeValue, Value) ||
            _lastScopeDisabled != Disabled ||
            _lastScopeOrientation != Orientation ||
            _lastScopeRtl != isRtl)
        {
            _scopeGen++;
            _lastScopeValue = Value;
            _lastScopeDisabled = Disabled;
            _lastScopeOrientation = Orientation;
            _lastScopeRtl = isRtl;
            _hasScope = true;
        }

        bool isHorizontal = Orientation == Orientation.Horizontal;
        Style structuralRoot = global::Ravia.Style.Default with
        {
            Direction = isHorizontal ? FlexDirection.Row : FlexDirection.Column,
            AlignItems = isHorizontal ? AlignItems.Center : AlignItems.Stretch,
            GapRow = isHorizontal ? 0f : 6f,
            GapColumn = isHorizontal ? 12f : 0f,
            FlexWrap = isHorizontal ? FlexWrap.Wrap : FlexWrap.NoWrap,
        };
        StyleOverride localStyle = Style;
        Style rootStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralRoot,
            StyleOverride.None,
            in localStyle,
            StyleVariant,
            PublicClass,
            Unstyled,
            Disabled ? StyleConditionFlags.Disabled : StyleConditionFlags.None,
            suppressGlobalRules: false,
            attachVisualEffect: !Disabled,
            out StyleOverride resolved);

        if (Disabled)
        {
            ControlRootStyleHelper.AttachDisabledDim(ref b, ref rootStyle, in resolved);
        }

        uint rootIdx = b.OpenBox(in rootStyle, selfId.Value, GroupKey);
        ControlRootStyleHelper.ApplyChannels(ref b, rootIdx, in resolved);
        _coordinator.SetGroupRoot(rootIdx);
        b.SetAccessibilityRole(rootIdx, selfId.Value, GroupKey, AccessibilityRole.Group);
        b.SetAccessibilityState(rootIdx, selfId.Value, GroupKey, Disabled ? AccessibilityStates.Disabled : AccessibilityStates.None);
        b.SetFocusScope(rootIdx, selfId.Value, GroupKey, FocusScopeMode.Directional2D | FocusScopeMode.Wrap);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(rootIdx, selfId.Value, GroupKey, AriaLabel);
        }

        b.SetTestId(rootIdx, selfId.Value, GroupKey, TestId);

        var scope = new RadioGroupScope<TValue>(
            Value,
            Disabled,
            Orientation,
            isRtl,
            _coordinator,
            _scopeGen);

        using (b.PushCascadingValue(selfId, ScopeCascadeSite, 0u, in scope, name: null, isFixed: false))
        {
            if (ChildContent.HasValue)
            {
                ChildContent.Invoke(ref b);
            }
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _coordinator.Clear();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        _ = slotId;
        _ = e;
    }

    internal void NotifyValueSelected(TValue nextValue)
    {
        if (Disabled)
        {
            return;
        }

        if (!EqualityComparer<TValue>.Default.Equals(Value, nextValue))
        {
            ValueChanged.Invoke(nextValue);
        }
    }
}

/// <summary>
/// Value-type cascading scope passed from <see cref="RadioGroup{TValue}"/> to descendant
/// <see cref="RadioButton{TValue}"/> items with zero boxing and automatic memoization invalidation.
/// </summary>
internal readonly record struct RadioGroupScope<TValue>(
    TValue SelectedValue,
    bool GroupDisabled,
    Orientation Orientation,
    bool IsRtl,
    RadioGroupCoordinator<TValue>? Coordinator,
    uint Generation);

/// <summary>
/// Pre-allocated <see cref="ComponentId"/>-keyed radio item registry owned by <see cref="RadioGroup{TValue}"/>.
/// Never cleared on <see cref="RadioGroup{TValue}.Render"/> so clean memoized sibling
/// <see cref="RadioButton{TValue}"/> items remain registered when a single option is hovered (0 B steady-state GC).
/// </summary>
/// <remarks>
/// Items are ordered by their node offset RELATIVE to the group root node captured on the same frame the item
/// rendered (<c>itemRootIdx - groupRootIdx</c>). Because <see cref="RadioGroup{TValue}"/> always renders before any
/// descendant <see cref="RadioButton{TValue}"/> in the same frame, the relative offset of a freshly re-rendered item
/// is directly comparable with the stored offsets of clean memoized siblings, even after upstream node
/// insertions/removals shift every absolute <c>FrameArena</c> index. The group root is intentionally kept out of
/// <see cref="RadioGroupScope{TValue}"/> equality so upstream shifts never invalidate memoized buttons.
/// </remarks>
internal sealed class RadioGroupCoordinator<TValue>
{
    private readonly RadioGroup<TValue> _group;
    private RadioItemEntry[] _entries = new RadioItemEntry[8];
    private int _count;
    private TValue _currentValue = default!;
    private bool _groupDisabled;
    private uint _groupRootNodeIndex = ElementNode.NoneIndex;

    public RadioGroupCoordinator(RadioGroup<TValue> group)
    {
        _group = group;
    }

    public int Count => _count;

    /// <summary>Group root node index captured on the most recent <see cref="RadioGroup{TValue}"/> render.</summary>
    public uint GroupRootNodeIndex => _groupRootNodeIndex;

    public void SyncGroupState(TValue currentValue, bool groupDisabled)
    {
        _currentValue = currentValue;
        _groupDisabled = groupDisabled;
    }

    public void SetGroupRoot(uint groupRootNodeIndex) => _groupRootNodeIndex = groupRootNodeIndex;

    /// <summary>Returns the item's group-relative node offset for (<paramref name="ownerId"/>), or <c>-1</c> when unknown.</summary>
    internal long GetRelativeOffset(ComponentId ownerId)
    {
        for (int i = 0; i < _count; i++)
        {
            if (_entries[i].OwnerId.Value == ownerId.Value)
            {
                return _entries[i].RelativeOffset;
            }
        }

        return -1;
    }

    public void Upsert(ComponentId ownerId, uint stableKey, TValue value, bool disabled, uint nodeIndex)
    {
        if (!ownerId.IsValid)
        {
            return;
        }

        long relative = ComputeRelativeOffset(nodeIndex);
        for (int i = 0; i < _count; i++)
        {
            if (_entries[i].OwnerId.Value == ownerId.Value)
            {
                _entries[i].StableKey = stableKey;
                _entries[i].Value = value;
                _entries[i].Disabled = disabled;
                if (relative >= 0)
                {
                    _entries[i].RelativeOffset = relative;
                }

                return;
            }
        }

        if (_count == _entries.Length)
        {
            Array.Resize(ref _entries, _entries.Length * 2);
        }

        _entries[_count++] = new RadioItemEntry
        {
            OwnerId = ownerId,
            StableKey = stableKey,
            Value = value,
            Disabled = disabled,
            RelativeOffset = relative >= 0 ? relative : long.MaxValue,
        };
    }

    public void Remove(ComponentId ownerId)
    {
        for (int i = 0; i < _count; i++)
        {
            if (_entries[i].OwnerId.Value == ownerId.Value)
            {
                int last = _count - 1;
                for (int j = i; j < last; j++)
                {
                    _entries[j] = _entries[j + 1];
                }

                _entries[last] = default;
                _count = last;
                return;
            }
        }
    }

    public void SelectValue(TValue value)
    {
        if (_groupDisabled)
        {
            return;
        }

        _group.NotifyValueSelected(value);
    }

    public void NavigateByDelta(int delta)
    {
        if (_groupDisabled || _count == 0 || delta == 0)
        {
            return;
        }

        SortByRelativeOffset();
        int currentIdx = FindSelectedIndex();
        int cursor = currentIdx >= 0 ? currentIdx : (delta > 0 ? -1 : _count);

        for (int step = 0; step < _count; step++)
        {
            cursor = (cursor + delta + _count) % _count;
            if (!_entries[cursor].Disabled)
            {
                _group.NotifyValueSelected(_entries[cursor].Value);
                return;
            }
        }
    }

    public void NavigateEdge(bool last)
    {
        if (_groupDisabled || _count == 0)
        {
            return;
        }

        SortByRelativeOffset();
        int start = last ? _count - 1 : 0;
        int end = last ? -1 : _count;
        int step = last ? -1 : +1;
        for (int i = start; i != end; i += step)
        {
            if (!_entries[i].Disabled)
            {
                _group.NotifyValueSelected(_entries[i].Value);
                return;
            }
        }
    }

    public void Clear()
    {
        Array.Clear(_entries, 0, _count);
        _count = 0;
    }

    private int FindSelectedIndex()
    {
        EqualityComparer<TValue> comparer = EqualityComparer<TValue>.Default;
        for (int i = 0; i < _count; i++)
        {
            if (comparer.Equals(_entries[i].Value, _currentValue))
            {
                return i;
            }
        }

        return -1;
    }

    private long ComputeRelativeOffset(uint nodeIndex) =>
        nodeIndex == ElementNode.NoneIndex ||
        _groupRootNodeIndex == ElementNode.NoneIndex ||
        nodeIndex < _groupRootNodeIndex
            ? -1
            : (long)nodeIndex - _groupRootNodeIndex;

    private void SortByRelativeOffset()
    {
        // Zero-GC in-place stable insertion sort by group-relative node offset.
        for (int i = 1; i < _count; i++)
        {
            RadioItemEntry key = _entries[i];
            int j = i - 1;
            while (j >= 0 && _entries[j].RelativeOffset > key.RelativeOffset)
            {
                _entries[j + 1] = _entries[j];
                j--;
            }

            _entries[j + 1] = key;
        }
    }

    private struct RadioItemEntry
    {
        public ComponentId OwnerId;
        public uint StableKey;
        public TValue Value;
        public bool Disabled;
        public long RelativeOffset;
    }
}
