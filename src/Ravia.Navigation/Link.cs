namespace Ravia.Navigation;

/// <summary>
/// Zero-GC declarative navigation link supporting raw paths and compile-time generated <c>Routes.*</c>
/// targets, first-class <see cref="Text"/> and optional <see cref="Icon"/> alongside <see cref="ChildContent"/>,
/// <see cref="Replace"/> and cross-branch shell routing, <see cref="ICanDeactivate"/> leave-guard respect,
/// <see cref="AccessibilityRole.Link"/>, <see cref="CursorStyle.Pointer"/>, keyboard <c>Enter</c>/<c>Space</c>
/// activation, and <c>44 × 44 pt</c> touch targets.
/// </summary>
public sealed class Link : RaviaComponent
{
    internal const uint LinkKey = 0x4C4E_4B31u; // 'LNK1'
    internal const ushort ClickSlotId = 1;
    internal const float MinTouchTargetPt = 44f;

    private INavigator? _cascadedNavigator;
    private ShellNavigationController? _cascadedShell;
    private ViewportInfo _viewport = ViewportInfo.Create(1024f, 768f, 1f, SafeAreaInsets.Zero);
    private bool _isNavigating;

    /// <summary>Target route path or <see cref="RouteTarget"/> (implicitly converts from <see cref="string"/> and <c>Routes.*</c>).</summary>
    [Parameter]
    public RouteTarget To { get; set; }

    /// <summary>Optional label text styled directly from <see cref="Style"/> at <c>0 B</c> GC.</summary>
    [Parameter]
    public string? Text { get; set; }

    /// <summary>Optional leading monochrome <see cref="RaviaIcon"/> tinted with the resolved text color.</summary>
    [Parameter]
    public RaviaIcon? Icon { get; set; }

    /// <summary>Optional custom child markup rendered inside the link box.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>When <c>true</c>, replaces the active top route instead of pushing (respects <see cref="ICanDeactivate"/>).</summary>
    [Parameter]
    public bool Replace { get; set; }

    /// <summary>Optional transition kind overriding <see cref="RouteTarget.Transition"/> when not <see cref="NavTransitionKind.Auto"/>.</summary>
    [Parameter]
    public NavTransitionKind Transition { get; set; } = NavTransitionKind.Auto;

    /// <summary>
    /// When <c>true</c> and targeting another shell branch's <see cref="ShellBranch.InitialPath"/>,
    /// selects that branch via <see cref="ShellNavigationController.TrySelectBranchAsync"/> to preserve
    /// its drill-in stack instead of deep-link resetting it.
    /// </summary>
    [Parameter]
    public bool PreserveBranchStack { get; set; }

    /// <summary>
    /// When <c>true</c> (default) and <see cref="Replace"/> is <c>false</c>, clicking a link that already
    /// matches the active route path and query performs a <c>0 B</c> GC no-op instead of pushing a duplicate entry.
    /// </summary>
    [Parameter]
    public bool PreventDuplicatePush { get; set; } = true;

    /// <summary>When <c>true</c>, disables click/keyboard activation, dims opacity, and sets <see cref="AccessibilityStates.Disabled"/>.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Optional explicit <see cref="ShellNavigationController"/> override (useful in sibling shell chrome outside <see cref="ShellNavHost"/>).</summary>
    [Parameter]
    public ShellNavigationController? Shell { get; set; }

    /// <summary>Optional explicit <see cref="INavigator"/> override (falls back to cascaded <see cref="INavigator"/> or <see cref="ShellNavigationController.ActiveController"/>).</summary>
    [Parameter]
    public INavigator? Navigator { get; set; }

    /// <summary>Optional explicit accessible label (falls back to <see cref="Text"/>).</summary>
    [Parameter]
    public string? AriaLabel { get; set; }

    /// <summary>Optional test identifier for <c>Ravia.Testing</c> and E2E selectors.</summary>
    [Parameter]
    public string? TestId { get; set; }

