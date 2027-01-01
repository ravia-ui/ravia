using Ravia.Samples.M10.Shared;
using Ravia.Testing;
using Ravia.Samples.M10.Tests.Samples;
using Ravia.Three.Loaders;
using Xunit;

namespace Ravia.Samples.M10.Tests.Loaders;

public sealed class LoaderInspectTests
{
    [Fact]
    public async Task TheTagLoadsFailsRecoversAndLeavesNothing()
    {
        using var host = RaviaTestHost.Create(new M10Routes(), new RaviaTestHostOptions
        {
            LogicalWidth = 960,
            LogicalHeight = 540,
            EnableGpuRendering = true
        });
        await host.ShowPageAsync("loader-inspect");
        async Task Expect(string? text, string key = "loader-tag-result")
        {
            long until = Environment.TickCount64 + 5000;
            string? actual;
            do
            {
                _ = host.AdvanceTime(1f / 60);
                actual = (await host.FindByKeyAsync(key))?.Text;
                if (actual == text) return;
                Thread.Sleep(2);
            }
            while (Environment.TickCount64 < until);
            Assert.Equal(text, actual);
        }

        await Expect("Validated · Scenes 1 · Nodes 3 · Warnings 0", "loader-result");
        long retained = AssetWorker.Retained.Used;
        await host.TapAsync(UiTarget.ByKey("loader-tag"));
        await Expect("Loaded · Materials 2");
        await host.TapAsync(UiTarget.ByKey("loader-tag-break"));
        await Expect("Failed · MissingAsset");
        await host.TapAsync(UiTarget.ByKey("loader-tag-break"));
        await Expect("Loaded · Materials 2");
        AssetWorker.Worker.Wait(); // The reload cannot end before its text was seen.
        try
        {
            await host.TapAsync(UiTarget.ByKey("loader-tag-reload"));
            await Expect("Loading…");
        }
        finally
        {
            AssetWorker.Worker.Release();
        }

        await Expect("Loaded · Materials 2");
        await host.TapAsync(UiTarget.ByKey("loader-tag"));
        await Expect(null);
        Assert.Equal(retained, AssetWorker.Retained.Used);
    }

    [Theory]
    [InlineData(true, "Clone on the right")]
    [InlineData(false, "Original on the left")]
    public async Task RemovalShowsOnlyTheSurvivorAndReloadRestoresBoth(bool leftFirst, string survivor)
    {
        long retained = AssetWorker.Retained.Used;
        using var host = RaviaTestHost.Create(new M10Routes(), new RaviaTestHostOptions
        {
            LogicalWidth = 960,
            LogicalHeight = 540,
            EnableGpuRendering = true
        });

        await host.ShowPageAsync("loader-inspect");
        const string validated = "Validated · Scenes 1 · Nodes 3 · Warnings 0";
        const string pair = "Original on the left · independent clone on the right";
        const string left = "loader-unload-original";
        const string right = "loader-unload-copy";
        async Task Expect(string text)
        {
            long until = Environment.TickCount64 + 5000;
            string? actual;
            do
            {
                _ = host.AdvanceTime(1f / 60);
                actual = (await host.FindByKeyAsync("loader-result"))?.Text;
                if (actual == text) return;
                Thread.Sleep(2);
            }
            while (Environment.TickCount64 < until);
            Assert.Equal(text, actual);
        }

        await Expect(validated);
        await host.TapAsync(UiTarget.ByKey(left));
        await Expect(validated);
        await host.TapAsync(UiTarget.ByKey("loader-scene"));
        await Expect(pair);
        await host.TapAsync(UiTarget.ByKey(leftFirst ? left : right));
        await Expect(survivor);
        await host.TapAsync(UiTarget.ByKey(leftFirst ? right : left));
        await Expect("Both models removed");
        Assert.Equal(retained, AssetWorker.Retained.Used);
        await host.TapAsync(UiTarget.ByKey("loader-scene"));
        await Expect(pair);

        Assert.True(AssetWorker.Worker.Wait(0));
        try
        {
            await host.TapAsync(UiTarget.ByKey("loader-start"));
            await host.TapAsync(UiTarget.ByKey(left));
            await Expect("Reading the document…");
        }
        finally
        {
            AssetWorker.Worker.Release();
        }
        await Expect(validated);
        Assert.True(AssetWorker.Worker.Wait(0));
        try
        {
            await host.TapAsync(UiTarget.ByKey("loader-scene"));
            await host.TapAsync(UiTarget.ByKey(right));
            await Expect("Loading scene.glb…");
        }
        finally
        {
            AssetWorker.Worker.Release();
        }
        await Expect(pair);
        await host.TapAsync(UiTarget.ByKey(left));
        await Expect("Clone on the right");
        await host.ShowPageAsync("seams");
        Assert.Null(await host.FindByKeyAsync("loader-result"));
        Assert.Equal(retained, AssetWorker.Retained.Used);
        await host.ShowPageAsync("loader-inspect");
        await Expect(validated);
    }
}
