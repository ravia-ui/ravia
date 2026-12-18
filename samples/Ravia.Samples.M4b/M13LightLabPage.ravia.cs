namespace Ravia.Samples.M4b;

/// <summary>
/// Interactive <c>/light-lab</c> showcase demonstrating scoped 2.5D SDF <see cref="Ravia.Fx.LightScene"/>,
/// <see cref="Ravia.Fx.SceneLight"/>, and <see cref="Ravia.Fx.SceneOccluder"/> (0 B steady-state GC,
/// 0.0% idle CPU when stationary).
/// </summary>
public sealed partial class M13LightLabPage
{
    private bool _followPointer = true;
    private bool _enableShadows = true;
    private bool _enableSpecular = true;
    private bool _autoCollectOccluders = true;
    private bool _showSpotLight = true;
    private int _maxOccluders = 64;
    private float _shadowSoftness = 10f;

    /// <summary>Whether the interactive viewport-space pointer light is enabled.</summary>
    public bool FollowPointer => _followPointer;

    /// <summary>Whether 2.5D SDF shadow casting is enabled.</summary>
    public bool EnableShadows => _enableShadows;

    /// <summary>Whether post-children additive specular highlights are enabled.</summary>
    public bool EnableSpecular => _enableSpecular;

    /// <summary>Whether descendant boxes are auto-collected as occluders.</summary>
    public bool AutoCollectOccluders => _autoCollectOccluders;

    /// <summary>Whether the secondary conditional spotlight <see cref="Ravia.Fx.SceneLight"/> is mounted.</summary>
    public bool ShowSpotLight => _showSpotLight;

    /// <summary>Configured explicit occluder cap (<c>0</c>, <c>32</c>, <c>64</c>, or <c>128</c>).</summary>
    public int MaxOccluders => _maxOccluders;

    /// <summary>Configured shadow penumbra softness factor.</summary>
    public float ShadowSoftness => _shadowSoftness;

    private void ToggleFollowPointer()
    {
        _followPointer = !_followPointer;
        StateHasChanged();
    }

    private void ToggleShadows()
    {
        _enableShadows = !_enableShadows;
        StateHasChanged();
    }

    private void ToggleSpecular()
    {
        _enableSpecular = !_enableSpecular;
        StateHasChanged();
    }

    private void ToggleAutoOccluders()
    {
        _autoCollectOccluders = !_autoCollectOccluders;
        StateHasChanged();
    }

    private void ToggleSpotLight()
    {
        _showSpotLight = !_showSpotLight;
        StateHasChanged();
    }

    private void CycleMaxOccluders()
    {
        _maxOccluders = _maxOccluders switch
        {
            64 => 128,
            128 => 0,
            0 => 32,
            _ => 64,
        };
        StateHasChanged();
    }

    private void CycleShadowSoftness()
    {
        _shadowSoftness = _shadowSoftness switch
        {
            <= 6f => 10f,
            <= 12f => 18f,
            _ => 4f,
        };
        StateHasChanged();
    }
}
