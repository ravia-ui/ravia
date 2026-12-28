// Ported from three.js r186 (src/animation/AnimationAction.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.

namespace Ravia.Three;

/// <summary>
/// Plays one clip on one root (three.js <c>AnimationAction</c>). Get it from <see cref="AnimationMixer.ClipAction"/>. Several
/// actions may play at once; their weights decide how they are mixed.
/// </summary>
public sealed partial class AnimationAction : IActiveListItem
{
    internal AnimationAction(AnimationMixer mixer, AnimationClip clip, object root, AnimationBlendMode blendMode)
    {
        Mixer = mixer;
        Clip = clip;
        RootKey = root;
        BlendMode = blendMode;
    }

    /// <summary>The mixer that plays this action.</summary>
    public AnimationMixer Mixer { get; }

    /// <summary>The clip.</summary>
    public AnimationClip Clip { get; }

    /// <summary>The object whose descendants are animated, or null for an <see cref="AnimationObjectGroup"/>.</summary>
    public Object3D? Root => RootKey as Object3D;

    /// <summary>How this action is combined with the others.</summary>
    public AnimationBlendMode BlendMode { get; set => Set(ref field, value); }

    internal object RootKey { get; }

    /// <summary>One entry per track; null where nothing matches the track's path.</summary>
    internal PropertyMixer?[] Properties { get; set; } = [];

    /// <summary>Where the texts of a string track start in the list of its property.</summary>
    internal uint[] TextStarts { get; set; } = [];

    /// <summary>Paths of the tracks that do not play.</summary>
    internal List<string>? Unresolved { get; set; }

    /// <summary>The native keys, from the first play on.</summary>
    internal ClipData? Data { get; set; }

    /// <summary>Goes up with every action of the mixer.</summary>
    internal int Order { get; set; }

    /// <summary>Position in the mixer's list, or -1 when the mixer does not know the action.</summary>
    internal int CacheIndex { get; private set; } = -1;

    int IActiveListItem.CacheIndex { get => CacheIndex; set => CacheIndex = value; }

    /// <summary>What happens at the end of the clip (default <see cref="AnimationLoop.Repeat"/>).</summary>
    public AnimationLoop Loop { get; set => Set(ref field, value); } = AnimationLoop.Repeat;

    /// <summary>How often the clip plays when it loops (default without end).</summary>
    public double Repetitions { get; set => Set(ref field, value); } = double.PositiveInfinity;

    /// <summary>Time in the clip, in seconds.</summary>
    public double Time { get; set => Set(ref field, value); }

    /// <summary>Speed: 1 is normal, 0 stands still, negative plays backwards.</summary>
    public double TimeScale { get; set => Set(ref field, value); } = 1;

    /// <summary>Influence, usually from 0 to 1.</summary>
    public double Weight { get; set => Set(ref field, value); } = 1;

    /// <summary>Whether time stands still. The action keeps its influence.</summary>
    public bool Paused { get; set => Set(ref field, value); }

    /// <summary>Whether the action has any influence. A finished one turns this off, unless <see cref="ClampWhenFinished"/> is set.</summary>
    public bool Enabled { get; set => Set(ref field, value); } = true;

    /// <summary>Whether a finished action stays at its last frame.</summary>
    public bool ClampWhenFinished { get; set => Set(ref field, value); }

    /// <summary>Whether smooth tracks start flat.</summary>
    public bool ZeroSlopeAtStart { get; set => Set(ref field, value); } = true;

    /// <summary>Whether smooth tracks end flat.</summary>
    public bool ZeroSlopeAtEnd { get; set => Set(ref field, value); } = true;

    /// <summary>Starts the action, or lets it go on. It becomes visible with the next update.</summary>
    public AnimationAction Play()
    {
        Mixer.Activate(this);
        return Changed();
    }

    /// <summary>Ends the action at once and resets it. Properties that no other action drives get their original values back.</summary>
    public AnimationAction Stop()
    {
        Mixer.Deactivate(this);
        return Reset();
    }

    /// <summary>Back to the start: time 0, enabled, not paused, no fades, warps or delayed start.</summary>
    public AnimationAction Reset()
    {
        Paused = false;
        Enabled = true;
        Time = 0;
        _loopCount = -1;
        _startTime = null;
        return StopFading().StopWarping();
    }

    /// <summary>Whether time passes in this action now.</summary>
    public bool IsRunning() => Enabled && !Paused && TimeScale != 0 && _startTime == null && IsScheduled();

    /// <summary>Whether the mixer runs this action, even if it is paused or waits for its start.</summary>
    public bool IsScheduled() => Mixer.IsActive(this);

    /// <summary>Starts at a moment of the mixer's time; call <see cref="Play"/> as well.</summary>
    public AnimationAction StartAt(double time)
    {
        if (!double.IsFinite(time)) throw new ArgumentOutOfRangeException(nameof(time));
        _startTime = time;
        return Changed();
    }

    /// <summary>Sets <see cref="Loop"/> and <see cref="Repetitions"/>.</summary>
    public AnimationAction SetLoop(AnimationLoop loop, double repetitions = double.PositiveInfinity)
    {
        Loop = loop;
        Repetitions = repetitions;
        return this;
    }

    /// <summary>Sets the weight and ends a fade.</summary>
    public AnimationAction SetEffectiveWeight(double weight)
    {
        Weight = weight;
        _effectiveWeight = Enabled ? weight : 0;
        return StopFading();
    }

