using System.Text;
using Ravia.Bridge;
using Ravia.PushNotifications;
using Xunit;

namespace Ravia.Tests;

/// <summary>Lane D Wave 3b — Must-Fail #2: Ravia.PushNotifications core lifecycle, payload parser, cold-start dedup, and AppleHostHooksCoordinator.</summary>
public sealed class LaneDW3bPushTests
{
    [Fact]
    public void TopicValidator_AndTokenFormatter_ValidateAndRedactCorrectly()
    {
        Assert.True(PushTopicValidator.IsValid("releases"));
        Assert.True(PushTopicValidator.IsValid("news_2026-v1.0~%"));
        Assert.False(PushTopicValidator.IsValid(null));
        Assert.False(PushTopicValidator.IsValid(string.Empty));
        Assert.False(PushTopicValidator.IsValid("bad topic"));
        Assert.False(PushTopicValidator.IsValid("/topics/news"));
        Assert.False(PushTopicValidator.IsValid(new string('a', PushTopicValidator.MaxTopicLength + 1)));
        Assert.False(PushTopicValidator.TryValidate("bad/topic", out string? err));
        Assert.NotNull(err);

        byte[] rawToken = [0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x23, 0x45, 0x67];
        string hex = PushTokenFormatter.ToLowerHex(rawToken);
        Assert.Equal("deadbeef01234567", hex);
        Assert.Equal("deadbe…4567", PushTokenFormatter.FormatRedactedToken(hex));
        Assert.Equal("(none)", PushTokenFormatter.FormatRedactedToken(null));
        Assert.Equal("****", PushTokenFormatter.FormatRedactedToken("short"));
    }

