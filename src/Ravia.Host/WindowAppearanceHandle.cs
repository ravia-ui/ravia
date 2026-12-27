using System.Diagnostics.CodeAnalysis;

namespace Ravia.Host;

/// <summary>
/// Per-window <see cref="IWindowAppearanceHandle"/> owned by <see cref="HostAppearanceCoordinator"/>
/// implementing Path A double-buffered desired vs published appearance state, independent
/// <see cref="AppearanceSnapshot.InheritsSystem"/> and <see cref="AppearanceSnapshot.InheritsColorScheme"/>
/// tracking, pre-frame coalescing, disposal safety, and <c>0 B</c> steady-state GC (<c>M16d.1</c> / <c>D9a</c>).
/// </summary>
internal sealed class WindowAppearanceHandle : IWindowAppearanceHandle
{
    private readonly HostAppearanceCoordinator _owner;
    private readonly IStyleInvalidationTarget? _primaryTarget;
    private readonly IStyleInvalidationTarget? _additionalTarget;
    private readonly bool _coalesceNotifications;
    private readonly ThemePalette? _windowLightPalette;
    private readonly ThemePalette? _windowDarkPalette;

    private FrameLoopController? _controller;
    private volatile bool _disposed;
    private bool _flushingSingle;

    // Desired state (strictly guarded by _owner.Gate).
    private bool _inheritsSystem = true;
    private bool _inheritsScheme = true;
    private DesignSystemId _overrideSystemId;
    private ColorScheme _overrideScheme;
    private bool _needsMetadataSync;
    private bool _systemFromUi;
    private bool _schemeFromUi;
    private bool _providerFromUi;
    private IStyleProvider? _lastDesiredProvider;
    private AppearanceSnapshot _lastDesired;

    // Published state (read under _owner.Gate; mutated strictly on UI thread during flush or non-stepping equal-value fast path).
    private AppearanceSnapshot _publishedSnapshot;
    private IStyleProvider? _publishedProvider;
    private ThemePalette _publishedPalette;

    // Lock-free fast-path flag read by FrameLoopController.IsDirty (1 = visual diff pending, 0 = clean).
    private int _hasPendingVisualWork;

    internal WindowAppearanceHandle(
        HostAppearanceCoordinator owner,
        IStyleInvalidationTarget? primaryTarget,
        IStyleInvalidationTarget? additionalTarget,
        bool coalesceNotifications,
        DesignSystemId initialSystem,
        IStyleProvider? initialProvider,
        ColorScheme initialRequestedScheme,
        SystemColorScheme initialEffectiveScheme,
        in ThemePalette initialPalette,
        uint initialVersion,
        in ThemePalette? windowLightPalette = null,
        in ThemePalette? windowDarkPalette = null)
    {
        _owner = owner;
        _primaryTarget = primaryTarget;
        _additionalTarget = ReferenceEquals(primaryTarget, additionalTarget) ? null : additionalTarget;
        _coalesceNotifications = coalesceNotifications;
        _windowLightPalette = windowLightPalette;
        _windowDarkPalette = windowDarkPalette;
        _publishedProvider = initialProvider;
        _publishedPalette = initialPalette;
        _publishedSnapshot = new AppearanceSnapshot(
            EffectiveSystemId: initialSystem,
            RequestedColorScheme: initialRequestedScheme,
            EffectiveColorScheme: initialEffectiveScheme,
            InheritsSystem: true,
            InheritsColorScheme: true,
            StyleVersion: initialVersion);
    }

    public bool IsDisposed => _disposed;

    /// <summary>True when a visual appearance change is pending for this window (lock-free, 0 B GC).</summary>
    internal bool HasPendingVisualWork => Volatile.Read(ref _hasPendingVisualWork) != 0;

    /// <summary>True when either visual work or off-thread metadata sync is pending (called under <see cref="HostAppearanceCoordinator.Gate"/>).</summary>
    internal bool NeedsFlushLocked => !_disposed && (Volatile.Read(ref _hasPendingVisualWork) != 0 || _needsMetadataSync);

    // A worker refreshing the desired state must not hide a still-pending UI callback mutation.
    internal bool HasPendingUiMutationLocked => NeedsFlushLocked && (_systemFromUi || _schemeFromUi || _providerFromUi);

    internal bool IsFlushingSingleLocked => _flushingSingle;

    internal bool CoalesceNotifications => _coalesceNotifications;

    internal HostAppearanceCoordinator Coordinator => _owner;

    public AppearanceSnapshot Current
    {
        get
        {
            lock (_owner.Gate)
            {
                return _publishedSnapshot;
            }
        }
    }

