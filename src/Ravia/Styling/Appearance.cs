using System.Diagnostics.CodeAnalysis;

namespace Ravia;

/// <summary>
/// Frozen host-to-cache style invalidation seam decoupling live appearance switching (<c>D9a</c>)
/// from selective component memoization invalidation (<c>A9b</c>).
/// </summary>
public interface IStyleInvalidationTarget
{
    /// <summary>
    /// Signals that the active design system or color scheme changed to <paramref name="version"/>
    /// with the specified <paramref name="impact"/>. <see cref="StyleImpact.None"/> MUST be a strict no-op (0 B GC).
    /// </summary>
    void InvalidateStyles(uint version, StyleImpact impact);
}

/// <summary>
/// Deterministic zero-GC test fake for <see cref="IStyleInvalidationTarget"/> recording call counts,
/// versions, and impacts without requiring a live window or GPU swapchain.
/// </summary>
public sealed class FakeStyleInvalidationTarget : IStyleInvalidationTarget
{
    private int _callCount;
    private uint _lastVersion;
    private StyleImpact _lastImpact;
    private StyleImpact _accumulatedImpact;

    /// <summary>Total number of non-empty <see cref="InvalidateStyles"/> notifications received.</summary>
    public int CallCount => _callCount;

    /// <summary>Most recent <c>version</c> passed to <see cref="InvalidateStyles"/>.</summary>
    public uint LastVersion => _lastVersion;

    /// <summary>Most recent <see cref="StyleImpact"/> passed to <see cref="InvalidateStyles"/>.</summary>
    public StyleImpact LastImpact => _lastImpact;

    /// <summary>Bitwise union of all <see cref="StyleImpact"/> flags received since construction or <see cref="Reset"/>.</summary>
    public StyleImpact AccumulatedImpact => _accumulatedImpact;

    /// <inheritdoc />
    public void InvalidateStyles(uint version, StyleImpact impact)
    {
        if (impact == StyleImpact.None)
        {
            return;
        }

        _callCount++;
        _lastVersion = version;
        _lastImpact = impact;
        _accumulatedImpact |= impact;
    }

    /// <summary>Resets all recorded counters and impact flags (0 B GC).</summary>
    public void Reset()
    {
        _callCount = 0;
        _lastVersion = 0u;
        _lastImpact = StyleImpact.None;
        _accumulatedImpact = StyleImpact.None;
    }
}

/// <summary>
/// Immutable appearance snapshot tracking effective system/scheme values separately from their
/// inheritance flags (0 B GC).
/// </summary>
public readonly record struct AppearanceSnapshot(
    DesignSystemId EffectiveSystemId,
    ColorScheme RequestedColorScheme,
    SystemColorScheme EffectiveColorScheme,
    bool InheritsSystem,
    bool InheritsColorScheme,
    uint StyleVersion);

/// <summary>
/// Host-bound runtime appearance service switching design systems and color schemes independently
/// without remounting components or losing focus, selection, scroll, or capture.
/// </summary>
public interface IAppearanceService
{
    /// <summary>Current effective appearance snapshot (0 B GC).</summary>
    AppearanceSnapshot Current { get; }

    /// <summary>Currently active immutable <see cref="IStyleProvider"/>, or <c>null</c> when none is registered.</summary>
    IStyleProvider? ActiveProvider { get; }

    /// <summary>Looks up a registered <see cref="IStyleProvider"/> by <paramref name="systemId"/> without mutating state (0 B GC).</summary>
    bool TryGetProvider(DesignSystemId systemId, [NotNullWhen(true)] out IStyleProvider? provider);

    /// <summary>
    /// Selects <paramref name="systemId"/> on this scope. Returns <c>false</c> without mutating when
    /// <paramref name="systemId"/> is unknown. Setting a value equal to the current inherited default
    /// flips <see cref="AppearanceSnapshot.InheritsSystem"/> to <c>false</c> without scheduling invalidation work.
    /// </summary>
    bool SetDesignSystem(DesignSystemId systemId);

