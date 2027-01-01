using Xunit;

namespace Ravia.Runtime.Tests;

public sealed class PreWave7M14SyncTests
{
    // Must-Fail #2: Complete SW1 precedence truth table.
    [Theory]
    [InlineData(RaviaRendererMode.HardwareOnly, null, false, RaviaRendererMode.HardwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, false, true)]
    [InlineData(RaviaRendererMode.HardwareOnly, "auto", false, RaviaRendererMode.HardwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, false, true)]
    [InlineData(RaviaRendererMode.HardwareOnly, "hardware", false, RaviaRendererMode.HardwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, false, true)]
    [InlineData(RaviaRendererMode.HardwareOnly, "software", false, RaviaRendererMode.HardwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, true, true)]
    [InlineData(RaviaRendererMode.HardwareOnly, "system-software", false, RaviaRendererMode.HardwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, true, true)]
    [InlineData(RaviaRendererMode.HardwareOnly, "software", true, RaviaRendererMode.HardwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, true, true)]
    [InlineData(RaviaRendererMode.HardwareOnly, "bad-value", true, RaviaRendererMode.HardwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, false, false)]
    [InlineData(RaviaRendererMode.SoftwareOnly, null, false, RaviaRendererMode.SoftwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, false, true)]
    [InlineData(RaviaRendererMode.SoftwareOnly, "software", false, RaviaRendererMode.SoftwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, false, true)]
    [InlineData(RaviaRendererMode.SoftwareOnly, "hardware", false, RaviaRendererMode.SoftwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, true, true)]
    [InlineData(RaviaRendererMode.SoftwareOnly, "system-software", true, RaviaRendererMode.SoftwareOnly, RaviaRendererPreferenceSource.AppPolicy, false, true, true)]
    [InlineData(RaviaRendererMode.Auto, null, false, RaviaRendererMode.Auto, RaviaRendererPreferenceSource.Default, false, false, true)]
    [InlineData(RaviaRendererMode.Auto, "  auto  ", false, RaviaRendererMode.Auto, RaviaRendererPreferenceSource.Default, false, false, true)]
    [InlineData(RaviaRendererMode.Auto, null, true, RaviaRendererMode.Auto, RaviaRendererPreferenceSource.TestOverride, true, false, true)]
    [InlineData(RaviaRendererMode.Auto, "HARDWARE", false, RaviaRendererMode.HardwareOnly, RaviaRendererPreferenceSource.EnvironmentOverride, false, false, true)]
    [InlineData(RaviaRendererMode.Auto, "hardware", true, RaviaRendererMode.Auto, RaviaRendererPreferenceSource.TestOverride, true, true, true)]
    [InlineData(RaviaRendererMode.Auto, "  SoFtWaRe ", false, RaviaRendererMode.SoftwareOnly, RaviaRendererPreferenceSource.EnvironmentOverride, false, false, true)]
    [InlineData(RaviaRendererMode.Auto, "system-software", false, RaviaRendererMode.Auto, RaviaRendererPreferenceSource.EnvironmentOverride, true, false, true)]
    [InlineData(RaviaRendererMode.Auto, "system-software", true, RaviaRendererMode.Auto, RaviaRendererPreferenceSource.TestOverride, true, false, true)]
    [InlineData(RaviaRendererMode.Auto, "unknown-mode", false, RaviaRendererMode.Auto, RaviaRendererPreferenceSource.Default, false, false, false)]
    public void PreWave7_PolicyResolver_FullPrecedenceTruthTable(
        RaviaRendererMode appMode,
        string? envValue,
        bool forceSystemSoftware,
        RaviaRendererMode expectedEffective,
        RaviaRendererPreferenceSource expectedSource,
        bool expectedPreferSystemSoftware,
        bool expectedIgnoredEnv,
        bool expectedEnvValid)
    {
        RaviaRendererResolution result = RaviaRendererPolicyResolver.Resolve(appMode, envValue, forceSystemSoftware);
        Assert.Equal(appMode, result.RequestedMode);
        Assert.Equal(expectedEffective, result.EffectiveMode);
        Assert.Equal(expectedSource, result.Source);
        Assert.Equal(expectedPreferSystemSoftware, result.PreferSystemSoftwareAdapter);
        Assert.Equal(expectedIgnoredEnv, result.IgnoredEnvironmentOverride);
        Assert.Equal(expectedEnvValid, result.IsEnvironmentValueValid);
    }
}