    public IStyleProvider? ActiveProvider
    {
        get
        {
            lock (_owner.Gate)
            {
                return _publishedProvider;
            }
        }
    }

    public bool TryGetProvider(DesignSystemId systemId, [NotNullWhen(true)] out IStyleProvider? provider) =>
        _owner.TryFindProvider(systemId, out provider);

    public bool SetDesignSystem(DesignSystemId systemId)
    {
        if (_disposed || !_owner.TryFindProvider(systemId, out _))
        {
            return false;
        }

        bool shouldPost;
        bool shouldFlushInline;

        lock (_owner.Gate)
        {
            if (_disposed || _owner.IsDisposedLocked)
            {
                return false;
            }

            _inheritsSystem = false;
            _overrideSystemId = systemId;
            CommitMutationLocked(out shouldPost, out shouldFlushInline);
        }

        FinishMutationOutsideLock(shouldPost, shouldFlushInline);
        return true;
    }

    public bool SetColorScheme(ColorScheme scheme)
    {
        HostAppearanceCoordinator.ValidateColorScheme(scheme, nameof(scheme));
        if (_disposed)
        {
            return false;
        }

        bool shouldPost;
        bool shouldFlushInline;

        lock (_owner.Gate)
        {
            if (_disposed || _owner.IsDisposedLocked)
            {
                return false;
            }

            _inheritsScheme = false;
            _overrideScheme = scheme;
            CommitMutationLocked(out shouldPost, out shouldFlushInline);
        }

        FinishMutationOutsideLock(shouldPost, shouldFlushInline);
        return true;
    }

    public bool ClearDesignSystemOverride()
    {
        if (_disposed)
        {
            return false;
        }

        bool shouldPost;
        bool shouldFlushInline;

        lock (_owner.Gate)
        {
            if (_disposed || _owner.IsDisposedLocked || _inheritsSystem)
            {
                return false;
            }

            _inheritsSystem = true;
            _overrideSystemId = DesignSystemId.None;
            CommitMutationLocked(out shouldPost, out shouldFlushInline);
        }

        FinishMutationOutsideLock(shouldPost, shouldFlushInline);
        return true;
    }

    public bool ClearColorSchemeOverride()
    {
        if (_disposed)
        {
            return false;
        }

        bool shouldPost;
        bool shouldFlushInline;

        lock (_owner.Gate)
        {
            if (_disposed || _owner.IsDisposedLocked || _inheritsScheme)
            {
                return false;
            }

            _inheritsScheme = true;
            _overrideScheme = ColorScheme.System;
            CommitMutationLocked(out shouldPost, out shouldFlushInline);
        }

        FinishMutationOutsideLock(shouldPost, shouldFlushInline);
        return true;
    }

    /// <summary>
    /// Toggles the window's desired explicit <see cref="ColorScheme"/> between <see cref="ColorScheme.Light"/>
    /// and <see cref="ColorScheme.Dark"/> reading the latest desired state under lock so rapid <c>KeyCode.T</c>
    /// presses before flush alternate cleanly (<c>Light -&gt; Dark -&gt; Light</c>).
    /// </summary>
    internal bool ToggleColorScheme()
    {
        if (_disposed)
        {
            return false;
        }

        bool shouldPost;
        bool shouldFlushInline;

        lock (_owner.Gate)
        {
            if (_disposed || _owner.IsDisposedLocked)
            {
                return false;
            }

            ColorScheme currentRequested = _inheritsScheme ? _owner.AppColorSchemeLocked : _overrideScheme;
            SystemColorScheme currentEffective = _owner.ResolveEffectiveSchemeLocked(currentRequested);
            _inheritsScheme = false;
            _overrideScheme = currentEffective == SystemColorScheme.Dark
                ? ColorScheme.Light
                : ColorScheme.Dark;
            CommitMutationLocked(out shouldPost, out shouldFlushInline);
        }

        FinishMutationOutsideLock(shouldPost, shouldFlushInline);
        return true;
    }

    private void CommitMutationLocked(out bool shouldPost, out bool shouldFlushInline)
    {
        shouldPost = false;
        shouldFlushInline = false;
        RecomputePendingLocked(_owner.IsOnUiThread(), out bool needsFlush, out bool immediateFlush);
        if (immediateFlush)
        {
            shouldFlushInline = true;
        }
        else if (needsFlush)
        {
            shouldPost = _owner.RequestFlushLocked();
        }
        else
        {
            _owner.RefreshPendingFlushFlagLocked();
        }
    }

