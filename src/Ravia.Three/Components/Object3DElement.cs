using System.Diagnostics;

namespace Ravia.Three.Components;

/// <summary>
/// Base of the declarative object elements (<c>&lt;Mesh&gt;</c>, <c>&lt;Group&gt;</c>, <c>&lt;Primitive&gt;</c>, cameras). It adds no
/// layout node: it attaches its object to the cascaded parent object (the canvas scene or an enclosing element),
/// copies only the parameters that changed since the last render (a <see langword="null"/> parameter leaves the
/// object's own value, so <c>OnFrame</c> changes survive re-renders), runs <see cref="OnFrame"/> each canvas frame, and
/// cascades its object to its own content.
/// </summary>
public abstract partial class Object3DElement : RaviaComponent, IViewLifetime, IFrameSubscriber
{
    private const uint ObjectCascadeCallSite = 1u;

    private Object3D? _parent;
    private Object3D? _attached;
    private ThreeState? _state;
    private bool _subscribed;
    private Vector3? _position;
    private Euler? _rotation;
    private Vector3? _scale;
    private bool? _castShadow;

    /// <summary>Overrides target.CastShadow when supplied.</summary>
    [Parameter]
    public bool? CastShadow { get; set; }

    private bool? _receiveShadow;

    /// <summary>Overrides target.ReceiveShadow when supplied.</summary>
    [Parameter]
    public bool? ReceiveShadow { get; set; }

    private bool? _visible;
    private int? _renderOrder;
    private bool? _frustumCulled;
    private string? _name;
    private bool _warnedNoParent;

    /// <summary>Local position (R3F <c>position</c>); <see langword="null"/> leaves the object's value.</summary>
    [Parameter]
    public Vector3? Position { get; set; }

    /// <summary>Local rotation in radians (R3F <c>rotation</c>); <see langword="null"/> leaves the object's value.</summary>
    [Parameter]
    public Euler? Rotation { get; set; }

    /// <summary>Local scale (R3F <c>scale</c>); <see langword="null"/> leaves the object's value.</summary>
    [Parameter]
    public Vector3? Scale { get; set; }

    /// <summary>How changes of position, rotation and scale are shown, and of colour and intensity of a light.</summary>
    [Parameter]
    public Motion3D Motion { get; set; }

    /// <summary><c>object.visible</c>; <see langword="null"/> leaves the object's value.</summary>
    [Parameter]
    public bool? Visible { get; set; }

    /// <summary><c>object.renderOrder</c>; <see langword="null"/> leaves the object's value.</summary>
    [Parameter]
    public int? RenderOrder { get; set; }

    /// <summary><c>object.frustumCulled</c>; <see langword="null"/> leaves the object's value.</summary>
    [Parameter]
    public bool? FrustumCulled { get; set; }

    /// <summary><c>object.name</c>; <see langword="null"/> leaves the object's value.</summary>
    [Parameter]
    public string? Name { get; set; }

    /// <summary>
    /// Runs before each rendered canvas frame (R3F <c>useFrame</c>). Bind a method: <c>OnFrame="Spin"</c> with
    /// <c>void Spin(FrameState s) =&gt; s.Object.Rotation.X += s.Delta;</c> (0 B per frame).
    /// </summary>
    [Parameter]
    public RaviaCallback<FrameState> OnFrame { get; set; }

    /// <summary>Child elements attached to this element's object.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>The canvas state this element belongs to (<see langword="null"/> outside a canvas).</summary>
    protected ThreeState? State => _state;

    /// <summary>The object this element attaches (its own, or the <c>&lt;Primitive&gt;</c> object).</summary>
    protected abstract Object3D? Target { get; }

    /// <summary>Whether children see a changing object (only <c>&lt;Primitive&gt;</c>, whose object is a parameter).</summary>
    private protected virtual bool TargetCanChange => false;

    /// <inheritdoc />
    protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
    {
        _ = b.TryReadCascadingValue(name: null, out Object3D? parent);
        _ = b.TryReadCascadingValue(name: null, out ThreeState? state);
        bool changed = false;
        if (!ReferenceEquals(state, _state))
        {
            if (_subscribed)
            {
                _state?.Unsubscribe(this);
                _subscribed = false;
            }

            UnregisterInput();
            if (_attached is { } moving) _state?.StopMotion(moving);
            OnStateChanging(_state, state);
            _state = state;
            changed = true;
        }

        if (!ReferenceEquals(parent, _parent))
        {
            _parent = parent;
            changed = true;
        }

        return changed;
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        bool changed = SyncAttachment();
        Object3D? target = Target;
        if (target is not null)
        {
            bool fresh = changed;
            changed |= ApplyTransforms(target, fresh);
            changed |= ApplyElementParameters(fresh);
        }

        SyncSubscription();
        SyncInput();
        if (changed)
        {
            InvalidateCanvas();
        }
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        if (!ChildContent.HasValue)
        {
            return;
        }

        Object3D? target = Target;
        if (target is null)
        {
            // A <Primitive> without an object (e.g. still loading): its children wait instead of attaching to the
            // enclosing object.
            return;
        }

        using CascadingValueScope<Object3D> scope = b.PushCascadingValue(selfId, ObjectCascadeCallSite, 0u, in target, isFixed: !TargetCanChange);
        ChildContent.Invoke(ref b);
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        DetachObject();
        if (_subscribed)
        {
            _state?.Unsubscribe(this);
            _subscribed = false;
        }

        OnStateChanging(_state, null);
        InvalidateCanvas();
        _state = null;
        _parent = null;
        base.OnUnmount();
    }

