namespace Ravia.Host.MacOS;

/// <summary>
/// Typed macOS AppKit <c>NSView*</c> / SwiftUI <c>NSHostingView*</c> adapter built on
/// <see cref="NativeViewAdapter{TProps}"/> over <see cref="Ravia.Bridge.NativeHostLayer.InteractiveOverlay"/>.
/// Manages Objective-C reference ownership safely without leaking or double-releasing native views.
/// </summary>
/// <typeparam name="TProps">Value-equatable props type diffed at 0 B steady-state GC.</typeparam>
public abstract class MacOsNativeViewAdapter<TProps> : NativeViewAdapter<TProps>
    where TProps : IEquatable<TProps>
{
    private static nint s_selRetain;
    private static nint s_selRelease;

    private readonly bool _retainOnCreate;
    private readonly bool _releaseOnDispose;
    private nint _nsViewHandle;

    /// <summary>
    /// Creates a <see cref="MacOsNativeViewAdapter{TProps}"/>.
    /// </summary>
    /// <param name="retainOnCreate">
    /// Set <c>true</c> if <see cref="CreateNsView"/> returns an autoreleased/borrowed <c>NSView*</c> that must be
    /// retained by this adapter. Leave <c>false</c> (default) for <c>alloc/init</c> or Swift <c>@_cdecl</c>
    /// <c>+1</c> retained handles.
    /// </param>
    /// <param name="releaseOnDispose">
    /// When <c>true</c> (default), automatically sends <c>release</c> to the created <c>NSView*</c> on
    /// <see cref="NativeViewAdapter{TProps}.Dispose"/> after <see cref="DisposeNativeView"/> runs.
    /// Set <c>false</c> if your subclass releases the view manually inside <see cref="DisposeNativeView"/>.
    /// </param>
    protected MacOsNativeViewAdapter(bool retainOnCreate = false, bool releaseOnDispose = true)
    {
        _retainOnCreate = retainOnCreate;
        _releaseOnDispose = releaseOnDispose;
    }

    /// <summary>Raw retained <c>NSView*</c> / <c>NSHostingView*</c> handle, or <c>0</c> before creation or after disposal.</summary>
    protected nint NsViewHandle => _nsViewHandle;

    /// <summary>
    /// Creates and returns the underlying AppKit <c>NSView*</c> (or SwiftUI <c>NSHostingView*</c>) pointer on macOS.
    /// Return <c>0</c> if creation is unavailable or deferred.
    /// </summary>
    protected abstract nint CreateNsView();

    /// <inheritdoc />
    protected sealed override bool TryEnsureNativeViewCreated()
    {
        nint handle = CreateNsView();
        if (handle == 0)
        {
            return false;
        }

        if (_retainOnCreate && OperatingSystem.IsMacOS())
        {
            EnsureMemorySelectors();
            handle = ObjCRuntime.MsgSend_IntPtr(handle, s_selRetain);
        }

        _nsViewHandle = handle;
        return true;
    }

    /// <inheritdoc />
    protected override nint GetNativeViewHandle() => _nsViewHandle;

    /// <inheritdoc />
    protected override void DisposeNativeView()
    {
    }

    /// <inheritdoc />
    protected override void OnAfterDisposeNativeView()
    {
        nint handle = _nsViewHandle;
        _nsViewHandle = 0;
        if (handle != 0 && _releaseOnDispose && OperatingSystem.IsMacOS())
        {
            EnsureMemorySelectors();
            ObjCRuntime.MsgSend_Void(handle, s_selRelease);
        }
    }

    /// <summary>Retains an Objective-C object pointer on macOS (no-op when <paramref name="handle"/> is <c>0</c>).</summary>
    protected static nint RetainObjC(nint handle)
    {
        if (handle == 0 || !OperatingSystem.IsMacOS())
        {
            return handle;
        }

        EnsureMemorySelectors();
        return ObjCRuntime.MsgSend_IntPtr(handle, s_selRetain);
    }

    /// <summary>Releases an Objective-C object pointer on macOS (no-op when <paramref name="handle"/> is <c>0</c>).</summary>
    protected static void ReleaseObjC(nint handle)
    {
        if (handle == 0 || !OperatingSystem.IsMacOS())
        {
            return;
        }

        EnsureMemorySelectors();
        ObjCRuntime.MsgSend_Void(handle, s_selRelease);
    }

    private static void EnsureMemorySelectors()
    {
        if (s_selRetain == 0)
        {
            s_selRetain = ObjCRuntime.RegisterSelector("retain");
        }

        if (s_selRelease == 0)
        {
            s_selRelease = ObjCRuntime.RegisterSelector("release");
        }
    }
}
