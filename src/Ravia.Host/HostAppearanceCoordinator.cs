using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia.Host;

/// <summary>
/// Production application-level appearance coordinator implementing <see cref="IAppearanceService"/>
/// for application defaults while managing live per-window <see cref="IWindowAppearanceHandle"/>
/// instances with independent system/color-scheme inheritance, UI-thread marshaling, coalesced
/// pre-frame publishing, disposal safety, and <c>0 B</c> steady-state GC (<c>M16d.1</c> / <c>D9a</c>).
/// </summary>
public sealed partial class HostAppearanceCoordinator : IAppearanceService, IDisposable
{
    private const int MaxDrainPasses = 32;

    private readonly IStyleProvider[] _providers;
    private readonly ThemePalette _appLightPalette;
    private readonly ThemePalette _appDarkPalette;
    private readonly Func<Action, bool>? _postToUiThread;
    private readonly Func<bool>? _isUiThread;
    private readonly bool _defaultCoalesceNotifications;
    private readonly Action _cachedFlushAction;
    private readonly WorkerPost _workerPost;
    private readonly Action<StyleReloadSnapshot>? _cachedReloadHandler;
    private readonly Lock _gate = new();
    private readonly List<WindowAppearanceHandle> _windows = new(4);
    private WindowAppearanceHandle[] _flushScratch = new WindowAppearanceHandle[4];

    private DesignSystemId _appSystemId;
    private ColorScheme _appColorScheme;
    private SystemColorScheme _osColorScheme;
    private uint _styleVersion = 1u;
    private int _hasPendingFlush;
    private bool _flushPosted;
    private bool _flushing;
    private bool _flushingImmediate;
    private bool _flushSuppressedDuringImmediate;
    private bool _disposed;

    /// <summary>
    /// Creates a <see cref="HostAppearanceCoordinator"/> with optional immutable design-system
    /// <paramref name="providers"/>, application defaults, palettes, and UI-thread dispatch hooks.
    /// </summary>
    /// <param name="providers">Zero or more immutable <see cref="IStyleProvider"/> instances (duplicate or invalid IDs are rejected).</param>
    /// <param name="initialSystem">
    /// Optional initial application default <see cref="DesignSystemId"/>. When omitted and <paramref name="providers"/>
    /// is non-empty, selects <see cref="DesignSystemId.Default"/> if registered or <c>providers[0].Id</c> otherwise.
    /// </param>
    /// <param name="initialColorScheme">Initial application default <see cref="ColorScheme"/> (<see cref="ColorScheme.System"/>, <see cref="ColorScheme.Light"/>, or <see cref="ColorScheme.Dark"/>).</param>
    /// <param name="initialOsScheme">Initial OS <see cref="SystemColorScheme"/> observed from the native host backend.</param>
    /// <param name="lightPalette">Application Light <see cref="ThemePalette"/> (defaults to <see cref="ThemePalettes.Light"/>).</param>
    /// <param name="darkPalette">Application Dark <see cref="ThemePalette"/> (defaults to <see cref="ThemePalettes.Dark"/>).</param>
    /// <param name="postToUiThread">Optional thread-safe UI dispatcher callback returning <c>false</c> when the host is shutting down.</param>
    /// <param name="isUiThread">Optional predicate returning <c>true</c> on the owning UI thread (<c>null</c> assumes synchronous UI-thread calls).</param>
    /// <param name="coalesceNotifications">
    /// When <c>true</c> (default), appearance mutations coalesce into a single consistent snapshot published before frame construction.
    /// </param>
    public HostAppearanceCoordinator(
        ReadOnlySpan<IStyleProvider> providers,
        DesignSystemId initialSystem = default,
        ColorScheme initialColorScheme = ColorScheme.System,
        SystemColorScheme initialOsScheme = SystemColorScheme.Light,
        ThemePalette? lightPalette = null,
        ThemePalette? darkPalette = null,
        Func<Action, bool>? postToUiThread = null,
        Func<bool>? isUiThread = null,
        bool coalesceNotifications = true)
    {
        ValidateColorScheme(initialColorScheme, nameof(initialColorScheme));

        if (providers.IsEmpty)
        {
            if (initialSystem.IsValid)
            {
                throw new ArgumentException(
                    $"Initial design system (id={initialSystem.Value}) cannot be selected when zero IStyleProvider instances are registered.",
                    nameof(initialSystem));
            }

            _providers = Array.Empty<IStyleProvider>();
            _appSystemId = DesignSystemId.None;
        }
        else
        {
            _providers = new IStyleProvider[providers.Length];
            for (int i = 0; i < providers.Length; i++)
            {
                IStyleProvider p = providers[i] ?? throw new ArgumentNullException(nameof(providers), "Style provider elements cannot be null.");
                if (!p.Id.IsValid)
                {
                    throw new ArgumentException("Style provider must declare a valid non-zero DesignSystemId.", nameof(providers));
                }

                for (int j = 0; j < i; j++)
                {
                    if (_providers[j].Id == p.Id)
                    {
                        throw new ArgumentException(
                            $"Duplicate design system registration for '{p.Name}' (id={p.Id.Value}).",
                            nameof(providers));
                    }
                }

                _providers[i] = p;
            }

            if (initialSystem.IsValid)
            {
                if (!TryFindProvider(initialSystem, out _))
                {
                    throw new ArgumentException(
                        $"Initial design system (id={initialSystem.Value}) is not among the registered IStyleProvider instances.",
                        nameof(initialSystem));
                }

                _appSystemId = initialSystem;
            }
            else
            {
                _appSystemId = TryFindProvider(DesignSystemId.Default, out _)
                    ? DesignSystemId.Default
                    : _providers[0].Id;
            }
        }

        _appColorScheme = initialColorScheme;
        _osColorScheme = initialOsScheme;
        _appLightPalette = lightPalette ?? ThemePalettes.Light;
        _appDarkPalette = darkPalette ?? ThemePalettes.Dark;
        _postToUiThread = postToUiThread;
        _isUiThread = isUiThread;
        _defaultCoalesceNotifications = coalesceNotifications;
        _cachedFlushAction = OnPostedFlush;
        _workerPost = new WorkerPost(this);

        bool hasGeneratedProviders = false;
        for (int i = 0; i < _providers.Length; i++)
        {
            if (RaviaStyleReloadRegistry.HasGeneratedOrigin(_providers[i]))
            {
                hasGeneratedProviders = true;
                break;
            }
        }

        if (hasGeneratedProviders)
        {
            _cachedReloadHandler = OnProvidersReloaded;
            RaviaStyleReloadRegistry.ProvidersReloaded += _cachedReloadHandler;
        }
    }

