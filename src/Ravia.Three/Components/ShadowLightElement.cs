namespace Ravia.Three.Components;

/// <summary>Common projection settings of lights capable of casting shadows.</summary>
public abstract class ShadowLightElement<TLight> : LightElement<TLight> where TLight : Three.Light
{
    private protected ShadowLightElement(TLight light, LightShadow shadow) : base(light) => _shadow = shadow;

    private readonly LightShadow _shadow;

    private Vector2? _shadowMapSize;

    /// <summary>Overrides shadow.MapSize when supplied.</summary>
    [Parameter]
    public Vector2? ShadowMapSize { get; set; }

    private float? _shadowBias;

    /// <summary>Overrides shadow.Bias when supplied.</summary>
    [Parameter]
    public float? ShadowBias { get; set; }

    private float? _shadowNormalBias;

    /// <summary>Overrides shadow.NormalBias when supplied.</summary>
    [Parameter]
    public float? ShadowNormalBias { get; set; }

    private float? _shadowRadius;

    /// <summary>Overrides shadow.Radius when supplied.</summary>
    [Parameter]
    public float? ShadowRadius { get; set; }

    private float? _shadowIntensity;

    /// <summary>Overrides shadow.Intensity when supplied.</summary>
    [Parameter]
    public float? ShadowIntensity { get; set; }

    private float? _shadowCameraNear;

    /// <summary>Overrides shadow.CameraNear when supplied.</summary>
    [Parameter]
    public float? ShadowCameraNear { get; set; }

    private float? _shadowCameraFar;

    /// <summary>Overrides shadow.CameraFar when supplied.</summary>
    [Parameter]
    public float? ShadowCameraFar { get; set; }

    private int? _shadowBlurSamples;

    /// <summary>Overrides shadow.BlurSamples when supplied.</summary>
    [Parameter]
    public int? ShadowBlurSamples { get; set; }

    /// <inheritdoc />
    private protected sealed override bool ApplyLight(bool fresh)
    {
        LightShadow shadow = _shadow;
        bool changed = ApplySource(fresh);
        if (Changed(ref _shadowMapSize, ShadowMapSize, fresh))
        {
            shadow.MapSize = _shadowMapSize!.Value;
            changed = true;
        }

        if (Changed(ref _shadowBias, ShadowBias, fresh))
        {
            shadow.Bias = _shadowBias!.Value;
            changed = true;
        }

        if (Changed(ref _shadowNormalBias, ShadowNormalBias, fresh))
        {
            shadow.NormalBias = _shadowNormalBias!.Value;
            changed = true;
        }

        if (Changed(ref _shadowRadius, ShadowRadius, fresh))
        {
            shadow.Radius = _shadowRadius!.Value;
            changed = true;
        }

        if (Changed(ref _shadowIntensity, ShadowIntensity, fresh))
        {
            shadow.Intensity = _shadowIntensity!.Value;
            changed = true;
        }

        if (Changed(ref _shadowCameraNear, ShadowCameraNear, fresh))
        {
            shadow.Near = _shadowCameraNear!.Value;
            changed = true;
        }

        if (Changed(ref _shadowCameraFar, ShadowCameraFar, fresh))
        {
            shadow.Far = _shadowCameraFar!.Value;
            changed = true;
        }

        if (Changed(ref _shadowBlurSamples, ShadowBlurSamples, fresh))
        {
            shadow.BlurSamples = _shadowBlurSamples!.Value;
            changed = true;
        }

        return changed;
    }

    private protected abstract bool ApplySource(bool fresh);
}
