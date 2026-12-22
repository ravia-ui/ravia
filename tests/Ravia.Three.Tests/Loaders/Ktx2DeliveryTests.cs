using Ravia.Three.Addons.Loaders;
using Ravia.Three.Interop;
using Ravia.Three.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Loaders;

/// <summary>
/// F3 review: which re-open failures are retried, and what happens to a finished re-open or retarget whose queued
/// delivery the dispatcher never runs.
/// </summary>
public sealed class Ktx2DeliveryTests
{
    /// <summary>A source whose reads a test decides.</summary>
    private sealed class Origin(KTX2Loader loader, Func<Ktx2Result> read) : Ktx2Origin(loader)
    {
        internal int Reads { get; private set; }

        private protected override Task<Ktx2Result> ReadAsync(uint mask, CancellationToken token)
        {
            Reads++;
            return Task.FromResult(read());
        }
    }

    private static Ktx2Result Result()
    {
        GltfResourceSet.Acquire(64);
        return new Ktx2Result(ThreeAbi.TexAstc4x4, false, 8, 8, 1, new ChainBytes(64), 100, 7) { Transcoded = true };
    }

    private static (long Live, long Retained, long Assets) Held() =>
        (ChainBytes.Live, AssetWorker.Retained.Used, F3Admission.Assets.Used);