    /// <summary>
    /// Creates a <see cref="HostAppearanceCoordinator"/> from <paramref name="configuration"/> (or an
    /// unstyled palette-capable coordinator when <paramref name="configuration"/> is <c>null</c>).
    /// When <see cref="RaviaAppConfiguration.InitialPalette"/> is specified without an explicit
    /// <see cref="RaviaAppConfiguration.LightPalette"/> or <see cref="RaviaAppConfiguration.DarkPalette"/>
    /// for the resolved initial color scheme, <see cref="RaviaAppConfiguration.InitialPalette"/> seeds
    /// that scheme's palette so brand colors are preserved on Frame 1. Prebuilt secondary
    /// <see cref="IRaviaScene"/> instances keep their own <see cref="IRaviaScene.InitialPalette"/> until
    /// a live appearance change occurs.
    /// </summary>
    public static HostAppearanceCoordinator FromConfiguration(
        RaviaAppConfiguration? configuration,
        SystemColorScheme initialOsScheme = SystemColorScheme.Light,
        ThemePalette? fallbackLightPalette = null,
        ThemePalette? fallbackDarkPalette = null,
        Func<Action, bool>? postToUiThread = null,
        Func<bool>? isUiThread = null,
        bool coalesceNotifications = true)
    {
        if (configuration is null)
        {
            return new HostAppearanceCoordinator(
                ReadOnlySpan<IStyleProvider>.Empty,
                initialSystem: DesignSystemId.None,
                initialColorScheme: ColorScheme.Dark,
                initialOsScheme: initialOsScheme,
                lightPalette: fallbackLightPalette,
                darkPalette: fallbackDarkPalette,
                postToUiThread: postToUiThread,
                isUiThread: isUiThread,
                coalesceNotifications: coalesceNotifications);
        }

        IStyleProvider[] providers = configuration.StyleProviders.Count == 0
            ? Array.Empty<IStyleProvider>()
            : CopyProviders(configuration.StyleProviders);

        ColorScheme initialScheme = configuration.ResolveInitialColorScheme();
        SystemColorScheme effectiveInitialScheme = initialScheme switch
        {
            ColorScheme.Light => SystemColorScheme.Light,
            ColorScheme.Dark => SystemColorScheme.Dark,
            _ => initialOsScheme,
        };

        ThemePalette? effectiveLight = configuration.LightPalette;
        ThemePalette? effectiveDark = configuration.DarkPalette;
        if (configuration.InitialPalette is ThemePalette initPal)
        {
            if (effectiveInitialScheme == SystemColorScheme.Light && !effectiveLight.HasValue)
            {
                effectiveLight = initPal;
            }
            else if (effectiveInitialScheme == SystemColorScheme.Dark && !effectiveDark.HasValue)
            {
                effectiveDark = initPal;
            }
        }

        return new HostAppearanceCoordinator(
            providers,
            initialSystem: configuration.InitialDesignSystemId,
            initialColorScheme: initialScheme,
            initialOsScheme: initialOsScheme,
            lightPalette: effectiveLight ?? fallbackLightPalette,
            darkPalette: effectiveDark ?? fallbackDarkPalette,
            postToUiThread: postToUiThread,
            isUiThread: isUiThread,
            coalesceNotifications: coalesceNotifications);
    }

