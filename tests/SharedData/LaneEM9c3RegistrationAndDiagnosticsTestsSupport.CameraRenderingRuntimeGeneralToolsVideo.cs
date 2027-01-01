using Ravia.Bridge;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneEM9c3RegistrationAndDiagnosticsTests</c> cases, used by more than one suite.</summary>
internal static partial class LaneEM9c3RegistrationAndDiagnosticsTestsSupport
{
    internal sealed class MinimalHostContext : IBridgeHostContext
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "M9c3Test";
        public bool IsMainThread => true;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height)
        {
            width = 640f;
            height = 480f;
        }
    }
}
