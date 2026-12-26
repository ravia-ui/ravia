using System.Collections.Concurrent;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Testing;

/// <summary>
/// In-process headless testing host implementing <see cref="IRaviaDriver"/> over a real
/// <see cref="ComponentScene{TRoot}"/>, <see cref="FrameLoopController"/>, <see cref="RaviaGpuContext"/>,
/// and lazy <see cref="RaviaHeadlessRenderer"/> with deterministic virtual-clock stepping and built-in
/// <c>0 B</c> GC, visual linter, and golden/mockup diff assertions.
/// </summary>
public partial class RaviaTestHost : IRaviaDriver, IDisposable
{
    private readonly RaviaTestHostOptions _options;
    private readonly FrameArena _arena;
    private readonly RaviaGpuContext _gpuContext;
    private readonly ITextMetricsProvider _textMetrics;
    private readonly IRaviaScene _scene;
    private readonly ComponentHost _componentHost;
    private readonly InteractionController _interaction;
    private readonly TestFrameRenderer _renderer;
    private readonly FrameLoopController _controller;
    private readonly TouchScrollGestureRecognizer _touchRecognizer;
    private readonly ImageCacheManager _imageManager;
    private readonly GpuViewportManager _viewportManager;
    private readonly VideoManager _videoManager;
    private readonly NativeHostManager _nativeHostManager;
    private readonly IRaviaBridge _bridge;
    private readonly bool _ownsBridge;
    private readonly ExternalTextureHost _externalTextures;
    private readonly List<IDisposable> _pluginDisposables = new();
    private readonly TestBridgeHostContext? _testHostContext;
    private readonly HostAppearanceCoordinator? _appearanceCoordinator;
    private readonly IWindowAppearanceHandle? _appearanceHandle;

    private readonly ConcurrentQueue<Action> _uiQueue = new();
    private readonly CancellationTokenSource _shutdownCts = new();
    private readonly RaviaUiSynchronizationContext _syncContext;
    private readonly List<RuntimeErrorRecord> _runtimeErrors = new();
    private readonly Lock _errorLock = new();

    private double _virtualClockSeconds;
    private int _nextTouchPointerId = 1;
    private RaviaRenderStats _lastStats;
    private long _lastFrameAllocatedBytes;
    private InputModality _currentModality;
    private bool _disposed;

