using Ravia.Three;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Components;
using Mesh = Ravia.Three.Mesh;
using MeshBasicMaterial = Ravia.Three.MeshBasicMaterial;
using PlaneGeometry = Ravia.Three.PlaneGeometry;

namespace Ravia.Samples.M10.Shared;

/// <summary>
/// Route 32 (plan m10c F3a-3 K18): one strip per precompressed KTX2 format plus a Basis Universal strip (UASTC +
/// Zstd), receding so the sampler walks the level chain, with the chosen format per strip. A Basis strip shows
/// the format it was transcoded to (RGBA8 until the device is ready, then the device's best block format).
/// </summary>
public partial class LoaderKtx2
{
    private static readonly string[] Names = ["astc", "bc7", "etc2", "rgba8", "uastc"];
    private readonly CompressedTexture?[] _textures = new CompressedTexture?[Names.Length];
    private readonly Mesh?[] _strips = new Mesh?[Names.Length];
    private ThreeState? _state;
    private LoadingManager? _manager;
    private KTX2Loader? _loader;
    private CancellationTokenSource? _pending;
    private PlaneGeometry? _geometry;
    private string _result = "Loading…";

    private void Created(ThreeState state)
    {
        HideHelmet();
        _pending?.Cancel();
        Clear();
        _manager?.Dispose();
        _state = state;
        state.Camera.Position.Set(0, 1.4f, 5f);
        state.Camera.LookAt(0, 0, -2);
        _geometry ??= new PlaneGeometry(0.9f, 8);
        _manager = new LoadingManager(state, CancellationToken.None);
        _loader = new KTX2Loader(Ktx2SampleFiles.Open, _manager).DetectSupport(state.Renderer);
        Reload();
    }

    private void Reload()
    {
        if (_loader is null) return;
        _pending?.Cancel();
        _result = "Loading…";
        RunAsync(LoadAsync);
    }

    private void Purge()
    {
        if (_state is not { IsDisposed: false } state) return;
        state.Renderer.PurgeTextures();
        _result = "Purged · the textures re-open from their source";
        StateHasChanged();
    }

    private async Task LoadAsync()
    {
        using var source = new CancellationTokenSource();
        _pending = source;
        try
        {
            for (int i = 0; i < Names.Length; i++)
            {
                CompressedTexture texture = await _loader!.LoadAsync($"asset://ktx2/{Names[i]}.ktx2", source.Token);
                if (_pending != source || IsUnmounted || _state is not { IsDisposed: false } state) return;
                Place(state, i, texture);
            }

            _result = Describe();
            _state?.Invalidate();
            // A Basis strip loaded before the device was ready draws RGBA8 and is transcoded once more for the device
            // at its first frame: refresh the label a few times until that settles (bounded, no idle polling).
            for (int tries = 0; tries < 20 && Upgrading(); tries++)
            {
                StateHasChanged();
                await Task.Delay(100, source.Token);
                if (_pending != source || IsUnmounted) return;
                _result = Describe();
            }
        }
        catch (OperationCanceledException)
        {
            if (_pending == source) _result = "Cancelled";
        }
        catch (Ktx2LoadException e)
        {
            if (_pending == source) _result = $"Failed · {e.Code} {e.Pointer}";
        }
        finally
        {
            if (_pending == source && !IsUnmounted)
            {
                _pending = null;
                StateHasChanged();
            }
        }
    }

    private string Describe()
    {
        var parts = new string[Names.Length];
        for (int i = 0; i < Names.Length; i++)
        {
            if (_textures[i] is not { } t) return "Loading…";
            string label = $"{t.CompressedFormat} {t.LevelCount}L";
            parts[i] = i < 4 ? label : $"{Names[i]}→{label}";
        }

        return string.Join(" · ", parts);
    }

    private bool Upgrading()
    {
        foreach (CompressedTexture? t in _textures)
        {
            if (t?.IsUpgrading == true) return true;
        }

        return false;
    }

    private void Place(ThreeState state, int i, CompressedTexture texture)
    {
        texture.WrapS = texture.WrapT = ThreeConstants.RepeatWrapping;
        texture.Repeat.Set(1, 8);
        texture.Anisotropy = 1;
        var material = new MeshBasicMaterial { Map = texture };
        var strip = new Mesh(_geometry!, material);
        strip.Rotation.X = -MathF.PI / 2;
        strip.Position.Set(-2.5f + i, 0, -2.5f);
        if (_strips[i] is { } old)
        {
            state.Scene.Remove(old);
            old.Material.Dispose();
        }

        _textures[i]?.Dispose();
        _textures[i] = texture;
        _strips[i] = strip;
        state.Scene.Add(strip);
    }

    private void Clear()
    {
        for (int i = 0; i < Names.Length; i++)
        {
            if (_strips[i] is { } strip)
            {
                _state?.Scene.Remove(strip);
                strip.Material.Dispose();
            }

            _textures[i]?.Dispose();
            _strips[i] = null;
            _textures[i] = null;
        }
    }

    /// <inheritdoc />
    public override void OnUnmount()
    {
        _pending?.Cancel();
        _pending = null;
        HideHelmet();
        Clear();
        _geometry?.Dispose();
        _geometry = null;
        _state = null;
        _manager?.Dispose();
        base.OnUnmount();
    }
}
