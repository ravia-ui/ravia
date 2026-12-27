using Ravia;

namespace __RAVIA_SAFE_NAMESPACE__;

/// <summary>
/// Interactive root view demonstrating live switching across the <c>Default</c>, <c>Glass</c>, and
/// <c>Compact</c> design systems, independent <see cref="ColorScheme"/> toggling, OS scheme reactivity,
/// and compile-time <c>RaviaStyleTokens</c> / <c>RaviaThemeTokens</c> adoption (<c>0 B</c> steady-state GC).
/// </summary>
public sealed partial class MainView : RaviaComponent
{
    private int _applyCount;
    private double _sliderValue = 64.0;

    /// <summary>Cascaded per-window <see cref="IAppearanceService"/> provided by the host.</summary>
    [CascadingParameter]
    public IAppearanceService? Appearance { get; set; }

    /// <summary>
    /// Cascaded OS <see cref="AccessibilityPreferences"/> so OS-driven Light/Dark switches mark
    /// this view dirty and refresh <see cref="ActiveSchemeLabel"/> automatically (<c>0 B</c> GC).
    /// </summary>
    [CascadingParameter]
    public AccessibilityPreferences Accessibility { get; set; }

    /// <summary>Active design-system display name.</summary>
    public string ActiveSystemLabel
    {
        get
        {
            DesignSystemId id = Appearance?.Current.EffectiveSystemId ?? DesignSystems.Glass;
            if (id == DesignSystems.Default)
            {
                return "Default";
            }

            if (id == DesignSystems.Compact)
            {
                return "Compact";
            }

            return "Glass";
        }
    }

    /// <summary>Active color-scheme display name.</summary>
    public string ActiveSchemeLabel
    {
        get
        {
            if (Appearance is null)
            {
                return Accessibility.SystemColorScheme == SystemColorScheme.Dark
                    ? "System (Dark)"
                    : "System (Light)";
            }

            AppearanceSnapshot snap = Appearance.Current;
            return snap.RequestedColorScheme switch
            {
                ColorScheme.Light => "Light",
                ColorScheme.Dark => "Dark",
                _ => snap.EffectiveColorScheme == SystemColorScheme.Dark ? "System (Dark)" : "System (Light)",
            };
        }
    }

    /// <summary>Live resolved toolbar spacing token in logical pixels (updates immediately on Debug token edits).</summary>
    public float ActiveToolbarSpacingPx
    {
        get
        {
            DesignSystemId id = Appearance?.Current.EffectiveSystemId ?? DesignSystems.Glass;
            if (id == DesignSystems.Default)
            {
                return RaviaStyleTokens.Default.Spacing.Toolbar;
            }

            if (id == DesignSystems.Compact)
            {
                return RaviaStyleTokens.Compact.Spacing.Toolbar;
            }

            return RaviaStyleTokens.Glass.Spacing.Toolbar;
        }
    }

    /// <summary>Live resolved card border-radius token in logical pixels (updates immediately on Debug token edits).</summary>
    public float ActiveCardRadiusPx
    {
        get
        {
            DesignSystemId id = Appearance?.Current.EffectiveSystemId ?? DesignSystems.Glass;
            if (id == DesignSystems.Default)
            {
                return RaviaStyleTokens.Default.Radius.Card;
            }

            if (id == DesignSystems.Compact)
            {
                return RaviaStyleTokens.Compact.Radius.Card;
            }

            return RaviaStyleTokens.Glass.Radius.Card;
        }
    }

    /// <summary>Live resolved body font-size token in logical pixels (updates immediately on Debug token edits).</summary>
    public float ActiveBodyFontSizePx
    {
        get
        {
            DesignSystemId id = Appearance?.Current.EffectiveSystemId ?? DesignSystems.Glass;
            if (id == DesignSystems.Default)
            {
                return RaviaStyleTokens.Default.FontSize.Body;
            }

            if (id == DesignSystems.Compact)
            {
                return RaviaStyleTokens.Compact.FontSize.Body;
            }

            return RaviaStyleTokens.Glass.FontSize.Body;
        }
    }

    /// <summary>Number of times the scoped editor Apply button has been clicked.</summary>
    public int ApplyCount => _applyCount;

    private void SelectDefault() => _ = Appearance?.SetDesignSystem(DesignSystems.Default);

    private void SelectGlass() => _ = Appearance?.SetDesignSystem(DesignSystems.Glass);

    private void SelectCompact() => _ = Appearance?.SetDesignSystem(DesignSystems.Compact);

    private void SelectSystemScheme()
    {
        if (Appearance?.SetColorScheme(ColorScheme.System) == true)
        {
            StateHasChanged();
        }
    }

    private void SelectLightScheme()
    {
        if (Appearance?.SetColorScheme(ColorScheme.Light) == true)
        {
            StateHasChanged();
        }
    }

    private void SelectDarkScheme()
    {
        if (Appearance?.SetColorScheme(ColorScheme.Dark) == true)
        {
            StateHasChanged();
        }
    }

    private void IncrementApplies()
    {
        _applyCount++;
        StateHasChanged();
    }

    private void ResetApplies()
    {
        _applyCount = 0;
        StateHasChanged();
    }

    private void OnSliderChanged(double value)
    {
        _sliderValue = value;
        StateHasChanged();
    }
}