    internal RaviaTestHost(
        IRaviaScene scene,
        ComponentHost componentHost,
        InteractionController interaction,
        RaviaTestHostOptions options,
        RaviaAppConfiguration? appConfig = null)
    {
        _options = options;
        _scene = scene;
        _componentHost = componentHost;
        _interaction = interaction;
        _interaction.UseManualGestureClock = true;
        _currentModality = options.InputModality;

        RaviaRendererResolution initialResolution = RaviaRendererPolicyResolver.Resolve(
            options.RendererMode,
            options.RendererEnvironmentOverride,
            options.ForceSystemSoftwareAdapter);
        _arena = new FrameArena();
        if (options.InitialRenderCapabilities is RenderCapabilities initCaps)
        {
            _arena.SetRenderCapabilities(initCaps);
        }
        else if (initialResolution.EffectiveMode == RaviaRendererMode.SoftwareOnly)
        {
            _arena.SetRenderCapabilities(RenderCapabilities.None);
        }

        _gpuContext = new RaviaGpuContext();
        ushort goldenFontId = options.UseDeterministicTestFont
            ? RaviaGoldenFont.EnsureRegistered()
            : RaviaFontRegistry.InheritFamilyId;
        _textMetrics = goldenFontId != RaviaFontRegistry.InheritFamilyId
            ? new TestFontTextMetricsProvider(_gpuContext, goldenFontId)
            : _gpuContext;
        ViewportMetrics initialMetrics = ViewportMetrics.FromLogical(
            options.LogicalWidth,
            options.LogicalHeight,
            options.DpiScale,
            options.SafeArea,
            options.InputModality);

        ThemePalette palette = options.InitialPalette
            ?? (appConfig?.InitialColorScheme == ColorScheme.Light
                ? (options.LightPalette ?? ThemePalettes.Light)
                : (options.DarkPalette ?? ThemePalettes.Dark));
        _renderer = new TestFrameRenderer(
            _gpuContext,
            initialMetrics.PhysicalWidth,
            initialMetrics.PhysicalHeight,
            in palette,
            options.MaxImageCacheBytes,
            options.MaxViewportBytes,
            options.MaxVideoBytes,
            options.RendererMode,
            options.ForceSystemSoftwareAdapter,
            options.CpuPixelProducerFactory,
            options.RendererEnvironmentOverride);

        _viewportManager = new GpuViewportManager(backend: null);
        _syncContext = new RaviaUiSynchronizationContext(
            tryPostToUiThread: TryEnqueueUiAction,
            isUiThread: () => ReferenceEquals(SynchronizationContext.Current, _syncContext),
            shutdownToken: _shutdownCts.Token);

        ulong stagingCap = appConfig is { MaxExternalTextureStagingBytes: > 0 }
            ? appConfig.MaxExternalTextureStagingBytes
            : ExternalTextureHost.DefaultDesktopStagingBytes;
        _externalTextures = new ExternalTextureHost(TryEnqueueUiAction, stagingCap);

        Func<IImageFetcher>? imageFetcherFactory = options.ImageFetcherFactory;
        IVideoPlayerFactory? videoPlayerFactory = options.VideoPlayerFactory;
        INativeHostBackend? nativeHostBackend = options.NativeHostBackend;

        if (appConfig is not null)
        {
            _testHostContext = new TestBridgeHostContext(
                appConfig.Title,
                options.LogicalWidth,
                options.LogicalHeight,
                TryEnqueueUiAction,
                () => ReferenceEquals(SynchronizationContext.Current, _syncContext),
                _shutdownCts.Token,
                _externalTextures);

            var bridgeServices = new RaviaBridgeServices();
            var inMemoryDefaults = new InMemoryRaviaBridge();
            SeedTestBridgeDefaults(bridgeServices, inMemoryDefaults, _testHostContext);
            if (appConfig.HasAppearanceConfiguration)
            {
                SystemColorScheme initialOsScheme = options.InitialAccessibilityPreferences?.SystemColorScheme ?? SystemColorScheme.Light;
                _appearanceCoordinator = HostAppearanceCoordinator.FromConfiguration(
                    appConfig,
                    initialOsScheme: initialOsScheme,
                    fallbackLightPalette: options.LightPalette,
                    fallbackDarkPalette: options.DarkPalette,
                    postToUiThread: TryEnqueueUiAction,
                    isUiThread: () => ReferenceEquals(SynchronizationContext.Current, _syncContext),
                    coalesceNotifications: true);
                bridgeServices.RegisterOrUpdateDefault(_appearanceCoordinator, ownsLifetime: false);
                bridgeServices.RegisterOrUpdateDefault<IAppearanceService>(_appearanceCoordinator, ownsLifetime: false);
            }

            RaviaPluginContext pluginContext = appConfig.ApplyToHost(
                _testHostContext,
                bridgeServices,
                _externalTextures,
                _pluginDisposables,
                hostImageFetcherFactory: options.ImageFetcherFactory);
            _bridge = bridgeServices;
            _ownsBridge = true;
            imageFetcherFactory ??= pluginContext.ImageFetcherFactory;
            videoPlayerFactory ??= pluginContext.VideoPlayerFactory?.Invoke();
            nativeHostBackend = pluginContext.NativeHostBackend ?? nativeHostBackend;
        }
        else if (options.Bridge is not null)
        {
            _bridge = options.Bridge;
            _ownsBridge = false;
            if (_bridge is RaviaBridgeServices rbs)
            {
                rbs.RegisterOrUpdateDefault<IExternalTextureHost>(_externalTextures, ownsLifetime: false);
            }
            else if (_bridge is InMemoryRaviaBridge inMem)
            {
                inMem.Services.RegisterOrUpdateDefault<IExternalTextureHost>(_externalTextures, ownsLifetime: false);
            }
        }
        else
        {
            var inMem = new InMemoryRaviaBridge();
            inMem.Services.RegisterOrUpdateDefault<IExternalTextureHost>(_externalTextures, ownsLifetime: false);
            _bridge = inMem;
            _ownsBridge = true;
        }

        _videoManager = new VideoManager(backend: null, videoPlayerFactory);
        _nativeHostManager = new NativeHostManager(nativeHostBackend);
        _renderer.AttachResourceManagers(_viewportManager, _videoManager);

        _imageManager = new ImageCacheManager(
            _gpuContext,
            remoteFetcherFactory: imageFetcherFactory);
        _imageManager.SetTrimGpuCacheHandler(_renderer.TrimImageCache);

        _scene.AttachBridge(_bridge);
        _scene.AttachPlatformServices(_textMetrics, clipboard: null, _imageManager);
        _scene.AttachViewportManager(_viewportManager);
        _scene.AttachVideoManager(_videoManager);
        _scene.AttachNativeHostManager(_nativeHostManager);
        if (options.SystemMaterialProvider is not null)
        {
            _scene.AttachSystemMaterialProvider(options.SystemMaterialProvider);
        }

        _scene.AttachWakeup(static () => { });

        // Deferred root mount runs strictly AFTER bridge, plugins, and post-plugin E2E overrides are wired.
        // Keep _scene unwrapped here so ComponentSceneFactory.MountDeferredRootIfPending recognizes ComponentScene<RaviaComponent>.
        ComponentSceneFactory.MountDeferredRootIfPending(_scene);

        IRaviaScene controllerScene = goldenFontId != RaviaFontRegistry.InheritFamilyId
            ? new TestFontOverrideScene(_scene, _arena, goldenFontId)
            : _scene;
        _controller = new FrameLoopController(controllerScene, _arena, _renderer, initialMetrics);
        if (_appearanceCoordinator is not null)
        {
            _appearanceHandle = _appearanceCoordinator.AttachWindow(_controller);
            _scene.AttachAppearanceService(_appearanceHandle);
        }

        if (options.InitialAccessibilityPreferences is AccessibilityPreferences initPrefs)
        {
            _ = _controller.UpdateAccessibilityPreferences(in initPrefs, renderIfDirty: false);
        }

        if (options.PlatformPrimaryModifier.HasValue)
        {
            _interaction.PlatformPrimaryModifier = options.PlatformPrimaryModifier.Value;
        }

        _touchRecognizer = new TouchScrollGestureRecognizer(_controller);

        if (options.EnableGpuRendering)
        {
            try
            {
                EnsureRendererActivated(out _);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        // Render initial Frame 1 immediately so queries work right after Create().
        _ = Pump();
    }

    private bool TryEnqueueUiAction(Action action)
    {
        if (_shutdownCts.IsCancellationRequested)
        {
            return false;
        }

        _uiQueue.Enqueue(action);
        return true;
    }

    /// <summary>
    /// OS accessibility text scale multiplier applied to text nodes (clamped to <c>[0.5, 4.0]</c>).
    /// Updating this property marks the root component dirty and immediately pumps a frame.
    /// </summary>
    public float OsTextScale
    {
        get => _componentHost.OsTextScale;
        set
        {
            _componentHost.OsTextScale = value;
            _ = Pump();
        }
    }

    /// <summary>Returns the currently selected text inside the active <c>&lt;SelectionArea&gt;</c> (or empty string).</summary>
    public string GetSelectedText() => _componentHost.GetSelectedText(_arena);

    /// <summary>
    /// Active renderer identity, requested mode, and live <see cref="RenderCapabilities"/> mask (0 B GC).
    /// </summary>
    public RaviaRendererInfo RendererInfo => _controller.RendererInfo;

    /// <summary>
    /// Updates OS <see cref="AccessibilityPreferences"/> &amp; <see cref="SystemColorScheme"/> on the test host,
    /// pumping the frame loop and returning the resulting <see cref="FrameStepResult"/>.
    /// </summary>
    public FrameStepResult SetAccessibilityPreferences(in AccessibilityPreferences preferences)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        AccessibilityPreferences copy = preferences;
        FrameStepResult result = default;
        RunWithUiContext(() =>
        {
            result = _controller.UpdateAccessibilityPreferences(in copy);
            if (result.Kind is FrameStepKind.FullRender or FrameStepKind.CachedThemeRedraw or FrameStepKind.CachedViewportRedraw or FrameStepKind.CachedVideoRedraw)
            {
                _lastStats = result.Stats;
            }
        });
        return result;
    }

    /// <summary>
    /// Updates foldable <see cref="DisplayFeatureRect"/> entries at constant viewport dimensions,
    /// triggering a layout frame whenever the primary separating hinge/fold changes.
    /// </summary>
    public FrameStepResult SetDisplayFeatures(ReadOnlySpan<DisplayFeatureRect> features)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        DisplayFeatureRect[] copy = features.IsEmpty ? Array.Empty<DisplayFeatureRect>() : features.ToArray();
        FrameStepResult result = default;
        RunWithUiContext(() =>
        {
            result = _controller.UpdateDisplayFeatures(copy);
            if (result.Kind is FrameStepKind.FullRender or FrameStepKind.CachedThemeRedraw or FrameStepKind.CachedViewportRedraw or FrameStepKind.CachedVideoRedraw)
            {
                _lastStats = result.Stats;
            }
        });
        return result;
    }

