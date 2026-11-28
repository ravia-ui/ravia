namespace Ravia.Host;

/// <summary>
/// Configuration options for launching a Ravia UI native window or deterministic smoke check.
/// </summary>
/// <param name="Title">Initial window title.</param>
/// <param name="LogicalWidth">Initial logical width in points.</param>
/// <param name="LogicalHeight">Initial logical height in points.</param>
/// <param name="SmokeCheckMode">When <c>true</c>, runs the deterministic NativeAOT telemetry gate and exits.</param>
public readonly record struct WindowOptions(
    string Title,
    float LogicalWidth = 960f,
    float LogicalHeight = 620f,
    bool SmokeCheckMode = false);
