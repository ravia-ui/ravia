using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.LaneEW1AssetsAndGoldenFontTestsSupport;

namespace Ravia.Rendering.Tests;

[Collection("M4d1DiagnosticsNonParallel")]
public sealed class LaneEW1AssetsAndGoldenFontTests
{
    // ── Must-Fail #7: Collectible ALC unload survival & >2048 MaxNodeExts memoization safety ───────

    [Fact]
    public void RaviaGoldenFont_SurvivesCollectibleAlcUnloadAndDenseMaxNodeExtsWithoutDisablingMemoization()
    {
        ushort goldenId = RaviaGoldenFont.EnsureRegistered();

        using Stream? regStream = typeof(RaviaGoldenFont).Assembly.GetManifestResourceStream(RaviaGoldenFont.RegularResourceName);
        Assert.NotNull(regStream);
        byte[] fontBytes;
        using (var ms = new MemoryStream())
        {
            regStream.CopyTo(ms);
            fontBytes = ms.ToArray();
        }

        // Measure baseline width before collectible ALC load/unload
        float baselineWidth;
        using (var beforeHost = RaviaTestHost.Create(new TypographyProbeComponent(0)))
        {
            baselineWidth = FindByTestId(beforeHost.GetTree(), "probe-bold").Bounds.Width;
        }

        long removalBefore = RaviaFontRegistry.RemovalEpoch;
        WeakReference alcWeak = RegisterAndUnloadCollectibleAlcFont(fontBytes);
        for (int g = 0; g < 6 && alcWeak.IsAlive; g++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(alcWeak.IsAlive, "Collectible ALC must unload cleanly without being rooted by RaviaGoldenFont.");
        Assert.True(RaviaFontRegistry.RemovalEpoch > removalBefore);

        // New and existing contexts must automatically resync RaviaGoldenSans after RemovalEpoch bump!
        using (var afterHost = RaviaTestHost.Create(new TypographyProbeComponent(0)))
        {
            float afterWidth = FindByTestId(afterHost.GetTree(), "probe-bold").Bounds.Width;
            Assert.Equal(baselineWidth, afterWidth, precision: 2);
        }

        // >2048 text nodes (> FrameArena.MaxNodeExts) must NOT trip FrameBuilder.Truncated or disable child memoization!
        var denseRoot = new DenseTextMemoRootComponent(textCount: 2150);
        using var denseHost = RaviaTestHost.Create(denseRoot);
        Assert.Equal(1, denseRoot.Child.RenderCount);
        Assert.Equal((uint)FrameArena.MaxNodeExts, denseHost.Arena.NodeExtCount);

        // Dirty ONLY the parent counter and step Frame 2: memoized child MUST NOT re-render (RenderCount stays 1)!
        denseRoot.BumpParentOnly();
        _ = denseHost.Pump();
        Assert.Equal(2, denseRoot.ParentRenderCount);
        Assert.Equal(1, denseRoot.Child.RenderCount);
        Assert.True(denseHost.Arena.TryGetNodeExt(denseRoot.Child.LastTextNodeIndex, out NodeExt memoChildExt));
        Assert.Equal(goldenId, memoChildExt.FontFamilyId);
    }

    // ── Must-Fail #8: 0 B steady-state GC allocation invariant with UseDeterministicTestFont = true ─

    [Fact]
    public void RaviaTestHost_WithDeterministicGoldenFont_AllocatesZeroBytesInSteadyStateFrames()
    {
        var root = new ZeroGcGoldenSceneComponent();
        using var host = RaviaTestHost.Create(root, new RaviaTestHostOptions
        {
            LogicalWidth = 640f,
            LogicalHeight = 480f,
            DpiScale = 2f,
            UseDeterministicTestFont = true,
        });

        host.AssertIdleZeroRenders();
        host.AssertSteadyStateZeroGc(warmupFrames: 4, measuredFrames: 30, label: "GoldenFont dirty re-render");

        bool dark = false;
        host.AssertZeroGc(
            h =>
            {
                dark = !dark;
                _ = h.SetTheme(dark ? ThemePalettes.Dark : ThemePalettes.Light);
            },
            warmupFrames: 4,
            measuredFrames: 20,
            label: "GoldenFont O(1) theme swap");

        host.AssertZeroGc(
            h =>
            {
                root.BumpTick();
                _ = h.Pump();
            },
            warmupFrames: 4,
            measuredFrames: 20,
            label: "GoldenFont memoized child + interpolated UTF-8 + TextArea/TextInput render");

        // Focus <TextInput> (non-empty value) and measure live caret Left/Right movement under 0 B GC
        ClickAt(host, FindByTestId(host.GetTree(), "zerogc-input").Bounds);

        bool moveLeft = true;
        host.AssertZeroGc(
            h =>
            {
                KeyCode key = moveLeft ? KeyCode.Left : KeyCode.Right;
                moveLeft = !moveLeft;
                _ = h.Controller.HandleKeyDown(key, KeyModifiers.None, isRepeat: false);
                _ = h.Pump();
            },
            warmupFrames: 4,
            measuredFrames: 20,
            label: "GoldenFont focused <TextInput> caret Left/Right measurement");

        // Focus <TextArea> (multi-line with empty '\n\n' line) and measure live caret Up/Down updates under 0 B GC
        ClickAt(host, FindByTestId(host.GetTree(), "zerogc-textarea").Bounds);

        bool moveDown = true;
        host.AssertZeroGc(
            h =>
            {
                KeyCode key = moveDown ? KeyCode.Down : KeyCode.Up;
                moveDown = !moveDown;
                _ = h.Controller.HandleKeyDown(key, KeyModifiers.None, isRepeat: false);
                _ = h.Pump();
            },
            warmupFrames: 4,
            measuredFrames: 20,
            label: "GoldenFont focused <TextArea> multiline caret Up/Down measurement");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RegisterAndUnloadCollectibleAlcFont(byte[] ttfBytes)
    {
        var alc = new AssemblyLoadContext("LaneEW1TempFontAlc", isCollectible: true);
        var weak = new WeakReference(alc, trackResurrection: true);
        _ = RaviaFontRegistry.RegisterBytes("TempCollectibleFontFamily", ttfBytes, ownerAlc: alc);
        alc.Unload();
        return weak;
    }

    private sealed class DenseTextMemoRootComponent(int textCount) : RaviaComponent
    {
        private readonly int _textCount = textCount;
        private int _tick;

        public MemoizedLeafChildComponent Child { get; } = new();
        public int ParentRenderCount { get; private set; }

        public void BumpParentOnly()
        {
            _tick++;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            ParentRenderCount++;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            Style txt = Style.Default with
            {
                FontSize = 10f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };

            _ = b.OpenCol(in root, selfId.Value, 1u);
            if (!b.TryGetChild(selfId, callSiteId: 2u, stableKey: 2u, out MemoizedLeafChildComponent? child, out ComponentId childId))
            {
                child = Child;
                childId = b.MountChild(selfId, callSiteId: 2u, stableKey: 2u, child);
            }

            b.RenderChild(child, childId, paramsChanged: false);
            _ = b.Text(in txt, $"Tick: {_tick}", selfId.Value, 3u);

            for (int i = 0; i < _textCount; i++)
            {
                _ = b.Text(in txt, "x"u8, selfId.Value, (uint)(100 + i));
            }

            b.CloseCol();
        }
    }
}
