using Xunit;

namespace Ravia.Tools.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW3cRaviaViewAndZeroGcTests
{
    // ---- MF #8 ----

    [Fact]
    public void PackageBoundaries_ZeroAndroidXZeroSentryZeroMauiControls_AndFileSizeBudget()
    {
        string repoRoot = FindRepoRoot();

        string[] csprojPaths =
        [
            "src/Ravia.Bridge/Ravia.Bridge.csproj",
            "src/Ravia/Ravia.csproj",
            "src/Ravia.Host/Ravia.Host.csproj",
            "src/Ravia.Host.iOS/Ravia.Host.iOS.csproj",
            "src/Ravia.Host.Android/Ravia.Host.Android.csproj",
            "src/Ravia.Host.Android.Core/Ravia.Host.Android.Core.csproj",
            "src/Ravia.Video.Android/Ravia.Video.Android.csproj",
            "src/Ravia.Audio.Android/Ravia.Audio.Android.csproj",
        ];

        string[] forbiddenTokens = ["Sentry", "AndroidX", "Media3", "ExoPlayer", "Microsoft.Maui.Controls"];

        for (int i = 0; i < csprojPaths.Length; i++)
        {
            string full = Path.Combine(repoRoot, csprojPaths[i]);
            Assert.True(File.Exists(full), $"Expected project file: {full}");
            string xml = File.ReadAllText(full);
            for (int j = 0; j < forbiddenTokens.Length; j++)
            {
                // Ignore descriptive prose inside <Description>...</Description>; inspect package/project references.
                string withoutDescription = StripDescriptionElement(xml);
                Assert.DoesNotContain(forbiddenTokens[j], withoutDescription, StringComparison.OrdinalIgnoreCase);
            }
        }

        // Verify every D3c new/modified non-test source file is strictly <= 1,000 lines.
        string[] d3cSourceFiles =
        [
            "src/Ravia.Bridge/IRestorationState.cs",
            "src/Ravia.Bridge/RaviaRestorationCodec.cs",
            "src/Ravia.Bridge/HostRestorationState.cs",
            "src/Ravia.Bridge/IBackgroundTasks.cs",
            "src/Ravia.Bridge/IRaviaCrashReporter.cs",
            "src/Ravia.Bridge/UnsupportedBridge.D3c.cs",
            "src/Ravia.Bridge/InMemoryBridge.D3c.cs",
            "src/Ravia.Bridge/RaviaBridgeServices.cs",
            "src/Ravia.Bridge/RaviaBridgeServices.Registry.cs",
            "src/Ravia.Bridge/InMemoryBridge.cs",
            "src/Ravia/App/RaviaAppBuilder.cs",
            "src/Ravia/App/IRaviaPlugin.cs",
            "src/Ravia/Components/ComponentHost.Diagnostics.cs",
            "src/Ravia/Controls/ScrollRestoration.cs",
            "src/Ravia.Navigation/NavigationController.cs",
            "src/Ravia.Navigation/ShellNavigationController.cs",
            "src/Ravia.Navigation/NavigationRestoration.cs",
            "src/Ravia.Audio/AudioInterfaces.cs",
            "src/Ravia.Audio/NowPlayingBinder.cs",
            "src/Ravia.Audio/AndroidMediaSessionMapping.cs",
            "src/Ravia.Audio.Android/AndroidAudioService.cs",
            "src/Ravia.Audio.Android/AndroidNowPlaying.cs",
            "src/Ravia.Audio.Android/RaviaMediaPlaybackService.cs",
            "src/Ravia.Host/RaviaUiSynchronizationContext.cs",
            "src/Ravia.Host/Crash/RaviaCrashHookInstaller.cs",
            "src/Ravia.Host/FrameLoopController.cs",
            "src/Ravia.Host/FrameLoopController.CrashHooks.cs",
            "src/Ravia.Host/Embedded/RaviaViewOptions.cs",
            "src/Ravia.Host/Embedded/RaviaEmbeddedRuntime.cs",
            "src/Ravia.Host.MacOS/Bridge/MacOsBackgroundTasks.cs",
            "src/Ravia.Host.MacOS/Bridge/MacOsRestorationHostSource.cs",
            "src/Ravia.Host.MacOS/Bridge/MacOsBridge.cs",
            "src/Ravia.Host.MacOS/MacOsBridgeBuilderExtensions.cs",
            "src/Ravia.Host.MacOS/MacOsWindowManager.cs",
            "src/Ravia.Host.MacOS/MacOsEmbeddedMetalView.cs",
            "src/Ravia.Host.MacOS/MacOsEmbeddedMetalView.Input.cs",
            "src/Ravia.Host.MacOS/MacOsEmbeddedMetalView.Ime.cs",
            "src/Ravia.Host.MacOS/RaviaView.cs",
            "src/Ravia.Host.iOS/IosRestorationHostSource.cs",
            "src/Ravia.Host.iOS/IosBackgroundTasks.cs",
            "src/Ravia.Host.iOS/IosRaviaAppDelegate.Lifecycle.cs",
            "src/Ravia.Host.iOS/IosRaviaAppDelegate.cs",
            "src/Ravia.Host.iOS/IosRaviaSceneDelegate.cs",
            "src/Ravia.Host.iOS/IosBridgeAdapters.cs",
            "src/Ravia.Host.iOS/RaviaView.cs",
            "src/Ravia.Host.Android.Core/AndroidRestorationHostSource.cs",
            "src/Ravia.Host.Android.Core/AndroidBackgroundTasks.cs",
            "src/Ravia.Host.Android.Core/RaviaBackgroundJobService.cs",
            "src/Ravia.Host.Android.Core/AndroidRaviaActivity.Restoration.cs",
            "src/Ravia.Host.Android.Core/AndroidRaviaActivity.cs",
            "src/Ravia.Host.Android.Core/AndroidBridgeAdapters.cs",
            "src/Ravia.Host.Android/AndroidAppBuilderExtensions.cs",
            "src/Ravia.Host.Android/TypeForwarders.cs",
            "src/Ravia.Video.Android/AndroidVideoPlugin.cs",
            "src/Ravia.Video.Android/AndroidMediaVideoPlayer.cs",
            "src/Ravia.Host.Android.Core/AndroidVulkanSurfaceView.cs",
            "src/Ravia.Host.Android.Core/RaviaView.cs",
        ];

        for (int i = 0; i < d3cSourceFiles.Length; i++)
        {
            string full = Path.Combine(repoRoot, d3cSourceFiles[i]);
            Assert.True(File.Exists(full), $"Expected D3c source file: {full}");
            int lineCount = File.ReadLines(full).Count();
            Assert.True(lineCount <= 1000, $"File '{d3cSourceFiles[i]}' has {lineCount} lines (exceeds 1,000-line modular limit).");
        }
    }

    private static string StripDescriptionElement(string xml)
    {
        int start = xml.IndexOf("<Description>", StringComparison.OrdinalIgnoreCase);
        int end = xml.IndexOf("</Description>", StringComparison.OrdinalIgnoreCase);
        if (start >= 0 && end > start)
        {
            return xml[..start] + xml[(end + "</Description>".Length)..];
        }

        return xml;
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Could not locate RaviaUi.slnx root directory.");
    }
}
