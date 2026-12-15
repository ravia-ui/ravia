namespace Ravia.Three;

/// <summary>A renderer-local CubeUV texture and its recoverable filter recipe. Use on the UI thread.</summary>
public sealed class PMREMTarget : IDisposable
{
    private readonly EnvironmentSource _result;
    internal PMREMTarget(EnvironmentSource result) => _result = result;

    /// <summary>The filtered result. Disposing this texture also cancels preparation.</summary>
    public Texture Texture => _result;

    /// <summary>Whether the current revision is resident on the renderer's device.</summary>
    public bool IsReady => _result.Ready;

    /// <summary>Queues preparation on the next normal render, for example while displaying a loading scene.</summary>
    public void Prepare() => _result.Queue();

    /// <summary>Requests a fresh capture or filter pass even if the source is unchanged.</summary>
    public void Refresh()
    {
        ObjectDisposedException.ThrowIf(_result.IsDisposed, _result);
        _result.NeedsPMREMUpdate = true;
        Prepare();
    }

    /// <summary>Releases only this target. The input is borrowed.</summary>
    public void Dispose() => _result.Dispose();
}
