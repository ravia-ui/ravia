using Ravia.Samples.M10.Shared;
using Ravia.Testing;
using Ravia.Three.Loaders;
using Xunit;

namespace Ravia.Three.Tests.Samples;

/// <summary>Route 303: labels and keyboard access on an imported model and its clone.</summary>
public sealed class LabeledViewerRouteTests
{
    [Fact]
    public async Task PanelsToggleTheirLabelsFromPointerKeyboardAndButton()
    {
        long retained = AssetWorker.Retained.Used;
        using var host = RaviaTestHost.Create(new M10Routes(), new RaviaTestHostOptions
        {
            LogicalWidth = 960,
            LogicalHeight = 640,
            EnableGpuRendering = true
        });

        async Task Expect(string text)
        {
            long until = Environment.TickCount64 + 5000;
            string? actual;
            do
            {
                _ = host.AdvanceTime(1f / 60);
                actual = (await host.FindByKeyAsync("labels-status"))?.Text;
                if (actual == text)
                {
                    for (int i = 0; i < 8; i++) _ = host.AdvanceTime(1f / 60);
                    return;
                }

                Thread.Sleep(2);
            }
            while (Environment.TickCount64 < until);
            Assert.Equal(text, actual);
        }

        await host.TapAsync(UiTarget.ByKey("route-labels"));
        await Expect("Two panels with labels");
        Assert.NotNull(await host.FindByKeyAsync("label-left"));
        Assert.NotNull(await host.FindByKeyAsync("label-right"));

        await host.TapAsync(UiTarget.ByKey("hide-left"));
        await Expect("Left panel label hidden · button");
        Assert.Null(await host.FindByKeyAsync("label-left"));

        await host.TapAsync(UiTarget.ByAriaLabel("Left panel"));
        await Expect("Left panel labeled · pointer");
        Assert.NotNull(await host.FindByKeyAsync("label-left"));

        bool focused = false;
        for (int i = 0; i < 40 && !focused; i++)
        {
            await host.SendKeyAsync(KeyCode.Tab);
            _ = host.AdvanceTime(1f / 60);
            focused = (await host.FindByAriaLabelAsync("Right panel"))!.IsFocused;
        }

        Assert.True(focused);
        await host.SendKeyAsync(KeyCode.Enter);
        await Expect("Right panel label hidden · keyboard");
        await host.TapAsync(UiTarget.ByKey("labels-remove"));
        await Expect("Both panels removed");
        Assert.Null(await host.FindByKeyAsync("label-right"));
        Assert.Equal(retained, AssetWorker.Retained.Used);

        await host.TapAsync(UiTarget.ByKey("labels-reload"));
        await Expect("Two panels with labels");
        await host.TapAsync(UiTarget.ByKey("route-seams"));
        Assert.Equal(retained, AssetWorker.Retained.Used);
    }

    /// <summary>The new page mounts before the old one unmounts, so both hold input storage for a moment.</summary>
    [Fact]
    public async Task SwitchingBetweenPagesWithInputFitsThePhoneBudget()
    {
        long before = F3Admission.Interaction.Used;
        int reserve = (int)(PickingBudget.ScratchLimit - PickingBudget.DefaultScratchLimit(mobile: true));
        Assert.True(PickingBudget.TryScratch(reserve));
        try
        {
            using (var host = RaviaTestHost.Create(new M10Routes(), new RaviaTestHostOptions
            {
                LogicalWidth = 960,
                LogicalHeight = 640,
                EnableGpuRendering = true
            }))
            {
                for (int i = 0; i < 4; i++)
                {
                    await host.TapAsync(UiTarget.ByKey("route-labels"));
                    long until = Environment.TickCount64 + 20_000;
                    while (await host.FindByKeyAsync("label-left") is null && Environment.TickCount64 < until)
                    {
                        _ = host.AdvanceTime(1f / 60);
                        Thread.Sleep(2);
                    }

                    Assert.NotNull(await host.FindByKeyAsync("label-left"));
                    await host.TapAsync(UiTarget.ByKey("route-cubes"));
                    for (int f = 0; f < 4; f++) _ = host.AdvanceTime(1f / 60);
                    Assert.Null(await host.FindByKeyAsync("label-left"));
                }
            }
        }
        finally
        {
            PickingBudget.ReturnScratch(reserve);
        }

        // An earlier test's cancelled tree build may still have counted in "before".
        Assert.True(SpinWait.SpinUntil(() => F3Admission.Interaction.Used <= before, TimeSpan.FromSeconds(5)));
    }
}
