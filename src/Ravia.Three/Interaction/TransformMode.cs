namespace Ravia.Three;

/// <summary>What the handles of a <c>&lt;TransformControls&gt;</c> change.</summary>
public enum TransformMode
{
    /// <summary>Move the object.</summary>
    Translate = 0,

    /// <summary>Turn the object.</summary>
    Rotate = 1,

    /// <summary>Resize the object.</summary>
    Scale = 2
}

/// <summary>The axes a <c>&lt;TransformControls&gt;</c> works along. Scaling always uses the object's own axes.</summary>
public enum TransformSpace
{
    /// <summary>The axes of the scene.</summary>
    World = 0,

    /// <summary>The object's own axes.</summary>
    Local = 1
}
