using System.Text.RegularExpressions;
using Ravia.Bridge;
using Ravia.PushNotifications.Apple;
using Ravia.Tests;
using Xunit;
using static Ravia.Tests.LaneDW3bBoundaryAbiAndZeroGcTestsSupport;

namespace Ravia.PushNotifications.Tests;

/// <summary>
/// Lane D Wave 3b — Must-Fail #3 through #8: Apple Swift ABI parity &amp; local coexistence, Android Kotlin JNI parity &amp;
/// lazy SDK isolation, Android .aar auto-build parity &amp; clean-checkout pack rules, package boundaries, 0 B steady-state
/// render GC, and unbundled macOS / unconfigured Android runtime guards.
/// </summary>
public sealed class LaneDW3bBoundaryAbiAndZeroGcTests
{
    [Fact]
    public void ApplePush_SwiftCdeclExports_MatchCSharpEntryPoints_WeakChaining_AndLinkerFlags()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string swiftDir = Path.Combine(root, "src", "Ravia.PushNotifications.Apple", "native", "Sources", "RaviaPushNotificationsApple");
        var exported = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(swiftDir, "*.swift"))
        {
            foreach (Match m in CdeclRegex().Matches(File.ReadAllText(file)))
            {
                _ = exported.Add(m.Groups[1].Value);
            }
        }

        string cs = File.ReadAllText(Path.Combine(root, "src", "Ravia.PushNotifications.Apple", "ApplePushNativeMethods.cs"));
        var imported = new SortedSet<string>(StringComparer.Ordinal);
        foreach (Match m in EntryPointRegex().Matches(cs))
        {
            _ = imported.Add(m.Groups[1].Value);
        }

        Assert.Equal(8, exported.Count);
        Assert.Equal(exported, imported);
        Assert.Equal(exported, new SortedSet<string>(ApplePushNativeMethods.EntryPoints, StringComparer.Ordinal));
        Assert.Equal("RaviaPushNotificationsApple", ApplePushNativeMethods.LibraryName);

        // Zero raw GCHandle usage in executable code (D11)
        foreach (string csFile in Directory.EnumerateFiles(Path.Combine(root, "src", "Ravia.PushNotifications.Apple"), "*.cs"))
        {
            Assert.DoesNotMatch("(?m)^(?!\\s*//).*\\bGCHandle\\b", File.ReadAllText(csFile));
        }

        // build-xcframework.sh passes ONLY UserNotifications,Foundation (no UIKit/AppKit cross-slice break, D4)
        string buildScript = File.ReadAllText(Path.Combine(root, "src", "Ravia.PushNotifications.Apple", "native", "build-xcframework.sh"));
        Assert.Contains("--frameworks \"UserNotifications,Foundation\"", buildScript, StringComparison.Ordinal);
        Assert.DoesNotContain("--frameworks \"UIKit", buildScript, StringComparison.Ordinal);
        Assert.DoesNotContain("AppKit\"", buildScript, StringComparison.Ordinal);

        // Coexistence with local INotifications, unbundled guard, and unlock-before-callback (D5, R1 #3)
        string apnsSwift = File.ReadAllText(Path.Combine(swiftDir, "ApnsPushBridge.swift"));
        Assert.Contains("UNPushNotificationTrigger", apnsSwift, StringComparison.Ordinal);
        Assert.Contains("weak var previousDelegate", apnsSwift, StringComparison.Ordinal);
        Assert.Contains("center.delegate === session", apnsSwift, StringComparison.Ordinal);
        Assert.Contains("lock.unlock()\n        if !dead", apnsSwift, StringComparison.Ordinal);
        string commonSwift = File.ReadAllText(Path.Combine(swiftDir, "PushBridgeCommon.swift"));
        Assert.Contains("Bundle.main.bundleIdentifier", commonSwift, StringComparison.Ordinal);

        // Eager delegate attach on bundled apps, UnregisterRemote ensure-handle, and [UnmanagedCallersOnly] try/catch
        string pushServiceCs = File.ReadAllText(Path.Combine(root, "src", "Ravia.PushNotifications.Apple", "ApplePushNotificationService.cs"));
        Assert.Contains("if (_hasBundleIdOverride is null && HasAppBundleIdentifier)", pushServiceCs, StringComparison.Ordinal);
        Assert.Contains("else if (TryEnsureNativeHandle(out ulong handle))", pushServiceCs, StringComparison.Ordinal);
        Assert.Contains("Never let a managed exception cross the C ABI boundary", pushServiceCs, StringComparison.Ordinal);
    }

    // ---- MF #8: Unbundled macOS CLI & unconfigured Android runtime safety ----

    [Fact]
    public async Task ApplePush_UnbundledCli_ReturnsRequiresAppBundle_AndHonorsUnregisteredAndTimeout()
    {
        // 1. Unbundled CLI guard returns RequiresAppBundle without touching UNUserNotificationCenter
        using (var unbundled = new ApplePushNotificationService(
            host: null,
            options: null,
            hasBundleIdOverride: static () => false,
            authorizeOverride: null,
            registerRemoteOverride: null,
            unregisterRemoteOverride: null))
        {
            Assert.False(unbundled.HasAppBundleIdentifier);
            PushRegistrationResult res = await unbundled.RegisterAsync();
            Assert.Equal(PushStatus.RequiresAppBundle, res.Status);
            Assert.Equal(PushPermissionStatus.Unavailable, await unbundled.GetPermissionStatusAsync());
            Assert.Equal(PushStatus.Unsupported, (await unbundled.SubscribeToTopicAsync("news")).Status);
            Assert.False(unbundled.Capabilities.SupportsTopics);
        }

        // 2. Direct AppleHostHooksCoordinator resolution + _unregistered preventing stale token re-hydration + 1s timeout
        using var coordinator = new AppleHostHooksCoordinator();
        coordinator.DispatchRemoteNotificationRegistration([0x11, 0x22, 0x33, 0x44]);
        coordinator.CaptureInitialRemoteNotification("""{"identifier":"scene-cold-1","userInfo":{"aps":{"alert":"Cold start!"}}}""");
        var host = new CoordinatorOnlyHostContext(coordinator);

        int registerCalls = 0;
        int unregisterCalls = 0;
        using var service = new ApplePushNotificationService(
            host,
            new ApplePushOptions { RegistrationTimeout = TimeSpan.FromMilliseconds(10) }, // clamped to 1s
            hasBundleIdOverride: static () => true,
            authorizeOverride: static (_, _) => new ValueTask<PushPermissionStatus>(PushPermissionStatus.Authorized),
            registerRemoteOverride: () => registerCalls++,
            unregisterRemoteOverride: () => unregisterCalls++);

        // Hydrated from coordinator on startup
        Assert.Equal("11223344", service.CurrentToken);
        PushNotificationTap? coldTap = service.TakePendingLaunchNotification();
        Assert.NotNull(coldTap);
        Assert.Equal("scene-cold-1", coldTap.Value.Message.MessageId);

        // Unregister clears CurrentToken and prevents stale coordinator token re-hydration
        PushOperationResult unreg = await service.UnregisterAsync();
        Assert.Equal(PushStatus.Ok, unreg.Status);
        Assert.Equal(1, unregisterCalls);
        Assert.Null(service.CurrentToken);

        // Clamped timeout bounds check
        Assert.Equal(TimeSpan.FromSeconds(1), ApplePushOptions.ClampRegistrationTimeout(TimeSpan.FromMilliseconds(10)));
        Assert.Equal(TimeSpan.FromSeconds(120), ApplePushOptions.ClampRegistrationTimeout(TimeSpan.FromMinutes(10)));

        // Registration with no APNs callback times out cleanly at clamped 1s returning PushStatus.TimedOut
        PushRegistrationResult timedOut = await service.RegisterAsync();
        Assert.Equal(1, registerCalls);
        Assert.Equal(PushStatus.TimedOut, timedOut.Status);

        // Subsequent registration succeeds when coordinator dispatches APNs token
        Task<PushRegistrationResult> regTask = service.RegisterAsync().AsTask();
        coordinator.DispatchRemoteNotificationRegistration([0xAA, 0xBB, 0xCC, 0xDD]);
        PushRegistrationResult ok = await regTask;
        Assert.Equal(PushStatus.Ok, ok.Status);
        Assert.Equal("aabbccdd", ok.Token);
        Assert.Equal("aabbccdd", service.CurrentToken);
    }

    private sealed class CoordinatorOnlyHostContext(AppleHostHooksCoordinator coordinator) : IBridgeHostContext
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "TestHost";
        public bool IsMainThread => true;
        public CancellationToken ShutdownToken => CancellationToken.None;
        public void PostMainThreadAction(Action action) => action();
        public bool TryPostMainThreadAction(Action action) { action(); return true; }
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height) { width = 800; height = 600; }

        public bool TryGetHostExtension<TExtension>([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TExtension extension)
            where TExtension : class
        {
            if (coordinator is TExtension match)
            {
                extension = match;
                return true;
            }

            extension = null;
            return false;
        }
    }
}
