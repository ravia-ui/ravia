using Ravia.Three.Components;
using THREE = global::Ravia.Three;

namespace Ravia.Learn.Snippets;

#region LitSceneCode
public partial class LaneF2aLitScene
{
    private THREE.ToneMapping _toneMapping = THREE.ToneMapping.AgX;

    // The lamp swings left and right (0 B per frame).
    private void Swing(FrameState frame) => frame.Object.Position.X = MathF.Sin((float)frame.Elapsed) * 3;
}
#endregion