    /// <summary>Creates a strongly-typed <see cref="RaviaTestHost{TRoot}"/> mounting <paramref name="root"/>.</summary>
    public static RaviaTestHost<TRoot> Create<TRoot>(
        TRoot root,
        RaviaTestHostOptions? options = null)
        where TRoot : RaviaComponent
    {
        ArgumentNullException.ThrowIfNull(root);
        RaviaTestHostOptions opts = options ?? RaviaTestHostOptions.Default;
        var scene = new ComponentScene<TRoot>(
            root,
            initialPalette: opts.InitialPalette,
            enableThemeToggleKey: opts.EnableThemeToggleKey,
            focusRingMode: opts.FocusRingMode,
            services: opts.Services,
            serviceScopeFactory: opts.ServiceScopeFactory,
            localization: opts.Localization,
            lightPalette: opts.LightPalette,
            darkPalette: opts.DarkPalette,
            themeFollowMode: opts.ThemeFollowMode);
        return new RaviaTestHost<TRoot>(scene, opts);
    }

    /// <summary>Underlying flat generational <see cref="ComponentHost"/>.</summary>
    public ComponentHost ComponentHost => _componentHost;

    /// <summary>Underlying active ping-pong <see cref="FrameArena"/>.</summary>
    public FrameArena Arena => _arena;