    /// <summary>The weight including fades, as of the last update.</summary>
    public double GetEffectiveWeight() => _effectiveWeight;

    /// <summary>Raises the influence from 0 within this many seconds.</summary>
    public AnimationAction FadeIn(double duration) => Fade(duration, 0, 1);

    /// <summary>Lowers the influence to 0 within this many seconds, then turns the action off.</summary>
    public AnimationAction FadeOut(double duration) => Fade(duration, 1, 0);

    /// <summary>
    /// Fades this action in while <paramref name="fadeOutAction"/> fades out. With <paramref name="warp"/>, both change speed so
    /// that their steps match. Both have to play.
    /// </summary>
    public AnimationAction CrossFadeFrom(AnimationAction fadeOutAction, double duration, bool warp = false)
    {
        ArgumentNullException.ThrowIfNull(fadeOutAction);
        double from = fadeOutAction.Clip.Duration, to = Clip.Duration;
        warp &= from > 0 && to > 0;

        // Before anything changes, so that no half of it stays.
        fadeOutAction.CheckRamp(duration);
        CheckRamp(duration);
        if (warp)
        {
            fadeOutAction.CheckWarp(1, from / to);
            CheckWarp(to / from, 1);
        }

        fadeOutAction.FadeOut(duration);
        FadeIn(duration);
        if (!warp) return this;
        fadeOutAction._restoreTimeScale = fadeOutAction.TimeScale;
        _restoreTimeScale = TimeScale;
        fadeOutAction.Warp(1, from / to, duration);
        return Warp(to / from, 1, duration);
    }

    /// <summary>The same as <see cref="CrossFadeFrom"/> in the other direction.</summary>
    public AnimationAction CrossFadeTo(AnimationAction fadeInAction, double duration, bool warp = false)
    {
        ArgumentNullException.ThrowIfNull(fadeInAction);
        return fadeInAction.CrossFadeFrom(this, duration, warp);
    }

    /// <summary>Ends a fade; the weight is <see cref="Weight"/> again.</summary>
    public AnimationAction StopFading()
    {
        _fade = default;
        return Changed();
    }

    /// <summary>Sets the speed and ends a warp.</summary>
    public AnimationAction SetEffectiveTimeScale(double timeScale)
    {
        TimeScale = timeScale;
        _effectiveTimeScale = Paused ? 0 : timeScale;
        return StopWarping();
    }

    /// <summary>The speed including warps, as of the last update.</summary>
    public double GetEffectiveTimeScale() => _effectiveTimeScale;

    /// <summary>Sets the speed so that one round takes this many seconds.</summary>
    public AnimationAction SetDuration(double duration)
    {
        if (duration == 0 || double.IsNaN(duration)) throw new ArgumentOutOfRangeException(nameof(duration));
        TimeScale = Clip.Duration / duration;
        return StopWarping();
    }

    /// <summary>Takes over time and speed of another action.</summary>
    public AnimationAction SyncWith(AnimationAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Time = action.Time;
        TimeScale = action.TimeScale;
        return StopWarping();
    }

    /// <summary>Slows down to a stop within this many seconds, then pauses.</summary>
    public AnimationAction Halt(double duration) => Warp(_effectiveTimeScale, 0, duration);

    /// <summary>Changes the speed gradually. The speeds have to be finite, also relative to <see cref="TimeScale"/>. Does nothing while <see cref="TimeScale"/> is 0, because it is a factor of that.</summary>
    public AnimationAction Warp(double startTimeScale, double endTimeScale, double duration)
    {
        CheckRamp(duration);
        CheckWarp(startTimeScale, endTimeScale);
        if (TimeScale == 0) return StopWarping();
        _warp = new Ramp(Mixer.Time, duration, startTimeScale / TimeScale, endTimeScale / TimeScale);
        return Changed();
    }

    /// <summary>Ends a warp; the speed is <see cref="TimeScale"/> again.</summary>
    public AnimationAction StopWarping()
    {
        _warp = default;
        _restoreTimeScale = null;
        return Changed();
    }

    private AnimationAction Fade(double duration, double from, double to)
    {
        CheckRamp(duration);
        _fade = new Ramp(Mixer.Time, duration, from, to);
        return Changed();
    }

    /// <summary>A fade or a warp that never ends would ask for frames forever, and one without a start has no middle. Both have single precision.</summary>
    private void CheckRamp(double duration)
    {
        if (!float.IsFinite((float)Mixer.Time) || !float.IsFinite((float)(Mixer.Time + duration))) throw new ArgumentOutOfRangeException(nameof(duration));
    }

    /// <summary>The factors have single precision. An infinite one, or speed, would turn the time into NaN for good.</summary>
    private void CheckWarp(double startTimeScale, double endTimeScale)
    {
        double by = TimeScale == 0 ? 1 : TimeScale;
        if (!double.IsFinite((float)(startTimeScale / by) * by)) throw new ArgumentOutOfRangeException(nameof(startTimeScale));
        if (!double.IsFinite((float)(endTimeScale / by) * by)) throw new ArgumentOutOfRangeException(nameof(endTimeScale));
    }

    private AnimationAction Changed()
    {
        Mixer.Wake();
        return this;
    }

    private void Set<T>(ref T field, T value)
    {
        field = value;
        Mixer.Wake();
    }
}