    /// <summary>Optional compile-time style override bound from <c>Class="..."</c> or <c>Style="@..."</c>.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>Optional zero-GC callback invoked when the link is activated.</summary>
    [Parameter]
    public RaviaCallback OnClick { get; set; }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b) =>
        SyncLinkCascades(ref b, ref _cascadedNavigator, ref _cascadedShell, ref _viewport);

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        StyleOverride baseStyle = Style;
        StyleOverride activeNone = default;
        RenderLinkBox(
            ref b,
            selfId,
            in baseStyle,
            in activeNone,
            isActive: false,
            hasActiveContent: false,
            disabled: Disabled,
            modality: _viewport.InputModality,
            icon: Icon,
            text: Text,
            ariaLabel: AriaLabel,
            testId: TestId,
            childContent: ChildContent,
            activeContent: default);
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (Disabled || slotId != ClickSlotId || e.Kind != UiEventKind.Click)
        {
            return;
        }

        ActivateLink(
            this,
            ref _isNavigating,
            To,
            Replace,
            Transition,
            PreserveBranchStack,
            PreventDuplicatePush,
            Shell ?? _cascadedShell,
            Navigator,
            _cascadedNavigator,
            OnClick);
    }

    internal static bool SyncLinkCascades(
        scoped ref FrameBuilder b,
        ref INavigator? cascadedNav,
        ref ShellNavigationController? cascadedShell,
        ref ViewportInfo viewport)
    {
        bool changed = false;
        if (b.TryReadCascadingValue(name: null, out INavigator? nextNav))
        {
            if (!ReferenceEquals(cascadedNav, nextNav))
            {
                cascadedNav = nextNav;
                changed = true;
            }
        }
        else if (cascadedNav is not null)
        {
            cascadedNav = null;
            changed = true;
        }

        if (b.TryReadCascadingValue(name: null, out ShellNavigationController? nextShell))
        {
            if (!ReferenceEquals(cascadedShell, nextShell))
            {
                cascadedShell = nextShell;
                changed = true;
            }
        }
        else if (cascadedShell is not null)
        {
            cascadedShell = null;
            changed = true;
        }

        if (b.TryReadCascadingValue(name: null, out ViewportInfo nextViewport) && !viewport.Equals(nextViewport))
        {
            viewport = nextViewport;
            changed = true;
        }

        return changed;
    }

    internal static void RenderLinkBox(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        in StyleOverride baseStyle,
        in StyleOverride activeStyle,
        bool isActive,
        bool hasActiveContent,
        bool disabled,
        InputModality modality,
        RaviaIcon? icon,
        string? text,
        string? ariaLabel,
        string? testId,
        RenderFragment childContent,
        RenderFragment<bool> activeContent)
    {
        bool interactive = !disabled;
        bool hovered = interactive && b.IsHovered(selfId.Value, LinkKey);
        bool focused = interactive && b.ShouldShowFocusRing(selfId.Value, LinkKey);
        bool applyDefaultActive = isActive && !activeStyle.HasAny && !hasActiveContent;

        bool hasPerSideBorder = baseStyle.LayoutPatch.HasBorderSides ||
            (isActive && activeStyle.LayoutPatch.HasBorderSides);

        Style boxStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            GapColumn = 6f,
            Padding = new Edges(6f, 10f, 6f, 10f),
            BorderRadius = Corners.All(6f),
            Background = applyDefaultActive
                ? ColorToken.FromTheme(ThemeColorId.BadgeBackground)
                : hovered
                    ? ColorToken.FromTheme(ThemeColorId.SurfaceHover)
                    : ColorToken.Transparent,
            BorderWidth = hasPerSideBorder ? 0f : 1f,
            BorderColor = focused
                ? ColorToken.FromTheme(ThemeColorId.FocusRing)
                : applyDefaultActive
                    ? ColorToken.FromTheme(hovered ? ThemeColorId.Accent : ThemeColorId.BadgeBorder)
                    : ColorToken.Transparent,
            TextColor = ColorToken.FromTheme(applyDefaultActive ? ThemeColorId.BadgeText : ThemeColorId.TextPrimary),
            FontSize = 14f,
            FontWeight = applyDefaultActive ? (ushort)600 : (ushort)500,
            FlexShrink = 0f,
        };

        VisualEffect effect = VisualEffect.Identity;
        bool hasEffect = false;
        RaviaStyleMerge.Apply(ref boxStyle, ref effect, ref hasEffect, in baseStyle);

        if (isActive && activeStyle.HasAny)
        {
            RaviaStyleMerge.Apply(ref boxStyle, ref effect, ref hasEffect, in activeStyle);
        }
        else if (applyDefaultActive)
        {
            // Ensure WCAG-AA active tokens take precedence over inactive Class colors (e.g. text-secondary)
            // when no explicit ActiveStyle or ActiveContent is supplied. Keep BadgeBackground on hover
            // so Light theme maintains >= 4.5:1 contrast while strengthening the border.
            boxStyle.Background = ColorToken.FromTheme(ThemeColorId.BadgeBackground);
            boxStyle.TextColor = ColorToken.FromTheme(ThemeColorId.BadgeText);
            boxStyle.BorderColor = ColorToken.FromTheme(
                focused
                    ? ThemeColorId.FocusRing
                    : hovered
                        ? ThemeColorId.Accent
                        : ThemeColorId.BadgeBorder);
            if (!hasPerSideBorder)
            {
                boxStyle.BorderWidth = MathF.Max(boxStyle.BorderWidth, 1f);
            }

            boxStyle.FontWeight = 600;
        }

        if (focused)
        {
            bool customBorderColor = (baseStyle.Mask & StyleOverrideMask.BorderColor) != 0 ||
                (isActive && (activeStyle.Mask & StyleOverrideMask.BorderColor) != 0);
            if (!customBorderColor && !hasPerSideBorder)
            {
                boxStyle.BorderColor = ColorToken.FromTheme(ThemeColorId.FocusRing);
                if (boxStyle.BorderWidth < 1f)
                {
                    boxStyle.BorderWidth = 1f;
                }
            }
            else
            {
                boxStyle.ShadowSpread = MathF.Max(boxStyle.ShadowSpread, 2f);
                boxStyle.ShadowColor = ColorToken.FromTheme(ThemeColorId.FocusRing);
            }
        }

        if (modality == InputModality.Touch)
        {
            StyleOverrideMask combinedMask = baseStyle.Mask | (isActive ? activeStyle.Mask : StyleOverrideMask.None);
            if ((combinedMask & (StyleOverrideMask.Width | StyleOverrideMask.MinWidth)) == 0)
            {
                boxStyle.MinWidth = Dimension.Px(MinTouchTargetPt);
            }

            if ((combinedMask & (StyleOverrideMask.Height | StyleOverrideMask.MinHeight)) == 0)
            {
                boxStyle.MinHeight = Dimension.Px(MinTouchTargetPt);
            }
        }

        if (disabled)
        {
            effect.Opacity = Math.Clamp(effect.Opacity * 0.55f, 0f, 1f);
            hasEffect = true;
        }

        if (hasEffect && !effect.IsIdentity)
        {
            b.AttachVisualEffect(ref boxStyle, in effect);
        }

        InteractionFlags flags = interactive
            ? InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple
            : InteractionFlags.None;

        uint nodeIdx = b.OpenBox(
            in boxStyle,
            selfId.Value,
            LinkKey,
            flags,
            interactive ? ClickSlotId : ElementNode.NoEventSlot);

        if (nodeIdx != ElementNode.NoneIndex)
        {
            RaviaStyleMerge.ApplyNodeVisuals(ref b, nodeIdx, in baseStyle);
            RaviaStyleMerge.ApplyNodeFx(ref b, nodeIdx, in baseStyle);
            RaviaStyleMerge.ApplyNodeLayout(ref b, nodeIdx, in baseStyle);

            if (isActive && activeStyle.HasAny)
            {
                RaviaStyleMerge.ApplyNodeVisuals(ref b, nodeIdx, in activeStyle);
                RaviaStyleMerge.ApplyNodeFx(ref b, nodeIdx, in activeStyle);
                RaviaStyleMerge.ApplyNodeLayout(ref b, nodeIdx, in activeStyle);
            }

            bool explicitCursor = (baseStyle.NodeExt.Mask & NodeExtPatchMask.CursorStyle) != 0 ||
                (isActive && (activeStyle.NodeExt.Mask & NodeExtPatchMask.CursorStyle) != 0);
            if (interactive && !explicitCursor)
            {
                _ = b.TryAttachCursorStyle(nodeIdx, CursorStyle.Pointer);
            }

            b.SetAccessibilityRole(nodeIdx, selfId.Value, LinkKey, AccessibilityRole.Link);

            AccessibilityStates states = AccessibilityStates.None;
            if (disabled)
            {
                states |= AccessibilityStates.Disabled;
            }

            if (isActive)
            {
                states |= AccessibilityStates.Selected;
            }

            if (states != AccessibilityStates.None)
            {
                b.SetAccessibilityState(nodeIdx, selfId.Value, LinkKey, states);
            }

            string? label = !string.IsNullOrEmpty(ariaLabel) ? ariaLabel : text;
            b.SetAccessibilityLabel(nodeIdx, selfId.Value, LinkKey, label);
            b.SetTestId(nodeIdx, selfId.Value, LinkKey, testId);
        }

        if (hasActiveContent)
        {
            activeContent.Invoke(ref b, in isActive);
        }
        else
        {
            if (icon.HasValue)
            {
                float iconSize = Math.Clamp(boxStyle.FontSize, 12f, 20f);
                Style iconStyle = global::Ravia.Style.Default with
                {
                    Width = Dimension.Px(iconSize),
                    Height = Dimension.Px(iconSize),
                    TextColor = boxStyle.TextColor,
                    FlexShrink = 0f,
                };
                _ = b.Icon(in iconStyle, icon.Value);
            }

            if (!string.IsNullOrEmpty(text))
            {
                Style textStyle = global::Ravia.Style.Default with
                {
                    FontSize = boxStyle.FontSize,
                    FontWeight = boxStyle.FontWeight,
                    LineHeight = boxStyle.LineHeight,
                    TextColor = boxStyle.TextColor,
                    Flags = boxStyle.Flags & (StyleFlags.TextNoWrap | StyleFlags.TextEllipsis),
                };

                NodeExt textExt = NodeExt.Default;
                RaviaStyleMerge.ApplyNodeExt(ref textExt, in baseStyle);
                if (isActive && activeStyle.HasAny)
                {
                    RaviaStyleMerge.ApplyNodeExt(ref textExt, in activeStyle);
                }

                // Clear box-only NodeExt fields before emitting the text leaf.
                textExt.CustomAspectRatio = 0f;
                textExt.Flags &= ~(NodeExtFlags.HasCustomAspectRatio | NodeExtFlags.CursorStyleMask);

                if (!textExt.IsDefault)
                {
                    _ = b.Text(in textStyle, in textExt, $"{text}");
                }
                else
                {
                    _ = b.Text(in textStyle, $"{text}");
                }
            }

            if (childContent.HasValue)
            {
                childContent.Invoke(ref b);
            }
        }

        b.CloseBox();
    }

    internal static void ActivateLink(
        RaviaComponent owner,
        ref bool isNavigating,
        RouteTarget to,
        bool replace,
        NavTransitionKind transition,
        bool preserveBranchStack,
        bool preventDuplicatePush,
        ShellNavigationController? shell,
        INavigator? explicitNavigator,
        INavigator? cascadedNavigator,
        RaviaCallback onClick)
    {
        if (isNavigating)
        {
            return;
        }

        INavigator? nav = explicitNavigator ?? cascadedNavigator ?? shell?.ActiveController;
        if (nav?.IsLeaveGuardPending == true || shell?.IsTransitionPending == true)
        {
            return;
        }

        string targetPath = to.Path;
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            onClick.Invoke();
            return;
        }

        bool effectiveReplace = replace || to.Replace;
        NavTransitionKind effectiveTransition = transition != NavTransitionKind.Auto
            ? transition
            : to.Transition;

        // Zero-GC same-path duplicate-push check before any allocating RouteRegistry.TryMatch call.
        if (!effectiveReplace && preventDuplicatePush)
        {
            string activePath = explicitNavigator is not null
                ? explicitNavigator.CurrentPath
                : shell is not null
                    ? shell.ActiveController.CurrentPath
                    : nav?.CurrentPath ?? string.Empty;
            if (NavLinkPathMatcher.IsSameNormalizedPath(activePath.AsSpan(), targetPath.AsSpan()))
            {
                return;
            }
        }

        if (shell is not null && explicitNavigator is null)
        {
            if (!shell.Registry.TryMatch(targetPath, out _, out _, out RouteOptions targetOptions))
            {
                return;
            }

            int targetBranchIdx = shell.FindBranchIndex(targetOptions.BranchId);
            if (targetBranchIdx >= 0 && targetBranchIdx != shell.SelectedBranchIndex)
            {
                onClick.Invoke();
                if (preserveBranchStack &&
                    NavLinkPathMatcher.IsSameNormalizedPath(
                        shell.GetBranch(targetBranchIdx).InitialPath.AsSpan(),
                        targetPath.AsSpan()))
                {
                    if (shell.CanSelectBranchNow(targetBranchIdx))
                    {
                        _ = shell.TrySelectBranchSync(targetBranchIdx);
                    }
                    else
                    {
                        ValueTask<bool> switchTask = shell.TrySelectBranchAsync(targetBranchIdx);
                        if (!switchTask.IsCompletedSuccessfully)
                        {
                            TrackDeferredNavigation(owner, ref isNavigating, switchTask);
                        }
                    }

                    return;
                }

                ValueTask<bool> deepLinkTask = shell.NavigateDeepLinkAsync(targetPath, effectiveTransition);
                if (!deepLinkTask.IsCompletedSuccessfully)
                {
                    TrackDeferredNavigation(owner, ref isNavigating, deepLinkTask);
                }

                return;
            }

            nav = shell.ActiveController;
        }

        if (nav is null || !nav.CanMatch(targetPath))
        {
            return;
        }

        onClick.Invoke();

        if (effectiveReplace)
        {
            if (nav.CanDeactivateNow)
            {
                nav.Replace(targetPath, effectiveTransition);
                return;
            }

            ValueTask<bool> replaceTask = nav.TryReplaceAsync(targetPath, effectiveTransition);
            if (!replaceTask.IsCompletedSuccessfully)
            {
                TrackDeferredNavigation(owner, ref isNavigating, replaceTask);
            }

            return;
        }

        nav.Push(targetPath, effectiveTransition);
    }

    private static void TrackDeferredNavigation(
        RaviaComponent owner,
        ref bool isNavigating,
        ValueTask<bool> pending)
    {
        isNavigating = true;
        if (owner is Link link)
        {
            link.AwaitNavigation(pending);
        }
        else if (owner is NavLink navLink)
        {
            navLink.AwaitNavigation(pending);
        }
    }

    internal void AwaitNavigation(ValueTask<bool> pending)
    {
        RunAsync(async () =>
        {
            try
            {
                _ = await pending.ConfigureAwait(true);
            }
            finally
            {
                _isNavigating = false;
            }
        });
    }
}
