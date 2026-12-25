namespace Ravia.Controls;

/// <summary>
/// High-level composite tabs control pairing <see cref="TabBar"/> and swipeable <see cref="TabView"/>
/// with shared <c>@bind-SelectedIndex</c> / <c>@bind-SelectedId</c>, live 1:1 finger-swipe indicator
/// tracking, <see cref="StyleFlags.DisplayNone"/> keep-alive for stateful tab bodies, and RTL mirroring
/// (0 B steady-state GC).
/// </summary>
[RaviaStyleTarget("Tabs")]
public sealed class Tabs : RaviaComponent
{
    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.Tabs;

    private const uint RootKey = 0x5441_4252u; // 'TABR'
    private const uint TabBarCallSiteId = 1u;
    private const uint TabViewCallSiteId = 2u;

    private static readonly RaviaCallbackDelegate<int> s_onIndexChangedThunk = static (owner, idx) =>
        ((Tabs)owner).OnChildIndexChanged(idx);

    private static readonly RaviaCallbackDelegate<string?> s_onIdChangedThunk = static (owner, id) =>
        ((Tabs)owner).OnChildIdChanged(id);

    private readonly TabSwipeLink _swipeLink = new();
    private readonly RaviaCallback<int> _indexChangedCallback;
    private readonly RaviaCallback<string?> _idChangedCallback;

    /// <summary>Creates a <see cref="Tabs"/> composite control.</summary>
    public Tabs()
    {
        _indexChangedCallback = new RaviaCallback<int>(this, s_onIndexChangedThunk);
        _idChangedCallback = new RaviaCallback<string?>(this, s_onIdChangedThunk);
    }

    /// <summary>Ordered tab items.</summary>
    [Parameter]
    public IReadOnlyList<TabItem>? Items { get; set; }

    /// <summary>Zero-based active tab index.</summary>
    [Parameter]
    public int SelectedIndex { get; set; }

    /// <summary>Zero-GC callback invoked when the active tab index changes (supports <c>@bind-SelectedIndex</c>).</summary>
    [Parameter]
    public RaviaCallback<int> SelectedIndexChanged { get; set; }

    /// <summary>Optional active tab identifier matched against <see cref="TabItem.Id"/>.</summary>
    [Parameter]
    public string? SelectedId { get; set; }

    /// <summary>Zero-GC callback invoked when the active tab identifier changes (supports <c>@bind-SelectedId</c>).</summary>
    [Parameter]
    public RaviaCallback<string?> SelectedIdChanged { get; set; }

    /// <summary>Visual indicator style forwarded to <see cref="TabBar"/> (default <see cref="TabBarVariant.Underline"/>).</summary>
    [Parameter]
    public TabBarVariant Variant { get; set; } = TabBarVariant.Underline;

    /// <summary>Placement of the <see cref="TabBar"/> above or below <see cref="TabView"/> (default <see cref="TabPosition.Top"/>).</summary>
    [Parameter]
    public TabPosition Position { get; set; } = TabPosition.Top;

    /// <summary>When <c>true</c>, enables horizontal scrolling in <see cref="TabBar"/>.</summary>
    [Parameter]
    public bool Scrollable { get; set; }

    /// <summary>When <c>true</c> (default), enables horizontal swipe gestures in <see cref="TabView"/>.</summary>
    [Parameter]
    public bool SwipeEnabled { get; set; } = true;

    /// <summary>Optional horizontal spacing between slides in <see cref="TabView"/>.</summary>
    [Parameter]
    public float PageSpacing { get; set; }

    /// <summary>Templated tab body builder invoked with the <see cref="TabItem"/> by <c>in</c> reference (0 B GC).</summary>
    [Parameter]
    public RenderFragment<TabItem>? TabTemplate { get; set; }

    /// <summary>Optional index-based tab body builder used when <see cref="TabTemplate"/> is unset.</summary>
    [Parameter]
    public RenderFragment<int>? PageTemplate { get; set; }

    /// <summary>Optional custom header chip template forwarded to <see cref="TabBar"/>.</summary>
    [Parameter]
    public RenderFragment<TabItem>? HeaderTemplate { get; set; }

    /// <summary>When <c>true</c>, disables tab interaction.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Optional explicit accessibility label forwarded to <see cref="TabBar"/>.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional explicit <c>TestId</c> lookup key applied to the composite root.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>Tabs.variant</c> rules (distinct from domain <see cref="Variant"/>).</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>Internally composed <see cref="TabBar"/> (diagnostics and tests).</summary>
    internal TabBar? TabBarRef { get; private set; }

    /// <summary>Live finger-swipe progress shared between the composed <see cref="TabView"/> and <see cref="TabBar"/>.</summary>
    internal float? LiveSwipeProgress => _swipeLink.LiveProgress;

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        int activeIndex = ResolveSelectedIndex(Items);

