using Ravia.Bridge;

namespace Ravia.Controls;

/// <summary>
/// Tablet-first adaptive Master-Detail container: renders side-by-side panes on
/// <see cref="WindowSizeClass.Expanded"/> (and <see cref="WindowSizeClass.Medium"/> when
/// <see cref="ShowMasterOnMedium"/> is <c>true</c>), and collapses to a single animated pane on
/// <see cref="WindowSizeClass.Compact"/> while keeping <see cref="Master"/> mounted under
/// <see cref="StyleFlags.DisplayNone"/> (preserving <c>&lt;ScrollView&gt;</c> offsets) and handling
/// Back / <see cref="KeyCode.Escape"/> cleanly with 0 B steady-state GC.
/// </summary>
public sealed class SplitView : RaviaComponent, IBackHandler, IEdgePanHandler
{
    private const uint HostBoxKey = 0x5350_4C56u; // 'SPLV'
    private const uint SlideAnimKey = 0x5350_4C41u; // 'SPLA'
    private const float EdgeZoneWidthPt = 20f;
    private const float SwipeDismissThreshold = 0.35f;
    private const float SwipeDismissVelocityPtPerSec = 420f;
    private static readonly SpringConfig SlideSpring = new(stiffness: 340f, damping: 34f, mass: 1f, positionEpsilon: 0.002f);

    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private AccessibilityPreferences _accessibility = AccessibilityPreferences.Default;
    private LayoutBox _cachedHostBox;
    private float _cachedWidth = 400f;
    private float _cachedHeight;
    private float _lastViewportWidth = 1024f;
    private float _lastViewportHeight = 768f;
    private bool _hasSettledBox;
    private bool _springInitialized;
    private bool _swipeActive;
    private float _swipeProgress;
    private bool _swipeJustReleased;
    private float _releasedSwipeProgress;
    private float _releasedSwipeVelocity;

    /// <summary>Master list/navigation pane.</summary>
    [Parameter]
    public RenderFragment Master { get; set; }

    /// <summary>Detail pane displayed when <see cref="HasDetail"/> is <c>true</c>.</summary>
    [Parameter]
    public RenderFragment Detail { get; set; }

    /// <summary>Optional placeholder rendered in the right pane on wide viewports when <see cref="HasDetail"/> is <c>false</c>.</summary>
    [Parameter]
    public RenderFragment EmptyDetail { get; set; }

    /// <summary>True when a detail item is active.</summary>
    [Parameter]
    public bool HasDetail { get; set; }

    /// <summary>Zero-GC callback invoked when compact detail is dismissed via Back / Escape (supports <c>@bind-HasDetail</c>).</summary>
    [Parameter]
    public RaviaCallback<bool> HasDetailChanged { get; set; }

    /// <summary>Master pane width in logical points on two-pane layouts (default <c>320 pt</c>).</summary>
    [Parameter]
    public float MasterWidth { get; set; } = 320f;

    /// <summary>When <c>true</c> (default), <see cref="WindowSizeClass.Medium"/> renders two panes; when <c>false</c>, collapses like Compact.</summary>
    [Parameter]
    public bool ShowMasterOnMedium { get; set; } = true;

    /// <summary>When <c>true</c> (default), registers an <see cref="IBackHandler"/> while compact detail is shown.</summary>
    [Parameter]
    public bool EnableCompactBackButton { get; set; } = true;

    /// <summary>
    /// When <c>true</c> (default), splits Master and Detail cleanly across vertical foldable hinges/folds
    /// reported on <see cref="ViewportInfo.DisplayFeature"/> (when both halves are at least <c>200 pt</c> wide).
    /// </summary>
    [Parameter]
    public bool AvoidDisplayFold { get; set; } = true;

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    private bool IsTwoPane =>
        _viewport.SizeClass == WindowSizeClass.Expanded ||
        (_viewport.SizeClass == WindowSizeClass.Medium && ShowMasterOnMedium) ||
        TryGetVerticalFold(out _, out _);

    private bool TryGetVerticalFold(out float foldLocalLeft, out float foldWidth)
    {
        foldLocalLeft = 0f;
        foldWidth = 0f;
        if (!AvoidDisplayFold || !_viewport.HasDisplayFeature)
        {
            return false;
        }

        DisplayFeatureRect df = _viewport.DisplayFeature;
        if (df.Kind is not (DisplayFeatureKind.Fold or DisplayFeatureKind.Hinge))
        {
            return false;
        }

        float hostHeight = _hasSettledBox && _cachedHeight > 1f ? _cachedHeight : _lastViewportHeight;
        if (df.Width >= df.Height || df.Height < hostHeight * 0.5f)
        {
            return false;
        }

        float hostOriginX = _hasSettledBox ? _cachedHostBox.X : 0f;
        float hostWidth = _hasSettledBox && _cachedWidth > 1f ? _cachedWidth : _lastViewportWidth;
        float localLeft = df.X - hostOriginX;
        float width = MathF.Max(0f, df.Width);
        float rightHalf = hostWidth - (localLeft + width);
        if (localLeft < 200f || rightHalf < 200f)
        {
            return false;
        }

        foldLocalLeft = localLeft;
        foldWidth = width;
        return true;
    }