    /// <inheritdoc />
    public AppearanceSnapshot Current
    {
        get
        {
            lock (_gate)
            {
                return new AppearanceSnapshot(
                    EffectiveSystemId: _appSystemId,
                    RequestedColorScheme: _appColorScheme,
                    EffectiveColorScheme: ResolveEffectiveSchemeLocked(_appColorScheme),
                    InheritsSystem: false,
                    InheritsColorScheme: false,
                    StyleVersion: _styleVersion);
            }
        }
    }

    /// <inheritdoc />
    public IStyleProvider? ActiveProvider
    {
        get
        {
            DesignSystemId id;
            lock (_gate)
            {
                id = _appSystemId;
            }

            return TryFindProvider(id, out IStyleProvider? provider) ? provider : null;
        }
    }

    /// <summary>Current desired application default <see cref="DesignSystemId"/>.</summary>
    public DesignSystemId ApplicationSystemId
    {
        get
        {
            lock (_gate)
            {
                return _appSystemId;
            }
        }
    }

    /// <summary>Current desired application default <see cref="ColorScheme"/>.</summary>
    public ColorScheme ApplicationColorScheme
    {
        get
        {
            lock (_gate)
            {
                return _appColorScheme;
            }
        }
    }

    /// <summary>Current observed operating-system <see cref="SystemColorScheme"/>.</summary>
    public SystemColorScheme OsColorScheme
    {
        get
        {
            lock (_gate)
            {
                return _osColorScheme;
            }
        }
    }

    /// <summary>Current monotonic host style version.</summary>
    public uint StyleVersion
    {
        get
        {
            lock (_gate)
            {
                return _styleVersion;
            }
        }
    }

    /// <summary>Number of live (non-disposed) window appearance handles attached to this coordinator.</summary>
    public int ActiveWindowCount
    {
        get
        {
            lock (_gate)
            {
                return _windows.Count;
            }
        }
    }

    /// <summary>True when at least one live window has coalesced appearance changes pending UI-thread flush (0 B GC).</summary>
    public bool HasPendingNotifications => Volatile.Read(ref _hasPendingFlush) != 0;

    /// <summary>True once this coordinator has been disposed.</summary>
    public bool IsDisposed
    {
        get
        {
            lock (_gate)
            {
                return _disposed;
            }
        }
    }

    internal Lock Gate => _gate;
    internal bool DefaultCoalesceNotifications => _defaultCoalesceNotifications;

    /// <inheritdoc />
    public bool TryGetProvider(DesignSystemId systemId, [NotNullWhen(true)] out IStyleProvider? provider) =>
        TryFindProvider(systemId, out provider);

    /// <inheritdoc />
    public bool SetDesignSystem(DesignSystemId systemId)
    {
        if (!TryFindProvider(systemId, out _))
        {
            return false;
        }

        bool shouldPost;
        bool shouldFlushImmediate;

        lock (_gate)
        {
            if (_disposed)
            {
                return false;
            }

            if (_appSystemId == systemId)
            {
                return true;
            }

            _appSystemId = systemId;
            CommitAppMutationLocked(out shouldPost, out shouldFlushImmediate);
        }

        FinishAppMutationOutsideLock(shouldPost, shouldFlushImmediate);
        return true;
    }

