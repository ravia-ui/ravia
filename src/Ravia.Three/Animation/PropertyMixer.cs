// Ported from three.js r186 (src/animation/PropertyBinding.js, src/animation/PropertyMixer.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

using System.Runtime.CompilerServices;
using Ravia.Three.Interop;

namespace Ravia.Three;

/// <summary>What an <see cref="AnimatedProperty"/> reads and writes.</summary>
internal enum AnimatedKind : byte
{
    Position,
    Rotation,
    Scale,
    Quaternion,
    Visible,
    Name,
    Opacity,
    Color,
    Emissive,
    EmissiveIntensity,
    Roughness,
    Metalness,
    LightColor,
    Intensity
}

/// <summary>One property of one object, or one component of it.</summary>
internal readonly struct AnimatedProperty : IEquatable<AnimatedProperty>
{
    private readonly Object3D? _node;
    private readonly Material? _material;
    private readonly AnimatedKind _kind;
    private readonly sbyte _component;

    private AnimatedProperty(Object3D? node, Material? material, AnimatedKind kind, sbyte component)
    {
        _node = node;
        _material = material;
        _kind = kind;
        _component = component;
    }

    internal int Size => _component >= 0 ? 1 : FullSize;

    internal bool IsText => _kind == AnimatedKind.Name;

    private int FullSize => _kind switch
    {
        AnimatedKind.Position or AnimatedKind.Rotation or AnimatedKind.Scale => 3,
        AnimatedKind.Color or AnimatedKind.Emissive or AnimatedKind.LightColor => 3,
        AnimatedKind.Quaternion => 4,
        _ => 1
    };

    /// <summary>A property of an object or a light.</summary>
    internal static AnimatedProperty Of(Object3D node, AnimatedKind kind) => new(node, null, kind, -1);

    /// <summary>A property of a material.</summary>
    internal static AnimatedProperty Of(Material material, AnimatedKind kind) => new(null, material, kind, -1);

    public bool Equals(AnimatedProperty other) =>
        _kind == other._kind && _component == other._component && ReferenceEquals(_node, other._node) && ReferenceEquals(_material, other._material);

    public override bool Equals(object? obj) => obj is AnimatedProperty other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(_node), RuntimeHelpers.GetHashCode(_material), _kind, _component);

    /// <summary>Whether writing one changes the other: the same value, a part of it, or a turn in its other form.</summary>
    internal bool Overlaps(in AnimatedProperty other) =>
        ReferenceEquals(_node, other._node) && ReferenceEquals(_material, other._material) && Value(_kind) == Value(other._kind) &&
        (_component < 0 || other._component < 0 || _component == other._component || _kind != other._kind);

    private static AnimatedKind Value(AnimatedKind kind) => kind == AnimatedKind.Quaternion ? AnimatedKind.Rotation : kind;

    internal bool BelongsTo(object owner) => ReferenceEquals(_material ?? (object?)_node, owner);

    /// <summary>Finds the property a track means below a root.</summary>
    internal static bool TryFind(Object3D root, in TrackTarget track, out AnimatedProperty property)
    {
        property = default;
        return PropertyBinding.TryParse(track.Path, out TrackPath path) && PropertyBinding.FindNode(root, path.Node) is { } found &&
            TryBind(found, path, track, out property);
    }

    /// <summary>Finds the property in a node that is known already. Allocates nothing.</summary>
    internal static bool TryBind(Object3D found, in TrackPath path, in TrackTarget track, out AnimatedProperty property)
    {
        property = default;
        Object3D? node = found;
        if (path.ObjectIndex != null) return false;
        Material? material = null;
        if (path.Object is "material" && Own<Mesh>(node) is { } mesh) material = mesh.Material;
        else if (path.Object != null) return false;
        else if (path.Property is "color" or "intensity" && Own<Light>(node) is { } light) node = light;
        if (KindOf(node, material, path.Property) is not { } kind) return false;
        // A material may have several users; it is one property all the same.
        if (material != null) node = null;
        property = new(node, material, kind, -1);
        if (property.IsText != track.IsText) return false;
        if (path.Index is not { } index) return property.Size == track.Size;
        int component = index is [var letter] ? (kind is AnimatedKind.Color or AnimatedKind.Emissive or AnimatedKind.LightColor ? "rgb" : "xyzw").IndexOf(letter) : -1;
        if (component < 0 || component >= property.FullSize || property.FullSize == 1) return false;
        property = new(node, material, kind, (sbyte)component);
        return track.Size == 1;
    }

    /// <summary>In a glTF file, a node with nothing but a mesh or a light is that mesh or light for three.js. Here it is a child.</summary>
    private static T? Own<T>(Object3D node)
        where T : Object3D
    {
        if (node is T own) return own;
        foreach (Object3D child in node.Children)
            if (child is T { StandsForParent: true } part) return part;
        return null;
    }

    internal void Read(Span<float> target)
    {
        Span<float> all = stackalloc float[4];
        ReadAll(all);
        if (_component >= 0) target[0] = all[_component];
        else all[..target.Length].CopyTo(target);
    }

    internal void Write(ReadOnlySpan<float> values)
    {
        if (_component < 0)
        {
            WriteAll(values);
            return;
        }

        Span<float> all = stackalloc float[4];
        ReadAll(all);
        all[_component] = values[0];
        WriteAll(all[..FullSize]);
    }

    internal string ReadText() => _node!.Name;

    internal void WriteText(string value) => _node!.Name = value;

    private void ReadAll(Span<float> to)
    {
        switch (_kind)
        {
            case AnimatedKind.Position: _node!.Position.ToArray(to); break;
            case AnimatedKind.Rotation: (to[0], to[1], to[2]) = (_node!.Rotation.X, _node!.Rotation.Y, _node!.Rotation.Z); break;
            case AnimatedKind.Scale: _node!.Scale.ToArray(to); break;
            case AnimatedKind.Quaternion: _node!.Quaternion.ToArray(to); break;
            case AnimatedKind.Visible: to[0] = _node!.Visible ? 1 : 0; break;
            case AnimatedKind.Opacity: to[0] = _material!.Opacity; break;
            case AnimatedKind.Color: MaterialColors.Color(_material!).ToArray(to); break;
            case AnimatedKind.Emissive: MaterialColors.Emissive(_material!).ToArray(to); break;
            case AnimatedKind.EmissiveIntensity: to[0] = MaterialColors.EmissiveIntensity(_material!); break;
            case AnimatedKind.Roughness: to[0] = ((MeshStandardMaterial)_material!).Roughness; break;
            case AnimatedKind.Metalness: to[0] = ((MeshStandardMaterial)_material!).Metalness; break;
            case AnimatedKind.LightColor: ((Light)_node!).Color.ToArray(to); break;
            case AnimatedKind.Intensity: to[0] = ((Light)_node!).Intensity; break;
        }
    }

    private void WriteAll(ReadOnlySpan<float> from)
    {
        switch (_kind)
        {
            case AnimatedKind.Position: _node!.Position.FromArray(from); break;
            case AnimatedKind.Rotation: _node!.Rotation.Set(from[0], from[1], from[2], _node!.Rotation.Order); break;
            case AnimatedKind.Scale: _node!.Scale.FromArray(from); break;
            case AnimatedKind.Quaternion: _node!.Quaternion.FromArray(from); break;
            case AnimatedKind.Visible: _node!.Visible = from[0] != 0; break;
            case AnimatedKind.Opacity: _material!.Opacity = from[0]; break;
            case AnimatedKind.Color: MaterialColors.Color(_material!).FromArray(from); break;
            case AnimatedKind.Emissive: MaterialColors.Emissive(_material!).FromArray(from); break;
            case AnimatedKind.EmissiveIntensity: MaterialColors.SetEmissiveIntensity(_material!, from[0]); break;
            case AnimatedKind.Roughness: ((MeshStandardMaterial)_material!).Roughness = from[0]; break;
            case AnimatedKind.Metalness: ((MeshStandardMaterial)_material!).Metalness = from[0]; break;
            case AnimatedKind.LightColor: ((Light)_node!).Color.FromArray(from); break;
            case AnimatedKind.Intensity: ((Light)_node!).Intensity = from[0]; break;
        }
    }

    private static AnimatedKind? KindOf(Object3D node, Material? material, string name) => material == null
        ? name switch
        {
            "position" => AnimatedKind.Position,
            "rotation" => AnimatedKind.Rotation,
            "scale" => AnimatedKind.Scale,
            "quaternion" => AnimatedKind.Quaternion,
            "visible" => AnimatedKind.Visible,
            "name" => AnimatedKind.Name,
            "color" when node is Light => AnimatedKind.LightColor,
            "intensity" when node is Light => AnimatedKind.Intensity,
            _ => null
        }
        : name switch
        {
            "opacity" => AnimatedKind.Opacity,
            "color" when MaterialColors.HasColor(material) => AnimatedKind.Color,
            "emissive" when MaterialColors.HasEmissive(material) => AnimatedKind.Emissive,
            "emissiveIntensity" when MaterialColors.HasEmissive(material) => AnimatedKind.EmissiveIntensity,
            "roughness" when material is MeshStandardMaterial => AnimatedKind.Roughness,
            "metalness" when material is MeshStandardMaterial => AnimatedKind.Metalness,
            _ => null
        };
}

