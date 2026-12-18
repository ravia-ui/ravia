namespace Ravia;

/// <summary>
/// Requested desktop/headless renderer selection policy (<c>M14</c> <c>SW1</c>).
/// </summary>
public enum RaviaRendererMode : byte
{
    /// <summary>
    /// Desktop default: try compatible hardware GPU adapters, then available system software GPU
    /// adapters (e.g., WARP/Lavapipe), then the built-in <c>tiny-skia</c> CPU renderer.
    /// </summary>
    Auto = 0,

    /// <summary>Require a hardware GPU device. Fails deterministically if none is available.</summary>
    HardwareOnly = 1,

    /// <summary>
    /// Bypass <c>wgpu</c> completely and render directly with the built-in <c>tiny-skia</c> CPU renderer.
    /// Never initializes graphics drivers or <c>wgpu</c>.
    /// </summary>
    SoftwareOnly = 2,
}

/// <summary>
/// Concrete rendering backend selected and active at runtime (<c>M14</c> <c>SW1</c>).
/// Values match Rust <c>abi_m14::RENDERER_BACKEND_*</c> constants verbatim.
/// </summary>
public enum RaviaRendererBackendKind : byte
{
    /// <summary>Renderer backend has not been initialized or could not be determined.</summary>
    Unknown = 0,

    /// <summary>Hardware-accelerated GPU backend (<c>wgpu</c> over Metal/Vulkan/D3D12).</summary>
    HardwareGpu = 1,

    /// <summary>System software GPU adapter through <c>wgpu</c> (e.g., Windows WARP or Linux Lavapipe).</summary>
    SystemSoftwareGpu = 2,

    /// <summary>Built-in <c>tiny-skia</c> CPU renderer with zero <c>wgpu</c> initialization.</summary>
    BuiltInCpu = 3,
}

/// <summary>
/// Structured startup or runtime renderer failure stage (<c>M14</c> <c>SW1</c>).
/// Values match Rust <c>abi_m14::FAILURE_STAGE_*</c> constants verbatim.
/// </summary>
public enum RaviaRendererFailureStage : byte
{
    /// <summary>No failure occurred.</summary>
    None = 0,

    /// <summary>The requested renderer mode is not compiled or supported on this platform.</summary>
    UnsupportedMode = 1,

    /// <summary>An environment or debug override conflicted with an explicit app requirement.</summary>
    EnvironmentPolicyConflict = 2,

    /// <summary>GPU adapter enumeration found no compatible adapter.</summary>
    AdapterEnumeration = 3,

    /// <summary>GPU logical device or pipeline creation failed.</summary>
    DeviceCreation = 4,

    /// <summary>OS graphics swapchain surface creation or configuration failed.</summary>
    SurfaceCreation = 5,

    /// <summary>Built-in CPU software renderer initialization failed.</summary>
    SoftwareInit = 6,

    /// <summary>Native OS CPU bitmap presenter initialization failed.</summary>
    PresenterInit = 7,

    /// <summary>All permitted hardware, system-software, and CPU fallback paths failed.</summary>
    AllBackendsFailed = 8,
}

/// <summary>
/// Origin of the effective renderer mode chosen by <see cref="RaviaRendererPolicyResolver"/>.
/// </summary>
public enum RaviaRendererPreferenceSource : byte
{
    /// <summary>Default desktop policy (<see cref="RaviaRendererMode.Auto"/>).</summary>
    Default = 0,

    /// <summary>Explicit non-default app policy (<see cref="RaviaRendererMode.HardwareOnly"/> or <see cref="RaviaRendererMode.SoftwareOnly"/>).</summary>
    AppPolicy = 1,

    /// <summary>Applied from the <c>RAVIA_RENDERER</c> environment variable under <see cref="RaviaRendererMode.Auto"/>.</summary>
    EnvironmentOverride = 2,

    /// <summary>Applied from an explicit test override (e.g., <c>ForceSystemSoftwareAdapter</c>).</summary>
    TestOverride = 3,
}

