namespace Ravia;

/// <summary>
/// Primary layout or virtualization axis for one-dimensional controls such as <c>&lt;Virtualize&gt;</c>.
/// </summary>
public enum Orientation : byte
{
    /// <summary>Items are laid out top-to-bottom along the Y axis (default).</summary>
    Vertical = 0,

    /// <summary>Items are laid out left-to-right along the X axis.</summary>
    Horizontal = 1,
}