    /// <summary>Underlying demand-driven <see cref="FrameLoopController"/>.</summary>
    public FrameLoopController Controller => _controller;

    /// <summary>Underlying native layout and text metrics context.</summary>
    public RaviaGpuContext GpuContext => _gpuContext;

    /// <summary>Attached platform bridge (<see cref="InMemoryRaviaBridge"/> by default).</summary>
    public IRaviaBridge Bridge => _bridge;

    /// <summary>Active GPU and host <see cref="RenderCapabilities"/> bitmask on this test host.</summary>
    public RenderCapabilities ActiveCapabilities => _arena.ActiveCapabilities;

    /// <summary>Current virtual clock time in seconds.</summary>
    public double VirtualClockSeconds => _virtualClockSeconds;

    /// <summary>Active input modality (<see cref="InputModality.Pointer"/> or <see cref="InputModality.Touch"/>).</summary>
    public InputModality CurrentModality => _currentModality;

    /// <summary>Latest resolved desktop mouse cursor shape tracked by <see cref="FrameLoopController"/>.</summary>
    public CursorStyle CurrentCursor => _controller.CurrentCursor;

    /// <summary>Dispatches a key-down event with explicit OS repeat state and pumps the host.</summary>
    public Task SendKeyAsync(
        KeyCode key,
        KeyModifiers modifiers,
        bool isRepeat,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        RunWithUiContext(() =>
        {
            _ = _controller.HandleKeyDown(key, modifiers, isRepeat);
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });
        return Task.CompletedTask;
    }

