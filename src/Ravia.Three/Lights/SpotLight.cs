// Ported from three.js r186 (src/lights/SpotLight.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

namespace Ravia.Three;

/// <summary>A light emitted from a point in one direction along a cone (three.js <c>SpotLight</c>). Intensity is in candela.</summary>
public class SpotLight : Light
{
    /// <summary>Creates a spot light (default white, intensity 1, infinite range, cone π/3, hard edge, decay 2) at <see cref="Object3D.DefaultUp"/>.</summary>
    public SpotLight(Color? color = null, float intensity = 1, float distance = 0, float angle = MathF.PI / 3, float penumbra = 0, float decay = 2)
        : base(color, intensity)
    {
        Position.Copy(DefaultUp);
        UpdateMatrix();
        Distance = distance;
        Angle = angle;
        Penumbra = penumbra;
        Decay = decay;
    }

    /// <summary>Projection and filter settings owned by this light.</summary>
    public SpotLightShadow Shadow { get; } = new();

    /// <summary>Optional projected texture. The caller retains ownership.</summary>
    public Texture? Map { get; set; }

    /// <inheritdoc />
    public override string Type => "SpotLight";

    /// <summary>The object the light points at (default at the origin); see <see cref="DirectionalLight.Target"/>.</summary>
    public Object3D Target
    {
        get;
        set
        {
            if (ReferenceEquals(value, field)) return;
            var old = TakeOwnedTarget();
            field = value;
            if (old is not null) RollbackTree(old);
        }
    } = new();

    private Object3D? _ownedTarget;
    [ThreadStatic] private static HashSet<Object3D>? t_copying;

    internal override Object3D? TakeOwnedTarget()
    {
        Object3D? target = _ownedTarget;
        _ownedTarget = null;
        if (target is not { DetachedTarget: true, Parent: null }) return null;
        target.DetachedTarget = false;
        return target;
    }

    /// <summary>Maximum range of the light; 0 means no limit (default 0).</summary>
    public float Distance { get; set; }

    /// <summary>Maximum extent of the cone in radians, at most π/2 (default π/3).</summary>
    public float Angle { get; set; }

    /// <summary>Fraction of the cone attenuated by the penumbra, in [0, 1] (default 0).</summary>
    public float Penumbra { get; set; }

    /// <summary>How the light dims along the distance (default 2, physically correct).</summary>
    public float Decay { get; set; }

    /// <summary>The luminous power in lumens: <c>Intensity × π</c>.</summary>
    public float Power
    {
        get => Intensity * MathF.PI;
        set => Intensity = value / MathF.PI;
    }

    /// <inheritdoc />
    public override Object3D Copy(Object3D source, bool recursive = true) => CopyLight(source, recursive, true);

    internal void CopyWithoutTarget(Object3D source) => CopyLight(source, false, false);

    private Object3D CopyLight(Object3D source, bool recursive, bool copyTarget)
    {
        int count = Children.Count;
        var active = t_copying ??= new(ReferenceEqualityComparer.Instance);
        if (!active.Add(source)) throw new InvalidOperationException("Cyclic light target.");
        try
        {
            base.Copy(source, recursive);
            if (source is not SpotLight light) return this;
            Shadow.Copy(light.Shadow);
            Map = light.Map;
            Distance = light.Distance;
            Angle = light.Angle;
            Penumbra = light.Penumbra;
            Decay = light.Decay;
            if (copyTarget)
            {
                Object3D target = light.Target.Clone();
                Target = target;
                _ownedTarget = target;
                target.DetachedTarget = true;
            }

            return this;
        }
        catch
        {
            RollbackChildren(count);
            throw;
        }
        finally
        {
            active.Remove(source);
        }
    }

    /// <inheritdoc />
    public override SpotLight Clone(bool recursive = true) => (SpotLight)new SpotLight().Copy(this, recursive);
}
