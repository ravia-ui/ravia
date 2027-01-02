namespace Ravia.Gpu;

/// <summary>
/// Raw state of the managed <c>AppContext</c> switch <c>"Ravia.EnableSoftwareRenderer"</c>.
/// </summary>
internal enum RaviaSoftwareRendererSwitchState : byte
{
    /// <summary>Switch was not configured (<c>AppContext.TryGetSwitch</c> returned <c>false</c>).</summary>
    Unset = 0,

    /// <summary>Switch was explicitly configured to <c>true</c>.</summary>
    Enabled = 1,

    /// <summary>Switch was explicitly configured to <c>false</c>.</summary>
    Disabled = 2,
}

/// <summary>
/// Evaluated managed software-renderer permission state (0 B GC value type), kept strictly
/// separate from native compile-time capability (<see cref="RaviaNativeRendererCapabilities.IsSoftwareCompiled"/>).
/// </summary>
internal readonly record struct RaviaSoftwareRendererPolicyState(
    bool HasExplicitSwitch,
    bool ExplicitSwitchValue,
    bool IsMobile)
{
    /// <summary>Normalized switch state (<see cref="RaviaSoftwareRendererSwitchState.Unset"/>, <see cref="RaviaSoftwareRendererSwitchState.Enabled"/>, or <see cref="RaviaSoftwareRendererSwitchState.Disabled"/>).</summary>
    public RaviaSoftwareRendererSwitchState SwitchState =>
        !HasExplicitSwitch
            ? RaviaSoftwareRendererSwitchState.Unset
            : (ExplicitSwitchValue
                ? RaviaSoftwareRendererSwitchState.Enabled
                : RaviaSoftwareRendererSwitchState.Disabled);

    /// <summary>
    /// True when explicit direct creation of <see cref="RaviaSoftwareRenderer"/> (and desktop
    /// <see cref="RaviaRendererMode.SoftwareOnly"/>) is permitted by managed configuration.
    /// </summary>
    public bool IsDirectCreationAllowed =>
        IsMobile
            ? HasExplicitSwitch && ExplicitSwitchValue
            : !HasExplicitSwitch || ExplicitSwitchValue;

    /// <summary>
    /// True when host automatic GPU-to-CPU fallback is permitted by managed configuration.
    /// Always <c>false</c> on mobile (<c>iOS</c> / <c>Android</c>) across all switch values.
    /// </summary>
    public bool IsHostAutomaticFallbackAllowed =>
        !IsMobile && (!HasExplicitSwitch || ExplicitSwitchValue);

    /// <summary>True when the app explicitly set <c>RaviaEnableSoftwareRenderer=false</c>.</summary>
    public bool IsExplicitlyDisabled => HasExplicitSwitch && !ExplicitSwitchValue;

    /// <summary>True when running on mobile with <c>RaviaEnableSoftwareRenderer</c> unset.</summary>
    public bool IsDisabledByDefaultOnMobile => IsMobile && !HasExplicitSwitch;
}

/// <summary>
/// Internal seam allowing startup probes and test doubles to supply an explicit
/// <see cref="RaviaSoftwareRendererPolicyState"/> without adding public APIs.
/// </summary>
internal interface ISoftwareRendererPolicySource
{
    /// <summary>Evaluated managed software-renderer permission state for this probe.</summary>
    RaviaSoftwareRendererPolicyState SoftwarePolicy { get; }
}

/// <summary>
/// Process-cached managed software-renderer permission policy backed by the
/// <c>AppContext</c> switch <c>"Ravia.EnableSoftwareRenderer"</c> (<c>DX3</c> <c>W5.1</c>).
/// </summary>
internal static class RaviaSoftwareRendererPolicy
{
    /// <summary>Canonical <c>AppContext</c> switch name emitted by <c>Ravia.App.Native.targets</c>.</summary>
    internal const string AppContextSwitchName = "Ravia.EnableSoftwareRenderer";

    private static readonly RaviaSoftwareRendererPolicyState s_current = ReadFromAppContext();

    /// <summary>Process-cached managed policy state read once at startup / first use (0 B GC).</summary>
    internal static RaviaSoftwareRendererPolicyState Current => s_current;

    /// <summary>True when the current process allows direct <see cref="RaviaSoftwareRenderer"/> creation (0 B GC).</summary>
    internal static bool IsAllowed => s_current.IsDirectCreationAllowed;

