using Ravia.Bridge;
using Ravia.Host;

namespace Ravia.Samples.M16.Shared;

/// <summary>
/// Playground <see cref="IRaviaScene"/> adapter wiring <see cref="M16ShowcaseShell"/>'s independent
/// <c>System</c>/<c>Light</c>/<c>Dark</c> selector and <see cref="KeyCode.T"/> toggle to one authoritative
/// palette state while preserving full <see cref="ComponentScene{TRoot}"/> accessibility and input lifecycle behavior
/// without modifying <c>Ravia.Host</c> (which belongs to <c>D9a</c> in Wave <c>9B</c>).
/// </summary>
public sealed class M16ShowcaseScene : IRaviaScene
{
    private readonly ComponentScene<M16ShowcaseShell> _inner;
    private readonly M16ShowcaseShell _shell;
    private ColorScheme _requestedScheme = ColorScheme.System;
    private SystemColorScheme _osScheme = SystemColorScheme.Dark;
    private bool _effectiveDark = true;

    /// <summary>Creates a Playground scene wrapping <paramref name="shell"/>.</summary>
    public M16ShowcaseScene(M16ShowcaseShell shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        _shell = shell;
        // Disable inner KeyCode.T toggle so M16ShowcaseScene owns the single authoritative palette state.
        _inner = new ComponentScene<M16ShowcaseShell>(
            shell,
            initialPalette: ThemePalettes.Dark,
            enableThemeToggleKey: false,
            lightPalette: ThemePalettes.Light,
            darkPalette: ThemePalettes.Dark,
            themeFollowMode: ThemeFollowMode.Explicit);
        shell.AttachHost(_inner.Host);
    }

    /// <summary>Underlying <see cref="ComponentHost"/> hosting the Playground shell.</summary>
    public ComponentHost Host => _inner.Host;

    /// <summary>Underlying <see cref="M16ShowcaseShell"/> rendered by this scene.</summary>
    public M16ShowcaseShell Shell => _shell;

    /// <summary>Currently active requested color scheme (<c>System</c>, <c>Light</c>, or <c>Dark</c>).</summary>
    public ColorScheme RequestedScheme => _requestedScheme;

    /// <summary>Currently active effective dark/light palette state.</summary>
    public bool IsEffectiveDark => _effectiveDark;

    /// <summary>Currently active <see cref="ThemePalette"/> matching <see cref="IsEffectiveDark"/>.</summary>
    public ThemePalette ActivePalette => _effectiveDark ? ThemePalettes.Dark : ThemePalettes.Light;

    /// <inheritdoc />
    public ThemePalette InitialPalette => _inner.InitialPalette;

    /// <inheritdoc />
    /// <remarks>
    /// Returns <c>false</c> so automated smoke checks exercise O(1) cached GPU palette redraw programmatically
    /// while interactive <see cref="KeyCode.T"/> presses also refresh the visible Playground header pill.
    /// </remarks>
    public bool EnableThemeToggleKey => false;

    /// <inheritdoc />
    public bool HasPendingUpdates => _inner.HasPendingUpdates;

    /// <inheritdoc />
    public bool HasActiveAnimations => _inner.HasActiveAnimations;

    /// <inheritdoc />
    public bool HasActiveColorAnimations => _inner.HasActiveColorAnimations;

    /// <inheritdoc />
    public ThemeFollowMode ThemeFollowMode => ThemeFollowMode.System;

    /// <inheritdoc />
    public ComponentHost? DiagnosticsComponentHost => _inner.DiagnosticsComponentHost;

    /// <inheritdoc />
    public InteractionController? DiagnosticsInteractionController => _inner.DiagnosticsInteractionController;

    /// <inheritdoc />
    public void OnThemePaletteSwapped() => _inner.OnThemePaletteSwapped();

    /// <inheritdoc />
    public void UnmountScene() => _inner.UnmountScene();

    /// <inheritdoc />
    public void ConfigureFocusRingMode(FocusRingMode mode) => _inner.ConfigureFocusRingMode(mode);

    /// <inheritdoc />
    public void AttachPlatformServices(ITextMetricsProvider? textMetrics, IClipboard? clipboard) =>
        _inner.AttachPlatformServices(textMetrics, clipboard);

    /// <inheritdoc />
    public void AttachPlatformServices(ITextMetricsProvider? textMetrics, IClipboard? clipboard, ImageCacheManager? images) =>
        _inner.AttachPlatformServices(textMetrics, clipboard, images);