    private void FinishMutationOutsideLock(bool shouldPost, bool shouldFlushInline)
    {
        if (shouldFlushInline)
        {
            FlushSingleOnUiThread(refreshCoordinatorFlag: true);
        }
        else if (shouldPost)
        {
            _owner.PostFlushOutsideLock();
        }
    }

    internal void NotifyOsColorSchemeChanged(SystemColorScheme osScheme)
    {
        if (_disposed)
        {
            return;
        }

        _owner.SetOsColorScheme(osScheme);
    }

    internal void BindController(FrameLoopController controller, bool applyInitialPalette)
    {
        ArgumentNullException.ThrowIfNull(controller);
        IStyleProvider? initialProvider;
        ThemePalette initialPalette;
        lock (_owner.Gate)
        {
            if (_disposed)
            {
                return;
            }

            _controller = controller;
            initialProvider = _publishedProvider;
            initialPalette = _publishedPalette;
        }

        controller.AttachAppearanceHandle(this, initialProvider, in initialPalette, applyInitialPalette);
    }

    public void FlushPendingNotifications()
    {
        if (_disposed)
        {
            return;
        }

        if (!_owner.IsOnUiThread())
        {
            bool shouldPost = false;
            lock (_owner.Gate)
            {
                if (!_disposed && NeedsFlushLocked)
                {
                    shouldPost = _owner.RequestFlushLocked();
                }
            }

            if (shouldPost)
            {
                _owner.PostFlushOutsideLock();
            }

            return;
        }

        if (IsControllerStepping)
        {
            return;
        }

        FlushSingleOnUiThread(refreshCoordinatorFlag: true);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        FrameLoopController? controllerToDetach;
        lock (_owner.Gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _needsMetadataSync = false;
            Volatile.Write(ref _hasPendingVisualWork, 0);
            controllerToDetach = _controller;
            _controller = null;
        }

        controllerToDetach?.DetachAppearanceHandle(this);
        _owner.DetachWindow(this);
    }

    internal void MarkDisposedFromCoordinator()
    {
        FrameLoopController? controllerToDetach;
        lock (_owner.Gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _needsMetadataSync = false;
            Volatile.Write(ref _hasPendingVisualWork, 0);
            controllerToDetach = _controller;
            _controller = null;
        }

        controllerToDetach?.DetachAppearanceHandle(this);
    }

    internal void RecomputePendingLocked(bool onUiThread, out bool needsFlush, out bool immediateFlush)
    {
        needsFlush = false;
        immediateFlush = false;
        if (_disposed)
        {
            _needsMetadataSync = false;
            Volatile.Write(ref _hasPendingVisualWork, 0);
            return;
        }

        ComputeDesiredLocked(
            out DesignSystemId desiredSystem,
            out IStyleProvider? desiredProvider,
            out ColorScheme desiredRequestedScheme,
            out SystemColorScheme desiredEffectiveScheme,
            out ThemePalette desiredPalette);

        // Reevaluation alone is not a UI mutation. A repeated setter or an app default
        // overridden by this window can leave an outstanding worker update unchanged.
        var desired = new AppearanceSnapshot(desiredSystem, desiredRequestedScheme, desiredEffectiveScheme,
            _inheritsSystem, _inheritsScheme, StyleVersion: 0);
        bool pending = NeedsFlushLocked;
        _systemFromUi = pending && desired.EffectiveSystemId == _lastDesired.EffectiveSystemId &&
            desired.InheritsSystem == _lastDesired.InheritsSystem ? _systemFromUi : onUiThread;
        _schemeFromUi = pending && desired.RequestedColorScheme == _lastDesired.RequestedColorScheme &&
            desired.EffectiveColorScheme == _lastDesired.EffectiveColorScheme &&
            desired.InheritsColorScheme == _lastDesired.InheritsColorScheme ? _schemeFromUi : onUiThread;
        _systemFromUi &= desiredSystem != _publishedSnapshot.EffectiveSystemId || _inheritsSystem != _publishedSnapshot.InheritsSystem;
        _schemeFromUi &= desiredRequestedScheme != _publishedSnapshot.RequestedColorScheme ||
            desiredEffectiveScheme != _publishedSnapshot.EffectiveColorScheme || _inheritsScheme != _publishedSnapshot.InheritsColorScheme;
        // Hot reload can change the provider without switching design systems. Track
        // its origin independently so a worker reload cannot mask a UI system change.
        _providerFromUi = !ReferenceEquals(desiredProvider, _publishedProvider) &&
            (pending && ReferenceEquals(desiredProvider, _lastDesiredProvider) ? _providerFromUi : onUiThread);
        _lastDesiredProvider = desiredProvider;
        _lastDesired = desired;

        bool systemChanged = desiredSystem != _publishedSnapshot.EffectiveSystemId;
        bool providerChanged = systemChanged || !ReferenceEquals(desiredProvider, _publishedProvider);
        bool schemeChanged = desiredEffectiveScheme != _publishedSnapshot.EffectiveColorScheme;
        bool paletteChanged = schemeChanged || !HostAppearanceCoordinator.ThemePalettesEqual(in desiredPalette, in _publishedPalette);
        bool hasVisualDiff = providerChanged || paletteChanged;
        bool hasMetadataDiff =
            desiredRequestedScheme != _publishedSnapshot.RequestedColorScheme ||
            _inheritsSystem != _publishedSnapshot.InheritsSystem ||
            _inheritsScheme != _publishedSnapshot.InheritsColorScheme;

        if (!hasVisualDiff)
        {
            Volatile.Write(ref _hasPendingVisualWork, 0);
            if (!hasMetadataDiff)
            {
                _needsMetadataSync = false;
                return;
            }

            // Equal-value UI-thread pin/clear fast path ONLY when no visual change is in flight and not mid-render.
            if (onUiThread && !IsControllerStepping)
            {
                _publishedSnapshot = new AppearanceSnapshot(
                    EffectiveSystemId: _publishedSnapshot.EffectiveSystemId,
                    RequestedColorScheme: desiredRequestedScheme,
                    EffectiveColorScheme: _publishedSnapshot.EffectiveColorScheme,
                    InheritsSystem: _inheritsSystem,
                    InheritsColorScheme: _inheritsScheme,
                    StyleVersion: _publishedSnapshot.StyleVersion);
                _publishedProvider = desiredProvider;
                _needsMetadataSync = false;
                return;
            }

            _needsMetadataSync = true;
            needsFlush = true;
            return;
        }

        _needsMetadataSync = hasMetadataDiff;
        Volatile.Write(ref _hasPendingVisualWork, 1);
        needsFlush = true;
        if (!_coalesceNotifications && onUiThread && !IsControllerStepping)
        {
            immediateFlush = true;
        }
    }

