namespace Ravia.Navigation;

/// <summary>
/// Zero-GC animated stack navigation host rendering routes from a <see cref="NavigationController"/>,
/// cascading <see cref="INavigator"/> to descendant pages, preserving occluded route state under
/// <see cref="StyleFlags.DisplayNone"/>, driving GPU-only <see cref="VisualEffect"/> transitions
/// (0 <c>taffy</c> relayouts), and supporting platform-matched Back and iOS directional swipe-back gestures.
/// </summary>
public sealed partial class NavHost : RaviaComponent, IBackHandler, IEdgePanHandler
{
    private const uint HostBoxKey = 0x4E41_5648u; // 'NAVH'
    private const uint RouteCallSiteId = 1u;
    private const uint TransitionAnimKey = 0x4E56_5452u; // 'NVTR'
    private const uint CascadingNavCallSiteId = 2u;

    private static readonly SpringConfig TransitionSpring = new(stiffness: 340f, damping: 34f, mass: 1f, positionEpsilon: 0.002f);

    private NavigationController? _observedController;
    private uint _lastStartedTransitionGen;
    private bool _isSwipeCompletingPop;
    private float _cachedPaneWidth = 390f;
    private LayoutBox _cachedHostBox;
    private bool _hasHostBox;
    private AccessibilityPreferences _accessibility = AccessibilityPreferences.Default;

    /// <summary>Navigation controller owning the route stack.</summary>
    [Parameter]
    public NavigationController? Controller { get; set; }

    /// <summary>Platform transition and gesture style (defaults to <see cref="NavigationPlatformStyle.Auto"/>).</summary>
    [Parameter]
    public NavigationPlatformStyle PlatformStyle { get; set; } = NavigationPlatformStyle.Auto;

    /// <summary>
    /// When <c>true</c> (default), non-animating lower stack routes remain mounted under
    /// <see cref="StyleFlags.DisplayNone"/> so <see cref="ComponentHost"/> memoization preserves
    /// <c>&lt;ScrollView&gt;</c> offsets and local component state at ~0 CPU.
    /// </summary>
    [Parameter]
    public bool KeepInactiveRoutesMounted { get; set; } = true;

    /// <summary>Enables interactive iOS left-edge swipe-back gestures when running under Cupertino style (default <c>true</c>).</summary>
    [Parameter]
    public bool EnableSwipeBack { get; set; } = true;

    /// <summary>When <c>true</c>, pressing desktop <see cref="KeyCode.Escape"/> also pops the route stack (default <c>false</c>).</summary>
    [Parameter]
    public bool PopOnEscape { get; set; }

    /// <summary>
    /// When <c>true</c> (default), this <see cref="NavHost"/> actively handles system Back, Escape, and
    /// iOS swipe-back gestures. Set to <c>false</c> for hidden inactive branches inside <see cref="ShellNavHost"/>.
    /// </summary>
    [Parameter]
    public bool IsActive { get; set; } = true;

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <inheritdoc />
    public bool CanHandleBack => IsActive && Controller is { CanNavigateBack: true };

    /// <inheritdoc />
    public bool HandlesEscape => PopOnEscape;

    /// <inheritdoc />
    public bool HandleBack()
    {
        NavigationController? nav = Controller;
        if (!IsActive || nav is null || !nav.CanNavigateBack)
        {
            return false;
        }

        if (nav.IsLeaveGuardPending)
        {
            return true;
        }

        if (nav.CanDeactivateNow)
        {
            return nav.NavigateBack();
        }

        RunDeferredBack(nav);
        return true;
    }

    private void RunDeferredBack(NavigationController nav) =>
        RunAsync(() => nav.TryNavigateBackAsync().AsTask());

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        Observe(ref _observedController, Controller);
        RegisterBackHandler(this);
        RegisterEdgePanHandler(this);
        if (Bridge.TryGetService<UniversalLinkCoordinator>(out UniversalLinkCoordinator? coordinator))
        {
            _ = coordinator.EnsureBound(Bridge.DeepLinks);
        }
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (!ReferenceEquals(_observedController, Controller))
        {
            _observedController?.DetachAllMountedRoutes();
        }