    /// <summary>
    /// Selects <paramref name="scheme"/> (<see cref="ColorScheme.System"/>, <see cref="ColorScheme.Light"/>,
    /// or <see cref="ColorScheme.Dark"/>) independently of <see cref="DesignSystemId"/>.
    /// </summary>
    bool SetColorScheme(ColorScheme scheme);

    /// <summary>Clears a window-level design-system override so the window inherits the latest application default.</summary>
    bool ClearDesignSystemOverride();

    /// <summary>Clears a window-level color-scheme override so the window inherits the latest application default.</summary>
    bool ClearColorSchemeOverride();
}

/// <summary>
/// Per-window <see cref="IAppearanceService"/> handle supporting queued notification coalescing
/// and disposal-safe teardown.
/// </summary>
public interface IWindowAppearanceHandle : IAppearanceService, IDisposable
{
    /// <summary>True once this window handle has been disposed (subsequent updates never notify its target).</summary>
    bool IsDisposed { get; }

    /// <summary>Flushes any coalesced pending invalidation onto the window's <see cref="IStyleInvalidationTarget"/> (0 B GC).</summary>
    void FlushPendingNotifications();
}

/// <summary>
/// Frozen deterministic host fake proving application-level appearance defaults, independent
/// per-window system and color-scheme inheritance, OS scheme propagation, notification coalescing,
/// and disposal-safe cancellation (all 6 rows of the <c>M16</c> Window Experiment).
/// </summary>
public sealed class FakeAppearanceHostService
{
    private readonly IStyleProvider[] _providers;
    private readonly List<WindowHandle> _windows = new(4);
    private WindowHandle[] _broadcastScratch = new WindowHandle[4];
    private bool _broadcasting;
    private bool _broadcastDirty;
    private bool _needsResync;
    private StyleImpact _pendingBroadcastSwitchImpact;
    private DesignSystemId _appSystemId;
    private ColorScheme _appColorScheme;
    private SystemColorScheme _osColorScheme;
    private uint _styleVersion = 1u;

    /// <summary>Creates a <see cref="FakeAppearanceHostService"/> seeded with <paramref name="providers"/>.</summary>
    public FakeAppearanceHostService(
        DesignSystemId initialSystem,
        ColorScheme initialAppScheme,
        SystemColorScheme initialOsScheme,
        ReadOnlySpan<IStyleProvider> providers)
    {
        if (providers.IsEmpty)
        {
            throw new ArgumentException("At least one IStyleProvider must be supplied.", nameof(providers));
        }

        _providers = providers.ToArray();
        if (!TryFindProvider(initialSystem, out _))
        {
            throw new ArgumentException($"Initial design system '{initialSystem.Value}' is not registered.", nameof(initialSystem));
        }

        _appSystemId = initialSystem;
        _appColorScheme = initialAppScheme;
        _osColorScheme = initialOsScheme;
    }

    /// <summary>Current application default <see cref="DesignSystemId"/>.</summary>
    public DesignSystemId ApplicationSystemId => _appSystemId;

    /// <summary>Current application default <see cref="ColorScheme"/>.</summary>
    public ColorScheme ApplicationColorScheme => _appColorScheme;

    /// <summary>Current simulated operating-system <see cref="SystemColorScheme"/>.</summary>
    public SystemColorScheme OsColorScheme => _osColorScheme;

    /// <summary>Current monotonic host style version.</summary>
    public uint StyleVersion => _styleVersion;

    /// <summary>Creates a new window appearance handle inheriting the current application defaults.</summary>
    public IWindowAppearanceHandle CreateWindow(IStyleInvalidationTarget invalidationTarget, bool deferNotifications = false)
    {
        ArgumentNullException.ThrowIfNull(invalidationTarget);
        var handle = new WindowHandle(this, invalidationTarget, deferNotifications);
        _windows.Add(handle);
        return handle;
    }

