using System.Text;

namespace Ravia.Controls;

/// <summary>
/// Non-generic popup surface contract implemented by generic picker controls
/// (<see cref="Autocomplete{TItem}"/> and <see cref="ComboBox{TItem}"/>) so popup
/// <see cref="AnimatedPresence"/> delegates live on non-generic <see cref="PickerThunks"/>
/// with zero open-generic <c>static readonly</c> fields or inline lambdas (Hot Reload <c>ENC0021</c>-safe).
/// </summary>
internal interface IPopupSurfaceOwner
{
    /// <summary>Renders the anchored popup body inside <see cref="AnimatedPresence"/>.</summary>
    void RenderPopupSurface(scoped ref FrameBuilder b, ComponentId selfId);

    /// <summary>Invoked when the popup's exit transition finishes.</summary>
    void OnPopupExitComplete();
}

/// <summary>
/// Non-generic static delegates, spring configs, and zero-GC helper routines shared across
/// generic and non-generic picker controls without introducing open-generic static fields (<c>ENC0021</c>).
/// </summary>
internal static class PickerThunks
{
    /// <summary>Shared chevron rotation spring config for picker triggers and disclosure headers.</summary>
    internal static readonly SpringConfig ChevronSpring = new(stiffness: 420f, damping: 32f, mass: 1f, positionEpsilon: 0.01f);

    /// <summary>Critically-damped disclosure body reveal spring config (~280 ms smooth height + fade transition, zero overshoot).</summary>
    internal static readonly SpringConfig DisclosureBodySpring = new(stiffness: 260f, damping: 32f, mass: 1f, positionEpsilon: 0.004f);

    /// <summary>
    /// Evaluates a disclosure animation value using either a timed cubic-Bézier tween (when
    /// <paramref name="transitionDurationMs"/> is specified; <c>&lt;= 0</c> snaps immediately)
    /// or spring physics (0 B steady-state GC, 0% idle CPU when settled).
    /// </summary>
    internal static float ResolveDisclosureAnimationValue(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        uint animKey,
        float target,
        float? transitionDurationMs,
        in SpringConfig defaultSpring,
        SpringConfig? transitionSpring,
        out bool isAnimating)
    {
        if (transitionDurationMs.HasValue)
        {
            float durSec = transitionDurationMs.Value > 0f ? transitionDurationMs.Value / 1000f : 0f;
            EasingCurve curve = EasingCurve.EaseInOut;
            return b.UseTween(selfId, animKey, target, durSec, in curve, out isAnimating);
        }

        SpringConfig cfg = transitionSpring ?? defaultSpring;
        return b.UseSpring(selfId, animKey, target, in cfg, out isAnimating);
    }

    /// <summary>
    /// Renders an animated collapsible disclosure body for <see cref="AccordionItem"/> and <see cref="Expander"/>
    /// using a height clip + subtle opacity/slide spring or timed tween (0 B steady-state GC, 0% idle CPU when settled).
    /// </summary>
    internal static void RenderAnimatedDisclosureBody(
        scoped ref FrameBuilder b,
        ComponentId selfId,
        uint bodySpringKey,
        uint bodyContentKey,
        bool isExpanded,
        bool keepContentAlive,
        float? transitionDurationMs,
        SpringConfig? transitionSpring,
        in StyleOverride groupBodyStyle,
        in StyleOverride itemBodyStyle,
        ref float measuredBodyHeight,
        in RenderFragment childContent)
    {
        if (!childContent.HasValue)
        {
            return;
        }

        float rawProgress = ResolveDisclosureAnimationValue(
            ref b,
            selfId,
            bodySpringKey,
            isExpanded ? 1f : 0f,
            transitionDurationMs,
            in DisclosureBodySpring,
            transitionSpring,
            out bool isAnimating);
        float progress = Math.Clamp(rawProgress, 0f, 1f);

        bool isVisiblyOpen = isExpanded || isAnimating || progress > 0.002f;
        if (!isVisiblyOpen && !keepContentAlive)
        {
            return;
        }

        bool isHidden = !isVisiblyOpen;
        bool isFullySettledOpen = isExpanded && !isAnimating && progress >= 0.998f;

        Style clipStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
            Flags = isHidden ? StyleFlags.DisplayNone : StyleFlags.None,
        };

        if (!isHidden && !isFullySettledOpen)
        {
            clipStyle = clipStyle with
            {
                Height = Dimension.Px(measuredBodyHeight * progress),
            };
        }

        _ = b.OpenBox(in clipStyle);

        Style innerStyle = global::Ravia.Style.Default with
        {
            Width = Dimension.Percent(100f),
            Direction = FlexDirection.Column,
            FlexShrink = 0f,
            Padding = new Edges(10f, 12f, 12f, 12f),
        };
        groupBodyStyle.ApplyTo(ref innerStyle);
        itemBodyStyle.ApplyTo(ref innerStyle);

        if (!isHidden && !isFullySettledOpen)
        {
            float slideY = -(1f - progress) * 6f;
            var revealFx = new VisualEffect(0f, slideY, 1f, 1f, progress);
            b.AttachVisualEffect(ref innerStyle, in revealFx);
        }

        uint innerIdx = b.OpenBox(in innerStyle);
        if (!isHidden)
        {
            LayoutBox settled = b.BeginLayoutBox(selfId, bodyContentKey, innerIdx);
            if (settled.Height > 0.5f)
            {
                measuredBodyHeight = settled.Height;
            }
        }

