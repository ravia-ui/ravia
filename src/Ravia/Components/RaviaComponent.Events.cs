namespace Ravia;

public abstract partial class RaviaComponent
{
    /// <summary>
    /// Handles UI events routed through <see cref="ElementNode.SimpleEventSlot"/> for
    /// handwritten controls authored with simplified <see cref="FrameBuilder"/> helpers
    /// (0 B steady-state GC).
    /// </summary>
    /// <param name="e">Immutable UI event payload passed by <c>in</c> reference.</param>
    protected virtual void OnEvent(in UiEvent e)
    {
        _ = e;
    }
}
