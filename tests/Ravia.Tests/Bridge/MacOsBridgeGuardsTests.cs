using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ravia.Bridge;
using Ravia.Host.MacOS;
using Ravia.Host.MacOS.Bridge;
using Xunit;

namespace Ravia.Tests.Bridge;

public sealed partial class MacOsBridgeGuardsTests
{
    private const string LibSystem = "/usr/lib/libSystem.B.dylib";

    [LibraryImport(LibSystem, EntryPoint = "dispatch_get_global_queue")]
    private static partial nint DispatchGetGlobalQueue(nint identifier, nuint flags);

    [LibraryImport(LibSystem, EntryPoint = "dispatch_sync")]
    private static partial void DispatchSync(nint queue, nint block);

    private sealed class BlockProbeState
    {
        public int InvokeCount;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void ProbeBlockInvoke(nint block)
    {
        BlockProbeState? state = ObjCBlock.TryGetContext<BlockProbeState>(block);
        if (state is not null)
        {
            Interlocked.Increment(ref state.InvokeCount);
        }
    }

    [Fact]
    public async Task MacOsNotifications_UnbundledProcess_ReturnsRequiresAppBundleWithoutThrowing()
    {
        var notifications = new MacOsNotifications(bundleIdentifierProvider: static () => null);
        Assert.False(notifications.IsSupported);

        if (OperatingSystem.IsMacOS())
        {
            NotificationPermissionStatus perm = await notifications.RequestPermissionAsync();
            Assert.Equal(NotificationPermissionStatus.RequiresAppBundle, perm);

            NotificationResult invalid = await notifications.ShowAsync(new NotificationRequest(string.Empty, "Title", "Body"));
            Assert.Equal(NotificationStatus.InvalidRequest, invalid.Status);

            NotificationResult unbundled = await notifications.ShowAsync(new NotificationRequest("id-1", "Ravia", "Hello"));
            Assert.Equal(NotificationStatus.RequiresAppBundle, unbundled.Status);

            Assert.False(await notifications.CancelAsync("id-1"));
        }
    }

    [Fact]
    public void MacOsSecureStore_OfflineStatusMappingServiceScopingAndUpsertStateMachine()
    {
        // OSStatus -> SecureStoreStatus mapping (never touches live login Keychain in CI).
        Assert.Equal(SecureStoreStatus.Ok, MacOsSecureStore.MapOsStatus(MacOsSecureStore.ErrSecSuccess));
        Assert.Equal(SecureStoreStatus.NotFound, MacOsSecureStore.MapOsStatus(MacOsSecureStore.ErrSecItemNotFound));
        Assert.Equal(SecureStoreStatus.AccessDenied, MacOsSecureStore.MapOsStatus(MacOsSecureStore.ErrSecAuthFailed));
        Assert.Equal(SecureStoreStatus.AccessDenied, MacOsSecureStore.MapOsStatus(MacOsSecureStore.ErrSecUserCanceled));
        Assert.Equal(SecureStoreStatus.AccessDenied, MacOsSecureStore.MapOsStatus(MacOsSecureStore.ErrSecInteractionNotAllowed));
        Assert.Equal(SecureStoreStatus.Error, MacOsSecureStore.MapOsStatus(-50));

        // Service scoping precedence: caller -> configured -> bundleId -> processName -> "ravia-app".
        Assert.Equal("caller.svc", MacOsSecureStore.ResolveEffectiveService("caller.svc", "cfg.svc", "com.app", "proc"));
        Assert.Equal("cfg.svc", MacOsSecureStore.ResolveEffectiveService("", "cfg.svc", "com.app", "proc"));
        Assert.Equal("com.app", MacOsSecureStore.ResolveEffectiveService(null, null, "com.app", "proc"));
        Assert.Equal("proc", MacOsSecureStore.ResolveEffectiveService(null, null, null, "proc"));
        Assert.Equal("ravia-app", MacOsSecureStore.ResolveEffectiveService(null, null, null, null));

        // Upsert state machine: SecItemAdd success skips update; ErrSecDuplicateItem falls through to SecItemUpdate.
        int updateCalls = 0;
        Assert.Equal(
            SecureStoreStatus.Ok,
            MacOsSecureStore.ExecuteUpsertCore(
                tryAdd: () => MacOsSecureStore.ErrSecSuccess,
                tryUpdate: () => { updateCalls++; return MacOsSecureStore.ErrSecSuccess; }));
        Assert.Equal(0, updateCalls);

        Assert.Equal(
            SecureStoreStatus.Ok,
            MacOsSecureStore.ExecuteUpsertCore(
                tryAdd: () => MacOsSecureStore.ErrSecDuplicateItem,
                tryUpdate: () => { updateCalls++; return MacOsSecureStore.ErrSecSuccess; }));
        Assert.Equal(1, updateCalls);

        Assert.Equal(
            SecureStoreStatus.AccessDenied,
            MacOsSecureStore.ExecuteUpsertCore(
                tryAdd: () => MacOsSecureStore.ErrSecDuplicateItem,
                tryUpdate: () => MacOsSecureStore.ErrSecAuthFailed));
    }

