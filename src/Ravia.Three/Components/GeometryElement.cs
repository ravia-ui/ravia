using System.Diagnostics;
using THREE = Ravia.Three;

namespace Ravia.Three.Components;

/// <summary>
/// Base of the geometry elements (<c>&lt;BoxGeometry Args="@(1, 1, 1)" /&gt;</c>, R3F <c>&lt;boxGeometry args={[1, 1, 1]} /&gt;</c>).
/// Adds no layout node: it builds its geometry, sets it on the enclosing <c>&lt;Mesh&gt;</c> (or primitive mesh), rebuilds
/// it when <see cref="Args"/> changes (disposing the old one) and disposes it on unmount.
/// </summary>
/// <typeparam name="TGeometry">The geometry class.</typeparam>
/// <typeparam name="TArgs">Its constructor arguments (the geometry's <c>Parameters</c> record).</typeparam>
public abstract class GeometryElement<TGeometry, TArgs> : RaviaComponent
    where TGeometry : BufferGeometry
    where TArgs : struct, IEquatable<TArgs>
{
    private TArgs? _args;
    private THREE.Mesh? _target;
    private Mesh? _targetElement;
    private BufferGeometry? _previous;
    private ThreeState? _state;
    private Object3D? _parent;
    private Mesh? _meshElement;
    private bool _warned;

    /// <summary>Constructor arguments in r186 order (R3F <c>args</c>); <see langword="null"/> uses the r186 defaults.</summary>
    [Parameter]
    public TArgs? Args { get; set; }

    /// <summary>The geometry (R3F <c>ref.current</c>); <see langword="null"/> before the first render.</summary>
    public TGeometry? Object { get; private set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
    }

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        _ = b.TryReadCascadingValue(name: null, out Object3D? parent);
        _ = b.TryReadCascadingValue(name: null, out ThreeState? state);
        _ = b.TryReadCascadingValue(name: null, out Mesh? meshElement);
        bool changed = !ReferenceEquals(parent, _parent) || !ReferenceEquals(state, _state) || !ReferenceEquals(meshElement, _meshElement);
        _parent = parent;
        _state = state;
        _meshElement = meshElement;
        return changed;
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        bool changed = false;
        if (Object is null || !Nullable.Equals(_args, Args))
        {
            _args = Args;
            TGeometry next = Create(Args);
            TGeometry? old = Object;
            Object = next;
            if (_target is not null)
            {
                Assign(next);
            }

            old?.Dispose();
            changed = true;
        }

        changed |= SyncTarget();
        if (changed && _state is { IsDisposed: false } state)
        {
            state.Invalidate();
        }
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        Release();
        Object?.Dispose();
        Object = null;
        if (_state is { IsDisposed: false } state)
        {
            state.Invalidate();
        }

        _state = null;
        base.OnUnmount();
    }

    /// <summary>Builds the geometry (<paramref name="args"/> <see langword="null"/> = r186 defaults).</summary>
    private protected abstract TGeometry Create(TArgs? args);

    private bool SyncTarget()
    {
        THREE.Mesh? target = _parent as THREE.Mesh;
        Mesh? element = _meshElement is { } m && ReferenceEquals(m.Object, target) ? m : null;
        if (ReferenceEquals(target, _target) && ReferenceEquals(element, _targetElement))
        {
            return false;
        }

        Release();
        if (target is null)
        {
            if (!_warned)
            {
                _warned = true;
                Debug.WriteLine($"THREE.{GetType().Name}: a geometry element must be inside a <Mesh> (or a primitive mesh); nothing is attached.");
            }

            return false;
        }

        _target = target;
        _targetElement = element;
        _previous = element is null ? target.Geometry : null;
        Assign(Object!);
        return true;
    }

    private void Assign(TGeometry geometry)
    {
        if (_targetElement is { } element)
        {
            element.SetChildGeometry(geometry);
        }
        else if (_target is { } target)
        {
            target.Geometry = geometry;
        }
    }

    private void Release()
    {
        if (_targetElement is { } element && Object is { } geometry)
        {
            element.ClearChildGeometry(geometry);
        }
        else if (_target is { } target && ReferenceEquals(target.Geometry, Object) && _previous is { IsDisposed: false } previous)
        {
            target.Geometry = previous;
        }

        _target = null;
        _targetElement = null;
        _previous = null;
    }
}
