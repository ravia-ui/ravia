using Ravia.Bridge;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>M6a1CoverageAndEdgeCasesTests</c> cases, used by more than one suite.</summary>
internal static partial class M6a1CoverageAndEdgeCasesTestsSupport
{
    internal sealed class RecordingApnsHandler : IAppleRemoteNotificationHandler
    {
        public byte[]? LastToken { get; private set; }
        public string? LastError { get; private set; }
        public string? LastPayload { get; private set; }
        public void DidRegisterForRemoteNotifications(ReadOnlySpan<byte> deviceToken) => LastToken = deviceToken.ToArray();
        public void DidFailToRegisterForRemoteNotifications(string errorMessage) => LastError = errorMessage;
        public void DidReceiveRemoteNotification(string payloadJson) => LastPayload = payloadJson;
    }
}
