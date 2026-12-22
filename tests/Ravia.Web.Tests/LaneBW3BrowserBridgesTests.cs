using Ravia.Bridge;
using Ravia.Navigation;
using Ravia.Web.Bridges;
using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneBW3BrowserBridgesTests
{
    private sealed class TestGuardComponent : RaviaComponent, ICanDeactivate
    {
        public bool IsDirty { get; set; }

        public bool CanDeactivateNow => !IsDirty;

        public ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default)
        {
            _ = reason;
            _ = cancellationToken;
            return ValueTask.FromResult(CanDeactivateNow);
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.Text(Style.Default, "Guard"u8, selfId.Value, 1u);
        }
    }

    [Fact]
    public async Task WebBridges_BfcacheBeforeUnload_History_Broadcast_Push_CoreBridges()
    {
        var interop = new InMemoryBrowserInteropBridge
        {
            PickerResult = ["invoice.pdf", "receipt.png"],
        };
        using var services = new RaviaBridgeServices();
        services.RegisterBrowserBridges(interop, broadcastChannelName: "ravia-test-sync");

        // 1. BeforeUnloadGuardBridge: bfcache-safe (detached while clean, attached ONLY while dirty),
        //    evaluating BOTH NavigationController and standalone ICanDeactivate root!
        Assert.True(services.TryGetService<BeforeUnloadGuardBridge>(out BeforeUnloadGuardBridge? guard));
        Assert.NotNull(guard);
        Assert.False(interop.IsBeforeUnloadAttached);
        Assert.Equal(0, interop.BeforeUnloadAttachCount);

        var rootGuard = new TestGuardComponent { IsDirty = false };
        var registry = new RouteRegistry();
        registry.Map("/", static _ => new TestGuardComponent());
        using var nav = new NavigationController(registry, "/");

        // Clean state -> stays detached (bfcache intact).
        Assert.False(guard.Sync(nav, rootGuard));
        Assert.False(interop.IsBeforeUnloadAttached);
        Assert.Equal(0, interop.BeforeUnloadAttachCount);

        // Dirty standalone root -> attaches once; repeated syncs do NOT re-attach.
        rootGuard.IsDirty = true;
        Assert.True(guard.Sync(nav, rootGuard));
        Assert.True(guard.Sync(nav, rootGuard));
        Assert.True(interop.IsBeforeUnloadAttached);
        Assert.Equal(1, interop.BeforeUnloadAttachCount);

        // Guarded popstate restores history index cleanly without re-entry loop!
        Assert.True(services.TryGetService<BrowserHistoryBridge>(out BrowserHistoryBridge? history));
        Assert.NotNull(history);
        history.PushState("/editor");
        Assert.Equal("/editor", history.CurrentUrl);
        Assert.Equal(1, history.CurrentIndex);

        int locationEvents = 0;
        history.LocationChanged += _ => locationEvents++;

        // Attempting browser Back while dirty suppresses navigation and restores index via HistoryGo(+1).
        Assert.False(history.HandlePopState("/", targetIndex: 0));
        Assert.Equal(1, interop.HistoryGoCount);
        Assert.Equal(0, locationEvents);
        // Synthetic restoring popstate is swallowed with zero extra HistoryGo calls (loop-safe!).
        Assert.False(history.HandlePopState("/editor", targetIndex: 1));
        Assert.Equal(1, interop.HistoryGoCount);

        // Clean standalone root, then test NavigationController guard.
        rootGuard.IsDirty = false;
        Assert.False(guard.Sync(nav, rootGuard));
        Assert.False(interop.IsBeforeUnloadAttached);
        Assert.Equal(1, interop.BeforeUnloadDetachCount);

        var navLeaveGuard = new TestGuardComponent { IsDirty = true };
        nav.RegisterLeaveGuard(navLeaveGuard);
        Assert.True(guard.Sync(nav, rootGuard));
        Assert.True(interop.IsBeforeUnloadAttached);

        navLeaveGuard.IsDirty = false;
        Assert.False(guard.Sync(nav, rootGuard));
        Assert.False(interop.IsBeforeUnloadAttached);

        // Clean popstate now succeeds and URL scrubbing via ReplaceState works.
        Assert.True(history.HandlePopState("/", targetIndex: 0));
        Assert.Equal(1, locationEvents);
        history.ReplaceState("/clean-url");
        Assert.Equal("/clean-url", history.CurrentUrl);

        // 2. BroadcastChannel
        Assert.True(services.TryGetService<IBroadcastChannel>(out IBroadcastChannel? bc));
        Assert.NotNull(bc);
        string? received = null;
        bc.MessageReceived += msg => received = msg;
        bc.PostMessage("hello-tabs");
        Assert.Single(interop.BroadcastMessages);
        Assert.Equal(("ravia-test-sync", "hello-tabs"), interop.BroadcastMessages[0]);
        ((BrowserBroadcastChannel)bc).ReceiveFromPeer("from-tab-2");
        Assert.Equal("from-tab-2", received);

        // 3. IWebPushService (VAPID)
        Assert.True(services.TryGetService<IWebPushService>(out IWebPushService? push));
        Assert.NotNull(push);
        Assert.True(push.IsSupported);
        WebPushSubscriptionResult sub = await push.SubscribeAsync("BEl62iUYgUivxIkv69yViEuiBIa-Ib9-SkvMeAtA3LFgDzkrxZJjSgSnfckjBJuBkr3qBUYIHBQFLXYp5Nksh8U");
        Assert.True(sub.Succeeded);
        Assert.False(string.IsNullOrEmpty(sub.Endpoint));
        Assert.False(string.IsNullOrEmpty(sub.P256dh));
        Assert.False(string.IsNullOrEmpty(sub.Auth));
        Assert.True(await push.UnsubscribeAsync());

        // 4. IBrowserFileDownload
        Assert.True(services.TryGetService<IBrowserFileDownload>(out IBrowserFileDownload? download));
        Assert.NotNull(download);
        Assert.True(await download.DownloadAsync("report.txt", "Ravia"u8.ToArray(), "text/plain"));
        Assert.Single(interop.Downloads);
        Assert.Equal("report.txt", interop.Downloads[0].FileName);

        // 5. Core Ravia.Bridge interfaces (Print, Clipboard, Preferences, Connectivity, Launcher, Share, FileDialog, Biometrics WebAuthn)
        Assert.True(services.TryGetService<IPrintService>(out IPrintService? print));
        PrintResult printRes = await print!.PrintAsync(new PrintRequest("Receipt", PrintDocumentKind.PlainText, TextContent: "Total $42"));
        Assert.Equal(PrintStatus.Completed, printRes.Status);
        Assert.Contains("Receipt", interop.PrintedJobs);

        Assert.True(services.TryGetService<IClipboard>(out IClipboard? clipboard));
        clipboard!.SetText("Ravia Clipboard");
        Assert.Equal("Ravia Clipboard", clipboard.GetText());
        Span<byte> clipBuf = stackalloc byte[64];
        Assert.True(clipboard.TryReadUtf8(clipBuf, out int clipBytes));
        Assert.Equal("Ravia Clipboard", System.Text.Encoding.UTF8.GetString(clipBuf.Slice(0, clipBytes)));

        Assert.True(services.TryGetService<IPreferences>(out IPreferences? prefs));
        prefs!.SetString("theme", "dark");
        prefs.SetInt("zoom", 12);
        prefs.SetBool("compact", true);
        prefs.SetDouble("ratio", 1.5);
        Assert.True(prefs.ContainsKey("theme"));
        Assert.Equal("dark", prefs.GetString("theme"));
        Assert.Equal(12, prefs.GetInt("zoom"));
        Assert.True(prefs.GetBool("compact"));
        Assert.Equal(1.5, prefs.GetDouble("ratio"), 3);
        prefs.Remove("theme");
        Assert.False(prefs.ContainsKey("theme"));
        prefs.Clear();
        Assert.Equal(0, prefs.GetInt("zoom"));

        Assert.True(services.TryGetService<IConnectivity>(out IConnectivity? conn));
        Assert.True(conn!.CurrentState.HasInternet);
        ConnectivityState? observedConn = null;
        conn.ConnectivityChanged += s => observedConn = s;
        ((BrowserConnectivity)conn).NotifyOnlineChanged(false);
        Assert.False(conn.CurrentState.IsConnected);
        Assert.Equal(ConnectivityState.Offline, observedConn);

        Assert.True(services.TryGetService<ILauncher>(out ILauncher? launcher));
        Assert.True(await launcher!.CanOpenAsync(new Uri("https://ravia.dev")));
        LauncherResult launchRes = await launcher.OpenAsync(new Uri("https://ravia.dev"));
        Assert.True(launchRes.IsOpened);

        Assert.True(services.TryGetService<IShare>(out IShare? share));
        ShareResult shareRes = await share!.ShareAsync(new ShareRequest(Text: "Check Ravia UI"));
        Assert.Equal(ShareStatus.Presented, shareRes.Status);

        Assert.True(services.TryGetService<IFileDialog>(out IFileDialog? dialog));
        FileDialogResult openRes = await dialog!.OpenAsync(new OpenFileDialogOptions(AllowMultiple: true));
        Assert.False(openRes.IsCancelled);
        Assert.Equal(2, openRes.Paths.Length);

        Assert.True(services.TryGetService<IBiometrics>(out IBiometrics? bio));
        BiometricCapability cap = await bio!.GetCapabilityAsync();
        Assert.True(cap.IsAvailable);
        BiometricAuthResult authRes = await bio.AuthenticateAsync(new BiometricAuthRequest("Confirm sign-in"));
        Assert.True(authRes.IsSucceeded);
    }
}