    /// <inheritdoc />
    public bool SetColorScheme(ColorScheme scheme)
    {
        ValidateColorScheme(scheme, nameof(scheme));

        bool shouldPost;
        bool shouldFlushImmediate;

        lock (_gate)
        {
            if (_disposed)
            {
                return false;
            }

            if (_appColorScheme == scheme)
            {
                return true;
            }

            _appColorScheme = scheme;
            CommitAppMutationLocked(out shouldPost, out shouldFlushImmediate);
        }

        FinishAppMutationOutsideLock(shouldPost, shouldFlushImmediate);
        return true;
    }

    /// <inheritdoc />
    public bool ClearDesignSystemOverride() => false;

    /// <inheritdoc />
    public bool ClearColorSchemeOverride() => false;

    /// <summary>
    /// Atomically replaces an already-registered <see cref="IStyleProvider"/> (matched by
    /// <see cref="IStyleProvider.Id"/>) with a strictly newer non-zero immutable version
    /// (<c>updatedProvider.Version &gt; existing.Version</c>). Returns <c>false</c> with zero
    /// state mutation and zero scheduled work when <paramref name="updatedProvider"/> is <c>null</c>,
    /// invalid, unregistered (manifest shape change), stale/equal/zero version, or this coordinator
    /// is disposed — preserving the last-good provider across subsequent color-scheme and OS changes.
    /// </summary>
    public bool TryReloadProvider(IStyleProvider? updatedProvider)
    {
        if (updatedProvider is null || !updatedProvider.Id.IsValid || updatedProvider.Version == 0u)
        {
            return false;
        }

        bool shouldPost;
        bool shouldFlushImmediate;

        lock (_gate)
        {
            if (_disposed)
            {
                return false;
            }

            int idx = -1;
            for (int i = 0; i < _providers.Length; i++)
            {
                if (_providers[i].Id == updatedProvider.Id)
                {
                    idx = i;
                    break;
                }
            }

            if (idx < 0)
            {
                return false;
            }

            IStyleProvider existing = _providers[idx];
            if (ReferenceEquals(existing, updatedProvider) || updatedProvider.Version <= existing.Version)
            {
                return false;
            }

            Volatile.Write(ref _providers[idx], updatedProvider);
            CommitAppMutationLocked(out shouldPost, out shouldFlushImmediate);
        }

        FinishAppMutationOutsideLock(shouldPost, shouldFlushImmediate);
        return true;
    }

    /// <summary>
    /// Atomically replaces all matching registered <see cref="IStyleProvider"/> entries from
    /// <paramref name="updatedProviders"/> whose <see cref="IStyleProvider.Version"/> is strictly newer
    /// than the currently active provider for that <see cref="DesignSystemId"/>, coalescing all
    /// affected windows into a single flush. Returns the number of replaced providers (<c>0</c> with
    /// zero state mutation and zero scheduled work when no entry qualifies or when disposed).
    /// </summary>
    public int TryReloadProviders(ReadOnlySpan<IStyleProvider> updatedProviders)
    {
        if (updatedProviders.IsEmpty)
        {
            return 0;
        }

        int updatedCount = 0;
        bool shouldPost = false;
        bool shouldFlushImmediate = false;

        lock (_gate)
        {
            if (_disposed || _providers.Length == 0)
            {
                return 0;
            }

            for (int u = 0; u < updatedProviders.Length; u++)
            {
                IStyleProvider? candidate = updatedProviders[u];
                if (candidate is null || !candidate.Id.IsValid || candidate.Version == 0u)
                {
                    continue;
                }

                for (int i = 0; i < _providers.Length; i++)
                {
                    IStyleProvider existing = _providers[i];
                    if (existing.Id != candidate.Id)
                    {
                        continue;
                    }

                    if (!ReferenceEquals(existing, candidate) && candidate.Version > existing.Version)
                    {
                        Volatile.Write(ref _providers[i], candidate);
                        updatedCount++;
                    }

                    break;
                }
            }

            if (updatedCount > 0)
            {
                CommitAppMutationLocked(out shouldPost, out shouldFlushImmediate);
            }
        }

        if (updatedCount > 0)
        {
            FinishAppMutationOutsideLock(shouldPost, shouldFlushImmediate);
        }

        return updatedCount;
    }

