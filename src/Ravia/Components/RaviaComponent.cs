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
public abstract class RaviaComponent : IRaviaComponent
{
    private ComponentId _id;
    private IComponentHost? _host;

    /// <summary>Mounted generational component identifier assigned by the active <see cref="IComponentHost"/>.</summary>
    public ComponentId Id => _id;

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
    protected bool TryGetSettledLayoutBox(out LayoutBox box)
    {
        if (_id.IsValid && _host is not null)
        {
            return _host.TryGetSettledLayoutBox(_id, out box);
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

    /// <summary>Detaches this instance when unmounted from its host.</summary>
    internal void Detach()
    {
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
