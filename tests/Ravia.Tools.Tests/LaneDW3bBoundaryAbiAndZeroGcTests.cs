using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Ravia.Tests;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>
/// Lane D Wave 3b — Must-Fail #3 through #8: Apple Swift ABI parity &amp; local coexistence, Android Kotlin JNI parity &amp;
/// lazy SDK isolation, Android .aar auto-build parity &amp; clean-checkout pack rules, package boundaries, 0 B steady-state
/// render GC, and unbundled macOS / unconfigured Android runtime guards.
/// </summary>
public sealed partial class LaneDW3bBoundaryAbiAndZeroGcTests
{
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

    [GeneratedRegex("(?m)^object\\s+(\\w+)")]
    private static partial Regex KotlinObjectRegex();

    [GeneratedRegex("@JvmStatic\\s+(?:@\\w+(?:\\([^)]*\\))?\\s+)*fun\\s+(\\w+)\\s*\\(([^)]*)\\)\\s*(?::\\s*([\\w.?]+))?")]
    private static partial Regex KotlinJvmStaticRegex();

    [GeneratedRegex("const string (\\w+)Class = \"([^\"]+)\";")]
    private static partial Regex JniClassConstRegex();

    [GeneratedRegex("new\\((\\w+)Class, \"(\\w+)\", \"([^\"]+)\"\\)")]
    private static partial Regex JniMethodRegex();
}
