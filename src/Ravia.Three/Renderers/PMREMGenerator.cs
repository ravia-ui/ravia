namespace Ravia.Three;

/// <summary>Creates renderer-local filtered environment recipes on the UI thread.</summary>
/// <remarks>Each target owns its result. Keep its input alive through device recovery.</remarks>
public sealed class PMREMGenerator : IDisposable
{
    private readonly WebGPURenderer _renderer;
    private bool _disposed;

    /// <summary>Uses the device and texture budget of the supplied renderer.</summary>
    public PMREMGenerator(WebGPURenderer renderer) => _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));

    /// <summary>Captures the live scene from six directions when prepared or rebuilt. Shadows are disabled during capture.</summary>
    public PMREMTarget FromScene(Scene scene, float sigma = 0, float near = .1f, float far = 100, int size = 256, Vector3 position = default)
    {
        Check();
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 16);
        if (!float.IsFinite(sigma) || sigma < 0) throw new ArgumentOutOfRangeException(nameof(sigma));
        if (!float.IsFinite(near) || near <= 0) throw new ArgumentOutOfRangeException(nameof(near));
        if (!float.IsFinite(far) || far <= near) throw new ArgumentOutOfRangeException(nameof(far));
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y) || !float.IsFinite(position.Z))
            throw new ArgumentOutOfRangeException(nameof(position));
        return new(new EnvironmentSource(_renderer, null, scene, sigma, near, far, size, position));
    }

    /// <summary>Filters a panorama. Pending loader pixels are accepted.</summary>
    public PMREMTarget FromEquirectangular(Texture texture)
    {
        Check();
        ArgumentNullException.ThrowIfNull(texture);
        if (texture is CubeTexture or EnvironmentSource)
            throw new ArgumentException("Expected a two-dimensional panorama.", nameof(texture));
        return new(new EnvironmentSource(_renderer, texture));
    }

    /// <summary>Filters all six faces of a cubemap together.</summary>
    public PMREMTarget FromCubemap(CubeTexture texture)
    {
        Check();
        ArgumentNullException.ThrowIfNull(texture);
        return new(new EnvironmentSource(_renderer, texture));
    }

    private void Check()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ObjectDisposedException.ThrowIf(_renderer.IsDisposed, _renderer);
    }

    /// <summary>Stops recipe creation. Existing targets have independent lifetimes.</summary>
    public void Dispose() => _disposed = true;
}