    [Fact]
    public void MacOsBridgeHelpers_FiltersAnchorFlipAndMenuModifiers_AreExact()
    {
        // File filter extension normalization (dots, whitespace, duplicates, wildcards).
        string[] exts = MacOsFileDialog.NormalizeExtensions([
            new FileFilter("Images", [".png", " JPG ", "*", "png"]),
            new FileFilter("Docs", ["md", "  "]),
        ]);
        Assert.Equal(["png", "JPG", "md"], exts);
        Assert.Empty(MacOsFileDialog.NormalizeExtensions(null));

        // ShareAnchorRect top-left Ravia -> bottom-left AppKit Y flip.
        ObjCRuntime.CGRect flipped = MacOsShare.ComputeAppKitAnchorRect(new ShareAnchorRect(40f, 100f, 120f, 36f), 800f, 600f);
        Assert.Equal(40.0, flipped.Origin.X, 3);
        Assert.Equal(464.0, flipped.Origin.Y, 3); // 600 - (100 + 36)
        Assert.Equal(120.0, flipped.Size.Width, 3);
        Assert.Equal(36.0, flipped.Size.Height, 3);

        ObjCRuntime.CGRect centered = MacOsShare.ComputeAppKitAnchorRect(default, 800f, 600f);
        Assert.Equal(400.0, centered.Origin.X, 3);
        Assert.Equal(300.0, centered.Origin.Y, 3);

        // MenuModifiers -> NSEventModifierFlags bitmasks.
        ulong allMods = MacOsMenuBuilder.TranslateModifiers(
            MenuModifiers.Shift | MenuModifiers.Control | MenuModifiers.Alt | MenuModifiers.Command);
        Assert.Equal(
            MacOsMenuBuilder.NsEventModifierFlagShift |
            MacOsMenuBuilder.NsEventModifierFlagControl |
            MacOsMenuBuilder.NsEventModifierFlagOption |
            MacOsMenuBuilder.NsEventModifierFlagCommand,
            allMods);
        Assert.Equal(0UL, MacOsMenuBuilder.TranslateModifiers(MenuModifiers.None));
    }

    [Fact]
    public void ObjCBlock_Arm64Abi_ExecutesViaDispatchSyncAndDisposesGcHandleCleanly()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        static unsafe WeakReference InvokeAndReleaseBlock(out int observedCount)
        {
            var state = new BlockProbeState();
            var weak = new WeakReference(state);

            delegate* unmanaged[Cdecl]<nint, void> fn = &ProbeBlockInvoke;
            nint heapBlock = ObjCBlock.CreateHeapBlock((nint)fn, state);
            Assert.NotEqual(0, heapBlock);

            nint queue = DispatchGetGlobalQueue(0, 0);
            Assert.NotEqual(0, queue);
            DispatchSync(queue, heapBlock);

            observedCount = state.InvokeCount;
            ObjCBlock.BlockRelease(heapBlock);
            return weak;
        }

        WeakReference weakState = InvokeAndReleaseBlock(out int count);
        Assert.Equal(1, count);

        // Verify dispose_helper freed the GCHandle so the managed context object is eligible for GC.
        for (int i = 0; i < 4 && weakState.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(weakState.IsAlive);
    }

    private sealed class FakeBridgeHostContext : IBridgeHostContext
    {
        public bool AcceptPost { get; set; }
        public CancellationToken ShutdownToken { get; set; }
        public bool IsMainThread => false;
        public nint ApplicationHandle => 1;
        public nint WindowHandle => 1;
        public nint ViewHandle => 1;
        public string ApplicationTitle => "Test";
        public void GetLogicalContentSize(out float width, out float height) { width = 800f; height = 600f; }
        public void PostMainThreadAction(Action action) => _ = TryPostMainThreadAction(action);
        public bool TryPostMainThreadAction(Action action) => AcceptPost;
        public void RequestClose() { }
    }