    [Fact]
    public void PayloadParser_ParsesApnsAndFcmAndSceneEnvelopes_AndRejectsMalformedOrOversized()
    {
        const string apnsJson = """
            {
              "identifier": "apns-id-1",
              "actionIdentifier": "com.apple.UNNotificationDefaultActionIdentifier",
              "userInfo": {
                "aps": {
                  "alert": { "title": "Order Shipped", "subtitle": "Express", "body": "Arrives tomorrow" },
                  "badge": 3,
                  "sound": "default",
                  "category": "ORDERS"
                },
                "route": "/orders/42"
              }
            }
            """;

        Assert.True(PushPayloadParser.TryParseTap(apnsJson, isColdStart: true, out PushNotificationTap tap, out string? err));
        Assert.Null(err);
        Assert.True(tap.IsColdStart);
        Assert.Equal("com.apple.UNNotificationDefaultActionIdentifier", tap.ActionIdentifier);
        Assert.Equal("apns-id-1", tap.Message.MessageId);
        Assert.Equal("Order Shipped", tap.Message.Title);
        Assert.Equal("Express", tap.Message.Subtitle);
        Assert.Equal("Arrives tomorrow", tap.Message.Body);
        Assert.Equal(3, tap.Message.Badge);
        Assert.Equal("default", tap.Message.Sound);
        Assert.Equal("ORDERS", tap.Message.Category);
        Assert.False(tap.Message.IsSilent);
        Assert.Equal("/orders/42", tap.Message.Data["route"]);

        // Silent APNs push
        const string silentApns = """{"aps":{"content-available":1},"sync":"delta"}""";
        Assert.True(PushPayloadParser.TryParse(silentApns, out PushNotificationMessage silent, out _));
        Assert.True(silent.IsSilent);
        Assert.Equal("delta", silent.Data["sync"]);

        // FCM notification + data envelope
        const string fcmJson = """
            {
              "messageId": "fcm-msg-99",
              "notification": { "title": "Price Drop", "body": "20% off Pro", "sound": "chime" },
              "data": { "sku": "pro_yearly", "campaign": "spring" }
            }
            """;
        Assert.True(PushPayloadParser.TryParse(Encoding.UTF8.GetBytes(fcmJson), out PushNotificationMessage fcm, out _));
        Assert.Equal("fcm-msg-99", fcm.MessageId);
        Assert.Equal("Price Drop", fcm.Title);
        Assert.Equal("20% off Pro", fcm.Body);
        Assert.Equal("pro_yearly", fcm.Data["sku"]);

        // Malformed & non-object JSON rejected
        Assert.False(PushPayloadParser.TryParse("{not-json", out _, out _));
        Assert.False(PushPayloadParser.TryParse("[1,2,3]", out _, out _));
        Assert.False(PushPayloadParser.TryParseTap(string.Empty, true, out _, out _));

        // > 64 KiB payload rejected
        byte[] oversized = new byte[PushPayloadParser.MaxPayloadBytes + 1];
        Array.Fill(oversized, (byte)' ');
        Assert.False(PushPayloadParser.TryParse(oversized, out _, out string? sizeErr));
        Assert.Contains("exceeds", sizeErr, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LaunchTapBuffer_DeduplicatesById_CapsAt16_AndIsStrictlyPullOnly()
    {
        var buffer = new PushLaunchTapBuffer();
        var msg = new PushNotificationMessage("id-1", "Hi", "Body", null, null, null, null, false, new Dictionary<string, string>(), "{}", DateTimeOffset.UtcNow);
        var tap = new PushNotificationTap(msg, null, IsColdStart: true);

        Assert.True(buffer.TryEnqueue(tap));
        Assert.False(buffer.TryEnqueue(tap)); // Duplicate suppressed
        Assert.Equal(1, buffer.Count);

        Assert.True(buffer.TryTakeNext(out PushNotificationTap pulled));
        Assert.Equal("id-1", pulled.Message.MessageId);
        Assert.Equal(0, buffer.Count);

        // FIFO cap 16
        for (int i = 0; i < 20; i++)
        {
            var m = msg with { MessageId = $"m-{i}" };
            Assert.True(buffer.TryEnqueue(new PushNotificationTap(m, null, true)));
        }

        Assert.Equal(PushLaunchTapBuffer.MaxBufferedTaps, buffer.Count);
        Assert.True(buffer.TryTakeNext(out PushNotificationTap oldestKept));
        Assert.Equal("m-4", oldestKept.Message.MessageId);
    }

    [Fact]
    public async Task InMemoryPushService_LifecycleTopicsAndPullOnlyColdStartTap()
    {
        var push = new InMemoryPushNotificationService();
        var msg = new PushNotificationMessage("cold-1", "Welcome", "Tap me", null, null, null, null, false, new Dictionary<string, string>(), "{}", DateTimeOffset.UtcNow);

        // Tap arriving before any subscriber queues for explicit pull (no synchronous re-entrancy on +=)
        push.SimulateNotificationTap(new PushNotificationTap(msg, "default", IsColdStart: true));
        int eventFiredOnSubscribe = 0;
        push.NotificationTapped += _ => eventFiredOnSubscribe++;
        Assert.Equal(0, eventFiredOnSubscribe);

        PushNotificationTap? launchTap = push.TakePendingLaunchNotification();
        Assert.NotNull(launchTap);
        Assert.Equal("cold-1", launchTap.Value.Message.MessageId);
        Assert.Null(push.TakePendingLaunchNotification());

        // Duplicate tap with same ID is ignored even with live subscriber
        push.SimulateNotificationTap(new PushNotificationTap(msg, "default", IsColdStart: false));
        Assert.Equal(0, eventFiredOnSubscribe);

        // Distinct tap delivers directly to live subscriber
        push.SimulateNotificationTap(new PushNotificationTap(msg with { MessageId = "warm-2" }, null, IsColdStart: false));
        Assert.Equal(1, eventFiredOnSubscribe);

        // Registration + token refresh + topic subscription
        string? refreshedToken = null;
        push.TokenRefreshed += u => refreshedToken = u.Token;
        PushRegistrationResult reg = await push.RegisterAsync(PushAuthorizationOptions.Default);
        Assert.Equal(PushStatus.Ok, reg.Status);
        Assert.NotNull(reg.Token);
        Assert.Equal(reg.Token, refreshedToken);
        Assert.Equal(PushPermissionStatus.Authorized, await push.GetPermissionStatusAsync());

        Assert.Equal(PushStatus.Ok, (await push.SubscribeToTopicAsync("releases")).Status);
        Assert.Equal(PushStatus.InvalidTopic, (await push.SubscribeToTopicAsync("bad topic")).Status);
        Assert.Contains("releases", push.GetSubscribedTopics());
        Assert.Equal(PushStatus.Ok, (await push.UnsubscribeFromTopicAsync("releases")).Status);
        Assert.Empty(push.GetSubscribedTopics());

        // PermissionDenied and TimedOut simulation
        push.NextRegistrationStatus = PushStatus.PermissionDenied;
        PushRegistrationResult denied = await push.RegisterAsync();
        Assert.Equal(PushStatus.PermissionDenied, denied.Status);
        Assert.Equal(PushPermissionStatus.Denied, push.PermissionStatus);

        push.NextRegistrationStatus = PushStatus.TimedOut;
        PushRegistrationResult timedOut = await push.RegisterAsync();
        Assert.Equal(PushStatus.TimedOut, timedOut.Status);

        // Unregister clears token
        Assert.Equal(PushStatus.Ok, (await push.UnregisterAsync()).Status);
        Assert.Null(push.CurrentToken);
    }

    [Fact]
    public async Task AppleHostHooksCoordinator_DefensiveTokenCopy_ColdStartPayload_AndUnsupportedService()
    {
        using var coordinator = new AppleHostHooksCoordinator();
        Assert.Null(coordinator.LastRemoteNotificationToken);
        Assert.Null(coordinator.TakeInitialRemoteNotificationPayload());

        byte[] source = [0xAA, 0xBB, 0xCC, 0xDD];
        coordinator.DispatchRemoteNotificationRegistration(source);
        byte[]? copy1 = coordinator.LastRemoteNotificationToken;
        Assert.NotNull(copy1);
        Assert.Equal(source, copy1);

        // Mutating caller copy MUST NOT corrupt coordinator's stored token (D7)
        copy1[0] = 0x00;
        byte[]? copy2 = coordinator.LastRemoteNotificationToken;
        Assert.NotNull(copy2);
        Assert.Equal(0xAA, copy2[0]);

        // Cold-start remote notification payload: first-wins and single-consume
        coordinator.CaptureInitialRemoteNotification("""{"identifier":"first"}""");
        coordinator.CaptureInitialRemoteNotification("""{"identifier":"second"}""");
        Assert.Equal("""{"identifier":"first"}""", coordinator.TakeInitialRemoteNotificationPayload());
        Assert.Null(coordinator.TakeInitialRemoteNotificationPayload());

        // Unsupported service + plugin extensions + PushMainThread
        var bridge = new RaviaBridgeServices();
        Assert.Same(UnsupportedPushNotificationService.Instance, bridge.GetPushNotifications());
        Assert.False(UnsupportedPushNotificationService.Instance.IsSupported);
        Assert.Equal(PushStatus.Unsupported, (await UnsupportedPushNotificationService.Instance.RegisterAsync()).Status);
        Assert.Equal(PushPermissionStatus.Unavailable, await UnsupportedPushNotificationService.Instance.GetPermissionStatusAsync());
        Assert.Equal(PushStatus.Unsupported, (await UnsupportedPushNotificationService.Instance.UnregisterAsync()).Status);
        Assert.Equal(PushStatus.Unsupported, (await UnsupportedPushNotificationService.Instance.SubscribeToTopicAsync("a")).Status);
        Assert.Equal(PushStatus.Unsupported, (await UnsupportedPushNotificationService.Instance.UnsubscribeFromTopicAsync("a")).Status);
        Assert.Null(UnsupportedPushNotificationService.Instance.TakePendingLaunchNotification());

        var inMemPush = new InMemoryPushNotificationService();
        RaviaAppBuilder builder = RaviaAppBuilder.Create().UsePushNotifications(inMemPush);
        RaviaAppConfiguration cfg = builder.BuildConfiguration();
        var host = new StubPushHostContext();
        using var extTextures = new ExternalTextureHost(host.TryPostMainThreadAction);
        var appliedBridge = new RaviaBridgeServices();
        var disposables = new List<IDisposable>();
        _ = cfg.ApplyToHost(host, appliedBridge, extTextures, disposables);
        Assert.Same(inMemPush, appliedBridge.GetPushNotifications());

        // Unsupported service ForegroundPresentation getter/setter & event add/remove
        UnsupportedPushNotificationService.Instance.ForegroundPresentation = PushForegroundPresentation.Banner;
        Assert.Equal(PushForegroundPresentation.None, UnsupportedPushNotificationService.Instance.ForegroundPresentation);
        Action<PushTokenUpdate> tokHandler = _ => { };
        Action<PushNotificationMessage> msgHandler = _ => { };
        Action<PushNotificationTap> tapHandler = _ => { };
        UnsupportedPushNotificationService.Instance.TokenRefreshed += tokHandler;
        UnsupportedPushNotificationService.Instance.TokenRefreshed -= tokHandler;
        UnsupportedPushNotificationService.Instance.NotificationReceived += msgHandler;
        UnsupportedPushNotificationService.Instance.NotificationReceived -= msgHandler;
        UnsupportedPushNotificationService.Instance.NotificationTapped += tapHandler;
        UnsupportedPushNotificationService.Instance.NotificationTapped -= tapHandler;

        // PushMainThread: SynchronizationContext, host-context fallback, and inline fallback
        SynchronizationContext? prev = SynchronizationContext.Current;
        try
        {
            var recordingSync = new RecordingSyncContext();
            SynchronizationContext.SetSynchronizationContext(recordingSync);
            var mtSync = new PushMainThread(host);
            mtSync.CaptureCurrentContext();
            Assert.True(mtSync.HasContext);
            int syncRan = 0;
            Assert.True(mtSync.Post(() => syncRan++));
            Assert.Equal(1, recordingSync.PostCount);
            Assert.Equal(1, syncRan);

            SynchronizationContext.SetSynchronizationContext(null);
            var mtHost = new PushMainThread(host);
            Assert.False(mtHost.HasContext);
            int hostRan = 0;
            Assert.True(mtHost.Post(() => hostRan++));
            Assert.Equal(1, host.PostedCount);
            Assert.Equal(1, hostRan);

            var mtInline = new PushMainThread();
            mtInline.CaptureCurrentContext();
            Assert.False(mtInline.HasContext);
            int inlineRan = 0;
            Assert.True(mtInline.Post(() => inlineRan++));
            Assert.Equal(1, inlineRan);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(prev);
        }
    }

    [Fact]
    public async Task PushParser_Buffer_AndInMemoryService_CoverEdgeCases()
    {
        // String alert, string badge, sound dict, data-only silent, numeric/bool/null data values
        const string stringAlert = """{"aps":{"alert":"Simple body","badge":"7","sound":{"name":"ping.aiff"}},"flag":true,"count":42,"empty":null,"messageId":"m-str"}""";
        Assert.True(PushPayloadParser.TryParse(stringAlert, out PushNotificationMessage parsed, out _));
        Assert.Equal("Simple body", parsed.Body);
        Assert.Equal(7, parsed.Badge);
        Assert.Equal("ping.aiff", parsed.Sound);
        Assert.Equal("true", parsed.Data["flag"]);
        Assert.Equal("42", parsed.Data["count"]);
        Assert.Equal(string.Empty, parsed.Data["empty"]);

        // Data-only FCM payload automatically marked silent, messageId extracted from data
        const string dataOnly = """{"data":{"messageId":"data-1","k":"v"}}""";
        Assert.True(PushPayloadParser.TryParse(dataOnly, out PushNotificationMessage silentData, out _));
        Assert.True(silentData.IsSilent);
        Assert.Equal("data-1", silentData.MessageId);

        // Empty / oversized string & byte overloads
        Assert.False(PushPayloadParser.TryParse(ReadOnlySpan<byte>.Empty, out _, out _));
        Assert.False(PushPayloadParser.TryParse((string?)null, out _, out _));
        string tooBig = new(' ', PushPayloadParser.MaxPayloadBytes + 1);
        Assert.False(PushPayloadParser.TryParse(tooBig, out _, out _));
        Assert.False(PushPayloadParser.TryParseTap(tooBig, false, out _, out _));
        Assert.False(PushPayloadParser.TryParseTap("{bad", false, out _, out _));

        // Topic validator empty/too-long messages
        Assert.False(PushTopicValidator.TryValidate(string.Empty, out _));
        Assert.False(PushTopicValidator.TryValidate(new string('a', PushTopicValidator.MaxTopicLength + 1), out _));
        Assert.True(PushTopicValidator.TryValidate("valid_topic-1", out _));
        Assert.Equal(string.Empty, PushTokenFormatter.ToLowerHex(ReadOnlySpan<byte>.Empty));

        // LaunchTapBuffer dedup window (> 64 IDs evicts oldest seen key) + no-ID fallback key + Clear()
        var buf = new PushLaunchTapBuffer();
        var baseMsg = new PushNotificationMessage(null, "T", "B", null, null, null, null, false, new Dictionary<string, string>(), "{}", DateTimeOffset.UtcNow);
        Assert.True(buf.TryEnqueue(new PushNotificationTap(baseMsg, null, true)));
        Assert.False(buf.TryEnqueue(new PushNotificationTap(baseMsg, null, true)));
        for (int i = 0; i < 70; i++)
        {
            _ = buf.TryMarkDelivered(new PushNotificationTap(baseMsg with { MessageId = $"k-{i}" }, null, false));
        }

        buf.Clear();
        Assert.Equal(0, buf.Count);
        Assert.False(buf.TryTakeNext(out _));

        // InMemoryPushNotificationService provisional, token refresh, foreground receive, Unsupported topics
        var push = new InMemoryPushNotificationService();
        push.ForegroundPresentation = PushForegroundPresentation.Banner;
        Assert.Equal(PushForegroundPresentation.Banner, push.ForegroundPresentation);
        PushRegistrationResult prov = await push.RegisterAsync(PushAuthorizationOptions.Provisional);
        Assert.Equal(PushPermissionStatus.Provisional, prov.PermissionStatus);

        string? receivedTitle = null;
        string? refreshed = null;
        push.NotificationReceived += m => receivedTitle = m.Title;
        push.TokenRefreshed += u => refreshed = u.Token;
        push.SimulateTokenRefresh("rotated_token_abcdef123456");
        Assert.Equal("rotated_token_abcdef123456", refreshed);
        push.SimulateNotificationReceived(baseMsg);
        Assert.Equal("T", receivedTitle);

        push.Capabilities = push.Capabilities with { SupportsTopics = false };
        Assert.Equal(PushStatus.Unsupported, (await push.SubscribeToTopicAsync("news")).Status);
        Assert.Equal(PushStatus.Unsupported, (await push.UnsubscribeFromTopicAsync("news")).Status);
        push.Capabilities = push.Capabilities with { SupportsTopics = true };
        Assert.Equal(PushStatus.InvalidTopic, (await push.UnsubscribeFromTopicAsync("bad topic")).Status);
    }

    private sealed class RecordingSyncContext : SynchronizationContext
    {
        public int PostCount { get; private set; }
        public override void Post(SendOrPostCallback d, object? state)
        {
            PostCount++;
            d(state);
        }
    }

    private sealed class StubPushHostContext : IBridgeHostContext
    {
        public int PostedCount { get; private set; }
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "Test";
        public bool IsMainThread => true;
        public CancellationToken ShutdownToken => CancellationToken.None;
        public void PostMainThreadAction(Action action) { PostedCount++; action(); }
        public bool TryPostMainThreadAction(Action action) { PostedCount++; action(); return true; }
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height) { width = 800; height = 600; }
        public bool TryGetHostExtension<TExtension>([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TExtension extension)
            where TExtension : class
        { extension = null; return false; }
    }
}
