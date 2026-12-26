using System.Text;
using Ravia.Navigation;

namespace Ravia.Web;

public sealed partial class RaviaWebHost
{
    private readonly struct RegisteredStyleProviderEntry
    {
        public readonly IStyleProvider Provider;
        public readonly string NormalizedName;
        public readonly byte[] NormalizedNameUtf8;

        public RegisteredStyleProviderEntry(IStyleProvider provider, string normalizedName, byte[] normalizedNameUtf8)
        {
            Provider = provider;
            NormalizedName = normalizedName;
            NormalizedNameUtf8 = normalizedNameUtf8;
        }
    }

    private RegisteredStyleProviderEntry[] _registeredStyleProviders = [];
    private DesignSystemId _activeDesignSystemId;
    private string _activeDesignSystemName = string.Empty;
    private byte[] _activeDesignSystemUtf8 = new byte[64];
    private int _activeDesignSystemLen;
    private bool _frameRenderedTier3Nodes;
    private bool _frameReadStyleProvider;

    /// <summary>Active <see cref="DesignSystemId"/> bound on this host, or <see cref="DesignSystemId.None"/>.</summary>
    public DesignSystemId ActiveDesignSystemId => _activeDesignSystemId;

    /// <summary>Normalized ASCII-lowercase active design-system name (empty when none is active).</summary>
    public string ActiveDesignSystemName => _activeDesignSystemName;

    /// <summary>Active immutable <see cref="IStyleProvider"/> bound on the underlying <see cref="ComponentHost"/>.</summary>
    public IStyleProvider? ActiveStyleProvider => _componentHost.ActiveStyleProvider;

    /// <summary>Current requested <see cref="ColorScheme"/> (<see cref="ColorScheme.System"/>, <see cref="ColorScheme.Light"/>, or <see cref="ColorScheme.Dark"/>).</summary>
    public ColorScheme ActiveColorScheme =>
        _themeFollowMode == ThemeFollowMode.System && !_hasManualThemeOverride
            ? ColorScheme.System
            : (_isDarkTheme ? ColorScheme.Dark : ColorScheme.Light);

    /// <summary>True when a design system is currently active on this host (<c>0 B</c> GC).</summary>
    public bool HasActiveDesignSystem => _activeDesignSystemLen > 0;

    internal ReadOnlySpan<byte> ActiveDesignSystemUtf8 => _activeDesignSystemUtf8.AsSpan(0, _activeDesignSystemLen);

    internal bool FrameRenderedTier3Nodes => _frameRenderedTier3Nodes;

    internal void MarkFrameRenderedTier3Nodes() => _frameRenderedTier3Nodes = true;

    internal void MarkFrameReadStyleProvider() => _frameReadStyleProvider = true;

    /// <summary>
    /// Registers the set of compiled <see cref="IStyleProvider"/> instances (for example
    /// <c>RaviaStyleProviders.CreateAll()</c>) for zero-GC runtime <see cref="SetDesignSystem"/> switching.
    /// When no system is active yet and <see cref="DesignSystemId.Default"/> is present, it is selected
    /// automatically so the initial mount emits <c>data-ravia-system="default"</c>.
    /// </summary>
    public void RegisterStyleProviders(ReadOnlySpan<IStyleProvider> providers)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (providers.IsEmpty)
        {
            _registeredStyleProviders = [];
            return;
        }

        var entries = new RegisteredStyleProviderEntry[providers.Length];
        int count = 0;
        int defaultIdx = -1;
        for (int i = 0; i < providers.Length; i++)
        {
            IStyleProvider? p = providers[i];
            if (p is null || !p.Id.IsValid)
            {
                continue;
            }

            string normalized = NormalizeDesignSystemName(p.Name);
            byte[] utf8 = Encoding.UTF8.GetBytes(normalized);

            int existing = -1;
            for (int j = 0; j < count; j++)
            {
                if (entries[j].Provider.Id == p.Id)
                {
                    existing = j;
                    break;
                }
            }

            if (existing >= 0)
            {
                entries[existing] = new RegisteredStyleProviderEntry(p, normalized, utf8);
                if (p.Id == DesignSystemId.Default) defaultIdx = existing;
            }
            else
            {
                if (p.Id == DesignSystemId.Default) defaultIdx = count;
                entries[count++] = new RegisteredStyleProviderEntry(p, normalized, utf8);
            }
        }

        if (count != entries.Length)
        {
            Array.Resize(ref entries, count);
        }