    private void OnProvidersReloaded(StyleReloadSnapshot snapshot)
    {
        if (snapshot.OriginId == 0UL || snapshot.AsSpan().IsEmpty)
        {
            return;
        }

        _ = TryReloadFromSnapshot(in snapshot);
    }

    private int TryReloadFromSnapshot(in StyleReloadSnapshot snapshot)
    {
        ReadOnlySpan<ImmutableStyleProvider> updatedProviders = snapshot.AsSpan();
        if (updatedProviders.IsEmpty || snapshot.OriginId == 0UL)
        {
            return 0;
        }

        for (int u = 0; u < updatedProviders.Length; u++)
        {
            if (!RaviaStyleReloadRegistry.TryGetProviderOrigin(
                    updatedProviders[u],
                    out ulong candidateOriginId,
                    out bool candidateIsFixedRtl) ||
                candidateOriginId != snapshot.OriginId ||
                candidateIsFixedRtl != snapshot.IsFixedRtl)
            {
                return 0;
            }
        }

        int updatedCount = 0;
        bool shouldPost = false;
        bool shouldFlushImmediate = false;

        lock (_gate)
        {
            if (_disposed || _providers.Length == 0)
            {
                return 0;
            }

            for (int u = 0; u < updatedProviders.Length; u++)
            {
                ImmutableStyleProvider? candidate = updatedProviders[u];
                if (candidate is null || !candidate.Id.IsValid || candidate.Version == 0u)
                {
                    continue;
                }

                for (int i = 0; i < _providers.Length; i++)
                {
                    IStyleProvider existing = _providers[i];
                    if (existing.Id != candidate.Id)
                    {
                        continue;
                    }

                    if (RaviaStyleReloadRegistry.CanReloadReplace(existing, candidate, in snapshot))
                    {
                        Volatile.Write(ref _providers[i], candidate);
                        updatedCount++;
                    }

                    break;
                }
            }

            if (updatedCount > 0)
            {
                CommitAppMutationLocked(out shouldPost, out shouldFlushImmediate);
            }
        }

        if (updatedCount > 0)
        {
            FinishAppMutationOutsideLock(shouldPost, shouldFlushImmediate);
        }

        return updatedCount;
    }

    /// <summary>
    /// Records an OS <see cref="SystemColorScheme"/> update and notifies ONLY live windows effectively
    /// following <see cref="ColorScheme.System"/> whose resolved scheme changed (<see cref="StyleImpact.PaletteOnly"/>).
    /// </summary>
    public void SetOsColorScheme(SystemColorScheme osScheme)
    {
        bool shouldPost;
        bool shouldFlushImmediate;

        lock (_gate)
        {
            if (_disposed || _osColorScheme == osScheme)
            {
                return;
            }

            _osColorScheme = osScheme;
            CommitAppMutationLocked(out shouldPost, out shouldFlushImmediate);
        }

        FinishAppMutationOutsideLock(shouldPost, shouldFlushImmediate);
    }

    private void CommitAppMutationLocked(out bool shouldPost, out bool shouldFlushImmediate)
    {
        shouldPost = false;
        shouldFlushImmediate = false;
        ReevaluateAllWindowsLocked(out bool anyCoalescedNeedsFlush, out bool anyImmediateFlush);
        if (anyCoalescedNeedsFlush)
        {
            shouldPost = RequestFlushLocked();
        }

        if (anyImmediateFlush)
        {
            Volatile.Write(ref _hasPendingFlush, 1);
            shouldFlushImmediate = true;
        }
    }

    private void FinishAppMutationOutsideLock(bool shouldPost, bool shouldFlushImmediate)
    {
        if (shouldPost)
        {
            PostFlushOutsideLock();
        }

        if (shouldFlushImmediate)
        {
            FlushImmediateWindowsOnUiThread();
        }
    }

    /// <summary>
    /// Attaches a new window handle backed by <paramref name="invalidationTarget"/>, initialized atomically
    /// to the latest desired application defaults so late-opened windows inherit immediately (0 extra invalidations).
    /// </summary>
    public IWindowAppearanceHandle AttachWindow(
        IStyleInvalidationTarget invalidationTarget,
        bool? coalesceNotifications = null)
    {
        ArgumentNullException.ThrowIfNull(invalidationTarget);
        return AttachWindowCore(
            invalidationTarget,
            controller: null,
            additionalTarget: null,
            coalesceNotifications ?? _defaultCoalesceNotifications,
            applyInitialPaletteOnBind: false);
    }

