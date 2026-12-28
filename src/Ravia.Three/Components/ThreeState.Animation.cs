using System.Diagnostics;

namespace Ravia.Three.Components;

public sealed partial class ThreeState
{
    private readonly List<AnimationMixer?> _mixers = [];
    private MotionChannels? _motion;
    private bool _stepping;

    /// <summary>Number of mixers (tests).</summary>
    internal int MixerCount => _mixers.Count;

    /// <summary>Number of properties on their way to a new value (tests).</summary>
    internal int MovingCount => _motion?.Count ?? 0;

    /// <summary>
    /// Lets the canvas advance a mixer in every frame, after the camera controls and before <c>OnFrame</c>. The canvas draws
    /// while one of its actions moves and rests otherwise. The time of a rest does not count: an action that plays again goes on
    /// where it was. Take the mixer away with <see cref="RemoveMixer"/> when its objects go.
    /// </summary>
    /// <exception cref="InvalidOperationException">The mixer belongs to another canvas.</exception>
    public void AddMixer(AnimationMixer mixer)
    {
        ArgumentNullException.ThrowIfNull(mixer);
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (mixer.Canvas == this) return;
        if (mixer.Canvas != null) throw new InvalidOperationException("The mixer belongs to another canvas.");
        mixer.Canvas = this;
        mixer.Rested = true;
        _mixers.Add(mixer);
        Invalidate();
    }

    /// <summary>Stops advancing a mixer. The objects stay as they are. False when the canvas does not have it.</summary>
    public bool RemoveMixer(AnimationMixer mixer)
    {
        ArgumentNullException.ThrowIfNull(mixer);
        int index = _mixers.IndexOf(mixer);
        if (index < 0) return false;
        mixer.Canvas = null;
        // The loop below goes through the list right now if an event of a mixer led here.
        if (_stepping) _mixers[index] = null;
        else _mixers.RemoveAt(index);
        return true;
    }

    /// <summary>Shows a new parameter value: at once, or on the way that <paramref name="motion"/> describes.</summary>
    internal static void Place(ThreeState? state, in AnimatedProperty property, ReadOnlySpan<float> value, in Motion3D motion, bool atOnce)
    {
        if (state is { IsDisposed: false })
        {
            bool glides = !atOnce && motion.IsSet;
            if (glides && !state.PrefersReducedMotion && (state._motion ??= new MotionChannels(state)).Move(property, value, motion)) return;
            // A jump is a motion too, only without a way. A plain change is none: as in three.js, it stays until a clip has a new value.
            state._motion?.Stop(property);
            state.HandBack(property, glides);
        }

        property.Write(value);
    }

    /// <summary>Ends all motion of an object or a material that goes away.</summary>
    internal void StopMotion(object owner) => _motion?.Stop(owner);

    /// <summary>Ends the motion of a property that gets another value right after this.</summary>
    internal void StopMotion(in AnimatedProperty property) => _motion?.Stop(property);

    private bool PrefersReducedMotion => Host?.AccessibilityPreferences.PrefersReducedMotion == true;

    private void StepAnimations(double delta)
    {
        _stepping = true;
        // A mixer that is added by an event waits for the next frame.
        int count = _mixers.Count;
        for (int i = 0; i < count && i < _mixers.Count; i++)
        {
            if (_mixers[i] is not { } mixer) continue;
            try
            {
                mixer.Update(mixer.Rested ? 0 : delta);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"THREE.AnimationMixer: an update or an event handler threw; the canvas gave the mixer back: {ex}");
                RemoveMixer(mixer);
                continue;
            }

            // An event handler may have handed the mixer to another canvas.
            if (mixer.Canvas != this) continue;
            mixer.Rested = !mixer.WantsFrames;
            if (!mixer.Rested) Invalidate();
        }

        _stepping = false;
        for (int i = _mixers.Count - 1; i >= 0; i--)
            if (_mixers[i] == null) _mixers.RemoveAt(i);
        if (_motion?.Step((float)delta, PrefersReducedMotion) == true) Invalidate();
    }

    /// <summary>Lets the clips have a property again that has stopped moving, or takes that back because of a plain change.</summary>
    internal void HandBack(in AnimatedProperty property, bool back = true)
    {
        bool any = false;
        foreach (AnimationMixer? mixer in _mixers) any |= mixer?.TakeOver(property, back) == true;
        if (any && back) Invalidate();
    }

    private void EndAnimations()
    {
        foreach (AnimationMixer? mixer in _mixers)
            if (mixer != null) mixer.Canvas = null;
        _mixers.Clear();
        _motion = null;
    }
}
