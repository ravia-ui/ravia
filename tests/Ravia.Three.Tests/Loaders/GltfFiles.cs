using System.Collections.Concurrent;

namespace Ravia.Three.Tests.Loaders;

/// <summary>Model files in memory whose reads can be held back.</summary>
internal sealed class GltfFiles : IDisposable
{
    internal const string Scene = "asset://Demo/scene.glb";
    internal const string Other = "asset://Demo/other.glb";
    internal const string Broken = "asset://Demo/broken.gltf";
    internal const string Missing = "asset://Demo/none.glb";

    private readonly ManualResetEventSlim _gate = new(true);
    private int _opens;
    private int _waiting;

    internal ConcurrentDictionary<string, byte[]> Files { get; } = new()
    {
        ["scene.glb"] = SceneTests.Fixture("scene.glb"),
        ["other.glb"] = SceneTests.Fixture("bindings.glb"),
        ["broken.gltf"] = """{"asset":{"version":"2.0"},"scenes":[{"nodes":[7]}]}"""u8.ToArray(),
    };

    internal int Opens => Volatile.Read(ref _opens);
    internal bool IsReading => Volatile.Read(ref _waiting) > 0;

    internal Stream? Open(string package, string path)
    {
        Interlocked.Increment(ref _opens);
        Interlocked.Increment(ref _waiting);
        try
        {
            _gate.Wait();
        }
        finally
        {
            Interlocked.Decrement(ref _waiting);
        }

        return Files.TryGetValue(path, out byte[]? bytes) ? new MemoryStream(bytes, writable: false) : null;
    }

    internal void Hold() => _gate.Reset();
    internal void Go() => _gate.Set();
    public void Dispose() => _gate.Set();
}
