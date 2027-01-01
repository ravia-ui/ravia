namespace Ravia.Tests;

/// <summary>Helpers of the <c>VideoAndNativeHostTests</c> cases, used by more than one suite.</summary>
internal static class VideoAndNativeHostTestsSupport
{
    internal sealed class SinglePlayerFactory(IVideoPlayer player) : IVideoPlayerFactory
    {
        public IVideoPlayer CreatePlayer(string? source, bool drmProtected) => player;
    }
}
