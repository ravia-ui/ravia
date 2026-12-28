// Ported from three.js r186 (src/animation/AnimationMixer.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

using System.Diagnostics;
using Ravia.Three.Interop;

namespace Ravia.Three;

public sealed partial class AnimationMixer
{
    private readonly Dictionary<AnimatedProperty, PropertyMixer> _byTarget = [];
    private readonly Dictionary<GroupTarget, PropertyMixer> _byGroup = [];
    private readonly Dictionary<int, Stack<int>> _gaps = [];
    private readonly List<string> _unresolved = [];
    private ThreeAnimTrack[] _tracks = [];
    private ThreeAnimAction[] _playing = [];
    private ThreeAnimBinding[] _records = [];
    private float[] _original = [];
    private float[] _output = [];
    private double[] _work = [];
    private uint[] _cursors = [];
    private int _floats;
    private int _lastOrder;
    private bool _advancing;

    internal void Activate(AnimationAction action)
    {
        if (IsActive(action)) return;
        if (action.CacheIndex < 0) Remember(action);
        // Only now, so that objects and materials may still change between ClipAction and Play.
        if (action.Data == null) Bind(action);
        foreach (PropertyMixer? property in action.Properties)
        {
            if (property == null || property.UseCount++ > 0) continue;
            _properties.Lend(property);
            SaveOriginal(property);
        }

        _actions.Lend(action);
    }

    internal void Deactivate(AnimationAction action)
    {
        if (!IsActive(action)) return;
        foreach (PropertyMixer? property in action.Properties)
        {
            if (property == null || --property.UseCount > 0) continue;
            if (property.HasOriginal) property.Write(_original.AsSpan(property.Offset, property.Size));
            property.Rest();
            _properties.TakeBack(property);
        }

        _actions.TakeBack(action);
    }

    private void SaveOriginal(PropertyMixer property)
    {
        Span<float> original = _original.AsSpan(property.Offset, property.Size);
        property.Read(original);
        original.CopyTo(_output.AsSpan(property.Offset));
    }

    /// <summary>
    /// Something else changed this property and is done. With <paramref name="back"/>, the clips that drive it write their value
    /// again, even if it is still the same. Otherwise the change stays until they have a new value, whatever was asked for before.
    /// True if one of them drives it now.
    /// </summary>
    internal bool TakeOver(in AnimatedProperty target, bool back)
    {
        bool any = false;
        for (int i = 0; i < _properties.Active; i++)
        {
            if (_properties[i].Mark(target, back)) any |= _properties[i].Driven;
        }

        return any;
    }

    private void Remember(AnimationAction action)
    {
        action.Order = _lastOrder++;
        _actions.Add(action);
    }

    /// <summary>The property of a track, shared by all tracks that mean the same one; null when nothing matches.</summary>
    private PropertyMixer? Find(object root, KeyframeTrack track)
    {
        PropertyMixer? property;
        TrackTarget target = track.Target;
        if (root is AnimationObjectGroup group)
        {
            var key = new GroupTarget(group, target.Path, target.Size, target.IsText);
            if (_byGroup.TryGetValue(key, out property)) return property;
            property = PropertyMixer.Create(group, target);
            _byGroup.Add(key, property);
        }
        else
        {
            if (!AnimatedProperty.TryFind((Object3D)root, target, out AnimatedProperty single)) return null;
            if (_byTarget.TryGetValue(single, out property)) return property;
            property = PropertyMixer.Create(single, target);
            _byTarget.Add(single, property);
        }

        property.Offset = Reserve(property.Size);
        _properties.Add(property);
        return property;
    }

    /// <summary>Finds the properties of all tracks and gets the keys into native memory.</summary>
    private void Bind(AnimationAction action)
    {
        KeyframeTrack[] tracks = action.Clip.TrackArray;
        // First, because it needs the most memory: when it fails, nothing has changed yet.
        ClipData data = action.Clip.Rent();
        action.Properties = new PropertyMixer?[tracks.Length];
        action.TextStarts = new uint[tracks.Length];
        action.Data = data;
        for (int i = 0; i < tracks.Length; i++)
        {
            KeyframeTrack track = tracks[i];
            PropertyMixer? property = Find(action.RootKey, track);
            if (property?.MatchesNothing != false) Miss(action, track.Name, "matches nothing");
            if (property == null) continue;
            if (property.Mix != track.Mix)
            {
                Miss(action, track.Name, "has another type than an earlier one with this name");
                continue;
            }

            action.TextStarts[i] = property.AddTexts(track.Texts);
            property.ReferenceCount++;
            action.Properties[i] = property;
        }
    }

    private void Miss(AnimationAction action, string path, string why)
    {
        (action.Unresolved ??= []).Add(path);
        if (_unresolved.Contains(path)) return;
        _unresolved.Add(path);
        Debug.WriteLine($"THREE.AnimationMixer: the track {path} {why}.");
    }

