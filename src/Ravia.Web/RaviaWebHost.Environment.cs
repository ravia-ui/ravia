namespace Ravia.Web;

public sealed partial class RaviaWebHost
{
    /// <summary>Active policy controlling whether OS <c>prefers-color-scheme</c> updates follow system theme automatically.</summary>
    public ThemeFollowMode ThemeFollowMode => _themeFollowMode;

    /// <summary>True when <see cref="SetDarkTheme(bool)"/> pinned a manual theme override until <see cref="ResetThemeToSystem"/>.</summary>
    public bool HasManualThemeOverride => _hasManualThemeOverride;

    /// <summary>Latest live browser viewport snapshot pushed via <see cref="UpdateViewport(in WebViewportSnapshot)"/>.</summary>
    public WebViewportSnapshot ViewportSnapshot => _viewportSnapshot;

    /// <summary>Cascaded adaptive <see cref="ViewportInfo"/> derived from the current browser viewport snapshot.</summary>
    public ViewportInfo CurrentViewportInfo => _viewportSnapshot.ToViewportInfo();

    /// <summary>Latest OS accessibility and color-scheme preferences synced from browser <c>matchMedia</c> queries.</summary>
    public AccessibilityPreferences AccessibilityPreferences => _environmentPrefs;

    /// <summary>Monotonic responsive breakpoint epoch tracked by the active scratch <see cref="FrameArena"/>.</summary>
    public uint BreakpointEpoch => _scratchArena.BreakpointEpoch;

    internal bool FrameReadRawViewportSize => _frameReadRawViewportSize;

    internal void MarkFrameReadRawViewportSize() => _frameReadRawViewportSize = true;

    /// <summary>
    /// Swaps the root CSS theme (<c>data-ravia-theme="light"|"dark"</c>) in O(1) without relayout and pins
    /// a manual theme override so subsequent OS <c>prefers-color-scheme</c> notifications do not overwrite it
    /// until <see cref="ResetThemeToSystem"/> or <see cref="SetThemeFollowMode(ThemeFollowMode)"/> is called.
    /// </summary>
    public void SetDarkTheme(bool isDark)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        // Pin manual override BEFORE early-return so SetDarkTheme(true) on a dark default still locks out OS Light pushes.
        _hasManualThemeOverride = true;
        if (_isDarkTheme == isDark)
        {
            return;
        }

        _isDarkTheme = isDark;
        _themeDirty = true;
        _envPrefsDirty = true;
        if (_frameRenderedTier3Nodes)
        {
            _forceNextFrame = true;
        }

