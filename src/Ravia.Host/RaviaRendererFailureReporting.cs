using System.Globalization;
using System.Text;
using Ravia.Gpu;

namespace Ravia.Host;

/// <summary>
/// Structured cold-path presentation payload formatted from a terminal <see cref="RaviaRendererFailureInfo"/>
/// and its bounded <see cref="RaviaRendererAttemptRecord"/> trace (<c>M14</c> <c>D7b</c>).
/// </summary>
/// <param name="Title">Short dialog/error heading.</param>
/// <param name="InformativeText">Structured multi-line failure details, status, and attempt trace.</param>
/// <param name="Remediation">Actionable stage-specific remediation guidance.</param>
/// <param name="ConsoleSummary">Complete stderr summary combining title, details, and remediation.</param>
public readonly record struct RaviaRendererFailureMessage(
    string Title,
    string InformativeText,
    string Remediation,
    string ConsoleSummary);

/// <summary>
/// Host seam for reporting terminal renderer startup failures to interactive users (e.g., native
/// macOS <c>NSAlert</c>) or headless/test sinks without blocking automated test runs (<c>M14</c> <c>D7b</c>).
/// </summary>
public interface IRendererFailureReporter
{
    /// <summary>Reports a terminal startup renderer failure along with its bounded attempt trace.</summary>
    /// <param name="failure">Structured terminal failure payload.</param>
    /// <param name="attempts">Ordered startup attempts executed prior to terminating.</param>
    /// <param name="isInteractiveSession">True for primary interactive desktop startup; false for headless or smoke-check runs.</param>
    void ReportTerminalFailure(
        in RaviaRendererFailureInfo failure,
        ReadOnlySpan<RaviaRendererAttemptRecord> attempts,
        bool isInteractiveSession);
}

/// <summary>
/// Pure, cross-platform formatter and suppression policy for terminal renderer startup failures (<c>M14</c> <c>D7b</c>).
/// </summary>
public static class RaviaRendererFailureFormatter
{
    /// <summary>
    /// Environment variable name that suppresses native OS modal error dialogs when set to a truthy value
    /// (<c>1</c>, <c>true</c>, or <c>yes</c>).
    /// </summary>
    public const string SuppressDialogEnvironmentVariable = "RAVIA_NO_ERROR_DIALOG";

    /// <summary>
    /// Returns <c>true</c> when native OS modal error dialogs must be suppressed (non-interactive sessions,
    /// <c>--smoke-check</c> runs, or truthy <c>RAVIA_NO_ERROR_DIALOG</c> values).
    /// </summary>
    public static bool ShouldSuppressNativeDialog(
        bool isInteractiveSession,
        bool smokeCheckMode,
        string? suppressDialogEnvValue) =>
        !isInteractiveSession || smokeCheckMode || IsTruthySuppressFlag(suppressDialogEnvValue);

    /// <summary>
    /// Formats <paramref name="failure"/> and <paramref name="attempts"/> into an actionable
    /// <see cref="RaviaRendererFailureMessage"/> containing requested mode, failing stage, native status,
    /// attempt trace, diagnostic detail, and stage-specific remediation.
    /// </summary>
    public static RaviaRendererFailureMessage Format(
        in RaviaRendererFailureInfo failure,
        ReadOnlySpan<RaviaRendererAttemptRecord> attempts)
    {
        const string title = "Ravia UI — Renderer Startup Failed";
        RaviaStatus status = (RaviaStatus)failure.StatusCode;
        string statusName = Enum.IsDefined(status)
            ? status.ToString()
            : string.Create(CultureInfo.InvariantCulture, $"Unknown({failure.StatusCode})");

        var info = new StringBuilder(384);
        info.AppendLine(string.IsNullOrWhiteSpace(failure.Summary)
            ? "Unable to initialize a graphics or software renderer."
            : failure.Summary);
        info.Append("Requested mode: ").Append(failure.RequestedMode)
            .Append(" | Stage: ").Append(failure.FailureStage)
            .Append(" | Status: ").Append(statusName)
            .Append(" (").Append(failure.StatusCode.ToString(CultureInfo.InvariantCulture)).AppendLine(")");

        if (!string.IsNullOrWhiteSpace(failure.Detail))
        {
            info.Append("Detail: ").AppendLine(failure.Detail);
        }

        if (attempts.Length > 0)
        {
            info.Append("Attempts (").Append(attempts.Length.ToString(CultureInfo.InvariantCulture)).Append("): ");
            for (int i = 0; i < attempts.Length; i++)
            {
                if (i > 0)
                {
                    info.Append(" -> ");
                }

                RaviaRendererAttemptRecord rec = attempts[i];
                RaviaStatus recStatus = (RaviaStatus)rec.StatusCode;
                info.Append('#').Append(rec.AttemptIndex.ToString(CultureInfo.InvariantCulture))
                    .Append(' ').Append(rec.BackendKind);
                if (rec.IsFallbackAdapter)
                {
                    info.Append("[fallback]");
                }

                info.Append('(');
                if (rec.Succeeded)
                {
                    info.Append("Ok");
                }
                else
                {
                    info.Append(rec.FailureStage).Append('/').Append(recStatus);
                }

                info.Append(')');
            }

            info.AppendLine();
        }
        else if (failure.AttemptCount > 0)
        {
            info.Append("Attempts: ").AppendLine(failure.AttemptCount.ToString(CultureInfo.InvariantCulture));
        }

        string informativeText = info.ToString().TrimEnd();
        string remediation = BuildRemediation(in failure);
        string consoleSummary = $"{title}\n{informativeText}\nRemediation: {remediation}";
        return new RaviaRendererFailureMessage(title, informativeText, remediation, consoleSummary);
    }

