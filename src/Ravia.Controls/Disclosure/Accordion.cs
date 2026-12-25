namespace Ravia.Controls;

/// <summary>
/// Coordinated disclosure group hosting <see cref="AccordionItem"/> sections with single- or
/// multi-open semantics, native <see cref="FocusScopeMode.Directional2D"/> + <see cref="FocusScopeMode.Wrap"/>
/// header focus navigation (memoization-immune), and a <see cref="ComponentId"/>-persisted
/// <see cref="AccordionCoordinator"/> for <c>Home</c>/<c>End</c> and coordinated toggling (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("Accordion")]
public sealed class Accordion : RaviaComponent, IShortcutHandler
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.Accordion;

    private const uint GroupKey = 0x4143_4344u; // 'ACCD'
    private const uint ScopeCascadeSite = 1u;

    private readonly AccordionCoordinator _coordinator;
    private readonly HashSet<string> _expandedSet = new(StringComparer.Ordinal);
    private uint _scopeGen;
    private bool _lastAllowMultiple;
    private bool _lastDisabled;
    private string? _lastExpandedKey;
    private string? _lastActiveKey;
    private int _expandedSetVersion;
    private int _lastExpandedSetVersion = -1;
    private float? _lastTransitionDurationMs;
    private SpringConfig? _lastTransitionSpring;
    private bool _lastShowChevron = true;
    private StyleOverride _lastItemStyle;
    private StyleOverride _lastHeaderStyle;
    private StyleOverride _lastBodyStyle;
    private bool _hasScope;

    /// <summary>Creates an <see cref="Accordion"/> control.</summary>
    public Accordion()
    {
        _coordinator = new AccordionCoordinator(this);
    }

    /// <summary>When <c>true</c>, multiple <see cref="AccordionItem"/> sections may stay expanded concurrently.</summary>
    [Parameter]
    public bool AllowMultiple { get; set; }

    /// <summary>Expanded item key in single-open mode (supports <c>@bind-ExpandedKey</c>).</summary>
    [Parameter]
    public string? ExpandedKey { get; set; }

    /// <summary>Zero-GC callback invoked when the active expanded section changes in single-open mode (supports <c>@bind-ExpandedKey</c>).</summary>
    [Parameter]
    public RaviaCallback<string?> ExpandedKeyChanged { get; set; }

    /// <summary>Expanded item keys when <see cref="AllowMultiple"/> is <c>true</c> (supports <c>@bind-ExpandedKeys</c>).</summary>
    [Parameter]
    public IReadOnlyList<string>? ExpandedKeys { get; set; }

    /// <summary>Zero-GC callback invoked when expanded section keys change in multi-open mode (supports <c>@bind-ExpandedKeys</c>).</summary>
    [Parameter]
    public RaviaCallback<IReadOnlyList<string>> ExpandedKeysChanged { get; set; }

    /// <summary>When <c>true</c>, disables all descendant <see cref="AccordionItem"/> headers.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Optional explicit accessibility label for the accordion group.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key for <c>Ravia.Testing</c> and E2E drivers.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>Accordion.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>
    /// Optional expand/collapse animation duration in milliseconds cascaded to descendant
    /// <see cref="AccordionItem"/> sections. Set to <c>0</c> for instant snap; leave <c>null</c>
    /// to use spring physics (<see cref="TransitionSpring"/> or the default critically-damped spring).
    /// </summary>
    [Parameter]
    public float? TransitionDurationMs { get; set; }

    /// <summary>
    /// Optional spring physics configuration cascaded to descendant <see cref="AccordionItem"/> sections
    /// when <see cref="TransitionDurationMs"/> is <c>null</c>.
    /// </summary>
    [Parameter]
    public SpringConfig? TransitionSpring { get; set; }

    /// <summary>When <c>true</c> (default), displays the rotating chevron indicator on descendant headers unless overridden per item.</summary>
    [Parameter]
    public bool ShowChevron { get; set; } = true;

    /// <summary>Optional default card style override cascaded to all descendant <see cref="AccordionItem"/> containers (overridable per item via <see cref="AccordionItem.Style"/>).</summary>
    [Parameter]
    public StyleOverride ItemStyle { get; set; }

    /// <summary>Optional default header button style override cascaded to all descendant <see cref="AccordionItem"/> headers (overridable per item via <see cref="AccordionItem.HeaderStyle"/>).</summary>
    [Parameter]
    public StyleOverride HeaderStyle { get; set; }

    /// <summary>Optional default body container style override cascaded to all descendant <see cref="AccordionItem"/> bodies (overridable per item via <see cref="AccordionItem.BodyStyle"/>).</summary>
    [Parameter]
    public StyleOverride BodyStyle { get; set; }

    /// <summary>Child content containing <see cref="AccordionItem"/> sections.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Key of the currently active/navigated header (updated by <c>Focus</c>, <c>Home</c>, and <c>End</c>).</summary>
    public string? ActiveHeaderKey => _coordinator.ActiveHeaderKey;

    /// <summary>Number of currently mounted <see cref="AccordionItem"/> children.</summary>
    internal int RegisteredCount => _coordinator.Count;

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        SyncExpandedSetFromParameter();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _coordinator.Clear();
        _expandedSet.Clear();
        base.OnUnmount();
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        string? activeKey = _coordinator.ActiveHeaderKey;
        if (!_hasScope ||
            _lastAllowMultiple != AllowMultiple ||
            _lastDisabled != Disabled ||
            !string.Equals(_lastExpandedKey, ExpandedKey, StringComparison.Ordinal) ||
            !string.Equals(_lastActiveKey, activeKey, StringComparison.Ordinal) ||
            _lastExpandedSetVersion != _expandedSetVersion ||
            _lastTransitionDurationMs != TransitionDurationMs ||
            _lastTransitionSpring != TransitionSpring ||
            _lastShowChevron != ShowChevron ||
            !_lastItemStyle.Equals(ItemStyle) ||
            !_lastHeaderStyle.Equals(HeaderStyle) ||
            !_lastBodyStyle.Equals(BodyStyle))
        {
            _scopeGen++;
            _lastAllowMultiple = AllowMultiple;
            _lastDisabled = Disabled;
            _lastExpandedKey = ExpandedKey;
            _lastActiveKey = activeKey;
            _lastExpandedSetVersion = _expandedSetVersion;
            _lastTransitionDurationMs = TransitionDurationMs;
            _lastTransitionSpring = TransitionSpring;
            _lastShowChevron = ShowChevron;
            _lastItemStyle = ItemStyle;
            _lastHeaderStyle = HeaderStyle;
            _lastBodyStyle = BodyStyle;
            _hasScope = true;
        }

        Style structuralRoot = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            GapRow = 6f,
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

        uint rootIdx = b.BeginShortcutScope(in rootStyle, this, !Disabled, selfId.Value, GroupKey);
        ControlRootStyleHelper.ApplyChannels(ref b, rootIdx, in resolved);
        _coordinator.SetGroupRoot(rootIdx);
        b.SetFocusScope(rootIdx, selfId.Value, GroupKey, FocusScopeMode.Directional2D | FocusScopeMode.Wrap);
        b.SetAccessibilityRole(rootIdx, selfId.Value, GroupKey, AccessibilityRole.Group);
        if (!string.IsNullOrEmpty(AriaLabel))
        {
            b.SetAccessibilityLabel(rootIdx, selfId.Value, GroupKey, AriaLabel);
        }

        b.SetTestId(rootIdx, selfId.Value, GroupKey, TestId);

        var scope = new AccordionScope(_coordinator, Disabled, _scopeGen);
        using (b.PushCascadingValue(selfId, ScopeCascadeSite, 0u, in scope, name: null, isFixed: false))
        {
            if (ChildContent.HasValue)
            {
                ChildContent.Invoke(ref b);
            }
        }

        b.EndShortcutScope();
    }

    /// <inheritdoc />
    public bool TryHandleShortcut(
        KeyCode key,
        KeyModifiers modifiers,
        bool isRepeat,
        bool isTextInputFocused,
        KeyModifiers primaryModifier)
    {
        _ = isRepeat;
        _ = primaryModifier;
        if (Disabled || isTextInputFocused || modifiers != KeyModifiers.None || !_coordinator.HasFocusedHeader)
        {
            return false;
        }

        if (key == KeyCode.Home)
        {
            _coordinator.NavigateEdge(last: false);
            return true;
        }

        if (key == KeyCode.End)
        {
            _coordinator.NavigateEdge(last: true);
            return true;
        }

        return false;
    }

    internal bool IsKeyExpanded(string key) =>
        AllowMultiple
            ? _expandedSet.Contains(key)
            : string.Equals(ExpandedKey, key, StringComparison.Ordinal);

    internal void NotifyItemToggled(string key)
    {
        if (Disabled || string.IsNullOrEmpty(key))
        {
            return;
        }

        if (AllowMultiple)
        {
            if (!_expandedSet.Remove(key))
            {
                _expandedSet.Add(key);
            }

            _expandedSetVersion++;
            string[] snapshot = BuildExpandedKeysSnapshot();
            ExpandedKeys = snapshot;
            ExpandedKeysChanged.Invoke(snapshot);
            StateHasChanged();
            return;
        }

        string? next = string.Equals(ExpandedKey, key, StringComparison.Ordinal) ? null : key;
        ExpandedKey = next;
        ExpandedKeyChanged.Invoke(next);
        StateHasChanged();
    }

    internal void NotifyActiveHeaderChanged() => StateHasChanged();

    private void SyncExpandedSetFromParameter()
    {
        _expandedSet.Clear();
        IReadOnlyList<string>? keys = ExpandedKeys;
        if (keys is not null)
        {
            for (int i = 0; i < keys.Count; i++)
            {
                string? k = keys[i];
                if (!string.IsNullOrEmpty(k))
                {
                    _expandedSet.Add(k);
                }
            }
        }

        _expandedSetVersion++;
    }

    private string[] BuildExpandedKeysSnapshot()
    {
        if (_expandedSet.Count == 0)
        {
            return Array.Empty<string>();
        }

        string[] result = new string[_expandedSet.Count];
        int i = 0;
        foreach (string k in _expandedSet)
        {
            result[i++] = k;
        }

        return result;
    }
}