/// <summary>
/// Zero-GC result of resolving app policy, <c>RAVIA_RENDERER</c> environment override, and test flags (<c>M14</c> <c>SW1</c>).
/// </summary>
/// <param name="RequestedMode">The mode explicitly configured by the application.</param>
/// <param name="EffectiveMode">The resolved mode enforced during startup.</param>
/// <param name="Source">Which configuration layer determined <paramref name="EffectiveMode"/>.</param>
/// <param name="PreferSystemSoftwareAdapter">True when startup should request a system software GPU adapter (<c>wgpu</c> fallback) first.</param>
/// <param name="IgnoredEnvironmentOverride">True when <c>RAVIA_RENDERER</c> requested a mode blocked by an explicit app policy or test override.</param>
/// <param name="IsEnvironmentValueValid">False when <c>RAVIA_RENDERER</c> was non-empty but did not match a recognized mode token.</param>
public readonly record struct RaviaRendererResolution(
    RaviaRendererMode RequestedMode,
    RaviaRendererMode EffectiveMode,
    RaviaRendererPreferenceSource Source,
    bool PreferSystemSoftwareAdapter,
    bool IgnoredEnvironmentOverride,
    bool IsEnvironmentValueValid);

/// <summary>
/// Single bounded startup attempt recorded during renderer selection (0 B GC value type).
/// </summary>
/// <param name="AttemptIndex">Zero-based index of the attempt.</param>
/// <param name="BackendKind">Backend class attempted.</param>
/// <param name="FailureStage">Failure stage, or <see cref="RaviaRendererFailureStage.None"/> on success.</param>
/// <param name="StatusCode">Raw numeric <c>RaviaStatus</c> code returned by native/host initialization.</param>
/// <param name="Succeeded">True when this attempt succeeded.</param>
/// <param name="IsFallbackAdapter">True when the attempted adapter was a system software / fallback adapter.</param>
public readonly record struct RaviaRendererAttemptRecord(
    uint AttemptIndex,
    RaviaRendererBackendKind BackendKind,
    RaviaRendererFailureStage FailureStage,
    uint StatusCode,
    bool Succeeded,
    bool IsFallbackAdapter = false);

/// <summary>
/// Cold-path structured failure report surfaced to desktop native error dialogs and headless callers
/// when renderer initialization cannot continue (<c>M14</c> <c>SW1</c>).
/// </summary>
/// <param name="RequestedMode">Requested renderer mode.</param>
/// <param name="FailureStage">Terminal failure stage.</param>
/// <param name="StatusCode">Raw numeric <c>RaviaStatus</c> code from the failing step.</param>
/// <param name="AttemptCount">Total number of startup attempts made before terminating.</param>
/// <param name="Summary">Short, actionable user-facing failure summary.</param>
/// <param name="Detail">Optional technical detail (adapter/driver/policy notes).</param>
public readonly record struct RaviaRendererFailureInfo(
    RaviaRendererMode RequestedMode,
    RaviaRendererFailureStage FailureStage,
    uint StatusCode,
    int AttemptCount,
    string Summary,
    string? Detail = null);

