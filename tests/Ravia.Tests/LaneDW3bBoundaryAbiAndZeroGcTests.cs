using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Ravia.Billing;
using Ravia.Billing.Apple;
using Ravia.Bridge;
using Ravia.PushNotifications;
using Ravia.PushNotifications.Apple;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Lane D Wave 3b — Must-Fail #3 through #8: Apple Swift ABI parity &amp; local coexistence, Android Kotlin JNI parity &amp;
/// lazy SDK isolation, Android .aar auto-build parity &amp; clean-checkout pack rules, package boundaries, 0 B steady-state
/// render GC, and unbundled macOS / unconfigured Android runtime guards.
/// </summary>
public sealed partial class LaneDW3bBoundaryAbiAndZeroGcTests
{
    // ---- MF #3: Apple Swift @_cdecl ABI parity, lock-safe registry (zero GCHandle), weak-chaining ----

    [Fact]
    public void AppleBilling_SwiftCdeclExports_MatchCSharpEntryPoints_AndZeroGcHandle()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string swiftDir = Path.Combine(root, "src", "Ravia.Billing.Apple", "native", "Sources", "RaviaBillingApple");
        var exported = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(swiftDir, "*.swift"))
        {
            foreach (Match m in CdeclRegex().Matches(File.ReadAllText(file)))
            {
                _ = exported.Add(m.Groups[1].Value);
            }
        }

        string cs = File.ReadAllText(Path.Combine(root, "src", "Ravia.Billing.Apple", "AppleBillingNativeMethods.cs"));
        var imported = new SortedSet<string>(StringComparer.Ordinal);
        foreach (Match m in EntryPointRegex().Matches(cs))
        {
            _ = imported.Add(m.Groups[1].Value);
        }

        Assert.Equal(9, exported.Count);
        Assert.Equal(exported, imported);
        Assert.Equal(exported, new SortedSet<string>(AppleBillingNativeMethods.EntryPoints, StringComparer.Ordinal));
        Assert.Equal("RaviaBillingApple", AppleBillingNativeMethods.LibraryName);

        // Zero raw GCHandle usage in executable code (D11)
        foreach (string csFile in Directory.EnumerateFiles(Path.Combine(root, "src", "Ravia.Billing.Apple"), "*.cs"))
        {
            Assert.DoesNotMatch("(?m)^(?!\\s*//).*\\bGCHandle\\b", File.ReadAllText(csFile));
        }

        // StoreKit2Bridge uses @MainActor scene-anchored purchase via opaque pointer equality (never Unmanaged.fromOpaque after await)
        string bridgeSwift = File.ReadAllText(Path.Combine(swiftDir, "StoreKit2Bridge.swift"));
        Assert.Contains("@MainActor", bridgeSwift, StringComparison.Ordinal);
        Assert.Contains("product.purchase(confirmIn:", bridgeSwift, StringComparison.Ordinal);
        Assert.Contains("Unmanaged.passUnretained(", bridgeSwift, StringComparison.Ordinal);
        Assert.DoesNotContain(".fromOpaque(", bridgeSwift, StringComparison.Ordinal);
        Assert.Contains("Transaction.updates", bridgeSwift, StringComparison.Ordinal);
        Assert.Contains("revocationDateUnixMs", bridgeSwift, StringComparison.Ordinal);

        // Swift unlocks NSLock before invoking C# callbacks (no re-entrant deadlock)
        string commonSwift = File.ReadAllText(Path.Combine(swiftDir, "BillingBridgeCommon.swift"));
        Assert.Contains("lock.unlock()\n        if !isDead", commonSwift, StringComparison.Ordinal);

        // All [UnmanagedCallersOnly] callbacks in AppleBillingService guard against uncaught exceptions
        string serviceCs = File.ReadAllText(Path.Combine(root, "src", "Ravia.Billing.Apple", "AppleBillingService.cs"));
        Assert.DoesNotContain("_entitlements", serviceCs, StringComparison.Ordinal);
        Assert.Contains("Never let a managed exception cross the C ABI boundary", serviceCs, StringComparison.Ordinal);
    }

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

    // ---- MF #4: Android Kotlin @JvmStatic JNI parity, lazy SDK isolation, OnDestroy, consumer rules ----

    [Fact]
    public void AndroidBilling_KotlinJvmStaticSignatures_MatchJniTable_AndLazySdkIsolation()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string kotlinDir = Path.Combine(root, "src", "Ravia.Billing.Android", "native", "src", "main", "kotlin", "dev", "raviaui", "billing");
        HashSet<string> kotlin = ExtractKotlinJvmStaticMethods(kotlinDir, "dev/raviaui/billing/");

        string jniCs = File.ReadAllText(Path.Combine(root, "src", "Ravia.Billing.Android", "AndroidBillingJni.cs"));
        VerifyJniTableMatchesKotlin(jniCs, kotlin, expectedCount: 7, "AndroidBillingJni");

        // Zero stray GetStaticMethodID string literals outside AndroidBillingJni.cs
        string serviceCs = File.ReadAllText(Path.Combine(root, "src", "Ravia.Billing.Android", "AndroidBillingService.cs"));
        Assert.DoesNotMatch("GetStaticMethodID\\([^,]+,\\s*\"", serviceCs);
        Assert.Contains("IAndroidLifecycleObserver", serviceCs, StringComparison.Ordinal);
        Assert.Contains("public void OnDestroy(", serviceCs, StringComparison.Ordinal);
        Assert.DoesNotContain("_entitlements", serviceCs, StringComparison.Ordinal);

        // Play Billing Kotlin client guards callback post-destroy, activity finishing/destroyed, launchBillingFlow & startConnection
        string clientKt = File.ReadAllText(Path.Combine(kotlinDir, "RaviaPlayBillingClient.kt"));
        Assert.Contains("callback = null", clientKt, StringComparison.Ordinal);
        Assert.Contains("activity.isFinishing || activity.isDestroyed", clientKt, StringComparison.Ordinal);
        Assert.Contains("productCache[productId]?.let", clientKt, StringComparison.Ordinal);
        Assert.Contains("fallbackIsSubs = false", clientKt, StringComparison.Ordinal);
        Assert.Contains("SERVICE_DISCONNECTED", clientKt, StringComparison.Ordinal);

        // Facade has ZERO direct Play Billing SDK references (lazy isolation via Class.forName -> RaviaPlayBillingClient, D9)
        string facadeKt = File.ReadAllText(Path.Combine(kotlinDir, "RaviaBillingFacade.kt"));
        Assert.DoesNotContain("import com.android.billingclient", facadeKt, StringComparison.Ordinal);
        Assert.Contains("Class.forName(\"com.android.billingclient.api.BillingClient\")", facadeKt, StringComparison.Ordinal);
        Assert.Contains("const val MSG_QUERY_PRODUCTS_RESULT = 1", facadeKt, StringComparison.Ordinal);
        Assert.Contains("const val MSG_PURCHASE_RESULT = 2", facadeKt, StringComparison.Ordinal);
        Assert.Contains("const val MSG_QUERY_PURCHASES_RESULT = 3", facadeKt, StringComparison.Ordinal);
        Assert.Contains("const val MSG_FINISH_RESULT = 4", facadeKt, StringComparison.Ordinal);
        Assert.Contains("const val MSG_TRANSACTION_UPDATE = 5", facadeKt, StringComparison.Ordinal);

        // consumer-rules.pro keeps facade and suppresses compileOnly warnings
        string rules = File.ReadAllText(Path.Combine(root, "src", "Ravia.Billing.Android", "native", "consumer-rules.pro"));
        Assert.Contains("dev.raviaui.billing.RaviaBillingFacade", rules, StringComparison.Ordinal);
        Assert.Contains("-dontwarn com.android.billingclient.**", rules, StringComparison.Ordinal);
    }

    [Fact]
    public void AndroidPush_KotlinJvmStaticSignatures_MatchJniTable_AndLazySdkIsolation()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string kotlinDir = Path.Combine(root, "src", "Ravia.PushNotifications.Android", "native", "src", "main", "kotlin", "dev", "raviaui", "push");
        HashSet<string> kotlin = ExtractKotlinJvmStaticMethods(kotlinDir, "dev/raviaui/push/");

        string jniCs = File.ReadAllText(Path.Combine(root, "src", "Ravia.PushNotifications.Android", "AndroidPushJni.cs"));
        VerifyJniTableMatchesKotlin(jniCs, kotlin, expectedCount: 7, "AndroidPushJni");

        // Zero stray GetStaticMethodID string literals; OnDestroy calls Dispose -> CallAttachCallback(null)
        string serviceCs = File.ReadAllText(Path.Combine(root, "src", "Ravia.PushNotifications.Android", "AndroidPushNotificationService.cs"));
        Assert.DoesNotMatch("GetStaticMethodID\\([^,]+,\\s*\"", serviceCs);
        Assert.Contains("IAndroidLifecycleObserver", serviceCs, StringComparison.Ordinal);
        Assert.Contains("public void OnDestroy(", serviceCs, StringComparison.Ordinal);
        Assert.Contains("CallAttachCallback(null)", serviceCs, StringComparison.Ordinal);
        Assert.Contains("AreNotificationsEnabled()", serviceCs, StringComparison.Ordinal);

        // Facade has ZERO direct Firebase imports, bounded background buffer, FCM marker check, and dispatchIfAttached
        string facadeKt = File.ReadAllText(Path.Combine(kotlinDir, "RaviaPushFacade.kt"));
        Assert.DoesNotContain("import com.google.firebase", facadeKt, StringComparison.Ordinal);
        Assert.DoesNotContain("import com.google.android.gms", facadeKt, StringComparison.Ordinal);
        Assert.Contains("Class.forName(\"com.google.firebase.messaging.FirebaseMessaging\")", facadeKt, StringComparison.Ordinal);
        Assert.Contains("google.message_id", facadeKt, StringComparison.Ordinal);
        Assert.Contains("dispatchIfAttached(", facadeKt, StringComparison.Ordinal);
        Assert.Contains("const val MSG_TOKEN_RESULT = 1", facadeKt, StringComparison.Ordinal);
        Assert.Contains("const val MSG_OP_RESULT = 2", facadeKt, StringComparison.Ordinal);
        Assert.Contains("const val MSG_TOKEN_REFRESHED = 3", facadeKt, StringComparison.Ordinal);
        Assert.Contains("const val MSG_MESSAGE_RECEIVED = 4", facadeKt, StringComparison.Ordinal);

        string fcmClientKt = File.ReadAllText(Path.Combine(kotlinDir, "RaviaFcmClient.kt"));
        Assert.Contains("RaviaPushFacade.dispatchIfAttached(", fcmClientKt, StringComparison.Ordinal);
        Assert.DoesNotContain("RaviaPushFacade.dispatchMessage(", fcmClientKt, StringComparison.Ordinal);

        // Manifest gates RaviaFirebaseMessagingService behind @bool/ravia_fcm_service_enabled (default false)
        string boolsXml = File.ReadAllText(Path.Combine(root, "src", "Ravia.PushNotifications.Android", "native", "src", "main", "res", "values", "bools.xml"));
        Assert.Contains("<bool name=\"ravia_fcm_service_enabled\">false</bool>", boolsXml, StringComparison.Ordinal);
        string manifestXml = File.ReadAllText(Path.Combine(root, "src", "Ravia.PushNotifications.Android", "native", "src", "main", "AndroidManifest.xml"));
        Assert.Contains("android:enabled=\"@bool/ravia_fcm_service_enabled\"", manifestXml, StringComparison.Ordinal);

        // consumer-rules.pro keeps facade + service and suppresses compileOnly warnings
        string rules = File.ReadAllText(Path.Combine(root, "src", "Ravia.PushNotifications.Android", "native", "consumer-rules.pro"));
        Assert.Contains("dev.raviaui.push.RaviaPushFacade", rules, StringComparison.Ordinal);
        Assert.Contains("dev.raviaui.push.RaviaFirebaseMessagingService", rules, StringComparison.Ordinal);
        Assert.Contains("-dontwarn com.google.firebase.**", rules, StringComparison.Ordinal);
        Assert.Contains("-dontwarn com.google.android.gms.**", rules, StringComparison.Ordinal);
    }

    // ---- MF #5: Android .aar auto-build parity & clean-checkout pack rules ----

    [Fact]
    public void AndroidNativeBuild_EnsureScript_IncrementalStaleLockAndMissingToolchain()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string ensureScript = Path.Combine(root, "tools", "ensure-android-aar.sh");
        Assert.True(File.Exists(ensureScript));

        string tempRoot = Path.Combine(Path.GetTempPath(), "ravia-aar-test-" + Guid.NewGuid().ToString("N"));
        string nativeDir = Path.Combine(tempRoot, "native");
        string srcDir = Path.Combine(nativeDir, "src", "main", "res", "values");
        string fakeSdk = Path.Combine(tempRoot, "fake-sdk");
        string fakeHome = Path.Combine(tempRoot, "fake-home");
        string aarPath = Path.Combine(nativeDir, "build", "outputs", "aar", "mock-release.aar");
        string countFile = Path.Combine(tempRoot, "build-count.txt");
        string failFlag = Path.Combine(tempRoot, "fail-next");

        try
        {
            _ = Directory.CreateDirectory(srcDir);
            _ = Directory.CreateDirectory(fakeSdk);
            _ = Directory.CreateDirectory(fakeHome);

            File.WriteAllText(Path.Combine(nativeDir, "build.gradle.kts"), "// gradle\n");
            File.WriteAllText(Path.Combine(nativeDir, "settings.gradle.kts"), "// settings\n");
            File.WriteAllText(Path.Combine(nativeDir, "gradle.properties"), "android.useAndroidX=true\n");
            File.WriteAllText(Path.Combine(nativeDir, "consumer-rules.pro"), "# keep\n");
            File.WriteAllText(Path.Combine(srcDir, "bools.xml"), "<resources />\n");

            string gradlew = Path.Combine(nativeDir, "gradlew");
            File.WriteAllText(gradlew, "#!/usr/bin/env bash\nexit 0\n");
            MakeExecutable(gradlew);

            string mockBuildScript = Path.Combine(nativeDir, "build-aar.sh");
            File.WriteAllText(mockBuildScript, $$"""
                #!/usr/bin/env bash
                set -euo pipefail
                if [ -f "{{failFlag}}" ]; then
                  echo "simulated gradle failure" >&2
                  exit 42
                fi
                count=0
                if [ -f "{{countFile}}" ]; then count="$(cat "{{countFile}}")"; fi
                echo $((count + 1)) > "{{countFile}}"
                mkdir -p "$(dirname "{{aarPath}}")"
                echo "mock-aar" > "{{aarPath}}"
                """);
            MakeExecutable(mockBuildScript);

            var env = new Dictionary<string, string?>
            {
                ["ANDROID_HOME"] = fakeSdk,
                ["ANDROID_SDK_ROOT"] = fakeSdk,
                ["HOME"] = fakeHome,
            };

            // 1. Missing .aar -> builds once
            (int rc1, string err1) = RunBash(ensureScript, [nativeDir, aarPath, "release"], env);
            Assert.True(rc1 == 0, err1);
            Assert.True(File.Exists(aarPath));
            Assert.Equal("1", File.ReadAllText(countFile).Trim());

            // 2. Up-to-date .aar -> does NOT rebuild
            (int rc2, string err2) = RunBash(ensureScript, [nativeDir, aarPath, "release"], env);
            Assert.True(rc2 == 0, err2);
            Assert.Equal("1", File.ReadAllText(countFile).Trim());

            // 3. Stale resource / manifest / Kotlin input -> rebuilds
            DateTime future = File.GetLastWriteTimeUtc(aarPath).AddSeconds(5);
            File.SetLastWriteTimeUtc(Path.Combine(srcDir, "bools.xml"), future);
            (int rc3, string err3) = RunBash(ensureScript, [nativeDir, aarPath, "release"], env);
            Assert.True(rc3 == 0, err3);
            Assert.Equal("2", File.ReadAllText(countFile).Trim());

            // 4. Failing build cleans up lock directory
            File.WriteAllText(failFlag, "1");
            File.SetLastWriteTimeUtc(Path.Combine(nativeDir, "build.gradle.kts"), File.GetLastWriteTimeUtc(aarPath).AddSeconds(10));
            (int rc4, _) = RunBash(ensureScript, [nativeDir, aarPath, "release"], env);
            Assert.NotEqual(0, rc4);
            Assert.False(Directory.Exists(Path.Combine(nativeDir, "build", ".aar.lock")));
            File.Delete(failFlag);

            // 5. Missing Android SDK fails with actionable message mentioning -p:RaviaSkipAndroidNativeBuild=true
            File.Delete(aarPath);
            var noSdkEnv = new Dictionary<string, string?>
            {
                ["ANDROID_HOME"] = string.Empty,
                ["ANDROID_SDK_ROOT"] = string.Empty,
                ["ANDROID_SDK_DIRECTORY"] = string.Empty,
                ["HOME"] = fakeHome,
            };
            (int rc5, string err5) = RunBash(ensureScript, [nativeDir, aarPath, "release"], noSdkEnv);
            Assert.NotEqual(0, rc5);
            Assert.Contains("-p:RaviaSkipAndroidNativeBuild=true", err5, StringComparison.Ordinal);

            // 6. Version-sorted Gradle cache discovery picks gradle-8.10.2 over gradle-8.7 (sort -V)
            File.Delete(gradlew);
            string g87 = Path.Combine(fakeHome, ".gradle", "wrapper", "dists", "gradle-8.7-bin", "hash1", "gradle-8.7", "bin");
            string g810 = Path.Combine(fakeHome, ".gradle", "wrapper", "dists", "gradle-8.10.2-bin", "hash2", "gradle-8.10.2", "bin");
            _ = Directory.CreateDirectory(g87);
            _ = Directory.CreateDirectory(g810);
            File.WriteAllText(Path.Combine(g87, "gradle"), "#!/usr/bin/env bash\necho 8.7\n");
            File.WriteAllText(Path.Combine(g810, "gradle"), "#!/usr/bin/env bash\necho 8.10.2\n");
            MakeExecutable(Path.Combine(g87, "gradle"));
            MakeExecutable(Path.Combine(g810, "gradle"));

            string selectedGradleFile = Path.Combine(tempRoot, "selected-gradle.txt");
            File.WriteAllText(mockBuildScript, $$"""
                #!/usr/bin/env bash
                set -euo pipefail
                command -v gradle > "{{selectedGradleFile}}"
                mkdir -p "$(dirname "{{aarPath}}")"
                echo "mock-aar-v" > "{{aarPath}}"
                """);
            MakeExecutable(mockBuildScript);

            var versionSortEnv = new Dictionary<string, string?>
            {
                ["ANDROID_HOME"] = fakeSdk,
                ["ANDROID_SDK_ROOT"] = fakeSdk,
                ["HOME"] = fakeHome,
                ["PATH"] = "/usr/bin:/bin",
            };
            (int rc6, string err6) = RunBash(ensureScript, [nativeDir, aarPath, "release"], versionSortEnv);
            Assert.True(rc6 == 0, err6);
            Assert.Contains("gradle-8.10.2", File.ReadAllText(selectedGradleFile), StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void AndroidAndAppleNativeBuild_CsprojAndTargets_CleanCheckoutAndPackRules()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();

        // tools/Ravia.AndroidNativeBuild.targets checks all required inputs and conditions
        string androidTargets = File.ReadAllText(Path.Combine(root, "tools", "Ravia.AndroidNativeBuild.targets"));
        Assert.Contains("RaviaSkipAndroidNativeBuild", androidTargets, StringComparison.Ordinal);
        Assert.Contains("DesignTimeBuild", androidTargets, StringComparison.Ordinal);
        Assert.Contains("!$([MSBuild]::IsOSPlatform('Windows'))", androidTargets, StringComparison.Ordinal);
        Assert.Contains("src/**/*", androidTargets, StringComparison.Ordinal);
        Assert.Contains("consumer-rules.pro", androidTargets, StringComparison.Ordinal);

        // All 3 Android adapters import Ravia.AndroidNativeBuild.targets, have no static Exists() on Pack="true",
        // and use matching Windows/skip guards on _Ravia*AndroidInRepo
        (string Project, string TargetsFile, string PackProp)[] androidAdapters =
        [
            ("Ravia.Camera.Android", "Ravia.Camera.Android.targets", "RaviaPackCameraNative"),
            ("Ravia.Billing.Android", "Ravia.Billing.Android.targets", "RaviaPackBillingNative"),
            ("Ravia.PushNotifications.Android", "Ravia.PushNotifications.Android.targets", "RaviaPackPushNotificationsNative"),
        ];

        foreach ((string proj, string targetsName, string packProp) in androidAdapters)
        {
            string csproj = File.ReadAllText(Path.Combine(root, "src", proj, proj + ".csproj"));
            Assert.Contains("tools/Ravia.AndroidNativeBuild.targets", csproj, StringComparison.Ordinal);
            Assert.Contains($"Condition=\"'$({packProp})' == 'true'\"", csproj, StringComparison.Ordinal);
            Assert.DoesNotContain($"'$({packProp})' == 'true' and Exists(", csproj, StringComparison.Ordinal);

            string bt = File.ReadAllText(Path.Combine(root, "src", proj, "buildTransitive", targetsName));
            Assert.Contains("RaviaSkipAndroidNativeBuild", bt, StringComparison.Ordinal);
            Assert.Contains("!$([MSBuild]::IsOSPlatform('Windows'))", bt, StringComparison.Ordinal);
        }

        // Every Apple adapter populates its .xcframework Pack="true" wildcard items dynamically inside
        // _VerifyAndIncludeRavia*AppleArtifacts via a dedicated private item group with a trailing-slash
        // directory PackagePath (avoids MSB4120 self-reference and NuGet path doubling on extensionless binaries)
        (string Project, string TargetName, string PackProp, string PackItem, string XcframeworkName)[] appleAdapters =
        [
            ("Ravia.Billing.Apple", "_VerifyAndIncludeRaviaBillingAppleArtifacts", "RaviaPackBillingNative", "_RaviaBillingApplePackFile", "RaviaBillingApple.xcframework"),
            ("Ravia.PushNotifications.Apple", "_VerifyAndIncludeRaviaPushNotificationsAppleArtifacts", "RaviaPackPushNotificationsNative", "_RaviaPushApplePackFile", "RaviaPushNotificationsApple.xcframework"),
            ("Ravia.Camera.Apple", "_VerifyAndIncludeRaviaCameraAppleArtifacts", "RaviaPackCameraNative", "_RaviaCameraApplePackFile", "RaviaCameraApple.xcframework"),
            ("Ravia.Audio.Apple", "_VerifyAndIncludeRaviaAudioAppleArtifacts", "RaviaPackAudioNative", "_RaviaAudioApplePackFile", "RaviaAudioApple.xcframework"),
            ("Ravia.WebView.Apple", "_VerifyAndIncludeRaviaWebViewAppleArtifacts", "RaviaPackWebViewNative", "_RaviaWebViewApplePackFile", "RaviaWebViewApple.xcframework"),
        ];

        foreach ((string proj, string targetName, string packProp, string packItem, string xcfwName) in appleAdapters)
        {
            string csproj = File.ReadAllText(Path.Combine(root, "src", proj, proj + ".csproj"));
            Assert.Contains($"Name=\"{targetName}\"", csproj, StringComparison.Ordinal);
            Assert.Contains("BeforeTargets=\"_GetPackageFiles;GenerateNuspec\"", csproj, StringComparison.Ordinal);
            Assert.Contains("DependsOnTargets=\"_RaviaEnsureAppleNativeXcframework\"", csproj, StringComparison.Ordinal);
            Assert.Contains($"Condition=\"'$({packProp})' == 'true'\"", csproj, StringComparison.Ordinal);
            Assert.Contains($"<None Include=\"@({packItem})\"", csproj, StringComparison.Ordinal);
            Assert.Contains($"PackagePath=\"native/build/{xcfwName}/\"", csproj, StringComparison.Ordinal);
            Assert.DoesNotContain("%(RecursiveDir)", csproj, StringComparison.Ordinal);
            // Must NOT have top-level static Exists() on the xcframework wildcard item
            Assert.DoesNotContain(" and Exists(", csproj, StringComparison.Ordinal);
        }
    }

    // ---- MF #6: Package boundaries, zero Maui.Controls / AndroidX / dead <AndroidMavenLibrary> & 0 B trim ----

    [Fact]
    public void PackageBoundaries_BillingAndPush_ZeroMauiControlsAndroidXOrDeadMavenLibrary()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string src = Path.Combine(root, "src");

        // Core & host projects MUST NOT reference Ravia.Billing* or Ravia.PushNotifications* (0 B trim when unreferenced)
        string[] coreAndHosts =
        [
            "Ravia", "Ravia.Bridge", "Ravia.Gpu", "Ravia.Host", "Ravia.Host.iOS", "Ravia.Host.Android",
            "Ravia.Host.Android.Core", "Ravia.Video.Android", "Ravia.Controls",
        ];
        foreach (string proj in coreAndHosts)
        {
            string csproj = File.ReadAllText(Path.Combine(src, proj, proj + ".csproj"));
            Assert.DoesNotContain("Ravia.Billing", csproj, StringComparison.Ordinal);
            Assert.DoesNotContain("Ravia.PushNotifications", csproj, StringComparison.Ordinal);
        }

        // Billing & Push .csproj boundaries
        string[] allBillingPush =
        [
            "Ravia.Billing", "Ravia.Billing.Apple", "Ravia.Billing.Android",
            "Ravia.PushNotifications", "Ravia.PushNotifications.Apple", "Ravia.PushNotifications.Android",
        ];
        foreach (string proj in allBillingPush)
        {
            string csproj = File.ReadAllText(Path.Combine(src, proj, proj + ".csproj"));
            Assert.DoesNotContain("PackageReference", csproj, StringComparison.Ordinal);
            Assert.DoesNotMatch("Include=\"[^\"]*(AndroidX|Microsoft\\.Maui\\.Controls)", csproj);
            Assert.DoesNotContain("<UseMaui>true</UseMaui>", csproj, StringComparison.Ordinal);
            if (!proj.EndsWith(".Android", StringComparison.Ordinal) && !proj.EndsWith(".Apple", StringComparison.Ordinal))
            {
                Assert.DoesNotContain("Ravia.Host.", csproj, StringComparison.Ordinal);
            }
        }

        // Zero dead <AndroidMavenLibrary> in Billing/Push Android targets
        string billingAndroidTargets = File.ReadAllText(Path.Combine(src, "Ravia.Billing.Android", "buildTransitive", "Ravia.Billing.Android.targets"));
        string pushAndroidTargets = File.ReadAllText(Path.Combine(src, "Ravia.PushNotifications.Android", "buildTransitive", "Ravia.PushNotifications.Android.targets"));
        Assert.DoesNotContain("AndroidMavenLibrary", billingAndroidTargets, StringComparison.Ordinal);
        Assert.DoesNotContain("AndroidMavenLibrary", pushAndroidTargets, StringComparison.Ordinal);

        // Zero billing-ktx and zero implementation(...) in Billing & Push build.gradle.kts
        string billingGradle = File.ReadAllText(Path.Combine(src, "Ravia.Billing.Android", "native", "build.gradle.kts"));
        string pushGradle = File.ReadAllText(Path.Combine(src, "Ravia.PushNotifications.Android", "native", "build.gradle.kts"));
        Assert.DoesNotContain("billing-ktx", billingGradle, StringComparison.Ordinal);
        Assert.DoesNotMatch("(?m)^\\s*implementation\\(", billingGradle);
        Assert.DoesNotMatch("(?m)^\\s*implementation\\(", pushGradle);
    }

    // ---- MF #7: 0 B steady-state render GC across 120 frames on populated Billing & Push UI ----

    [Fact]
    public async Task ZeroGc_BillingAndPushLab_120Frames()
    {
        var billing = new InMemoryBillingService().SeedDefaultCatalog();
        BillingProductsResult catalog = await billing.QueryProductsAsync(
            new BillingProductQuery[]
            {
                new("pro_monthly", BillingProductKind.AutoRenewableSubscription),
                new("pro_yearly", BillingProductKind.AutoRenewableSubscription),
                new("pro_lifetime", BillingProductKind.NonConsumable),
                new("credits_100", BillingProductKind.Consumable),
            });
        _ = await billing.PurchaseAsync(new BillingPurchaseRequest("pro_lifetime", BillingProductKind.NonConsumable));
        BillingTransactionsResult active = await billing.GetActiveEntitlementsAsync();

        var push = new InMemoryPushNotificationService();
        PushRegistrationResult reg = await push.RegisterAsync();
        _ = await push.SubscribeToTopicAsync("releases");

        var products = new BillingProduct[catalog.Products.Count];
        for (int i = 0; i < products.Length; i++) products[i] = catalog.Products[i];
        var entitlements = new BillingTransaction[active.Transactions.Count];
        for (int i = 0; i < entitlements.Length; i++) entitlements[i] = active.Transactions[i];
        string[] topics = push.GetSubscribedTopics();
        string redactedToken = PushTokenFormatter.FormatRedactedToken(reg.Token);

        using var arena = new FrameArena();
        var scene = new BillingAndPushRenderFixture(products, entitlements, topics, redactedToken, BillingStatus.Ok, push.PermissionStatus);

        // Warmup
        for (int i = 0; i < 8; i++)
        {
            FrameBuilder builder = arena.BeginFrame(960f, 720f, 2f);
            scene.Render(ref builder);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            FrameBuilder builder = arena.BeginFrame(960f, 720f, 2f);
            scene.Render(ref builder);
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, delta);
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

    [Fact]
    public void AndroidRuntimeGuards_MissingPlayOrFirebase_ReturnServiceUnavailableOrNotConfigured()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();

        // Missing Play Billing SDK returns ServiceUnavailable cleanly without throwing NoClassDefFoundError
        string billingFacade = File.ReadAllText(Path.Combine(root, "src", "Ravia.Billing.Android", "native", "src", "main", "kotlin", "dev", "raviaui", "billing", "RaviaBillingFacade.kt"));
        Assert.Contains("Class.forName(\"com.android.billingclient.api.BillingClient\")", billingFacade, StringComparison.Ordinal);
        string billingService = File.ReadAllText(Path.Combine(root, "src", "Ravia.Billing.Android", "AndroidBillingService.cs"));
        Assert.Contains("BillingStatus.ServiceUnavailable", billingService, StringComparison.Ordinal);

        // Missing Firebase SDK or google-services.json checks FirebaseApp.getApps and returns NotConfigured cleanly
        string fcmClient = File.ReadAllText(Path.Combine(root, "src", "Ravia.PushNotifications.Android", "native", "src", "main", "kotlin", "dev", "raviaui", "push", "RaviaFcmClient.kt"));
        Assert.Contains("FirebaseApp.getApps(context).isNotEmpty()", fcmClient, StringComparison.Ordinal);
        string pushService = File.ReadAllText(Path.Combine(root, "src", "Ravia.PushNotifications.Android", "AndroidPushNotificationService.cs"));
        Assert.Contains("PushStatus.NotConfigured", pushService, StringComparison.Ordinal);

        // Both Android native/.gitignore files ignore .kotlin/
        string billingGitignore = File.ReadAllText(Path.Combine(root, "src", "Ravia.Billing.Android", "native", ".gitignore"));
        string pushGitignore = File.ReadAllText(Path.Combine(root, "src", "Ravia.PushNotifications.Android", "native", ".gitignore"));
        Assert.Contains(".kotlin/", billingGitignore, StringComparison.Ordinal);
        Assert.Contains(".kotlin/", pushGitignore, StringComparison.Ordinal);

        // Round 2 lifecycle & sanitization invariants across iOS delegate and Android Kotlin bridges
        string iosDelegate = File.ReadAllText(Path.Combine(root, "src", "Ravia.Host.iOS", "IosRaviaAppDelegate.cs"));
        Assert.Contains("SerializeSanitizedDictionary(userInfo)", iosDelegate, StringComparison.Ordinal);
        Assert.Contains("(NSObject Value, bool Owned) SanitizeJsonObject", iosDelegate, StringComparison.Ordinal);
        Assert.Contains("double.IsNaN(d) || double.IsInfinity(d)", iosDelegate, StringComparison.Ordinal);
        Assert.Contains("sanitizedDict[keyStr] = valObj;", iosDelegate, StringComparison.Ordinal);
        Assert.DoesNotContain("SetValueForKey(", iosDelegate, StringComparison.Ordinal);

        string pushFacade = File.ReadAllText(Path.Combine(root, "src", "Ravia.PushNotifications.Android", "native", "src", "main", "kotlin", "dev", "raviaui", "push", "RaviaPushFacade.kt"));
        Assert.Contains("dispatchIfAttached(callback, MSG_TOKEN_REFRESHED", pushFacade, StringComparison.Ordinal);
        Assert.Contains("dispatchIfAttached(callback, MSG_MESSAGE_RECEIVED", pushFacade, StringComparison.Ordinal);

        string playClient = File.ReadAllText(Path.Combine(root, "src", "Ravia.Billing.Android", "native", "src", "main", "kotlin", "dev", "raviaui", "billing", "RaviaPlayBillingClient.kt"));
        Assert.Contains("cached.productType == expectedProductType", playClient, StringComparison.Ordinal);
        Assert.Contains("Failed to build BillingFlowParams.", playClient, StringComparison.Ordinal);
    }

    // ---- Helpers ----

    private static HashSet<string> ExtractKotlinJvmStaticMethods(string kotlinDir, string packagePrefix)
    {
        var methods = new HashSet<string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(kotlinDir, "*.kt"))
        {
            string text = File.ReadAllText(file);
            Match obj = KotlinObjectRegex().Match(text);
            if (!obj.Success)
            {
                continue;
            }

            string cls = packagePrefix + obj.Groups[1].Value;
            foreach (Match m in KotlinJvmStaticRegex().Matches(text))
            {
                _ = methods.Add(cls + "#" + m.Groups[1].Value + "#" + JniDescriptor(m.Groups[2].Value, m.Groups[3].Value));
            }
        }

        return methods;
    }

    private static void VerifyJniTableMatchesKotlin(string cs, HashSet<string> kotlin, int expectedCount, string tableName)
    {
        var classes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match m in JniClassConstRegex().Matches(cs))
        {
            classes[m.Groups[1].Value] = m.Groups[2].Value;
        }

        int checkedCount = 0;
        foreach (Match m in JniMethodRegex().Matches(cs))
        {
            string key = classes[m.Groups[1].Value] + "#" + m.Groups[2].Value + "#" + m.Groups[3].Value;
            Assert.True(kotlin.Contains(key), $"{tableName} entry has no matching Kotlin @JvmStatic: {key}");
            checkedCount++;
        }

        Assert.Equal(expectedCount, checkedCount);
    }

    private static string JniDescriptor(string parameters, string returnType)
    {
        var sb = new StringBuilder("(");
        foreach (string raw in parameters.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int colon = raw.IndexOf(':', StringComparison.Ordinal);
            _ = sb.Append(JniType(raw[(colon + 1)..].Trim()));
        }

        return sb.Append(')').Append(returnType.Length == 0 ? "V" : JniType(returnType)).ToString();
    }

    private static string JniType(string kotlinType) => kotlinType.TrimEnd('?') switch
    {
        "Int" => "I",
        "Long" => "J",
        "Boolean" => "Z",
        "Unit" => "V",
        "String" => "Ljava/lang/String;",
        "Context" => "Landroid/content/Context;",
        "Activity" => "Landroid/app/Activity;",
        "Intent" => "Landroid/content/Intent;",
        "Surface" => "Landroid/view/Surface;",
        "Handler.Callback" => "Landroid/os/Handler$Callback;",
        string other => throw new InvalidOperationException("Unmapped Kotlin JNI type: " + other),
    };

    private static void MakeExecutable(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
    }

    private static (int ExitCode, string StdErr) RunBash(
        string scriptPath,
        string[] args,
        Dictionary<string, string?> envOverrides)
    {
        var psi = new ProcessStartInfo("bash")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(scriptPath);
        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        foreach (KeyValuePair<string, string?> kvp in envOverrides)
        {
            psi.Environment[kvp.Key] = kvp.Value;
        }

        using Process proc = Process.Start(psi)!;
        string stderr = proc.StandardError.ReadToEnd();
        _ = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        return (proc.ExitCode, stderr);
    }

    [GeneratedRegex("@_cdecl\\(\"([a-z0-9_]+)\"\\)")]
    private static partial Regex CdeclRegex();

    [GeneratedRegex("EntryPoint = \"([a-z0-9_]+)\"")]
    private static partial Regex EntryPointRegex();

    [GeneratedRegex("(?m)^object\\s+(\\w+)")]
    private static partial Regex KotlinObjectRegex();

    [GeneratedRegex("@JvmStatic\\s+(?:@\\w+(?:\\([^)]*\\))?\\s+)*fun\\s+(\\w+)\\s*\\(([^)]*)\\)\\s*(?::\\s*([\\w.?]+))?")]
    private static partial Regex KotlinJvmStaticRegex();

    [GeneratedRegex("const string (\\w+)Class = \"([^\"]+)\";")]
    private static partial Regex JniClassConstRegex();

    [GeneratedRegex("new\\((\\w+)Class, \"(\\w+)\", \"([^\"]+)\"\\)")]
    private static partial Regex JniMethodRegex();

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

    private sealed class BillingAndPushRenderFixture(
        BillingProduct[] products,
        BillingTransaction[] entitlements,
        string[] topics,
        string redactedToken,
        BillingStatus billingStatus,
        PushPermissionStatus pushPerm)
    {
        private readonly string _billingStatusText = billingStatus.ToString();
        private readonly string _pushPermText = pushPerm.ToString();

        public void Render(ref FrameBuilder fb)
        {
            Style rootStyle = default;
            fb.OpenBox(in rootStyle);

            Style textStyle = default;
            fb.Text(in textStyle, $"Store: {_billingStatusText} · products {products.Length} · entitlements {entitlements.Length}");
            fb.Text(in textStyle, $"Push: {_pushPermText} · token {redactedToken} · topics {topics.Length}");

            for (int i = 0; i < products.Length; i++)
            {
                fb.Text(in textStyle, $"{products[i].Title} ({products[i].FormattedPrice})");
            }

            for (int i = 0; i < entitlements.Length; i++)
            {
                fb.Text(in textStyle, $"{entitlements[i].ProductId} · {entitlements[i].TransactionId}");
            }

            for (int i = 0; i < topics.Length; i++)
            {
                fb.Text(in textStyle, $"{topics[i]}");
            }

            fb.CloseBox();
        }
    }
}