    /// <summary>Dispatches a key-up event and pumps the host.</summary>
    public Task SendKeyUpAsync(
        KeyCode key,
        KeyModifiers modifiers = KeyModifiers.None,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        RunWithUiContext(() =>
        {
            _ = _controller.HandleKeyUp(key, modifiers);
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });
        return Task.CompletedTask;
    }

    /// <summary>Updates live held keyboard modifiers (simulating <c>FlagsChanged</c>) and pumps the host.</summary>
    public Task SetHeldModifiersAsync(KeyModifiers modifiers, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        RunWithUiContext(() =>
        {
            _ = _controller.HandleModifiersChanged(modifiers);
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });
        return Task.CompletedTask;
    }

    /// <summary>Moves the desktop pointer to (<paramref name="x"/>, <paramref name="y"/>) and pumps the host.</summary>
    public Task MovePointerAsync(
        float x,
        float y,
        KeyModifiers modifiers = KeyModifiers.None,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        RunWithUiContext(() =>
        {
            var ev = new PointerInputEvent(PointerEventKind.Move, x, y, modifiers: modifiers, modality: InputModality.Pointer);
            _ = _controller.HandlePointerEvent(in ev);
            DrainUiQueue();
            _ = StepControllerWithMetrics();
        });
        return Task.CompletedTask;
    }

