using Ravia.Samples.M10.Shared;
using Ravia.Testing;
using Xunit;

namespace Ravia.Samples.M10.Tests.Samples;

/// <summary>The dropdown that lists the pages of the M10 sample.</summary>
public sealed class M10PageListTests
{
    [Fact]
    public async Task EveryEntryOpensItsPage()
    {
        using var host = RaviaTestHost.Create(new M10Routes(), new RaviaTestHostOptions { LogicalWidth = 960, LogicalHeight = 640 });
        foreach ((string page, string label, string element) in new[]
        {
            ("animation", "Animation", "animation-status"), ("text-labels", "3D text", "text-status"), ("editor", "Editor", "editor-status"), ("labels", "Labeled viewer", "labels-status"), ("cubes", "Interactive cubes", "cubes"),
            ("picking", "Picking", "pick-status"), ("loader-gallery", "Model gallery", "gallery-status"), ("loader-ktx2", "KTX2", "ktx2-result"), ("loader-inspect", "Inspect glTF", "loader-result"),
            ("dynamic-textures", "Dynamic textures", "dyn-play"), ("environments", "Environments", "env-light"), ("shadows", "Shadows", "shadow-nexttype"),
            ("textures", "Textures", "tex-status"), ("lights-materials", "Lights & materials", "lm-status"), ("r3f-basic", "R3F basic", "r3f-status"),
            ("stress", "1,000 meshes", "stress-status"), ("creating-a-scene", "Creating a scene", "scene-status"),
            ("wireframes", "Projected wireframes", "wireframe-summary"), ("seams", "Pre-wave seams", "three-viewport")
        })
        {
            await host.ShowPageAsync(page);
            Assert.True(await host.FindByKeyAsync(element) is not null, $"{page} did not open");
            UiRect list = (await host.FindByKeyAsync("m10-page"))!.Bounds;
            Assert.Contains(await host.FindAllByTextAsync(label), t => t.Bounds.X >= list.X && t.Bounds.Y >= list.Y && t.Bounds.Y + t.Bounds.Height <= list.Y + list.Height);
        }

        // Spotlight keeps the bar it was measured with.
        await host.ShowPageAsync("spotlight");
        Assert.Null(await host.FindByKeyAsync("m10-page"));
        Assert.NotNull(await host.FindByKeyAsync("route-spotlight"));
        await host.TapAsync(UiTarget.ByKey("route-seams"));
        Assert.NotNull(await host.FindByKeyAsync("m10-page"));
    }

    /// <summary>A phone on its side is about 390 high. The end of the list must still be reachable.</summary>
    [Fact]
    public async Task TheLastEntryFitsAPhoneInLandscape()
    {
        using var host = RaviaTestHost.Create(new M10Routes(), new RaviaTestHostOptions { LogicalWidth = 844, LogicalHeight = 390 });
        await host.SetViewportAsync(844, 390, modality: InputModality.Touch);
        await host.TapAsync(UiTarget.ByKey("m10-page"));
        await host.SendKeyAsync(KeyCode.End);
        for (int i = 0; i < 60; i++) _ = host.AdvanceTime(1f / 60);
        UiElementRef last = Assert.IsType<UiElementRef>(await host.FindByTextAsync("Animation"));
        Assert.InRange(last.Bounds.Y + last.Bounds.Height, 0, 390);
        await host.TapAsync(UiTarget.At(last.Bounds.X + 5, last.Bounds.Y + (last.Bounds.Height / 2)));
        Assert.NotNull(await host.FindByKeyAsync("animation-status"));
    }
}
