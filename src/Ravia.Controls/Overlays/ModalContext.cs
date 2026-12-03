namespace Ravia.Controls;

/// <summary>
/// Strongly typed zero-reflection modal context cascaded into <see cref="RaviaModalComponent{TResult}"/>
/// instances presented by <see cref="OverlayHost"/>.
/// </summary>
/// <typeparam name="TResult">Modal completion payload type.</typeparam>
public sealed class ModalContext<TResult>
{
    private readonly OverlayEntry<TResult> _entry;

    internal ModalContext(OverlayEntry<TResult> entry)
    {
        _entry = entry;
    }

    /// <summary>True once <see cref="Close"/> or <see cref="Cancel"/> has begun the exit transition.</summary>
    public bool IsClosing => _entry.IsClosing;

    /// <summary>Resolves the modal with <paramref name="result"/> and starts its exit animation.</summary>
    public void Close(TResult result) => _entry.CloseWithResult(result);

    /// <summary>Cancels the modal with <see cref="OverlayResult{T}.Cancelled"/> and starts its exit animation.</summary>
    public void Cancel() => _entry.Cancel();
}

/// <summary>
/// Base class for modal dialog and adaptive sheet components receiving a strongly typed
/// <see cref="ModalContext{TResult}"/> via cascading context with zero reflection and zero boxing.
/// For <c>.ravia</c> modals, declare <c>public partial class MyModal : RaviaModalComponent&lt;T&gt;</c>
/// in a C# code-behind partial class.
/// </summary>
/// <typeparam name="TResult">Modal completion payload type.</typeparam>
public abstract class RaviaModalComponent<TResult> : RaviaComponent
{
    /// <summary>Cascaded modal handle used to close or cancel this modal.</summary>
    [CascadingParameter]
    public ModalContext<TResult>? Modal { get; set; }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out ModalContext<TResult>? next) && !ReferenceEquals(Modal, next))
        {
            Modal = next;
            return true;
        }

        return false;
    }
}

internal abstract class OverlayEntry
{
    protected OverlayEntry(
        OverlayController owner,
        uint id,
        bool isSheet,
        DialogOptions dialogOptions,
        SheetOptions sheetOptions,
        RaviaCallbackDelegate onExitComplete)
    {
        Owner = owner;
        Id = id;
        IsSheet = isSheet;
        DialogOptions = dialogOptions;
        SheetOptions = sheetOptions;
        ExitCallback = new RaviaCallback(this, onExitComplete);
    }

    public OverlayController Owner { get; }

    public uint Id { get; }

    public bool IsSheet { get; }

    public DialogOptions DialogOptions { get; }

    public SheetOptions SheetOptions { get; }

    public RaviaCallback ExitCallback { get; }

    public bool Dismissible => IsSheet ? SheetOptions.Dismissible : DialogOptions.Dismissible;

    public string? Title => IsSheet ? SheetOptions.Title : DialogOptions.Title;

    private volatile bool _isClosing;

    public bool IsClosing
    {
        get => _isClosing;
        internal set => _isClosing = value;
    }

    public abstract void Cancel();

    public abstract void ForceCancelOnUnmount();

    public abstract void RenderModalContent(scoped ref FrameBuilder b, ComponentId hostId, uint contentCallSiteId);
}

internal sealed class OverlayEntry<TResult> : OverlayEntry
{
    private const uint CascadingModalCallSiteId = 9001u;

    private readonly Func<RaviaComponent> _factory;
    private readonly TaskCompletionSource<OverlayResult<TResult>> _tcs =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ModalContext<TResult> _context;

    public OverlayEntry(
        OverlayController owner,
        uint id,
        bool isSheet,
        DialogOptions dialogOptions,
        SheetOptions sheetOptions,
        Func<RaviaComponent> factory,
        RaviaCallbackDelegate onExitComplete)
        : base(owner, id, isSheet, dialogOptions, sheetOptions, onExitComplete)
    {
        _factory = factory;
        _context = new ModalContext<TResult>(this);
    }

    public Task<OverlayResult<TResult>> Task => _tcs.Task;

    public void CloseWithResult(TResult value)
    {
        if (!Owner.TryBeginCloseModal(this))
        {
            return;
        }

        IsClosing = true;
        _tcs.TrySetResult(OverlayResult<TResult>.Confirmed(value));
    }

    public override void Cancel()
    {
        if (!Owner.TryBeginCloseModal(this))
        {
            return;
        }

        IsClosing = true;
        _tcs.TrySetResult(OverlayResult<TResult>.Cancelled);
    }

    public override void ForceCancelOnUnmount()
    {
        IsClosing = true;
        _tcs.TrySetResult(OverlayResult<TResult>.Cancelled);
    }

    public override void RenderModalContent(scoped ref FrameBuilder b, ComponentId hostId, uint contentCallSiteId)
    {
        ModalContext<TResult> ctx = _context;
        using CascadingValueScope<ModalContext<TResult>> scope = b.PushCascadingValue(
            hostId,
            CascadingModalCallSiteId,
            Id,
            in ctx,
            name: null,
            isFixed: true);

        if (!b.TryGetChild(hostId, contentCallSiteId, Id, out RaviaComponent? child, out ComponentId childId))
        {
            child = _factory();
            childId = b.MountChild(hostId, contentCallSiteId, Id, child);
        }

        b.RenderChild(child, childId, paramsChanged: false);
    }
}

internal sealed class SnackbarEntry
{
    public SnackbarEntry(
        OverlayController owner,
        uint id,
        SnackbarOptions options,
        RaviaCallbackDelegate onExitComplete)
    {
        Owner = owner;
        Id = id;
        Options = options;
        ExitCallback = new RaviaCallback(this, onExitComplete);
    }

    public OverlayController Owner { get; }

    public uint Id { get; }

    public SnackbarOptions Options { get; }

    public RaviaCallback ExitCallback { get; }

    private volatile bool _isClosing;

    public bool IsClosing
    {
        get => _isClosing;
        set => _isClosing = value;
    }

    public IDisposable? TimerHandle { get; set; }
}

internal readonly struct ModalSnapshot(OverlayEntry entry, bool isClosing)
{
    public readonly OverlayEntry Entry = entry;
    public readonly bool IsClosing = isClosing;
}

internal readonly struct SnackbarSnapshot(SnackbarEntry entry, bool isClosing)
{
    public readonly SnackbarEntry Entry = entry;
    public readonly bool IsClosing = isClosing;
}
