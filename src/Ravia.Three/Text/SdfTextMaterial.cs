namespace Ravia.Three.SdfText;

/// <summary>
/// Draws one page of a 3D text: transparent, tested against depth but not written to it, and visible from both sides.
/// </summary>
internal sealed class SdfTextMaterial : MeshBasicMaterial
{
    internal SdfTextMaterial()
    {
        Transparent = true;
        DepthWrite = false;
        Side = Side.Double;
    }

    /// <summary>The page holds colour glyphs (emoji), not distances.</summary>
    internal bool ColorGlyphs { get; set; }
}