    /// <inheritdoc />
    public bool CanHandleBack => !IsTwoPane && HasDetail && EnableCompactBackButton;

    /// <inheritdoc />
    public bool HandlesEscape => true;

    /// <inheritdoc />
    public bool HandleBack()
    {
        if (!CanHandleBack)
        {
            return false;
        }

        HasDetailChanged.Invoke(false);
        return true;
    }

    /// <inheritdoc />
    public bool CanBeginEdgePan(float startX, float startY)
    {
        if (!CanHandleBack)
        {
            return false;
        }

        if (_hasSettledBox)
        {
            return startX >= _cachedHostBox.X &&
                startX <= _cachedHostBox.X + EdgeZoneWidthPt &&
                startY >= _cachedHostBox.Y &&
                startY <= _cachedHostBox.Y + _cachedHostBox.Height;
        }

        return startX >= 0f && startX <= EdgeZoneWidthPt;
    }

    /// <inheritdoc />
    public void OnEdgePanUpdate(float deltaX, float velocityX)
    {
        if (!CanHandleBack)
        {
            return;
        }

        float paneW = _cachedWidth > 1f ? _cachedWidth : 400f;
        _swipeActive = true;
        _swipeProgress = Math.Clamp(deltaX / paneW, 0f, 1f);
        StateHasChanged();
    }

    /// <inheritdoc />
    public void OnEdgePanEnd(float deltaX, float velocityX, bool cancelled)
    {
        if (!_swipeActive)
        {
            return;
        }

        float paneW = _cachedWidth > 1f ? _cachedWidth : 400f;
        float swipeFraction = Math.Clamp(deltaX / paneW, 0f, 1f);
        _swipeActive = false;
        _swipeJustReleased = true;
        _releasedSwipeProgress = 1f - swipeFraction;
        _releasedSwipeVelocity = -velocityX / paneW;

        if (!cancelled && (swipeFraction >= SwipeDismissThreshold || velocityX >= SwipeDismissVelocityPtPerSec))
        {
            HasDetailChanged.Invoke(false);
        }

        StateHasChanged();
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        RegisterBackHandler(this);
        RegisterEdgePanHandler(this);
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        UnregisterEdgePanHandler(this);
        UnregisterBackHandler(this);
        base.OnUnmount();
    }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        bool changed = false;
        if (b.TryReadCascadingValue(name: null, out ViewportInfo next) && !_viewport.Equals(next))
        {
            _viewport = next;
            changed = true;
        }

        if (b.TryReadCascadingValue(name: null, out AccessibilityPreferences nextA11y) &&
            nextA11y.PrefersReducedMotion != _accessibility.PrefersReducedMotion)
        {
            _accessibility = nextA11y;
            changed = true;
        }

        return changed;
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        if (b.ViewportWidth > 1f)
        {
            _lastViewportWidth = b.ViewportWidth;
        }

        if (b.ViewportHeight > 1f)
        {
            _lastViewportHeight = b.ViewportHeight;
        }

        if (TryGetSettledLayoutBox(out LayoutBox earlySettled, HostBoxKey) && earlySettled.Width > 1f)
        {
            _cachedHostBox = earlySettled;
            _cachedWidth = earlySettled.Width;
            _cachedHeight = earlySettled.Height;
            _hasSettledBox = true;
        }

