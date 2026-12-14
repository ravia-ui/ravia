using Ravia.Navigation;

namespace Ravia.Web;

/// <summary>
/// Built-in zero-reflection Tier-2 web adapters rendering <see cref="Link"/> and <see cref="NavLink"/>
/// as semantic <c>&lt;a href="..."&gt;</c> elements with <c>aria-current="page"</c>, <c>ActiveClass</c>,
/// <c>Replace</c>, <c>Disabled</c>, external-link pass-through, and zero-GC navigator observation.
/// </summary>
internal static class WebLinkAdapters
{
    internal const uint LinkStableKey = 0x4C4E_4B31u; // 'LNK1'
    internal const ushort LinkClickSlotId = 1;

    /// <summary>Renders a <see cref="Link"/> into <paramref name="b"/> as a semantic <c>&lt;a href&gt;</c>.</summary>
    public static void RenderLink(Link link, scoped ref WebTreeBuilder b, ComponentId selfId)
    {
        ResolveGoverningNavigators(
            link.Shell,
            link.Navigator,
            ref b,
            out ShellNavigationController? effectiveShell,
            out INavigator? effectiveNav);

        b.Host.RecordRenderedLinkNavigator(selfId, effectiveShell, effectiveNav);
        ObserveGoverningNavigators(ref b, effectiveShell, effectiveNav);

        string rawHref = link.To.Path;
        bool isSafeHref = IsSafeHref(rawHref);
        string? safeHref = isSafeHref ? rawHref : null;
        bool isExternal = isSafeHref && IsExternalHref(rawHref);
        bool isSpaLink = isSafeHref && !isExternal;
        bool replace = link.Replace || link.To.Replace;
        ushort eventSlotId = link.Disabled
            ? (ushort)0
            : (isSpaLink || link.OnClick.HasValue ? LinkClickSlotId : (ushort)0);

        ReadOnlySpan<byte> classHint = b.CurrentChildClassHint;
        WebUtf8Slice combinedClass = BuildAnchorClassSlice(
            b.Tree,
            classHint,
            activeClass: null,
            applyDefaultActive: false,
            isDisabled: link.Disabled);

        string? ariaLabel = !string.IsNullOrEmpty(link.AriaLabel) ? link.AriaLabel : link.Text;

        _ = b.OpenAnchorWithClassSlice(
            selfId.Value,
            LinkStableKey,
            combinedClass,
            safeHref,
            isSpaLink: isSpaLink,
            replace: replace,
            isActive: false,
            isDisabled: link.Disabled,
            eventSlotId: eventSlotId,
            target: null,
            ariaLabel: ariaLabel,
            testId: link.TestId);

        EmitLinkChildren(ref b, selfId, link.Icon, link.Text, link.ChildContent, hasActiveContent: false, activeContent: default, isActive: false);
        b.CloseElement();
    }

    /// <summary>Renders a <see cref="NavLink"/> into <paramref name="b"/> as a semantic <c>&lt;a href&gt;</c> with active state.</summary>
    public static void RenderNavLink(NavLink navLink, scoped ref WebTreeBuilder b, ComponentId selfId)
    {
        ResolveGoverningNavigators(
            navLink.Shell,
            navLink.Navigator,
            ref b,
            out ShellNavigationController? effectiveShell,
            out INavigator? effectiveNav);

        b.Host.RecordRenderedLinkNavigator(selfId, effectiveShell, effectiveNav);
        ObserveGoverningNavigators(ref b, effectiveShell, effectiveNav);

        string currentPath = navLink.Navigator is not null
            ? navLink.Navigator.CurrentPath
            : effectiveShell is not null
                ? effectiveShell.ActiveController.CurrentPath
                : effectiveNav is not null
                    ? effectiveNav.CurrentPath
                    : b.Host.BrowserHistory?.CurrentUrl ?? string.Empty;

        string rawHref = navLink.To.Path;
        bool isSafeHref = IsSafeHref(rawHref);
        string? safeHref = isSafeHref ? rawHref : null;
        bool isExternal = isSafeHref && IsExternalHref(rawHref);
        bool isSpaLink = isSafeHref && !isExternal;
        bool replace = navLink.Replace || navLink.To.Replace;

        bool isActive = isSpaLink && NavLinkPathMatcher.IsMatch(
            currentPath.AsSpan(),
            rawHref.AsSpan(),
            navLink.IsExact ? NavLinkMatch.Exact : NavLinkMatch.Prefix);

        bool hasActiveContent = navLink.ActiveContent.HasValue;
        bool applyDefaultActive = isActive && string.IsNullOrWhiteSpace(navLink.ActiveClass) && !hasActiveContent;
        ushort eventSlotId = navLink.Disabled
            ? (ushort)0
            : (isSpaLink || navLink.OnClick.HasValue ? LinkClickSlotId : (ushort)0);

        ReadOnlySpan<byte> classHint = b.CurrentChildClassHint;
        WebUtf8Slice combinedClass = BuildAnchorClassSlice(
            b.Tree,
            classHint,
            activeClass: isActive ? navLink.ActiveClass : null,
            applyDefaultActive: applyDefaultActive,
            isDisabled: navLink.Disabled);

        string? ariaLabel = !string.IsNullOrEmpty(navLink.AriaLabel) ? navLink.AriaLabel : navLink.Text;

        _ = b.OpenAnchorWithClassSlice(
            selfId.Value,
            LinkStableKey,
            combinedClass,
            safeHref,
            isSpaLink: isSpaLink,
            replace: replace,
            isActive: isActive,
            isDisabled: navLink.Disabled,
            eventSlotId: eventSlotId,
            target: null,
            ariaLabel: ariaLabel,
            testId: navLink.TestId);

        EmitLinkChildren(ref b, selfId, navLink.Icon, navLink.Text, navLink.ChildContent, hasActiveContent, navLink.ActiveContent, isActive);
        b.CloseElement();
    }

