using Ravia.Three.Addons.Components;
using Ravia.Three.Addons.Loaders;

namespace Ravia.Learn.Snippets;

#region UseGltf
/// <summary>Shows the name of a model's first material, or how the load is going.</summary>
public sealed class ModelInfo : RaviaComponent
{
    private readonly GltfSlot _slot;

    public ModelInfo() => _slot = new GltfSlot(StateHasChanged);

    [Parameter] public GLTFLoader? Loader { get; set; }
    [Parameter] public string? Src { get; set; }

    public override void Render(scoped ref FrameBuilder b)
    {
        if (Loader is null) return;
        GltfHooks.UseGltf(_slot, Loader, Src);
        string text = _slot.Asset is { } model ? model.Materials.Count > 0 ? model.Materials[0].Name : "No materials"
            : _slot.IsLoading ? "Loading" : _slot.Error?.Code ?? "Nothing to load";
        b.Text(Style.Default, $"{text}");
    }

    public override void OnUnmount()
    {
        _slot.Dispose();
        base.OnUnmount();
    }
}
#endregion
