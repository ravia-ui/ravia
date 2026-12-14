namespace Ravia.Host.iOS;

/// <summary>
/// Describes the UIKit <see cref="UIView"/> or <see cref="UIViewController"/> (such as a SwiftUI
/// <c>UIHostingController</c>) hosted by an <see cref="IosNativeViewAdapter{TProps}"/>.
/// Retains managed <see cref="UIView"/> / <see cref="UIViewController"/> references so the GC never
/// collects managed wrapper peers while mounted as an interactive overlay.
/// </summary>
public readonly struct IosNativeViewContent
{
    private IosNativeViewContent(
        UIView? view,
        UIViewController? viewController,
        nint viewHandle,
        nint viewControllerHandle)
    {
        View = view;
        ViewController = viewController;
        ViewHandle = viewHandle;
        ViewControllerHandle = viewControllerHandle;
    }

    /// <summary>Optional managed <see cref="UIView"/> reference retained for the lifetime of the adapter.</summary>
    public UIView? View { get; }

    /// <summary>Optional managed <see cref="UIViewController"/> reference retained for the lifetime of the adapter.</summary>
    public UIViewController? ViewController { get; }

    /// <summary>Raw <c>UIView*</c> handle (<c>0</c> when mounting via <see cref="ViewControllerHandle"/>).</summary>
    public nint ViewHandle { get; }

    /// <summary>Raw <c>UIViewController*</c> handle (e.g., SwiftUI <c>UIHostingController*</c>), or <c>0</c>.</summary>
    public nint ViewControllerHandle { get; }

    /// <summary><c>true</c> when neither a view handle nor a view-controller handle is present.</summary>
    public bool IsEmpty => ViewHandle == 0 && ViewControllerHandle == 0;

    /// <summary>Wraps a managed UIKit <see cref="UIView"/> and retains its managed reference.</summary>
    public static IosNativeViewContent FromView(UIView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return new IosNativeViewContent(view, viewController: null, view.Handle.Handle, viewControllerHandle: 0);
    }

    /// <summary>
    /// Wraps a managed <see cref="UIViewController"/> and retains its managed reference.
    /// <see cref="IosNativeHostBackend"/> attaches it as a child view controller and auto-mounts its <c>View</c>.
    /// </summary>
    public static IosNativeViewContent FromViewController(UIViewController viewController)
    {
        ArgumentNullException.ThrowIfNull(viewController);
        return new IosNativeViewContent(view: null, viewController, viewHandle: 0, viewController.Handle.Handle);
    }

    /// <summary>Wraps an unmanaged <c>UIView*</c> handle (e.g., returned from a Swift <c>@_cdecl</c> factory).</summary>
    public static IosNativeViewContent FromViewHandle(nint viewHandle) =>
        new(view: null, viewController: null, viewHandle, viewControllerHandle: 0);

    /// <summary>
    /// Wraps an unmanaged <c>UIViewController*</c> handle (e.g., a SwiftUI <c>UIHostingController*</c> returned
    /// from a Swift <c>@_cdecl</c> factory). <see cref="IosNativeHostBackend"/> performs full UIKit parent/child
    /// containment and auto-mounts <c>childVc.View</c>.
    /// </summary>
    public static IosNativeViewContent FromViewControllerHandle(nint viewControllerHandle) =>
        new(view: null, viewController: null, viewHandle: 0, viewControllerHandle);
}

/// <summary>
/// Typed iOS UIKit <see cref="UIView"/> / <see cref="UIViewController"/> / SwiftUI <c>UIHostingController</c>
/// adapter built on <see cref="NativeViewAdapter{TProps}"/> over <see cref="Ravia.Bridge.NativeHostLayer.InteractiveOverlay"/>.
/// </summary>
/// <typeparam name="TProps">Value-equatable props type diffed at 0 B steady-state GC.</typeparam>
public abstract class IosNativeViewAdapter<TProps> : NativeViewAdapter<TProps>
    where TProps : IEquatable<TProps>
{
    private IosNativeViewContent _content;

    /// <summary>Latest created <see cref="IosNativeViewContent"/> descriptor.</summary>
    protected IosNativeViewContent Content => _content;

    /// <summary>Managed <see cref="UIView"/> reference when created via <see cref="IosNativeViewContent.FromView"/>.</summary>
    protected UIView? NativeView => _content.View;

    /// <summary>Managed <see cref="UIViewController"/> reference when created via <see cref="IosNativeViewContent.FromViewController"/>.</summary>
    protected UIViewController? NativeViewController => _content.ViewController;

    /// <summary>
    /// Creates the UIKit <see cref="UIView"/> or <see cref="UIViewController"/> (or Swift <c>@_cdecl</c> handle)
    /// to mount inside Ravia's interactive overlay clip container.
    /// </summary>
    protected abstract IosNativeViewContent CreateIosContent();

    /// <inheritdoc />
    protected sealed override bool TryEnsureNativeViewCreated()
    {
        IosNativeViewContent content = CreateIosContent();
        if (content.IsEmpty)
        {
            return false;
        }

        _content = content;
        return true;
    }

    /// <inheritdoc />
    protected override nint GetNativeViewHandle() => _content.ViewHandle;

    /// <inheritdoc />
    protected override nint GetNativeViewControllerHandle() => _content.ViewControllerHandle;

    /// <inheritdoc />
    protected override void DisposeNativeView()
    {
        _content.ViewController?.Dispose();
        _content.View?.Dispose();
    }

    /// <inheritdoc />
    protected override void OnAfterDisposeNativeView()
    {
        _content.ViewController?.Dispose();
        _content.View?.Dispose();
        _content = default;
    }
}
