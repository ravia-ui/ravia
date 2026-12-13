// Ported from three.js r186 (src/core/Object3D.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Hierarchy and traversal (plan A6/A7). add/remove with several arguments map to zero-allocation two-argument
// overloads and a params ReadOnlySpan overload. Traversal callbacks: Traverse<TState>(state, static (s, o) => …)
// allocates nothing; the Action<Object3D> overloads exist for familiarity (closures are the caller's choice).
// three.js console.error cases (adding an object to itself, adding null) write to Debug output and are ignored.

using System.Diagnostics;

namespace Ravia.Three;

public partial class Object3D
{
    /// <summary>
    /// Adds the object as a child (removing it from its current parent first). Adding an object to itself or to one of
    /// its own descendants is ignored (it would create a cycle).
    /// </summary>
    public Object3D Add(Object3D @object)
    {
        if (@object is null)
        {
            Debug.WriteLine("THREE.Object3D.Add: object not an instance of THREE.Object3D.");
            return this;
        }

        if (WouldCreateCycle(@object))
        {
            Debug.WriteLine("THREE.Object3D.Add: object can't be added as a child of itself or of its descendants.");
            return this;
        }

        @object.RemoveFromParent();
        @object.Parent = this;
        _children.Items.Add(@object);
        return this;
    }

    /// <summary>Adds both objects as children, in order (three.js <c>add(a, b)</c>).</summary>
    public Object3D Add(Object3D object1, Object3D object2)
    {
        Add(object1);
        return Add(object2);
    }

    /// <summary>Adds the objects as children, in order (three.js <c>add(a, b, …)</c>).</summary>
    public Object3D Add(params ReadOnlySpan<Object3D> objects)
    {
        for (int i = 0; i < objects.Length; i++)
        {
            Add(objects[i]);
        }

        return this;
    }

    /// <summary>Removes the object from the children; nothing happens if it is not a child.</summary>
    public Object3D Remove(Object3D @object)
    {
        List<Object3D> items = _children.Items;
        int index = items.IndexOf(@object);
        if (index != -1)
        {
            @object.Parent = null;
            items.RemoveAt(index);
        }

        return this;
    }

    /// <summary>Removes both objects from the children (three.js <c>remove(a, b)</c>).</summary>
    public Object3D Remove(Object3D object1, Object3D object2)
    {
        Remove(object1);
        return Remove(object2);
    }

    /// <summary>Removes the objects from the children (three.js <c>remove(a, b, …)</c>).</summary>
    public Object3D Remove(params ReadOnlySpan<Object3D> objects)
    {
        for (int i = 0; i < objects.Length; i++)
        {
            Remove(objects[i]);
        }

        return this;
    }

    /// <summary>Removes this object from its parent, if any.</summary>
    public Object3D RemoveFromParent()
    {
        Parent?.Remove(this);
        return this;
    }

    /// <summary>Removes all children.</summary>
    public Object3D Clear()
    {
        List<Object3D> items = _children.Items;
        for (int i = 0; i < items.Count; i++)
        {
            items[i].Parent = null;
        }

        items.Clear();
        return this;
    }

    /// <summary>
    /// Adds the object as a child while keeping its world transform. Does not support scene graphs with
    /// non-uniformly scaled nodes.
    /// </summary>
    public Object3D Attach(Object3D @object)
    {
        ArgumentNullException.ThrowIfNull(@object);
        if (WouldCreateCycle(@object))
        {
            Debug.WriteLine("THREE.Object3D.Attach: object can't be attached to itself or to its descendants.");
            return this;
        }
        UpdateWorldMatrix(true, false);
        Matrix4 m1 = _matrixWorld;
        m1.Invert();
        if (@object.Parent is not null)
        {
            @object.Parent.UpdateWorldMatrix(true, false);
            m1.Multiply(@object.Parent._matrixWorld);
        }

        @object.ApplyMatrix4(m1);
        @object.RemoveFromParent();
        @object.Parent = this;
        _children.Items.Add(@object);
        @object.UpdateWorldMatrix(false, true);
        return this;
    }