    /// <summary>Looks up a registered <see cref="IStyleProvider"/> by <paramref name="systemId"/> (0 B GC).</summary>
    public bool TryFindProvider(DesignSystemId systemId, [NotNullWhen(true)] out IStyleProvider? provider)
    {
        for (int i = 0; i < _providers.Length; i++)
        {
            if (_providers[i].Id == systemId)
            {
                provider = _providers[i];
                return true;
            }
        }

        provider = null;
        return false;
    }

    /// <summary>
    /// Updates the application default design system, notifying only live windows whose
    /// <see cref="AppearanceSnapshot.InheritsSystem"/> is <c>true</c> and whose effective system changed.
    /// </summary>
    public bool SetApplicationDesignSystem(
        DesignSystemId systemId,
        StyleImpact switchImpact = StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint)
    {
        if (!TryFindProvider(systemId, out _))
        {
            return false;
        }

        if (_appSystemId == systemId && !_needsResync)
        {
            return true;
        }

        _appSystemId = systemId;
        _ = NextVersion();
        EnqueueAndDrainBroadcast(switchImpact);
        return true;
    }

    /// <summary>
    /// Updates the application default color scheme, notifying only live windows whose
    /// <see cref="AppearanceSnapshot.InheritsColorScheme"/> is <c>true</c> and whose effective scheme changed.
    /// </summary>
    public bool SetApplicationColorScheme(ColorScheme scheme)
    {
        if (_appColorScheme == scheme && !_needsResync)
        {
            return true;
        }

        _appColorScheme = scheme;
        _ = NextVersion();
        EnqueueAndDrainBroadcast(StyleImpact.None);
        return true;
    }

    /// <summary>
    /// Simulates an OS light/dark preference change, notifying only live windows effectively following
    /// <see cref="ColorScheme.System"/> whose resolved scheme changed (<see cref="StyleImpact.PaletteOnly"/>).
    /// </summary>
    public void SetOsColorScheme(SystemColorScheme osScheme)
    {
        if (_osColorScheme == osScheme && !_needsResync)
        {
            return;
        }

        _osColorScheme = osScheme;
        _ = NextVersion();
        EnqueueAndDrainBroadcast(StyleImpact.None);
    }

    private void EnqueueAndDrainBroadcast(StyleImpact switchImpact)
    {
        _broadcastDirty = true;
        _pendingBroadcastSwitchImpact |= switchImpact;
        if (_broadcasting)
        {
            return;
        }

        _broadcasting = true;
        bool completed = false;
        try
        {
            // Drain coalesced reentrant broadcasts sequentially (0 B GC; always syncs against latest app state).
            const int maxDrainPasses = 32;
            int pass = 0;
            while (_broadcastDirty && pass < maxDrainPasses)
            {
                pass++;
                _broadcastDirty = false;
                StyleImpact currentSwitchImpact = _pendingBroadcastSwitchImpact;
                _pendingBroadcastSwitchImpact = StyleImpact.None;

                int count = SnapshotWindowsIntoScratch();
                try
                {
                    for (int i = 0; i < count; i++)
                    {
                        WindowHandle handle = _broadcastScratch[i];
                        if (!handle.IsDisposed)
                        {
                            // Include any stronger impact queued by earlier windows' reentrant callbacks during this pass.
                            StyleImpact effectiveSwitchImpact = currentSwitchImpact | _pendingBroadcastSwitchImpact;
                            handle.SyncWithApplication(effectiveSwitchImpact);
                        }
                    }
                }
                finally
                {
                    Array.Clear(_broadcastScratch, 0, count);
                }
            }

            if (_broadcastDirty)
            {
                throw new InvalidOperationException(
                    $"Reentrant appearance broadcast exceeded the maximum convergence limit ({maxDrainPasses} passes).");
            }

            completed = true;
            _needsResync = false;
        }
        finally
        {
            if (!completed)
            {
                _needsResync = true;
            }

            _broadcastDirty = false;
            _pendingBroadcastSwitchImpact = StyleImpact.None;
            _broadcasting = false;
        }
    }

