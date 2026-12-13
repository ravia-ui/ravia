using Ravia.Three.Components;

namespace Ravia.Learn.Snippets;

#region DeclarativeCode
public partial class LaneF1cDeclarativeScene
{
    private bool _hot;

    private void ToggleHot()
    {
        _hot = !_hot;
        StateHasChanged();
    }

    // R3F: useFrame((state, delta) => (ref.current.rotation.x += delta))
    private void Spin(FrameState frame) => frame.Object.Rotation.X += frame.Delta;
}
#endregion
