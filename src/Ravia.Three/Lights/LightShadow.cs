// Ported from three.js r186 (src/lights/*LightShadow.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

namespace Ravia.Three;

/// <summary>Filter applied to shadow depth maps.</summary>
public enum ShadowMapType
{
    /// <summary>One nearest depth comparison.</summary>
    Basic,
    /// <summary>Percentage closer filtering.</summary>
    PCF,
    /// <summary>Compatibility alias for PCF in WebGPU.</summary>
    PCFSoft,
    /// <summary>Variance shadow maps. Point lights retain depth comparison.</summary>
    VSM,
}

/// <summary>Renderer-wide shadow options, applied at the next render.</summary>
public sealed class ShadowMapSettings
{
    private ShadowMapType _type = ShadowMapType.PCF;
    private bool _warned;

    /// <summary>Whether shadow-casting lights render depth maps.</summary>
    public bool Enabled { get; set; }

    /// <summary>Filter for all lights. Defaults to PCF.</summary>
    public ShadowMapType Type
    {
        get => _type;
        set => _type = value is >= ShadowMapType.Basic and <= ShadowMapType.VSM
            ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    internal uint Mode()
    {
        if (Type == ShadowMapType.PCFSoft)
        {
            Type = ShadowMapType.PCF;
            if (!_warned)
            {
                _warned = true;
                System.Diagnostics.Debug.WriteLine("WebGPU uses PCF for PCFSoft.");
            }
        }

        return !Enabled ? 0u : Type == ShadowMapType.Basic ? 1u : Type == ShadowMapType.VSM ? 3u : 2u;
    }
}

/// <summary>Shadow projection and filtering settings owned by one light.</summary>
public abstract class LightShadow
{
    private Vector2 _mapSize = new(512, 512);

    private protected LightShadow() { }

    /// <summary>Camera looking from the light toward its target or current cube face.</summary>
    public abstract Camera Camera { get; }

    /// <summary>Requested resolution per face in pixels. Point lights use the width for both axes.</summary>
    public ref Vector2 MapSize => ref _mapSize;

    /// <summary>Offset added to comparison depth.</summary>
    public float Bias { get; set; }

    /// <summary>Receiver offset along its normal in world units.</summary>
    public float NormalBias { get; set; }

    /// <summary>Filter radius in texels, from 0 to 64.</summary>
    public float Radius { get; set; } = 1;

    /// <summary>Samples per variance blur pass, from 1 to 64.</summary>
    public int BlurSamples { get; set; } = 8;

    /// <summary>Shadow strength from 0 to 1.</summary>
    public float Intensity { get; set; } = 1;

    internal float Near
    {
        get => Camera is PerspectiveCamera p ? p.Near : ((OrthographicCamera)Camera).Near;
        set { if (Camera is PerspectiveCamera p) p.Near = value; else ((OrthographicCamera)Camera).Near = value; }
    }

    internal float Far
    {
        get => Camera is PerspectiveCamera p ? p.Far : ((OrthographicCamera)Camera).Far;
        set { if (Camera is PerspectiveCamera p) p.Far = value; else ((OrthographicCamera)Camera).Far = value; }
    }

    /// <summary>Copies settings and camera state from another shadow of the same kind.</summary>
    /// <remarks>Each camera keeps its own children. Copying a shadow never acquires their resource leases.</remarks>
    public LightShadow Copy(LightShadow source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (ReferenceEquals(this, source)) return this;
        if (this is SpotLightShadow spot && source is SpotLightShadow other)
        {
            spot.Focus = other.Focus;
            spot.Aspect = other.Aspect;
        }
        else if (!(this is PointLightShadow && source is PointLightShadow ||
            this is DirectionalLightShadow && source is DirectionalLightShadow))
        {
            throw new ArgumentException("Expected a shadow of the same kind.", nameof(source));
        }

        Camera.Copy(source.Camera, recursive: false);
        _mapSize = source.MapSize;
        Bias = source.Bias;
        NormalBias = source.NormalBias;
        Radius = source.Radius;
        BlurSamples = source.BlurSamples;
        Intensity = source.Intensity;
        return this;
    }

    /// <summary>Creates a copy with its own camera and no camera children.</summary>
    public abstract LightShadow Clone();
}

/// <summary>Orthographic shadow cast by a directional light.</summary>
public sealed class DirectionalLightShadow : LightShadow
{
    /// <inheritdoc />
    public override OrthographicCamera Camera { get; } = new(-5, 5, 5, -5, 0.5f, 500);

    /// <inheritdoc />
    public override DirectionalLightShadow Clone() => (DirectionalLightShadow)new DirectionalLightShadow().Copy(this);
}

/// <summary>Perspective shadow and texture projection of a spot light.</summary>
public sealed class SpotLightShadow : LightShadow
{
    /// <inheritdoc />
    public override PerspectiveCamera Camera { get; } = new(50, 1, 0.5f, 500);

    /// <summary>Field of view relative to the cone angle.</summary>
    public float Focus { get; set; } = 1;

    /// <summary>Aspect multiplier applied to the requested map dimensions.</summary>
    public float Aspect { get; set; } = 1;

    /// <inheritdoc />
    public override SpotLightShadow Clone() => (SpotLightShadow)new SpotLightShadow().Copy(this);
}

/// <summary>Six square faces sharing a 90 degree camera.</summary>
public sealed class PointLightShadow : LightShadow
{
    /// <inheritdoc />
    public override PerspectiveCamera Camera { get; } = new(90, 1, 0.5f, 500);

    /// <inheritdoc />
    public override PointLightShadow Clone() => (PointLightShadow)new PointLightShadow().Copy(this);
}
