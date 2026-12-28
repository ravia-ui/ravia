// Ported from three.js r186 (src/animation/AnimationMixer.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape: clocks, loops, fades and warps run here; one native call per update samples all tracks and blends them.
// Differences: events are raised after the values are written; smooth tracks always use the current endings of their action,
// where r186 keeps those of the moment the key interval was entered; a clip of length 0 raises no loop events;
// a warp needs a time scale other than 0, where r186 gets a time that is not a number.

namespace Ravia.Three;

/// <summary>
/// Plays animations on the descendants of an object (three.js <c>AnimationMixer</c>). Inside a canvas, hand it to
/// <c>ThreeState.AddMixer</c>; otherwise call <see cref="Update"/> in every frame. Not thread-safe.
/// </summary>
public sealed partial class AnimationMixer
{
    private readonly object _root;
    private readonly ActiveList<AnimationAction> _actions = new();
    private readonly ActiveList<PropertyMixer> _properties = new();
    private readonly List<AnimationEvent> _events = [];
    private bool _raising;

    /// <summary>Creates a mixer for an object and everything below it.</summary>
    public AnimationMixer(Object3D root)
    {
        ArgumentNullException.ThrowIfNull(root);
        _root = root;
    }

    /// <summary>Creates a mixer that drives several objects in the same way.</summary>
    public AnimationMixer(AnimationObjectGroup root)
    {
        ArgumentNullException.ThrowIfNull(root);
        _root = root;
    }

    /// <summary>Raised when an action has played all its rounds.</summary>
    public event Action<AnimationEvent>? Finished;

    /// <summary>Raised when an action starts another round.</summary>
    public event Action<AnimationEvent>? Looped;

    /// <summary>The animated object, or null for an <see cref="AnimationObjectGroup"/>.</summary>
    public Object3D? Root => _root as Object3D;

    /// <summary>Mixer time in seconds.</summary>
    public double Time { get; private set; }

    /// <summary>Speed of all actions.</summary>
    public double TimeScale
    {
        get;
        set
        {
            field = value;
            Wake();
        }
    } = 1;

    /// <summary>
    /// Paths of tracks that match nothing below the root, or a property that another clip already drives with another type of
    /// track. They are skipped. Targets are looked up when an action first plays; <see cref="UncacheClip"/> forgets the paths of a
    /// clip.
    /// </summary>
    public IReadOnlyList<string> UnresolvedTracks => _unresolved;

    /// <summary>The canvas that advances this mixer.</summary>
    internal Components.ThreeState? Canvas
    {
        get;
        set
        {
            // Only a mixer in a canvas needs to hear of changes. A group must not keep the others alive.
            if (_root is AnimationObjectGroup group)
            {
                group.Changed -= Wake;
                if (value != null) group.Changed += Wake;
            }

            field = value;
        }
    }

    /// <summary>Whether the last frame left nothing to do. The time since then does not count.</summary>
    internal bool Rested { get; set; } = true;

    internal bool WantsFrames
    {
        get
        {
            if (TimeScale == 0) return false;
            for (int i = 0; i < _actions.Active; i++)
                if (_actions[i].WantsFrames) return true;
            return false;
        }
    }

    internal (int Actions, int ActiveActions, int Properties, int ActiveProperties) Counts =>
        (_actions.Count, _actions.Active, _properties.Count, _properties.Active);

    /// <summary>
    /// The action that plays a clip, created on first use. The same clip, root and blend mode always give the same action.
    /// </summary>
    /// <param name="clip">The clip.</param>
    /// <param name="root">Another root than the mixer's.</param>
    /// <param name="blendMode">Another mode than the clip's.</param>
    public AnimationAction ClipAction(AnimationClip clip, Object3D? root = null, AnimationBlendMode? blendMode = null)
    {
        ArgumentNullException.ThrowIfNull(clip);
        object key = root ?? _root;
        AnimationBlendMode mode = blendMode ?? clip.BlendMode;
        for (int i = 0; i < _actions.Count; i++)
        {
            AnimationAction known = _actions[i];
            if (known.Clip == clip && known.RootKey == key && known.BlendMode == mode) return known;
        }

        var action = new AnimationAction(this, clip, key, mode);
        Remember(action);
        return action;
    }

    /// <summary>The action of a clip if there is one already; with several blend modes, the newest.</summary>
    public AnimationAction? ExistingAction(AnimationClip clip, Object3D? root = null)
    {
        object key = root ?? _root;
        AnimationAction? newest = null;
        for (int i = 0; i < _actions.Count; i++)
            if (_actions[i].Clip == clip && _actions[i].RootKey == key && !(newest?.Order > _actions[i].Order)) newest = _actions[i];
        return newest;
    }

    /// <summary>Stops all actions.</summary>
    public AnimationMixer StopAllAction()
    {
        for (int i = _actions.Active - 1; i >= 0; i--) _actions[i].Stop();
        return this;
    }

    /// <summary>Moves on by this many seconds and writes the new values.</summary>
    public AnimationMixer Update(double deltaTime)
    {
        if (!double.IsFinite(deltaTime)) throw new ArgumentOutOfRangeException(nameof(deltaTime));
        deltaTime = AnimationAction.Finite(deltaTime * AnimationAction.Finite(TimeScale));
        Time = AnimationAction.Finite(Time + deltaTime);
        Evaluate(deltaTime);
        RaiseEvents();
        return this;
    }

    /// <summary>Goes to a moment of the mixer's time, with every action starting at 0.</summary>
    public AnimationMixer SetTime(double time)
    {
        Time = 0;
        for (int i = 0; i < _actions.Count; i++) _actions[i].Time = 0;
        Wake();
        return Update(time);
    }

    /// <summary>Forgets a clip and stops its actions.</summary>
    public void UncacheClip(AnimationClip clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        Forget(clip, null);
    }

    /// <summary>Forgets everything about a root and stops its actions.</summary>
    public void UncacheRoot(Object3D root)
    {
        ArgumentNullException.ThrowIfNull(root);
        Forget(null, root);
    }

    /// <summary>Forgets the actions of a clip on a root and stops them.</summary>
    public void UncacheAction(AnimationClip clip, Object3D? root = null)
    {
        ArgumentNullException.ThrowIfNull(clip);
        Forget(clip, root ?? _root);
    }

    internal bool IsActive(AnimationAction action) => _actions.IsActive(action);

    internal void Wake()
    {
        if (!_advancing) Canvas?.Invalidate();
    }

    internal void Report(in AnimationEvent e)
    {
        if (e.LoopDelta == 0 ? Finished != null : Looped != null) _events.Add(e);
    }

    private void RaiseEvents()
    {
        // A handler may call Update itself; the outer loop then raises those events too.
        if (_raising || _events.Count == 0) return;
        _raising = true;
        try
        {
            for (int i = 0; i < _events.Count; i++)
            {
                AnimationEvent e = _events[i];
                (e.LoopDelta == 0 ? Finished : Looped)?.Invoke(e);
            }
        }
        finally
        {
            _events.Clear();
            _raising = false;
        }
    }

    private void Forget(AnimationClip? clip, object? root)
    {
        // Oldest first, as in r186: removing swaps items, and their order decides how rotations blend.
        while (true)
        {
            AnimationAction? oldest = null;
            for (int i = 0; i < _actions.Count; i++)
            {
                AnimationAction action = _actions[i];
                if ((clip == null || action.Clip == clip) && (root == null || action.RootKey == root) && !(oldest?.Order < action.Order)) oldest = action;
            }

            if (oldest == null) break;
            Deactivate(oldest);
            Unbind(oldest);
        }

        Wake();
    }
}
