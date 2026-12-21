namespace Ravia;

public ref partial struct FrameBuilder
{
    /// <summary>
    /// Emits a monochrome <c>&lt;Icon&gt;</c> leaf node backed by a cached <see cref="RaviaIconAsset"/>
    /// (<c>0 B</c> steady-state GC after initial load), honoring explicit <paramref name="viewBoxOverride"/>
    /// and <paramref name="strokeWidthOverride"/> only when provided.
    /// </summary>
    public uint IconAsset(
        in Style style,
        RaviaIconAsset? asset,
        float? viewBoxOverride = null,
        float? strokeWidthOverride = null,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        RippleColorMode rippleColorMode = RippleColorMode.Auto) =>
        _state.IconAsset(
            in style,
            asset,
            viewBoxOverride,
            strokeWidthOverride,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            rippleColorMode);

    /// <summary>
    /// Active non-null <see cref="IServiceProvider"/> for the currently rendering component subtree
    /// (inheriting any ancestor <see cref="RaviaScopedAttribute"/> scope; 0 B steady-state GC).
    /// </summary>
    public IServiceProvider ActiveServices => _state.ComponentHost?.ActiveServices ?? EmptyServiceProvider.Instance;

    /// <summary>Resolves a required service from <see cref="ActiveServices"/> (zero reflection).</summary>
    public TService GetRequiredService<TService>(Type consumerType) =>
        RaviaServiceLookup.GetRequired<TService>(ActiveServices, consumerType);

    /// <summary>Resolves an optional service from <see cref="ActiveServices"/> (zero reflection).</summary>
    public TService? GetOptionalService<TService>() =>
        RaviaServiceLookup.GetOptional<TService>(ActiveServices);

    /// <summary>Resolves an optional value-type service from <see cref="ActiveServices"/>, returning <c>null</c> when unregistered.</summary>
    public TService? GetOptionalValueService<TService>()
        where TService : struct =>
        RaviaServiceLookup.GetOptionalValue<TService>(ActiveServices);

    /// <summary>Attempts to resolve <typeparamref name="TService"/> from <see cref="ActiveServices"/> without throwing.</summary>
    public bool TryGetService<TService>(
        [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TService value) =>
        RaviaServiceLookup.TryGet(ActiveServices, out value);

    /// <summary>Creates a child DI scope for mounting a <see cref="RaviaScopedAttribute"/> component.</summary>
    public RaviaServiceScopeHandle BeginComponentScope(ComponentId parentId)
    {
        _state.EnsureActive();
        if (_state.ComponentHost is null)
        {
            throw new InvalidOperationException("Cannot create a component DI scope without an attached IComponentHost.");
        }

        return _state.ComponentHost.BeginComponentScope(parentId);
    }

    /// <summary>Pushes <paramref name="scope"/>'s <see cref="IServiceProvider"/> as the active service scope during child construction.</summary>
    public void PushActiveScope(in RaviaServiceScopeHandle scope)
    {
        _state.EnsureActive();
        if (_state.ComponentHost is not null && scope.Services is { } scoped)
        {
            _state.ComponentHost.PushActiveServiceScope(scoped);
        }
    }

    /// <summary>Pops the active service scope previously pushed by <see cref="PushActiveScope"/>.</summary>
    public void PopActiveScope() => _state.ComponentHost?.PopActiveServiceScope();

    /// <summary>Mounts a newly constructed <see cref="RaviaScopedAttribute"/> child component and transfers ownership of <paramref name="scope"/> to the host.</summary>
    public ComponentId MountScopedChild(
        ComponentId parentId,
        uint callSiteId,
        uint stableKey,
        RaviaComponent instance,
        RaviaServiceScopeHandle scope)
    {
        _state.EnsureActive();
        if (_state.ComponentHost is null)
        {
            throw new InvalidOperationException("Cannot mount a scoped child component without an attached IComponentHost.");
        }

        return _state.ComponentHost.MountScopedChild(parentId, callSiteId, stableKey, instance, scope);
    }

    /// <summary>
    /// Reads the host's attached <see cref="ILocalization"/> and marks the currently rendering component
    /// for selective culture-epoch invalidation (0 B steady-state GC).
    /// </summary>
    public ILocalization? Localization
    {
        get
        {
            _state.ComponentHost?.NotifyLocalizationRead();
            return _state.ComponentHost?.Localization;
        }
    }

    /// <summary>
    /// Resolves a localized string for <paramref name="key"/> from the host's <see cref="ILocalization"/>
    /// (falling back to <paramref name="key"/> when unattached or missing) and records localization dependency (0 B GC).
    /// </summary>
    public string Localize(string key)
    {
        _state.ComponentHost?.NotifyLocalizationRead();
        ILocalization? loc = _state.ComponentHost?.Localization;
        return loc is not null ? loc[key] : (key ?? string.Empty);
    }

    /// <summary>
    /// Resolves pre-encoded UTF-8 localized bytes for <paramref name="key"/> directly from the host's
    /// <see cref="ILocalization"/> (or <see cref="ReadOnlySpan{T}.Empty"/> when missing/unattached) and
    /// records localization dependency (0 B GC).
    /// </summary>
    public ReadOnlySpan<byte> LocalizeUtf8(string key) =>
        TryLocalizeUtf8(key, out ReadOnlySpan<byte> utf8) ? utf8 : ReadOnlySpan<byte>.Empty;

    /// <summary>
    /// Attempts to resolve pre-encoded UTF-8 localized bytes for <paramref name="key"/> directly from
    /// the host's <see cref="ILocalization"/> and records localization dependency (0 B GC).
    /// </summary>
    public bool TryLocalizeUtf8(string key, out ReadOnlySpan<byte> utf8)
    {
        _state.ComponentHost?.NotifyLocalizationRead();
        ILocalization? loc = _state.ComponentHost?.Localization;
        if (loc is not null)
        {
            return loc.TryGetUtf8(key, out utf8);
        }

        utf8 = ReadOnlySpan<byte>.Empty;
        return false;
    }
}
