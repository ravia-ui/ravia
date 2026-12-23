namespace Ravia;

public abstract partial class RaviaComponent
{
    /// <summary>
    /// Compile-time or handwritten <see cref="StyleTargetId"/> published by this component so
    /// parameterless <see cref="FrameBuilder.GetComponentStyle(StyleVariantId, bool, StyleConditionFlags, StyleBreakpointBucket)"/>
    /// resolves the component's target rule with zero reflection and <c>0 B</c> steady-state GC.
    /// </summary>
    public virtual StyleTargetId StyleTarget => StyleTargetId.None;
}
