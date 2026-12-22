using Ravia.Bridge;

namespace Ravia;

/// <summary>
/// Declarative <c>&lt;NativeView TProps="..." /&gt;</c> component that hosts a typed
/// <see cref="NativeViewAdapter{TProps}"/> over Ravia's <see cref="NativeHostLayer.InteractiveOverlay"/>
/// pipeline with 0 B steady-state GC prop diffing, zero-flash <c>OverlayPortal</c> occlusion fallback,
/// deferred post-detach disposal, and demand-driven <see cref="NativeViewAdapter{TProps}.NotifyStateChanged"/>
/// wakeups (0.0% idle CPU).
/// </summary>
/// <typeparam name="TProps">Value-equatable props type passed by <c>in</c> reference to the native adapter.</typeparam>
public sealed class NativeView<TProps> : RaviaComponent, INativeViewHostCallbacks
    where TProps : IEquatable<TProps>
{
    private static readonly SendOrPostCallback s_coalescedWake =
        static state => ((NativeView<TProps>)state!).ExecuteCoalescedWake();

    private NativeViewAdapter<TProps>? _activeAdapter;
    private INativeViewRegistry? _boundRegistry;
    private string? _activeViewKey;
    private bool _ownsActiveAdapter;

    private SynchronizationContext? _uiContext;
    private int _uiThreadId;
    private int _wakePosted;

    /// <summary>
    /// Optional explicit adapter instance. When supplied, takes precedence over <see cref="ViewKey"/>
    /// registry resolution and is not disposed on unmount unless <see cref="DisposeAdapterOnUnmount"/> is <c>true</c>.
    /// </summary>
    [Parameter]
    public NativeViewAdapter<TProps>? Adapter { get; set; }

    /// <summary>
    /// Registry key resolved from <see cref="INativeViewRegistry"/> when <see cref="Adapter"/> is <c>null</c>.
    /// Changing <see cref="ViewKey"/> detaches and disposes the previously owned adapter (deferred until detach if attached).
    /// </summary>
    [Parameter]
    public string? ViewKey { get; set; }

    /// <summary>Typed value-equatable props diffed against the adapter at 0 B steady-state GC.</summary>
    [Parameter]
    public TProps Props { get; set; } = default!;

    /// <summary>
    /// When <c>true</c>, detaches the native overlay (keeping its adapter alive for re-attach) and renders
    /// a plain placeholder box without opening a <c>&lt;NativeHost&gt;</c> slot.
    /// </summary>
    [Parameter]
    public bool Hidden { get; set; }

    /// <summary>
    /// When <c>true</c>, disposes an externally supplied <see cref="Adapter"/> on unmount (deferred until
    /// post-detach if attached). Registry-created adapters are always owned and disposed automatically.
    /// </summary>
    [Parameter]
    public bool DisposeAdapterOnUnmount { get; set; }

    /// <summary>Accessibility label attached to the hosting <c>&lt;NativeHost&gt;</c> container.</summary>
    [Parameter]
    public string? AccessibilityLabel { get; set; }

    /// <summary>Compile-time <c>Class="..."</c> or programmatic style overrides applied to the host container.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>
    /// Optional fallback content rendered inside the host container while an intersecting <c>OverlayPortal</c>
    /// occludes the native overlay (<see cref="IsOccluded"/> is <c>true</c>). Hidden while the native view is live
    /// so transparent native views never bleed fallback UI through.
    /// </summary>
    [Parameter]
    public RenderFragment OccludedFallback { get; set; }

    /// <summary>
    /// Optional fallback content rendered when <see cref="Hidden"/> is <c>false</c> and no adapter is
    /// available (e.g., unregistered <see cref="ViewKey"/> or unsupported platform such as <c>Ravia.Web</c>).
    /// </summary>
    [Parameter]
    public RenderFragment UnsupportedFallback { get; set; }

    /// <summary>Zero-GC callback invoked when <c>OverlayPortal</c> occlusion state changes.</summary>
    [Parameter]
    public RaviaCallback<bool> OnOccludedChanged { get; set; }

    /// <summary>Zero-GC callback invoked when the active adapter attaches to the platform overlay host.</summary>
    [Parameter]
    public RaviaCallback OnAttached { get; set; }

    /// <summary>Zero-GC callback invoked when the active adapter detaches from the platform overlay host.</summary>
    [Parameter]
    public RaviaCallback OnDetached { get; set; }

    /// <summary>Currently active adapter instance (explicit or registry-created), or <c>null</c>.</summary>
    public NativeViewAdapter<TProps>? ActiveAdapter => _activeAdapter;

    /// <summary><c>true</c> when the active adapter is currently occluded by an <c>OverlayPortal</c>.</summary>
    public bool IsOccluded => _activeAdapter is { IsOccluded: true };

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId id = b.OwnerId;
        Volatile.Write(ref _uiThreadId, Environment.CurrentManagedThreadId);
        SynchronizationContext? currentContext = SynchronizationContext.Current;
        if (currentContext is not null)
        {
            Volatile.Write(ref _uiContext, currentContext);
        }

        ReconcileAdapter();

        Style resolved = DefaultSurfaceStyle();
        Style.ApplyTo(ref resolved);

        NativeViewAdapter<TProps>? adapter = _activeAdapter;
        if (Hidden || adapter is null)
        {
            if (!Hidden && adapter is null && UnsupportedFallback.HasValue)
            {
                _ = b.OpenBox(in resolved, id.Value, 1u);
                UnsupportedFallback.Invoke(ref b);
                b.CloseBox();
            }
            else
            {
                _ = b.Box(in resolved, id.Value, 1u);
            }

            return;
        }

        _ = adapter.EnsureCreated();
        adapter.NodeKey = NativeHostNodeKey.Compose(id.Value, 1u);
        TProps props = Props;
        adapter.ApplyProps(in props);

        _ = b.OpenNativeHost(in resolved, adapter, id.Value, 1u, ariaLabel: AccessibilityLabel);
        Style occludedFill = OccludedFillStyle();
        if (adapter.IsOccluded && OccludedFallback.HasValue)
        {
            _ = b.OpenBox(in occludedFill, id.Value, 2u);
            OccludedFallback.Invoke(ref b);
            b.CloseBox();
        }
        else
        {
            _ = b.Box(in occludedFill, id.Value, 2u);
        }

        b.CloseNativeHost();
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        NativeViewAdapter<TProps>? adapter = _activeAdapter;
        bool shouldDispose = _ownsActiveAdapter || DisposeAdapterOnUnmount;
        _activeAdapter = null;
        _ownsActiveAdapter = false;
        _activeViewKey = null;
        _boundRegistry = null;

        if (adapter is not null)
        {
            if (shouldDispose)
            {
                adapter.DisposeOrDeferOnDetach();
            }
            else
            {
                adapter.DetachHostCallbacks(this);
            }
        }

        base.OnUnmount();
    }

    void INativeViewHostCallbacks.OnAdapterAttached()
    {
        if (!IsUnmounted)
        {
            OnAttached.Invoke();
        }
    }

    void INativeViewHostCallbacks.OnAdapterDetached()
    {
        if (!IsUnmounted)
        {
            OnDetached.Invoke();
        }
    }

    void INativeViewHostCallbacks.OnAdapterOcclusionChanged(bool occluded)
    {
        if (IsUnmounted)
        {
            return;
        }

        OnOccludedChanged.Invoke(occluded);
        TriggerHostDirtyAndWakeup();
    }

    void INativeViewHostCallbacks.NotifyNativeStateChanged()
    {
        if (IsUnmounted || !Id.IsValid)
        {
            return;
        }

        int uiThreadId = Volatile.Read(ref _uiThreadId);
        if (uiThreadId != 0 && Environment.CurrentManagedThreadId == uiThreadId)
        {
            TriggerHostDirtyAndWakeup();
            return;
        }

        // Read _uiContext BEFORE claiming _wakePosted so an off-UI-thread notification before
        // SynchronizationContext capture can never leave _wakePosted stuck at 1 across a
        // null -> non-null SynchronizationContext transition (ComponentHost already coalesces).
        SynchronizationContext? uiContext = Volatile.Read(ref _uiContext);
        if (uiContext is null)
        {
            TriggerHostDirtyAndWakeup();
            return;
        }

        if (Interlocked.Exchange(ref _wakePosted, 1) != 0)
        {
            return;
        }

        try
        {
            uiContext.Post(s_coalescedWake, this);
        }
        catch
        {
            _ = Interlocked.Exchange(ref _wakePosted, 0);
            throw;
        }
    }

    private void ExecuteCoalescedWake()
    {
        // Clear BEFORE invoking so concurrent NotifyStateChanged() calls are never dropped.
        _ = Interlocked.Exchange(ref _wakePosted, 0);
        if (IsUnmounted || !Id.IsValid)
        {
            return;
        }

        TriggerHostDirtyAndWakeup();
    }

    private void TriggerHostDirtyAndWakeup()
    {
        if (OwningHost is ComponentHost concreteHost)
        {
            concreteHost.NotifyExternalDirtyAndWakeup(Id);
        }
        else
        {
            StateHasChanged();
        }
    }

    private void ReconcileAdapter()
    {
        NativeViewAdapter<TProps>? explicitAdapter = Adapter;
        if (explicitAdapter is not null)
        {
            if (ReferenceEquals(_activeAdapter, explicitAdapter))
            {
                return;
            }

            ReleaseActiveAdapter();
            _activeAdapter = explicitAdapter;
            _ownsActiveAdapter = false;
            _activeViewKey = null;
            _boundRegistry = null;
            _activeAdapter.AttachHostCallbacks(this);
            return;
        }

        _ = Bridge.TryGetService<INativeViewRegistry>(out INativeViewRegistry? registry);
        string? desiredKey = ViewKey;

        bool keyMatches = ReferenceEquals(_activeViewKey, desiredKey) ||
            string.Equals(_activeViewKey, desiredKey, StringComparison.Ordinal);
        bool registryMatches = ReferenceEquals(_boundRegistry, registry);

        if (_ownsActiveAdapter && _activeAdapter is not null && keyMatches && registryMatches)
        {
            return;
        }

        if (_activeAdapter is null && keyMatches && registryMatches)
        {
            return;
        }

        ReleaseActiveAdapter();
        _activeViewKey = desiredKey;
        _boundRegistry = registry;

        if (!string.IsNullOrEmpty(desiredKey) &&
            registry is not null &&
            registry.TryCreate<TProps>(desiredKey, out NativeViewAdapter<TProps>? created))
        {
            _activeAdapter = created;
            _ownsActiveAdapter = true;
            _activeAdapter.AttachHostCallbacks(this);
        }
    }

    private void ReleaseActiveAdapter()
    {
        NativeViewAdapter<TProps>? previous = _activeAdapter;
        bool wasOwned = _ownsActiveAdapter;
        _activeAdapter = null;
        _ownsActiveAdapter = false;

        if (previous is null)
        {
            return;
        }

        if (wasOwned)
        {
            previous.DisposeOrDeferOnDetach();
        }
        else
        {
            previous.DetachHostCallbacks(this);
        }
    }

    // Static methods (never static readonly fields) for Hot Reload safety and Release AOT constant-folding.
    private static Style DefaultSurfaceStyle() => Ravia.Style.Default with
    {
        Width = Dimension.Percent(100f),
        Height = Dimension.Px(120f),
        Background = ColorToken.FromTheme(ThemeColorId.Surface),
    };

    private static Style OccludedFillStyle() => Ravia.Style.Default with
    {
        Width = Dimension.Percent(100f),
        Height = Dimension.Percent(100f),
        Background = ColorToken.FromTheme(ThemeColorId.Surface),
    };
}