    internal void FlushSingleOnUiThread(bool refreshCoordinatorFlag)
    {
        if (_disposed)
        {
            return;
        }

        lock (_owner.Gate)
        {
            if (_disposed || _flushingSingle)
            {
                return;
            }

            _flushingSingle = true;
        }

        const int maxSingleDrainPasses = 32;
        bool exceededMaxPasses = false;
        bool faulted = false;
        try
        {
            for (int pass = 0; pass < maxSingleDrainPasses; pass++)
            {
                StyleImpact impact;
                uint version;
                IStyleProvider? nextProvider;
                ThemePalette nextPalette;
                bool paletteChanged;
                FrameLoopController? controller;

                lock (_owner.Gate)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    ComputeDesiredLocked(
                        out DesignSystemId desiredSystem,
                        out nextProvider,
                        out ColorScheme desiredRequestedScheme,
                        out SystemColorScheme desiredEffectiveScheme,
                        out nextPalette);

                    bool systemChanged = desiredSystem != _publishedSnapshot.EffectiveSystemId;
                    bool providerChanged = systemChanged || !ReferenceEquals(nextProvider, _publishedProvider);
                    bool schemeChanged = desiredEffectiveScheme != _publishedSnapshot.EffectiveColorScheme;
                    paletteChanged = schemeChanged || !HostAppearanceCoordinator.ThemePalettesEqual(in nextPalette, in _publishedPalette);

                    impact = StyleImpact.None;
                    if (providerChanged)
                    {
                        impact |= StyleImpactClassifier.ClassifyProviderSwitch(_publishedProvider, nextProvider);
                    }

                    if (paletteChanged)
                    {
                        impact |= StyleImpact.PaletteOnly;
                    }

                    bool metadataChanged =
                        providerChanged ||
                        desiredRequestedScheme != _publishedSnapshot.RequestedColorScheme ||
                        _inheritsSystem != _publishedSnapshot.InheritsSystem ||
                        _inheritsScheme != _publishedSnapshot.InheritsColorScheme;

                    Volatile.Write(ref _hasPendingVisualWork, 0);
                    _needsMetadataSync = false;

                    if (impact == StyleImpact.None)
                    {
                        FrameLoopController? metadataController = null;
                        if (metadataChanged)
                        {
                            _publishedSnapshot = new AppearanceSnapshot(
                                EffectiveSystemId: desiredSystem,
                                RequestedColorScheme: desiredRequestedScheme,
                                EffectiveColorScheme: _publishedSnapshot.EffectiveColorScheme,
                                InheritsSystem: _inheritsSystem,
                                InheritsColorScheme: _inheritsScheme,
                                StyleVersion: _publishedSnapshot.StyleVersion);
                            _publishedProvider = nextProvider;
                            if (providerChanged)
                            {
                                metadataController = _controller;
                            }
                        }

                        if (refreshCoordinatorFlag)
                        {
                            _owner.RefreshPendingFlushFlagLocked();
                        }

                        if (metadataController is not null)
                        {
                            controller = metadataController;
                            version = _publishedSnapshot.StyleVersion;
                        }
                        else
                        {
                            return;
                        }
                    }
                    else
                    {
                        version = _owner.NextVersionLocked();
                        _publishedSnapshot = new AppearanceSnapshot(
                            EffectiveSystemId: desiredSystem,
                            RequestedColorScheme: desiredRequestedScheme,
                            EffectiveColorScheme: desiredEffectiveScheme,
                            InheritsSystem: _inheritsSystem,
                            InheritsColorScheme: _inheritsScheme,
                            StyleVersion: version);
                        _publishedProvider = nextProvider;
                        _publishedPalette = nextPalette;
                        controller = _controller;

                        if (refreshCoordinatorFlag)
                        {
                            _owner.RefreshPendingFlushFlagLocked();
                        }
                    }
                }

                if (_disposed)
                {
                    return;
                }

                if (impact == StyleImpact.None)
                {
                    controller?.ApplyStyleProviderWithoutInvalidating(nextProvider);
                }
                else
                {
                    if (controller is not null)
                    {
                        controller.ApplyAppearanceInvalidation(version, impact, nextProvider, in nextPalette, paletteChanged);
                    }
                    else
                    {
                        _primaryTarget?.InvalidateStyles(version, impact);
                    }

                    if (!_disposed && _additionalTarget is not null)
                    {
                        _additionalTarget.InvalidateStyles(version, impact);
                    }
                }

                // Only a UI mutation can be reentrant. A concurrent worker has already requested
                // a coordinator flush and must not consume this callback's convergence budget.
                lock (_owner.Gate)
                {
                    if (!HasPendingUiMutationLocked)
                    {
                        if (refreshCoordinatorFlag)
                        {
                            _owner.RefreshPendingFlushFlagLocked();
                        }

                        return;
                    }
                }
            }

            lock (_owner.Gate)
            {
                exceededMaxPasses = HasPendingUiMutationLocked;
            }
        }
        catch
        {
            faulted = true;
            throw;
        }
        finally
        {
            bool repost = false;
            lock (_owner.Gate)
            {
                _flushingSingle = false;
                if (refreshCoordinatorFlag)
                {
                    _owner.RefreshPendingFlushFlagLocked();
                    // A nested UI pump may have consumed the worker's post while this handle
                    // was ineligible. Hand remaining work back after releasing the handle.
                    if (NeedsFlushLocked && !HasPendingUiMutationLocked && !IsControllerStepping)
                    {
                        repost = _owner.RequestWorkerContinuationLocked();
                    }
                }
            }

            if (repost)
            {
                try
                {
                    _owner.PostWorkerContinuation();
                }
                catch when (faulted)
                {
                    // Preserve the original invalidation failure if the dispatcher also throws.
                }
            }
        }

