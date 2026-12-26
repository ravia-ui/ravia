using System.Diagnostics.CodeAnalysis;

namespace Ravia.WebGpu;

public sealed partial class RaviaWebGpuHost
{
    private WebGpuAppearanceService? _appearanceService;
    private int _paletteOnlyRedrawCount;
    private bool _hasDirectBasePalette;
    private ThemePalette _directBasePalette;

    /// <summary>Currently active immutable <see cref="IStyleProvider"/> on this host, or <c>null</c> when unstyled.</summary>
    public IStyleProvider? ActiveStyleProvider => _componentHost.ActiveStyleProvider;

    /// <summary>Attached <see cref="IAppearanceService"/> configured via <see cref="ConfigureAppearance"/>, or <c>null</c> when unconfigured.</summary>
    public IAppearanceService? Appearance => _appearanceService;

    /// <summary>Cumulative count of O(1) zero-relayout palette/theme GPU redraws completed by this host.</summary>
    public int PaletteOnlyRedrawCount => _paletteOnlyRedrawCount;

    /// <summary>
    /// Attaches or clears the active <see cref="IStyleProvider"/> directly when <see cref="Appearance"/> is not configured (0 B GC).
    /// Throws <see cref="InvalidOperationException"/> when <see cref="ConfigureAppearance"/> manages appearance on this host.
    /// </summary>
    public void AttachStyleProvider(IStyleProvider? provider, StyleImpact impact = StyleImpact.Full)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_appearanceService is not null)
        {
            throw new InvalidOperationException(
                "Cannot call AttachStyleProvider while Appearance is configured; switch systems via Appearance.SetDesignSystem(...).");
        }

        if (ReferenceEquals(_componentHost.ActiveStyleProvider, provider))
        {
            return;
        }

        ApplyDirectProviderPaletteOverride(provider, impact);
        _componentHost.AttachStyleProvider(provider, impact);
        ApplyPostStyleInvalidationFlags(impact);
        if (NeedsFrame)
        {
            NotifyWakeup();
        }
    }

    /// <summary>
    /// Switches the active <see cref="IStyleProvider"/> directly via <see cref="StyleImpactClassifier.ClassifyProviderSwitch"/>
    /// when <see cref="Appearance"/> is not configured (0 B GC). Throws <see cref="InvalidOperationException"/> when
    /// <see cref="ConfigureAppearance"/> manages appearance on this host.
    /// </summary>
    public StyleImpact SwitchStyleProvider(IStyleProvider? provider)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_appearanceService is not null)
        {
            throw new InvalidOperationException(
                "Cannot call SwitchStyleProvider while Appearance is configured; switch systems via Appearance.SetDesignSystem(...).");
        }

        StyleImpact impact = _componentHost.SwitchStyleProvider(provider);
        if (impact == StyleImpact.None)
        {
            return StyleImpact.None;
        }

        ApplyDirectProviderPaletteOverride(provider, impact);
        ApplyPostStyleInvalidationFlags(impact);
        if (NeedsFrame)
        {
            NotifyWakeup();
        }

        return impact;
    }

    /// <inheritdoc />
    public void InvalidateStyles(uint version, StyleImpact impact)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _componentHost.InvalidateStyles(version, impact);
        if (impact == StyleImpact.None)
        {
            return;
        }

        ApplyPostStyleInvalidationFlags(impact);
        if (NeedsFrame)
        {
            NotifyWakeup();
        }
    }

    /// <summary>
    /// Configures host-bound live appearance switching with independent <see cref="DesignSystemId"/> and
    /// <see cref="ColorScheme"/> selection, provider palette overrides, no-op suppression, and O(1)
    /// <see cref="StyleImpact.PaletteOnly"/> redraws (called once at startup; switching is 0 B GC).
    /// </summary>
    public IAppearanceService ConfigureAppearance(
        ReadOnlySpan<IStyleProvider> providers,
        DesignSystemId initialSystem = default,
        ColorScheme initialColorScheme = ColorScheme.System,
        ThemePalette? lightPalette = null,
        ThemePalette? darkPalette = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateColorScheme(initialColorScheme, nameof(initialColorScheme));

        IStyleProvider[] copiedProviders;
        DesignSystemId resolvedSystemId;
        IStyleProvider? initialProvider;
        if (providers.IsEmpty)
        {
            if (initialSystem.IsValid)
            {
                throw new ArgumentException(
                    $"Initial design system (id={initialSystem.Value}) cannot be selected when zero IStyleProvider instances are registered.",
                    nameof(initialSystem));
            }

            copiedProviders = [];
            resolvedSystemId = DesignSystemId.None;
            initialProvider = null;
        }
        else
        {
            copiedProviders = new IStyleProvider[providers.Length];
            for (int i = 0; i < providers.Length; i++)
            {
                IStyleProvider p = providers[i] ?? throw new ArgumentNullException(nameof(providers), "Style provider elements cannot be null.");
                if (!p.Id.IsValid)
                {
                    throw new ArgumentException("Style provider must declare a valid non-zero DesignSystemId.", nameof(providers));
                }

                for (int j = 0; j < i; j++)
                {
                    if (copiedProviders[j].Id == p.Id)
                    {
                        throw new ArgumentException(
                            $"Duplicate design system registration for '{p.Name}' (id={p.Id.Value}).",
                            nameof(providers));
                    }
                }

                copiedProviders[i] = p;
            }

            if (initialSystem.IsValid)
            {
                if (!TryFindInArray(copiedProviders, initialSystem, out initialProvider))
                {
                    throw new ArgumentException(
                        $"Initial design system (id={initialSystem.Value}) is not among the registered IStyleProvider instances.",
                        nameof(initialSystem));
                }

                resolvedSystemId = initialSystem;
            }
            else if (TryFindInArray(copiedProviders, DesignSystemId.Default, out IStyleProvider? defaultProvider))
            {
                resolvedSystemId = DesignSystemId.Default;
                initialProvider = defaultProvider;
            }
            else
            {
                resolvedSystemId = copiedProviders[0].Id;
                initialProvider = copiedProviders[0];
            }
        }

        ThemePalette resolvedLight = lightPalette ?? ThemePalettes.Light;
        ThemePalette resolvedDark = darkPalette ?? ThemePalettes.Dark;
        SystemColorScheme osScheme = _componentHost.AccessibilityPreferences.SystemColorScheme;
        SystemColorScheme effectiveScheme = ResolveEffectiveScheme(initialColorScheme, osScheme);
        ThemePalette initialPalette = ResolveEffectivePalette(initialProvider, effectiveScheme, in resolvedLight, in resolvedDark);

        _appearanceService?.MarkDisposed();
        _hasDirectBasePalette = false;
        IStyleProvider? prevProvider = _componentHost.ActiveStyleProvider;
        var service = new WebGpuAppearanceService(
            this,
            copiedProviders,
            resolvedSystemId,
            initialProvider,
            initialColorScheme,
            effectiveScheme,
            in resolvedLight,
            in resolvedDark);
        _appearanceService = service;
        service.SyncVersionFromHost();

        if (!_hasMountedRoot)
        {
            if (!ReferenceEquals(prevProvider, initialProvider))
            {
                // Pre-mount bind via PaletteOnly + CompletePaletteOnlyRedraw + ResetStyleInvalidationStats
                // guarantees _componentHost.StyleVersion >= 1u (aligned with service.Current.StyleVersion)
                // while leaving all counters at 0 and PendingStyleImpact == StyleImpact.None.
                _componentHost.AttachStyleProvider(initialProvider, StyleImpact.PaletteOnly);
                _componentHost.CompletePaletteOnlyRedraw();
            }
            else if (_componentHost.StyleVersion == 0u)
            {
                _componentHost.InvalidateStyles(1u, StyleImpact.PaletteOnly);
                _componentHost.CompletePaletteOnlyRedraw();
            }

            _componentHost.ResetStyleInvalidationStats();
            ApplyPaletteSilent(in initialPalette);
            service.SyncVersionFromHost();
        }
        else
        {
            service.ApplyProviderAndPaletteTransition(prevProvider, initialProvider, in initialPalette);
        }

        return service;
    }

    private void ApplyDirectProviderPaletteOverride(IStyleProvider? provider, StyleImpact impact)
    {
        if (impact == StyleImpact.None)
        {
            return;
        }

        SystemColorScheme osScheme = _componentHost.AccessibilityPreferences.SystemColorScheme;
        ThemePalette? palOverride = provider is null
            ? null
            : (osScheme == SystemColorScheme.Dark
                ? provider.DarkPaletteOverride
                : provider.LightPaletteOverride);
        if (palOverride is ThemePalette pal)
        {
            if (!_hasDirectBasePalette)
            {
                _directBasePalette = _activePalette;
                _hasDirectBasePalette = true;
            }

            if (!ThemePalettesEqual(in _activePalette, in pal))
            {
                ApplyPaletteSilent(in pal);
                _themeDirty = true;
            }
        }
        else if (_hasDirectBasePalette)
        {
            _hasDirectBasePalette = false;
            if (!ThemePalettesEqual(in _activePalette, in _directBasePalette))
            {
                ApplyPaletteSilent(in _directBasePalette);
                _themeDirty = true;
            }
        }
    }

    private bool RefreshDirectProviderPaletteForOsScheme()
    {
        IStyleProvider? provider = _componentHost.ActiveStyleProvider;
        if (provider is null && !_hasDirectBasePalette)
        {
            return false;
        }

        bool hadThemeDirty = _themeDirty;
        _themeDirty = false;
        ApplyDirectProviderPaletteOverride(provider, StyleImpact.PaletteOnly);
        bool paletteChanged = _themeDirty;
        _themeDirty = hadThemeDirty || paletteChanged;
        return paletteChanged;
    }

    private void ApplyPostStyleInvalidationFlags(StyleImpact impact)
    {
        StyleImpact rebuildBits = impact & ~StyleImpact.PaletteOnly;
        if (rebuildBits == StyleImpact.None)
        {
            if ((impact & StyleImpact.PaletteOnly) != StyleImpact.None)
            {
                _themeDirty = true;
            }

            return;
        }

        if (_componentHost.HasDirtyComponents || (_componentHost.NeedsPaint && !_componentHost.NeedsPaletteRedraw))
        {
            _forceRelayout = true;
        }
        else if (_componentHost.NeedsPaletteRedraw)
        {
            _themeDirty = true;
        }
    }

    private void ApplyPaletteSilent(in ThemePalette palette)
    {
        _activePalette = palette;
        _arena.SetActivePalette(in _activePalette);
        _emitter.UpdateThemePalette(in _activePalette);
    }

    private static void ValidateColorScheme(ColorScheme scheme, string paramName)
    {
        if (scheme is not (ColorScheme.System or ColorScheme.Light or ColorScheme.Dark))
        {
            throw new ArgumentOutOfRangeException(paramName, scheme, "Unsupported ColorScheme value.");
        }
    }

    private static SystemColorScheme ResolveEffectiveScheme(ColorScheme requested, SystemColorScheme osScheme) => requested switch
    {
        ColorScheme.Light => SystemColorScheme.Light,
        ColorScheme.Dark => SystemColorScheme.Dark,
        _ => osScheme,
    };

    private static ThemePalette ResolveEffectivePalette(
        IStyleProvider? provider,
        SystemColorScheme effectiveScheme,
        in ThemePalette appLight,
        in ThemePalette appDark)
    {
        ThemePalette? providerOverride = effectiveScheme == SystemColorScheme.Dark
            ? provider?.DarkPaletteOverride
            : provider?.LightPaletteOverride;
        return providerOverride ?? (effectiveScheme == SystemColorScheme.Dark ? appDark : appLight);
    }

    private static bool TryFindInArray(
        IStyleProvider[] providers,
        DesignSystemId systemId,
        [NotNullWhen(true)] out IStyleProvider? provider)
    {
        for (int i = 0; i < providers.Length; i++)
        {
            if (providers[i].Id == systemId)
            {
                provider = providers[i];
                return true;
            }
        }

        provider = null;
        return false;
    }

    private static bool ThemePalettesEqual(in ThemePalette left, in ThemePalette right)
    {
        for (int i = 0; i < ThemePalette.SlotCount; i++)
        {
            ThemeColorRgba a = left.GetColor(i);
            ThemeColorRgba b = right.GetColor(i);
            if (BitConverter.SingleToInt32Bits(a.R) != BitConverter.SingleToInt32Bits(b.R) ||
                BitConverter.SingleToInt32Bits(a.G) != BitConverter.SingleToInt32Bits(b.G) ||
                BitConverter.SingleToInt32Bits(a.B) != BitConverter.SingleToInt32Bits(b.B) ||
                BitConverter.SingleToInt32Bits(a.A) != BitConverter.SingleToInt32Bits(b.A))
            {
                return false;
            }
        }

        return true;
    }

    private sealed class WebGpuAppearanceService : IAppearanceService
    {
        private readonly RaviaWebGpuHost _host;
        private readonly IStyleProvider[] _providers;
        private readonly ThemePalette _appLightPalette;
        private readonly ThemePalette _appDarkPalette;

        private DesignSystemId _effectiveSystemId;
        private IStyleProvider? _activeProvider;
        private ColorScheme _requestedScheme;
        private SystemColorScheme _effectiveScheme;
        private uint _styleVersion = 1u;
        private bool _disposed;

        public WebGpuAppearanceService(
            RaviaWebGpuHost host,
            IStyleProvider[] providers,
            DesignSystemId initialSystemId,
            IStyleProvider? initialProvider,
            ColorScheme initialRequestedScheme,
            SystemColorScheme initialEffectiveScheme,
            in ThemePalette appLightPalette,
            in ThemePalette appDarkPalette)
        {
            _host = host;
            _providers = providers;
            _effectiveSystemId = initialSystemId;
            _activeProvider = initialProvider;
            _requestedScheme = initialRequestedScheme;
            _effectiveScheme = initialEffectiveScheme;
            _appLightPalette = appLightPalette;
            _appDarkPalette = appDarkPalette;
        }

        public AppearanceSnapshot Current => new(
            EffectiveSystemId: _effectiveSystemId,
            RequestedColorScheme: _requestedScheme,
            EffectiveColorScheme: _effectiveScheme,
            InheritsSystem: false,
            InheritsColorScheme: false,
            StyleVersion: _styleVersion);

        public IStyleProvider? ActiveProvider => _activeProvider;

        public bool TryGetProvider(DesignSystemId systemId, [NotNullWhen(true)] out IStyleProvider? provider) =>
            TryFindInArray(_providers, systemId, out provider);

        public void MarkDisposed() => _disposed = true;

        public void SyncVersionFromHost()
        {
            uint hostVersion = _host._componentHost.StyleVersion;
            if (hostVersion != 0u && hostVersion > _styleVersion)
            {
                _styleVersion = hostVersion;
            }
        }

        public bool SetDesignSystem(DesignSystemId systemId)
        {
            if (_disposed || _host._disposed || !TryFindInArray(_providers, systemId, out IStyleProvider? nextProvider))
            {
                return false;
            }

            if (_effectiveSystemId == systemId && ReferenceEquals(_activeProvider, nextProvider))
            {
                // Exact D9a same-value no-op semantics: 0 invalidations, 0 frames, NeedsFrame stays false.
                return true;
            }

            IStyleProvider? prevProvider = _activeProvider;
            _effectiveSystemId = systemId;
            _activeProvider = nextProvider;
            ThemePalette nextPalette = ResolveEffectivePalette(nextProvider, _effectiveScheme, in _appLightPalette, in _appDarkPalette);
            ApplyProviderAndPaletteTransition(prevProvider, nextProvider, in nextPalette);
            return true;
        }

        public bool SetColorScheme(ColorScheme scheme)
        {
            ValidateColorScheme(scheme, nameof(scheme));
            if (_disposed || _host._disposed)
            {
                return false;
            }

            SystemColorScheme osScheme = _host._componentHost.AccessibilityPreferences.SystemColorScheme;
            SystemColorScheme nextEffective = ResolveEffectiveScheme(scheme, osScheme);
            bool schemeChanged = nextEffective != _effectiveScheme;
            _requestedScheme = scheme;
            _effectiveScheme = nextEffective;

            if (!schemeChanged)
            {
                return true;
            }

            ThemePalette nextPalette = ResolveEffectivePalette(_activeProvider, nextEffective, in _appLightPalette, in _appDarkPalette);
            CommitPaletteOnlyChange(in nextPalette, deferWakeup: false);
            return true;
        }

        public bool ClearDesignSystemOverride() => false;

        public bool ClearColorSchemeOverride() => false;

        internal bool NotifyOsColorSchemeChanged(SystemColorScheme osScheme, bool deferWakeup = false)
        {
            if (_disposed || _host._disposed || _requestedScheme != ColorScheme.System)
            {
                return false;
            }

            ThemePalette nextPalette = ResolveEffectivePalette(_activeProvider, osScheme, in _appLightPalette, in _appDarkPalette);
            bool schemeChanged = osScheme != _effectiveScheme;
            bool paletteChanged = !ThemePalettesEqual(in _host._activePalette, in nextPalette);
            _effectiveScheme = osScheme;

            if (!schemeChanged && !paletteChanged)
            {
                return false;
            }

            CommitPaletteOnlyChange(in nextPalette, deferWakeup);
            return true;
        }

        internal void ApplyProviderAndPaletteTransition(
            IStyleProvider? prevProvider,
            IStyleProvider? nextProvider,
            in ThemePalette nextPalette)
        {
            StyleImpact rawImpact = StyleImpactClassifier.ClassifyProviderSwitch(prevProvider, nextProvider);
            bool activePaletteChanged = !ThemePalettesEqual(in _host._activePalette, in nextPalette);
            StyleImpact rebuildBits = rawImpact & ~StyleImpact.PaletteOnly;
            StyleImpact effectiveImpact = rebuildBits | (activePaletteChanged ? StyleImpact.PaletteOnly : StyleImpact.None);

            if (effectiveImpact == StyleImpact.None)
            {
                if (!ReferenceEquals(prevProvider, nextProvider))
                {
                    // Path A public-API binding without dirtying subtrees or scheduling a frame.
                    _host._componentHost.AttachStyleProvider(nextProvider, StyleImpact.None);
                    SyncVersionFromHost();
                }

                return;
            }

            if (effectiveImpact == StyleImpact.PaletteOnly)
            {
                _host.ApplyPaletteSilent(in nextPalette);
                if (!ReferenceEquals(prevProvider, nextProvider))
                {
                    _host._componentHost.AttachStyleProvider(nextProvider, StyleImpact.PaletteOnly);
                    AdvanceVersionAfterVisualTransition();
                }
                else
                {
                    _styleVersion = NextHostAlignedVersion();
                    _host._componentHost.InvalidateStyles(_styleVersion, StyleImpact.PaletteOnly);
                }

                _host._themeDirty = true;
                _host.NotifyWakeup();
                return;
            }

            if (activePaletteChanged)
            {
                _host.ApplyPaletteSilent(in nextPalette);
                _host._themeDirty = true;
            }

            if (!ReferenceEquals(prevProvider, nextProvider))
            {
                _host._componentHost.AttachStyleProvider(nextProvider, effectiveImpact);
                AdvanceVersionAfterVisualTransition();
            }
            else
            {
                _styleVersion = NextHostAlignedVersion();
                _host._componentHost.InvalidateStyles(_styleVersion, effectiveImpact);
            }

            _host.ApplyPostStyleInvalidationFlags(effectiveImpact);
            if (_host.NeedsFrame)
            {
                _host.NotifyWakeup();
            }
        }

        private void CommitPaletteOnlyChange(in ThemePalette nextPalette, bool deferWakeup)
        {
            _host.ApplyPaletteSilent(in nextPalette);
            _styleVersion = NextHostAlignedVersion();
            _host._componentHost.InvalidateStyles(_styleVersion, StyleImpact.PaletteOnly);
            _host._themeDirty = true;
            if (!deferWakeup)
            {
                _host.NotifyWakeup();
            }
        }

        private void AdvanceVersionAfterVisualTransition()
        {
            uint hostVersion = _host._componentHost.StyleVersion;
            _styleVersion = hostVersion > _styleVersion
                ? hostVersion
                : NextHostAlignedVersion();
        }

        private uint NextHostAlignedVersion()
        {
            uint baseVersion = Math.Max(_styleVersion, _host._componentHost.StyleVersion);
            unchecked
            {
                uint next = baseVersion + 1u;
                return next == 0u ? 1u : next;
            }
        }
    }
}
