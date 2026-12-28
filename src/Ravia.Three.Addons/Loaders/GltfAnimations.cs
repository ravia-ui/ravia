namespace Ravia.Three.Addons.Loaders;

/// <summary>Source sampler values. Cubic values retain in-tangent, value and out-tangent triples.</summary>
public sealed record GltfSampler(string Interpolation, IReadOnlyList<float> Times, IReadOnlyList<float> Values);

/// <summary>Binding from one animation sampler to a source node and property.</summary>
public sealed record GltfChannel(int Sampler, int Node, string Path);

/// <summary>One animation as it is written in the file. <see cref="GltfAsset.Animations"/> has the clip to play.</summary>
public sealed record GltfAnimation(string Name, IReadOnlyList<GltfSampler> Samplers, IReadOnlyList<GltfChannel> Channels);

internal static class GltfAnimations
{
    internal static void Read(GltfResourceSet set, GltfAccessors accessors)
    {
        var root = set.Document.Layout.Root;
        var skins = root["skins"];
        var animations = root["animations"];
        set.Charge(128 + 256L * (skins.Count + animations.Count));
        set.Skins = new GltfSkin[skins.Count];
        for (int i = 0; i < skins.Count; i++)
        {
            var skin = skins[i];
            var ids = skin["joints"];
            set.Charge(128 + 68L * ids.Count);
            var indices = new int[ids.Count];
            var matrices = new Matrix4[ids.Count];
            int binds = skin["inverseBindMatrices"].Int();
            var values = binds < 0 ? null : accessors.Values(binds);
            for (int j = 0; j < ids.Count; j++)
            {
                indices[j] = ids[j].Int();
                if (values is null) matrices[j].MakeIdentity();
                else matrices[j].FromArray(values, j * 16);
            }

            set.Skins[i] = new GltfSkin(skin["name"].Text(), Array.AsReadOnly(indices),
                Array.AsReadOnly(matrices), skin["skeleton"].Int());
        }

        set.Animations = new GltfAnimation[animations.Count];
        set.Clips = new AnimationClip[animations.Count];
        for (int i = 0; i < animations.Count; i++)
        {
            var animation = animations[i];
            var samplers = animation["samplers"];
            var channels = animation["channels"];
            set.Charge(128 + 160L * samplers.Count + 48L * channels.Count);
            var tracks = new GltfSampler[samplers.Count];
            var links = new GltfChannel[channels.Count];
            for (int j = 0; j < tracks.Length; j++)
            {
                var s = samplers[j];
                tracks[j] = new GltfSampler(s["interpolation"].Text("LINEAR"),
                    Array.AsReadOnly(accessors.Values(s["input"].Int())), Array.AsReadOnly(accessors.Values(s["output"].Int())));
            }

            for (int j = 0; j < links.Length; j++)
            {
                var c = channels[j];
                links[j] = new GltfChannel(c["sampler"].Int(), c["target"]["node"].Int(), c["target"]["path"].Text());
            }

            set.Animations[i] = new GltfAnimation(animation["name"].Text(), Array.AsReadOnly(tracks), Array.AsReadOnly(links));
            set.Clips[i] = GltfClips.Create(set, animation, i, accessors);
        }
    }
}
