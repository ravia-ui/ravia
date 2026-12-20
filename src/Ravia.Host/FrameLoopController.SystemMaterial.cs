namespace Ravia.Host;

public sealed partial class FrameLoopController
{
    private bool _windowMaterialTransparentRequested;
    private bool _windowMaterialBackdropActiveForFrame;
    private Action<RenderCapabilities>? _onRenderCapabilitiesChanged;

    /// <summary>
    /// True when the active frame's window-level behind-window material backdrop is live
    /// (requested, <see cref="RenderCapabilities.SystemMaterial"/> enabled, glass not degraded,
    /// and the scene's root node is non-opaque).
    /// </summary>
    internal bool IsWindowMaterialBackdropActiveForFrame => _windowMaterialBackdropActiveForFrame;

    /// <summary>
    /// Updates whether the host window requests a full-window behind-window system material backdrop
    /// (<c>WindowOptions.Material != WindowMaterial.None</c>). Marks layout dirty on change (0 B GC).
    /// </summary>
    public void SetWindowMaterialTransparentBackdropRequested(bool requested)
    {
        if (_windowMaterialTransparentRequested == requested)
        {
            return;
        }

        _windowMaterialTransparentRequested = requested;
        _layoutDirty = true;
    }

    /// <summary>
    /// Registers an optional host callback invoked whenever <see cref="SetRenderCapabilities"/>
    /// is called with the sanitized requested <see cref="RenderCapabilities"/> mask (including when
    /// it matches a host-clamped active mask so hosts can persist explicit disables).
    /// </summary>
    public void SetRenderCapabilitiesChangedHandler(Action<RenderCapabilities>? handler)
    {
        _onRenderCapabilitiesChanged = handler;
    }

    /// <summary>
    /// Invalidates memoized <see cref="SystemMaterial"/> subtrees on the active scene and marks the
    /// demand-driven frame loop dirty when an attached <see cref="ISystemMaterialProvider"/> changes
    /// availability on the same instance (0 B GC).
    /// </summary>
    public void InvalidateSystemMaterialProvider()
    {
        _scene.InvalidateSystemMaterialProvider();
        _layoutDirty = true;
    }

    /// <summary>
    /// Returns <c>true</c> when <paramref name="arena"/>'s root node paints a fully opaque background
    /// (<c>alpha == 255</c>, <c>VisualEffect.Opacity &gt;= 0.999f</c>, not <see cref="ElementKind.NativeHost"/>,
    /// and not <see cref="StyleFlags.DisplayNone"/>), triggering the <c>FX5</c> opaque-fill idle bypass (0 B GC).
    /// </summary>
    internal static bool IsRootNodeBackgroundOpaque(FrameArena arena)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        if (nodes.IsEmpty)
        {
            return false;
        }

        ref readonly ElementNode root = ref nodes[0];
        if (root.Kind == ElementKind.NativeHost || root.Style.IsDisplayNone)
        {
            return false;
        }

        uint fxIdx = root.Style.VisualEffectIndex;
        if (fxIdx != 0u)
        {
            ReadOnlySpan<VisualEffect> effects = arena.ActiveVisualEffects;
            if (fxIdx <= (uint)effects.Length)
            {
                float opacity = effects[(int)(fxIdx - 1u)].Opacity;
                if (!float.IsFinite(opacity) || opacity < 0.999f)
                {
                    return false;
                }
            }
        }

        ref readonly ThemePalette palette = ref arena.ActivePalette;
        return FxFallbackPolicy.IsOpaque(root.Style.Background, in palette);
    }

    private bool EvaluateWindowMaterialBackdropForFrame()
    {
        bool active = _windowMaterialTransparentRequested &&
            (_arena.ActiveCapabilities & RenderCapabilities.SystemMaterial) != 0 &&
            !_accessibilityPreferences.ShouldDegradeGlass &&
            !IsRootNodeBackgroundOpaque(_arena);
        _windowMaterialBackdropActiveForFrame = active;
        return active;
    }

    private void ReconcileNativeHostsAndSwapchainTransparency(bool windowBackdropActive)
    {
        // D10b + D6a: interactive overlays stay synced visible on an opaque swapchain; only visible
        // true underlays or an active non-opaque-root window-level material enable transparent compositing.
        INativeOverlayFrameSink? overlaySink = NativeOverlaySink;
        if (!_transparentSwapchainSupported)
        {
            if (_scene.HasNativeHosts)
            {
                _ = _scene.SyncNativeHosts(_arena, hostVisible: overlaySink is not null);
            }

            _windowMaterialBackdropActiveForFrame = false;
            if (!_isolated) overlaySink?.OnNativeHostsSynced(_arena, _transparentSwapchainActive);
            return;
        }

        bool anyVisibleUnderlay = _scene.HasNativeHosts && _scene.SyncNativeHosts(_arena, hostVisible: true);
        bool wantTransparent = WantTransparentSwapchain(overlaySink, anyVisibleUnderlay) || windowBackdropActive;
        if (!SetTransparentSwapchainIfChanged(wantTransparent) && wantTransparent)
        {
            // Swapchain rejected transparent compositing (UnsupportedFormat): deactivate underlays and
            // window material immediately so no unbacked transparent holes or hidden views remain.
            _windowMaterialBackdropActiveForFrame = false;
            if (_scene.HasNativeHosts)
            {
                _ = _scene.SyncNativeHosts(_arena, hostVisible: overlaySink is not null);
            }
        }

        if (!_isolated) overlaySink?.OnNativeHostsSynced(_arena, _transparentSwapchainActive);
    }
}