    [Fact]
    public async Task MacOsFileDialogAndShare_CancelCleanlyWhenHostRejectsOrShutsDown()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        // Rejected post (host closing) completes immediately as Cancelled without hanging.
        var rejectedCtx = new FakeBridgeHostContext { AcceptPost = false };
        var dialog = new MacOsFileDialog(rejectedCtx);
        var share = new MacOsShare(rejectedCtx);

        Assert.True((await dialog.OpenAsync()).IsCancelled);
        Assert.True((await dialog.SaveAsync()).IsCancelled);
        Assert.Equal(ShareStatus.Cancelled, (await share.ShareAsync(new ShareRequest(Text: "hi"))).Status);

        // Queued action unblocks immediately when ShutdownToken cancels.
        using var cts = new CancellationTokenSource();
        var shutdownCtx = new FakeBridgeHostContext { AcceptPost = true, ShutdownToken = cts.Token };
        var dialog2 = new MacOsFileDialog(shutdownCtx);
        var share2 = new MacOsShare(shutdownCtx);

        ValueTask<FileDialogResult> openTask = dialog2.OpenAsync();
        ValueTask<ShareResult> shareTask = share2.ShareAsync(new ShareRequest(Text: "hi"));
        cts.Cancel();

        Assert.True((await openTask.AsTask().WaitAsync(TimeSpan.FromSeconds(5))).IsCancelled);
        Assert.Equal(ShareStatus.Cancelled, (await shareTask.AsTask().WaitAsync(TimeSpan.FromSeconds(5))).Status);

        // Cancelled + disposed CTS behind ShutdownToken still returns Cancelled gracefully without throwing ObjectDisposedException.
        var disposedCts = new CancellationTokenSource();
        CancellationToken disposedToken = disposedCts.Token;
        disposedCts.Cancel();
        disposedCts.Dispose();
        var disposedCtx = new FakeBridgeHostContext { AcceptPost = true, ShutdownToken = disposedToken };
        Assert.True((await new MacOsFileDialog(disposedCtx).OpenAsync()).IsCancelled);
        Assert.Equal(ShareStatus.Cancelled, (await new MacOsShare(disposedCtx).ShareAsync(new ShareRequest(Text: "hi"))).Status);

        // Uncancelled + disposed CTS with a closing host (AcceptPost = false) also cancels without throwing.
        var disposedUncancelled = new CancellationTokenSource();
        CancellationToken uncancelledDisposedToken = disposedUncancelled.Token;
        disposedUncancelled.Dispose();
        var disposedClosingCtx = new FakeBridgeHostContext { AcceptPost = false, ShutdownToken = uncancelledDisposedToken };
        Assert.True((await new MacOsFileDialog(disposedClosingCtx).OpenAsync()).IsCancelled);
        Assert.Equal(ShareStatus.Cancelled, (await new MacOsShare(disposedClosingCtx).ShareAsync(new ShareRequest(Text: "hi"))).Status);

        // MacOsNotifications in-flight cancellation helper completes cleanly on mid-flight cancel.
        var notifTcs = new TaskCompletionSource<NotificationPermissionStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var notifCts = new CancellationTokenSource();
        Task<NotificationPermissionStatus> notifWait = MacOsNotifications.AwaitWithCancellationAsync(
            notifTcs,
            NotificationPermissionStatus.Denied,
            notifCts.Token);
        notifCts.Cancel();
        Assert.Equal(NotificationPermissionStatus.Denied, await notifWait.WaitAsync(TimeSpan.FromSeconds(5)));

        var okTcs = new TaskCompletionSource<NotificationPermissionStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        okTcs.SetResult(NotificationPermissionStatus.Granted);
        Assert.Equal(
            NotificationPermissionStatus.Granted,
            await MacOsNotifications.AwaitWithCancellationAsync(okTcs, NotificationPermissionStatus.Denied, CancellationToken.None));
    }