/// <summary>
/// Active renderer identity, policy, and capability snapshot queryable with 0 B steady-state GC.
/// </summary>
/// <param name="RequestedMode">Mode requested by the app or environment.</param>
/// <param name="ActiveBackend">Concrete backend currently rendering frames.</param>
/// <param name="ActiveCapabilities">Live active <see cref="RenderCapabilities"/> mask.</param>
/// <param name="SoftwareCompiled">True when the built-in CPU renderer is compiled into the active native library.</param>
/// <param name="WgpuInitialized">True when a <c>wgpu</c> instance/device was initialized for this renderer.</param>
/// <param name="PreferSystemSoftwareAdapter">True when a system software GPU adapter was explicitly requested.</param>
/// <param name="IgnoredEnvironmentOverride">True when an incompatible <c>RAVIA_RENDERER</c> override was ignored.</param>
/// <param name="LastFailureStage">Last non-fatal fallback stage encountered before succeeding, if any.</param>
/// <param name="AdapterName">Cached startup adapter label (<c>null</c> for built-in CPU or uninitialized renderers).</param>
public readonly record struct RaviaRendererInfo(
    RaviaRendererMode RequestedMode,
    RaviaRendererBackendKind ActiveBackend,
    RenderCapabilities ActiveCapabilities,
    bool SoftwareCompiled,
    bool WgpuInitialized,
    bool PreferSystemSoftwareAdapter = false,
    bool IgnoredEnvironmentOverride = false,
    RaviaRendererFailureStage LastFailureStage = RaviaRendererFailureStage.None,
    string? AdapterName = null)
{
    /// <summary>Default hardware GPU renderer metadata used by legacy <c>IFrameRenderer</c> implementations.</summary>
    public static RaviaRendererInfo DefaultHardware { get; } = new(
        RequestedMode: RaviaRendererMode.Auto,
        ActiveBackend: RaviaRendererBackendKind.HardwareGpu,
        ActiveCapabilities: RenderCapabilities.AllGpu,
        SoftwareCompiled: true,
        WgpuInitialized: true);

    /// <summary>Default built-in CPU renderer metadata with zero <c>wgpu</c> initialization.</summary>
    public static RaviaRendererInfo DefaultBuiltInCpu { get; } = new(
        RequestedMode: RaviaRendererMode.SoftwareOnly,
        ActiveBackend: RaviaRendererBackendKind.BuiltInCpu,
        ActiveCapabilities: RenderCapabilities.None,
        SoftwareCompiled: true,
        WgpuInitialized: false);

    /// <summary>Returns a copy of this snapshot updated with the live <paramref name="capabilities"/> mask (0 B GC).</summary>
    public RaviaRendererInfo WithActiveCapabilities(RenderCapabilities capabilities) =>
        this with { ActiveCapabilities = capabilities };
}

/// <summary>
/// Exception thrown by headless callers or non-interactive startup paths when renderer selection fails terminally.
/// </summary>
public sealed class RaviaRendererSelectionException : Exception
{
    /// <summary>Creates an exception carrying a structured <see cref="RaviaRendererFailureInfo"/>.</summary>
    public RaviaRendererSelectionException(RaviaRendererFailureInfo failure, Exception? innerException = null)
        : base(FormatMessage(failure), innerException)
    {
        Failure = failure;
    }

    /// <summary>Structured failure payload describing the terminal renderer selection error.</summary>
    public RaviaRendererFailureInfo Failure { get; }

    private static string FormatMessage(in RaviaRendererFailureInfo failure) =>
        string.IsNullOrEmpty(failure.Detail)
            ? $"Renderer startup failed ({failure.FailureStage}, mode={failure.RequestedMode}, status={failure.StatusCode}): {failure.Summary}"
            : $"Renderer startup failed ({failure.FailureStage}, mode={failure.RequestedMode}, status={failure.StatusCode}): {failure.Summary} ({failure.Detail})";
}

/// <summary>
/// Checked dimension, stride, and byte-budget guardrails for CPU framebuffers (<c>M14</c> <c>SW2</c>),
/// matching Rust <c>abi_m14::checked_cpu_buffer_bytes</c> verbatim.
/// </summary>
public static class CpuPixelBufferBounds
{
    /// <summary>Maximum permitted CPU framebuffer width or height in physical pixels (<c>16384</c>).</summary>
    public const uint MaxDimension = 16_384u;

    /// <summary>Maximum permitted single CPU framebuffer allocation in bytes (<c>128 MiB</c>).</summary>
    public const ulong MaxBufferBytes = 128UL * 1024UL * 1024UL;

    /// <summary>Default bounded CPU image cache budget in bytes (<c>48 MiB</c>).</summary>
    public const ulong DefaultImageCacheBytes = 48UL * 1024UL * 1024UL;

    /// <summary>
    /// Validates <paramref name="width"/> and <paramref name="height"/> using checked 64-bit arithmetic (0 B GC).
    /// </summary>
    public static bool TryComputeBufferLength(
        uint width,
        uint height,
        out ulong byteLength,
        out bool exceedsBudget) =>
        TryComputeBufferLength(width, height, out _, out byteLength, out exceedsBudget);