    /// <summary>
    /// Attaches a live <see cref="FrameLoopController"/> (and optional <paramref name="additionalTarget"/>)
    /// to this coordinator so palette-only changes use <see cref="FrameStepKind.CachedThemeRedraw"/> and
    /// design-system switches trigger layout rebuilds without remounting or losing interaction state.
    /// </summary>
    public IWindowAppearanceHandle AttachWindow(
        FrameLoopController controller,
        IStyleInvalidationTarget? additionalTarget = null,
        bool? coalesceNotifications = null)
    {
        ArgumentNullException.ThrowIfNull(controller);
        WindowAppearanceHandle handle = AttachWindowCore(
            invalidationTarget: controller.SceneStyleInvalidationTarget,
            controller: controller,
            additionalTarget: additionalTarget,
            coalesceNotifications: coalesceNotifications ?? _defaultCoalesceNotifications,
            applyInitialPaletteOnBind: true,
            scene: controller.SceneForAppearance);
        return handle;
    }

    internal WindowAppearanceHandle AttachDeferredWindow(
        IStyleInvalidationTarget? sceneTarget,
        bool? coalesceNotifications = null,
        IRaviaScene? scene = null) =>
        AttachWindowCore(
            invalidationTarget: sceneTarget,
            controller: null,
            additionalTarget: null,
            coalesceNotifications: coalesceNotifications ?? _defaultCoalesceNotifications,
            applyInitialPaletteOnBind: false,
            scene: scene);

    private WindowAppearanceHandle AttachWindowCore(
        IStyleInvalidationTarget? invalidationTarget,
        FrameLoopController? controller,
        IStyleInvalidationTarget? additionalTarget,
        bool coalesceNotifications,
        bool applyInitialPaletteOnBind,
        IRaviaScene? scene = null)
    {
        WindowAppearanceHandle handle;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            // Snapshot latest DESIRED app defaults and register atomically under _gate so late Window C
            // immediately starts under Compact / Light with 0 race window and 0 extra invalidations.
            DesignSystemId initialSystem = _appSystemId;
            ColorScheme initialRequestedScheme = _appColorScheme;
            SystemColorScheme initialEffectiveScheme = ResolveEffectiveSchemeLocked(initialRequestedScheme);
            IStyleProvider? initialProvider = TryFindProvider(initialSystem, out IStyleProvider? found) ? found : null;

            ThemePalette? windowLightPalette = null;
            ThemePalette? windowDarkPalette = null;
            if (scene is IExplicitPaletteScene explicitScene)
            {
                windowLightPalette = explicitScene.ExplicitLightPalette;
                windowDarkPalette = explicitScene.ExplicitDarkPalette;
                if (explicitScene.ExplicitInitialPalette is ThemePalette sceneInit)
                {
                    if (initialEffectiveScheme == SystemColorScheme.Light && !windowLightPalette.HasValue)
                    {
                        windowLightPalette = sceneInit;
                    }
                    else if (initialEffectiveScheme == SystemColorScheme.Dark && !windowDarkPalette.HasValue)
                    {
                        windowDarkPalette = sceneInit;
                    }
                }
            }

            ThemePalette initialPalette = ResolveWindowPalette(
                initialProvider,
                initialEffectiveScheme,
                in windowLightPalette,
                in windowDarkPalette);

            handle = new WindowAppearanceHandle(
                this,
                invalidationTarget,
                additionalTarget,
                coalesceNotifications,
                initialSystem,
                initialProvider,
                initialRequestedScheme,
                initialEffectiveScheme,
                in initialPalette,
                _styleVersion,
                in windowLightPalette,
                in windowDarkPalette);
            _windows.Add(handle);
        }

        if (controller is not null)
        {
            handle.BindController(controller, applyInitialPalette: applyInitialPaletteOnBind);
        }