/// <summary>The colours that several material classes have without a common base.</summary>
internal static class MaterialColors
{
    internal static bool HasColor(Material m) => m is MeshBasicMaterial or MeshMatcapMaterial || HasEmissive(m);

    internal static bool HasEmissive(Material m) =>
        m is MeshStandardMaterial or MeshLambertMaterial or MeshPhongMaterial or MeshToonMaterial;

    internal static ref Color Color(Material material)
    {
        switch (material)
        {
            case MeshStandardMaterial m: return ref m.Color;
            case MeshLambertMaterial m: return ref m.Color;
            case MeshPhongMaterial m: return ref m.Color;
            case MeshToonMaterial m: return ref m.Color;
            case MeshMatcapMaterial m: return ref m.Color;
            default: return ref ((MeshBasicMaterial)material).Color;
        }
    }

    internal static ref Color Emissive(Material material)
    {
        switch (material)
        {
            case MeshStandardMaterial m: return ref m.Emissive;
            case MeshLambertMaterial m: return ref m.Emissive;
            case MeshPhongMaterial m: return ref m.Emissive;
            default: return ref ((MeshToonMaterial)material).Emissive;
        }
    }

    internal static float EmissiveIntensity(Material material) => material switch
    {
        MeshStandardMaterial m => m.EmissiveIntensity,
        MeshLambertMaterial m => m.EmissiveIntensity,
        MeshPhongMaterial m => m.EmissiveIntensity,
        _ => ((MeshToonMaterial)material).EmissiveIntensity
    };

