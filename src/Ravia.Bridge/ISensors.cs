namespace Ravia.Bridge;

/// <summary>Hardware motion and environmental sensors supported by <see cref="ISensors"/>.</summary>
public enum SensorKind : byte
{
    /// <summary>3-axis linear acceleration in G (X, Y, Z).</summary>
    Accelerometer = 0,

    /// <summary>3-axis angular velocity in rad/s (X, Y, Z).</summary>
    Gyroscope = 1,

    /// <summary>3-axis magnetic field in microteslas (X, Y, Z).</summary>
    Magnetometer = 2,

    /// <summary>Atmospheric pressure in hectopascals (<see cref="SensorReading.Scalar"/>).</summary>
    Barometer = 3,

    /// <summary>Magnetic north heading in degrees 0..360 (<see cref="SensorReading.Scalar"/>).</summary>
    Compass = 4,

    /// <summary>3D orientation quaternion (X, Y, Z, W).</summary>
    Orientation = 5,
}

/// <summary>Requested hardware sampling cadence for <see cref="ISensors"/>.</summary>
public enum SensorSpeed : byte
{
    /// <summary>Platform default sampling rate.</summary>
    Default = 0,

    /// <summary>Suitable for UI updates (~15–20 Hz).</summary>
    UI = 1,

    /// <summary>Suitable for games (~50 Hz).</summary>
    Game = 2,

    /// <summary>Fastest hardware sampling rate.</summary>
    Fastest = 3,
}

/// <summary>
/// Allocation-free value-type sensor sample emitted by <see cref="ISensors.ReadingChanged"/>.
/// </summary>
/// <param name="Kind">Which sensor produced the reading.</param>
/// <param name="X">Primary X-axis or quaternion X component.</param>
/// <param name="Y">Primary Y-axis or quaternion Y component.</param>
/// <param name="Z">Primary Z-axis or quaternion Z component.</param>
/// <param name="W">Quaternion W component (0 for 3-axis/scalar sensors).</param>
/// <param name="Scalar">Scalar reading for single-value sensors (barometer hPa, compass heading degrees).</param>
/// <param name="TimestampTicks">Monotonic or UTC ticks when the sample was recorded.</param>
public readonly record struct SensorReading(
    SensorKind Kind,
    float X = 0f,
    float Y = 0f,
    float Z = 0f,
    float W = 0f,
    double Scalar = 0.0,
    long TimestampTicks = 0);

/// <summary>
/// On-demand hardware motion/environmental sensor hub. Sensors stay powered down (0% idle CPU) until
/// explicitly started via <see cref="Start"/> and are automatically released on <see cref="Stop"/> or dispose.
/// </summary>
public interface ISensors
{
    /// <summary>True when this host exposes at least one supported hardware sensor.</summary>
    bool IsSupported { get; }

    /// <summary>Returns <c>true</c> if the specified <paramref name="kind"/> is available on this device.</summary>
    bool IsSensorSupported(SensorKind kind);

    /// <summary>Returns <c>true</c> while <paramref name="kind"/> is actively streaming samples.</summary>
    bool IsMonitoring(SensorKind kind);

    /// <summary>Starts streaming samples for <paramref name="kind"/> at <paramref name="speed"/>. Returns <c>false</c> when unsupported.</summary>
    bool Start(SensorKind kind, SensorSpeed speed = SensorSpeed.UI);

    /// <summary>Stops streaming samples for <paramref name="kind"/>.</summary>
    void Stop(SensorKind kind);

    /// <summary>Raised whenever an actively monitored sensor produces a new <see cref="SensorReading"/>.</summary>
    event Action<SensorReading>? ReadingChanged;
}