    /// <summary>Drains posted UI continuations and executes at most one demand-driven frame if dirty (0 B GC).</summary>
    public FrameStepResult Pump()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_syncContext);
        try
        {
            _ = DrainUiQueue();
            return StepControllerWithMetrics();
        }
        catch (Exception ex) when (_options.CaptureExceptions && ex is not RaviaAssertionException && ex is not NotSupportedException)
        {
            RecordRuntimeError(ex, "HostDispatch");
            return default;
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    /// <summary>Marks the scene dirty and renders one frame immediately (0 B GC).</summary>
    public FrameStepResult StepFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_syncContext);
        try
        {
            _ = DrainUiQueue();
            _controller.MarkDirty();
            return StepControllerWithMetrics();
        }
        catch (Exception ex) when (_options.CaptureExceptions && ex is not RaviaAssertionException && ex is not NotSupportedException)
        {
            RecordRuntimeError(ex, "HostDispatch");
            return default;
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    /// <summary>
    /// Advances the virtual clock by <paramref name="deltaTimeSeconds"/> in fixed increments of
    /// <paramref name="stepSeconds"/>, ticking animations, draining UI continuations, and rendering dirty frames (0 B GC).
    /// </summary>
    public int AdvanceTime(float deltaTimeSeconds, float? stepSeconds = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!float.IsFinite(deltaTimeSeconds) || deltaTimeSeconds <= 0f)
        {
            return 0;
        }

        float dtStep = stepSeconds.HasValue && float.IsFinite(stepSeconds.Value) && stepSeconds.Value > 0f
            ? stepSeconds.Value
            : _options.VirtualFrameStepSeconds;
        int steps = 0;
        float remaining = deltaTimeSeconds;

        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_syncContext);
        try
        {
            while (remaining > 1e-5f)
            {
                float slice = MathF.Min(remaining, dtStep);
                remaining -= slice;
                _virtualClockSeconds += slice;
                _ = DrainUiQueue();
                _ = _controller.TickAnimations(slice);
                _ = _controller.TickGestureTimers(slice);
                _ = DrainUiQueue();
                _ = StepControllerWithMetrics();
                steps++;
            }
        }
        catch (Exception ex) when (_options.CaptureExceptions && ex is not RaviaAssertionException && ex is not NotSupportedException)
        {
            RecordRuntimeError(ex, "HostDispatch");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        return steps;
    }

    /// <summary>
    /// Synchronously advances virtual time and drains UI continuations until the scene settles or hits
    /// <see cref="SettleOptions.MaxFrames"/>.
    /// </summary>
    public SettleResult PumpAndSettle(SettleOptions? options = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        SettleOptions opts = options ?? SettleOptions.Default;
        int maxFrames = Math.Max(1, opts.MaxFrames);
        float dt = float.IsFinite(opts.FrameStepSeconds) && opts.FrameStepSeconds > 0f
            ? opts.FrameStepSeconds
            : _options.VirtualFrameStepSeconds;
        int requiredIdle = Math.Max(1, opts.StableIdleFrames);

        int framesAdvanced = 0;
        float elapsed = 0f;
        int consecutiveIdle = 0;
        long wallStart = System.Diagnostics.Stopwatch.GetTimestamp();

        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_syncContext);
        try
        {
            while (framesAdvanced < maxFrames)
            {
                ct.ThrowIfCancellationRequested();
                bool drainedAny = DrainUiQueue();

                if (_controller.HasActiveAnimations)
                {
                    _virtualClockSeconds += dt;
                    elapsed += dt;
                    _ = _controller.TickAnimations(dt);
                    drainedAny |= DrainUiQueue();
                }

                FrameStepResult step = StepControllerWithMetrics();
                bool didWork = drainedAny || step.Kind is FrameStepKind.FullRender or FrameStepKind.CachedThemeRedraw or FrameStepKind.CachedViewportRedraw or FrameStepKind.CachedVideoRedraw || _controller.IsDirty || _controller.HasActiveAnimations;

                if (didWork)
                {
                    framesAdvanced++;
                }

                if (_scene.PendingImageDecodeCount > 0)
                {
                    consecutiveIdle = 0;
                    if (System.Diagnostics.Stopwatch.GetElapsedTime(wallStart) >= opts.WallClockTimeout)
                    {
                        break;
                    }

                    ct.ThrowIfCancellationRequested();
                    Thread.Sleep(2);
                    continue;
                }

                if (!didWork && _uiQueue.IsEmpty)
                {
                    consecutiveIdle++;
                    if (consecutiveIdle >= requiredIdle)
                    {
                        break;
                    }
                }
                else
                {
                    consecutiveIdle = 0;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException && _options.CaptureExceptions && ex is not RaviaAssertionException && ex is not NotSupportedException)
        {
            RecordRuntimeError(ex, "HostDispatch");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        bool settled = !_controller.IsDirty &&
                       !_controller.HasActiveAnimations &&
                       _scene.PendingImageDecodeCount == 0 &&
                       _uiQueue.IsEmpty;

        if (!settled && opts.ThrowOnTimeout)
        {
            throw new RaviaAssertionException(
                $"Scene did not settle within {maxFrames} virtual frames ({elapsed:F2}s): " +
                $"IsDirty={_controller.IsDirty}, HasActiveAnimations={_controller.HasActiveAnimations}, " +
                $"PendingImageDecodes={_scene.PendingImageDecodeCount}, PendingUiActions={_uiQueue.Count}.");
        }

        return new SettleResult(settled, framesAdvanced, elapsed);
    }

    /// <summary>Applies a custom <see cref="ThemePalette"/> in O(1) without Flexbox relayout (0 B GC in-process helper).</summary>
    public FrameStepResult SetTheme(in ThemePalette palette)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_syncContext);
        try
        {
            _controller.SwapThemePalette(in palette);
            return StepControllerWithMetrics();
        }
        catch (Exception ex) when (_options.CaptureExceptions && ex is not RaviaAssertionException && ex is not NotSupportedException)
        {
            RecordRuntimeError(ex, "HostDispatch");
            return default;
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    /// <summary>Projects the current laid-out scene into a <see cref="UiTreeSnapshot"/>.</summary>
    public UiTreeSnapshot GetTree()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        InteractionSnapshot interaction = _interaction.Snapshot;
        ThemePalette palette = _controller.ActivePalette;
        ViewportMetrics viewport = _controller.CurrentMetrics with { InitialModality = _currentModality };
        return UiTreeProjector.Project(_arena, _componentHost, in interaction, in palette, viewport, GetFrameMetrics());
    }

    /// <summary>Returns current frame, layout, GPU, and allocation metrics.</summary>
    public FrameMetricsSnapshot GetFrameMetrics()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new FrameMetricsSnapshot(
            _controller.FullRenderCount,
            _controller.CachedRedrawCount,
            _controller.TotalPresentedFrames,
            _gpuContext.LayoutSolveCount,
            _lastStats.DrawCalls,
            _lastStats.InstanceCount,
            _lastStats.GlyphCount,
            _lastStats.AtlasUsedBytes,
            (int)_arena.NodeCount,
            _controller.IsDirty,
            _controller.HasActiveAnimations,
            _lastFrameAllocatedBytes);
    }

    /// <summary>Serializes the current visual tree to deterministic NativeAOT-safe Layout Geometry JSON.</summary>
    public string DumpLayoutJson(bool indented = true) => LayoutGeometryJson.Serialize(GetTree(), indented);

    /// <summary>Records an explicit runtime exception into <see cref="GetRuntimeErrorsAsync"/>.</summary>
    public void RecordRuntimeError(Exception exception, string source = "Host")
    {
        ArgumentNullException.ThrowIfNull(exception);
        lock (_errorLock)
        {
            _runtimeErrors.Add(new RuntimeErrorRecord(
                DateTimeOffset.UtcNow,
                source,
                exception.GetType().FullName ?? exception.GetType().Name,
                exception.Message,
                exception.StackTrace));
        }
    }

    /// <summary>Clears all recorded runtime errors.</summary>
    public void ClearRuntimeErrors()
    {
        lock (_errorLock)
        {
            _runtimeErrors.Clear();
        }
    }

    /// <summary>Runs the 5-rule deterministic <see cref="VisualLinter"/> against the current laid-out scene.</summary>
    public VisualLintReport RunVisualLint(VisualLintOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        UiTreeSnapshot tree = GetTree();
        ThemePalette palette = _controller.ActivePalette;
        return VisualLinter.Analyze(tree, _arena, _componentHost, _textMetrics, in palette, options);
    }

    /// <summary>Runs <see cref="VisualLinter"/> and throws <see cref="RaviaAssertionException"/> if any violation is found.</summary>
    public void AssertNoVisualIssues(VisualLintOptions? options = null)
    {
        VisualLintReport report = RunVisualLint(options);
        if (report.HasViolations)
        {
            throw new RaviaAssertionException(report.FormatSummary(), lintViolations: report.Violations);
        }
    }

    /// <summary>Saves paired <c>&lt;name&gt;.png</c> + <c>&lt;name&gt;.layout.json</c> artifacts into <paramref name="directory"/>.</summary>
    public async Task<(string PngPath, string LayoutJsonPath)> SaveArtifactBundleAsync(
        string directory,
        string name,
        bool indented = true,
        CancellationToken ct = default)
    {
        RgbaImage screenshot = await CaptureScreenshotAsync(ct).ConfigureAwait(false);
        UiTreeSnapshot tree = GetTree();
        return LayoutGeometryJson.SaveArtifactBundle(directory, name, screenshot, tree, indented);
    }

    /// <summary>Compares the rendered viewport against a golden PNG baseline, emitting heatmap and JSON artifacts on mismatch.</summary>
    public async Task<ImageDiffReport> AssertMatchesGoldenAsync(
        string goldenPath,
        GoldenDiffOptions? options = null,
        CancellationToken ct = default)
    {
        RgbaImage actual = await CaptureScreenshotAsync(ct).ConfigureAwait(false);
        UiTreeSnapshot tree = GetTree();
        return ImageDiffer.AssertMatchesGolden(goldenPath, actual, tree, options);
    }

    /// <summary>Compares the rendered viewport against an external reference mockup PNG (1/2/4/8/16-bit).</summary>
    public async Task<ImageDiffReport> CompareAgainstMockupAsync(
        string mockupPngPath,
        MockupDiffOptions? options = null,
        CancellationToken ct = default)
    {
        RgbaImage actual = await CaptureScreenshotAsync(ct).ConfigureAwait(false);
        return ImageDiffer.CompareAgainstMockup(mockupPngPath, actual, _controller.CurrentMetrics.DpiScale, options);
    }

    private FrameStepResult StepControllerWithMetrics()
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        FrameStepResult step = _controller.StepIfDirty();
        long after = GC.GetAllocatedBytesForCurrentThread();
        if (step.Kind is FrameStepKind.FullRender or FrameStepKind.CachedThemeRedraw or FrameStepKind.CachedViewportRedraw or FrameStepKind.CachedVideoRedraw)
        {
            _lastStats = step.Stats;
            _lastFrameAllocatedBytes = Math.Max(0L, after - before);
        }

        return step;
    }

    private bool DrainUiQueue()
    {
        bool drained = false;
        int guard = 0;
        while (guard++ < 1024 && _uiQueue.TryDequeue(out Action? action))
        {
            drained = true;
            try
            {
                action();
            }
            catch (Exception ex) when (_options.CaptureExceptions)
            {
                RecordRuntimeError(ex, "UiContinuation");
            }
        }

        return drained;
    }

    private T RunWithUiContext<T>(Func<T> action)
    {
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_syncContext);
        try
        {
            return action();
        }
        catch (Exception ex) when (_options.CaptureExceptions && ex is not RaviaAssertionException && ex is not NotSupportedException)
        {
            RecordRuntimeError(ex, "HostDispatch");
            return default!;
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private void RunWithUiContext(Action action)
    {
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_syncContext);
        try
        {
            action();
        }
        catch (Exception ex) when (_options.CaptureExceptions && ex is not RaviaAssertionException && ex is not NotSupportedException)
        {
            RecordRuntimeError(ex, "HostDispatch");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        // Deterministic 5-stage teardown (D4):
        // 1. Unmount components (ComponentHost.Clear) so OnUnmount runs while plugins/GPU are live.
        _scene.UnmountScene();
        _scene.DetachWakeup();
        _scene.AttachSystemMaterialProvider(null);
        _scene.AttachNativeHostManager(null);
        _scene.AttachVideoManager(null);
        _scene.AttachViewportManager(null);
        _scene.AttachBridge(null);

        // 2. Dispose IRaviaPlugins in reverse registration order.
        RaviaApp.DisposePluginsReverse(_pluginDisposables);

        // 3. Dispose owned IRaviaBridge services.
        if (_ownsBridge && _bridge is IDisposable d)
        {
            d.Dispose();
        }

        // 4. Dispose appearance coordinator & ExternalTextureHost (drain any queued UI-thread ClearExternalBacking before GPU teardown).
        _appearanceHandle?.Dispose();
        _appearanceCoordinator?.Dispose();
        _externalTextures.Dispose();
        DrainPendingUiActionsForTeardown();
        _shutdownCts.Cancel();
        _testHostContext?.Dispose();

        // 5. Dispose GPU / native host / viewport / arena resources.
        _renderer.Dispose();
        _nativeHostManager.Dispose();
        _videoManager.Dispose();
        _viewportManager.Dispose();
        _imageManager.Dispose();
        _gpuContext.Dispose();
        _arena.Dispose();
        _shutdownCts.Dispose();
    }

    private void DrainPendingUiActionsForTeardown()
    {
        while (_uiQueue.TryDequeue(out Action? action))
        {
            try
            {
                action();
            }
            catch
            {
                // Teardown drain is best-effort.
            }
        }
    }
}

/// <summary>
/// Strongly-typed <see cref="RaviaTestHost"/> exposing the mounted <typeparamref name="TRoot"/> component instance.
/// </summary>
/// <typeparam name="TRoot">Root <see cref="RaviaComponent"/> type.</typeparam>
public sealed class RaviaTestHost<TRoot> : RaviaTestHost
    where TRoot : RaviaComponent
{
    private readonly ComponentScene<TRoot> _typedScene;

    internal RaviaTestHost(ComponentScene<TRoot> scene, RaviaTestHostOptions options)
        : base(scene, scene.Host, scene.InteractionController, options)
    {
        _typedScene = scene;
    }

    /// <summary>Mounted root component instance.</summary>
    public TRoot Root => _typedScene.Root;

    /// <summary>Mounted root component identifier.</summary>
    public ComponentId RootId => _typedScene.RootId;

    /// <summary>Underlying <see cref="ComponentScene{TRoot}"/>.</summary>
    public ComponentScene<TRoot> Scene => _typedScene;
}
