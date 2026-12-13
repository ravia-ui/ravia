// Ported from three.js r186 (src/objects/Group.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Not ported: isGroup (use `is Group`).

namespace Ravia.Three;

/// <summary>An object used to group other objects so they transform together (three.js <c>Group</c>).</summary>
public class Group : Object3D
{
    /// <inheritdoc />
    public override string Type => "Group";

    /// <inheritdoc />
    public override Group Clone(bool recursive = true) => (Group)new Group().Copy(this, recursive);
}
