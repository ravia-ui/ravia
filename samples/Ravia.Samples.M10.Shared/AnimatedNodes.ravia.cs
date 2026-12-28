using Ravia.Three;
using Ravia.Three.Components;
using Group = Ravia.Three.Components.Group;

namespace Ravia.Samples.M10.Shared;

/// <summary>Keyframe clips on named objects and parameters that glide (route 35).</summary>
public partial class AnimatedNodes
{
    private const float CrossFade = .5f;

    private Group? _robot;
    private AnimationMixer? _mixer;
    private AnimationAction? _wave;
    private AnimationAction? _scan;
    private AnimationAction? _bow;
    private AnimationAction? _current;
    private bool _paused;
    private int _stop;
    private Vector3 _place = (1.6f, .4f, 0);
    private Vector3 _size = (1, 1, 1);
    private Color _tint = "tomato";
    private string _status = "Waving";

    /// <summary>The canvas, for observing the scene (tests).</summary>
    public ThreeCanvas? Canvas { get; private set; }

    private void Created(ThreeState state)
    {
        float[] thirds = [0, .5f, 1.5f, 2];
        var wave = new AnimationClip("Wave",
        [
            new QuaternionKeyframeTrack("Shoulder.quaternion", [0, 1, 2], Turns((0, 0, .15f), (0, 0, -.15f), (0, 0, .15f))),
            new QuaternionKeyframeTrack("Elbow.quaternion", thirds, Turns((0, 0, 0), (0, 0, .7f), (0, 0, -.7f), (0, 0, 0))),
            new ColorKeyframeTrack("Hand.material.color", [0, 1, 2], [0, .5f, .5f, 1, .8f, .1f, 0, .5f, .5f])
        ]);
        var scan = new AnimationClip("Scan",
        [
            new QuaternionKeyframeTrack("Shoulder.quaternion", [0, 1, 3, 4], Turns((0, 0, 0), (0, 1.2f, 0), (0, -1.2f, 0), (0, 0, 0))),
            new QuaternionKeyframeTrack("Elbow.quaternion", [0, 4], Turns((1.1f, 0, 0), (1.1f, 0, 0))),
            new VectorKeyframeTrack("Hand.scale", [0, 1, 2, 3, 4], [1, 1, 1, 1.3f, 1.3f, 1.3f, 1, 1, 1, 1.3f, 1.3f, 1.3f, 1, 1, 1], Interpolation.Smooth)
        ]);
        AnimationClip bow = AnimationUtils.MakeClipAdditive(new AnimationClip("Bow",
            [new QuaternionKeyframeTrack("Shoulder.quaternion", [0, .6f, 1, 1.6f], Turns((0, 0, 0), (.9f, 0, 0), (.9f, 0, 0), (0, 0, 0)))]));
        _mixer = new AnimationMixer(_robot!.Object);
        _wave = _mixer.ClipAction(wave).Play();
        _scan = _mixer.ClipAction(scan);
        _bow = _mixer.ClipAction(bow).SetLoop(AnimationLoop.Once);
        _current = _wave;
        _mixer.Finished += OnFinished;
        state.AddMixer(_mixer);

        static float[] Turns(params ReadOnlySpan<(float X, float Y, float Z)> angles)
        {
            var values = new float[angles.Length * 4];
            for (int i = 0; i < angles.Length; i++)
                new Quaternion().SetFromEuler(new Euler(angles[i].X, angles[i].Y, angles[i].Z)).ToArray(values, i * 4);
            return values;
        }
    }

    private void PlayWave() => Blend(_wave, "Waving");

    private void PlayScan() => Blend(_scan, "Scanning");

    private void Blend(AnimationAction? next, string status)
    {
        if (next is null || next == _current) return;
        next.Reset().Play().CrossFadeFrom(_current!, CrossFade);
        _current = next;
        Report(status);
    }

    private void Bow()
    {
        _bow?.Reset().Play();
        Report("Bowing");
    }

    private void OnFinished(AnimationEvent e) => Report(_current == _wave ? "Waving" : "Scanning");

    private void Pause()
    {
        if (_mixer is null) return;
        _paused = !_paused;
        _mixer.TimeScale = _paused ? 0 : 1;
        StateHasChanged();
    }

    private void MoveBall()
    {
        _stop = (_stop + 1) % 3;
        _place = _stop switch { 0 => (1.6f, .4f, 0), 1 => (2.2f, 2.2f, -.5f), _ => new Vector3(1, 1.2f, 1) };
        _size = _stop switch { 0 => (1, 1, 1), 1 => (.7f, .7f, .7f), _ => new Vector3(1.4f, 1.4f, 1.4f) };
        _tint = _stop switch { 0 => "tomato", 1 => "gold", _ => "royalblue" };
        StateHasChanged();
    }

    private void Report(string status)
    {
        _status = status;
        StateHasChanged();
    }
}
