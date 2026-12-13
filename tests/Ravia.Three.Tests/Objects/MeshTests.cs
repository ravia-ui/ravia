// Ported from three.js r186 (test/unit/src/objects/Mesh.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending, Instancing, isMesh. Deferred: raycast, raycast/range (Raycaster ships in M10d);
// the material-array half of copy/material (multi-material arrays arrive in M10b). Ravia additions: defaults,
// shared references, GetVertexPosition.

using Xunit;

namespace Ravia.Three.Tests.Objects;

public sealed class MeshTests
{
    [Fact]
    public void Type() => Assert.Equal("Mesh", new Mesh().Type);

    [Fact]
    public void CopyMaterial()
    {
        // Non arrays are not cloned
        var mesh2 = new Mesh();
        Mesh copy2 = mesh2.Clone();
        Assert.Same(mesh2.Material, copy2.Material);
        Assert.Same(mesh2.Geometry, copy2.Geometry);
    }

    [Fact]
    public void DefaultsAndConstructorArguments()
    {
        var mesh = new Mesh();
        Assert.IsType<BufferGeometry>(mesh.Geometry);
        Assert.IsType<MeshBasicMaterial>(mesh.Material);
        Assert.Equal(1, mesh.Count);

        var geometry = new BufferGeometry();
        var material = new MeshNormalMaterial();
        var withArgs = new Mesh(geometry, material);
        Assert.Same(geometry, withArgs.Geometry);
        Assert.Same(material, withArgs.Material);

        var other = new MeshDepthMaterial();
        withArgs.Material = other;
        Assert.Same(other, withArgs.Material);
        Assert.Throws<ArgumentNullException>(() => withArgs.Material = null!);
        Assert.Throws<ArgumentNullException>(() => withArgs.Geometry = null!);

        var target = new Mesh();
        target.Copy(withArgs);
        Assert.Same(geometry, target.Geometry);
        Assert.Same(other, target.Material);
    }

    [Fact]
    public void GetVertexPosition()
    {
        var geometry = new BufferGeometry();
        geometry.SetAttribute("position", new Float32BufferAttribute([1, 2, 3, 4, 5, 6], 3));
        var mesh = new Mesh(geometry);
        Vector3 v = default;
        Assert.Equal(new Vector3(4, 5, 6), mesh.GetVertexPosition(1, ref v));
        Assert.Throws<InvalidOperationException>(() => new Mesh().GetVertexPosition(0, ref v));
    }
}