    private int SnapshotWindowsIntoScratch()
    {
        int count = _windows.Count;
        if (count == 0)
        {
            return 0;
        }

        if (count > _broadcastScratch.Length)
        {
            int nextSize = _broadcastScratch.Length * 2;
            while (nextSize < count)
            {
                nextSize *= 2;
            }

            _broadcastScratch = new WindowHandle[nextSize];
        }

        for (int i = 0; i < count; i++)
        {
            _broadcastScratch[i] = _windows[i];
        }

        return count;
    }

    private uint NextVersion()
    {
        unchecked
        {
            _styleVersion++;
            if (_styleVersion == 0u)
            {
                _styleVersion = 1u;
            }

            return _styleVersion;
        }
    }

    private SystemColorScheme ResolveEffectiveScheme(ColorScheme requested) => requested switch
    {
        ColorScheme.Light => SystemColorScheme.Light,
        ColorScheme.Dark => SystemColorScheme.Dark,
        _ => _osColorScheme,
    };

    private void DetachWindow(WindowHandle handle)
    {
        int idx = _windows.IndexOf(handle);
        if (idx >= 0)
        {
            _windows.RemoveAt(idx);
        }
    }

    private sealed class WindowHandle : IWindowAppearanceHandle
    {
        private readonly FakeAppearanceHostService _owner;
        private readonly IStyleInvalidationTarget _target;
        private readonly bool _deferNotifications;
        private bool _disposed;
        private bool _inheritsSystem = true;
        private bool _inheritsScheme = true;
        private ColorScheme _overrideScheme;
        private DesignSystemId _effectiveSystemId;
        private SystemColorScheme _effectiveScheme;
        private uint _localVersion;
        private StyleImpact _pendingImpact;
        private uint _pendingVersion;

        public WindowHandle(FakeAppearanceHostService owner, IStyleInvalidationTarget target, bool deferNotifications)
        {
            _owner = owner;
            _target = target;
            _deferNotifications = deferNotifications;
            _effectiveSystemId = owner._appSystemId;
            _effectiveScheme = owner.ResolveEffectiveScheme(owner._appColorScheme);
            _localVersion = owner._styleVersion;
        }

        public bool IsDisposed => _disposed;

        public AppearanceSnapshot Current => new(
            EffectiveSystemId: _effectiveSystemId,
            RequestedColorScheme: _inheritsScheme ? _owner._appColorScheme : _overrideScheme,
            EffectiveColorScheme: _effectiveScheme,
            InheritsSystem: _inheritsSystem,
            InheritsColorScheme: _inheritsScheme,
            StyleVersion: _localVersion);

        public IStyleProvider? ActiveProvider =>
            _owner.TryFindProvider(_effectiveSystemId, out IStyleProvider? p) ? p : null;

        public bool TryGetProvider(DesignSystemId systemId, [NotNullWhen(true)] out IStyleProvider? provider) =>
            _owner.TryFindProvider(systemId, out provider);

        public bool SetDesignSystem(DesignSystemId systemId)
        {
            if (_disposed || !_owner.TryFindProvider(systemId, out _))
            {
                return false;
            }

            bool effectiveChanged = _effectiveSystemId != systemId;
            _inheritsSystem = false;

            if (!effectiveChanged)
            {
                // Pinning a value equal to the current inherited default changes inheritance ONLY (0 frames).
                return true;
            }

            _effectiveSystemId = systemId;
            uint version = _owner.NextVersion();
            _localVersion = version;
            EmitOrQueue(version, StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint);
            return true;
        }