        IStyleProvider? previousRegisteredActive = null;
        if (_activeDesignSystemId.IsValid)
        {
            for (int i = 0; i < _registeredStyleProviders.Length; i++)
            {
                if (_registeredStyleProviders[i].Provider.Id == _activeDesignSystemId)
                {
                    previousRegisteredActive = _registeredStyleProviders[i].Provider;
                    break;
                }
            }
        }

        _registeredStyleProviders = entries;

        if (!_activeDesignSystemId.IsValid && defaultIdx >= 0)
        {
            ApplyRegisteredStyleEntry(in _registeredStyleProviders[defaultIdx]);
        }
        else if (_activeDesignSystemId.IsValid &&
                 previousRegisteredActive is not null &&
                 ReferenceEquals(_componentHost.ActiveStyleProvider, previousRegisteredActive))
        {
            for (int i = 0; i < _registeredStyleProviders.Length; i++)
            {
                if (_registeredStyleProviders[i].Provider.Id == _activeDesignSystemId)
                {
                    if (!ReferenceEquals(previousRegisteredActive, _registeredStyleProviders[i].Provider))
                    {
                        ApplyRegisteredStyleEntry(in _registeredStyleProviders[i]);
                    }

                    break;
                }
            }
        }
    }

    /// <summary>
    /// Attaches or clears an arbitrary <see cref="IStyleProvider"/> directly (useful for test fakes or
    /// programmatic providers). Passing <c>null</c> clears <c>data-ravia-system</c> atomically.
    /// </summary>
    public void SetStyleProvider(IStyleProvider? provider)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (provider is null)
        {
            if (!_activeDesignSystemId.IsValid && _activeDesignSystemLen == 0 && _componentHost.ActiveStyleProvider is null)
            {
                return;
            }

            _activeDesignSystemId = DesignSystemId.None;
            _activeDesignSystemName = string.Empty;
            _activeDesignSystemLen = 0;
            BindHostStyleProvider(provider: null);
            _envPrefsDirty = true;
            if (_hasMountedRoot)
            {
                NotifyWakeup();
            }

            return;
        }

        if (ReferenceEquals(_componentHost.ActiveStyleProvider, provider) && _activeDesignSystemId == provider.Id)
        {
            return;
        }

        for (int i = 0; i < _registeredStyleProviders.Length; i++)
        {
            if (ReferenceEquals(_registeredStyleProviders[i].Provider, provider))
            {
                ApplyRegisteredStyleEntry(in _registeredStyleProviders[i]);
                return;
            }
        }

        string normalized = NormalizeDesignSystemName(provider.Name);
        for (int i = 0; i < _registeredStyleProviders.Length; i++)
        {
            if (string.Equals(_registeredStyleProviders[i].NormalizedName, normalized, StringComparison.Ordinal))
            {
                ApplyStyleProviderCore(provider, _registeredStyleProviders[i].NormalizedName, _registeredStyleProviders[i].NormalizedNameUtf8);
                return;
            }
        }

        byte[] utf8 = Encoding.UTF8.GetBytes(normalized);
        ApplyStyleProviderCore(provider, normalized, utf8);
    }

    /// <summary>
    /// Switches the active design system to <paramref name="systemId"/> atomically via a single root
    /// <c>data-ravia-system</c> attribute patch without remounting or losing focus/selection/scroll (<c>0 B</c> GC).
    /// Returns <c>false</c> without mutating state when <paramref name="systemId"/> is not registered.
    /// </summary>
    public bool SetDesignSystem(DesignSystemId systemId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!systemId.IsValid)
        {
            return false;
        }

        for (int i = 0; i < _registeredStyleProviders.Length; i++)
        {
            if (_registeredStyleProviders[i].Provider.Id == systemId)
            {
                if (_activeDesignSystemId == systemId &&
                    ReferenceEquals(_componentHost.ActiveStyleProvider, _registeredStyleProviders[i].Provider))
                {
                    return true;
                }

                ApplyRegisteredStyleEntry(in _registeredStyleProviders[i]);
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Selects <see cref="ColorScheme.System"/>, <see cref="ColorScheme.Light"/>, or <see cref="ColorScheme.Dark"/>
    /// independently of <see cref="ActiveDesignSystemId"/> (<c>0 B</c> GC).
    /// </summary>
    /// <returns><c>true</c> when the requested or effective color scheme changed.</returns>
    public bool SetColorScheme(ColorScheme scheme)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (scheme is not (ColorScheme.System or ColorScheme.Light or ColorScheme.Dark))
        {
            throw new ArgumentOutOfRangeException(nameof(scheme), scheme, "Undefined ColorScheme value.");
        }

        ColorScheme prevRequested = ActiveColorScheme;
        bool prevDark = _isDarkTheme;

        switch (scheme)
        {
            case ColorScheme.System:
                SetThemeFollowMode(ThemeFollowMode.System);
                break;
            case ColorScheme.Light:
                SetDarkTheme(isDark: false);
                break;
            case ColorScheme.Dark:
                SetDarkTheme(isDark: true);
                break;
        }

        return prevRequested != ActiveColorScheme || prevDark != _isDarkTheme;
    }

    private void ApplyRegisteredStyleEntry(in RegisteredStyleProviderEntry entry) =>
        ApplyStyleProviderCore(entry.Provider, entry.NormalizedName, entry.NormalizedNameUtf8);

    private void ApplyStyleProviderCore(IStyleProvider provider, string normalizedName, ReadOnlySpan<byte> normalizedUtf8)
    {
        bool hadDesignSystem = _activeDesignSystemLen > 0;
        _activeDesignSystemId = provider.Id;
        _activeDesignSystemName = normalizedName;

        if (normalizedUtf8.Length > _activeDesignSystemUtf8.Length)
        {
            _activeDesignSystemUtf8 = new byte[Math.Max(normalizedUtf8.Length, _activeDesignSystemUtf8.Length * 2)];
        }

        normalizedUtf8.CopyTo(_activeDesignSystemUtf8);
        _activeDesignSystemLen = normalizedUtf8.Length;

        BindHostStyleProvider(provider, hadDesignSystem);
        _envPrefsDirty = true;
        if (_hasMountedRoot)
        {
            NotifyWakeup();
        }
    }

    private void BindHostStyleProvider(IStyleProvider? provider, bool hadDesignSystem = true)
    {
        bool hasDesignSystemNow = provider is not null;
        if (_hasMountedRoot && (_frameRenderedTier3Nodes || _frameReadStyleProvider))
        {
            _ = _componentHost.SwitchStyleProvider(provider);
            _forceNextFrame = true;
        }
        else if (_hasMountedRoot)
        {
            // Pure CSS-only Tier-1 Web DOM tree: [data-ravia-system="..."] switches all styled elements atomically
            // without rebuilding components. Only force a Tier-1 frame if transitioning across null <-> non-null
            // design-system presence so Option A `if (b.HasActiveStyleContext)` attaches/detaches data-ravia-target.
            _componentHost.BindStyleProviderWithoutInvalidating(provider);
            if (hadDesignSystem != hasDesignSystemNow)
            {
                _forceNextFrame = true;
            }
        }
        else
        {
            _componentHost.BindStyleProviderWithoutInvalidating(provider);
        }
    }

    private void SyncScratchArenaPalette()
    {
        IStyleProvider? provider = _componentHost.ActiveStyleProvider;
        ThemePalette? overridePalette = _isDarkTheme
            ? provider?.DarkPaletteOverride
            : provider?.LightPaletteOverride;
        ThemePalette palette = overridePalette ?? (_isDarkTheme ? ThemePalettes.Dark : ThemePalettes.Light);
        _scratchArena.SetActivePalette(in palette);
    }

    private void RegisterDefaultAdapters()
    {
        RegisterAdapter<Link>(WebLinkAdapters.RenderLink);
        RegisterAdapter<NavLink>(WebLinkAdapters.RenderNavLink);
        RegisterAdapter<StyleScope>(WebTreeBuilder.RenderStyleScopeAdapter);
    }

    private void SyncGeneratedCssIfChanged()
    {
        long regVer = RaviaWebCssRegistry.RegistrationVersion;
        long hrCount = RaviaHotReloadRegistry.UpdateCount;
        if (_appliedCssRegVersion == regVer && _appliedHotReloadCount == hrCount)
        {
            return;
        }

        _appliedCssRegVersion = regVer;
        _appliedHotReloadCount = hrCount;
        string combined = RaviaWebCssRegistry.GetCombinedStylesheet();
        if (!string.Equals(combined, _lastAppliedCss, StringComparison.Ordinal))
        {
            _lastAppliedCss = combined;
            _backend.SetGeneratedCss(combined);
        }
    }

    private static string NormalizeDesignSystemName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "default";
        }

        string trimmed = name.Trim();
        return trimmed.ToLowerInvariant();
    }
}