    [Fact]
    public void OnlyARefusalThatCanEndIsTransient()
    {
        long limit = AssetWorker.Retained.Limit;
        Assert.True(AssetFailure.Refused(limit, limit).Transient);
        Assert.False(AssetFailure.Refused(limit + 1, limit).Transient);
        Assert.False(new AssetFailure(5, string.Empty).Transient);
        Assert.False(Assert.Throws<AssetFailure>(() => GltfResourceSet.Acquire(limit + 1)).Transient);
        Assert.False(Assert.Throws<AssetFailure>(static () => AssetWorker.ReserveTransient(AssetWorker.Transient.Limit + 1)).Transient);

        long free = F3Admission.Assets.Limit - F3Admission.Assets.Used;
        Assert.True(F3Admission.Assets.TryReserve(free));
        try
        {
            Assert.True(Assert.Throws<AssetFailure>(static () => GltfResourceSet.Acquire(1)).Transient);
            Assert.True(Assert.Throws<AssetFailure>(static () => AssetWorker.ReserveTransient(1)).Transient);
        }
        finally
        {
            F3Admission.Assets.Release(free);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AChainThatCanNeverFitFailsAtOnce(bool admission)
    {
        using var loop = new DocumentTests.Loop();
        long limit = AssetWorker.Retained.Limit;
        var origin = new Origin(new KTX2Loader(static (_, _) => null, loop.Manager),
            () => throw (admission ? AssetFailure.Refused(limit + 1, limit) : new AssetFailure(5, string.Empty)));
        var chain = new CompressedChain(ThreeAbi.TexAstc4x4, false, 8, 8, 1, origin);
        Assert.True(chain.RequestReopen(null));
        loop.Wait(() => !chain.Reopening);
        Assert.Equal((CompressedTextureFallback.ReopenFailed, 0, 0L), (chain.Fallback, chain.Deferrals, chain.WaitsUntil));
        Assert.False(chain.RequestReopen(null));
        Assert.Equal(1, origin.Reads);
    }

    [Fact]
    public void ATransientLimitBacksOffAndNeverBecomesPermanent()
    {
        using var loop = new DocumentTests.Loop();
        bool refuse = true;
        var origin = new Origin(new KTX2Loader(static (_, _) => null, loop.Manager),
            () => refuse ? throw AssetFailure.Refused(1, 1) : Result());
        origin.Bind(Result().Drop());
        var chain = new CompressedChain(ThreeAbi.TexAstc4x4, false, 8, 8, 1, origin) { Transcoded = true };
        for (int i = 0; i < 20; i++)
        {
            long before = Environment.TickCount64;
            Assert.True(chain.RequestReopen(null));
            loop.Wait(() => !chain.Reopening);
            long delay = System.Math.Min(CompressedChain.MaxRetryDelayMs, CompressedChain.RetryDelayMs << i);
            Assert.InRange(chain.RetryAt, before + delay, Environment.TickCount64 + delay);
            Assert.Equal(CompressedTextureFallback.None, chain.Fallback);
            chain.RetryNow();
        }

        refuse = false;
        Assert.True(chain.RequestReopen(null));
        loop.Wait(() => !chain.Reopening);
        Assert.NotNull(chain.Data);

        // A success starts the delays over.
        chain.Uploaded(chain.Generation);
        refuse = true;
        Assert.True(chain.RequestReopen(null));
        loop.Wait(() => !chain.Reopening);
        Assert.InRange(chain.RetryAt, 1, Environment.TickCount64 + CompressedChain.RetryDelayMs);
    }

    [Fact]
    public void ARefusedRetargetBacksOffAndATerminalOneIsNotRetried()
    {
        using var loop = new DocumentTests.Loop();
        using var renderer = new WebGPURenderer();
        Exception? refuse = AssetFailure.Refused(1, 1);
        var origin = new Origin(new KTX2Loader(static (_, _) => null, loop.Manager), () => refuse is null ? Result() : throw refuse);
        origin.Bind(Result().Drop());
        var chain = new CompressedChain(ThreeAbi.TexBc7, false, 8, 8, 1, origin) { Transcoded = true, UpgradePending = true };
        void Ask()
        {
            chain.RequestUpgrade(renderer, 1, ThreeAbi.TexAstc4x4);
            loop.Wait(() => !chain.Retargeting && !loop.HasPendingPost);
        }

        for (int i = 0; i < 3; i++)
        {
            long before = Environment.TickCount64;
            Ask();
            Assert.Equal((i + 1, true, ThreeAbi.TexBc7), (origin.Reads, chain.UpgradePending, chain.Format));
            Assert.InRange(chain.UpgradeWaitsUntil, before + (CompressedChain.RetryDelayMs << i), long.MaxValue);
            Ask();
            Assert.Equal(i + 1, origin.Reads);
            chain.RetryNow();
        }

        refuse = null;
        Ask();
        Assert.Equal((ThreeAbi.TexAstc4x4, false, 0L), (chain.Format, chain.UpgradePending, chain.UpgradeWaitsUntil));
        chain.Drop();

        // A source that is gone ends it for this device.
        refuse = new AssetFailure(3, string.Empty);
        chain.UpgradePending = true;
        chain.RequestUpgrade(renderer, 2, ThreeAbi.TexBc7);
        loop.Wait(() => !chain.Retargeting && !loop.HasPendingPost);
        Assert.Equal((false, 0L, false), (chain.UpgradePending, chain.UpgradeWaitsUntil, chain.MayRetarget(2)));
        Assert.True(chain.MayRetarget(4));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AQueuedDeliveryThatNeverRunsReturnsItsBytesAtShutdown(bool retarget)
    {
        using var loop = new DocumentTests.Loop();
        using var shutdown = new CancellationTokenSource();
        using var renderer = new WebGPURenderer();
        var origin = new Origin(new KTX2Loader(static (_, _) => null, loop.NewManager(shutdown.Token)), Result);
        var held = Held();
        origin.Bind(Result().Drop());
        var chain = new CompressedChain(retarget ? ThreeAbi.TexBc7 : ThreeAbi.TexAstc4x4, false, 8, 8, 1, origin)
        {
            Transcoded = true,
            UpgradePending = retarget,
        };
        if (retarget) chain.RequestUpgrade(renderer, 1, ThreeAbi.TexAstc4x4);
        else Assert.True(chain.RequestReopen(null));

        // Accepted by the dispatcher, which then stops without running it.
        Assert.True(SpinWait.SpinUntil(() => loop.HasPendingPost, 5000));
        Assert.Equal((held.Live + 64, held.Retained + 64, held.Assets + 64), Held());
        shutdown.Cancel();
        Assert.Equal(held, Held());
        Assert.False(chain.Reopening || chain.Retargeting);
        Assert.Equal(retarget ? CompressedTextureFallback.None : CompressedTextureFallback.ReopenFailed, chain.Fallback);

        // Run after all, it does nothing.
        loop.Wait(() => !loop.HasPendingPost);
        Assert.Equal((held, (ChainBytes?)null), (Held(), chain.Data));
    }
}

/// <summary>Test helpers of <see cref="Ktx2Result"/>.</summary>
internal static class Ktx2ResultExtensions
{
    /// <summary>Discards the bytes and keeps the identity.</summary>
    internal static Ktx2Result Drop(this Ktx2Result result)
    {
        result.Discard();
        return result;
    }
}