    [Fact]
    public async Task MacOsSecureStoreMenuBarTrayAndFactory_OfflineGuardsAndDispatchWorkCleanly()
    {
        // 1. MacOsSecureStore validation & cancellation guards (never invokes live SecItem* in CI).
        var store = new MacOsSecureStore("com.ravia.test");
        Assert.Equal(OperatingSystem.IsMacOS(), store.IsSupported);
        await Assert.ThrowsAsync<ArgumentException>(async () => await store.GetAsync("svc", "  "));
        await Assert.ThrowsAsync<ArgumentException>(async () => await store.SetAsync("svc", "", "val"));
        await Assert.ThrowsAsync<ArgumentNullException>(async () => await store.SetAsync("svc", "acct", null!));
        await Assert.ThrowsAsync<ArgumentException>(async () => await store.RemoveAsync("svc", ""));

        var cancelled = new CancellationToken(canceled: true);
        if (OperatingSystem.IsMacOS())
        {
            Assert.Equal(SecureStoreStatus.AccessDenied, (await store.GetAsync("svc", "acct", cancelled)).Status);
            Assert.Equal(SecureStoreStatus.AccessDenied, await store.SetAsync("svc", "acct", "secret", cancelled));
            Assert.Equal(SecureStoreStatus.AccessDenied, await store.RemoveAsync("svc", "acct", cancelled));
        }

        // 2. MacOsMenuBar & MacOsTrayIcon guards with unsupported (handle == 0) and background-thread context.
        var unsupportedCtx = new ZeroHandleBridgeHostContext();
        using (var tray0 = new MacOsTrayIcon(unsupportedCtx))
        {
            Assert.False(tray0.IsSupported);
            Assert.False(tray0.IsVisible);
            tray0.SetState(new TrayIconState(Title: "R", IsVisible: true));
            tray0.SetMenu([MenuItem.Action("a", "A")]);
            tray0.Hide();
            tray0.Clicked += static () => { };
            tray0.MenuItemInvoked += static _ => { };
        }

        using (var menu0 = new MacOsMenuBar(unsupportedCtx))
        {
            Assert.False(menu0.IsSupported);
            Assert.Throws<ArgumentNullException>(() => menu0.SetMenus(null!));
            menu0.SetMenus([new MenuSection("File", [MenuItem.Action("f.o", "Open")])]);
            menu0.Clear();
            menu0.ItemInvoked += static _ => { };
        }

        // Background-thread context queues actions cleanly without executing AppKit synchronously.
        var bgCtx = new FakeBridgeHostContext { AcceptPost = true };
        using (var trayBg = new MacOsTrayIcon(bgCtx))
        {
            Assert.Equal(OperatingSystem.IsMacOS(), trayBg.IsSupported);
            trayBg.SetState(new TrayIconState(Title: "R", Tooltip: "T", IsVisible: true));
            trayBg.SetMenu([MenuItem.Action("a", "A")]);
            trayBg.Hide();
        }

        using (var menuBg = new MacOsMenuBar(bgCtx))
        {
            Assert.Equal(OperatingSystem.IsMacOS(), menuBg.IsSupported);
            menuBg.SetMenus([new MenuSection("File", [MenuItem.Action("f.o", "Open")])]);
            menuBg.Clear();
        }

        // 3. MacOsBridge.CreateDefault returns lazy container cleanly on any host context.
        IRaviaBridge created = Ravia.Host.MacOsBridge.CreateDefault(unsupportedCtx);
        try
        {
            Assert.NotNull(created);
            Assert.NotNull(created.FileDialog);
            Assert.False(created.FileDialog.IsSupported);
            Assert.True((await created.FileDialog.OpenAsync()).IsCancelled);
            Assert.True((await created.FileDialog.SaveAsync()).IsCancelled);
            Assert.False(created.Share.IsSupported);
            Assert.Equal(ShareStatus.Unavailable, (await created.Share.ShareAsync(new ShareRequest(Text: "x"))).Status);
            Assert.False(created.MenuBar.IsSupported);
            Assert.False(created.TrayIcon.IsSupported);
        }
        finally
        {
            (created as IDisposable)?.Dispose();
        }
    }

    private sealed class ZeroHandleBridgeHostContext : IBridgeHostContext
    {
        public bool IsMainThread => true;
        public nint ApplicationHandle => 0;
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public string ApplicationTitle => "Zero";
        public CancellationToken ShutdownToken => CancellationToken.None;
        public void GetLogicalContentSize(out float width, out float height) { width = 0; height = 0; }
        public void PostMainThreadAction(Action action) { }
        public bool TryPostMainThreadAction(Action action) => false;
        public void RequestClose() { }
    }
}