        return handle;
    }

    /// <summary>
    /// Resolves the active GPU <see cref="ThemePalette"/> for (<paramref name="provider"/>, <paramref name="effectiveScheme"/>),
    /// honoring optional <see cref="IStyleProvider.LightPaletteOverride"/> and <see cref="IStyleProvider.DarkPaletteOverride"/> (0 B GC).
    /// </summary>
    public ThemePalette ResolvePalette(IStyleProvider? provider, SystemColorScheme effectiveScheme) =>
        effectiveScheme == SystemColorScheme.Dark
            ? (provider?.DarkPaletteOverride ?? _appDarkPalette)
            : (provider?.LightPaletteOverride ?? _appLightPalette);

    /// <summary>
    /// Resolves the active GPU <see cref="ThemePalette"/> for a single window in precedence order:
    /// provider override, scene palette for <paramref name="effectiveScheme"/>, then app palette (0 B GC).
    /// </summary>
    internal ThemePalette ResolveWindowPalette(
        IStyleProvider? provider,
        SystemColorScheme effectiveScheme,
        in ThemePalette? windowLightPalette,
        in ThemePalette? windowDarkPalette) =>
        effectiveScheme == SystemColorScheme.Dark
            ? (provider?.DarkPaletteOverride ?? windowDarkPalette ?? _appDarkPalette)
            : (provider?.LightPaletteOverride ?? windowLightPalette ?? _appLightPalette);

    /// <summary>
    /// Compares two 1,024-byte <see cref="ThemePalette"/> structs using safe zero-<c>unsafe</c> SIMD
    /// float-span equality with <c>0 B</c> GC and zero boxing.
    /// </summary>
    public static bool ThemePalettesEqual(in ThemePalette left, in ThemePalette right)
    {
        ReadOnlySpan<float> leftFloats = MemoryMarshal.Cast<ThemePalette, float>(
            MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in left), 1));
        ReadOnlySpan<float> rightFloats = MemoryMarshal.Cast<ThemePalette, float>(
            MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in right), 1));
        return leftFloats.SequenceEqual(rightFloats);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        WindowAppearanceHandle[] toDispose;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _flushPosted = false;
            Volatile.Write(ref _hasPendingFlush, 0);
            toDispose = _windows.Count == 0 ? Array.Empty<WindowAppearanceHandle>() : _windows.ToArray();
            _windows.Clear();
        }

        if (_cachedReloadHandler is not null)
        {
            RaviaStyleReloadRegistry.ProvidersReloaded -= _cachedReloadHandler;
        }

        for (int i = 0; i < toDispose.Length; i++)
        {
            toDispose[i].MarkDisposedFromCoordinator();
        }
    }

    internal bool TryFindProvider(DesignSystemId systemId, [NotNullWhen(true)] out IStyleProvider? provider)
    {
        if (systemId.IsValid)
        {
            for (int i = 0; i < _providers.Length; i++)
            {
                IStyleProvider candidate = Volatile.Read(ref _providers[i]);
                if (candidate.Id == systemId)
                {
                    provider = candidate;
                    return true;
                }
            }
        }

        provider = null;
        return false;
    }

    internal bool IsOnUiThread() => _isUiThread is null || _isUiThread();

    internal DesignSystemId AppSystemIdLocked => _appSystemId;
    internal ColorScheme AppColorSchemeLocked => _appColorScheme;
    internal bool IsDisposedLocked => _disposed;

    internal SystemColorScheme ResolveEffectiveSchemeLocked(ColorScheme requested) => requested switch
    {
        ColorScheme.Light => SystemColorScheme.Light,
        ColorScheme.Dark => SystemColorScheme.Dark,
        _ => _osColorScheme,
    };

    internal uint NextVersionLocked()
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

    internal void DetachWindow(WindowAppearanceHandle handle)
    {
        lock (_gate)
        {
            int idx = _windows.IndexOf(handle);
            if (idx >= 0)
            {
                _windows.RemoveAt(idx);
            }

            RefreshPendingFlushFlagLocked();
        }
    }

    internal static void ValidateColorScheme(ColorScheme scheme, string paramName)
    {
        if (scheme is not (ColorScheme.System or ColorScheme.Light or ColorScheme.Dark))
        {
            throw new ArgumentOutOfRangeException(paramName, scheme, "Undefined ColorScheme value.");
        }
    }

    private static IStyleProvider[] CopyProviders(IReadOnlyList<IStyleProvider> list)
    {
        var arr = new IStyleProvider[list.Count];
        for (int i = 0; i < arr.Length; i++)
        {
            arr[i] = list[i];
        }

        return arr;
    }
}