    internal static void SetEmissiveIntensity(Material material, float value)
    {
        switch (material)
        {
            case MeshStandardMaterial m: m.EmissiveIntensity = value; break;
            case MeshLambertMaterial m: m.EmissiveIntensity = value; break;
            case MeshPhongMaterial m: m.EmissiveIntensity = value; break;
            default: ((MeshToonMaterial)material).EmissiveIntensity = value; break;
        }
    }
}

/// <summary>A property that a mixer drives, on one object or on all objects of a group.</summary>
internal sealed class PropertyMixer : IActiveListItem
{
    private readonly AnimatedProperty _single;
    private readonly AnimationObjectGroup? _group;
    private readonly GroupMembers? _members;
    private readonly TrackTarget _target;
    private readonly List<TextBlock>? _texts;
    private string _originalText = string.Empty;
    private string _lastText = string.Empty;

    private PropertyMixer(in TrackTarget target, AnimatedProperty single, AnimationObjectGroup? group)
    {
        _target = target;
        _single = single;
        _group = group;
        _members = group?.Find(target);
        if (target.IsText) _texts = [];
    }

    public int CacheIndex { get; set; } = -1;

    internal AnimatedProperty Single => _single;

    internal GroupTarget? GroupKey => _group == null ? null : new(_group, _target.Path, _target.Size, _target.IsText);

    /// <summary>Whether a value to go back to is known. A group without an object that has the property has none.</summary>
    internal bool HasOriginal { get; private set; }

    /// <summary>
    /// Whether the group got its first object with the property after the action started. The property starts now. Until then its
    /// objects stay open, also when the output changes.
    /// </summary>
    internal bool StartsLate => !HasOriginal && _members?.TryFirst(out _) == true;

    /// <summary>Whether a track matches nothing in a group that has objects.</summary>
    internal bool MatchesNothing => _group is { Count: > 0 } && !_members!.TryFirst(out _);

    internal int Offset { get; set; }

    internal int Size => _target.Size;

    internal uint Mix => _target.Mix;

    /// <summary>Whether the object may show something else than the last output, so that the next one is written in any case.</summary>
    internal bool Stale { get; private set; }

    /// <summary>Whether an action had influence on it in the last update.</summary>
    internal bool Driven { get; set; }

    /// <summary>Playing actions.</summary>
    internal int UseCount { get; set; }

    /// <summary>Known actions.</summary>
    internal int ReferenceCount { get; set; }

    internal static PropertyMixer Create(in AnimatedProperty single, in TrackTarget target) => new(target, single, null);

    internal static PropertyMixer Create(AnimationObjectGroup group, in TrackTarget target) => new(target, default, group);

    /// <summary>
    /// Adds the texts of a track, unless they are known, and returns the number of the first one. Give them back with
    /// <see cref="RemoveTexts"/>. The number 0 is the original text.
    /// </summary>
    internal uint AddTexts(string[]? texts)
    {
        if (texts == null) return 0;
        foreach (TextBlock block in _texts!)
        {
            if (!block.Texts.AsSpan().SequenceEqual(texts)) continue;
            block.Users++;
            return block.Start;
        }

        // The blocks are in the order of their numbers. The first gap that is wide enough is used again.
        uint start = 1;
        int at = 0;
        for (; at < _texts.Count && _texts[at].Start - start < (uint)texts.Length; at++) start = _texts[at].End;
        _texts.Insert(at, new TextBlock(texts, start));
        return start;
    }

