using System.ComponentModel;
using Ravia.Bridge;

namespace Ravia;

/// <summary>
/// Zero-GC contract implemented by all Ravia UI components (including <c>Ravia.Compiler</c>
/// generated <c>.razor</c> classes).
/// </summary>
public interface IRaviaComponent
{
    /// <summary>
    /// Emits this component's visual subtree into <paramref name="b"/> with zero steady-state
    /// managed GC allocations.
    /// </summary>
    /// <param name="b">Stack-only frame builder writing into the active <see cref="FrameArena"/>.</param>
    /// <param name="selfId">Mounted generational identifier for this component instance.</param>
    void Render(scoped ref FrameBuilder b, ComponentId selfId);

    /// <summary>
    /// Dispatches a UI input event bound to component-local <paramref name="slotId"/> without
    /// closure or delegate allocations.
    /// </summary>
    /// <param name="slotId">1-based component-local handler slot emitted on <see cref="ElementNode.EventSlotId"/>.</param>
    /// <param name="e">Immutable UI event payload passed by <c>in</c> reference.</param>
    void DispatchEvent(int slotId, in UiEvent e);
}

/// <summary>
/// Base class for stateful Ravia UI components generated from <c>.razor</c> files (inline <c>@code</c>
/// or <c>.razor.cs</c> code-behind) or authored directly in C#.
/// </summary>
public abstract class RaviaComponent : IRaviaComponent, IRaviaObserver
{
    private struct ObservedEntry
    {
        public IRaviaObservable Source;
        public int SlotRefCount;
        public bool HasDirect;
    }

    private struct ObservedInpcEntry
    {
        public INotifyPropertyChanged Source;
        public int SlotRefCount;
        public bool HasDirect;
    }

    private ComponentId _id;
    private IComponentHost? _host;
    private bool _unmounted;
    private ObservedEntry[]? _observed;
    private int _observedCount;
    private ObservedInpcEntry[]? _observedInpc;
    private int _observedInpcCount;
    private PropertyChangedEventHandler? _inpcHandler;

    /// <summary>Mounted generational component identifier assigned by the active <see cref="IComponentHost"/>.</summary>
    public ComponentId Id => _id;

    /// <summary>True once this component has been unmounted by its owning host.</summary>
    protected internal bool IsUnmounted => _unmounted;

    /// <summary>
    /// Zero-reflection platform OS capability bridge attached by the active host
    /// (returns <see cref="RaviaBridgeServices.Empty"/> when unmounted or headless).
    /// </summary>
    protected IRaviaBridge Bridge => _host?.Bridge ?? RaviaBridgeServices.Empty;

    /// <summary>
    /// Executes an asynchronous UI event workflow safely without raw <c>async void</c> process crashes.
    /// Continuations resume on the active host UI <see cref="SynchronizationContext"/> when installed,
    /// and unhandled exceptions route to <see cref="OnUnhandledAsyncException"/>.
    /// </summary>
    protected void RunAsync(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        _ = RunAsyncCore(action);
    }

    /// <summary>
    /// Invoked when an asynchronous action started via <see cref="RunAsync"/> throws an unhandled exception.
    /// Override in components to surface errors in UI state or logs; default ignores <see cref="OperationCanceledException"/>.
    /// </summary>
    protected virtual void OnUnhandledAsyncException(Exception exception)
    {
        _ = exception;
    }