    /// <summary>True when the current process allows host automatic GPU-to-CPU fallback (0 B GC; always <c>false</c> on mobile).</summary>
    internal static bool IsHostFallbackAllowed => s_current.IsHostAutomaticFallbackAllowed;

    /// <summary>True when the current process targets iOS or Android (0 B GC).</summary>
    internal static bool IsCurrentPlatformMobile() =>
        OperatingSystem.IsIOS() || OperatingSystem.IsAndroid();

    /// <summary>
    /// Pure, deterministic evaluator for the 3×3 managed software-renderer permission matrix
    /// (Desktop/Mobile × Unset/<c>true</c>/<c>false</c>) with 0 B GC.
    /// </summary>
    internal static RaviaSoftwareRendererPolicyState Evaluate(bool hasSwitch, bool switchValue, bool isMobile) =>
        new(
            HasExplicitSwitch: hasSwitch,
            ExplicitSwitchValue: hasSwitch && switchValue,
            IsMobile: isMobile);

    /// <summary>Formats a concise diagnostic label describing the managed policy state (cold path).</summary>
    internal static string FormatPolicyLabel(RaviaSoftwareRendererPolicyState state) =>
        (state.IsMobile, state.SwitchState) switch
        {
            (false, RaviaSoftwareRendererSwitchState.Unset) => "allowed (desktop default; RaviaEnableSoftwareRenderer unset)",
            (false, RaviaSoftwareRendererSwitchState.Enabled) => "allowed (RaviaEnableSoftwareRenderer=true)",
            (false, RaviaSoftwareRendererSwitchState.Disabled) => "disabled (RaviaEnableSoftwareRenderer=false)",
            (true, RaviaSoftwareRendererSwitchState.Unset) => "disabled (mobile default; RaviaEnableSoftwareRenderer unset; host fallback off)",
            (true, RaviaSoftwareRendererSwitchState.Enabled) => "direct-only (mobile RaviaEnableSoftwareRenderer=true; host fallback off)",
            (true, RaviaSoftwareRendererSwitchState.Disabled) => "disabled (mobile RaviaEnableSoftwareRenderer=false; host fallback off)",
            _ => "disabled",
        };

    /// <summary>Formats a short user-facing failure summary when managed policy blocks software rendering (cold path).</summary>
    internal static string FormatDisabledSummary(
        RaviaSoftwareRendererPolicyState state,
        bool forHostAutomaticFallback = false)
    {
        if (forHostAutomaticFallback && state.IsMobile)
        {
            return "Built-in CPU host automatic fallback is disabled on mobile.";
        }

        if (state.IsExplicitlyDisabled)
        {
            return "Built-in CPU software renderer is disabled by managed configuration (RaviaEnableSoftwareRenderer=false).";
        }

        return "Built-in CPU software renderer is disabled by default on mobile (RaviaEnableSoftwareRenderer unset).";
    }

    /// <summary>Formats a detailed diagnostic distinguishing compiled native support from managed policy (cold path).</summary>
    internal static string FormatDisabledDetail(
        RaviaSoftwareRendererPolicyState state,
        bool forHostAutomaticFallback = false)
    {
        if (forHostAutomaticFallback && state.IsMobile && state.IsDirectCreationAllowed)
        {
            return "Built-in CPU software renderer is compiled and enabled for explicit direct creation on mobile " +
                   "(RaviaEnableSoftwareRenderer=true), but mobile host automatic fallback is always off.";
        }

        if (state.IsExplicitlyDisabled)
        {
            return "Built-in CPU software renderer is compiled into the native library, but disabled by managed app configuration " +
                   "(RaviaEnableSoftwareRenderer=false / AppContext switch 'Ravia.EnableSoftwareRenderer'=false).";
        }

        return "Built-in CPU software renderer is compiled into the native library, but disabled by default on mobile " +
               "(RaviaEnableSoftwareRenderer unset / AppContext switch 'Ravia.EnableSoftwareRenderer' unset; mobile host fallback is always off).";
    }

    private static RaviaSoftwareRendererPolicyState ReadFromAppContext()
    {
        bool hasSwitch = AppContext.TryGetSwitch(AppContextSwitchName, out bool configured);
        return Evaluate(hasSwitch, configured, IsCurrentPlatformMobile());
    }
}