    /// <summary>
    /// Validates <paramref name="width"/> and <paramref name="height"/> using checked 64-bit arithmetic (0 B GC).
    /// </summary>
    /// <param name="width">Physical width in pixels.</param>
    /// <param name="height">Physical height in pixels.</param>
    /// <param name="strideBytes">Row pitch in bytes (<c>width * 4</c>) on success, or <c>0</c> on failure.</param>
    /// <param name="byteLength">Total framebuffer byte length on success, or <c>0</c> on failure.</param>
    /// <param name="exceedsBudget">
    /// True when dimensions are valid (<c>1..=16384</c>) but exceed <see cref="MaxBufferBytes"/> (<c>128 MiB</c>),
    /// corresponding to <c>RaviaStatus.BudgetExceeded</c>.
    /// </param>
    /// <returns><c>true</c> when dimensions fit within both scalar and byte-budget bounds.</returns>
    public static bool TryComputeBufferLength(
        uint width,
        uint height,
        out uint strideBytes,
        out ulong byteLength,
        out bool exceedsBudget)
    {
        strideBytes = 0;
        byteLength = 0;
        exceedsBudget = false;

        if (width == 0u || height == 0u || width > MaxDimension || height > MaxDimension)
        {
            return false;
        }

        ulong stride = (ulong)width * 4UL;
        if (stride > uint.MaxValue)
        {
            return false;
        }

        ulong total = stride * height;
        if (total > MaxBufferBytes)
        {
            exceedsBudget = true;
            return false;
        }

        strideBytes = (uint)stride;
        byteLength = total;
        return true;
    }
}

/// <summary>
/// Pure, deterministic, zero-GC renderer policy resolver implementing the <c>M14</c> <c>SW1</c>
/// precedence rules for app policy, <c>RAVIA_RENDERER</c>, and system-adapter test overrides.
/// </summary>
public static class RaviaRendererPolicyResolver
{
    /// <summary>Environment variable name controlling desktop/test renderer overrides.</summary>
    public const string EnvironmentVariableName = "RAVIA_RENDERER";

    private enum ParsedEnvToken : byte
    {
        Unset = 0,
        Auto = 1,
        Hardware = 2,
        Software = 3,
        SystemSoftware = 4,
        Invalid = 5,
    }

    /// <summary>
    /// Resolves <paramref name="appRequestedMode"/> against <c>RAVIA_RENDERER</c> read from the process environment.
    /// </summary>
    public static RaviaRendererResolution ResolveFromEnvironment(
        RaviaRendererMode appRequestedMode,
        bool forceSystemSoftwareAdapter = false) =>
        Resolve(appRequestedMode, Environment.GetEnvironmentVariable(EnvironmentVariableName), forceSystemSoftwareAdapter);

