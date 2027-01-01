using System.Runtime.CompilerServices;
using Xunit;

namespace Ravia.Runtime.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class SpringAnimationAndHotReloadTests
{
    [Fact]
    public void SpringPool_RetargetsInterruptibly_EvictsSettledLru_SettlesToIdleAndReleasesOnUnmount()
    {
        var host = new ComponentHost(animationCapacity: 4);
        var owner = new DummyComponent();
        ComponentId ownerId = host.MountRoot(owner);

        // SpringConfig validation and value semantics
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpringConfig(0f, 10f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpringConfig(100f, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpringConfig(100f, 10f, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpringConfig(100f, 10f, 1f, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpringConfig(100f, 10f, 1f, 0.001f, 0f));
        Assert.True(SpringConfig.Default == SpringConfig.Default);
        Assert.True(SpringConfig.Snappy != SpringConfig.Gentle);
        Assert.Equal(SpringConfig.Default.GetHashCode(), SpringConfig.Default.GetHashCode());

        // First call initializes directly to target with IsActive == false (0% idle CPU).
        float init = host.Animations.UseSpring(ownerId, 1u, 0f, SpringConfig.Snappy, out bool anim0);
        Assert.Equal(0f, init);
        Assert.False(anim0);
        Assert.False(host.Animations.HasActiveAnimations);
        Assert.False(host.Animations.Step(1f / 120f, host));

        // Retarget to 100 -> activates spring.
        _ = host.Animations.UseSpring(ownerId, 1u, 100f, SpringConfig.Snappy, out bool anim1);
        Assert.True(anim1);
        Assert.True(host.Animations.HasActiveAnimations);

        for (int i = 0; i < 6; i++)
        {
            Assert.True(host.Animations.Step(1f / 120f, host));
        }

        float midVal = host.Animations.UseSpring(ownerId, 1u, 100f, SpringConfig.Snappy, out _);
        Assert.InRange(midVal, 1f, 99f);

        // Interruptible mid-flight retarget back to 0: first step preserves upward momentum before reversing smoothly!
        _ = host.Animations.UseSpring(ownerId, 1u, 0f, SpringConfig.Snappy, out bool animRetarget);
        Assert.True(animRetarget);
        Assert.True(host.Animations.Step(1f / 240f, host));
        float afterFirstReverseStep = host.Animations.UseSpring(ownerId, 1u, 0f, SpringConfig.Snappy, out _);
        Assert.True(afterFirstReverseStep > midVal); // Velocity was preserved across retarget!

        // Step until settled within bounded frames -> snaps cleanly to exact target and sleeps (0.0% idle CPU).
        int steps = 0;
        while (host.Animations.HasActiveAnimations && steps < 400)
        {
            _ = host.Animations.Step(1f / 120f, host);
            steps++;
        }

        Assert.False(host.Animations.HasActiveAnimations);
        Assert.Equal(0, host.Animations.ActiveCount);
        Assert.Equal(0f, host.Animations.UseSpring(ownerId, 1u, 0f, SpringConfig.Snappy, out bool settledAnim));
        Assert.False(settledAnim);

        // default(SpringConfig) and NaN targets never crash or leave _activeCount stuck.
        SpringConfig zeroCfg = default;
        Assert.Equal(0f, host.Animations.UseSpring(ownerId, 1u, float.NaN, in zeroCfg, out bool nanAnim));
        Assert.False(nanAnim);
        _ = host.Animations.UseSpring(ownerId, 1u, 50f, in zeroCfg, out bool defaultSanitizedAnim);
        Assert.True(defaultSanitizedAnim);
        while (host.Animations.HasActiveAnimations)
        {
            _ = host.Animations.Step(0.05f, host); // Large clamped dt still converges cleanly!
        }

        Assert.Equal(50f, host.Animations.UseSpring(ownerId, 1u, 50f, in zeroCfg, out _));

        // LRU eviction of settled slots when capacity (4) is exceeded by dynamic keys.
        for (uint k = 10; k < 20; k++)
        {
            Assert.Equal(k, host.Animations.UseSpring(ownerId, k, k, SpringConfig.Default, out _));
        }

        Assert.Equal(4, host.Animations.AllocatedCount);

        // Unmounting component releases active springs immediately so loop returns to 0% idle CPU.
        host.Animations.SetSpringValue(ownerId, 10u, 0f, SpringConfig.Default);
        _ = host.Animations.UseSpring(ownerId, 10u, 100f, SpringConfig.Default, out bool activeBeforeUnmount);
        Assert.True(activeBeforeUnmount);
        Assert.True(host.Animations.HasActiveAnimations);

        host.Clear();
        Assert.False(host.Animations.HasActiveAnimations);
        Assert.Equal(0, host.Animations.AllocatedCount);

        // FrameBuilder.UseSpring null-host fallback returns target safely with isAnimating == false.
        using var arena = new FrameArena();
        FrameBuilder fb = arena.BeginFrame(200f, 100f, 1f);
        Assert.Equal(42f, fb.UseSpring(ownerId, 1u, 42f, SpringConfig.Default, out bool nullHostAnim));
        Assert.False(nullHostAnim);
    }


    private sealed class DummyComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.Box(Style.Default, selfId.Value, 1u);
        }
    }

    [Fact]
    public void AnimationPool_LargeTargetMagnitudes_SettleCleanlyWithoutFloatUlpStall()
    {
        var host = new ComponentHost(animationCapacity: 4);
        ComponentId owner = host.MountRoot(new DummyComponent());
        AnimationPool pool = host.Animations;

        // Initialize at 0, then retarget to 16_384f and 100_000f where 1 float ULP > PositionEpsilon (0.001f).
        pool.SetSpringValue(owner, 1u, 0f, SpringConfig.Default);
        pool.SetSpringValue(owner, 2u, 0f, SpringConfig.Default);

        _ = pool.UseSpring(owner, 1u, 16_384f, SpringConfig.Default, out bool anim1);
        _ = pool.UseSpring(owner, 2u, 100_000f, SpringConfig.Default, out bool anim2);
        Assert.True(anim1);
        Assert.True(anim2);
        Assert.True(pool.HasActiveAnimations);

        int steps = 0;
        while (pool.HasActiveAnimations && steps < 600)
        {
            _ = pool.Step(1f / 120f);
            steps++;
        }

        Assert.False(pool.HasActiveAnimations);
        Assert.True(steps < 600, $"Large-magnitude springs stalled after {steps} steps.");
        Assert.Equal(16_384f, pool.UseSpring(owner, 1u, 16_384f, SpringConfig.Default, out bool done1));
        Assert.Equal(100_000f, pool.UseSpring(owner, 2u, 100_000f, SpringConfig.Default, out bool done2));
        Assert.False(done1);
        Assert.False(done2);

        // Unstable huge-stiffness config exceeding Euler's 1/240s stability limit must never leak +/-Infinity as float.
        var unstable = new SpringConfig(1e12f, 1f, 1f);
        pool.SetSpringValue(owner, 3u, 0f, unstable);
        _ = pool.UseSpring(owner, 3u, 100f, unstable, out _);
        for (int i = 0; i < 10 && pool.HasActiveAnimations; i++)
        {
            _ = pool.Step(1f / 60f);
            float sample = pool.UseSpring(owner, 3u, 100f, unstable, out _);
            Assert.True(float.IsFinite(sample), $"Spring leaked non-finite float: {sample}");
        }
    }

    [Fact]
    public void HotReloadRegistry_Register_PrunesGarbageCollectedHosts()
    {
        WeakReference<ComponentHost> deadHostRef = RegisterEphemeralHotReloadHost();
        for (int attempt = 0; attempt < 16 && deadHostRef.TryGetTarget(out ComponentHost? stillAlive); attempt++)
        {
            stillAlive = null;
            _ = stillAlive;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        }

        Assert.False(deadHostRef.TryGetTarget(out ComponentHost? remaining), "Ephemeral ComponentHost should be collected before pruning.");
        _ = remaining;

        var liveHost = new ComponentHost();
        try
        {
            int wakeupCount = 0;
            RaviaHotReloadRegistry.Register(liveHost, () => Interlocked.Increment(ref wakeupCount));
            RaviaHotReloadRegistry.NotifyHotReload(null);
            Assert.True(wakeupCount >= 1);
        }
        finally
        {
            RaviaHotReloadRegistry.Unregister(liveHost);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<ComponentHost> RegisterEphemeralHotReloadHost()
    {
        var ephemeral = new ComponentHost();
        RaviaHotReloadRegistry.Register(ephemeral, static () => { });
        return new WeakReference<ComponentHost>(ephemeral);
    }

    [Fact]
    public async Task ImageCacheManager_Dispose_DropsQueuedLifoWorkItemsAndDecrementsPendingCount()
    {
        var backend = new NoOpImageDecoderBackend();
        var fetcher = new BlockingImageFetcher(expectedConcurrentFetches: 4);
        var host = new ComponentHost();
        ComponentId owner = host.MountRoot(new DummyComponent());

        using var manager = new ImageCacheManager(backend, localFetcher: fetcher);
        try
        {
            for (int i = 0; i < 4; i++)
            {
                ImageSource src = ImageSource.FromFile($"/virtual/active-{i}.png");
                ImageLookupResult res = manager.ResolveOrRequest(in src, 128, owner, (uint)(i + 1), 0, 1u);
                Assert.Equal(ImageLoadStatus.Loading, res.Status);
            }

            await fetcher.AllWorkersEntered.WaitAsync(TimeSpan.FromSeconds(5));

            for (int i = 4; i < 7; i++)
            {
                ImageSource src = ImageSource.FromFile($"/virtual/queued-{i}.png");
                ImageLookupResult res = manager.ResolveOrRequest(in src, 128, owner, (uint)(i + 1), 0, 1u);
                Assert.Equal(ImageLoadStatus.Loading, res.Status);
            }

            Assert.Equal(7, manager.PendingDecodeCount);

            manager.Dispose();

            // All 3 queued LIFO items must be dropped immediately while the 4 active fetches remain until released.
            Assert.Equal(4, manager.PendingDecodeCount);
        }
        finally
        {
            fetcher.ReleaseAll();
        }

        await fetcher.WaitWorkersExitedAsync(TimeSpan.FromSeconds(5));
    }

    private sealed class NoOpImageDecoderBackend : IImageDecoderBackend
    {
        public bool TryDecodeOffThread(ReadOnlySpan<byte> encodedBytes, uint maxTargetPx, out nint decodedPtr, out DecodedImageMetadata metadata)
        {
            decodedPtr = nint.Zero;
            metadata = default;
            return false;
        }

        public void FreeDecoded(nint decodedPtr) => _ = decodedPtr;

        public bool TryStageOnUiThread(nint decodedPtr, out ImageHandle handle)
        {
            handle = ImageHandle.None;
            return false;
        }

        public void ReleaseImage(ImageHandle handle) => _ = handle;

        public int DrainEvictedImages(Span<ImageHandle> destination) => 0;
    }

    private sealed class BlockingImageFetcher(int expectedConcurrentFetches) : IImageFetcher
    {
        private readonly TaskCompletionSource _allEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _allExited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _entered;
        private int _exited;

        public Task AllWorkersEntered => _allEntered.Task;

        public void ReleaseAll() => _release.TrySetResult();

        public Task WaitWorkersExitedAsync(TimeSpan timeout) => _allExited.Task.WaitAsync(timeout);

        public async ValueTask<UnmanagedByteBuffer?> FetchAsync(ImageSource source, int maxBytes, CancellationToken ct)
        {
            _ = source;
            _ = maxBytes;
            if (Interlocked.Increment(ref _entered) >= expectedConcurrentFetches)
            {
                _allEntered.TrySetResult();
            }

            try
            {
                await _release.Task.ConfigureAwait(false);
            }
            finally
            {
                if (Interlocked.Increment(ref _exited) >= expectedConcurrentFetches)
                {
                    _allExited.TrySetResult();
                }
            }

            return null;
        }
    }

}
