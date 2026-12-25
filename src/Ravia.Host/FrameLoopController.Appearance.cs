namespace Ravia.Host;

public sealed partial class FrameLoopController
{
    private WindowAppearanceHandle? _appearanceHandle;
    private bool _isSteppingFrame;

    /// <summary>
    /// Attached per-window <see cref="IAppearanceService"/> handle driving live design-system and
    /// color-scheme invalidations, or <c>null</c> when unbound.
    /// </summary>
    public IAppearanceService? Appearance => _appearanceHandle;

    /// <summary>
    /// Resolves the <see cref="ThemePalette"/> that this controller would use for
    /// (<paramref name="provider"/>, <paramref name="effectiveScheme"/>) using the same precedence as
    /// the host: provider override, per-window scene palette, then application palette (0 B GC).
    /// </summary>
    public ThemePalette ResolvePaletteFor(IStyleProvider? provider, SystemColorScheme effectiveScheme)
    {
        if (_appearanceHandle is not null)
        {
            return _appearanceHandle.ResolvePalette(provider, effectiveScheme);
        }

        ThemePalette? providerOverride = effectiveScheme == SystemColorScheme.Dark
            ? provider?.DarkPaletteOverride
            : provider?.LightPaletteOverride;
        return providerOverride ?? _activePalette;
    }

    internal bool IsSteppingFrame => _isSteppingFrame;

    internal IRaviaScene SceneForAppearance => _scene;

    internal IStyleInvalidationTarget? SceneStyleInvalidationTarget => _scene.StyleInvalidationTarget;

    internal void AttachAppearanceHandle(
        WindowAppearanceHandle handle,
        IStyleProvider? initialProvider,
        in ThemePalette initialPalette,
        bool applyInitialPalette)
    {
        IStyleProvider? prevProvider = _scene.StyleInvalidationTarget is ComponentHost prevHost
            ? prevHost.ActiveStyleProvider
            : null;
        _appearanceHandle = handle;
        _scene.AttachAppearanceService(handle);
        if (initialProvider is not null)
        {
            _scene.ApplyStyleProvider(initialProvider);
        }

        if (applyInitialPalette)
        {
            SyncInitialAppearancePalette(in initialPalette);
        }

        if (_hasRenderedInitialFrame && !ReferenceEquals(prevProvider, initialProvider))
        {
            StyleImpact attachImpact = StyleImpactClassifier.ClassifyProviderSwitch(prevProvider, initialProvider);
            if (attachImpact == StyleImpact.None)
            {
                attachImpact = StyleImpact.Full;
            }

            _scene.StyleInvalidationTarget?.InvalidateStyles(handle.Current.StyleVersion, attachImpact);
            if ((attachImpact & ~StyleImpact.PaletteOnly) != StyleImpact.None)
            {
                _layoutDirty = true;
            }
        }
    }

    internal void DetachAppearanceHandle(WindowAppearanceHandle handle)
    {
        if (ReferenceEquals(_appearanceHandle, handle))
        {
            _appearanceHandle = null;
            _scene.AttachAppearanceService(null);
        }
    }

    internal void SyncInitialAppearancePalette(in ThemePalette palette)
    {
        _activePalette = palette;
        _arena.SetActivePalette(in _activePalette);
        _themeDirty = true;
    }

    internal void ApplyStyleProviderWithoutInvalidating(IStyleProvider? provider)
    {
        _scene.ApplyStyleProvider(provider);
    }

    internal void ApplyAppearanceInvalidation(
        uint version,
        StyleImpact impact,
        IStyleProvider? provider,
        in ThemePalette palette,
        bool paletteChanged)
    {
        if (impact == StyleImpact.None)
        {
            return;
        }

        _scene.ApplyStyleProvider(provider);
        _scene.StyleInvalidationTarget?.InvalidateStyles(version, impact);

        if (paletteChanged || (impact & StyleImpact.PaletteOnly) != 0)
        {
            ApplyThemePalette(in palette);
        }

        if ((impact & ~StyleImpact.PaletteOnly) != StyleImpact.None)
        {
            _layoutDirty = true;
        }
    }

    private void CompleteAppearanceCachedRedraw()
    {
        if (_scene.StyleInvalidationTarget is ComponentHost host)
        {
            host.CompletePaletteOnlyRedraw();
        }
    }

    private void CompleteAppearanceFullRender()
    {
        if (_scene.StyleInvalidationTarget is ComponentHost host)
        {
            StyleInvalidationWorkPlan consumed = host.ConsumeStyleInvalidationWork();
            host.RecordLayoutSolve(textRemeasured: consumed.RequiresTextRemeasure);
            host.RecordPaintPass();
        }
    }

    private void FlushPendingAppearanceBeforeStep()
    {
        _appearanceHandle?.FlushPendingNotifications();
    }

    private void NotifyAppearanceOsColorSchemeChanged(SystemColorScheme osScheme)
    {
        _appearanceHandle?.NotifyOsColorSchemeChanged(osScheme);
    }
}
