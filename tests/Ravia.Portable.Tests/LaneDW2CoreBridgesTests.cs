using Ravia.Host;
using Xunit;

namespace Ravia.Portable.Tests;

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
}
