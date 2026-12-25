using Ravia.Bridge;

namespace Ravia.Host;

internal interface IExplicitPaletteScene
{
    ThemePalette? ExplicitInitialPalette { get; }
    ThemePalette? ExplicitLightPalette { get; }
    ThemePalette? ExplicitDarkPalette { get; }
}

public sealed partial class ComponentScene<TRoot> : IExplicitPaletteScene
{
    private ThemePalette? _explicitInitialPalette;
    private ThemePalette? _explicitLightPalette;
    private ThemePalette? _explicitDarkPalette;
    private IWindowAppearanceHandle? _appearanceHandle;

    ThemePalette? IExplicitPaletteScene.ExplicitInitialPalette => _explicitInitialPalette;
    ThemePalette? IExplicitPaletteScene.ExplicitLightPalette => _explicitLightPalette;
    ThemePalette? IExplicitPaletteScene.ExplicitDarkPalette => _explicitDarkPalette;

    /// <summary>
    /// Per-window <see cref="IWindowAppearanceHandle"/> attached by the host, or <c>null</c> when running standalone.
    /// </summary>
    public IWindowAppearanceHandle? Appearance => _appearanceHandle;

    /// <inheritdoc />
    public IStyleInvalidationTarget StyleInvalidationTarget => _host;

    /// <inheritdoc />
    public void AttachAppearanceService(IWindowAppearanceHandle? appearance)
    {
        _appearanceHandle = appearance;
        if (appearance is not null && appearance.ActiveProvider is not null)
        {
            _host.BindStyleProviderWithoutInvalidating(appearance.ActiveProvider);
        }
    }

    /// <inheritdoc />
    public void ApplyStyleProvider(IStyleProvider? provider)
    {
        _host.BindStyleProviderWithoutInvalidating(provider);
    }

    private IAppearanceService? ResolveCascadedAppearance()
    {
        if (_host.Bridge is IRaviaBridgeOverrideProvider overrideProvider &&
            overrideProvider.TryGetOverride(typeof(IAppearanceService), out object? overridden) &&
            overridden is IAppearanceService overriddenAppearance)
        {
            return overriddenAppearance;
        }

        return _appearanceHandle;
    }

    private bool TryToggleAppearanceColorScheme()
    {
        if (_appearanceHandle is WindowAppearanceHandle internalHandle)
        {
            return internalHandle.ToggleColorScheme();
        }

        if (_appearanceHandle is not null)
        {
            ColorScheme next = _appearanceHandle.Current.EffectiveColorScheme == SystemColorScheme.Dark
                ? ColorScheme.Light
                : ColorScheme.Dark;
            return _appearanceHandle.SetColorScheme(next);
        }

        return false;
    }
}