        public bool SetColorScheme(ColorScheme scheme)
        {
            if (_disposed)
            {
                return false;
            }

            SystemColorScheme nextEffective = _owner.ResolveEffectiveScheme(scheme);
            bool effectiveChanged = _effectiveScheme != nextEffective;
            _inheritsScheme = false;
            _overrideScheme = scheme;

            if (!effectiveChanged)
            {
                return true;
            }

            _effectiveScheme = nextEffective;
            uint version = _owner.NextVersion();
            _localVersion = version;
            EmitOrQueue(version, StyleImpact.PaletteOnly);
            return true;
        }

        public bool ClearDesignSystemOverride()
        {
            if (_disposed || _inheritsSystem)
            {
                return false;
            }

            _inheritsSystem = true;
            DesignSystemId nextSystem = _owner._appSystemId;
            if (_effectiveSystemId == nextSystem)
            {
                return true;
            }

            _effectiveSystemId = nextSystem;
            uint version = _owner.NextVersion();
            _localVersion = version;
            EmitOrQueue(version, StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint);
            return true;
        }

        public bool ClearColorSchemeOverride()
        {
            if (_disposed || _inheritsScheme)
            {
                return false;
            }

            _inheritsScheme = true;
            _overrideScheme = ColorScheme.System;
            SystemColorScheme nextEffective = _owner.ResolveEffectiveScheme(_owner._appColorScheme);
            if (_effectiveScheme == nextEffective)
            {
                return true;
            }

            _effectiveScheme = nextEffective;
            uint version = _owner.NextVersion();
            _localVersion = version;
            EmitOrQueue(version, StyleImpact.PaletteOnly);
            return true;
        }

        public void FlushPendingNotifications()
        {
            if (_disposed || _pendingImpact == StyleImpact.None)
            {
                _pendingImpact = StyleImpact.None;
                return;
            }

            StyleImpact impact = _pendingImpact;
            uint version = _pendingVersion;
            _pendingImpact = StyleImpact.None;
            _target.InvalidateStyles(version, impact);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _pendingImpact = StyleImpact.None;
            _owner.DetachWindow(this);
        }

        internal void SyncWithApplication(StyleImpact systemSwitchImpact)
        {
            if (_disposed)
            {
                return;
            }

            StyleImpact impact = StyleImpact.None;
            if (_inheritsSystem && _effectiveSystemId != _owner._appSystemId)
            {
                _effectiveSystemId = _owner._appSystemId;
                impact |= systemSwitchImpact != StyleImpact.None
                    ? systemSwitchImpact
                    : StyleImpact.Layout | StyleImpact.Metrics | StyleImpact.Paint;
            }

            ColorScheme activeRequested = _inheritsScheme ? _owner._appColorScheme : _overrideScheme;
            SystemColorScheme nextEffectiveScheme = _owner.ResolveEffectiveScheme(activeRequested);
            if (_effectiveScheme != nextEffectiveScheme)
            {
                _effectiveScheme = nextEffectiveScheme;
                impact |= StyleImpact.PaletteOnly;
            }

            if (impact == StyleImpact.None)
            {
                return;
            }

            uint version = AdvanceLocalVersion(_owner._styleVersion);
            EmitOrQueue(version, impact);
        }

        private uint AdvanceLocalVersion(uint candidateVersion)
        {
            if (candidateVersion > _localVersion)
            {
                _localVersion = candidateVersion;
            }
            else
            {
                _localVersion = _owner.NextVersion();
            }

            return _localVersion;
        }

        private void EmitOrQueue(uint version, StyleImpact impact)
        {
            if (_disposed || impact == StyleImpact.None)
            {
                return;
            }

            if (_deferNotifications)
            {
                _pendingImpact |= impact;
                if (version > _pendingVersion)
                {
                    _pendingVersion = version;
                }

                return;
            }

            _target.InvalidateStyles(version, impact);
        }
    }
}
