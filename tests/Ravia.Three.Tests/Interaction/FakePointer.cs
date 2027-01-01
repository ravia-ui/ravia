namespace Ravia.Three.Tests.Interaction;

/// <summary>A window that captures the mouse without a real cursor.</summary>
internal sealed class FakePointer : IRelativePointer
{
    internal IRelativePointerTarget? Target;
    internal int Locks, Releases;
    internal bool Refuse { get; set; }

    public bool IsSupported { get; set; } = true;

    public bool TryLock(IRelativePointerTarget target)
    {
        if (Refuse || Target != null) return false;
        Target = target;
        Locks++;
        return true;
    }

    public void Release(IRelativePointerTarget target)
    {
        if (!ReferenceEquals(Target, target)) return;
        Target = null;
        Releases++;
    }

    /// <summary>What the window does on Escape.</summary>
    internal void Lose()
    {
        IRelativePointerTarget? target = Target;
        Target = null;
        target?.Lost();
    }

    internal void Click(bool secondary = false)
    {
        Target?.Button(secondary, down: true, KeyModifiers.None);
        Target?.Button(secondary, down: false, KeyModifiers.None);
    }
}
