using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;

namespace Ravia.Host.MacOS.Bridge;

/// <summary>
/// NativeAOT-safe macOS <c>NSSharingServicePicker</c> implementation of <see cref="IShare"/>.
/// Retains the active picker and attaches <c>RaviaSharePickerDelegate</c>
/// (<c>sharingServicePicker:didChooseSharingService:</c>) so <see cref="ShareAsync"/> reports
/// <see cref="ShareStatus.Presented"/> vs. <see cref="ShareStatus.Cancelled"/> cleanly without premature deallocation.
/// </summary>
internal sealed class MacOsShare : IShare, IDisposable
{
    private const ulong NsRectEdgeMinY = 1UL;

    private static bool s_delegateRegistered;
    private static MacOsShare? s_activeOwner;

    private readonly IBridgeHostContext _context;
    private nint _activePicker;
    private nint _activeDelegate;
    private TaskCompletionSource<ShareResult>? _pendingTcs;
    private int _disposed;

    public MacOsShare(IBridgeHostContext context)
    {
        _context = context;
    }

    public bool IsSupported => OperatingSystem.IsMacOS() && ResolveViewHandle() != 0;

    internal nint ResolveViewHandle()
    {
        if (_context.ViewHandle != 0)
        {
            return _context.ViewHandle;
        }

        return _context is MacOsWindowManager.IMacOsPresentationAnchorProvider anchorProvider
            ? anchorProvider.ResolvePresentationViewHandle()
            : 0;
    }

    public bool CanRevealInFileManager => OperatingSystem.IsMacOS() && _context.ApplicationHandle != 0;

    public ValueTask<bool> RevealInFileManagerAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        if (!CanRevealInFileManager ||
            cancellationToken.IsCancellationRequested ||
            _context.ShutdownToken.IsCancellationRequested ||
            string.IsNullOrWhiteSpace(filePath) ||
            !File.Exists(filePath) && !Directory.Exists(filePath))
        {
            return ValueTask.FromResult(false);
        }