        Observe(ref _observedController, Controller);
        if (!IsActive)
        {
            _swipeActive = false;
            _swipeCancelling = false;
            _swipeCancelJustReleased = false;
            _swipeProgress = 0f;
            _swipeVelocity = 0f;
            _isSwipeCompletingPop = false;
        }
    }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out AccessibilityPreferences next) &&
            next.PrefersReducedMotion != _accessibility.PrefersReducedMotion)
        {
            _accessibility = next;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _swipeActive = false;
        _swipeCancelling = false;
        _swipeCancelJustReleased = false;
        _swipeProgress = 0f;
        _swipeVelocity = 0f;
        _isSwipeCompletingPop = false;
        _observedController?.DetachAllMountedRoutes();
        UnregisterEdgePanHandler(this);
        UnregisterBackHandler(this);
        base.OnUnmount();
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style rootStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(0f),
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
            Direction = FlexDirection.Column,
        };
        Style.ApplyTo(ref rootStyle);

        uint hostNodeIdx = b.OpenBox(in rootStyle, selfId.Value, HostBoxKey);
        if (TryGetSettledLayoutBox(out LayoutBox settledBox, HostBoxKey) && settledBox.Width > 1f)
        {
            _cachedHostBox = settledBox;
            _cachedPaneWidth = settledBox.Width;
            _hasHostBox = true;
        }

        b.RegisterLayoutSettleWaiter(
            selfId,
            hostNodeIdx,
            _hasHostBox ? _cachedHostBox.Width : 0f,
            _hasHostBox ? _cachedHostBox.Height : 0f,
            HostBoxKey);

        NavigationController? nav = Controller;
        if (nav is null || nav.Depth == 0)
        {
            b.CloseBox();
            return;
        }

        INavigator navigator = nav;
        using CascadingValueScope<INavigator> navScope = b.PushCascadingValue(
            selfId,
            CascadingNavCallSiteId,
            0u,
            in navigator,
            name: null,
            isFixed: false);

        IReadOnlyList<NavStackEntry> entries = nav.Entries;
        int count = entries.Count;
        int topIndex = count - 1;
        NavStackEntry topEntry = entries[topIndex];

        NavTransitionDirection dir = nav.TransitionDirection;
        uint transGen = nav.TransitionGeneration;
        NavStackEntry? outgoing = nav.OutgoingEntry;

        bool isAnimating = false;
        float animProgress = 1f;
        NavTransitionKind effectiveKind = ResolveTransitionKind(nav.ActiveTransitionKind);

        if ((_swipeActive || _swipeCancelling) &&
            (!IsActive || count < 2 || topEntry.StableKey != _swipeTopEntryKey))
        {
            _swipeActive = false;
            _swipeCancelling = false;
            _swipeCancelJustReleased = false;
            _swipeTopEntryKey = 0u;
            _swipeProgress = 0f;
            _swipeVelocity = 0f;
        }

        if (_swipeActive)
        {
            // Keep 1:1 finger tracking even under PrefersReducedMotion (D7).
            animProgress = _swipeProgress;
            isAnimating = true;
            effectiveKind = NavTransitionKind.CupertinoSlide;
        }
        else if (dir != NavTransitionDirection.None && _accessibility.PrefersReducedMotion)
        {
            // Snap programmatic Push/Pop & swipe-commit transitions immediately (0 animation frames, 0.0% idle CPU).
            _swipeCancelling = false;
            _swipeCancelJustReleased = false;
            _isSwipeCompletingPop = false;
            _swipeVelocity = 0f;
            _lastStartedTransitionGen = transGen;
            nav.CompleteActiveTransition(transGen);
            dir = NavTransitionDirection.None;
            outgoing = null;
            animProgress = 1f;
            isAnimating = false;
        }
        else if (dir != NavTransitionDirection.None && effectiveKind != NavTransitionKind.None)
        {
            _swipeCancelling = false;
            _swipeCancelJustReleased = false;
            if (transGen != _lastStartedTransitionGen)
            {
                _lastStartedTransitionGen = transGen;
                if (_isSwipeCompletingPop)
                {
                    _isSwipeCompletingPop = false;
                    // Continue smoothly from the released swipe offset with velocity handoff.
                    b.SetSpringValue(selfId, TransitionAnimKey, _swipeProgress, in TransitionSpring);
                    if (MathF.Abs(_swipeVelocity) > 0.01f)
                    {
                        b.SetSpringVelocity(selfId, TransitionAnimKey, _swipeVelocity);
                    }

                    _swipeVelocity = 0f;
                }
                else
                {
                    b.SetSpringValue(selfId, TransitionAnimKey, 0f, in TransitionSpring);
                }
            }

            animProgress = b.UseSpring(selfId, TransitionAnimKey, 1f, in TransitionSpring, out isAnimating);
            if (!isAnimating)
            {
                nav.CompleteActiveTransition(transGen);
                dir = NavTransitionDirection.None;
                outgoing = null;
                animProgress = 1f;
            }
        }
        else if (_swipeCancelling)
        {
            if (_accessibility.PrefersReducedMotion)
            {
                _swipeCancelling = false;
                _swipeCancelJustReleased = false;
                _swipeVelocity = 0f;
                animProgress = 0f;
                isAnimating = false;
            }
            else
            {
                if (_swipeCancelJustReleased)
                {
                    _swipeCancelJustReleased = false;
                    b.SetSpringValue(selfId, TransitionAnimKey, _swipeProgress, in TransitionSpring);
                    if (MathF.Abs(_swipeVelocity) > 0.01f)
                    {
                        b.SetSpringVelocity(selfId, TransitionAnimKey, _swipeVelocity);
                    }

                    _swipeVelocity = 0f;
                }

                animProgress = b.UseSpring(selfId, TransitionAnimKey, 0f, in TransitionSpring, out isAnimating);
                effectiveKind = NavTransitionKind.CupertinoSlide;
                if (!isAnimating)
                {
                    _swipeCancelling = false;
                    animProgress = 0f;
                }
            }
        }

        // Determine which lower index (if any) is visible underneath an active push/swipe-back.
        int visibleUnderIndex = -1;
        if ((_swipeActive || _swipeCancelling) && count >= 2)
        {
            visibleUnderIndex = topIndex - 1;
        }
        else if (dir == NavTransitionDirection.Push && outgoing is null && count >= 2)
        {
            visibleUnderIndex = topIndex - 1;
        }

        // 1. Keep occluded lower stack entries mounted under DisplayNone (preserving ScrollView offsets & state).
        if (KeepInactiveRoutesMounted)
        {
            for (int i = 0; i < topIndex; i++)
            {
                if (i == visibleUnderIndex)
                {
                    continue;
                }

                RenderHiddenRoute(ref b, selfId, nav, entries[i]);
            }
        }
        else
        {
            uint secondaryKey = visibleUnderIndex >= 0
                ? entries[visibleUnderIndex].StableKey
                : outgoing?.StableKey ?? 0u;
            nav.DetachMountedRoutesExcept(topEntry.StableKey, secondaryKey);
        }

        // 2. Render active visible route(s) with GPU-only VisualEffect transforms (0 taffy relayouts).
        float paneW = _cachedPaneWidth > 1f ? _cachedPaneWidth : 390f;

        if (_swipeActive || _swipeCancelling)
        {
            // Interactive iOS swipe-back: top route is outgoing (source), lower route is incoming (destination) at reveal.
            float reveal = Math.Clamp(animProgress, 0f, 1f);
            uint swipeGen = transGen != 0u ? transGen : (topEntry.StableKey ^ 0x5357_4950u);
            bool heroActive = !_accessibility.PrefersReducedMotion && reveal > 0.001f && reveal < 0.999f;
            if (visibleUnderIndex >= 0)
            {
                var underFx = new VisualEffect(-0.30f * paneW * (1f - reveal), 0f, 1f, 1f, 1f);
                RenderVisibleRoute(ref b, selfId, nav, entries[visibleUnderIndex], in underFx, suppressInteraction: true, swipeGen, isOutgoing: false, heroProgress: reveal, heroTransitionActive: heroActive);
                EmitScrim(ref b, 0.18f * (1f - reveal));
            }

            var topFx = new VisualEffect(paneW * reveal, 0f, 1f, 1f, 1f);
            RenderVisibleRoute(ref b, selfId, nav, topEntry, in topFx, suppressInteraction: true, swipeGen, isOutgoing: true, heroProgress: reveal, heroTransitionActive: heroActive);
        }
        else if (dir == NavTransitionDirection.Push && effectiveKind != NavTransitionKind.None)
        {
            float p = Math.Clamp(animProgress, 0f, 1f);
            bool heroActive = !_accessibility.PrefersReducedMotion && p > 0.001f && p < 0.999f;
            NavStackEntry? underEntry = outgoing ?? (visibleUnderIndex >= 0 ? entries[visibleUnderIndex] : null);
            if (underEntry is not null)
            {
                VisualEffect underFx = effectiveKind == NavTransitionKind.CupertinoSlide
                    ? new VisualEffect(-0.30f * paneW * p, 0f, 1f, 1f, 1f)
                    : VisualEffect.Identity;
                RenderVisibleRoute(ref b, selfId, nav, underEntry, in underFx, suppressInteraction: true, transGen, isOutgoing: true, heroProgress: p, heroTransitionActive: heroActive);
                if (effectiveKind == NavTransitionKind.CupertinoSlide)
                {
                    EmitScrim(ref b, 0.18f * p);
                }
            }

            VisualEffect inFx = ComputeForwardEffect(effectiveKind, paneW, p);
            RenderVisibleRoute(ref b, selfId, nav, topEntry, in inFx, suppressInteraction: false, transGen, isOutgoing: false, heroProgress: p, heroTransitionActive: heroActive);
        }
        else if (dir == NavTransitionDirection.Pop && outgoing is not null && effectiveKind != NavTransitionKind.None)
        {
            float p = Math.Clamp(animProgress, 0f, 1f);
            bool heroActive = !_accessibility.PrefersReducedMotion && p > 0.001f && p < 0.999f;
            VisualEffect underFx = effectiveKind == NavTransitionKind.CupertinoSlide
                ? new VisualEffect(-0.30f * paneW * (1f - p), 0f, 1f, 1f, 1f)
                : VisualEffect.Identity;
            RenderVisibleRoute(ref b, selfId, nav, topEntry, in underFx, suppressInteraction: false, transGen, isOutgoing: false, heroProgress: p, heroTransitionActive: heroActive);
            if (effectiveKind == NavTransitionKind.CupertinoSlide)
            {
                EmitScrim(ref b, 0.18f * (1f - p));
            }

            VisualEffect outFx = ComputeForwardEffect(effectiveKind, paneW, 1f - p);
            RenderVisibleRoute(ref b, selfId, nav, outgoing, in outFx, suppressInteraction: true, transGen, isOutgoing: true, heroProgress: p, heroTransitionActive: heroActive);
        }
        else
        {
            VisualEffect identity = VisualEffect.Identity;
            RenderVisibleRoute(ref b, selfId, nav, topEntry, in identity, suppressInteraction: false, transGen, isOutgoing: false, heroProgress: 1f, heroTransitionActive: false);
        }

        b.CloseBox();
    }

    private NavigationPlatformStyle ResolvePlatformStyle()
    {
        if (PlatformStyle != NavigationPlatformStyle.Auto)
        {
            return PlatformStyle;
        }

        if (OperatingSystem.IsIOS())
        {
            return NavigationPlatformStyle.Cupertino;
        }

        if (OperatingSystem.IsAndroid())
        {
            return NavigationPlatformStyle.Material;
        }

        return NavigationPlatformStyle.Desktop;
    }

    private NavTransitionKind ResolveTransitionKind(NavTransitionKind requested)
    {
        if (requested != NavTransitionKind.Auto)
        {
            return requested;
        }

        return ResolvePlatformStyle() switch
        {
            NavigationPlatformStyle.Cupertino => NavTransitionKind.CupertinoSlide,
            NavigationPlatformStyle.Material => NavTransitionKind.MaterialFadeUp,
            _ => NavTransitionKind.DesktopFadeSlide,
        };
    }

    private static VisualEffect ComputeForwardEffect(NavTransitionKind kind, float paneWidth, float progress)
    {
        float inv = 1f - progress;
        return kind switch
        {
            NavTransitionKind.CupertinoSlide => new VisualEffect(paneWidth * inv, 0f, 1f, 1f, 1f),
            NavTransitionKind.MaterialFadeUp => new VisualEffect(0f, 28f * inv, 1f, 1f, progress),
            NavTransitionKind.DesktopFadeSlide => new VisualEffect(16f * inv, 0f, 1f, 1f, progress),
            _ => VisualEffect.Identity,
        };
    }

    private static void RenderHiddenRoute(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        NavigationController nav,
        NavStackEntry entry)
    {
        Style hiddenStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0f, 0f, 0f, 0f),
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Flags = StyleFlags.DisplayNone,
        };

        using InteractionSuppressionScope suppress = b.PushSuppressInteraction();
        using HeroRouteScope heroScope = b.PushHeroRouteLayer(0u, entry.StableKey, isOutgoing: false, progress: 1f, transitionActive: false);
        _ = b.OpenBox(in hiddenStyle);
        MountAndRenderEntry(ref b, selfId, nav, entry);
        b.CloseBox();
    }

    private static void RenderVisibleRoute(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        NavigationController nav,
        NavStackEntry entry,
        in VisualEffect effect,
        bool suppressInteraction,
        uint heroTransitionGen,
        bool isOutgoing,
        float heroProgress,
        bool heroTransitionActive)
    {
        Style layerStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0f, 0f, 0f, 0f),
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            Direction = FlexDirection.Column,
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };

        if (!effect.IsIdentity)
        {
            b.AttachVisualEffect(ref layerStyle, in effect);
        }

        using HeroRouteScope heroScope = b.PushHeroRouteLayer(
            heroTransitionGen,
            entry.StableKey,
            isOutgoing,
            heroProgress,
            heroTransitionActive);

        if (suppressInteraction)
        {
            using InteractionSuppressionScope suppress = b.PushSuppressInteraction();
            _ = b.OpenBox(in layerStyle);
            MountAndRenderEntry(ref b, selfId, nav, entry);
            b.CloseBox();
        }
        else
        {
            _ = b.OpenBox(in layerStyle);
            MountAndRenderEntry(ref b, selfId, nav, entry);
            b.CloseBox();
        }
    }

    private static void MountAndRenderEntry(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        NavigationController nav,
        NavStackEntry entry)
    {
        nav.BeginRenderEntry(entry.StableKey);
        try
        {
            if (!b.TryGetChild(selfId, RouteCallSiteId, entry.StableKey, out RaviaComponent? child, out ComponentId childId))
            {
                child = entry.CreateComponent(b.ActiveServices);
                childId = b.MountChild(selfId, RouteCallSiteId, entry.StableKey, child);
            }

            nav.AttachMountedRoute(entry.StableKey, child);
            b.RenderChild(child, childId, paramsChanged: false);
        }
        finally
        {
            nav.EndRenderEntry();
        }
    }

    private static void EmitScrim(scoped ref FrameBuilder b, float opacity)
    {
        float clamped = float.IsFinite(opacity) ? Math.Clamp(opacity, 0f, 1f) : 0f;
        Style scrimStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0f, 0f, 0f, 0f),
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Background = ColorToken.FromHexRgba(0x000000FFu),
        };
        var fx = new VisualEffect(0f, 0f, 1f, 1f, clamped);
        b.AttachVisualEffect(ref scrimStyle, in fx);
        _ = b.Box(in scrimStyle);
    }
}
