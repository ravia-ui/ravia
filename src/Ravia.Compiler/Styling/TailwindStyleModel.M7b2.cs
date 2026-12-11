namespace Ravia.Compiler.Styling;

internal sealed partial class StyleDelta
{
    public float? BorderTopPx;
    public float? BorderRightPx;
    public float? BorderBottomPx;
    public float? BorderLeftPx;
    public string? TextDirection;
    public bool? TextAlignPhysical;
    public bool HasLogicalDirectionTokens;

    public bool HasAnyPerSideBorder =>
        BorderTopPx.HasValue ||
        BorderRightPx.HasValue ||
        BorderBottomPx.HasValue ||
        BorderLeftPx.HasValue;

    public bool UniformBorderClearsPerSide =>
        BorderWidth.HasValue && !HasAnyPerSideBorder;

    /// <summary>
    /// Strictly excludes uniform <see cref="BorderWidth"/> so plain <c>Class="border"</c> never forces node attachment.
    /// </summary>
    public bool HasAnyNodeLayout =>
        HasAnyPerSideBorder ||
        TextDirection is not null ||
        TextAlignPhysical.HasValue;

    public void ClearPerSideBorders()
    {
        BorderTopPx = null;
        BorderRightPx = null;
        BorderBottomPx = null;
        BorderLeftPx = null;
    }

    public void SeedPerSideBordersFromUniformIfUnset()
    {
        if (BorderWidth.HasValue && !HasAnyPerSideBorder)
        {
            float w = BorderWidth.Value;
            BorderTopPx = w;
            BorderRightPx = w;
            BorderBottomPx = w;
            BorderLeftPx = w;
        }
    }
}

internal sealed partial class CompiledStyleSpec
{
    public CompiledStyleSpec? RtlPeer { get; set; }

    public bool HasLogicalTokens => RtlPeer is not null;

    public bool AnyDeltaHasLogicalTokens()
    {
        foreach (StyleDelta d in AllDeltas())
        {
            if (d.HasLogicalDirectionTokens)
            {
                return true;
            }
        }

        return false;
    }
}

internal sealed partial class ParsedClassAttribute
{
    public bool HasAnyPerSideBorder => AnyDelta(static d => d.HasAnyPerSideBorder);
    public bool HasAnyNodeLayout => AnyDelta(static d => d.HasAnyNodeLayout);
    public bool HasAnyTextDirection => AnyDelta(static d => d.TextDirection is not null);
    public bool HasAnyTextAlignPhysical => AnyDelta(static d => d.TextAlignPhysical.HasValue);

    public bool HasAnyLogicalTokens
    {
        get
        {
            foreach (CompiledStyleSpec spec in AllSpecs())
            {
                if (spec.HasLogicalTokens)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