        return new ValueTask<bool>(RevealDeferredAsync(filePath, cancellationToken));
    }

    [ExcludeFromCodeCoverage]
    private async Task<bool> RevealDeferredAsync(string filePath, CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool posted = _context.TryPostMainThreadAction(() =>
        {
            if (Volatile.Read(ref _disposed) != 0 ||
                cancellationToken.IsCancellationRequested ||
                _context.ShutdownToken.IsCancellationRequested)
            {
                tcs.TrySetResult(false);
                return;
            }

            ObjCRuntime.EnsureFrameworksLoaded();
            nint pool = ObjCRuntime.AutoreleasePoolPush();
            try
            {
                nint nsUrlCls = ObjCRuntime.GetClass("NSURL");
                nint fileUrl = ObjCRuntime.MsgSend_IntPtr_IntPtr(
                    nsUrlCls,
                    ObjCRuntime.RegisterSelector("fileURLWithPath:"),
                    ObjCRuntime.CreateNSString(filePath));
                nint nsArrayCls = ObjCRuntime.GetClass("NSArray");
                nint urls = ObjCRuntime.MsgSend_IntPtr_IntPtr(
                    nsArrayCls,
                    ObjCRuntime.RegisterSelector("arrayWithObject:"),
                    fileUrl);
                nint workspaceCls = ObjCRuntime.GetClass("NSWorkspace");
                nint workspace = ObjCRuntime.MsgSend_IntPtr(workspaceCls, ObjCRuntime.RegisterSelector("sharedWorkspace"));
                if (workspace == 0 || urls == 0)
                {
                    tcs.TrySetResult(false);
                    return;
                }

                ObjCRuntime.MsgSend_Void_IntPtr(
                    workspace,
                    ObjCRuntime.RegisterSelector("activateFileViewerSelectingURLs:"),
                    urls);
                tcs.TrySetResult(true);
            }
            catch
            {
                tcs.TrySetResult(false);
            }
            finally
            {
                ObjCRuntime.AutoreleasePoolPop(pool);
            }
        });

        if (!posted)
        {
            tcs.TrySetResult(false);
        }

        return await tcs.Task.ConfigureAwait(false);
    }

    /// <summary>
    /// Converts a top-left Ravia logical <see cref="ShareAnchorRect"/> into a bottom-left AppKit
    /// <see cref="ObjCRuntime.CGRect"/> (centering a 1×1 anchor when <paramref name="anchor"/> is empty).
    /// </summary>
    internal static ObjCRuntime.CGRect ComputeAppKitAnchorRect(
        in ShareAnchorRect anchor,
        float viewWidth,
        float viewHeight)
    {
        float safeW = float.IsFinite(viewWidth) && viewWidth > 0f ? viewWidth : 1f;
        float safeH = float.IsFinite(viewHeight) && viewHeight > 0f ? viewHeight : 1f;
        if (!anchor.IsValid)
        {
            return new ObjCRuntime.CGRect(safeW * 0.5f, safeH * 0.5f, 1.0, 1.0);
        }

        double appKitY = safeH - (anchor.Y + anchor.Height);
        return new ObjCRuntime.CGRect(anchor.X, appKitY, anchor.Width, anchor.Height);
    }

    public ValueTask<ShareResult> ShareAsync(
        ShareRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!IsSupported)
        {
            return ValueTask.FromResult(new ShareResult(ShareStatus.Unavailable, "macOS view handle is unavailable."));
        }

        if (cancellationToken.IsCancellationRequested || _context.ShutdownToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new ShareResult(ShareStatus.Cancelled));
        }

        if (!request.HasContent)
        {
            return ValueTask.FromResult(new ShareResult(ShareStatus.InvalidRequest, "Share request contains no text, URL, or file paths."));
        }

        return new ValueTask<ShareResult>(ShareDeferredAsync(request, cancellationToken));
    }

    private async Task<ShareResult> ShareDeferredAsync(ShareRequest request, CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<ShareResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration shutdownReg;
        try
        {
            shutdownReg = _context.ShutdownToken.Register(
                static state => ((TaskCompletionSource<ShareResult>)state!).TrySetResult(new ShareResult(ShareStatus.Cancelled)),
                tcs);
        }
        catch (ObjectDisposedException)
        {
            return new ShareResult(ShareStatus.Cancelled);
        }

        using CancellationTokenRegistration ownedShutdownReg = shutdownReg;
        using CancellationTokenRegistration cancelReg = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(
                static state => ((TaskCompletionSource<ShareResult>)state!).TrySetResult(new ShareResult(ShareStatus.Cancelled)),
                tcs)
            : default;

        bool posted = _context.TryPostMainThreadAction(() =>
        {
            if (Volatile.Read(ref _disposed) != 0 ||
                _context.ShutdownToken.IsCancellationRequested ||
                cancellationToken.IsCancellationRequested)
            {
                tcs.TrySetResult(new ShareResult(ShareStatus.Cancelled));
                return;
            }

            try
            {
                PresentPickerOnMainThread(request, tcs);
            }
            catch (Exception ex)
            {
                tcs.TrySetResult(new ShareResult(ShareStatus.Error, ex.Message));
            }
        });

        if (!posted)
        {
            tcs.TrySetResult(new ShareResult(ShareStatus.Cancelled));
        }

        return await tcs.Task.ConfigureAwait(false);
    }

    [ExcludeFromCodeCoverage]
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        TaskCompletionSource<ShareResult>? pending = Interlocked.Exchange(ref _pendingTcs, null);
        pending?.TrySetResult(new ShareResult(ShareStatus.Cancelled));
        if (ReferenceEquals(s_activeOwner, this))
        {
            s_activeOwner = null;
        }

        if (_context.IsMainThread)
        {
            ReleaseActivePickerOnMainThread();
        }
        else if (_activePicker != 0 || _activeDelegate != 0)
        {
            _ = _context.TryPostMainThreadAction(ReleaseActivePickerOnMainThread);
        }
    }

    [ExcludeFromCodeCoverage]
    private void PresentPickerOnMainThread(ShareRequest request, TaskCompletionSource<ShareResult> tcs)
    {
        ObjCRuntime.EnsureFrameworksLoaded();
        EnsureDelegateClassRegistered();

        ReleaseActivePickerOnMainThread();
        Interlocked.Exchange(ref _pendingTcs, tcs)?.TrySetResult(new ShareResult(ShareStatus.Cancelled));

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint items = BuildShareItemsArray(request, out int itemCount);
            if (items == 0 || itemCount == 0)
            {
                _pendingTcs = null;
                tcs.TrySetResult(new ShareResult(ShareStatus.InvalidRequest, "No valid items could be prepared for sharing."));
                return;
            }

            nint pickerCls = ObjCRuntime.GetClass("NSSharingServicePicker");
            nint alloc = ObjCRuntime.MsgSend_IntPtr(pickerCls, ObjCRuntime.RegisterSelector("alloc"));
            nint picker = ObjCRuntime.MsgSend_IntPtr_IntPtr(alloc, ObjCRuntime.RegisterSelector("initWithItems:"), items);
            if (picker == 0)
            {
                _pendingTcs = null;
                tcs.TrySetResult(new ShareResult(ShareStatus.Error, "Failed to create NSSharingServicePicker."));
                return;
            }

            nint delCls = ObjCRuntime.GetClass("RaviaSharePickerDelegate");
            nint del = ObjCRuntime.MsgSend_IntPtr(
                ObjCRuntime.MsgSend_IntPtr(delCls, ObjCRuntime.RegisterSelector("alloc")),
                ObjCRuntime.RegisterSelector("init"));
            if (del == 0)
            {
                ObjCRuntime.MsgSend_Void(picker, ObjCRuntime.RegisterSelector("release"));
                _pendingTcs = null;
                tcs.TrySetResult(new ShareResult(ShareStatus.Error, "Failed to create RaviaSharePickerDelegate."));
                return;
            }

            _activePicker = picker;
            _activeDelegate = del;
            s_activeOwner = this;

            ObjCRuntime.MsgSend_Void_IntPtr(picker, ObjCRuntime.RegisterSelector("setDelegate:"), del);

            nint viewHandle = ResolveViewHandle();
            if (viewHandle == 0)
            {
                ReleaseActivePickerOnMainThread();
                _pendingTcs = null;
                tcs.TrySetResult(new ShareResult(ShareStatus.Unavailable, "macOS view handle is unavailable."));
                return;
            }

            _context.GetLogicalContentSize(out float vw, out float vh);
            ShareAnchorRect anchor = request.Anchor;
            ObjCRuntime.CGRect anchorRect = ComputeAppKitAnchorRect(in anchor, vw, vh);
            ObjCRuntime.MsgSend_Void_CGRect_IntPtr_Ulong(
                picker,
                ObjCRuntime.RegisterSelector("showRelativeToRect:ofView:preferredEdge:"),
                anchorRect,
                viewHandle,
                NsRectEdgeMinY);
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [ExcludeFromCodeCoverage]
    private static nint BuildShareItemsArray(ShareRequest request, out int count)
    {
        count = 0;
        nint arr = ObjCRuntime.MsgSend_IntPtr(
            ObjCRuntime.GetClass("NSMutableArray"),
            ObjCRuntime.RegisterSelector("array"));
        if (arr == 0)
        {
            return 0;
        }

        nint selAdd = ObjCRuntime.RegisterSelector("addObject:");
        if (!string.IsNullOrEmpty(request.Text))
        {
            nint str = ObjCRuntime.CreateNSString(request.Text);
            if (str != 0)
            {
                ObjCRuntime.MsgSend_Void_IntPtr(arr, selAdd, str);
                count++;
            }
        }

        if (request.Url is { IsAbsoluteUri: true })
        {
            nint url = ObjCRuntime.MsgSend_IntPtr_IntPtr(
                ObjCRuntime.GetClass("NSURL"),
                ObjCRuntime.RegisterSelector("URLWithString:"),
                ObjCRuntime.CreateNSString(request.Url.AbsoluteUri));
            if (url != 0)
            {
                ObjCRuntime.MsgSend_Void_IntPtr(arr, selAdd, url);
                count++;
            }
        }

        if (request.FilePaths is { Length: > 0 })
        {
            nint urlCls = ObjCRuntime.GetClass("NSURL");
            nint selFileUrl = ObjCRuntime.RegisterSelector("fileURLWithPath:");
            for (int i = 0; i < request.FilePaths.Length; i++)
            {
                string? p = request.FilePaths[i];
                if (string.IsNullOrWhiteSpace(p))
                {
                    continue;
                }

                nint fileUrl = ObjCRuntime.MsgSend_IntPtr_IntPtr(urlCls, selFileUrl, ObjCRuntime.CreateNSString(p));
                if (fileUrl != 0)
                {
                    ObjCRuntime.MsgSend_Void_IntPtr(arr, selAdd, fileUrl);
                    count++;
                }
            }
        }

        return arr;
    }

    [ExcludeFromCodeCoverage]
    private void ReleaseActivePickerOnMainThread()
    {
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            if (_activePicker != 0)
            {
                ObjCRuntime.MsgSend_Void_IntPtr(_activePicker, ObjCRuntime.RegisterSelector("setDelegate:"), 0);
                ObjCRuntime.MsgSend_Void(_activePicker, ObjCRuntime.RegisterSelector("release"));
                _activePicker = 0;
            }

            if (_activeDelegate != 0)
            {
                ObjCRuntime.MsgSend_Void(_activeDelegate, ObjCRuntime.RegisterSelector("release"));
                _activeDelegate = 0;
            }
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }

    [ExcludeFromCodeCoverage]
    private static unsafe void EnsureDelegateClassRegistered()
    {
        if (s_delegateRegistered)
        {
            return;
        }

        nint nsObject = ObjCRuntime.GetClass("NSObject");
        nint cls = ObjCRuntime.AllocateClassPair(nsObject, "RaviaSharePickerDelegate", 0);
        if (cls != 0)
        {
            delegate* unmanaged[Cdecl]<nint, nint, nint, nint, void> imp = &DidChooseSharingServiceImp;
            _ = ObjCRuntime.AddMethod(
                cls,
                ObjCRuntime.RegisterSelector("sharingServicePicker:didChooseSharingService:"),
                (nint)imp,
                "v@:@@");
            ObjCRuntime.RegisterClassPair(cls);
        }

        s_delegateRegistered = true;
    }

    [ExcludeFromCodeCoverage]
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DidChooseSharingServiceImp(nint self, nint cmd, nint picker, nint service)
    {
        _ = self;
        _ = cmd;
        _ = picker;
        try
        {
            MacOsShare? owner = s_activeOwner;
            if (owner is null)
            {
                return;
            }

            TaskCompletionSource<ShareResult>? tcs = Interlocked.Exchange(ref owner._pendingTcs, null);
            ShareStatus status = service != 0 ? ShareStatus.Presented : ShareStatus.Cancelled;
            tcs?.TrySetResult(new ShareResult(status));
        }
        catch
        {
            // Never unwind managed exceptions into AppKit.
        }
    }
}
