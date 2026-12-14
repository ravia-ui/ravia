// Ported from three.js r186 (src/lights/Light.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Not ported: isLight (use `is Light`), toJSON. Shadows arrive in M10b F2c.

namespace Ravia.Three;

/// <summary>Abstract base class for lights (three.js <c>Light</c>). Lights are collected by the renderer while it walks the scene.</summary>
public abstract class Light : Object3D
{
    private Color _color;

    /// <summary>Creates a light with the given colour (default white) and intensity (default 1).</summary>
    protected Light(Color? color = null, float intensity = 1)
    {
        _color = color ?? new Color();
        Intensity = intensity;
    }

    /// <inheritdoc />
    public override string Type => "Light";

    /// <summary>The colour of the light (linear working space). Returned by reference: <c>light.Color = 0xff0000</c> works.</summary>
    public ref Color Color => ref _color;

    /// <summary>The light's strength; units depend on the light type (three.js physical units).</summary>
    public float Intensity { get; set; }

    /// <summary>Whether <see cref="Dispose"/> has been called.</summary>
    public bool IsDisposed { get; private set; }

    /// <inheritdoc />
    protected override bool IsLookAtInverted => true;

    /// <summary>Frees the light (three.js <c>dispose()</c>); a disposed light can still be rendered.</summary>
    public virtual void Dispose() => IsDisposed = true;

    /// <inheritdoc />
    public override Object3D Copy(Object3D source, bool recursive = true)
    {
        base.Copy(source, recursive);
        if (source is Light light)
        {
            _color = light._color;
            Intensity = light.Intensity;
        }

        return this;
    }
}
