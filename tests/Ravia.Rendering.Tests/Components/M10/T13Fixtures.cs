namespace Ravia.Rendering.Tests.Components.M10;

/// <summary>Stand-in for a Ravia.Three <c>Object3D</c>: a parent that 0-node children attach to.</summary>
public sealed class FakeObject3D
{
    private readonly List<string> _children = new(4);

    public IReadOnlyList<string> Children => _children;

    public int AttachCount { get; private set; }

    public int DetachCount { get; private set; }

    public void Attach(string name)
    {
        _children.Add(name);
        AttachCount++;
    }

    public void Detach(string name)
    {
        _ = _children.Remove(name);
        DetachCount++;
    }
}

/// <summary>Stand-in for <c>&lt;ThreeCanvas&gt;</c>: one layout node that cascades its root object to its children.</summary>
public sealed class T13FakeCanvas : RaviaComponent
{
    [Parameter]
    public FakeObject3D? Root { get; set; }

    [Parameter]
    public RenderFragment ChildContent { get; set; }

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style s = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f) };
        b.Box(in s, selfId.Value, 1u);
        FakeObject3D? root = Root;
        using CascadingValueScope<FakeObject3D?> scope = b.PushCascadingValue(selfId, 2u, 0u, in root, isFixed: true);
        if (ChildContent.HasValue)
        {
            ChildContent.Invoke(ref b);
        }
    }
}

/// <summary>Stand-in for a declarative 3D child (<c>&lt;Mesh&gt;</c>): emits zero nodes and attaches to the cascaded parent.</summary>
public sealed class T13FakeMesh : RaviaComponent, IDisposable
{
    private FakeObject3D? _parent;

    [Parameter]
    public string Name { get; set; } = "mesh";

    public int RenderCount { get; private set; }

    public bool Disposed { get; private set; }

    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        if (b.TryReadCascadingValue(name: null, out FakeObject3D? parent) && !ReferenceEquals(parent, _parent))
        {
            _parent?.Detach(Name);
            _parent = parent;
            _parent?.Attach(Name);
        }

        return false;
    }

    public override void Render(scoped ref FrameBuilder b) => RenderCount++;

    public override void OnUnmount()
    {
        _parent?.Detach(Name);
        _parent = null;
    }

    public void Dispose() => Disposed = true;
}
