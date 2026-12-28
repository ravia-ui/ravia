namespace Ravia.Three.Components;

/// <summary>
/// How an element gets from one parameter value to the next: at once, with a spring or within a time. Set it with
/// <c>Motion="@Motion3D.Spring()"</c>. No code runs per frame and nothing renders again; the canvas draws until all is still.
/// </summary>
/// <remarks>
/// Objects move their position, rotation (as Euler angles) and scale, lights also colour and intensity, materials colour,
/// opacity, emissive colour and intensity, roughness and metalness. Everything else changes at once. Colours blend in the linear
/// working space. With the system setting for reduced motion, all changes happen at once.
/// </remarks>
public readonly record struct Motion3D
{
    private Motion3D(SpringConfig? spring, float seconds, EasingCurve curve)
    {
        IsSet = true;
        IsSpring = spring != null;
        Config = spring ?? default;
        Seconds = seconds;
        Curve = curve;
    }

    /// <summary>Changes happen at once.</summary>
    public static Motion3D None => default;

    internal bool IsSet { get; }

    internal bool IsSpring { get; }

    internal SpringConfig Config { get; }

    internal float Seconds { get; }

    internal EasingCurve Curve { get; }

    /// <summary>A spring with <see cref="SpringConfig.Default"/>.</summary>
    public static Motion3D Spring() => Spring(SpringConfig.Default);

    /// <summary>
    /// A spring. It keeps its speed when the value changes on the way. It rests once it is as close to the value as
    /// <see cref="SpringConfig.PositionEpsilon"/>, so choose a smaller one for very small scenes.
    /// </summary>
    public static Motion3D Spring(SpringConfig config) => new(config, 0, default);

    /// <summary>A change within a time, along <see cref="EasingCurve.EaseInOut"/>. 0 seconds or less means at once.</summary>
    public static Motion3D Tween(float seconds) => Tween(seconds, EasingCurve.EaseInOut);

    /// <summary>A change within a time, along a curve. 0 seconds or less means at once.</summary>
    public static Motion3D Tween(float seconds, EasingCurve curve) => seconds > 0 ? new(null, seconds, curve) : None;
}
