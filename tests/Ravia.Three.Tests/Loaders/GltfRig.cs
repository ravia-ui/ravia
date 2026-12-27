using System.Collections.Concurrent;
using Ravia.Three.Addons.Loaders;
using Ravia.Three.Loaders;
using Ravia.Three.Tests.Components;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

/// <summary>
/// A page on the headless harness with a UI-thread dispatcher. <c>inline</c> runs a post from the owner thread at once, as
/// Android's <c>RunOnUiThread</c> does; every other post waits for <see cref="Step"/>.
/// </summary>
internal sealed class GltfRig<TPage> : IDisposable
    where TPage : RaviaComponent
{
    private readonly SynchronizationContext? _previous = SynchronizationContext.Current;
    private readonly Dispatcher _dispatcher;
    private readonly long _assets = F3Admission.Assets.Used;
    private bool _unmounted;

    internal GltfRig(TPage page, bool inline = false, int width = 64, int height = 48)
    {
        _dispatcher = new Dispatcher(inline);
        SynchronizationContext.SetSynchronizationContext(_dispatcher);
        Page = page;
        Canvas = new CanvasTestRig<TPage>(page, width, height);
    }

    internal TPage Page { get; }
    internal CanvasTestRig<TPage> Canvas { get; }
    internal bool HasPosts => _dispatcher.HasPosts;
    internal int Posts => _dispatcher.Count;

    /// <summary>How many posts ran on another thread, as they do from <see cref="PostElsewhere"/> on.</summary>
    internal int PostsElsewhere => Volatile.Read(ref _dispatcher.Elsewhere);

    internal void PostElsewhere(bool value) => _dispatcher.PostElsewhere = value;

    internal long Leaked => F3Admission.Assets.Used - _assets;

    /// <summary>Runs the posts that wait now, without drawing.</summary>
    internal void RunPosts() => _dispatcher.Run();

    /// <summary>Runs posts for a while without drawing.</summary>
    internal void PostsOnly()
    {
        for (int i = 0; i < 30; i++)
        {
            _dispatcher.Run();
            Thread.Sleep(1);
        }
    }

    /// <summary>Whether <see cref="Step"/> leaves out the frames that a host would not draw.</summary>
    internal bool SkipIdleFrames { get; set; }

    /// <summary>Runs the waiting posts and one display frame.</summary>
    internal void Step()
    {
        _dispatcher.Run();
        if (!SkipIdleFrames || !Canvas.IsIdle) _ = Canvas.Frame();
    }

    internal void Until(Func<bool> done)
    {
        long until = Environment.TickCount64 + 10_000;
        while (!done())
        {
            Assert.True(Environment.TickCount64 < until, "Timed out waiting for a model.");
            Step();
            Thread.Sleep(1);
        }
    }

    /// <summary>Steps long enough for late work to show itself.</summary>
    internal void Settle(int milliseconds = 60)
    {
        long until = Environment.TickCount64 + milliseconds;
        do
        {
            Step();
            Thread.Sleep(1);
        }
        while (Environment.TickCount64 < until);
    }

    internal void Unmount()
    {
        if (_unmounted) return;
        _unmounted = true;
        Canvas.Harness.Scene.UnmountScene();
    }

    /// <summary>Unmounts and checks that nothing is left: no place taken, no slot waiting, no byte charged.</summary>
    internal void AssertClean()
    {
        Unmount();
        Until(() => AssetWorker.Requests.CurrentCount == 5 && GltfLoadQueue.Count == 0 && Leaked == 0);
    }

    public void Dispose()
    {
        Unmount();
        Canvas.Dispose();
        SynchronizationContext.SetSynchronizationContext(_previous);
    }

    private sealed class Dispatcher(bool inline) : SynchronizationContext
    {
        private readonly int _owner = Environment.CurrentManagedThreadId;
        private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _posts = new();

        internal bool HasPosts => !_posts.IsEmpty;
        internal int Count;
        internal int Elsewhere;
        internal volatile bool PostElsewhere;

        public override void Post(SendOrPostCallback d, object? state)
        {
            _ = Interlocked.Increment(ref Count);
            if (PostElsewhere)
            {
                _ = Task.Run(() =>
                {
                    d(state);
                    _ = Interlocked.Increment(ref Elsewhere);
                });
            }
            else if (inline && Environment.CurrentManagedThreadId == _owner) d(state);
            else _posts.Enqueue((d, state));
        }

        internal void Run()
        {
            while (_posts.TryDequeue(out var post)) post.Callback(post.State);
        }
    }
}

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
