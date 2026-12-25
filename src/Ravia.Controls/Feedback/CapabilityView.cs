namespace Ravia.Controls;

/// <summary>
/// Zero-GC declarative capability gate and accessible preview/fallback surface for GPU-only views
/// (compute shaders, custom shaders, 3D viewports, GPU maps, and protected media) under
/// <c>M14</c> CPU rendering (<see cref="RenderCapabilities.None"/>).
/// </summary>
/// <remarks>
/// <para>
/// When <see cref="IsAvailable(RenderCapabilities)"/> evaluates to <c>true</c>, <see cref="ChildContent"/>
/// renders inside the styled outer container with full <see cref="StyleOverride"/> forwarding.
/// When unavailable, <see cref="ChildContent"/> is unmounted (invoking <see cref="RaviaComponent.OnUnmount"/>
/// on previously mounted GPU children with <c>0</c> GPU calls and <c>0</c> animation leases), while the
/// outer container keeps identical layout dimensions (<c>0.0 px</c> drift), announces status via a
/// non-focusable <see cref="AccessibilityRole.Status"/> + <see cref="AccessibilityStates.LivePolite"/> badge,
/// and preserves keyboard-focusable <see cref="FallbackActions"/>.
/// </para>
/// <para>
/// Whenever <see cref="IsProtectedContent"/> is <c>true</c> and the view is unavailable, both
/// <see cref="PreviewImage"/> and <see cref="PreviewContent"/> are unconditionally suppressed so protected
/// frames are never exposed through CPU readback.
/// </para>
/// </remarks>
[RaviaStyleTarget("CapabilityView")]
public sealed class CapabilityView : RaviaComponent
{
    private static readonly StyleOverride s_unavailableNormalVisual = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.SurfaceElevated))
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
        .WithBorderRadius(Corners.All(10f))
        .WithPadding(Edges.All(12f))
        .WithGapRow(8f)
        .WithJustifyContent(JustifyContent.Center);

    private static readonly StyleOverride s_unavailableHighContrastVisual = StyleOverride.Empty
        .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface))
        .WithBorderWidth(1f)
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
        .WithBorderRadius(Corners.All(10f))
        .WithPadding(Edges.All(12f))
        .WithGapRow(8f)
        .WithJustifyContent(JustifyContent.Center);

    /// <inheritdoc />
    public override StyleTargetId StyleTarget => RaviaControlStyleTargets.CapabilityView;

    private const uint RootKey = 0x4341_5056u;         // 'CAPV'
    private const uint StatusBadgeKey = 0x4341_5053u;  // 'CAPS'
    private const uint PreviewImageKey = 0x4341_5049u; // 'CAPI'

    private AccessibilityPreferences _a11y = AccessibilityPreferences.Default;

    /// <summary>GPU capability bitmask required to mount <see cref="ChildContent"/>.</summary>
    [Parameter]
    public RenderCapabilities RequiredCapabilities { get; set; } = RenderCapabilities.None;

    /// <summary>Explicit override forcing the unavailable fallback surface even when capabilities are present.</summary>
    [Parameter]
    public bool Unavailable { get; set; }

    /// <summary>
    /// Marks the guarded view as DRM / hardware-protected content. Requires non-empty GPU capabilities
    /// and unconditionally suppresses <see cref="PreviewImage"/> and <see cref="PreviewContent"/> whenever unavailable.
    /// </summary>
    [Parameter]
    public bool IsProtectedContent { get; set; }

    /// <summary>Heading text shown in the default unavailable surface and used as fallback accessible name.</summary>
    [Parameter]
    public string? Title { get; set; }

    /// <summary>Explanatory copy shown in the default unavailable surface.</summary>
    [Parameter]
    public string? Description { get; set; }

    /// <summary>Optional custom status pill label (defaults to <c>"CPU Fallback"</c> or <c>"Protected"</c>).</summary>
    [Parameter]
    public string? StatusBadgeText { get; set; }

    /// <summary>
    /// Optional programmatic static preview <see cref="ImageSource"/> shown when unavailable and not
    /// <see cref="IsProtectedContent"/> (ignored when <see cref="PreviewContent"/> is provided).
    /// </summary>
    [Parameter]
    public ImageSource PreviewImage { get; set; }

    /// <summary>Accessible alternative text attached to <see cref="PreviewImage"/>.</summary>
    [Parameter]
    public string? PreviewImageAlt { get; set; }

    /// <summary>When <c>true</c> (default), emits a non-focusable <see cref="AccessibilityRole.Status"/> live pill when unavailable.</summary>
    [Parameter]
    public bool AnnounceUnavailable { get; set; } = true;

    /// <summary>Optional explicit accessibility label attached to the outer <see cref="AccessibilityRole.Group"/>.</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional deterministic <c>TestId</c> lookup key attached to the outer container.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override forwarded to the outer container in both available and unavailable states.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional named style variant selector matched against stylesheet <c>CapabilityView.variant</c> rules.</summary>
    [Parameter]
    public StyleVariantId StyleVariant { get; set; }

    /// <summary>Optional public stylesheet class identifier bound from <c>Class="..."</c> by <c>Ravia.Compiler</c>.</summary>
    [Parameter]
    public StyleClassId PublicClass { get; set; }

    /// <summary>When <c>true</c>, strips visual defaults and application stylesheet rules while preserving structure, focus, semantics, and local <see cref="Style"/> overrides.</summary>
    [Parameter]
    public bool Unstyled { get; set; }

    /// <summary>GPU-dependent child view mounted only while <see cref="IsAvailable(RenderCapabilities)"/> is <c>true</c>.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>
    /// Optional declarative static preview subtree (e.g., <c>&lt;Image Src="asset://..." /&gt;</c>) rendered when
    /// unavailable and <see cref="IsProtectedContent"/> is <c>false</c>.
    /// </summary>
    [Parameter]
    public RenderFragment PreviewContent { get; set; }

    /// <summary>Optional keyboard-focusable fallback actions (buttons/links) rendered in the unavailable state.</summary>
    [Parameter]
    public RenderFragment FallbackActions { get; set; }

    /// <summary>Optional custom unavailable body replacing the default title/preview/description block.</summary>
    [Parameter]
    public RenderFragment FallbackContent { get; set; }

    /// <summary>Evaluates whether the guarded GPU view is active for <paramref name="activeCapabilities"/> (0 B GC).</summary>
    public bool IsAvailable(RenderCapabilities activeCapabilities) =>
        !Unavailable &&
        (!IsProtectedContent || activeCapabilities != RenderCapabilities.None) &&
        (RequiredCapabilities == RenderCapabilities.None ||
         (activeCapabilities & RequiredCapabilities) == RequiredCapabilities);

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b) =>
        ControlAccessibilityStyle.UpdatePreferences(ref b, ref _a11y);

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        RenderCapabilities effectiveCaps = b.IsHtmlFallback ? RenderCapabilities.None : b.ActiveCapabilities;
        bool available = IsAvailable(effectiveCaps);
        bool highContrast = ControlAccessibilityStyle.IsHighContrast(in _a11y);
        StyleOverride styleOverride = Style;

        Style structuralOuter = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            Overflow = OverflowMode.Clip,
        };
        StyleOverride visualDefaults = available
            ? StyleOverride.None
            : (highContrast ? s_unavailableHighContrastVisual : s_unavailableNormalVisual);

        Style outerStyle = ControlRootStyleHelper.ResolveRoot(
            ref b,
            in structuralOuter,
            in visualDefaults,
            in styleOverride,
            StyleVariant,
            PublicClass,
            Unstyled,
            StyleConditionFlags.None,
            suppressGlobalRules: false,
            attachVisualEffect: true,
            out StyleOverride resolved);

        if (!available)
        {
            ColorToken fallbackSurface = ColorToken.FromTheme(
                highContrast ? ThemeColorId.Surface : ThemeColorId.SurfaceElevated);
            if (!Unstyled)
            {
                if (!FallbackContent.HasValue && (outerStyle.Background.IsLiteral || !outerStyle.Background.IsVisible))
                {
                    outerStyle.Background = fallbackSurface;
                }
                else
                {
                    outerStyle.Background = b.ResolveFallbackFill(outerStyle.Background, fallbackSurface, fallbackSurface);
                }
            }

            ControlAccessibilityStyle.ApplyHighContrastBorder(ref outerStyle, in _a11y);
        }

        uint rootIdx = b.OpenBox(
            in outerStyle,
            selfId.Value,
            RootKey,
            InteractionFlags.None,
            ElementNode.NoEventSlot);
        ControlRootStyleHelper.ApplyChannels(
            ref b,
            rootIdx,
            in resolved,
            glassFallbackColor: highContrast ? ThemeColorId.Surface : ThemeColorId.SurfaceElevated,
            applyFxPatch: available,
            clearPerSideBorders: !available && highContrast);

        if (rootIdx != ElementNode.NoneIndex)
        {
            b.SetAccessibilityRole(rootIdx, selfId.Value, RootKey, AccessibilityRole.Group);
            string? groupLabel = !string.IsNullOrEmpty(AriaLabel)
                ? AriaLabel
                : (!string.IsNullOrEmpty(Title)
                    ? Title
                    : (IsProtectedContent
                        ? "Protected view"
                        : (!available ? "Unavailable view" : null)));
            if (groupLabel is not null)
            {
                b.SetAccessibilityLabel(rootIdx, selfId.Value, RootKey, groupLabel);
            }

            if (!string.IsNullOrEmpty(TestId))
            {
                b.SetTestId(rootIdx, selfId.Value, RootKey, TestId);
            }
        }

        if (available)
        {
            if (ChildContent.HasValue)
            {
                ChildContent.Invoke(ref b);
            }

            b.CloseBox();
            return;
        }

        if (FallbackContent.HasValue)
        {
            if (AnnounceUnavailable)
            {
                RenderStatusBadge(ref b, selfId);
            }

            FallbackContent.Invoke(ref b);
            RenderActionsRowIfPresent(ref b);
            b.CloseBox();
            return;
        }

        RenderDefaultFallbackBody(ref b, selfId);
        RenderActionsRowIfPresent(ref b);
        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        _ = slotId;
        _ = e;
    }

    private void RenderDefaultFallbackBody(scoped ref FrameBuilder b, ComponentId selfId)
    {
        Style headerRow = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            FlexWrap = FlexWrap.Wrap,
            GapColumn = 8f,
            GapRow = 4f,
            Width = Dimension.Percent(100f),
        };
        _ = b.OpenBox(in headerRow);

        Style titleStyle = global::Ravia.Style.Default with
        {
            FontSize = 14f,
            FontWeight = 700,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
        };
        if (!string.IsNullOrEmpty(Title))
        {
            _ = b.Text(in titleStyle, $"{Title}");
        }
        else if (IsProtectedContent)
        {
            _ = b.Text(in titleStyle, "Protected content unavailable"u8);
        }
        else
        {
            _ = b.Text(in titleStyle, "Hardware view unavailable"u8);
        }

        if (AnnounceUnavailable)
        {
            RenderStatusBadge(ref b, selfId);
        }

        b.CloseBox(); // headerRow

        Style bodyRow = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            GapColumn = 12f,
            Width = Dimension.Percent(100f),
            FlexShrink = 1f,
        };
        _ = b.OpenBox(in bodyRow);

        // Unconditionally suppress PreviewContent & PreviewImage when IsProtectedContent is true
        // so protected frames are never exposed through CPU readback.
        if (!IsProtectedContent)
        {
            if (PreviewContent.HasValue)
            {
                Style previewWrap = global::Ravia.Style.Default with
                {
                    Direction = FlexDirection.Column,
                    AlignItems = AlignItems.Center,
                    JustifyContent = JustifyContent.Center,
                    FlexShrink = 0f,
                };
                _ = b.OpenBox(in previewWrap);
                PreviewContent.Invoke(ref b);
                b.CloseBox();
            }
            else if (!PreviewImage.IsEmpty)
            {
                ImageSource previewSrc = PreviewImage;
                Style imgStyle = global::Ravia.Style.Default with
                {
                    Width = Dimension.Px(64f),
                    Height = Dimension.Px(64f),
                    BorderRadius = Corners.All(8f),
                    FlexShrink = 0f,
                };
                string alt = !string.IsNullOrEmpty(PreviewImageAlt)
                    ? PreviewImageAlt
                    : (!string.IsNullOrEmpty(Title) ? Title : "Static preview");
                _ = b.Image(
                    in imgStyle,
                    in previewSrc,
                    fitOverride: ImageFit.Contain,
                    placeholderBackground: ColorToken.FromTheme(ThemeColorId.Surface),
                    componentId: selfId.Value,
                    stableKey: PreviewImageKey,
                    interaction: InteractionFlags.None,
                    eventSlotId: ElementNode.NoEventSlot,
                    altText: alt);
            }
        }

        Style descStyle = global::Ravia.Style.Default with
        {
            FontSize = 12f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(0f),
        };
        if (!string.IsNullOrEmpty(Description))
        {
            _ = b.Text(in descStyle, $"{Description}");
        }
        else if (IsProtectedContent)
        {
            _ = b.Text(in descStyle, "Protected content requires hardware graphics playback."u8);
        }
        else
        {
            _ = b.Text(in descStyle, "GPU rendering is unavailable in built-in CPU mode."u8);
        }

        b.CloseBox(); // bodyRow
    }

    private void RenderStatusBadge(scoped ref FrameBuilder b, ComponentId selfId)
    {
        Style badgeStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            Padding = new Edges(3f, 8f, 3f, 8f),
            BorderRadius = Corners.All(999f),
            Background = ColorToken.FromTheme(ThemeColorId.BadgeBackground),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BadgeBorder),
            FlexShrink = 0f,
        };
        ControlAccessibilityStyle.ApplyHighContrastBorder(ref badgeStyle, in _a11y);

        uint badgeIdx = b.OpenBox(
            in badgeStyle,
            selfId.Value,
            StatusBadgeKey,
            InteractionFlags.None,
            ElementNode.NoEventSlot);

        if (badgeIdx != ElementNode.NoneIndex)
        {
            b.SetAccessibilityRole(badgeIdx, selfId.Value, StatusBadgeKey, AccessibilityRole.Status);
            b.SetAccessibilityState(badgeIdx, selfId.Value, StatusBadgeKey, AccessibilityStates.LivePolite);
            string badgeAria = !string.IsNullOrEmpty(StatusBadgeText)
                ? StatusBadgeText
                : (IsProtectedContent ? "Protected" : "CPU Fallback");
            b.SetAccessibilityLabel(badgeIdx, selfId.Value, StatusBadgeKey, badgeAria);
        }

        Style badgeTextStyle = global::Ravia.Style.Default with
        {
            FontSize = 11f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.BadgeText),
            Flags = StyleFlags.TextNoWrap,
        };
        if (!string.IsNullOrEmpty(StatusBadgeText))
        {
            _ = b.Text(in badgeTextStyle, $"{StatusBadgeText}");
        }
        else if (IsProtectedContent)
        {
            _ = b.Text(in badgeTextStyle, "Protected"u8);
        }
        else
        {
            _ = b.Text(in badgeTextStyle, "CPU Fallback"u8);
        }

        b.CloseBox();
    }

    private void RenderActionsRowIfPresent(scoped ref FrameBuilder b)
    {
        if (!FallbackActions.HasValue)
        {
            return;
        }

        Style actionsStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            FlexWrap = FlexWrap.Wrap,
            GapColumn = 8f,
            GapRow = 8f,
            Width = Dimension.Percent(100f),
        };
        _ = b.OpenBox(in actionsStyle);
        FallbackActions.Invoke(ref b);
        b.CloseBox();
    }
}
