using Ravia.Three.Components;
using THREE = global::Ravia.Three;

namespace Ravia.Learn.Snippets;

#region TexturesCode
public partial class LaneF2bTextures
{
    // drei useTexture: cached process-wide by source, loaded once, drawn when ready.
    // Colour images opt into sRGB; data maps (normal, ORM) keep NoColorSpace.
    private readonly THREE.Texture _color = ThreeHooks.UseTexture(Asset("bricks_color"), static t => t.ColorSpace = THREE.ColorSpace.SRGB);
    private readonly THREE.Texture _normal = ThreeHooks.UseTexture(Asset("bricks_normal"));
    private readonly THREE.Texture _orm = ThreeHooks.UseTexture(Asset("bricks_orm"));   // R ao, G roughness, B metalness

    // Embedded with <RaviaAsset Include="assets/**" />; the logical name is the project-relative path.
    private static ImageSource Asset(string name) =>
        ImageSource.FromEmbedded(typeof(LaneF2bTextures).Assembly, $"assets/textures/{name}.png");
}
#endregion