internal readonly record struct AccordionScope(
    AccordionCoordinator? Coordinator,
    bool GroupDisabled,
    uint Generation);

/// <summary>
/// <see cref="ComponentId"/>-persisted coordinator retaining mounted <see cref="AccordionItem"/> entries
/// across memoized frames and unregistering on <see cref="AccordionItem.OnUnmount"/> (0 B steady-state GC).
/// </summary>
internal sealed class AccordionCoordinator
{
    private readonly Accordion _accordion;
    private AccordionEntry[] _entries = new AccordionEntry[8];
    private int _count;
    private uint _groupRootNodeIndex = ElementNode.NoneIndex;
    private string? _activeHeaderKey;
    private ComponentId _focusedOwnerId;

    public AccordionCoordinator(Accordion accordion)
    {
        _accordion = accordion;
    }

    public int Count => _count;

    public string? ActiveHeaderKey => _activeHeaderKey;

    public bool HasFocusedHeader => _focusedOwnerId.IsValid;

    public void SetGroupRoot(uint rootNodeIndex) => _groupRootNodeIndex = rootNodeIndex;

    public bool IsExpanded(string key) => _accordion.IsKeyExpanded(key);

    public float? TransitionDurationMs => _accordion.TransitionDurationMs;

    public SpringConfig? TransitionSpring => _accordion.TransitionSpring;

