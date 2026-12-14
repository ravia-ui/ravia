namespace Ravia.Samples.M2c.Shared;

/// <summary>
/// Shared cross-platform value-equatable props for the M2c mobile <c>&lt;NativeView&gt;</c> showcase
/// (hosted by UIKit <c>UIViewController</c> on iOS and Android <c>LinearLayout</c> on Android).
/// </summary>
public readonly record struct NativeShowcaseProps(string Label, int Progress, bool Enabled)
{
    /// <summary>Registry key used by <c>M2c.iOS</c> and <c>M2c.Android</c> to resolve the platform adapter.</summary>
    public const string ViewKey = "m2c.native-showcase";
}
