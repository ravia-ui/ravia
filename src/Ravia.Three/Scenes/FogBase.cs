namespace Ravia.Three;

/// <summary>
/// Common base of <see cref="Fog"/> and <see cref="FogExp2"/> (three.js has no base class; Ravia adds one so
/// <see cref="Scene.Fog"/> is typed without interface dispatch).
/// </summary>
public abstract class FogBase
{
    private Color _color;

    /// <summary>Creates a fog with the given colour.</summary>
    protected FogBase(Color color) => _color = color;

    /// <summary>The fog colour (linear working space). Returned by reference.</summary>
    public ref Color Color => ref _color;

    /// <summary>The name of the fog object.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Returns a new fog with the same properties (setup-time, allocates).</summary>
    public abstract FogBase Clone();
}