        if (exceededMaxPasses)
        {
            throw new InvalidOperationException(
                $"Reentrant per-window appearance flush exceeded the maximum convergence limit ({maxSingleDrainPasses} passes).");
        }
    }

    internal bool IsControllerStepping => _controller is { IsSteppingFrame: true };

    internal ThemePalette ResolvePalette(IStyleProvider? provider, SystemColorScheme effectiveScheme) =>
        _owner.ResolveWindowPalette(provider, effectiveScheme, in _windowLightPalette, in _windowDarkPalette);

    private void ComputeDesiredLocked(
        out DesignSystemId desiredSystem,
        out IStyleProvider? desiredProvider,
        out ColorScheme desiredRequestedScheme,
        out SystemColorScheme desiredEffectiveScheme,
        out ThemePalette desiredPalette)
    {
        desiredSystem = _inheritsSystem ? _owner.AppSystemIdLocked : _overrideSystemId;
        desiredProvider = _owner.TryFindProvider(desiredSystem, out IStyleProvider? found) ? found : null;
        desiredRequestedScheme = _inheritsScheme ? _owner.AppColorSchemeLocked : _overrideScheme;
        desiredEffectiveScheme = _owner.ResolveEffectiveSchemeLocked(desiredRequestedScheme);
        desiredPalette = _owner.ResolveWindowPalette(
            desiredProvider,
            desiredEffectiveScheme,
            in _windowLightPalette,
            in _windowDarkPalette);
    }
}