    /// <summary>
    /// Resolves <paramref name="appRequestedMode"/> against an explicit <paramref name="environmentValue"/>
    /// string and <paramref name="forceSystemSoftwareAdapter"/> switch with 0 B GC.
    /// </summary>
    /// <remarks>
    /// Explicit <see cref="RaviaRendererMode.HardwareOnly"/> always wins over <c>RAVIA_RENDERER=software</c>,
    /// <c>RAVIA_RENDERER=system-software</c>, and <paramref name="forceSystemSoftwareAdapter"/>.
    /// Explicit <see cref="RaviaRendererMode.SoftwareOnly"/> always stays software-only.
    /// </remarks>
    public static RaviaRendererResolution Resolve(
        RaviaRendererMode appRequestedMode,
        string? environmentValue,
        bool forceSystemSoftwareAdapter = false)
    {
        ParsedEnvToken envToken = ParseEnvironmentToken(environmentValue);
        bool isEnvValid = envToken != ParsedEnvToken.Invalid;

        if (appRequestedMode == RaviaRendererMode.HardwareOnly)
        {
            bool ignoredEnv = envToken is ParsedEnvToken.Software or ParsedEnvToken.SystemSoftware;
            return new RaviaRendererResolution(
                RequestedMode: RaviaRendererMode.HardwareOnly,
                EffectiveMode: RaviaRendererMode.HardwareOnly,
                Source: RaviaRendererPreferenceSource.AppPolicy,
                PreferSystemSoftwareAdapter: false,
                IgnoredEnvironmentOverride: ignoredEnv,
                IsEnvironmentValueValid: isEnvValid);
        }

        if (appRequestedMode == RaviaRendererMode.SoftwareOnly)
        {
            bool ignoredEnv = envToken is ParsedEnvToken.Hardware or ParsedEnvToken.SystemSoftware;
            return new RaviaRendererResolution(
                RequestedMode: RaviaRendererMode.SoftwareOnly,
                EffectiveMode: RaviaRendererMode.SoftwareOnly,
                Source: RaviaRendererPreferenceSource.AppPolicy,
                PreferSystemSoftwareAdapter: false,
                IgnoredEnvironmentOverride: ignoredEnv,
                IsEnvironmentValueValid: isEnvValid);
        }

        // appRequestedMode == RaviaRendererMode.Auto
        if (forceSystemSoftwareAdapter)
        {
            bool ignoredEnv = envToken is ParsedEnvToken.Hardware or ParsedEnvToken.Software;
            return new RaviaRendererResolution(
                RequestedMode: RaviaRendererMode.Auto,
                EffectiveMode: RaviaRendererMode.Auto,
                Source: RaviaRendererPreferenceSource.TestOverride,
                PreferSystemSoftwareAdapter: true,
                IgnoredEnvironmentOverride: ignoredEnv,
                IsEnvironmentValueValid: isEnvValid);
        }

        return envToken switch
        {
            ParsedEnvToken.Hardware => new RaviaRendererResolution(
                RequestedMode: RaviaRendererMode.Auto,
                EffectiveMode: RaviaRendererMode.HardwareOnly,
                Source: RaviaRendererPreferenceSource.EnvironmentOverride,
                PreferSystemSoftwareAdapter: false,
                IgnoredEnvironmentOverride: false,
                IsEnvironmentValueValid: true),
            ParsedEnvToken.Software => new RaviaRendererResolution(
                RequestedMode: RaviaRendererMode.Auto,
                EffectiveMode: RaviaRendererMode.SoftwareOnly,
                Source: RaviaRendererPreferenceSource.EnvironmentOverride,
                PreferSystemSoftwareAdapter: false,
                IgnoredEnvironmentOverride: false,
                IsEnvironmentValueValid: true),
            ParsedEnvToken.SystemSoftware => new RaviaRendererResolution(
                RequestedMode: RaviaRendererMode.Auto,
                EffectiveMode: RaviaRendererMode.Auto,
                Source: RaviaRendererPreferenceSource.EnvironmentOverride,
                PreferSystemSoftwareAdapter: true,
                IgnoredEnvironmentOverride: false,
                IsEnvironmentValueValid: true),
            _ => new RaviaRendererResolution(
                RequestedMode: RaviaRendererMode.Auto,
                EffectiveMode: RaviaRendererMode.Auto,
                Source: RaviaRendererPreferenceSource.Default,
                PreferSystemSoftwareAdapter: false,
                IgnoredEnvironmentOverride: false,
                IsEnvironmentValueValid: isEnvValid),
        };
    }

    private static ParsedEnvToken ParseEnvironmentToken(string? raw)
    {
        if (raw is null)
        {
            return ParsedEnvToken.Unset;
        }

        ReadOnlySpan<char> trimmed = raw.AsSpan().Trim();
        if (trimmed.IsEmpty)
        {
            return ParsedEnvToken.Unset;
        }

        if (trimmed.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            return ParsedEnvToken.Auto;
        }

        if (trimmed.Equals("hardware", StringComparison.OrdinalIgnoreCase))
        {
            return ParsedEnvToken.Hardware;
        }

        if (trimmed.Equals("software", StringComparison.OrdinalIgnoreCase))
        {
            return ParsedEnvToken.Software;
        }

        if (trimmed.Equals("system-software", StringComparison.OrdinalIgnoreCase))
        {
            return ParsedEnvToken.SystemSoftware;
        }

        return ParsedEnvToken.Invalid;
    }
}