        Style structuralRoot = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            MinHeight = Dimension.Px(0f),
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
            attachVisualEffect: true,
            out StyleOverride resolved);

        uint rootIdx = b.OpenBox(in rootStyle, selfId.Value, RootKey);
        ControlRootStyleHelper.ApplyChannels(ref b, rootIdx, in resolved);
        b.SetTestId(rootIdx, selfId.Value, RootKey, TestId);

        if (Position == TabPosition.Top)
        {
            RenderTabBar(ref b, selfId, activeIndex);
            RenderTabView(ref b, selfId, activeIndex, in resolved);
        }
        else
        {
            RenderTabView(ref b, selfId, activeIndex, in resolved);
            RenderTabBar(ref b, selfId, activeIndex);
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        _ = slotId;
        _ = e;
    }

    private void RenderTabBar(scoped ref FrameBuilder b, ComponentId selfId, int activeIndex)
    {
        if (!b.TryGetChild(selfId, TabBarCallSiteId, 0u, out TabBar? bar, out ComponentId barId))
        {
            bar = new TabBar { SuppressGlobalTargetStyle = true };
            barId = b.MountChild(selfId, TabBarCallSiteId, 0u, bar);
        }

        TabBarRef = bar;
        bool changed = false;
        if (!ReferenceEquals(bar.Items, Items)) { bar.Items = Items; changed = true; }
        if (bar.SelectedIndex != activeIndex) { bar.SelectedIndex = activeIndex; changed = true; }
        if (bar.SelectedIndexChanged != _indexChangedCallback) { bar.SelectedIndexChanged = _indexChangedCallback; changed = true; }
        if (!string.Equals(bar.SelectedId, SelectedId, StringComparison.Ordinal)) { bar.SelectedId = SelectedId; changed = true; }
        if (bar.SelectedIdChanged != _idChangedCallback) { bar.SelectedIdChanged = _idChangedCallback; changed = true; }
        if (bar.Variant != Variant) { bar.Variant = Variant; changed = true; }
        if (bar.Scrollable != Scrollable) { bar.Scrollable = Scrollable; changed = true; }
        if (bar.HeaderTemplate != HeaderTemplate) { bar.HeaderTemplate = HeaderTemplate; changed = true; }
        if (bar.Disabled != Disabled) { bar.Disabled = Disabled; changed = true; }
        if (bar.Unstyled != Unstyled) { bar.Unstyled = Unstyled; changed = true; }
        if (!string.Equals(bar.AriaLabel, AriaLabel, StringComparison.Ordinal)) { bar.AriaLabel = AriaLabel; changed = true; }
        bar.SuppressGlobalTargetStyle = true;
        bar.SwipeLink = _swipeLink;

        b.RenderChild(bar, barId, paramsChanged: changed, forceRender: HeaderTemplate.HasValue);
    }

    private void RenderTabView(scoped ref FrameBuilder b, ComponentId selfId, int activeIndex, in StyleOverride resolved)
    {
        if (!b.TryGetChild(selfId, TabViewCallSiteId, 0u, out TabView? view, out ComponentId viewId))
        {
            view = new TabView { SuppressGlobalTargetStyle = true };
            viewId = b.MountChild(selfId, TabViewCallSiteId, 0u, view);
        }

        StyleOverride viewStyle = default;
        if ((resolved.Mask & StyleOverrideMask.FlexGrow) != 0 && resolved.Values.FlexGrow > 0f)
        {
            viewStyle = StyleOverride.Empty.WithFlexGrow(1f);
        }

        bool changed = false;
        if (!ReferenceEquals(view.Items, Items)) { view.Items = Items; changed = true; }
        if (view.SelectedIndex != activeIndex) { view.SelectedIndex = activeIndex; changed = true; }
        if (view.SelectedIndexChanged != _indexChangedCallback) { view.SelectedIndexChanged = _indexChangedCallback; changed = true; }
        if (view.TabTemplate != TabTemplate) { view.TabTemplate = TabTemplate; changed = true; }
        if (view.PageTemplate != PageTemplate) { view.PageTemplate = PageTemplate; changed = true; }
        bool effectiveSwipe = SwipeEnabled && !Disabled;
        if (view.SwipeEnabled != effectiveSwipe) { view.SwipeEnabled = effectiveSwipe; changed = true; }
        if (MathF.Abs(view.PageSpacing - PageSpacing) > 0.01f) { view.PageSpacing = PageSpacing; changed = true; }
        if (view.Unstyled != Unstyled) { view.Unstyled = Unstyled; changed = true; }
        if (!view.Style.Equals(viewStyle)) { view.Style = viewStyle; changed = true; }
        view.SuppressGlobalTargetStyle = true;
        view.SwipeLink = _swipeLink;

        b.RenderChild(view, viewId, paramsChanged: changed, forceRender: TabTemplate.HasValue || PageTemplate.HasValue);
    }

    private void OnChildIndexChanged(int index)
    {
        IReadOnlyList<TabItem>? items = Items;
        if (items is null || (uint)index >= (uint)items.Count || items[index].IsDisabled)
        {
            return;
        }

        if (SelectedIndexChanged.HasValue && index != SelectedIndex)
        {
            SelectedIndexChanged.Invoke(index);
        }

        if (SelectedIdChanged.HasValue && !string.Equals(SelectedId, items[index].Id, StringComparison.Ordinal))
        {
            SelectedIdChanged.Invoke(items[index].Id);
        }
    }

    private void OnChildIdChanged(string? id)
    {
        IReadOnlyList<TabItem>? items = Items;
        if (items is null || id is null)
        {
            return;
        }

        for (int i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i].Id, id, StringComparison.Ordinal) && !items[i].IsDisabled)
            {
                OnChildIndexChanged(i);
                return;
            }
        }
    }

    private int ResolveSelectedIndex(IReadOnlyList<TabItem>? items)
    {
        if (items is null || items.Count == 0)
        {
            return 0;
        }

        if (SelectedId is not null || SelectedIdChanged.HasValue)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Id, SelectedId, StringComparison.Ordinal))
                {
                    return i;
                }
            }
        }

        return Math.Clamp(SelectedIndex, 0, items.Count - 1);
    }
}
