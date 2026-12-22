using System.Runtime.CompilerServices;
using Ravia.Controls;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>Lane C3b (M8a.2b) Pass 1: resizable horizontal/vertical <see cref="SplitView"/> and <see cref="ColorPicker"/> (MF3).</summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed partial class LaneCW3bSplitColorTests
{
    internal static string GoldenPath(string fileName, [CallerFilePath] string callerPath = "") =>
        Path.Combine(Path.GetDirectoryName(callerPath)!, "LaneCW3bGoldens", fileName);

    [Fact]
    public void SplitView_NonResizable_LayoutIdenticalToBaseline()
    {
        // Baseline captured from a7289eb (pre-C3b SplitView) with the identical scene: Resizable=false must not change a node.
        using RaviaTestHost<SplitScene> host = RaviaTestHost.Create(
            new SplitScene(),
            new RaviaTestHostOptions { LogicalWidth = 1280f, LogicalHeight = 800f });
        _ = host.PumpAndSettle();

        string json = host.DumpLayoutJson(indented: true);
        string path = GoldenPath("splitview-nonresizable.layout.json");
        Assert.True(File.Exists(path), $"Missing baseline layout fixture '{path}'.");
        Assert.Equal(StripVolatileMetrics(File.ReadAllText(path)), StripVolatileMetrics(json));
        Assert.Equal(18, host.GetFrameMetrics().NodeCount);
    }

    [Fact]
    public async Task SplitView_HorizontalVertical_ResizeClampCollapseKeys()
    {
        var scene = new SplitScene { Resizable = true, Collapsible = true };
        using RaviaTestHost<SplitScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 1280f, LogicalHeight = 800f });
        _ = host.PumpAndSettle();

        UiElementRef divider = (await host.FindByAriaLabelAsync("Resize side pane"))!;
        Assert.NotNull(divider);
        Assert.Equal(8f, divider.Bounds.Width, 1);
        Assert.Equal(320f, scene.SplitRef!.CurrentMasterExtent, 1);
        float cx = divider.Bounds.X + (divider.Bounds.Width * 0.5f);
        float cy = divider.Bounds.Y + 200f;
        Assert.Equal(CursorStyle.ResizeEw, host.Scene.ResolveCursor(host.Arena, cx, cy));

        // Drag +100 pt.
        Drag(host, cx, cy, cx + 100f, cy);
        Assert.Equal(420f, scene.MasterWidth, 1);
        Assert.Equal(1, scene.ResizeEnds);
        Assert.Equal(420f, scene.LastResizeEnd, 1);

        // Clamp to host − gutter − MinDetail.
        divider = (await host.FindByAriaLabelAsync("Resize side pane"))!;
        cx = divider.Bounds.X + 4f;
        Drag(host, cx, cy, 1270f, cy);
        Assert.Equal(1280f - 8f - 280f, scene.MasterWidth, 1);

        // Max clamp.
        scene.MaxMasterWidth = 600f;
        scene.MarkDirty();
        _ = host.PumpAndSettle();
        Assert.Equal(600f, scene.SplitRef.CurrentMasterExtent, 1);

        // Release below 0.5 × Min collapses.
        divider = (await host.FindByAriaLabelAsync("Resize side pane"))!;
        cx = divider.Bounds.X + 4f;
        Drag(host, cx, cy, 40f, cy);
        Assert.True(scene.Collapsed);
        Assert.Equal(0f, scene.SplitRef.CurrentMasterExtent, 1);

        // Keyboard: Enter restores, arrows step ±16 / Shift ±64, Home/End clamp.
        divider = (await host.FindByAriaLabelAsync("Resize side pane"))!;
        await host.TapAsync(UiTarget.At(divider.Bounds.X + 4f, cy));
        Assert.True((await host.FindByAriaLabelAsync("Resize side pane"))!.IsFocused);
        await host.SendKeyAsync(KeyCode.Enter);
        _ = host.PumpAndSettle();
        Assert.False(scene.Collapsed);
        float baseWidth = scene.SplitRef.CurrentMasterExtent;
        await host.SendKeyAsync(KeyCode.Right);
        _ = host.PumpAndSettle();
        Assert.Equal(Math.Min(600f, baseWidth + 16f), scene.MasterWidth, 1);
        await host.SendKeyAsync(KeyCode.Home);
        _ = host.PumpAndSettle();
        Assert.Equal(200f, scene.MasterWidth, 1);
        await host.SendKeyAsync(KeyCode.Right, KeyModifiers.Shift);
        _ = host.PumpAndSettle();
        Assert.Equal(264f, scene.MasterWidth, 1);
        await host.SendKeyAsync(KeyCode.Left);
        _ = host.PumpAndSettle();
        Assert.Equal(248f, scene.MasterWidth, 1);
        await host.SendKeyAsync(KeyCode.End);
        _ = host.PumpAndSettle();
        Assert.Equal(600f, scene.MasterWidth, 1);

        // Double-tap resets to the first-render size.
        divider = (await host.FindByAriaLabelAsync("Resize side pane"))!;
        await host.DoubleTapAsync(UiTarget.At(divider.Bounds.X + 4f, cy));
        _ = host.PumpAndSettle();
        Assert.Equal(320f, scene.MasterWidth, 1);

        // RTL mirrors Left/Right and pointer deltas for the horizontal axis.
        scene.Direction = TextDirection.Rtl;
        scene.MarkDirty();
        _ = host.PumpAndSettle();
        divider = (await host.FindByAriaLabelAsync("Resize side pane"))!;
        Assert.True(divider.Bounds.X > 640f, "RTL master pane sits on the right.");
        await host.TapAsync(UiTarget.At(divider.Bounds.X + 4f, cy));
        await host.SendKeyAsync(KeyCode.Left);
        _ = host.PumpAndSettle();
        Assert.Equal(336f, scene.MasterWidth, 1);
        divider = (await host.FindByAriaLabelAsync("Resize side pane"))!;
        cx = divider.Bounds.X + 4f;
        Drag(host, cx, cy, cx - 50f, cy);
        Assert.Equal(386f, scene.MasterWidth, 1);

        // Vertical orientation: master on top, ResizeNs, Up/Down step (Left/Right ignored).
        scene.Direction = TextDirection.Ltr;
        scene.Orientation = SplitOrientation.Vertical;
        scene.MasterWidth = 300f;
        scene.MaxMasterWidth = float.PositiveInfinity;
        scene.MarkDirty();
        _ = host.PumpAndSettle();
        UiElementRef vDivider = (await host.FindByAriaLabelAsync("Resize top pane"))!;
        Assert.Equal(1280f, vDivider.Bounds.Width, 1);
        Assert.Equal(8f, vDivider.Bounds.Height, 1);
        Assert.Equal(300f, vDivider.Bounds.Y, 1);
        const float Vx = 640f;
        float vy = vDivider.Bounds.Y + 4f;
        Assert.Equal(CursorStyle.ResizeNs, host.Scene.ResolveCursor(host.Arena, Vx, vy));
        Drag(host, Vx, vy, Vx, vy + 100f);
        Assert.Equal(400f, scene.MasterWidth, 1);
        Drag(host, Vx, vy + 100f, Vx, 790f);
        Assert.Equal(800f - 8f - 280f, scene.MasterWidth, 1);
        await host.TapAsync(UiTarget.At(Vx, (await host.FindByAriaLabelAsync("Resize top pane"))!.Bounds.Y + 4f));
        await host.SendKeyAsync(KeyCode.Up);
        _ = host.PumpAndSettle();
        Assert.Equal(512f - 16f, scene.MasterWidth, 1);
        await host.SendKeyAsync(KeyCode.Right);
        _ = host.PumpAndSettle();
        Assert.Equal(496f, scene.MasterWidth, 1);
        Assert.Empty(host.RunVisualLint(new VisualLintOptions { Rules = VisualLintRule.All }).Violations);
    }

    [Fact]
    public async Task SplitView_InvertedClamp_FallsBackToMin_AndTouchGutterIs44()
    {
        var scene = new SplitScene { Resizable = true, MinMasterWidth = 300f, MinDetailWidth = 900f };
        using RaviaTestHost<SplitScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 1100f, LogicalHeight = 800f, InputModality = InputModality.Touch });
        _ = host.PumpAndSettle();
        Assert.Equal(300f, scene.SplitRef!.ResolveMaxExtent(), 1);
        Assert.Equal(300f, scene.SplitRef.ClampExtent(900f), 1);
        Assert.Equal(300f, scene.SplitRef.ClampExtent(float.NaN), 1);
        UiElementRef? divider = await host.FindByAriaLabelAsync("Resize side pane");
        Assert.NotNull(divider);
        Assert.Equal(44f, divider!.Bounds.Width, 1);
        Assert.False(scene.SplitRef.IsResizing);
    }

    internal static void Drag<TScene>(RaviaTestHost<TScene> host, float x0, float y0, float x1, float y1, int steps = 6)
        where TScene : RaviaComponent
    {
        host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x0, y0, PointerButton.Primary));
        _ = host.Pump();
        for (int i = 1; i <= steps; i++)
        {
            float t = i / (float)steps;
            host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, x0 + ((x1 - x0) * t), y0 + ((y1 - y0) * t), PointerButton.Primary));
            _ = host.Pump();
        }

        host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x1, y1, PointerButton.Primary));
        _ = host.PumpAndSettle();
    }

    private static string StripVolatileMetrics(string json)
    {
        int start = json.IndexOf("\"metrics\"", StringComparison.Ordinal);
        if (start < 0)
        {
            return json;
        }

        int end = json.IndexOf('}', start);
        return string.Concat(json.AsSpan(0, start), json.AsSpan(end + 1));
    }

    internal sealed class SplitScene : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_master = static (o, ref b, id, _) => ((SplitScene)o).RenderPane(ref b, "Master pane"u8, 6);
        private static readonly RenderFragmentDelegate s_detail = static (o, ref b, id, _) => ((SplitScene)o).RenderPane(ref b, "Detail pane"u8, 3);
        private static readonly RaviaCallbackDelegate<float> s_onWidth = static (o, v) =>
        {
            var s = (SplitScene)o;
            s.MasterWidth = v;
            s.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<float> s_onResizeEnd = static (o, v) =>
        {
            var s = (SplitScene)o;
            s.ResizeEnds++;
            s.LastResizeEnd = v;
        };

        private static readonly RaviaCallbackDelegate<bool> s_onCollapsed = static (o, v) =>
        {
            var s = (SplitScene)o;
            s.Collapsed = v;
            s.StateHasChanged();
        };

        public bool Resizable { get; set; }
        public bool Collapsible { get; set; }
        public SplitOrientation Orientation { get; set; }
        public float MasterWidth { get; set; } = 320f;
        public float MinMasterWidth { get; set; } = 200f;
        public float MaxMasterWidth { get; set; } = float.PositiveInfinity;
        public float MinDetailWidth { get; set; } = 280f;
        public bool Collapsed { get; set; }
        public TextDirection Direction { get; set; } = TextDirection.Ltr;
        public int ResizeEnds { get; private set; }
        public float LastResizeEnd { get; private set; }
        public SplitView? SplitRef { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            using (b.PushDirection(Direction))
            {
                Style root = Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Percent(100f),
                    Direction = FlexDirection.Column,
                    Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
                };
                _ = b.OpenBox(in root);
                if (!b.TryGetChild(selfId, 1u, 0u, out SplitView? split, out ComponentId splitId))
                {
                    split = new SplitView();
                    splitId = b.MountChild(selfId, 1u, 0u, split);
                }

                SplitRef = split;
                split.HasDetail = true;
                split.MasterWidth = MasterWidth;
                split.Master = new RenderFragment(this, selfId, s_master);
                split.Detail = new RenderFragment(this, selfId, s_detail);
                if (Resizable)
                {
                    split.Resizable = true;
                    split.Collapsible = Collapsible;
                    split.Orientation = Orientation;
                    split.MinMasterWidth = MinMasterWidth;
                    split.MaxMasterWidth = MaxMasterWidth;
                    split.MinDetailWidth = MinDetailWidth;
                    split.IsMasterCollapsed = Collapsed;
                    split.MasterWidthChanged = new RaviaCallback<float>(this, s_onWidth);
                    split.OnResizeEnd = new RaviaCallback<float>(this, s_onResizeEnd);
                    split.IsMasterCollapsedChanged = new RaviaCallback<bool>(this, s_onCollapsed);
                }

                b.RenderChild(split, splitId, paramsChanged: true, forceRender: true);
                b.CloseBox();
            }
        }

        private void RenderPane(scoped ref FrameBuilder b, ReadOnlySpan<byte> title, int rows)
        {
            Style col = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                GapRow = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.OpenBox(in col);
            Style t = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in t, title);
            for (int i = 0; i < rows; i++)
            {
                Style row = Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Px(28f),
                    Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                };
                _ = b.Box(in row);
            }

            b.CloseBox();
        }
    }
}
