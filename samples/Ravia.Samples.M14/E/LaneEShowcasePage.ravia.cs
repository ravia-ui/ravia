using System.Globalization;
using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Samples.M14.E;

/// <summary>
/// Interactive Lane E (<c>E7b</c>) showcase tab demonstrating <c>SW1</c> renderer policy resolution,
/// live native renderer capability probing, checked <c>SW3</c> pixel-buffer memory footprints,
/// <c>SW4</c> packaging/CLI telemetry, and a deterministic flat-fill parity swatch with zero
/// <c>Ravia.Testing</c> dependency and <c>0 B</c> steady-state GC.
/// </summary>
public partial class LaneEShowcasePage : RaviaComponent
{
    private static readonly string?[] s_envValues =
    [
        null,
        "auto",
        "hardware",
        "software",
        "system-software",
        "invalid-mode",
    ];

    private RaviaRendererMode _appMode = RaviaRendererMode.Auto;
    private int _envIndex;
    private bool _forceSystemSoftware;

    private string _statusText = string.Empty;
    private string _forceSysLabel = "ForceSys: Off";
    private string _effectiveLabel = string.Empty;
    private string _sourceLabel = string.Empty;
    private string _ignoredLabel = string.Empty;

    private readonly string _capsSummary;
    private readonly string _budget1xText;
    private readonly string _budget2xText;
    private readonly string _budget4kText;
    private readonly string _cliSummary;
    private readonly string _packagingSummary;

    /// <summary>Initializes the Lane E showcase page and queries static native capabilities once.</summary>
    public LaneEShowcasePage()
    {
        RaviaNativeRendererCapabilities caps = RaviaSoftwareRenderer.QueryNativeCapabilities();
        bool hasPolicySwitch = AppContext.TryGetSwitch("Ravia.EnableSoftwareRenderer", out bool policyEnabled);
        bool isMobile = OperatingSystem.IsIOS() || OperatingSystem.IsAndroid();
        string managedPolicy = isMobile
            ? (hasPolicySwitch && policyEnabled ? "DirectOnly" : "Disabled")
            : (!hasPolicySwitch || policyEnabled ? "Allowed" : "Disabled");
        _capsSummary = string.Create(
            CultureInfo.InvariantCulture,
            $"ABI v{caps.AbiVersion} · Compiled={caps.IsSoftwareCompiled} · Policy={managedPolicy} · HwProbe={caps.IsHardwareProbeSupported} · MaxBuf={caps.MaxCpuBufferMiB} MiB · Cache={caps.DefaultCpuImageCacheMiB} MiB");

        _budget1xText = FormatResolutionBudget(960u, 620u);
        _budget2xText = FormatResolutionBudget(1920u, 1240u);
        _budget4kText = FormatResolutionBudget(3840u, 2160u);

        RaviaRendererResolution processResolution = RaviaRendererCli.ResolvePolicy(
            RaviaRendererMode.Auto,
            Environment.GetCommandLineArgs(),
            Environment.GetEnvironmentVariable(RaviaRendererPolicyResolver.EnvironmentVariableName));
        _cliSummary = string.Create(
            CultureInfo.InvariantCulture,
            $"Process Policy: {processResolution.EffectiveMode} (Source={processResolution.Source}, PreferSysSw={processResolution.PreferSystemSoftwareAdapter}) · CLI: ravia run/preview --renderer software");
        _packagingSummary = "SW3 Release (Apple Silicon): 960x620@1x p95 0.25/0.74/3.56 ms · 2x 12.30 ms · 4K 63.28 MiB · 0 B GC · Unified engine (managed policy switch)";

        RecomputePolicyLabels();
    }

    private void SelectModeAuto() => SetAppMode(RaviaRendererMode.Auto);

    private void SelectModeHardware() => SetAppMode(RaviaRendererMode.HardwareOnly);

    private void SelectModeSoftware() => SetAppMode(RaviaRendererMode.SoftwareOnly);

    private void ToggleForceSystemSoftware()
    {
        _forceSystemSoftware = !_forceSystemSoftware;
        _forceSysLabel = _forceSystemSoftware ? "ForceSys: On" : "ForceSys: Off";
        RecomputePolicyLabels();
        StateHasChanged();
    }

    private void SelectEnvUnset() => SetEnvIndex(0);

    private void SelectEnvAuto() => SetEnvIndex(1);

    private void SelectEnvHardware() => SetEnvIndex(2);

    private void SelectEnvSoftware() => SetEnvIndex(3);

    private void SelectEnvSystemSoftware() => SetEnvIndex(4);

    private void SelectEnvInvalid() => SetEnvIndex(5);

    private void SetAppMode(RaviaRendererMode mode)
    {
        if (_appMode == mode)
        {
            return;
        }

        _appMode = mode;
        RecomputePolicyLabels();
        StateHasChanged();
    }

    private void SetEnvIndex(int index)
    {
        if (_envIndex == index)
        {
            return;
        }

        _envIndex = index;
        RecomputePolicyLabels();
        StateHasChanged();
    }

    private void RecomputePolicyLabels()
    {
        string? envValue = s_envValues[_envIndex];
        RaviaRendererResolution res = RaviaRendererPolicyResolver.Resolve(
            _appMode,
            envValue,
            _forceSystemSoftware);

        _effectiveLabel = string.Create(
            CultureInfo.InvariantCulture,
            $"Effective: {res.EffectiveMode} (PreferSysSw={res.PreferSystemSoftwareAdapter})");
        _sourceLabel = string.Create(
            CultureInfo.InvariantCulture,
            $"Source: {res.Source}");
        _ignoredLabel = string.Create(
            CultureInfo.InvariantCulture,
            $"IgnoredEnv: {res.IgnoredEnvironmentOverride} · EnvValid: {res.IsEnvironmentValueValid}");
        _statusText = string.Create(
            CultureInfo.InvariantCulture,
            $"E7b Live · {res.EffectiveMode} ({res.Source})");
    }

    private static string FormatResolutionBudget(uint width, uint height)
    {
        if (!CpuPixelBufferBounds.TryComputeBufferLength(width, height, out _, out ulong oneBufBytes, out _))
        {
            return "Exceeds 128 MiB guardrail";
        }

        double oneMiB = oneBufBytes / (1024.0 * 1024.0);
        double twoMiB = oneMiB * 2.0;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"1 buf: {oneMiB:F2} MiB · 2 buf: {twoMiB:F2} MiB");
    }
}