    /// <summary>
    /// Ravia addition: true when <paramref name="object"/> is this object or one of its ancestors. three.js does not
    /// check; in .NET the resulting infinite recursion is an uncatchable stack overflow.
    /// </summary>
    private bool WouldCreateCycle(Object3D @object)
    {
        for (Object3D? node = this; node is not null; node = node.Parent)
        {
            if (ReferenceEquals(node, @object))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns the first object (this or a descendant, depth-first) with the given <see cref="Id"/>, or <see langword="null"/>.</summary>
    public Object3D? GetObjectById(int id)
    {
        if (Id == id)
        {
            return this;
        }

        List<Object3D> children = _children.Items;
        for (int i = 0, l = children.Count; i < l; i++)
        {
            Object3D? found = children[i].GetObjectById(id);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>Returns the first object (this or a descendant, depth-first) with the given <see cref="Name"/>, or <see langword="null"/>.</summary>
    public Object3D? GetObjectByName(string name)
    {
        if (string.Equals(Name, name, StringComparison.Ordinal))
        {
            return this;
        }

        List<Object3D> children = _children.Items;
        for (int i = 0, l = children.Count; i < l; i++)
        {
            Object3D? found = children[i].GetObjectByName(name);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>Calls <paramref name="callback"/> for this object and all descendants, depth-first (0 B with a static lambda).</summary>
    /// <remarks>
    /// <typeparamref name="TState"/> is a reference type so a <see langword="static"/> lambda plus state allocates nothing.
    /// Do not add or remove children of the visited objects inside the callback (the child lists are indexed in place).
    /// </remarks>
    public void Traverse<TState>(TState state, Action<TState, Object3D> callback)
        where TState : class
    {
        callback(state, this);
        List<Object3D> children = _children.Items;
        for (int i = 0, l = children.Count; i < l; i++)
        {
            children[i].Traverse(state, callback);
        }
    }

    /// <summary>Calls <paramref name="callback"/> for this object and all descendants, depth-first.</summary>
    public void Traverse(Action<Object3D> callback)
    {
        callback(this);
        List<Object3D> children = _children.Items;
        for (int i = 0, l = children.Count; i < l; i++)
        {
            children[i].Traverse(callback);
        }
    }

    /// <summary>Like <see cref="Traverse{TState}"/>, but skips invisible objects and their descendants.</summary>
    public void TraverseVisible<TState>(TState state, Action<TState, Object3D> callback)
        where TState : class
    {
        if (!Visible)
        {
            return;
        }

        callback(state, this);
        List<Object3D> children = _children.Items;
        for (int i = 0, l = children.Count; i < l; i++)
        {
            children[i].TraverseVisible(state, callback);
        }
    }

    /// <summary>Like <see cref="Traverse(Action{Object3D})"/>, but skips invisible objects and their descendants.</summary>
    public void TraverseVisible(Action<Object3D> callback)
    {
        if (!Visible)
        {
            return;
        }

        callback(this);
        List<Object3D> children = _children.Items;
        for (int i = 0, l = children.Count; i < l; i++)
        {
            children[i].TraverseVisible(callback);
        }
    }

    /// <summary>Calls <paramref name="callback"/> for each ancestor, parent first.</summary>
    public void TraverseAncestors<TState>(TState state, Action<TState, Object3D> callback)
        where TState : class
    {
        Object3D? parent = Parent;
        if (parent is not null)
        {
            callback(state, parent);
            parent.TraverseAncestors(state, callback);
        }
    }

    /// <summary>Calls <paramref name="callback"/> for each ancestor, parent first.</summary>
    public void TraverseAncestors(Action<Object3D> callback)
    {
        Object3D? parent = Parent;
        if (parent is not null)
        {
            callback(parent);
            parent.TraverseAncestors(callback);
        }
    }
}