        Style rootStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(0f),
            Direction = IsTwoPane ? FlexDirection.Row : FlexDirection.Column,
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
        };
        Style.ApplyTo(ref rootStyle);

        uint hostNodeIdx = b.OpenBox(in rootStyle, selfId.Value, HostBoxKey);
        if (TryGetSettledLayoutBox(out LayoutBox settled, HostBoxKey) && settled.Width > 1f)
        {
            _cachedHostBox = settled;
            _cachedWidth = settled.Width;
            _cachedHeight = settled.Height;
            _hasSettledBox = true;
        }

        b.RegisterLayoutSettleWaiter(
            selfId,
            hostNodeIdx,
            _hasSettledBox ? _cachedWidth : 0f,
            _hasSettledBox ? _cachedHeight : 0f,
            HostBoxKey);

        if (IsTwoPane)
        {
            // Keep compact spring synced cleanly so resizing to Compact starts at current HasDetail state.
            _swipeActive = false;
            _swipeJustReleased = false;
            b.SetSpringValue(selfId, SlideAnimKey, HasDetail ? 1f : 0f, in SlideSpring);
            _springInitialized = true;
            RenderTwoPane(ref b);
        }
        else
        {
            RenderCompactSinglePane(ref b, selfId);
        }

        b.CloseBox();
    }

    private void RenderTwoPane(scoped ref FrameBuilder b)
    {
        bool hasVerticalFold = TryGetVerticalFold(out float foldLocalLeft, out float foldWidth);
        float masterW;
        float dividerW;
        ColorToken dividerBg;
        if (hasVerticalFold)
        {
            masterW = foldLocalLeft;
            dividerW = MathF.Max(1f, foldWidth);
            dividerBg = foldWidth > 1f ? ColorToken.Transparent : ColorToken.FromTheme(ThemeColorId.BorderSubtle);
        }
        else
        {
            masterW = float.IsFinite(MasterWidth) && MasterWidth > 120f ? MasterWidth : 320f;
            if (_viewport.SizeClass == WindowSizeClass.Medium)
            {
                masterW = MathF.Min(masterW, 280f);
            }

            dividerW = 1f;
            dividerBg = ColorToken.FromTheme(ThemeColorId.BorderSubtle);
        }

        Style masterStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(masterW),
            FlexShrink = 0f,
            Height = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            MinHeight = Dimension.Px(0f),
        };
        _ = b.OpenBox(in masterStyle);
        if (Master.HasValue)
        {
            Master.Invoke(ref b);
        }

        b.CloseBox();

        Style divider = global::Ravia.Style.Default with
        {
            Width = Dimension.Px(dividerW),
            Height = Dimension.Percent(100f),
            FlexShrink = 0f,
            Background = dividerBg,
        };
        _ = b.Box(in divider);

        Style detailStyle = global::Ravia.Style.Default with
        {
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
            MinHeight = Dimension.Px(0f),
            Height = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
        };
        _ = b.OpenBox(in detailStyle);
        if (HasDetail && Detail.HasValue)
        {
            Detail.Invoke(ref b);
        }
        else if (EmptyDetail.HasValue)
        {
            EmptyDetail.Invoke(ref b);
        }

        b.CloseBox();
    }

    private void RenderCompactSinglePane(scoped ref FrameBuilder b, ComponentId selfId)
    {
        float target = HasDetail ? 1f : 0f;
        float progress;
        bool isAnimating;

        if (_swipeActive && HasDetail)
        {
            // Keep 1:1 finger tracking even under PrefersReducedMotion (D7).
            progress = Math.Clamp(1f - _swipeProgress, 0f, 1f);
            b.SetSpringValue(selfId, SlideAnimKey, progress, in SlideSpring);
            _springInitialized = true;
            isAnimating = true;
        }
        else if (_accessibility.PrefersReducedMotion)
        {
            _swipeJustReleased = false;
            b.SetSpringValue(selfId, SlideAnimKey, target, in SlideSpring);
            _springInitialized = true;
            progress = target;
            isAnimating = false;
        }
        else
        {
            if (!_springInitialized)
            {
                b.SetSpringValue(selfId, SlideAnimKey, target, in SlideSpring);
                _springInitialized = true;
            }
            else if (_swipeJustReleased)
            {
                _swipeJustReleased = false;
                b.SetSpringValue(selfId, SlideAnimKey, _releasedSwipeProgress, in SlideSpring);
                if (MathF.Abs(_releasedSwipeVelocity) > 0.01f)
                {
                    b.SetSpringVelocity(selfId, SlideAnimKey, _releasedSwipeVelocity);
                }
            }

            progress = Math.Clamp(b.UseSpring(selfId, SlideAnimKey, target, in SlideSpring, out isAnimating), 0f, 1f);
        }

        float paneW = _cachedWidth > 1f ? _cachedWidth : 400f;

        bool masterHidden = HasDetail && !isAnimating && progress >= 0.995f;
        Style masterStyle = global::Ravia.Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(0f, 0f, 0f, 0f),
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            Flags = masterHidden ? StyleFlags.DisplayNone : StyleFlags.None,
        };

        if (!masterHidden && progress > 0.005f)
        {
            var underFx = new VisualEffect(-0.25f * paneW * progress, 0f, 1f, 1f, 1f);
            b.AttachVisualEffect(ref masterStyle, in underFx);
        }

        if (masterHidden || HasDetail)
        {
            using InteractionSuppressionScope suppress = b.PushSuppressInteraction();
            _ = b.OpenBox(in masterStyle);
            if (Master.HasValue)
            {
                Master.Invoke(ref b);
            }

            b.CloseBox();
        }
        else
        {
            _ = b.OpenBox(in masterStyle);
            if (Master.HasValue)
            {
                Master.Invoke(ref b);
            }

            b.CloseBox();
        }

        bool showDetail = HasDetail || (isAnimating && progress > 0.005f);
        if (showDetail && Detail.HasValue)
        {
            Style detailStyle = global::Ravia.Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(0f, 0f, 0f, 0f),
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
                Direction = FlexDirection.Column,
            };

            if (progress < 0.995f)
            {
                var detailFx = new VisualEffect(paneW * (1f - progress), 0f, 1f, 1f, 1f);
                b.AttachVisualEffect(ref detailStyle, in detailFx);
            }

            if (!HasDetail)
            {
                using InteractionSuppressionScope suppress = b.PushSuppressInteraction();
                _ = b.OpenBox(in detailStyle);
                Detail.Invoke(ref b);
                b.CloseBox();
            }
            else
            {
                _ = b.OpenBox(in detailStyle);
                Detail.Invoke(ref b);
                b.CloseBox();
            }
        }
    }
}