        childContent.Invoke(ref b);
        b.CloseBox();
        b.CloseBox();
    }

    /// <summary>Non-generic <see cref="RenderFragmentDelegate"/> dispatching to <see cref="IPopupSurfaceOwner.RenderPopupSurface"/>.</summary>
    internal static readonly RenderFragmentDelegate RenderPopupSurfaceThunk = static (owner, ref b, ownerId, _) =>
        ((IPopupSurfaceOwner)owner).RenderPopupSurface(ref b, ownerId);

    /// <summary>Non-generic <see cref="RaviaCallbackDelegate"/> dispatching to <see cref="IPopupSurfaceOwner.OnPopupExitComplete"/>.</summary>
    internal static readonly RaviaCallbackDelegate OnPopupExitCompleteThunk = static owner =>
        ((IPopupSurfaceOwner)owner).OnPopupExitComplete();

    /// <summary>Mounts or updates an <see cref="AnimatedPresence"/> child hosting an <see cref="IPopupSurfaceOwner"/> (0 B steady-state GC).</summary>
    internal static void RenderPopupPresence(
        scoped ref FrameBuilder b,
        IPopupSurfaceOwner owner,
        ComponentId selfId,
        uint callSiteId,
        bool isOpen,
        in RaviaCallback exitCallback)
    {
        if (!b.TryGetChild(selfId, callSiteId, 0u, out AnimatedPresence? presence, out ComponentId presenceId))
        {
            presence = new AnimatedPresence();
            presenceId = b.MountChild(selfId, callSiteId, 0u, presence);
        }

        bool changed = false;
        if (presence.Visible != isOpen)
        {
            presence.Visible = isOpen;
            changed = true;
        }

        if (!presence.Enter.Equals(PresenceTransition.ScaleFade))
        {
            presence.Enter = PresenceTransition.ScaleFade;
            changed = true;
        }

        if (!presence.Exit.Equals(PresenceTransition.ScaleFade))
        {
            presence.Exit = PresenceTransition.ScaleFade;
            changed = true;
        }

        if (presence.OnExitComplete != exitCallback)
        {
            presence.OnExitComplete = exitCallback;
            changed = true;
        }

        var fragment = new RenderFragment(owner, selfId, RenderPopupSurfaceThunk);
        if (presence.ChildContent != fragment)
        {
            presence.ChildContent = fragment;
            changed = true;
        }

        b.RenderChild(presence, presenceId, paramsChanged: changed, forceRender: true);
    }

    /// <summary>Encodes up to 40 UTF-16 characters of <paramref name="text"/> into <paramref name="buffer"/> with 0 B GC.</summary>
    internal static int EncodeUtf8Prefix(string? text, Span<byte> buffer)
    {
        if (string.IsNullOrEmpty(text) || buffer.IsEmpty)
        {
            return 0;
        }

        int len = Math.Min(text.Length, Math.Min(40, buffer.Length / 3));
        if (len <= 0)
        {
            return 0;
        }

        return Encoding.UTF8.GetBytes(text.AsSpan(0, len), buffer);
    }

    /// <summary>Encodes <paramref name="text"/> into <paramref name="stackBuf"/> when it fits, or rents a pooled array.</summary>
    internal static ReadOnlySpan<byte> EncodeUtf8(string? text, Span<byte> stackBuf, out byte[]? rented)
    {
        rented = null;
        if (string.IsNullOrEmpty(text))
        {
            return ReadOnlySpan<byte>.Empty;
        }

        int maxBytes = Encoding.UTF8.GetMaxByteCount(text.Length);
        if (maxBytes <= stackBuf.Length)
        {
            int written = Encoding.UTF8.GetBytes(text.AsSpan(), stackBuf);
            return stackBuf[..written];
        }

        rented = System.Buffers.ArrayPool<byte>.Shared.Rent(maxBytes);
        int len = Encoding.UTF8.GetBytes(text.AsSpan(), rented);
        return rented.AsSpan(0, len);
    }

    /// <summary>Returns an optional array rented by <see cref="EncodeUtf8"/>.</summary>
    internal static void ReturnRented(byte[]? rented)
    {
        if (rented is not null)
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <summary>
    /// Encodes a component's optional <paramref name="placeholder"/> into a reusable per-component UTF-8
    /// cache buffer (0 B steady-state GC, safe to pass to <see cref="FrameBuilder.TextInput"/> without
    /// <c>stackalloc</c> ref-escape errors).
    /// </summary>
    internal static ReadOnlySpan<byte> ResolvePlaceholderUtf8(
        string? placeholder,
        ref string? cachedSource,
        ref byte[]? cachedBytes,
        ref int cachedLen,
        ReadOnlySpan<byte> defaultUtf8)
    {
        if (placeholder is null)
        {
            return defaultUtf8;
        }

        if (placeholder.Length == 0)
        {
            return ReadOnlySpan<byte>.Empty;
        }

        if (!ReferenceEquals(cachedSource, placeholder))
        {
            int maxBytes = Encoding.UTF8.GetMaxByteCount(placeholder.Length);
            if (cachedBytes is null || cachedBytes.Length < maxBytes)
            {
                cachedBytes = new byte[Math.Max(32, maxBytes)];
            }

            cachedLen = Encoding.UTF8.GetBytes(placeholder.AsSpan(), cachedBytes);
            cachedSource = placeholder;
        }

        return cachedBytes.AsSpan(0, cachedLen);
    }
}
