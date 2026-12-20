// Ported from three.js r186 (src/lights/DirectionalLight.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

namespace Ravia.Three;

/// <summary>
/// A light infinitely far away whose rays are parallel, shining from its position towards <see cref="Target"/>
/// (three.js <c>DirectionalLight</c>). Intensity is in lux.
/// </summary>
public class DirectionalLight : Light
{
    /// <summary>Creates a directional light (default white, intensity 1) positioned at <see cref="Object3D.DefaultUp"/>.</summary>
    public DirectionalLight(Color? color = null, float intensity = 1)
        : base(color, intensity)
    {
        Position.Copy(DefaultUp);
        UpdateMatrix();
    }

    /// <summary>Projection and filter settings owned by this light.</summary>
    public DirectionalLightShadow Shadow { get; } = new();

    /// <inheritdoc />
    public override string Type => "DirectionalLight";

    /// <summary>
    /// The object the light points at (default at the origin). As in three.js, the renderer reads its
    /// <see cref="Object3D.MatrixWorld"/>: add it to the scene (or call <c>Target.UpdateMatrixWorld()</c>) after moving it.
    /// </summary>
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
            if (source is not DirectionalLight light) return this;
            Shadow.Copy(light.Shadow);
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
    public override DirectionalLight Clone(bool recursive = true) => (DirectionalLight)new DirectionalLight().Copy(this, recursive);
}