    private void Unbind(AnimationAction action)
    {
        _actions.Remove(action);
        if (action.Data == null) return;
        for (int i = 0; i < action.Properties.Length; i++)
        {
            if (action.Properties[i] is not { } property) continue;
            property.RemoveTexts(action.TextStarts[i]);
            if (--property.ReferenceCount > 0) continue;
            _properties.Remove(property);
            if (property.GroupKey is { } key) _byGroup.Remove(key);
            else _byTarget.Remove(property.Single);
            if (!_gaps.TryGetValue(property.Size, out Stack<int>? gaps)) _gaps.Add(property.Size, gaps = new());
            gaps.Push(property.Offset);
        }

        action.Properties = [];
        action.Clip.Return(action.Data);
        action.Data = null;
        if (action.Unresolved == null) return;

        // Only what the other actions miss stays in the list.
        action.Unresolved = null;
        _unresolved.Clear();
        for (int i = 0; i < _actions.Count; i++)
        {
            if (_actions[i].Unresolved is not { } missing) continue;
            foreach (string path in missing)
                if (!_unresolved.Contains(path)) _unresolved.Add(path);
        }
    }

    private int Reserve(int size)
    {
        if (_gaps.TryGetValue(size, out Stack<int>? gaps) && gaps.TryPop(out int offset)) return offset;
        offset = _floats;
        _floats += size;
        if (_floats > _original.Length)
        {
            int length = Math.Max(_floats, _original.Length * 2);
            Array.Resize(ref _original, length);
            Array.Resize(ref _output, length);
            _work = new double[length * 3];
        }

        return offset;
    }

    private void Evaluate(double delta)
    {
        int direction = Math.Sign(delta), actions = 0, tracks = 0, properties = _properties.Active;
        if (_playing.Length < _actions.Active) _playing = new ThreeAnimAction[Math.Max(4, _actions.Count)];
        if (_records.Length < properties) _records = new ThreeAnimBinding[_properties.Count];
        for (int i = 0; i < properties; i++)
        {
            PropertyMixer property = _properties[i];
            if (property.StartsLate) SaveOriginal(property);
            _records[i] = new() { Offset = (uint)property.Offset, Size = (uint)property.Size, Mix = property.Mix };
        }

        for (int i = 0; i < _actions.Active; i++)
        {
            AnimationAction action = _actions[i];
            // The action changes its own time; that is no reason for another frame.
            _advancing = true;
            bool plays = action.Advance(Time, delta, direction);
            _advancing = false;
            if (!plays) continue;
            if (!action.Data!.IsCurrent)
            {
                ClipData old = action.Data;
                action.Data = action.Clip.Rent();
                action.Clip.Return(old);
            }

            _playing[actions] = new()
            {
                Time = action.ClipTime,
                Weight = action.GetEffectiveWeight(),
                Additive = action.BlendMode == AnimationBlendMode.Additive ? 1u : 0,
                EndingStart = action.Endings.Start,
                EndingEnd = action.Endings.End
            };
            for (int j = 0; j < action.Properties.Length; j++)
            {
                if (action.Properties[j] is not { } property) continue;
                if (tracks == _tracks.Length) Array.Resize(ref _tracks, Math.Max(16, tracks * 2));
                ref ThreeAnimTrack record = ref _tracks[tracks++];
                action.Data.Describe(j, ref record);
                record.Action = (uint)actions;
                record.Binding = (uint)property.CacheIndex;
                record.Base = action.TextStarts[j];
            }

            actions++;
        }

        if (properties == 0) return;
        Call(tracks, actions, properties);
        for (int i = 0; i < properties; i++)
        {
            PropertyMixer property = _properties[i];
            property.Driven = _records[i].Weight > 0 || _records[i].Additive > 0;
            _records[i].Changed = property.Changes(_output.AsSpan(property.Offset, property.Size), _records[i].Changed != 0) ? 1u : 0;
            if (Writes(i)) property.Prepare(onlyStale: _records[i].Changed == 0);
            else if (property.Stale) property.Refresh();
        }

        // Only now, because a clip may change a name by which another track finds its object.
        for (int i = 0; i < properties; i++)
        {
            PropertyMixer property = _properties[i];
            if (Writes(i)) property.Write(_output.AsSpan(property.Offset, property.Size), onlyStale: _records[i].Changed == 0);
        }

        bool Writes(int i) => _properties[i].HasOriginal && (_records[i].Changed != 0 || (_properties[i].Stale && _properties[i].Driven));
    }

    private unsafe void Call(int tracks, int actions, int properties)
    {
        // The last key per place in the table. It is only a hint, so it does not matter when another track takes the place.
        if (_cursors.Length < tracks) _cursors = new uint[_tracks.Length];
        fixed (ThreeAnimTrack* trackTable = _tracks)
        fixed (ThreeAnimAction* actionTable = _playing)
        fixed (ThreeAnimBinding* bindingTable = _records)
        fixed (float* original = _original, output = _output)
        fixed (double* work = _work)
        fixed (uint* cursors = _cursors)
        {
            for (int i = 0; i < tracks; i++) trackTable[i].Cursor = (ulong)(cursors + i);
            var frame = new ThreeAnimFrame
            {
                Tracks = (ulong)trackTable,
                Actions = (ulong)actionTable,
                Bindings = (ulong)bindingTable,
                Original = (ulong)original,
                Output = (ulong)output,
                Work = (ulong)work,
                TrackCount = (uint)tracks,
                ActionCount = (uint)actions,
                BindingCount = (uint)properties,
                Floats = (uint)_floats
            };
            ThreeNative.Evaluate(ref frame);
        }

        // The actions hold the native keys.
        GC.KeepAlive(this);
    }
}