    internal void RemoveTexts(uint start)
    {
        for (int i = 0; i < _texts?.Count; i++)
        {
            if (_texts[i].Start != start) continue;
            if (--_texts[i].Users == 0) _texts.RemoveAt(i);
            return;
        }
    }

    /// <summary>
    /// Whether an output is another one than the last. The numbers of texts do not tell that: one may mean another text now, and
    /// two may mean the same.
    /// </summary>
    internal bool Changes(ReadOnlySpan<float> values, bool changed)
    {
        if (!_target.IsText) return changed;
        string last = _lastText;
        _lastText = TextOf((uint)values[0]);
        return _lastText != last;
    }

    /// <summary>Has to happen for all properties that will be written, before the first of them is.</summary>
    internal void Prepare(bool onlyStale) => _members?.Settle(onlyStale);

    /// <summary>Forgets what does not have to be written again any more.</summary>
    internal void Refresh() => _members?.Refresh();

    /// <summary>Something else wrote <paramref name="other"/>.</summary>
    /// <param name="other">What it wrote.</param>
    /// <param name="stale">Whether the next output has to go over it, or it may stay until the output changes.</param>
    /// <returns>Whether that changed this property in any object.</returns>
    internal bool Mark(in AnimatedProperty other, bool stale)
    {
        if (_members == null)
        {
            if (!_single.Overlaps(other)) return false;
            Stale = stale;
            return true;
        }

        bool any = false;
        foreach (ref GroupMember member in _members.All)
        {
            // A new object stays open. A plain change of it only takes back what was asked for, even if it has another material now.
            AnimatedProperty property = member.Property;
            bool known = member.Settled || (stale ? _members.TryFind(member, out property) : member.Stale);
            if (!known || !property.Overlaps(other)) continue;
            member.Mark(property, stale);
            any = true;
        }

        Stale |= any && stale;
        return any;
    }

    /// <summary>All objects show the output, or it does not matter any more.</summary>
    internal void Settle()
    {
        Stale = false;
        if (_members == null) return;
        foreach (ref GroupMember member in _members.All) member.Mark(default, false);
    }

    /// <summary>Reads the value to go back to when an action starts. That is the first use of all objects.</summary>
    internal void Read(Span<float> target)
    {
        HasOriginal = _members == null;
        if (HasOriginal)
        {
            Read(_single, target);
            return;
        }

        target.Clear();
        if (Mix == ThreeAnimation.MixQuaternion) target[3] = 1;
        _members!.Settle();
        _members.KeepsNodes = HasOriginal = _members.TryFirst(out AnimatedProperty first);
        if (HasOriginal) Read(first, target);
    }

    /// <summary>Nothing plays any more. What the last output was does not matter, and its texts may go.</summary>
    internal void Rest()
    {
        Settle();
        Driven = false;
        _originalText = _lastText = string.Empty;
    }

    /// <summary>Writes the output into all objects, or only into the stale ones.</summary>
    internal void Write(ReadOnlySpan<float> values, bool onlyStale = false)
    {
        if (_members == null)
        {
            Write(_single, values);
        }
        else
        {
            Prepare(onlyStale);
            foreach (ref GroupMember member in _members.All)
                if (member.Stale || !onlyStale) Write(member.Property, values);
        }

        Settle();
    }

    private void Read(in AnimatedProperty property, Span<float> target)
    {
        if (!property.IsText)
        {
            property.Read(target);
            return;
        }

        _originalText = _lastText = property.ReadText();
        target[0] = 0;
    }

    private void Write(in AnimatedProperty property, ReadOnlySpan<float> values)
    {
        if (property.IsText) property.WriteText(TextOf((uint)values[0]));
        else property.Write(values);
    }

    private string TextOf(uint number)
    {
        foreach (TextBlock block in _texts!)
            if (number >= block.Start && number < block.End) return block.Texts[number - block.Start];
        return _originalText;
    }

    private sealed class TextBlock(string[] texts, uint start)
    {
        internal string[] Texts { get; } = texts;

        internal uint Start { get; } = start;

        internal uint End => Start + (uint)Texts.Length;

        /// <summary>Known actions with these texts.</summary>
        internal int Users { get; set; } = 1;
    }
}

/// <summary>What the tracks have in common that share a property of a group. The mix may differ; then only the first one plays.</summary>
internal readonly record struct GroupTarget(AnimationObjectGroup Group, string Path, int Size, bool IsText);
