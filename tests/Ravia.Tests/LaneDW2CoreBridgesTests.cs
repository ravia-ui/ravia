using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Ravia.Bridge;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW2CoreBridgesTests
{
    [Fact]
    public void AndroidBiometricPromptSelector_EnforcesExactFourTierContract_AcrossApi27To35()
    {
        // API < 28: Unsupported.
        AndroidBiometricPromptConfig api27 = MobileBridgeMapping.SelectAndroidBiometricPromptConfig(27, allowDeviceCredentialFallback: true);
        Assert.False(api27.Supported);

        // API 28: No BiometricManager, mandatory SetNegativeButton, zero authenticator mask.
        AndroidBiometricPromptConfig api28 = MobileBridgeMapping.SelectAndroidBiometricPromptConfig(28, allowDeviceCredentialFallback: true);
        Assert.True(api28.Supported);
        Assert.False(api28.UseBiometricManager);
        Assert.False(api28.UseAllowedAuthenticators);
        Assert.False(api28.UseDeviceCredentialAllowedFlag);
        Assert.True(api28.RequiresNegativeButton);
        Assert.Equal(0, api28.AllowedAuthenticatorsMask);

        // API 29: BiometricManager present; SetDeviceCredentialAllowed mutually exclusive with SetNegativeButton.
        AndroidBiometricPromptConfig api29Fallback = MobileBridgeMapping.SelectAndroidBiometricPromptConfig(29, allowDeviceCredentialFallback: true);
        Assert.True(api29Fallback.Supported);
        Assert.True(api29Fallback.UseBiometricManager);
        Assert.False(api29Fallback.UseAllowedAuthenticators);
        Assert.True(api29Fallback.UseDeviceCredentialAllowedFlag);
        Assert.False(api29Fallback.RequiresNegativeButton);

        AndroidBiometricPromptConfig api29BioOnly = MobileBridgeMapping.SelectAndroidBiometricPromptConfig(29, allowDeviceCredentialFallback: false);
        Assert.True(api29BioOnly.Supported);
        Assert.False(api29BioOnly.UseDeviceCredentialAllowedFlag);
        Assert.True(api29BioOnly.RequiresNegativeButton);

        // API 30: SetAllowedAuthenticators MUST NEVER combine BIOMETRIC_WEAK | DEVICE_CREDENTIAL (IllegalArgumentException on Android 11).
        AndroidBiometricPromptConfig api30Fallback = MobileBridgeMapping.SelectAndroidBiometricPromptConfig(30, allowDeviceCredentialFallback: true);
        Assert.True(api30Fallback.Supported);
        Assert.True(api30Fallback.UseAllowedAuthenticators);
        Assert.False(api30Fallback.UseDeviceCredentialAllowedFlag);
        Assert.False(api30Fallback.RequiresNegativeButton);
        Assert.Equal(
            MobileBridgeMapping.AndroidAuthenticatorBiometricStrong | MobileBridgeMapping.AndroidAuthenticatorDeviceCredential,
            api30Fallback.AllowedAuthenticatorsMask);
        Assert.NotEqual(
            MobileBridgeMapping.AndroidAuthenticatorBiometricWeak | MobileBridgeMapping.AndroidAuthenticatorDeviceCredential,
            api30Fallback.AllowedAuthenticatorsMask);

        AndroidBiometricPromptConfig api30BioOnly = MobileBridgeMapping.SelectAndroidBiometricPromptConfig(30, allowDeviceCredentialFallback: false);
        Assert.True(api30BioOnly.RequiresNegativeButton);
        Assert.Equal(MobileBridgeMapping.AndroidAuthenticatorBiometricStrong, api30BioOnly.AllowedAuthenticatorsMask);

        // API 31+: BIOMETRIC_STRONG | BIOMETRIC_WEAK | DEVICE_CREDENTIAL valid and omits negative button when credential allowed.
        AndroidBiometricPromptConfig api31Fallback = MobileBridgeMapping.SelectAndroidBiometricPromptConfig(31, allowDeviceCredentialFallback: true);
        Assert.True(api31Fallback.UseAllowedAuthenticators);
        Assert.False(api31Fallback.RequiresNegativeButton);
        Assert.Equal(
            MobileBridgeMapping.AndroidAuthenticatorBiometricStrong |
            MobileBridgeMapping.AndroidAuthenticatorBiometricWeak |
            MobileBridgeMapping.AndroidAuthenticatorDeviceCredential,
            api31Fallback.AllowedAuthenticatorsMask);

        AndroidBiometricPromptConfig api35BioOnly = MobileBridgeMapping.SelectAndroidBiometricPromptConfig(35, allowDeviceCredentialFallback: false);
        Assert.True(api35BioOnly.RequiresNegativeButton);
        Assert.Equal(
            MobileBridgeMapping.AndroidAuthenticatorBiometricStrong | MobileBridgeMapping.AndroidAuthenticatorBiometricWeak,
            api35BioOnly.AllowedAuthenticatorsMask);
    }

    [Fact]
    public void MobileProjects_HaveZeroMauiControls_ZeroAndroidX_AndIdempotentAndroidLifecycleAttachment()
    {
        string repoRoot = LocateRepoRoot();
        string[] projectPaths =
        [
            Path.Combine(repoRoot, "src", "Ravia.Bridge.MauiEssentials", "Ravia.Bridge.MauiEssentials.csproj"),
            Path.Combine(repoRoot, "src", "Ravia.Host.iOS", "Ravia.Host.iOS.csproj"),
            Path.Combine(repoRoot, "src", "Ravia.Host.Android", "Ravia.Host.Android.csproj"),
            Path.Combine(repoRoot, "src", "Ravia.Host.Android.Core", "Ravia.Host.Android.Core.csproj"),
            Path.Combine(repoRoot, "src", "Ravia.Video.Android", "Ravia.Video.Android.csproj"),
        ];

        foreach (string csproj in projectPaths)
        {
            Assert.True(File.Exists(csproj), $"Expected project file at {csproj}");
            XDocument doc = XDocument.Load(csproj);
            IEnumerable<string> refs = doc.Descendants()
                .Where(e => e.Name.LocalName is "PackageReference" or "ProjectReference" or "Reference")
                .Select(e => (string?)e.Attribute("Include") ?? string.Empty);

            foreach (string reference in refs)
            {
                Assert.DoesNotContain("Microsoft.Maui.Controls", reference, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Xamarin.AndroidX", reference, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("AndroidX.", reference, StringComparison.OrdinalIgnoreCase);
            }
        }

        // Verify per-capability Maui.Essentials builder extensions guard Android Platform.Init idempotently via ConditionalWeakTable.
        string adaptersPath = Path.Combine(repoRoot, "src", "Ravia.Bridge.MauiEssentials", "MauiEssentialsAdapters.M6a1.cs");
        string adaptersText = File.ReadAllText(adaptersPath);
        Assert.Contains("ConditionalWeakTable<RaviaAppBuilder, object>", adaptersText, StringComparison.Ordinal);
        Assert.Contains("internal sealed class MauiEssentialsAndroidLifecyclePlugin", adaptersText, StringComparison.Ordinal);

        string builderExtPath = Path.Combine(repoRoot, "src", "Ravia.Bridge.MauiEssentials", "MauiEssentialsBuilderExtensions.cs");
        string builderExtText = File.ReadAllText(builderExtPath);
        Assert.Contains("UseMauiEssentialsBiometrics", builderExtText, StringComparison.Ordinal);
        Assert.Contains("AttachAndroidLifecycleIfNeeded(builder);", builderExtText, StringComparison.Ordinal);
    }

    [Fact]
    public void AppBuilder_ExposesFluentWindowAndMacOsBridgeExtensions()
    {
        var closeGuard = new DelegateWindowCloseGuard(static () => true);
        var builder = RaviaAppBuilder.Create()
            .UseTitle("Ravia Studio")
            .UseWindowPosition(120f, 80f)
            .UseWindowConstraints(new WindowConstraints(MinWidth: 480f, MinHeight: 320f, MaxWidth: 1600f, MaxHeight: 1000f))
            .UseTitleBarStyle(WindowTitleBarStyle.InsetCustom)
            .UseFileDrop(true)
            .UseShutdownMode(WindowShutdownMode.OnMainWindowClose)
            .UseWindowCloseGuard(closeGuard)
            .UseMacOsLauncher()
            .UseMacOsPreferences()
            .UseMacOsConnectivity()
            .UseMacOsAppInfo()
            .UseMacOsDeviceInfo()
            .UseMacOsPermissions()
            .UseMacOsGeolocation()
            .UseMacOsSensors()
            .UseMacOsWakelock()
            .UseMacOsBiometrics()
            .UseMacOsAccessibilityAnnouncer()
            .UseRoot<MinimalRootComponent>();

        RaviaAppConfiguration config = builder.BuildConfiguration();
        WindowOptions opts = config.ToWindowOptions();

        Assert.Equal("Ravia Studio", opts.Title);
        Assert.Equal(120f, opts.InitialX);
        Assert.Equal(80f, opts.InitialY);
        Assert.Equal(480f, opts.MinLogicalWidth);
        Assert.Equal(320f, opts.MinLogicalHeight);
        Assert.Equal(1600f, opts.MaxLogicalWidth);
        Assert.Equal(1000f, opts.MaxLogicalHeight);
        Assert.Equal(WindowTitleBarStyle.InsetCustom, opts.TitleBarStyle);
        Assert.True(opts.EnableFileDrop);
        Assert.Equal(WindowShutdownMode.OnMainWindowClose, opts.ShutdownMode);
        Assert.Same(closeGuard, opts.CloseGuard);
    }

    private sealed class MinimalRootComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenBox(Style.Default, selfId.Value, 1);
            b.CloseBox();
        }
    }

    private static string LocateRepoRoot([CallerFilePath] string callerPath = "")
    {
        DirectoryInfo? dir = Directory.GetParent(callerPath);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }

}