        if (_hasMountedRoot)
        {
            NotifyWakeup();
        }
    }

    /// <summary>
    /// Configures whether the root theme follows OS <c>prefers-color-scheme</c> automatically.
    /// Switching to <see cref="ThemeFollowMode.System"/> clears any manual <see cref="SetDarkTheme(bool)"/> override
    /// and immediately reconciles with <see cref="AccessibilityPreferences.SystemColorScheme"/>.
    /// </summary>
    public void SetThemeFollowMode(ThemeFollowMode mode)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _themeFollowMode = mode;
        if (mode != ThemeFollowMode.System)
        {
            return;
        }

        _hasManualThemeOverride = false;
        SyncThemeFromSystemSchemeIfFollowing();
    }

    /// <summary>
    /// Clears any manual <see cref="SetDarkTheme(bool)"/> override, restores <see cref="ThemeFollowMode.System"/>,
    /// and reconciles the active CSS theme with <see cref="AccessibilityPreferences.SystemColorScheme"/> in O(1).
    /// </summary>
    public void ResetThemeToSystem() => SetThemeFollowMode(ThemeFollowMode.System);

    /// <summary>
    /// Records a live browser viewport snapshot from <c>ResizeObserver</c>, DPR <c>matchMedia</c>,
    /// pointer modality, and CSS safe-area probes (<c>0 B</c> steady-state GC).
    /// Safe to call before <see cref="MountRoot(RaviaComponent, string)"/> to prevent cold-load breakpoint flashes.
    /// </summary>
    /// <returns><c>true</c> when a render frame was requested; <c>false</c> when pre-mount or skipped by selective dirtying.</returns>
    public bool UpdateViewport(in WebViewportSnapshot snapshot)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        bool snapshotChanged = !_hasExplicitViewportUpdate || !_viewportSnapshot.Equals(snapshot);
        _viewportSnapshot = snapshot;
        _hasExplicitViewportUpdate = true;

        uint nextMask = ViewportInfo.ComputeBreakpointEpochMask(snapshot.LogicalWidth, snapshot.LogicalHeight);
        ViewportInfo nextInfo = snapshot.ToViewportInfo();

        if (!_hasMountedRoot)
        {
            _lastBreakpointEpochMask = nextMask;
            _lastViewportInfo = nextInfo;
            return false;
        }

        if (!snapshotChanged)
        {
            return false;
        }

        bool breakpointChanged = nextMask != _lastBreakpointEpochMask;
        bool infoChanged = !nextInfo.Equals(_lastViewportInfo);
        _lastBreakpointEpochMask = nextMask;
        _lastViewportInfo = nextInfo;

        bool shouldRender =
            breakpointChanged ||
            infoChanged ||
            _frameReadRawViewportSize ||
            _componentHost.ScrollStates.HasAnySlots;

        if (!shouldRender)
        {
            return false;
        }

        _forceNextFrame = true;
        if ((breakpointChanged || infoChanged) && _componentHost.RootId.IsValid)
        {
            _componentHost.MarkComponentDirty(_componentHost.RootId);
        }

        NotifyWakeup();
        return true;
    }

    /// <summary>
    /// Convenience overload pushing logical dimensions, DPR, input modality, and optional safe-area insets
    /// into <see cref="UpdateViewport(in WebViewportSnapshot)"/> (<c>0 B</c> steady-state GC).
    /// </summary>
    public bool UpdateViewport(
        float logicalWidth,
        float logicalHeight,
        float dpiScale = 1f,
        InputModality inputModality = InputModality.Pointer,
        SafeAreaInsets safeArea = default)
    {
        var snapshot = new WebViewportSnapshot(logicalWidth, logicalHeight, dpiScale, inputModality, safeArea);
        return UpdateViewport(in snapshot);
    }

    /// <summary>
    /// Synchronizes browser <c>matchMedia</c> preferences (<c>prefers-color-scheme</c>, <c>prefers-reduced-motion</c>,
    /// <c>prefers-reduced-transparency</c>, <c>prefers-contrast</c>, <c>inverted-colors</c>) into
    /// <see cref="ComponentHost.SetAccessibilityPreferences(in AccessibilityPreferences)"/> and queues an O(1)
    /// <see cref="WebDomPatchOp.SetEnvironmentPrefs"/> root attribute update (<c>0 B</c> steady-state GC).
    /// Safe to call before <see cref="MountRoot(RaviaComponent, string)"/> to prevent cold-load theme flashes.
    /// </summary>
    /// <returns><c>true</c> when any preference or active theme changed.</returns>
    public bool UpdateMediaPreferences(in AccessibilityPreferences preferences)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        AccessibilityPreferences prevPrefs = _environmentPrefs;
        bool prefsChanged = !prevPrefs.Equals(preferences);
        _environmentPrefs = preferences;

        bool themeChanged = false;
        if (_themeFollowMode == ThemeFollowMode.System && !_hasManualThemeOverride)
        {
            bool nextDark = preferences.SystemColorScheme == SystemColorScheme.Dark;
            if (_isDarkTheme != nextDark)
            {
                _isDarkTheme = nextDark;
                _themeDirty = true;
                themeChanged = true;
            }
        }

        bool hostChanged = _componentHost.SetAccessibilityPreferences(in preferences);
        if (!prefsChanged && !themeChanged && !hostChanged)
        {
            return false;
        }

        if (_frameRenderedTier3Nodes &&
            (themeChanged ||
             prevPrefs.ShouldDegradeGlass != preferences.ShouldDegradeGlass ||
             prevPrefs.PrefersReducedMotion != preferences.PrefersReducedMotion))
        {
            _forceNextFrame = true;
        }

        _envPrefsDirty = true;
        if (_hasMountedRoot)
        {
            NotifyWakeup();
        }

        return true;
    }

    private TextDirection ResolveEffectiveRootDirection() =>
        _componentHost.ResolveEffectiveRootRtl(_scratchArena.DefaultRtl)
            ? TextDirection.Rtl
            : TextDirection.Ltr;

    private void SyncThemeFromSystemSchemeIfFollowing()
    {
        if (_themeFollowMode != ThemeFollowMode.System || _hasManualThemeOverride)
        {
            return;
        }

        bool nextDark = _environmentPrefs.SystemColorScheme == SystemColorScheme.Dark;
        if (_isDarkTheme == nextDark)
        {
            return;
        }

        _isDarkTheme = nextDark;
        _themeDirty = true;
        _envPrefsDirty = true;
        if (_frameRenderedTier3Nodes)
        {
            _forceNextFrame = true;
        }

        if (_hasMountedRoot)
        {
            NotifyWakeup();
        }
    }
}
