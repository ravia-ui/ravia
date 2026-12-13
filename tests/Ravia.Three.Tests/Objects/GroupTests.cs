// Ported from three.js r186 (test/unit/src/objects/Group.tests.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Skipped (JS-only): Extending, Instancing, isGroup. Ravia addition: Clone keeps the Group type.

using Xunit;

namespace Ravia.Three.Tests.Objects;

public sealed class GroupTests
{
    [Fact]
    public void Type() => Assert.Equal("Group", new Group().Type);

    [Fact]
    public void CloneKeepsTypeAndChildren()
    {
        var group = new Group { Name = "g" };
        group.Add(new Object3D());
        Group clone = group.Clone();
        Assert.Equal("g", clone.Name);
        Assert.Equal(1, clone.Children.Count);
    }
}