    private static bool IsTruthySuppressFlag(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        ReadOnlySpan<char> trimmed = value.AsSpan().Trim();
        return trimmed.Equals("1", StringComparison.Ordinal) ||
               trimmed.Equals("true", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("yes", StringComparison.OrdinalIgnoreCase);
    }

    private static string BuildRemediation(in RaviaRendererFailureInfo failure) => failure.FailureStage switch
    {
        RaviaRendererFailureStage.UnsupportedMode =>
            IsManagedPolicyDisabledFailure(in failure)
                ? "The built-in CPU software renderer is compiled into the native library but disabled by managed app configuration (RaviaEnableSoftwareRenderer=false or mobile default). " +
                  "Remove -p:RaviaEnableSoftwareRenderer=false (or set -p:RaviaEnableSoftwareRenderer=true where supported; no native rebuild required), or launch with --renderer=auto / --renderer=hardware on a GPU-capable host."
                : "The built-in CPU software renderer is not compiled into this native binary. " +
                  "Use a unified Ravia native library with software support compiled in, or launch with --renderer=auto / --renderer=hardware on a GPU-capable host.",

        RaviaRendererFailureStage.EnvironmentPolicyConflict =>
            "Remove or align the conflicting RAVIA_RENDERER environment variable or --renderer= flag with the application's configured renderer policy.",

        RaviaRendererFailureStage.AdapterEnumeration or
        RaviaRendererFailureStage.DeviceCreation or
        RaviaRendererFailureStage.SurfaceCreation =>
            failure.RequestedMode == RaviaRendererMode.HardwareOnly
                ? "HardwareOnly mode requires a compatible GPU and display surface. Update graphics drivers or relaunch with --renderer=auto or --renderer=software to allow CPU fallback."
                : "Verify graphics drivers and active display access, or launch with --renderer=software (or RAVIA_RENDERER=software) to bypass GPU initialization.",

        RaviaRendererFailureStage.SoftwareInit =>
            "Built-in CPU renderer initialization failed. Ensure sufficient system memory and window dimensions within 16384x16384 (<= 128 MiB framebuffer budget).",

        RaviaRendererFailureStage.PresenterInit =>
            "Native OS CPU bitmap presenter initialization failed. Verify an active desktop windowing session and display backing surface, or run with --smoke-check for headless verification.",

        _ =>
            IsManagedPolicyDisabledFailure(in failure)
                ? "All permitted GPU renderers failed and built-in CPU fallback is disabled by managed app configuration (RaviaEnableSoftwareRenderer=false or mobile default). " +
                  "Check graphics drivers or remove -p:RaviaEnableSoftwareRenderer=false in app configuration (no native rebuild required)."
                : "All permitted GPU and built-in CPU renderers failed. Check graphics drivers, active desktop display session, and available memory, or retry with --renderer=software.",
    };

    private static bool IsManagedPolicyDisabledFailure(in RaviaRendererFailureInfo failure) =>
        ContainsPolicyMarker(failure.Summary) || ContainsPolicyMarker(failure.Detail);

    private static bool ContainsPolicyMarker(string? text) =>
        !string.IsNullOrEmpty(text) &&
        (text.Contains("RaviaEnableSoftwareRenderer", StringComparison.OrdinalIgnoreCase) ||
         text.Contains(RaviaSoftwareRendererPolicy.AppContextSwitchName, StringComparison.OrdinalIgnoreCase) ||
         text.Contains("managed configuration", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("managed app configuration", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("disabled by default on mobile", StringComparison.OrdinalIgnoreCase) ||
         text.Contains("mobile host automatic fallback", StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Non-blocking <see cref="IRendererFailureReporter"/> writing formatted failure summaries to a
/// <see cref="TextWriter"/> (defaulting to <see cref="Console.Error"/>).
/// </summary>
public sealed class ConsoleRendererFailureReporter : IRendererFailureReporter
{
    private readonly TextWriter? _errorWriter;

    /// <summary>Creates a console failure reporter targeting <paramref name="errorWriter"/> (or <see cref="Console.Error"/> when <c>null</c>).</summary>
    public ConsoleRendererFailureReporter(TextWriter? errorWriter = null)
    {
        _errorWriter = errorWriter;
    }

    /// <inheritdoc />
    public void ReportTerminalFailure(
        in RaviaRendererFailureInfo failure,
        ReadOnlySpan<RaviaRendererAttemptRecord> attempts,
        bool isInteractiveSession)
    {
        _ = isInteractiveSession;
        RaviaRendererFailureMessage message = RaviaRendererFailureFormatter.Format(in failure, attempts);
        (_errorWriter ?? Console.Error).WriteLine(message.ConsoleSummary);
    }
}
