using Ravia.Bridge;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests.Bridge;

public sealed class BridgeContractsAndInMemoryTests
{
    private sealed class DisposableClipboardStub : IClipboard, IDisposable
    {
        public int DisposeCount { get; private set; }
        public bool TryReadUtf8(Span<byte> destination, out int bytesWritten) { bytesWritten = 0; return false; }
        public void WriteUtf8(ReadOnlySpan<byte> utf8) { }
        public void Dispose() => DisposeCount++;
    }

    private sealed class MinimalUtf8OnlyClipboard : IClipboard
    {
        private byte[] _data = Array.Empty<byte>();
        public bool TryReadUtf8(Span<byte> destination, out int bytesWritten)
        {
            int n = Math.Min(_data.Length, destination.Length);
            _data.AsSpan(0, n).CopyTo(destination);
            bytesWritten = n;
            return n > 0;
        }

        public void WriteUtf8(ReadOnlySpan<byte> utf8) => _data = utf8.ToArray();
    }

    private sealed class BridgeTestComponent : RaviaComponent
    {
        public IRaviaBridge ExposedBridge => Bridge;
        public List<Exception> UnhandledExceptions { get; } = new();

        public void TriggerAsync(Func<Task> work) => RunAsync(work);

        protected override void OnUnhandledAsyncException(Exception exception) =>
            UnhandledExceptions.Add(exception);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.Box(Style.Default, selfId.Value, 1);
        }
    }

    [Fact]
    public void Bridge_LazyFactory_NeverInstantiatesUnusedCapabilities()
    {
        int clipCalls = 0;
        int fileCalls = 0;
        int secCalls = 0;
        int shareCalls = 0;
        int notifCalls = 0;
        int menuCalls = 0;
        int trayCalls = 0;

        DisposableClipboardStub? clipInstance = null;
        InMemoryTrayIcon? trayInstance = null;

        var bridge = new RaviaBridgeServices(
            clipboardFactory: () => { clipCalls++; clipInstance = new DisposableClipboardStub(); return clipInstance; },
            fileDialogFactory: () => { fileCalls++; return new InMemoryFileDialog(); },
            secureStoreFactory: () => { secCalls++; return new InMemorySecureStore(); },
            shareFactory: () => { shareCalls++; return new InMemoryShare(); },
            notificationsFactory: () => { notifCalls++; return new InMemoryNotifications(); },
            menuBarFactory: () => { menuCalls++; return new InMemoryMenuBar(); },
            trayIconFactory: () => { trayCalls++; trayInstance = new InMemoryTrayIcon(); return trayInstance; });

        // Constructing the container invokes zero factories.
        Assert.Equal(0, clipCalls + fileCalls + secCalls + shareCalls + notifCalls + menuCalls + trayCalls);

        // Accessing only Clipboard and TrayIcon instantiates only those two, once each.
        IClipboard c1 = bridge.Clipboard;
        IClipboard c2 = bridge.Clipboard;
        Assert.Same(c1, c2);
        ITrayIcon t1 = bridge.TrayIcon;
        ITrayIcon t2 = bridge.TrayIcon;
        Assert.Same(t1, t2);

        Assert.Equal(1, clipCalls);
        Assert.Equal(1, trayCalls);
        Assert.Equal(0, fileCalls);
        Assert.Equal(0, secCalls);
        Assert.Equal(0, shareCalls);
        Assert.Equal(0, notifCalls);
        Assert.Equal(0, menuCalls);

        // ComponentHost unifies Host.Clipboard -> Host.Bridge.Clipboard.
        var host = new ComponentHost();
        var comp = new BridgeTestComponent();
        _ = host.MountRoot(comp);
        host.AttachBridge(bridge);
        Assert.Same(bridge, comp.ExposedBridge);
        Assert.Same(c1, host.Clipboard);

        // Disposing disposes instantiated services only, without invoking unused factories.
        bridge.Dispose();
        bridge.Dispose(); // idempotent
        Assert.Equal(1, clipInstance!.DisposeCount);
        Assert.True(trayInstance!.IsDisposed);
        Assert.Equal(0, fileCalls + secCalls + shareCalls + notifCalls + menuCalls);

        // Post-dispose accesses fall back cleanly to unsupported singletons.
        Assert.Same(NullClipboard.Instance, bridge.Clipboard);
        Assert.Same(UnsupportedFileDialog.Instance, bridge.FileDialog);
    }

    [Fact]
    public async Task Bridge_InMemoryAndUnsupported_RoundTripAllSevenCapabilities()
    {
        // 1. Default interface methods on minimal UTF-8 IClipboard.
        IClipboard minimal = new MinimalUtf8OnlyClipboard();
        Assert.Null(minimal.GetText());
        minimal.SetText("hello-utf8");
        Assert.Equal("hello-utf8", minimal.GetText());
        Assert.True(minimal.Clear());
        Assert.Null(minimal.GetText());
        minimal.SetText(string.Empty);
        Assert.Null(minimal.GetText());

        // 2. Full InMemoryRaviaBridge round-trip across all 7 interfaces.
        using var mem = new InMemoryRaviaBridge();
        IRaviaBridge bridge = mem;

        // Clipboard (including multi-byte UTF-8 boundary clamping).
        mem.Clipboard.SetText("héllo");
        Assert.Equal("héllo", mem.Clipboard.Text);
        Assert.Equal("héllo", bridge.Clipboard.GetText());
        Span<byte> small = stackalloc byte[2]; // 'h'(1) + first byte of 'é'(2) -> must clamp to 1 byte 'h'
        Assert.True(bridge.Clipboard.TryReadUtf8(small, out int written));
        Assert.Equal(1, written);
        Assert.Equal((byte)'h', small[0]);
        Assert.True(bridge.Clipboard.Clear());
        Assert.False(bridge.Clipboard.TryReadUtf8(small, out _));

        // FileDialog
        Assert.True(bridge.FileDialog.IsSupported);
        mem.FileDialog.EnqueueOpenResult(FileDialogResult.Selected("/tmp/a.txt", "/tmp/b.txt"));
        FileDialogResult opened = await bridge.FileDialog.OpenAsync(OpenFileDialogOptions.Default);
        Assert.False(opened.IsCancelled);
        Assert.Equal("/tmp/a.txt", opened.FirstPath);
        Assert.Equal(2, opened.Paths.Length);
        Assert.True((await bridge.FileDialog.OpenAsync()).IsCancelled);
        Assert.True((await bridge.FileDialog.OpenAsync(cancellationToken: new CancellationToken(true))).IsCancelled);

        mem.FileDialog.EnqueueSaveResult(FileDialogResult.Selected("/tmp/out.txt"));
        FileDialogResult saved = await bridge.FileDialog.SaveAsync(new SaveFileDialogOptions(Title: "Save", DefaultFileName: "out.txt"));
        Assert.Equal("/tmp/out.txt", saved.FirstPath);
        Assert.True((await bridge.FileDialog.SaveAsync()).IsCancelled);
        Assert.True(FileDialogResult.Selected().IsCancelled);

        // SecureStore
        Assert.True(bridge.SecureStore.IsSupported);
        Assert.Equal(SecureStoreStatus.NotFound, (await bridge.SecureStore.GetAsync("svc", "acct")).Status);
        Assert.Equal(SecureStoreStatus.Ok, await bridge.SecureStore.SetAsync("svc", "acct", "s3cr3t"));
        SecureStoreResult got = await bridge.SecureStore.GetAsync("svc", "acct");
        Assert.True(got.IsSuccess);
        Assert.Equal("s3cr3t", got.Value);
        Assert.Equal(1, mem.SecureStore.Count);
        Assert.Equal(SecureStoreStatus.Ok, await bridge.SecureStore.RemoveAsync("svc", "acct"));
        Assert.Equal(SecureStoreStatus.NotFound, await bridge.SecureStore.RemoveAsync("svc", "acct"));
        Assert.Equal(SecureStoreStatus.AccessDenied, (await bridge.SecureStore.GetAsync("svc", "acct", new CancellationToken(true))).Status);
        Assert.Equal(SecureStoreStatus.AccessDenied, await bridge.SecureStore.SetAsync("svc", "acct", "x", new CancellationToken(true)));
        Assert.Equal(SecureStoreStatus.AccessDenied, await bridge.SecureStore.RemoveAsync("svc", "acct", new CancellationToken(true)));

        // Share
        Assert.True(bridge.Share.IsSupported);
        Assert.Equal(ShareStatus.InvalidRequest, (await bridge.Share.ShareAsync(new ShareRequest())).Status);
        Assert.Equal(ShareStatus.InvalidRequest, (await bridge.Share.ShareAsync(new ShareRequest(Url: new Uri("/relative/path", UriKind.Relative)))).Status);
        Assert.Equal(ShareStatus.Cancelled, (await bridge.Share.ShareAsync(new ShareRequest(Text: "hi"), new CancellationToken(true))).Status);
        var anchor = new ShareAnchorRect(10f, 20f, 100f, 30f);
        Assert.True(anchor.IsValid);
        Assert.False(default(ShareAnchorRect).IsValid);
        ShareResult shared = await bridge.Share.ShareAsync(new ShareRequest(Text: "hi", Url: new Uri("https://ravia-ui.dev"), Anchor: anchor));
        Assert.Equal(ShareStatus.Presented, shared.Status);
        Assert.Single(mem.Share.History);

        // Notifications
        Assert.True(bridge.Notifications.IsSupported);
        Assert.Equal(NotificationPermissionStatus.Granted, await bridge.Notifications.RequestPermissionAsync());
        Assert.Equal(NotificationStatus.InvalidRequest, (await bridge.Notifications.ShowAsync(new NotificationRequest("", "Title", "Body"))).Status);
        Assert.Equal(NotificationStatus.Delivered, (await bridge.Notifications.ShowAsync(new NotificationRequest("n1", "Hello", "World"))).Status);
        Assert.Single(mem.Notifications.Delivered);
        Assert.True(await bridge.Notifications.CancelAsync("n1"));
        Assert.False(await bridge.Notifications.CancelAsync("n1"));
        mem.Notifications.PermissionStatus = NotificationPermissionStatus.RequiresAppBundle;
        Assert.Equal(NotificationStatus.RequiresAppBundle, (await bridge.Notifications.ShowAsync(new NotificationRequest("n2", "T", "B"))).Status);
        mem.Notifications.PermissionStatus = NotificationPermissionStatus.Denied;
        Assert.Equal(NotificationStatus.PermissionDenied, (await bridge.Notifications.ShowAsync(new NotificationRequest("n3", "T", "B"))).Status);

        // MenuBar
        Assert.True(bridge.MenuBar.IsSupported);
        int openCount = 0;
        string? lastMenuId = null;
        bridge.MenuBar.ItemInvoked += id => lastMenuId = id;
        bridge.MenuBar.SetMenus([
            new MenuSection("File", [
                MenuItem.Action("file.open", "Open", () => openCount++, new MenuKeyEquivalent("o")),
                MenuItem.Separator(),
                MenuItem.Submenu("Recent",
                    MenuItem.Action("file.recent.1", "Doc 1", isChecked: true),
                    MenuItem.Action("file.disabled", "Disabled", isEnabled: false)),
            ]),
        ]);
        Assert.True(mem.MenuBar.InvokeItem("file.open"));
        Assert.Equal(1, openCount);
        Assert.Equal("file.open", lastMenuId);
        Assert.True(mem.MenuBar.InvokeItem("file.recent.1"));
        Assert.Equal("file.recent.1", lastMenuId);
        Assert.False(mem.MenuBar.InvokeItem("file.disabled"));
        Assert.False(mem.MenuBar.InvokeItem("missing"));
        bridge.MenuBar.Clear();
        Assert.Empty(mem.MenuBar.Sections);

        // TrayIcon
        Assert.True(bridge.TrayIcon.IsSupported);
        int trayClicks = 0;
        string? lastTrayMenu = null;
        bridge.TrayIcon.Clicked += () => trayClicks++;
        bridge.TrayIcon.MenuItemInvoked += id => lastTrayMenu = id;
        bridge.TrayIcon.SetState(new TrayIconState(Title: "Ravia", Tooltip: "Tip", IsVisible: true));
        Assert.True(bridge.TrayIcon.IsVisible);
        mem.TrayIcon.SimulateClick();
        Assert.Equal(1, trayClicks);
        bridge.TrayIcon.SetMenu([MenuItem.Action("tray.ping", "Ping")]);
        mem.TrayIcon.SimulateClick(); // suppressed while menu is attached
        Assert.Equal(1, trayClicks);
        Assert.True(mem.TrayIcon.SimulateMenuItem("tray.ping"));
        Assert.Equal("tray.ping", lastTrayMenu);
        bridge.TrayIcon.Hide();
        Assert.False(bridge.TrayIcon.IsVisible);

        // Haptics
        Assert.True(bridge.Haptics.IsSupported);
        Assert.True(bridge.Haptics.Trigger(HapticFeedbackKind.Selection));
        Assert.True(bridge.Haptics.Trigger(HapticFeedbackKind.Success));
        Assert.Equal(2, mem.Haptics.TriggerCount);
        Assert.Equal(HapticFeedbackKind.Success, mem.Haptics.LastTriggered);
        Span<HapticFeedbackKind> recentHaptics = stackalloc HapticFeedbackKind[4];
        Assert.Equal(2, mem.Haptics.CopyRecent(recentHaptics));
        Assert.Equal(HapticFeedbackKind.Selection, recentHaptics[0]);
        Assert.Equal(HapticFeedbackKind.Success, recentHaptics[1]);
        mem.Haptics.IsSupported = false;
        Assert.False(bridge.Haptics.Trigger(HapticFeedbackKind.Error));
        mem.Haptics.IsSupported = true;
        mem.Haptics.Reset();
        Assert.Equal(0, mem.Haptics.TriggerCount);
        Assert.Null(mem.Haptics.LastTriggered);

        // 3. Unsupported singletons via RaviaBridgeServices.Empty
        IRaviaBridge empty = RaviaBridgeServices.Empty;
        Assert.False(empty.Haptics.IsSupported);
        Assert.False(empty.Haptics.Trigger(HapticFeedbackKind.ImpactMedium));
        Assert.Null(empty.Clipboard.GetText());
        Assert.False(empty.Clipboard.Clear());
        Assert.False(empty.FileDialog.IsSupported);
        Assert.True((await empty.FileDialog.OpenAsync()).IsCancelled);
        Assert.True((await empty.FileDialog.SaveAsync()).IsCancelled);
        Assert.False(empty.SecureStore.IsSupported);
        Assert.Equal(SecureStoreStatus.Unavailable, (await empty.SecureStore.GetAsync("s", "a")).Status);
        Assert.Equal(SecureStoreStatus.Unavailable, await empty.SecureStore.SetAsync("s", "a", "v"));
        Assert.Equal(SecureStoreStatus.Unavailable, await empty.SecureStore.RemoveAsync("s", "a"));
        Assert.False(empty.Share.IsSupported);
        Assert.Equal(ShareStatus.Unavailable, (await empty.Share.ShareAsync(new ShareRequest(Text: "x"))).Status);
        Assert.False(empty.Notifications.IsSupported);
        Assert.Equal(NotificationPermissionStatus.Unavailable, await empty.Notifications.RequestPermissionAsync());
        Assert.Equal(NotificationStatus.Unavailable, (await empty.Notifications.ShowAsync(new NotificationRequest("id", "t", "b"))).Status);
        Assert.False(await empty.Notifications.CancelAsync("id"));
        Assert.False(empty.MenuBar.IsSupported);
        empty.MenuBar.SetMenus([]);
        empty.MenuBar.Clear();
        Assert.False(empty.TrayIcon.IsSupported);
        Assert.False(empty.TrayIcon.IsVisible);
        empty.TrayIcon.SetState(new TrayIconState(Title: "noop"));
        empty.TrayIcon.SetMenu(null);
        empty.TrayIcon.Hide();
        empty.TrayIcon.Dispose();
        Action noopClick = static () => { };
        Action<string> noopItem = static _ => { };
        empty.MenuBar.ItemInvoked += noopItem;
        empty.MenuBar.ItemInvoked -= noopItem;
        empty.TrayIcon.Clicked += noopClick;
        empty.TrayIcon.Clicked -= noopClick;
        empty.TrayIcon.MenuItemInvoked += noopItem;
        empty.TrayIcon.MenuItemInvoked -= noopItem;

        // 4. Exercise remaining bridge DTO defaults & IRaviaScene default interface methods.
        var openOpts = new OpenFileDialogOptions("Open", "/tmp", [new FileFilter("Text", ["txt"])], AllowMultiple: true, CanChooseDirectories: true, CanChooseFiles: false);
        Assert.Equal("Open", openOpts.Title);
        Assert.True(openOpts.CanChooseDirectories);
        var saveOpts = new SaveFileDialogOptions("Save", "/tmp", "out.txt", [new FileFilter("Text", ["txt"])]);
        Assert.Equal("out.txt", saveOpts.DefaultFileName);
        var trayState = new TrayIconState("T", "Tip", new byte[] { 1, 2 }, IsTemplateImage: false, IsVisible: true);
        Assert.Equal(2, trayState.IconPngBytes.Length);
        var notifReq = new NotificationRequest("id", "Title", "Body", Subtitle: "Sub", PlaySound: false);
        Assert.Equal("Sub", notifReq.Subtitle);

        IRaviaScene minimalScene = new MinimalDefaultScene();
        using var arena = new FrameArena();
        SceneInvalidation inv = default;
        Assert.False(minimalScene.HasPendingUpdates);
        Assert.False(minimalScene.HasActiveAnimations);
        Assert.Equal(0, minimalScene.PendingImageDecodeCount);
        Assert.False(minimalScene.NeedsInitialLayoutSettle(arena));
        Assert.False(minimalScene.OnKeyDown(KeyCode.A, KeyModifiers.None, ref inv, arena));
        Assert.False(minimalScene.OnTextInput("a"u8, arena, ref inv));
        Assert.Equal(default, minimalScene.GetImeFocusState());
        Assert.False(minimalScene.TryGetImeCaretRect(out _, out _, out _, out _));
        Assert.False(minimalScene.TryGetImeSelectionUtf16(out _, out _));
        Assert.False(minimalScene.TryGetImeMarkedRangeUtf16(out _, out _));
        Assert.False(minimalScene.TryCopyImeSubstringUtf8(0, 1, Span<byte>.Empty, out _, out _, out _));
        Assert.False(minimalScene.OnImeSetMarkedText("a"u8, 0, 0, -1, 0, ref inv));
        Assert.False(minimalScene.OnImeCommitText("a"u8, -1, 0, ref inv));
        Assert.False(minimalScene.OnImeUnmarkText(ref inv));
        minimalScene.SetDiscardImeHandler(null);
        minimalScene.AttachPlatformServices(null, null, null);
        minimalScene.AttachBridge(null);
        Assert.Equal(1, minimalScene.BuildAccessibilityTree(arena, 1u).Count);
        minimalScene.GetFocusedAccessibilityTarget(out uint fComp, out uint fKey);
        Assert.Equal(0u, fComp);
        Assert.Equal(0u, fKey);
        Assert.False(minimalScene.OnAccessibilityPress(1u, 1u, 1, arena, ref inv));
        Assert.False(minimalScene.OnAccessibilityFocus(1u, 1u, arena, ref inv));
        Assert.False(minimalScene.OnAccessibilitySetValue(1u, 1u, "x", arena, ref inv));
        Assert.False(minimalScene.OnAccessibilitySetSelectedTextRange(1u, 1u, 0, 1, arena, ref inv));
        Assert.False(minimalScene.OnPointerEvent(default, arena, ref inv));
        minimalScene.OnWindowResignKey(ref inv);
        Assert.False(minimalScene.TickAnimations(0.016f, ref inv));
        minimalScene.OnAfterRender(arena);
        minimalScene.AttachWakeup(null);
        minimalScene.DetachWakeup();
    }

    private sealed class MinimalDefaultScene : IRaviaScene
    {
        public ThemePalette InitialPalette => ThemePalettes.Dark;
        public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation) => false;
        public void Render(ref FrameBuilder b, ViewportMetrics viewport) { }
    }

    [Fact]
    public async Task RaviaUiSynchronizationContext_And_RunAsync_MarshalContinuationsAndCaptureExceptions()
    {
        var queued = new Queue<Action>();
        int uiThreadId = Environment.CurrentManagedThreadId;
        var syncCtx = new RaviaUiSynchronizationContext(
            postToUiThread: action => { lock (queued) { queued.Enqueue(action); } },
            isUiThread: () => Environment.CurrentManagedThreadId == uiThreadId);

        Assert.Same(syncCtx, syncCtx.CreateCopy());

        // Synchronous Send on UI thread executes inline.
        int sendVal = 0;
        syncCtx.Send(static s => ((int[])s!)[0] = 42, new[] { 0 });
        syncCtx.Send(_ => sendVal = 99, null);
        Assert.Equal(99, sendVal);

        // Cross-thread Send marshals and rethrows exceptions faithfully.
        Task bgSend = Task.Run(() =>
        {
            Assert.Throws<InvalidOperationException>(() =>
                syncCtx.Send(_ => throw new InvalidOperationException("ui-boom"), null));
        });

        while (!bgSend.IsCompleted)
        {
            Action? next = null;
            lock (queued)
            {
                if (queued.Count > 0)
                {
                    next = queued.Dequeue();
                }
            }

            next?.Invoke();
            await Task.Delay(2);
        }

        await bgSend;

        // RaviaComponent.RunAsync routes unhandled exceptions to OnUnhandledAsyncException and swallows OperationCanceledException.
        var comp = new BridgeTestComponent();
        SynchronizationContext? prev = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(syncCtx);
        try
        {
            comp.TriggerAsync(async () =>
            {
                await Task.Yield();
                throw new OperationCanceledException();
            });
            comp.TriggerAsync(async () =>
            {
                await Task.Yield();
                throw new ArgumentException("bad-arg");
            });

            // Pump queued continuations on the UI thread.
            for (int spin = 0; spin < 50 && comp.UnhandledExceptions.Count == 0; spin++)
            {
                Action? next = null;
                lock (queued)
                {
                    if (queued.Count > 0)
                    {
                        next = queued.Dequeue();
                    }
                }

                if (next is not null)
                {
                    next();
                }
                else
                {
                    await Task.Delay(5);
                }
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(prev);
        }

        Assert.Single(comp.UnhandledExceptions);
        Assert.IsType<ArgumentException>(comp.UnhandledExceptions[0]);
    }

    [Fact]
    public async Task RaviaUiSynchronizationContext_Send_ThrowsObjectDisposedOnShutdownOrRejectedPost()
    {
        // 1. Rejected post (host already closed) fails immediately instead of deadlocking.
        var rejectedCtx = new RaviaUiSynchronizationContext(
            tryPostToUiThread: _ => false,
            isUiThread: () => false,
            shutdownToken: CancellationToken.None);
        Assert.Throws<ObjectDisposedException>(() => rejectedCtx.Send(_ => { }, null));

        // 2. Shutdown token cancelling while a background thread is blocked in Send unblocks cleanly.
        using var cts = new CancellationTokenSource();
        var queued = new Queue<Action>();
        var shutdownCtx = new RaviaUiSynchronizationContext(
            tryPostToUiThread: a => { lock (queued) { queued.Enqueue(a); } return true; },
            isUiThread: () => false,
            shutdownToken: cts.Token);

        Task sendTask = Task.Run(() =>
            Assert.Throws<ObjectDisposedException>(() => shutdownCtx.Send(_ => { }, null)));

        // Wait until the action is enqueued, then trigger shutdown without draining.
        for (int i = 0; i < 100; i++)
        {
            lock (queued)
            {
                if (queued.Count > 0)
                {
                    break;
                }
            }

            await Task.Delay(2);
        }

        cts.Cancel();
        await sendTask.WaitAsync(TimeSpan.FromSeconds(5));

        // 3. UI callback triggering shutdown mid-Send must NOT throw on the UI thread after Send exits early.
        using var cts2 = new CancellationTokenSource();
        using var callbackProceed = new ManualResetEventSlim(false);
        var uiActionPosted = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
        var racedCtx = new RaviaUiSynchronizationContext(
            tryPostToUiThread: a => { uiActionPosted.TrySetResult(a); return true; },
            isUiThread: () => false,
            shutdownToken: cts2.Token);

        Task racedSend = Task.Run(() =>
            Assert.Throws<ObjectDisposedException>(() => racedCtx.Send(_ =>
            {
                cts2.Cancel();
                callbackProceed.Wait(TimeSpan.FromSeconds(5));
            }, null)));

        Action postedAction = await uiActionPosted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Run the UI callback concurrently so Send exits on cancellation before callback reaches finally.
        Task uiTask = Task.Run(postedAction);
        await racedSend.WaitAsync(TimeSpan.FromSeconds(5));
        callbackProceed.Set();
        await uiTask.WaitAsync(TimeSpan.FromSeconds(5)); // Must NOT throw ObjectDisposedException from finally!
    }
}