    /// <inheritdoc />
    public void AttachBridge(IRaviaBridge? bridge) => _inner.AttachBridge(bridge);

    /// <inheritdoc />
    public void AttachWakeup(Action? postWakeup) => _inner.AttachWakeup(postWakeup);

    /// <inheritdoc />
    public void DetachWakeup() => _inner.DetachWakeup();

    /// <inheritdoc />
    public CursorStyle ResolveCursor(FrameArena arena, float logicalX, float logicalY) =>
        _inner.ResolveCursor(arena, logicalX, logicalY);

    /// <inheritdoc />
    public bool HasInteractiveHitAt(FrameArena arena, float logicalX, float logicalY) =>
        _inner.HasInteractiveHitAt(arena, logicalX, logicalY);

    /// <inheritdoc />
    public bool CanHandleBack(FrameArena arena) => _inner.CanHandleBack(arena);

    /// <inheritdoc />
    public bool OnBack(FrameArena arena, ref SceneInvalidation invalidation) =>
        _inner.OnBack(arena, ref invalidation);

    /// <inheritdoc />
    public AccessibilityTree BuildAccessibilityTree(FrameArena arena, uint generation) =>
        _inner.BuildAccessibilityTree(arena, generation);

    /// <inheritdoc />
    public void GetFocusedAccessibilityTarget(out uint componentId, out uint stableKey) =>
        _inner.GetFocusedAccessibilityTarget(out componentId, out stableKey);

    /// <inheritdoc />
    public bool OnAccessibilityPress(
        uint componentId,
        uint stableKey,
        ushort eventSlotId,
        FrameArena arena,
        ref SceneInvalidation invalidation)
    {
        bool handled = _inner.OnAccessibilityPress(componentId, stableKey, eventSlotId, arena, ref invalidation);
        SyncPendingScheme(ref invalidation);
        return handled;
    }

    /// <inheritdoc />
    public bool OnAccessibilityAdjust(
        uint componentId,
        uint stableKey,
        ushort eventSlotId,
        bool increment,
        FrameArena arena,
        ref SceneInvalidation invalidation)
    {
        bool handled = _inner.OnAccessibilityAdjust(componentId, stableKey, eventSlotId, increment, arena, ref invalidation);
        SyncPendingScheme(ref invalidation);
        return handled;
    }

    /// <inheritdoc />
    public bool OnAccessibilityFocus(uint componentId, uint stableKey, FrameArena arena, ref SceneInvalidation invalidation) =>
        _inner.OnAccessibilityFocus(componentId, stableKey, arena, ref invalidation);

    /// <inheritdoc />
    public bool OnAccessibilitySetValue(uint componentId, uint stableKey, string value, FrameArena arena, ref SceneInvalidation invalidation) =>
        _inner.OnAccessibilitySetValue(componentId, stableKey, value, arena, ref invalidation);

    /// <inheritdoc />
    public bool OnAccessibilitySetSelectedTextRange(
        uint componentId,
        uint stableKey,
        int locationUtf16,
        int lengthUtf16,
        FrameArena arena,
        ref SceneInvalidation invalidation) =>
        _inner.OnAccessibilitySetSelectedTextRange(componentId, stableKey, locationUtf16, lengthUtf16, arena, ref invalidation);

