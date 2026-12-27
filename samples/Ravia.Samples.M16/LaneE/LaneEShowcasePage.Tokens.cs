using System.Globalization;
using System.Text;

namespace Ravia.Samples.M16.LaneE;

public sealed partial class LaneEShowcasePage
{
    private readonly record struct SystemTokenSpec(
        string SystemName,
        float SpacingControl,
        float SpacingCard,
        float SpacingToolbar,
        float RadiusControl,
        float RadiusCard,
        float FontSizeBody,
        float FontSizeTitle);

    // Canonical M16h token table matching RaviaStyleTokens.{Default,Glass,Compact} (verified by E9b-MF6).
    private static readonly SystemTokenSpec[] CanonicalSystemTokens =
    [
        new("Default", SpacingControl: 8f, SpacingCard: 16f, SpacingToolbar: 8f, RadiusControl: 8f, RadiusCard: 12f, FontSizeBody: 14f, FontSizeTitle: 18f),
        new("Glass", SpacingControl: 10f, SpacingCard: 16f, SpacingToolbar: 10f, RadiusControl: 12f, RadiusCard: 14f, FontSizeBody: 14f, FontSizeTitle: 18f),
        new("Compact", SpacingControl: 4f, SpacingCard: 10f, SpacingToolbar: 4f, RadiusControl: 4f, RadiusCard: 6f, FontSizeBody: 13f, FontSizeTitle: 16f),
    ];

    // Precomputed UTF-8 summaries indexed by canonical system slot (0=Default, 1=Glass, 2=Compact) -> 0 B GC on render & input.
    private static readonly byte[][] CanonicalTokenSummariesUtf8 = BuildCanonicalTokenSummariesUtf8();

    private int ActiveSystemSlot => Math.Clamp(_selectedSystemIndex, 0, CanonicalSystemTokens.Length - 1);

    private SystemTokenSpec ActiveTokenSpec => CanonicalSystemTokens[ActiveSystemSlot];

    /// <summary>Active resolved <c>--spacing-control</c> token in logical pixels (<c>0 B</c> GC).</summary>
    public float ActiveSpacingControl => ActiveTokenSpec.SpacingControl;

    /// <summary>Active resolved <c>--spacing-card</c> token in logical pixels (<c>0 B</c> GC).</summary>
    public float ActiveSpacingCard => ActiveTokenSpec.SpacingCard;

    /// <summary>Active resolved <c>--spacing-toolbar</c> alias token in logical pixels (<c>0 B</c> GC).</summary>
    public float ActiveSpacingToolbar => ActiveTokenSpec.SpacingToolbar;

    /// <summary>Active resolved <c>--radius-control</c> token in logical pixels (<c>0 B</c> GC).</summary>
    public float ActiveRadiusControl => ActiveTokenSpec.RadiusControl;

    /// <summary>Active resolved <c>--radius-card</c> token in logical pixels (<c>0 B</c> GC).</summary>
    public float ActiveRadiusCard => ActiveTokenSpec.RadiusCard;

    /// <summary>Active resolved <c>--font-size-body</c> token in logical pixels (<c>0 B</c> GC).</summary>
    public float ActiveFontSizeBody => ActiveTokenSpec.FontSizeBody;

    /// <summary>Active resolved <c>--font-size-title</c> token in logical pixels (<c>0 B</c> GC).</summary>
    public float ActiveFontSizeTitle => ActiveTokenSpec.FontSizeTitle;

    /// <summary>Precomputed UTF-8 summary of active <c>RaviaStyleTokens</c> values (<c>0 B</c> GC in <see cref="Render"/> and input).</summary>
    public ReadOnlySpan<byte> ActiveTokenSummaryUtf8 => CanonicalTokenSummariesUtf8[ActiveSystemSlot];

    private static byte[][] BuildCanonicalTokenSummariesUtf8()
    {
        var result = new byte[CanonicalSystemTokens.Length][];
        for (int i = 0; i < CanonicalSystemTokens.Length; i++)
        {
            SystemTokenSpec t = CanonicalSystemTokens[i];
            string summary = string.Create(
                CultureInfo.InvariantCulture,
                $"Tokens ({t.SystemName}): spacing control/card/toolbar {t.SpacingControl:0}/{t.SpacingCard:0}/{t.SpacingToolbar:0}px | radius control/card {t.RadiusControl:0}/{t.RadiusCard:0}px | font body/title {t.FontSizeBody:0}/{t.FontSizeTitle:0}px");
            result[i] = Encoding.UTF8.GetBytes(summary);
        }

        return result;
    }

    private void RenderTokenAdoptionStrip(ref FrameBuilder b, bool isGlassPreview)
    {
        SystemTokenSpec t = ActiveTokenSpec;
        Ravia.Style stripStyle = Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            Padding = Edges.Symmetric(3f, 8f),
            BorderRadius = Corners.All(MathF.Min(t.RadiusControl, 8f)),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            Background = isGlassPreview
                ? ColorToken.FromThemeOpacity(ThemeColorId.Surface, 42)
                : ColorToken.FromTheme(ThemeColorId.Surface),
        };
        _ = b.OpenRow(in stripStyle, stableKey: 18u);

        Ravia.Style stripText = Ravia.Style.Default with
        {
            FontSize = 11.5f,
            FontWeight = 500,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        _ = b.Text(in stripText, ActiveTokenSummaryUtf8, stableKey: 19u);
        b.CloseRow();
    }
}