    private static void ObserveGoverningNavigators(
        scoped ref WebTreeBuilder b,
        ShellNavigationController? effectiveShell,
        INavigator? effectiveNav)
    {
        if (effectiveShell is IRaviaObservable obsShell)
        {
            b.Host.EnsureObservingNavigator(obsShell, effectiveShell, controller: null);
        }

        NavigationController? activeController = effectiveNav as NavigationController ?? effectiveShell?.ActiveController;
        if (effectiveNav is IRaviaObservable obsNav)
        {
            b.Host.EnsureObservingNavigator(obsNav, shell: null, activeController);
        }

        if (effectiveShell?.ActiveController is IRaviaObservable shellCtrlObs)
        {
            b.Host.EnsureObservingNavigator(shellCtrlObs, effectiveShell, effectiveShell.ActiveController);
        }
    }

    private static void ResolveGoverningNavigators(
        ShellNavigationController? explicitShell,
        INavigator? explicitNavigator,
        scoped ref WebTreeBuilder b,
        out ShellNavigationController? effectiveShell,
        out INavigator? effectiveNav)
    {
        if (explicitShell is not null)
        {
            effectiveShell = explicitShell;
        }
        else if (b.ComponentHost.TryReadCascadingValue(name: null, out ShellNavigationController? cascadedShell))
        {
            effectiveShell = cascadedShell;
        }
        else
        {
            effectiveShell = null;
        }

        if (explicitNavigator is not null)
        {
            effectiveNav = explicitNavigator;
        }
        else if (b.ComponentHost.TryReadCascadingValue(name: null, out INavigator? cascadedNav) && cascadedNav is not null)
        {
            effectiveNav = cascadedNav;
        }
        else if (effectiveShell is not null)
        {
            effectiveNav = effectiveShell.ActiveController;
        }
        else
        {
            effectiveNav = b.Host.NavigationController;
        }
    }

    private static void EmitLinkChildren(
        scoped ref WebTreeBuilder b,
        ComponentId selfId,
        RaviaIcon? icon,
        string? text,
        RenderFragment childContent,
        bool hasActiveContent,
        RenderFragment<bool> activeContent,
        bool isActive)
    {
        if (hasActiveContent)
        {
            b.InvokeFragment(in activeContent, in isActive);
            return;
        }

        if (icon.HasValue)
        {
            b.Icon(selfId.Value, RaviaKeys.Combine(LinkStableKey, 1u), "ravia-icon"u8, icon.Value);
        }

        if (!string.IsNullOrEmpty(text))
        {
            b.TextSpan(selfId.Value, RaviaKeys.Combine(LinkStableKey, 2u), $"{text}");
        }

        if (childContent.HasValue)
        {
            b.InvokeFragment(in childContent);
        }
    }

    private static WebUtf8Slice BuildAnchorClassSlice(
        WebNodeTree tree,
        ReadOnlySpan<byte> classHint,
        string? activeClass,
        bool applyDefaultActive,
        bool isDisabled)
    {
        int start = tree.Utf8Length;
        _ = tree.AppendUtf8("ravia-link"u8);

        if (!classHint.IsEmpty)
        {
            _ = tree.AppendUtf8(" "u8);
            _ = tree.AppendUtf8(classHint);
        }

        if (!string.IsNullOrWhiteSpace(activeClass))
        {
            _ = tree.AppendUtf8(" "u8);
            _ = tree.AppendString(activeClass);
        }
        else if (applyDefaultActive)
        {
            _ = tree.AppendUtf8(" ravia-link-active"u8);
        }

        if (isDisabled)
        {
            _ = tree.AppendUtf8(" ravia-link-disabled"u8);
        }

        return new WebUtf8Slice(start, tree.Utf8Length - start);
    }

    internal static bool IsSafeHref(string? href)
    {
        if (string.IsNullOrWhiteSpace(href))
        {
            return false;
        }

        ReadOnlySpan<char> trimmed = href.AsSpan().Trim();
        for (int i = 0; i < trimmed.Length; i++)
        {
            if (char.IsControl(trimmed[i]))
            {
                return false;
            }
        }

        return !trimmed.StartsWith("javascript:".AsSpan(), StringComparison.OrdinalIgnoreCase) &&
               !trimmed.StartsWith("vbscript:".AsSpan(), StringComparison.OrdinalIgnoreCase) &&
               !trimmed.StartsWith("data:".AsSpan(), StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsExternalHref(string href)
    {
        ReadOnlySpan<char> trimmed = href.AsSpan().Trim();
        return trimmed.StartsWith("http://".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("https://".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("mailto:".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("tel:".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("//".AsSpan(), StringComparison.Ordinal);
    }
}
