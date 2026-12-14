// Ravia addition (plan m10b F2b D7) following the semantics of React Three Fiber's useLoader / useLoader.clear and
// drei's useTexture (no R3F/drei source included): a static, process-wide texture cache keyed by image source.
using System.Buffers;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ravia.Three.Components;

/// <summary>
/// Texture hooks for <c>.razor</c> scenes (drei <c>useTexture</c>, R3F <c>useLoader(TextureLoader, url)</c>): a
/// process-wide cache keyed by image source, so re-renders and other components get the same <see cref="Texture"/>
/// and nothing loads twice. UI thread only.
/// </summary>
/// <remarks>
/// Entries live until <see cref="ClearTexture"/>; the cache's size is bounded by the app's distinct sources. It holds
/// only <see cref="Texture"/> objects: GPU memory is bounded by <see cref="WebGPURenderer.MaxTextureBytes"/>, and a
/// memory-critical purge drops GPU copies, never cache entries. Like three.js the textures keep
/// <see cref="ColorSpace.NoColorSpace"/>; set <see cref="Texture.ColorSpace"/> in <c>configure</c> for colour maps.
/// </remarks>
public static class ThreeHooks
{
    private static readonly Dictionary<SourceKey, Texture> s_cache = [];

    /// <summary>Number of cached textures (tests).</summary>
    internal static int CachedCount => s_cache.Count;

    /// <summary>The loader creating cached textures (tests inject one with a fetcher).</summary>
    internal static TextureLoader Loader { get; set; } = new();

    /// <summary>
    /// Returns the cached texture of <paramref name="source"/>, loading it on first use (it samples a 1 × 1 default
    /// until ready; the canvas redraws once when it is). <paramref name="configure"/> runs once, when the texture is
    /// created (e.g. <c>static t =&gt; t.ColorSpace = ColorSpace.SRGB</c>).
    /// </summary>
    /// <param name="source">An embedded, file, memory or SVG image source.</param>
    /// <param name="configure">Configures the new texture once (use a <c>static</c> lambda).</param>
    /// <returns>The shared texture.</returns>
    /// <exception cref="ArgumentException"><paramref name="source"/> cannot be loaded (empty, native handle, custom).</exception>
    public static Texture UseTexture(ImageSource source, Action<Texture>? configure = null)
    {
        var key = new SourceKey(source);
        if (s_cache.TryGetValue(key, out Texture? cached))
        {
            return cached;
        }

        Texture texture = Loader.Load(source);
        configure?.Invoke(texture);
        s_cache.Add(key, texture);
        return texture;
    }

    /// <summary>Removes the cached texture of <paramref name="source"/> and disposes it (R3F <c>useLoader.clear</c>).</summary>
    /// <param name="source">The source passed to <see cref="UseTexture"/>.</param>
    /// <returns>Whether a texture was cached for it.</returns>
    public static bool ClearTexture(ImageSource source)
    {
        if (!s_cache.Remove(new SourceKey(source), out Texture? texture))
        {
            return false;
        }

        texture.Dispose();
        return true;
    }

    /// <summary>Removes and disposes every cached texture (tests).</summary>
    internal static void ClearAll()
    {
        foreach (Texture texture in s_cache.Values)
        {
            texture.Dispose();
        }

        s_cache.Clear();
    }

    /// <summary>
    /// The cache key (plan D7): kind + location + owning assembly; memory sources key on the byte buffer's identity
    /// (array or memory manager + offset + length), never <see cref="ImageSource.Equals(ImageSource)"/>.
    /// </summary>
    [StructLayout(LayoutKind.Auto)]
    private readonly struct SourceKey : IEquatable<SourceKey>
    {
        private readonly ImageSourceKind _kind;
        private readonly string? _location;
        private readonly Assembly? _assembly;
        private readonly object? _buffer;
        private readonly int _offset;
        private readonly int _length;
        private readonly string? _markup;

        public SourceKey(in ImageSource source)
        {
            _kind = source.Kind;
            _location = source.Location;
            _assembly = source.ResourceAssembly;
            _markup = source.Kind == ImageSourceKind.SvgMarkup ? source.SvgMarkup : null;
            if (source.Kind == ImageSourceKind.Memory)
            {
                if (MemoryMarshal.TryGetArray(source.Bytes, out ArraySegment<byte> segment))
                {
                    _buffer = segment.Array;
                    _offset = segment.Offset;
                    _length = segment.Count;
                }
                else if (MemoryMarshal.TryGetMemoryManager(source.Bytes, out MemoryManager<byte>? manager, out int start, out int length))
                {
                    _buffer = manager;
                    _offset = start;
                    _length = length;
                }
                else
                {
                    _length = source.Bytes.Length;
                }
            }
        }

        public bool Equals(SourceKey other) =>
            _kind == other._kind &&
            string.Equals(_location, other._location, StringComparison.Ordinal) &&
            ReferenceEquals(_assembly, other._assembly) &&
            ReferenceEquals(_buffer, other._buffer) &&
            _offset == other._offset &&
            _length == other._length &&
            string.Equals(_markup, other._markup, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is SourceKey other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(
                _kind,
                _location is null ? 0 : StringComparer.Ordinal.GetHashCode(_location),
                _assembly is null ? 0 : RuntimeHelpers.GetHashCode(_assembly),
                _buffer is null ? 0 : RuntimeHelpers.GetHashCode(_buffer),
                _offset,
                _length);
    }
}
