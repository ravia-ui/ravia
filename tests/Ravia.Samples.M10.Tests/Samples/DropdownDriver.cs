using Ravia.Testing;

namespace Ravia.Samples.M10.Tests.Samples;

/// <summary>Uses the dropdowns of the M10 sample with the keyboard, which also reaches entries that are scrolled away.</summary>
internal static class DropdownDriver
{
    private static readonly string[] s_pages =
    [
        "seams", "wireframes", "creating-a-scene", "stress", "r3f-basic", "lights-materials", "textures", "shadows", "spotlight", "environments",
        "dynamic-textures", "loader-inspect", "loader-ktx2", "loader-gallery", "picking", "cubes", "labels", "editor", "text-labels", "animation"
    ];

    internal static Task ShowPageAsync(this RaviaTestHost host, string page) => host.PickAsync("m10-page", Array.IndexOf(s_pages, page));

    /// <summary>Opens the dropdown and picks the entry at <paramref name="index"/>.</summary>
    internal static async Task PickAsync(this RaviaTestHost host, string key, int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        await host.TapAsync(UiTarget.ByKey(key));
        await host.SendKeyAsync(KeyCode.Home);
        for (int i = 0; i < index; i++) await host.SendKeyAsync(KeyCode.Down);
        await host.SendKeyAsync(KeyCode.Enter);

        // The list fades out.
        for (int i = 0; i < 30; i++) _ = host.AdvanceTime(1f / 60);
    }
}
