namespace Ravia.Samples.M2a;

/// <summary>
/// Interactive Lane A2 (<c>M7a.2</c>) showcase for Unicode BiDi (<c>UAX #9</c>), RTL layout
/// mirroring, logical overlays, and analytical per-side border SDF shaders.
/// </summary>
public partial class BidiShowcasePanel
{
    private static StyleOverride AccentCardBorder => StyleOverride.Empty
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.Accent))
        .WithBorderLeft(4f)
        .WithBorderBottom(2f);

    private static StyleOverride PrimaryBottomBorder => StyleOverride.Empty
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.TextPrimary))
        .WithBorderBottom(2f);

    private static StyleOverride SubtleTopBottomBorder => StyleOverride.Empty
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
        .WithBorderTop(1f)
        .WithBorderBottom(3f);

    private static StyleOverride BottomOnlyBorder => StyleOverride.Empty
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.Accent))
        .WithBorderBottom(4f);

    private static StyleOverride LeftRoundedCrescentBorder => StyleOverride.Empty
        .WithBorderColor(ColorToken.FromTheme(ThemeColorId.Accent))
        .WithBorderLeft(4f);

    private static StyleOverride AsymmetricEllipticalBorder => StyleOverride.Empty
        .WithBorderColor(ColorToken.FromRgba(0x38, 0xBD, 0xF8, 0xCC))
        .WithBorderTop(2f)
        .WithBorderLeft(6f);

    private TextDirection _selectedDirection = TextDirection.Rtl;
    private bool _popoverOpen;
    private int _linkClicks;

    /// <summary>Optional initial <see cref="TextDirection"/> override for headless verification.</summary>
    [Parameter]
    public TextDirection InitialDirection { get; set; } = TextDirection.Rtl;

    /// <summary>Current active <see cref="TextDirection"/> of the showcase.</summary>
    public TextDirection SelectedDirection => _selectedDirection;

    /// <summary>Number of times the BiDi <c>&lt;RichText&gt;</c> link was clicked.</summary>
    public int LinkClickCount => _linkClicks;

    private string DirectionSummary => _selectedDirection switch
    {
        TextDirection.Ltr => "Active Direction: LTR (Left-to-Right)",
        TextDirection.Rtl => "Active Direction: RTL (Right-to-Left)",
        TextDirection.Auto => "Active Direction: Auto (UAX #9 First-Strong)",
        _ => "Active Direction: Inherit",
    };

    /// <inheritdoc />
    protected override void OnInitialized() => _selectedDirection = InitialDirection;

    /// <summary>Switches the showcase direction programmatically.</summary>
    public void SetDirection(TextDirection direction)
    {
        _selectedDirection = direction;
        StateHasChanged();
    }

    private void SetLtr() => SetDirection(TextDirection.Ltr);

    private void SetRtl() => SetDirection(TextDirection.Rtl);

    private void SetAuto() => SetDirection(TextDirection.Auto);

    private void ToggleAnchorPopover()
    {
        _popoverOpen = !_popoverOpen;
        StateHasChanged();
    }

    private void CloseAnchorPopover()
    {
        _popoverOpen = false;
        StateHasChanged();
    }

    private void HandleRichLinkClick()
    {
        _linkClicks++;
        StateHasChanged();
    }
}
