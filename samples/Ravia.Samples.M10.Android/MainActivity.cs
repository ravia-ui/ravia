using Android.Content.PM;
using Ravia.Host;
using Ravia.Host.Android;
using Ravia.Samples.M10.Shared;

namespace Ravia.Samples.M10.Android;

/// <summary>Bare net11.0-android activity booting the shared M10 route switcher (pre-wave seams, projected wireframes, creating a scene, 1,000 meshes).</summary>
[Activity(
    Label = "Ravia M10",
    Theme = "@android:style/Theme.Material.NoActionBar",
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
    /// omit the last one; the seam route needs every viewport resident (Ravia.Three scene targets have their own 80 MiB mobile budget).
    /// </summary>
    protected override ulong MaxViewportBytes => 64UL * 1024 * 1024;

    /// <inheritdoc />
    protected override IRaviaScene CreateScene()
    {
        SciFiHelmet.Locate = () => HelmetFile.Unpack(ApplicationContext!);
        HelmetRun.Prepare(this);
        return new ComponentScene<M10Routes>(new M10Routes { VideoFactory = AndroidRaviaVideo.CreateDefaultFactory(this) });
    }
}