    /// <inheritdoc />
    void IFrameSubscriber.OnUnsubscribed() => _subscribed = false;

    /// <inheritdoc />
    void IFrameSubscriber.InvokeFrame(ThreeState state, float delta, double elapsed)
    {
        if (OnFrame.HasValue && Target is { } target)
        {
            OnFrame.Invoke(new FrameState(target, delta, elapsed, state));
        }
    }

    /// <summary>Applies the element's own parameters; returns whether the object changed. <paramref name="fresh"/> is
    /// true when the object was just attached (apply every non-null parameter).</summary>
    private protected virtual bool ApplyElementParameters(bool fresh) => false;

    /// <summary>Called when the cascaded canvas state changes (cameras register as default there).</summary>
    private protected virtual void OnStateChanging(ThreeState? previous, ThreeState? next)
    {
    }

    /// <summary>Asks the canvas for a frame unless it is gone.</summary>
    private protected void InvalidateCanvas()
    {
        if (_state is { IsDisposed: false } state)
        {
            state.Invalidate();
        }
    }

    private static bool Changed<T>(ref T? last, T? next, bool fresh)
        where T : struct, IEquatable<T>
    {
        if (!fresh && Nullable.Equals(last, next))
        {
            return false;
        }

        last = next;
        return next.HasValue;
    }

    private bool SyncAttachment()
    {
        Object3D? target = Target;
        Object3D? parent = _parent;
        if (ReferenceEquals(_attached, target) && (target is null || ReferenceEquals(target.Parent, parent)))
        {
            return false;
        }

        DetachObject();
        if (target is null)
        {
            return false;
        }

        if (parent is null)
        {
            if (!_warnedNoParent)
            {
                _warnedNoParent = true;
                Debug.WriteLine($"THREE.{GetType().Name}: element outside a <ThreeCanvas>; nothing is attached.");
            }

            return false;
        }

        _ = parent.Add(target);
        _attached = target;
        return true;
    }

    private void DetachObject()
    {
        UnregisterInput();
        if (_attached is { } attached)
        {
            _state?.StopMotion(attached);
            if (attached.Parent is { } parent && (ReferenceEquals(parent, _parent) || _parent is null))
            {
                _ = parent.Remove(attached);
            }
            else
            {
                _ = attached.RemoveFromParent();
            }

            _attached = null;
        }
    }

    private bool ApplyTransforms(Object3D target, bool fresh)
    {
        bool changed = false;
        if (Changed(ref _position, Position, fresh))
        {
            Place(target, AnimatedKind.Position, _position!.Value, fresh);
            changed = true;
        }

        if (Changed(ref _rotation, Rotation, fresh))
        {
            Euler next = _rotation!.Value;
            if (target.Rotation.Order != next.Order)
            {
                _state?.StopMotion(AnimatedProperty.Of(target, AnimatedKind.Rotation));
                target.Rotation.Reorder(next.Order);
            }

            Place(target, AnimatedKind.Rotation, new Vector3(next.X, next.Y, next.Z), fresh);
            changed = true;
        }

        if (Changed(ref _scale, Scale, fresh))
        {
            Place(target, AnimatedKind.Scale, _scale!.Value, fresh);
            changed = true;
        }

        if (Changed(ref _castShadow, CastShadow, fresh))
        {
            target.CastShadow = _castShadow!.Value;
            changed = true;
        }

        if (Changed(ref _receiveShadow, ReceiveShadow, fresh))
        {
            target.ReceiveShadow = _receiveShadow!.Value;
            changed = true;
        }

        if (Changed(ref _visible, Visible, fresh))
        {
            target.Visible = _visible!.Value;
            changed = true;
        }

        if (Changed(ref _renderOrder, RenderOrder, fresh))
        {
            target.RenderOrder = _renderOrder!.Value;
            changed = true;
        }

        if (Changed(ref _frustumCulled, FrustumCulled, fresh))
        {
            target.FrustumCulled = _frustumCulled!.Value;
            changed = true;
        }

        if ((fresh || !string.Equals(_name, Name, StringComparison.Ordinal)) && Name is not null)
        {
            target.Name = Name;
            changed = true;
        }

        _name = Name;
        return changed;
    }

    private void Place(Object3D target, AnimatedKind kind, Vector3 value, bool fresh) =>
        ThreeState.Place(_state, AnimatedProperty.Of(target, kind), [value.X, value.Y, value.Z], Motion, fresh);

    private void SyncSubscription()
    {
        bool want = OnFrame.HasValue && _state is { IsDisposed: false } && Target is not null;
        if (want && !_subscribed)
        {
            _state!.Subscribe(this);
            _subscribed = true;
        }
        else if (!want && _subscribed)
        {
            _state?.Unsubscribe(this);
            _subscribed = false;
        }
    }
}
