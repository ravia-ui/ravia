// Ported from three.js r186 (examples/jsm/loaders/GLTFLoader.js, loadAnimation), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape: nodes without a name can be animated too, see GltfNames.

namespace Ravia.Three.Addons.Loaders;

/// <summary>Turns the animations of a file into clips that read the same arrays. The parser has checked all keys.</summary>
internal static class GltfClips
{
    internal static AnimationClip Create(GltfResourceSet set, GltfMetadata animation, int index, GltfAccessors accessors)
    {
        GltfMetadata channels = animation["channels"], samplers = animation["samplers"];
        set.Charge(256 + 192L * channels.Count);
        var tracks = new List<KeyframeTrack>(channels.Count);
        for (int i = 0; i < channels.Count; i++)
        {
            GltfMetadata target = channels[i]["target"], sampler = samplers[channels[i]["sampler"].Int()];
            int node = target["node"].Int();
            string property = target["path"].Text() switch
            {
                "translation" => "position",
                "rotation" => "quaternion",
                "scale" => "scale",
                _ => string.Empty
            };
            if (node < 0 || property.Length == 0) continue;
            string name = set.Names.Path(node, property);
            float[] times = accessors.Values(sampler["input"].Int()), values = accessors.Values(sampler["output"].Int());
            Interpolation interpolation = sampler["interpolation"].Text("LINEAR") switch
            {
                "STEP" => Interpolation.Discrete,
                "CUBICSPLINE" => Interpolation.CubicSpline,
                _ => Interpolation.Linear
            };
            tracks.Add(property == "quaternion"
                ? new QuaternionKeyframeTrack(name, times, values, interpolation)
                : new VectorKeyframeTrack(name, times, values, interpolation));
        }

        string title = animation["name"].Text();
        return new AnimationClip(title.Length > 0 ? title : $"animation_{index}", tracks);
    }
}