    /// <inheritdoc />
    public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation)
    {
        if (key == KeyCode.T)
        {
            TogglePaletteShortcut(ref invalidation);
            return true;
        }

        bool handled = _inner.OnKeyDown(key, ref invalidation);
        SyncPendingScheme(ref invalidation);
        return handled;
    }

    /// <inheritdoc />
    public bool OnKeyDown(KeyCode key, KeyModifiers modifiers, ref SceneInvalidation invalidation, FrameArena arena, bool isRepeat)
    {
        bool handled = _inner.OnKeyDown(key, modifiers, ref invalidation, arena, isRepeat);
        if (!handled && key == KeyCode.T && !isRepeat && (modifiers & ~KeyModifiers.Shift) == KeyModifiers.None)
        {
            TogglePaletteShortcut(ref invalidation);
            return true;
        }

        SyncPendingScheme(ref invalidation);
        return handled;
    }

    /// <inheritdoc />
    public bool OnKeyUp(KeyCode key, KeyModifiers modifiers, ref SceneInvalidation invalidation, FrameArena arena) =>
        _inner.OnKeyUp(key, modifiers, ref invalidation, arena);

    /// <inheritdoc />
    public bool OnModifiersChanged(KeyModifiers modifiers, ref SceneInvalidation invalidation) =>
        _inner.OnModifiersChanged(modifiers, ref invalidation);

    /// <inheritdoc />
    public bool OnTextInput(ReadOnlySpan<byte> utf8, FrameArena arena, ref SceneInvalidation invalidation) =>
        _inner.OnTextInput(utf8, arena, ref invalidation);

    /// <inheritdoc />
    public bool OnPointerEvent(in PointerInputEvent e, FrameArena arena, ref SceneInvalidation invalidation)
    {
        bool handled = _inner.OnPointerEvent(in e, arena, ref invalidation);
        SyncPendingScheme(ref invalidation);
        return handled;
    }

    /// <inheritdoc />
    public bool OnPointerCancel(ref SceneInvalidation invalidation) =>
        _inner.OnPointerCancel(ref invalidation);

    /// <inheritdoc />
    public void OnWindowResignKey(ref SceneInvalidation invalidation) =>
        _inner.OnWindowResignKey(ref invalidation);

    /// <inheritdoc />
    public bool OnPinchEvent(in PinchInputEvent e, FrameArena arena, ref SceneInvalidation invalidation) =>
        _inner.OnPinchEvent(in e, arena, ref invalidation);

    /// <inheritdoc />
    public bool TickGestureTimers(FrameArena arena, float deltaTimeSeconds, ref SceneInvalidation invalidation) =>
        _inner.TickGestureTimers(arena, deltaTimeSeconds, ref invalidation);

    /// <inheritdoc />
    public void OnLifecycleChanged(AppLifecycleState state, ref SceneInvalidation invalidation) =>
        _inner.OnLifecycleChanged(state, ref invalidation);

    /// <inheritdoc />
    public void OnMemoryPressure(MemoryPressureLevel level, ref SceneInvalidation invalidation) =>
        _inner.OnMemoryPressure(level, ref invalidation);

    /// <inheritdoc />
    public void OnAccessibilityPreferencesChanged(in AccessibilityPreferences preferences, ref SceneInvalidation invalidation)
    {
        _inner.OnAccessibilityPreferencesChanged(in preferences, ref invalidation);
        _osScheme = preferences.SystemColorScheme;
        if (_requestedScheme == ColorScheme.System)
        {
            ApplyEffectivePalette(_osScheme == SystemColorScheme.Dark, ref invalidation);
        }
    }

    /// <inheritdoc />
    public bool TickAnimations(float deltaTimeSeconds, ref SceneInvalidation invalidation) =>
        _inner.TickAnimations(deltaTimeSeconds, ref invalidation);

    /// <inheritdoc />
    public void OnAfterRender(FrameArena arena) => _inner.OnAfterRender(arena);

    /// <inheritdoc />
    public void Render(ref FrameBuilder b, ViewportMetrics viewport) => _inner.Render(ref b, viewport);

    /// <summary>Flushes any pending scheme button selection from <see cref="M16ShowcaseShell"/> into <paramref name="invalidation"/>.</summary>
    public void SyncPendingScheme(ref SceneInvalidation invalidation)
    {
        if (!_shell.TryConsumePendingScheme(out ColorScheme nextScheme))
        {
            return;
        }

        _requestedScheme = nextScheme;
        bool wantDark = nextScheme switch
        {
            ColorScheme.Light => false,
            ColorScheme.Dark => true,
            _ => _osScheme == SystemColorScheme.Dark,
        };
        ApplyEffectivePalette(wantDark, ref invalidation);
    }

    private void TogglePaletteShortcut(ref SceneInvalidation invalidation)
    {
        bool nextDark = !_effectiveDark;
        _requestedScheme = nextDark ? ColorScheme.Dark : ColorScheme.Light;
        _shell.SyncSchemeSelection(_requestedScheme);
        ApplyEffectivePalette(nextDark, ref invalidation);
    }

    private void ApplyEffectivePalette(bool wantDark, ref SceneInvalidation invalidation)
    {
        if (wantDark == _effectiveDark)
        {
            return;
        }

        _effectiveDark = wantDark;
        _shell.SyncEffectiveColorScheme(_effectiveDark ? SystemColorScheme.Dark : SystemColorScheme.Light);
        invalidation.SwapThemePalette(_effectiveDark ? ThemePalettes.Dark : ThemePalettes.Light);
    }
}
