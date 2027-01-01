using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>M6c2aPackagingAndHotReloadTests</c> cases, used by more than one suite.</summary>
internal static class M6c2aPackagingAndHotReloadTestsSupport
{
    internal sealed class MockFrameRenderer : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RenderFrame(FrameArena arena) => new(1, arena.NodeCount, 1, 64);
        public RaviaRenderStats RedrawCached() => new(1, 2, 1, 64);
    }
}
