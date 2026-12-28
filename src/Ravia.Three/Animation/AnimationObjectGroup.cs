// Ported from three.js r186 (src/animation/AnimationObjectGroup.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape: a plain list. r186 keeps the bindings of removed objects for later; here they go, and an object that comes back is
// looked up again.

using System.Runtime.InteropServices;

namespace Ravia.Three;

/// <summary>Objects that one mixer drives in the same way (three.js <c>AnimationObjectGroup</c>).</summary>
public sealed class AnimationObjectGroup
{
    /// <summary>Creates a group.</summary>
    public AnimationObjectGroup(params ReadOnlySpan<Object3D> objects) => Add(objects);

    /// <summary>Number of objects.</summary>
    public int Count => Items.Count;

    internal List<Object3D> Items { get; } = [];

    /// <summary>What mixers found in the objects. Weak, because a group must not keep the mixers alive.</summary>
    private readonly List<WeakReference<GroupMembers>> _found = [];

    /// <summary>Wakes the canvases of all mixers that drive this group.</summary>
    internal Action? Changed { get; set; }

    /// <summary>
    /// Adds objects. They follow from the next change of a value on. It is different while a playing clip has no object with its
    /// property, for example because the group was empty. Then it waits for the first update in which an added object has it, and
    /// starts there with the value of that moment. Objects that were in the group at <see cref="AnimationAction.Play"/> are looked
    /// at only then, and emptying a group whose clip has started does not make it wait again.
    /// </summary>
    public void Add(params ReadOnlySpan<Object3D> objects)
    {
        bool changed = false;
        foreach (Object3D item in objects)
        {
            ArgumentNullException.ThrowIfNull(item);
            if (IndexOf(item) >= 0) continue;
            Items.Add(item);
            foreach (WeakReference<GroupMembers> found in _found)
                if (found.TryGetTarget(out GroupMembers? members)) members.Add(item);
            changed = true;
        }

        if (changed) Changed?.Invoke();
    }

    /// <summary>Removes objects. They keep their last values.</summary>
    public void Remove(params ReadOnlySpan<Object3D> objects)
    {
        bool changed = false;
        foreach (Object3D item in objects)
        {
            int index = IndexOf(item);
            if (index < 0) continue;
            Items.RemoveAt(index);
            // Even an action that has stopped must not hold on to an object that is gone.
            foreach (WeakReference<GroupMembers> found in _found)
                if (found.TryGetTarget(out GroupMembers? members)) members.Remove(item);
            changed = true;
        }

        if (changed) Changed?.Invoke();
    }

    /// <summary>An app may call two of its objects equal. They are two objects all the same.</summary>
    private int IndexOf(Object3D item)
    {
        for (int i = 0; i < Items.Count; i++)
            if (ReferenceEquals(Items[i], item)) return i;
        return -1;
    }

    /// <summary>What a track means in the objects, now and after every change of the group.</summary>
    internal GroupMembers Find(in TrackTarget target)
    {
        var members = new GroupMembers(target, Items);
        _found.RemoveAll(static item => !item.TryGetTarget(out GroupMembers? known));
        _found.Add(new(members));
        return members;
    }
}

/// <summary>
/// One property of all objects of a group. The node of an object is looked up when the object comes in and stays, because a clip
/// that plays may change the very name it was found by. As in r186, a node that was missing gets a second chance at first use, and only then
/// is it settled which material is meant.
/// </summary>
internal sealed class GroupMembers
{
    private readonly TrackTarget _target;
    private readonly TrackPath _path;
    private readonly bool _valid;
    private readonly List<GroupMember> _members = [];
    private int _open;

    /// <summary>
    /// Whether the property has started, so that the node of a new object is settled when it comes in. Before, every look goes
    /// through the object again, because its parts may still change.
    /// </summary>
    internal bool KeepsNodes { get; set; }

    internal GroupMembers(in TrackTarget target, List<Object3D> items)
    {
        _target = target;
        _valid = PropertyBinding.TryParse(target.Path, out _path);
        foreach (Object3D item in items) Add(item);
    }

    /// <summary>The objects in the order of the group, without those that turned out not to have the property.</summary>
    internal Span<GroupMember> All => CollectionsMarshal.AsSpan(_members);

    /// <summary>
    /// Settles what the track means in new objects: in all of them, or only in those that a clip has to write again. Has to
    /// happen before any clip writes.
    /// </summary>
    internal void Settle(bool onlyStale = false)
    {
        if (_open == 0) return;
        Refresh();
        int kept = 0;
        foreach (GroupMember known in All)
        {
            GroupMember member = known;
            if (!member.Settled && (member.Stale || !onlyStale))
            {
                _open--;
                if (!TryFind(member, out member.Property)) continue;
                member.Settled = true;
            }

            _members[kept++] = member;
        }

        _members.RemoveRange(kept, _members.Count - kept);
    }

    /// <summary>Another material than the one that was written does not have to be written again, and the old one may go.</summary>
    internal void Refresh()
    {
        if (_open == 0) return;
        foreach (ref GroupMember member in All)
        {
            if (member.Settled || !member.Stale) continue;
            if (!TryFind(member, out AnimatedProperty property) || !property.Equals(member.Property)) member.Mark(default, false);
        }
    }

    /// <summary>What the track means in the first object that has the property, without settling it.</summary>
    internal bool TryFirst(out AnimatedProperty property)
    {
        foreach (ref GroupMember member in All)
            if (TryFind(member, out property)) return true;
        property = default;
        return false;
    }

    /// <summary>What the track means in an object, as things are now.</summary>
    internal bool TryFind(in GroupMember member, out AnimatedProperty property)
    {
        property = member.Property;
        return member.Settled || ((member.Node ?? PropertyBinding.FindNode(member.Item, _path.Node)) is { } node && AnimatedProperty.TryBind(node, _path, _target, out property));
    }

    internal void Add(Object3D item)
    {
        if (!_valid) return;
        _members.Add(new() { Item = item, Node = KeepsNodes ? PropertyBinding.FindNode(item, _path.Node) : null });
        _open++;
    }

    internal void Remove(Object3D item)
    {
        for (int i = 0; i < _members.Count; i++)
        {
            if (!ReferenceEquals(_members[i].Item, item)) continue;
            if (!_members[i].Settled) _open--;
            _members.RemoveAt(i);
            return;
        }
    }
}

/// <summary>The property in one object of a group.</summary>
internal struct GroupMember
{
    internal Object3D Item;

    /// <summary>The node, if it was there when the object came in; see <see cref="GroupMembers.KeepsNodes"/>.</summary>
    internal Object3D? Node;

    /// <summary>What the track means here. Until that is settled, what was written while <see cref="Stale"/>, otherwise nothing.</summary>
    internal AnimatedProperty Property;

    internal bool Settled;

    /// <summary>Whether this object may show something else than the others; see <see cref="PropertyMixer.Stale"/>.</summary>
    internal bool Stale;

    internal void Mark(in AnimatedProperty property, bool stale)
    {
        Stale = stale;
        // Before it is settled, this must not keep a material alive that the object has lost.
        if (!Settled) Property = stale ? property : default;
    }
}
