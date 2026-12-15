using Ravia.Three.Addons.Environments;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Components;
using THREE = Ravia.Three;

namespace Ravia.Samples.M10.Shared;

/// <summary>Compare a Radiance panorama and a generated room while keeping the sky independent.</summary>
public partial class Environments
{
    private readonly THREE.Texture _studio;
    private RoomEnvironment? _room;
    private THREE.PMREMTarget? _lighting;
    private THREE.Euler _rotation = new();
    private float _blur;
    private bool _override;
    private bool _useRoom;

    /// <summary>Loads the project-owned panorama from the sample assembly.</summary>
    public Environments()
    {
        _studio = new HDRLoader().Load(ImageSource.FromEmbedded(typeof(Environments).Assembly, "Assets/studio.hdr"));
        _studio.Mapping = THREE.ThreeConstants.EquirectangularReflectionMapping;
    }

    /// <summary>The mounted canvas and its renderer.</summary>
    public ThreeCanvas? Canvas;

    private THREE.Texture? Lighting => _useRoom ? _lighting?.Texture : _studio;

    private THREE.Texture? OverrideMap => !_override ? null : _useRoom ? _studio : _lighting?.Texture;

    private static float CameraDistance => OperatingSystem.IsAndroid() || OperatingSystem.IsIOS() ? 9f : 6f;
    private string Mode => _useRoom ? "Room" : "HDR";
    private THREE.RendererInfo? CurrentInfo => Canvas?.State is { IsDisposed: false } state ? state.Renderer.Info : null;
    private double TextureMiB => (CurrentInfo?.Memory.TextureBytes ?? 0) / 1048576d;
    private double WorkMiB => (CurrentInfo?.Memory.TextureWorkBytes ?? 0) / 1048576d;
    private long Errors => CurrentInfo?.Render.Errors ?? 0;

    private void PrepareRoom()
    {
        if (_lighting is not null || Canvas?.State is not { IsDisposed: false } state) return;
        _room = new RoomEnvironment();
        using var generator = new THREE.PMREMGenerator(state.Renderer);
        _lighting = generator.FromScene(_room, sigma: 0.04f);
        _lighting.Prepare();
    }

    private void ToggleLighting()
    {
        PrepareRoom();
        _useRoom = !_useRoom;
        StateHasChanged();
    }

    private void ToggleOverride()
    {
        PrepareRoom();
        _override = !_override;
        StateHasChanged();
    }

    private void ToggleBlur()
    {
        _blur = _blur == 0 ? 0.48f : 0;
        StateHasChanged();
    }

    private void Rotate()
    {
        _rotation.Y += MathF.PI / 4;
        StateHasChanged();
    }

    private void Refresh()
    {
        if (_useRoom) _lighting?.Refresh();
        else _studio.NeedsPMREMUpdate = true;
    }

    private void Purge() => Canvas?.State?.Renderer.PurgeTextures();

    private void Inspect() => StateHasChanged();

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _lighting?.Dispose();
        _room?.Dispose();
        _studio.Dispose();
        base.OnUnmount();
    }
}
