// Ported from three.js r186 (src/scenes/Scene.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Plan A9: Background is a Color only (texture/cube-texture backgrounds arrive in M10b). Not ported yet: environment
// (M10b), fog (M10b), overrideMaterial (M10b), isScene (use `is Scene`), toJSON, the __THREE_DEVTOOLS__ hook.
// BackgroundBlurriness/BackgroundIntensity/BackgroundRotation/EnvironmentIntensity/EnvironmentRotation are stored.

namespace Ravia.Three;

/// <summary>The root of a scene graph: defines what is rendered and where (three.js <c>Scene</c>).</summary>
public class Scene : Object3D
{
    private Euler _backgroundRotation = new();
    private Euler _environmentRotation = new();

    /// <inheritdoc />
    public override string Type => "Scene";

    /// <summary>The background colour, or <see langword="null"/> (default) for the renderer's clear colour.</summary>
    public Color? Background { get; set; }

    /// <summary>The fog applied to every material with <c>Fog</c> enabled (<see cref="Ravia.Three.Fog"/> or <see cref="FogExp2"/>), or <see langword="null"/> (default).</summary>
    public FogBase? Fog { get; set; }

    /// <summary>The blurriness of a texture background in [0, 1] (default 0; textures arrive in M10b).</summary>
    public float BackgroundBlurriness { get; set; }

    /// <summary>Attenuates the background colour (default 1).</summary>
    public float BackgroundIntensity { get; set; } = 1;

    /// <summary>The rotation of a texture background in radians (default (0, 0, 0)). Returned by reference.</summary>
    public ref Euler BackgroundRotation => ref _backgroundRotation;

    /// <summary>Attenuates the colour from the environment map (default 1; environment maps arrive in M10b).</summary>
    public float EnvironmentIntensity { get; set; } = 1;

    /// <summary>The rotation of the environment map in radians (default (0, 0, 0)). Returned by reference.</summary>
    public ref Euler EnvironmentRotation => ref _environmentRotation;

    /// <inheritdoc />
    public override Object3D Copy(Object3D source, bool recursive = true)
    {
        base.Copy(source, recursive);
        if (source is Scene scene)
        {
            if (scene.Background is not null)
            {
                Background = scene.Background;
            }

            if (scene.Fog is not null)
            {
                Fog = scene.Fog.Clone();
            }

            BackgroundBlurriness = scene.BackgroundBlurriness;
            BackgroundIntensity = scene.BackgroundIntensity;
            _backgroundRotation = scene._backgroundRotation;
            EnvironmentIntensity = scene.EnvironmentIntensity;
            _environmentRotation = scene._environmentRotation;
            MatrixAutoUpdate = scene.MatrixAutoUpdate;
        }

        return this;
    }

    /// <inheritdoc />
    public override Scene Clone(bool recursive = true) => (Scene)new Scene().Copy(this, recursive);
}
