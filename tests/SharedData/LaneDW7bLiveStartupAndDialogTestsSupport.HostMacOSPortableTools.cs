using Ravia.Host;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneDW7bLiveStartupAndDialogTests</c> cases, used by more than one suite.</summary>
internal static partial class LaneDW7bLiveStartupAndDialogTestsSupport
{
    internal sealed class RecordingFailureReporter : IRendererFailureReporter
    {
        public int CallCount { get; private set; }
        public RaviaRendererFailureInfo LastFailure { get; private set; }
        public RaviaRendererAttemptRecord[] LastAttempts { get; private set; } = Array.Empty<RaviaRendererAttemptRecord>();
        public bool LastInteractiveSession { get; private set; }
        public List<string>? OrderLog { get; set; }

        public void ReportTerminalFailure(
            in RaviaRendererFailureInfo failure,
            ReadOnlySpan<RaviaRendererAttemptRecord> attempts,
            bool isInteractiveSession)
        {
            CallCount++;
            LastFailure = failure;
            LastAttempts = attempts.ToArray();
            LastInteractiveSession = isInteractiveSession;
            OrderLog?.Add("report-failure");
        }
    }
}
