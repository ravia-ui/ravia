using Ravia.Tests;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>
/// Android may call a listener after it was removed, because the call was already queued or copied into a list. If the C#
/// listener was disposed by then, Java and .NET call each other until the stack overflows and the process aborts. These
/// listeners must therefore be dropped without <c>Dispose</c> and ignore late calls. The Android projects cannot run here,
/// so the source is checked.
/// </summary>
public sealed class AndroidListenerLifetimeTests
{
    [Fact]
    public void VideoImageListener_IsNeverDisposed() =>
        AssertLateListener("Ravia.Video.Android/AndroidMediaVideoPlayer.cs", "_imageListener");

    [Fact]
    public void CameraListener_IsNeverDisposed() =>
        AssertLateListener("Ravia.Camera.Android/AndroidCameraService.cs", "_nativeCallback");

    [Theory]
    [InlineData("Ravia.Host.Android.Core/AndroidExternalTextureSurface.cs", "_listener")]
    [InlineData("Ravia.Host.Android.Core/AndroidChoreographerDriver.cs", "_callback")]
    [InlineData("Ravia.Host.Android.Core/RaviaView.cs", "_activityCallbacks")]
    [InlineData("Ravia.Host.Android.Core/AndroidRaviaActivity.cs", "_backInvokedCallback")]
    public void ListenerThatMayBeCalledLate_IsNeverDisposed(string file, string field) =>
        AssertLateListener(file, field);

    private static void AssertLateListener(string file, string field)
    {
        string source = Read(file);

        Assert.Matches($@"\b{field}\b", source);
        Assert.DoesNotMatch($@"\b{field}\b( as IDisposable\))?[?!]?\.Dispose\(", source);
    }

    /// <summary>
    /// A disposed view stays in its parent, which may be looping over its children or counting them. Android can still call it,
    /// so it needs the constructor that recreates its .NET object.
    /// </summary>
    [Fact]
    public void DisposedRaviaView_LeavesItsParentAlone_AndSurvivesLateCalls()
    {
        string source = Read("Ravia.Host.Android.Core/RaviaView.cs");
        string dispose = source[source.IndexOf("void Dispose(bool disposing)", StringComparison.Ordinal)..];

        // RemoveAllViews would tell children that are already detached a second time.
        Assert.InRange(dispose.IndexOf("RemoveViewAt(i);", StringComparison.Ordinal), 0, dispose.IndexOf(".Dispose();", StringComparison.Ordinal));
        Assert.DoesNotContain("RemoveAllViews", source, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\.RemoveView(InLayout)?\(this\)", source);
        Assert.Matches(@"RaviaView\(IntPtr handle, JniHandleOwnership transfer\)\s*: base\(handle, transfer\) => _disposedFlag = 1;", source);
        Assert.Contains("State => _runtime?.State ?? RaviaEmbeddedState.Disposed;", source, StringComparison.Ordinal);
        Assert.Contains("_disposedFlag) == 0 && AndroidVulkanSurfaceView.FilterKey(Controller, e)", source, StringComparison.Ordinal);
    }

    /// <summary>A <c>PositionChanged</c> handler may dispose the player, after which it can no longer schedule a tick.</summary>
    [Fact]
    public void AudioPlayer_SchedulesTheNextTickBeforeCallingTheApp()
    {
        string source = Read("Ravia.Audio.Android/AndroidAudioPlayer.cs");
        string run = source[source.IndexOf("public void Run()", StringComparison.Ordinal)..source.IndexOf("void Dispose(bool disposing)", StringComparison.Ordinal)];

        int post = run.IndexOf("_handler.PostDelayed(", StringComparison.Ordinal);
        Assert.InRange(post, 0, run.IndexOf("PositionChanged?.Invoke(", StringComparison.Ordinal));
        Assert.Equal(post, run.LastIndexOf("_handler.PostDelayed(", StringComparison.Ordinal));
    }

    private static string Read(string file) => File.ReadAllText(Path.Combine(LaneDW3aTestSupport.LocateRepoRoot(), "src", file));
}
