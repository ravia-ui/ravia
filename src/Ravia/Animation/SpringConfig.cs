namespace Ravia;

/// <summary>
/// Parameters controlling damped harmonic spring interpolation in <see cref="AnimationPool"/>.
/// </summary>
public readonly struct SpringConfig : IEquatable<SpringConfig>
{
    /// <summary>Balanced default spring preset (<c>stiffness=300, damping=26, mass=1</c>).</summary>
    public static SpringConfig Default => new(300f, 26f, 1f, 0.001f, 0.001f);

    /// <summary>Snappy UI transition preset (<c>stiffness=450, damping=32, mass=1</c>).</summary>
    public static SpringConfig Snappy => new(450f, 32f, 1f, 0.001f, 0.001f);

    /// <summary>Gentle motion preset (<c>stiffness=180, damping=22, mass=1</c>).</summary>
    public static SpringConfig Gentle => new(180f, 22f, 1f, 0.001f, 0.001f);

    /// <summary>Spring stiffness constant (<c>k &gt; 0</c>).</summary>
    public readonly float Stiffness;

    /// <summary>Viscous damping coefficient (<c>c &gt; 0</c>).</summary>
    public readonly float Damping;

    /// <summary>Oscillator mass (<c>m &gt; 0</c>).</summary>
    public readonly float Mass;

    /// <summary>Position settle epsilon (<c>&gt; 0</c>).</summary>
    public readonly float PositionEpsilon;

    /// <summary>Velocity settle epsilon (<c>&gt; 0</c>).</summary>
    public readonly float VelocityEpsilon;

    /// <summary>Creates a validated <see cref="SpringConfig"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when any parameter is non-finite or non-positive.</exception>
    public SpringConfig(
        float stiffness,
        float damping,
        float mass = 1f,
        float positionEpsilon = 0.001f,
        float velocityEpsilon = 0.001f)
    {
        if (!float.IsFinite(stiffness) || stiffness <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(stiffness), "Stiffness must be finite and positive.");
        }

        if (!float.IsFinite(damping) || damping <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(damping), "Damping must be finite and positive.");
        }

        if (!float.IsFinite(mass) || mass <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(mass), "Mass must be finite and positive.");
        }

        if (!float.IsFinite(positionEpsilon) || positionEpsilon <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(positionEpsilon), "PositionEpsilon must be finite and positive.");
        }

        if (!float.IsFinite(velocityEpsilon) || velocityEpsilon <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(velocityEpsilon), "VelocityEpsilon must be finite and positive.");
        }

        Stiffness = stiffness;
        Damping = damping;
        Mass = mass;
        PositionEpsilon = positionEpsilon;
        VelocityEpsilon = velocityEpsilon;
    }

    /// <summary>
    /// Returns this config if valid, or <see cref="Default"/> when <c>default(SpringConfig)</c>
    /// or non-finite/non-positive values were supplied.
    /// </summary>
    internal SpringConfig Sanitize()
    {
        if (!float.IsFinite(Stiffness) || Stiffness <= 0f ||
            !float.IsFinite(Damping) || Damping <= 0f ||
            !float.IsFinite(Mass) || Mass <= 0f ||
            !float.IsFinite(PositionEpsilon) || PositionEpsilon <= 0f ||
            !float.IsFinite(VelocityEpsilon) || VelocityEpsilon <= 0f)
        {
            return Default;
        }

        return this;
    }

    /// <inheritdoc />
    public bool Equals(SpringConfig other) =>
        BitConverter.SingleToInt32Bits(Stiffness) == BitConverter.SingleToInt32Bits(other.Stiffness) &&
        BitConverter.SingleToInt32Bits(Damping) == BitConverter.SingleToInt32Bits(other.Damping) &&
        BitConverter.SingleToInt32Bits(Mass) == BitConverter.SingleToInt32Bits(other.Mass) &&
        BitConverter.SingleToInt32Bits(PositionEpsilon) == BitConverter.SingleToInt32Bits(other.PositionEpsilon) &&
        BitConverter.SingleToInt32Bits(VelocityEpsilon) == BitConverter.SingleToInt32Bits(other.VelocityEpsilon);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is SpringConfig other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Stiffness, Damping, Mass, PositionEpsilon, VelocityEpsilon);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(SpringConfig left, SpringConfig right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(SpringConfig left, SpringConfig right) => !left.Equals(right);
}
