namespace Ravia.Three.Components;

/// <summary>
/// What an <c>OnFrame</c> callback receives each rendered canvas frame: the R3F <c>useFrame((state, delta) =&gt; …)</c>
/// arguments plus the element's own object (R3F's <c>ref.current</c>). A readonly struct passed by value (0 B).
/// </summary>
public readonly struct FrameState : IEquatable<FrameState>
{
    /// <summary>Creates a frame state.</summary>
    public FrameState(Object3D @object, float delta, double elapsed, ThreeState state)
    {
        Object = @object;
        Delta = delta;
        Elapsed = elapsed;
        State = state;
    }

    /// <summary>The element's object (the <c>THREE.Mesh</c>, <c>THREE.Group</c>, camera or primitive object).</summary>
    public Object3D Object { get; }

    /// <summary>Seconds since the canvas's previous frame (R3F <c>delta</c>; large after a long idle in Demand mode).</summary>
    public float Delta { get; }

    /// <summary>Seconds since the canvas rendered its first frame (R3F <c>state.clock.elapsedTime</c>).</summary>
    public double Elapsed { get; }

    /// <summary>The canvas state (scene, camera, renderer, <see cref="ThreeState.Invalidate"/>).</summary>
    public ThreeState State { get; }

    /// <inheritdoc />
    public bool Equals(FrameState other) =>
        ReferenceEquals(Object, other.Object) && Delta == other.Delta && Elapsed == other.Elapsed && ReferenceEquals(State, other.State);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is FrameState other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Object, Delta, Elapsed, State);

    /// <summary>Equality operator.</summary>
    public static bool operator ==(FrameState left, FrameState right) => left.Equals(right);

    /// <summary>Inequality operator.</summary>
    public static bool operator !=(FrameState left, FrameState right) => !left.Equals(right);
}
