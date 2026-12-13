using Android.Content.PM;
using Ravia.Host;
using Ravia.Host.Android;
using Ravia.Samples.M10.Shared;

namespace Ravia.Samples.M10.Android;

/// <summary>Bare net11.0-android activity booting the shared M10 pre-wave seams page.</summary>
[Activity(
    Label = "Ravia M10",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation |
                           ConfigChanges.ScreenSize |
                           ConfigChanges.KeyboardHidden |
                           ConfigChanges.UiMode |
                           ConfigChanges.ScreenLayout |
                           ConfigChanges.SmallestScreenSize |
                           ConfigChanges.Density)]
public sealed class MainActivity : AndroidRaviaActivity
{
    /// <summary>
    /// Four viewports (two 4x MSAA, one with depth) at 3x scale exceed the 32 MiB mobile default, which would
    /// omit the last one; the seam page needs every viewport resident.
    /// </summary>
    protected override ulong MaxViewportBytes => 64UL * 1024 * 1024;

    /// <inheritdoc />
    protected override IRaviaScene CreateScene() => new ComponentScene<PrewaveSeams>(new PrewaveSeams());
}