    private async Task RunAsyncCore(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Cooperative cancellation is not an error.
        }
        catch (Exception ex)
        {
            OnUnhandledAsyncException(ex);
        }
    }

    /// <summary>
    /// Marks this component dirty so the active host schedules a re-render on the next frame.
    /// Safe to invoke from background threads when a wakeup callback is attached to the host.
    /// </summary>
    protected void StateHasChanged()
    {
        if (_id.IsValid)
        {
            _host?.MarkComponentDirty(_id);
        }
    }

    /// <summary>
    /// Invoked once on initial mount after initial <see cref="ParameterAttribute"/> values are assigned
    /// and immediately before <see cref="OnParametersSet"/> and the first <see cref="Render"/>.
    /// </summary>
    protected virtual void OnInitialized()
    {
    }

    /// <summary>
    /// Invoked after <see cref="OnInitialized"/> on mount and whenever any <see cref="ParameterAttribute"/>
    /// value changes on a subsequent render (skipped on clean/memoized frames for 0 B GC overhead).
    /// </summary>
    protected virtual void OnParametersSet()
    {
    }

    /// <summary>
    /// Reads or retargets a zero-GC keyed spring animation scoped to this component.
    /// </summary>
    protected float UseSpring(
        scoped ref FrameBuilder b,
        uint key,
        float target,
        in SpringConfig config,
        out bool isAnimating) =>
        b.UseSpring(_id, key, target, in config, out isAnimating);

    /// <summary>
    /// Reads or retargets a zero-GC keyed spring animation using <see cref="SpringConfig.Default"/>.
    /// </summary>
    protected float UseSpring(scoped ref FrameBuilder b, uint key, float target) =>
        b.UseSpring(_id, key, target, SpringConfig.Default);

    /// <summary>
    /// Reads the current UTF-8 editing buffer of the <c>&lt;TextInput&gt;</c> that fired
    /// <paramref name="e"/> with zero GC allocation.
    /// </summary>
    protected bool TryGetInputUtf8(in UiEvent e, out ReadOnlySpan<byte> utf8) =>
        TryGetInputUtf8(e.StableKey, out utf8);

    /// <summary>
    /// Reads the current UTF-8 editing buffer of an uncontrolled <c>&lt;TextInput&gt;</c> owned by this
    /// component (identified by <paramref name="stableKey"/>) with zero GC allocation.
    /// </summary>
    protected bool TryGetInputUtf8(uint stableKey, out ReadOnlySpan<byte> utf8)
    {
        if (!_id.IsValid || _host is null || stableKey == 0)
        {
            utf8 = ReadOnlySpan<byte>.Empty;
            return false;
        }

        return _host.TextInputStates.TryGetTextUtf8(_id.Value, stableKey, out utf8);
    }

    /// <summary>
    /// Decodes the current editing buffer of the <c>&lt;TextInput&gt;</c> that fired
    /// <paramref name="e"/> as a managed <see cref="string"/>.
    /// </summary>
    protected string GetInputText(in UiEvent e) => GetInputText(e.StableKey);

    /// <summary>
    /// Decodes the current editing buffer of an uncontrolled <c>&lt;TextInput&gt;</c> owned by this
    /// component (identified by <paramref name="stableKey"/>) as a managed <see cref="string"/>.
    /// </summary>
    protected string GetInputText(uint stableKey) =>
        _id.IsValid && _host is not null && stableKey != 0
            ? _host.TextInputStates.GetTextString(_id.Value, stableKey)
            : string.Empty;

    /// <summary>
    /// Replaces the UTF-8 editing buffer of an uncontrolled <c>&lt;TextInput&gt;</c> owned by this
    /// component (identified by <paramref name="stableKey"/>) with zero GC allocation.
    /// </summary>
    protected bool SetInputUtf8(uint stableKey, ReadOnlySpan<byte> utf8) =>
        _id.IsValid && _host is not null && stableKey != 0 &&
        _host.TextInputStates.SetTextUtf8(_id, stableKey, utf8, _host);

    /// <summary>
    /// Clears the editing buffer of an uncontrolled <c>&lt;TextInput&gt;</c> owned by this component
    /// (identified by <paramref name="stableKey"/>) with zero GC allocation.
    /// </summary>
    protected bool ClearInput(uint stableKey) =>
        _id.IsValid && _host is not null && stableKey != 0 &&
        _host.TextInputStates.ClearText(_id, stableKey, _host);

    /// <summary>
    /// Requests GPU image cache trimming on the owning host (<paramref name="aggressive"/> drops all
    /// resident textures and resets the shelf atlas back to its <c>1×1</c> placeholder).
    /// </summary>
    protected void TrimImageCache(bool aggressive = false) => _host?.TrimImageCache(aggressive);

    /// <summary>
    /// Invokes a blittable <see cref="UiCommand"/> previously bound during a <see cref="RenderFragment{TContext}"/>
    /// render for <paramref name="slotId"/> and <paramref name="e"/> (0 B GC).
    /// </summary>
    protected bool InvokeContextCommand(int slotId, in UiEvent e) =>
        _id.IsValid && _host is not null && slotId is > 0 and <= ushort.MaxValue &&
        _host.TryInvokeContextCommand(_id, (ushort)slotId, in e);

    /// <summary>
    /// Invokes a previously bound keyed event thunk matching <paramref name="slotId"/> and <paramref name="e"/>
    /// (0 B GC, zero boxing).
    /// </summary>
    protected bool InvokeKeyedEvent(int slotId, in UiEvent e) =>
        _id.IsValid && _host is not null && slotId is > 0 and <= ushort.MaxValue &&
        _host.TryInvokeKeyedEvent(_id, this, (ushort)slotId, in e);

    /// <summary>
    /// Synchronizes all <see cref="CascadingParameterAttribute"/> properties on this component from
    /// <paramref name="b"/>'s ambient cascading stack with zero reflection and 0 B GC. Generated
    /// automatically by <c>Ravia.Compiler</c>; pure C# subclasses may override manually.
    /// </summary>
    /// <returns><c>true</c> if any cascading parameter value changed; otherwise <c>false</c>.</returns>
    protected virtual bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        _ = b;
        return false;
    }

    internal bool InvokeApplyCascadingParameters(scoped ref FrameBuilder b) =>
        ApplyCascadingParameters(ref b);

    /// <summary>
    /// Subscribes this component to <paramref name="observable"/> (idempotent, 0 B steady-state GC)
    /// so <see cref="StateHasChanged"/> fires on change and the subscription auto-detaches on unmount.
    /// </summary>
    protected void Observe(IRaviaObservable? observable)
    {
        if (observable is not null)
        {
            TrackObserved(observable, isDirect: true);
        }
    }

    /// <summary>
    /// O(1) ref-swap helper for observing a <see cref="ParameterAttribute"/> ViewModel in
    /// <see cref="OnParametersSet"/>: tracks per-slot ownership across shared sources, performs zero
    /// work when unchanged (0 B GC), allocates 0 B on swaps after warm-up, and auto-unsubscribes on unmount.
    /// </summary>
    protected void Observe<TObservable>(ref TObservable? slot, TObservable? next)
        where TObservable : class, IRaviaObservable
    {
        if (ReferenceEquals(slot, next))
        {
            return;
        }

        if (next is not null)
        {
            TrackObserved((IRaviaObservable)next, isDirect: false);
        }

        if (slot is not null)
        {
            ReleaseSlotObserved((IRaviaObservable)slot);
        }

        slot = next;
    }

    /// <summary>Unsubscribes this component from <paramref name="observable"/> (0 B GC).</summary>
    protected void Unobserve(IRaviaObservable? observable)
    {
        if (observable is null || _observed is null)
        {
            return;
        }

        for (int i = 0; i < _observedCount; i++)
        {
            if (ReferenceEquals(_observed[i].Source, observable))
            {
                int last = --_observedCount;
                _observed[i] = _observed[last];
                _observed[last] = default;
                observable.Unsubscribe(this);
                return;
            }
        }
    }

    /// <summary>
    /// Subscribes this component to an <see cref="INotifyPropertyChanged"/> model (idempotent, reusing
    /// one cached handler delegate per component) and auto-detaches on unmount.
    /// </summary>
    protected void Observe(INotifyPropertyChanged? source)
    {
        if (source is not null)
        {
            TrackObservedInpc(source, isDirect: true);
        }
    }

    /// <summary>
    /// O(1) ref-swap helper for observing an <see cref="INotifyPropertyChanged"/> parameter in
    /// <see cref="OnParametersSet"/>, tracking per-slot ownership across shared sources, performing
    /// zero work when unchanged, and auto-detaching on unmount.
    /// </summary>
    protected void ObservePropertyChanged<TSource>(ref TSource? slot, TSource? next)
        where TSource : class, INotifyPropertyChanged
    {
        if (ReferenceEquals(slot, next))
        {
            return;
        }

        if (next is not null)
        {
            TrackObservedInpc((INotifyPropertyChanged)next, isDirect: false);
        }

        if (slot is not null)
        {
            ReleaseSlotObservedInpc((INotifyPropertyChanged)slot);
        }

        slot = next;
    }

    /// <summary>Unsubscribes this component from an <see cref="INotifyPropertyChanged"/> source.</summary>
    protected void Unobserve(INotifyPropertyChanged? source)
    {
        if (source is null || _observedInpc is null)
        {
            return;
        }

        for (int i = 0; i < _observedInpcCount; i++)
        {
            if (ReferenceEquals(_observedInpc[i].Source, source))
            {
                int last = --_observedInpcCount;
                _observedInpc[i] = _observedInpc[last];
                _observedInpc[last] = default;
                if (_inpcHandler is not null)
                {
                    source.PropertyChanged -= _inpcHandler;
                }

                return;
            }
        }
    }

    /// <summary>Unsubscribes this component from all observed <see cref="IRaviaObservable"/> and <see cref="INotifyPropertyChanged"/> sources.</summary>
    protected void UnobserveAll()
    {
        if (_observed is not null)
        {
            int count = _observedCount;
            _observedCount = 0;
            for (int i = 0; i < count; i++)
            {
                IRaviaObservable obs = _observed[i].Source;
                _observed[i] = default;
                obs.Unsubscribe(this);
            }
        }

        if (_observedInpc is not null)
        {
            int count = _observedInpcCount;
            _observedInpcCount = 0;
            PropertyChangedEventHandler? handler = _inpcHandler;
            for (int i = 0; i < count; i++)
            {
                INotifyPropertyChanged src = _observedInpc[i].Source;
                _observedInpc[i] = default;
                if (handler is not null)
                {
                    src.PropertyChanged -= handler;
                }
            }
        }
    }

    private void TrackObserved(IRaviaObservable observable, bool isDirect)
    {
        if (_observed is not null)
        {
            for (int i = 0; i < _observedCount; i++)
            {
                if (ReferenceEquals(_observed[i].Source, observable))
                {
                    if (isDirect) _observed[i].HasDirect = true;
                    else _observed[i].SlotRefCount++;
                    return;
                }
            }
        }
        else
        {
            _observed = new ObservedEntry[4];
        }

        if (_observedCount == _observed.Length)
        {
            Array.Resize(ref _observed, _observed.Length * 2);
        }

        // Subscribe before committing the tracking entry so a throwing custom source leaves state clean for retry.
        observable.Subscribe(this);
        _observed[_observedCount++] = new ObservedEntry
        {
            Source = observable,
            SlotRefCount = isDirect ? 0 : 1,
            HasDirect = isDirect,
        };
    }

    private void ReleaseSlotObserved(IRaviaObservable observable)
    {
        if (_observed is null)
        {
            return;
        }

        for (int i = 0; i < _observedCount; i++)
        {
            if (ReferenceEquals(_observed[i].Source, observable))
            {
                if (_observed[i].SlotRefCount > 0)
                {
                    _observed[i].SlotRefCount--;
                }

                if (_observed[i].SlotRefCount == 0 && !_observed[i].HasDirect)
                {
                    int last = --_observedCount;
                    _observed[i] = _observed[last];
                    _observed[last] = default;
                    observable.Unsubscribe(this);
                }

                return;
            }
        }
    }

    private void TrackObservedInpc(INotifyPropertyChanged source, bool isDirect)
    {
        if (_observedInpc is not null)
        {
            for (int i = 0; i < _observedInpcCount; i++)
            {
                if (ReferenceEquals(_observedInpc[i].Source, source))
                {
                    if (isDirect) _observedInpc[i].HasDirect = true;
                    else _observedInpc[i].SlotRefCount++;
                    return;
                }
            }
        }
        else
        {
            _observedInpc = new ObservedInpcEntry[4];
        }

        if (_observedInpcCount == _observedInpc.Length)
        {
            Array.Resize(ref _observedInpc, _observedInpc.Length * 2);
        }

        _inpcHandler ??= OnObservedPropertyChanged;
        // Attach before committing the tracking entry so a throwing custom source leaves state clean for retry.
        source.PropertyChanged += _inpcHandler;
        _observedInpc[_observedInpcCount++] = new ObservedInpcEntry
        {
            Source = source,
            SlotRefCount = isDirect ? 0 : 1,
            HasDirect = isDirect,
        };
    }

    private void ReleaseSlotObservedInpc(INotifyPropertyChanged source)
    {
        if (_observedInpc is null)
        {
            return;
        }

        for (int i = 0; i < _observedInpcCount; i++)
        {
            if (ReferenceEquals(_observedInpc[i].Source, source))
            {
                if (_observedInpc[i].SlotRefCount > 0)
                {
                    _observedInpc[i].SlotRefCount--;
                }

                if (_observedInpc[i].SlotRefCount == 0 && !_observedInpc[i].HasDirect)
                {
                    int last = --_observedInpcCount;
                    _observedInpc[i] = _observedInpc[last];
                    _observedInpc[last] = default;
                    if (_inpcHandler is not null)
                    {
                        source.PropertyChanged -= _inpcHandler;
                    }
                }

                return;
            }
        }
    }

    void IRaviaObserver.OnObservableChanged() => StateHasChanged();

    private void OnObservedPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        _ = sender;
        _ = e;
        StateHasChanged();
    }

    /// <summary>
    /// Registers a post-layout size waiter on <paramref name="nodeIndex"/> so the host's bounded
    /// pre-present settle pass re-renders this component if the container's laid-out size differs
    /// from (<paramref name="expectedWidth"/>, <paramref name="expectedHeight"/>).
    /// </summary>
    protected void RegisterLayoutSettleWaiter(uint nodeIndex, float expectedWidth, float expectedHeight)
    {
        if (_id.IsValid && _host is not null && nodeIndex != ElementNode.NoneIndex)
        {
            _host.RegisterLayoutSettleWaiter(_id, nodeIndex, expectedWidth, expectedHeight);
        }
    }

    /// <summary>
    /// Reads the latest post-layout <see cref="LayoutBox"/> measured for this component's registered
    /// layout-settle waiter (rebase-safe across memoized subtree replays, 0 B GC).
    /// </summary>
    protected bool TryGetSettledLayoutBox(out LayoutBox box) =>
        TryGetSettledLayoutBox(out box, 0u);

    /// <summary>
    /// Reads the latest post-layout <see cref="LayoutBox"/> measured for this component's keyed
    /// layout-settle waiter (rebase-safe across memoized subtree replays, 0 B GC).
    /// </summary>
    protected bool TryGetSettledLayoutBox(out LayoutBox box, uint stableKey)
    {
        if (_id.IsValid && _host is not null)
        {
            return _host.TryGetSettledLayoutBox(_id, out box, stableKey);
        }

        box = default;
        return false;
    }

    /// <inheritdoc />
    public abstract void Render(scoped ref FrameBuilder b, ComponentId selfId);

    /// <inheritdoc />
    public virtual void DispatchEvent(int slotId, in UiEvent e)
    {
        _ = slotId;
        _ = e;
    }

    /// <summary>
    /// Invoked when the host transitions between foreground, inactive, and background lifecycle states
    /// (0 B GC broadcast on the owning UI thread).
    /// </summary>
    protected virtual void OnLifecycleChanged(AppLifecycleState state)
    {
        _ = state;
    }

    /// <summary>
    /// Invoked when the host reports OS memory pressure (<see cref="MemoryPressureLevel.Warning"/> or
    /// <see cref="MemoryPressureLevel.Critical"/>) so components can release optional caches.
    /// </summary>
    protected virtual void OnMemoryPressure(MemoryPressureLevel level)
    {
        _ = level;
    }

    /// <summary>Registers a zero-GC <see cref="IBackHandler"/> scoped to this component's mount lifetime.</summary>
    protected void RegisterBackHandler(IBackHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (_id.IsValid)
        {
            _host?.RegisterBackHandler(_id, handler);
        }
    }

    /// <summary>Unregisters a previously registered <see cref="IBackHandler"/> owned by this component.</summary>
    protected void UnregisterBackHandler(IBackHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (_id.IsValid)
        {
            _host?.UnregisterBackHandler(_id, handler);
        }
    }

    /// <summary>Registers a zero-GC directional <see cref="IEdgePanHandler"/> scoped to this component's mount lifetime.</summary>
    protected void RegisterEdgePanHandler(IEdgePanHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (_id.IsValid)
        {
            _host?.RegisterEdgePanHandler(_id, handler);
        }
    }

    /// <summary>Unregisters a previously registered <see cref="IEdgePanHandler"/> owned by this component.</summary>
    protected void UnregisterEdgePanHandler(IEdgePanHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (_id.IsValid)
        {
            _host?.UnregisterEdgePanHandler(_id, handler);
        }
    }

    /// <summary>Registers a zero-GC bidirectional <see cref="IHorizontalPanHandler"/> scoped to this component's mount lifetime.</summary>
    protected void RegisterHorizontalPanHandler(IHorizontalPanHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (_id.IsValid)
        {
            _host?.RegisterHorizontalPanHandler(_id, handler);
        }
    }

    /// <summary>Unregisters a previously registered <see cref="IHorizontalPanHandler"/> owned by this component.</summary>
    protected void UnregisterHorizontalPanHandler(IHorizontalPanHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (_id.IsValid)
        {
            _host?.UnregisterHorizontalPanHandler(_id, handler);
        }
    }

    /// <summary>
    /// Invoked once when this component is unmounted and pruned from its <see cref="IComponentHost"/>
    /// (followed automatically by <see cref="IDisposable.Dispose"/> when implemented).
    /// </summary>
    public virtual void OnUnmount()
    {
    }

    /// <summary>Binds this instance to its mounted <see cref="ComponentId"/> and owning host.</summary>
    internal void Attach(ComponentId id, IComponentHost host)
    {
        _id = id;
        _host = host;
    }

    /// <summary>Detaches this instance when unmounted from its host and releases all observable subscriptions.</summary>
    internal void Detach()
    {
        UnobserveAll();
        _unmounted = true;
        _id = ComponentId.None;
        _host = null;
    }

    /// <summary>Invokes <see cref="OnInitialized"/> from <see cref="ComponentHost"/>.</summary>
    internal void InvokeOnInitialized() => OnInitialized();

    /// <summary>Invokes <see cref="OnParametersSet"/> from <see cref="ComponentHost"/>.</summary>
    internal void InvokeOnParametersSet() => OnParametersSet();

    /// <summary>Invokes <see cref="OnLifecycleChanged"/> from <see cref="ComponentHost"/>.</summary>
    internal void InvokeOnLifecycleChanged(AppLifecycleState state) => OnLifecycleChanged(state);

    /// <summary>Invokes <see cref="OnMemoryPressure"/> from <see cref="ComponentHost"/>.</summary>
    internal void InvokeOnMemoryPressure(MemoryPressureLevel level) => OnMemoryPressure(level);
}
