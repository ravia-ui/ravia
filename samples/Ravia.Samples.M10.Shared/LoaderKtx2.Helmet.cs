using System.Globalization;
using Ravia.Three;
using Ravia.Three.Addons.Loaders;

namespace Ravia.Samples.M10.Shared;

/// <summary>
/// Route 32's SciFiHelmet toggle (plan m10c F3a-3 K13/K18): a whole glTF model whose four textures are ASTC 4×4 KTX2
/// (see <see cref="SciFiHelmet"/>).
/// </summary>
public partial class LoaderKtx2
{
    private GltfAsset? _helmet;
    private Light[]? _helmetLights;
    private CancellationTokenSource? _helmetPending;
    private string _helmetResult = string.Empty;
    private int _helmetFrames;

    private void ToggleHelmet()
    {
        if (_helmet is not null || _helmetPending is not null)
        {
            HideHelmet();
            _helmetResult = string.Empty;
            StateHasChanged();
            return;
        }

        RunAsync(LoadHelmetAsync);
    }

    private async Task LoadHelmetAsync()
    {
        if (_manager is null || _state is null) return;
        using var source = new CancellationTokenSource();
        _helmetPending = source;
        _helmetResult = "Loading SciFiHelmet…";
        StateHasChanged();
        GltfAsset? asset = null;
        try
        {
            var gltf = new GLTFLoader(SciFiHelmet.Open, _manager).SetKTX2Loader(new KTX2Loader(SciFiHelmet.Open, _manager));
            gltf.DetectSupport(_state.Renderer);
            asset = await gltf.LoadAsync(SciFiHelmet.Uri, source.Token);
            if (_helmetPending != source || IsUnmounted || _state is not { IsDisposed: false } state) return;
            asset.Scene.Position.Set(0, 1.1f, -1f);
            asset.Scene.Scale.Set(0.65f, 0.65f, 0.65f);
            var key = new DirectionalLight(0xffffff, 2.5f);
            key.Position.Set(2, 3, 4);
            _helmetLights = [new AmbientLight(0xffffff, 0.6f), key];
            state.Scene.Add(asset.Scene);
            state.Scene.Add(_helmetLights);
            _helmet = asset;
            asset = null;
            _helmetFrames = 2;
            state.Invalidate();
        }
        catch (OperationCanceledException)
        {
            if (_helmetPending == source) _helmetResult = "Cancelled";
        }
        catch (GltfLoadException e)
        {
            if (_helmetPending == source) _helmetResult = $"SciFiHelmet failed · {e.Code} {e.Pointer}";
        }
        finally
        {
            asset?.Dispose();
            if (_helmetPending == source)
            {
                _helmetPending = null;
                if (!IsUnmounted) StateHasChanged();
            }
        }
    }

    /// <summary>
    /// Runs before each drawn frame. The first frame after a load uploads the textures; one more is asked for, and what
    /// the first committed is read there. Nothing is asked for afterwards.
    /// </summary>
    private void Drawn(Ravia.Three.Components.FrameState frame)
    {
        if (_helmetFrames == 0) return;
        if (--_helmetFrames != 0)
        {
            frame.State.Invalidate();
            return;
        }

        _helmetResult = string.Create(CultureInfo.InvariantCulture,
            $"SciFiHelmet · GPU textures {frame.State.Renderer.Info.Memory.TextureBytes / 1048576.0:0.0} MiB");
        StateHasChanged();
    }

    private void HideHelmet()
    {
        _helmetFrames = 0;
        _helmetPending?.Cancel();
        _helmetPending = null;
        if (_helmet is { } helmet)
        {
            _state?.Scene.Remove(helmet.Scene);
            helmet.Dispose();
            _helmet = null;
        }

        if (_helmetLights is { } lights)
        {
            _state?.Scene.Remove(lights);
            _helmetLights = null;
        }

        _state?.Invalidate();
    }
}
