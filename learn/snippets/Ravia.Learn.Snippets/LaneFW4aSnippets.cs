using Ravia.Three;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Components;

namespace Ravia.Learn.Snippets;

#region PlayClip
/// <summary>Shows a model and plays its clips.</summary>
public sealed class ModelPlayer(ThreeState state, GltfAsset asset) : IDisposable
{
    private readonly AnimationMixer _mixer = new(asset.Scene);
    private AnimationAction? _current;

    public void Show()
    {
        state.Scene.Add(asset.Scene);
        state.AddMixer(_mixer);
    }

    /// <summary>Blends from the clip that plays now to another one.</summary>
    public void Play(string name)
    {
        if (AnimationClip.FindByName(asset.Animations, name) is not { } clip) return;
        AnimationAction next = _mixer.ClipAction(clip);
        if (next == _current) return;
        next.Reset().Play();
        if (_current != null) next.CrossFadeFrom(_current, 0.35);
        _current = next;
    }

    public void Dispose()
    {
        state.RemoveMixer(_mixer);
        asset.Dispose();
    }
}
#endregion

public static class LaneFW4aSnippets
{
    #region OwnClip
    public static AnimationAction OpenLid(AnimationMixer mixer)
    {
        Quaternion closed = new(), open = new Quaternion().SetFromEuler(new Euler(-1.2f, 0, 0));
        var clip = new AnimationClip("Open",
        [
            // The object named "Lid" turns within 0.8 seconds, and its lamp goes on at the end.
            new QuaternionKeyframeTrack("Lid.quaternion", [0, 0.8f],
                [closed.X, closed.Y, closed.Z, closed.W, open.X, open.Y, open.Z, open.W]),
            new BooleanKeyframeTrack("Lamp.visible", [0, 0.8f], [false, true])
        ]);
        AnimationAction action = mixer.ClipAction(clip).SetLoop(AnimationLoop.Once);
        action.ClampWhenFinished = true; // stay open
        return action.Play();
    }
    #endregion
}