    public bool ShowChevron => _accordion.ShowChevron;

    public StyleOverride ItemStyle => _accordion.ItemStyle;

    public StyleOverride HeaderStyle => _accordion.HeaderStyle;

    public StyleOverride BodyStyle => _accordion.BodyStyle;

    public void Upsert(ComponentId ownerId, string key, bool disabled, uint nodeIndex)
    {
        if (!ownerId.IsValid)
        {
            return;
        }

        long rel = ComputeRelativeOffset(nodeIndex);
        for (int i = 0; i < _count; i++)
        {
            if (_entries[i].OwnerId.Value == ownerId.Value)
            {
                _entries[i].Key = key;
                _entries[i].Disabled = disabled;
                if (rel >= 0)
                {
                    _entries[i].RelativeOffset = rel;
                }

                return;
            }
        }

        if (_count == _entries.Length)
        {
            Array.Resize(ref _entries, _entries.Length * 2);
        }

        _entries[_count++] = new AccordionEntry
        {
            OwnerId = ownerId,
            Key = key,
            Disabled = disabled,
            RelativeOffset = rel >= 0 ? rel : long.MaxValue,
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

    public void Toggle(string key)
    {
        SetActiveHeader(key);
        _accordion.NotifyItemToggled(key);
    }

    public void SetActiveHeader(string? key)
    {
        if (!string.Equals(_activeHeaderKey, key, StringComparison.Ordinal))
        {
            _activeHeaderKey = key;
            _accordion.NotifyActiveHeaderChanged();
        }
    }

    public void SetFocusedHeader(ComponentId ownerId, string key, bool focused)
    {
        if (focused)
        {
            _focusedOwnerId = ownerId;
            SetActiveHeader(key);
        }
        else if (_focusedOwnerId.Value == ownerId.Value)
        {
            _focusedOwnerId = ComponentId.None;
        }
    }

    public void NavigateEdge(bool last)
    {
        if (_count == 0)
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
                SetActiveHeader(_entries[i].Key);
                return;
            }
        }
    }

    public void Clear()
    {
        Array.Clear(_entries, 0, _count);
        _count = 0;
        _activeHeaderKey = null;
        _focusedOwnerId = ComponentId.None;
    }

    private long ComputeRelativeOffset(uint nodeIndex) =>
        nodeIndex == ElementNode.NoneIndex ||
        _groupRootNodeIndex == ElementNode.NoneIndex ||
        nodeIndex < _groupRootNodeIndex
            ? -1
            : (long)nodeIndex - _groupRootNodeIndex;

    private void SortByRelativeOffset()
    {
        for (int i = 1; i < _count; i++)
        {
            AccordionEntry entry = _entries[i];
            int j = i - 1;
            while (j >= 0 && _entries[j].RelativeOffset > entry.RelativeOffset)
            {
                _entries[j + 1] = _entries[j];
                j--;
            }

            _entries[j + 1] = entry;
        }
    }

    private struct AccordionEntry
    {
        public ComponentId OwnerId;
        public string Key;
        public bool Disabled;
        public long RelativeOffset;
    }
}
