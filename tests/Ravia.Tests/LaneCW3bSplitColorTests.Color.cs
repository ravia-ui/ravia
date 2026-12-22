using Ravia.Controls;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

public sealed partial class LaneCW3bSplitColorTests
{
    [Fact]
    public void RgbaColor_RoundTripAll_RgbHsvAndHex()
    {
        // RGB → HSV → RGB is byte-exact for every 24-bit color (bytes are the source of truth).
        long hsvBad = 0;
        long hexBad = 0;
        Parallel.For(0, 256, r =>
        {
            long localHsv = 0;
            long localHex = 0;
            Span<byte> buf = stackalloc byte[9];
            for (int g = 0; g < 256; g++)
            {
                for (int bl = 0; bl < 256; bl++)
                {
                    var c = new RgbaColor((byte)r, (byte)g, (byte)bl);
                    c.ToHsv(out float h, out float s, out float v);
                    if (RgbaColor.FromHsv(h, s, v) != c)
                    {
                        localHsv++;
                    }

                    // Hex: alpha ∈ {0, 128, 255} with alpha, plus the 6-digit form.
                    for (int ai = 0; ai < 3; ai++)
                    {
                        RgbaColor ca = c with { A = ai == 0 ? (byte)0 : ai == 1 ? (byte)128 : (byte)255 };
                        int len = ca.FormatHex(buf, includeAlpha: true);
                        if (len != 9 || !RgbaColor.TryParseHex(buf[..len], out RgbaColor parsed) || parsed != ca)
                        {
                            localHex++;
                        }
                    }

                    int len6 = c.FormatHex(buf, includeAlpha: false);
                    if (len6 != 7 || !RgbaColor.TryParseHex(buf[..len6], out RgbaColor p6) || p6 != c)
                    {
                        localHex++;
                    }
                }
            }

            Interlocked.Add(ref hsvBad, localHsv);
            Interlocked.Add(ref hexBad, localHex);
        });
        Assert.Equal(0, hsvBad);
        Assert.Equal(0, hexBad);

        Span<byte> one = stackalloc byte[9];
        for (int a = 0; a < 256; a++)
        {
            var c = new RgbaColor(0x12, 0x34, 0x56, (byte)a);
            int len = c.FormatHex(one, includeAlpha: true);
            Assert.True(RgbaColor.TryParseHex(one[..len], out RgbaColor parsed));
            Assert.Equal(c, parsed);
            Assert.Equal(c, RgbaColor.FromRgba8(c.ToRgba8()));
        }

        Assert.True(RgbaColor.TryParseHex(" #abc ".AsSpan(), out RgbaColor shortForm));
        Assert.Equal(new RgbaColor(0xAA, 0xBB, 0xCC), shortForm);
        Assert.True(RgbaColor.TryParseHex("abcd"u8, out RgbaColor shortAlpha));
        Assert.Equal(new RgbaColor(0xAA, 0xBB, 0xCC, 0xDD), shortAlpha);
        Assert.False(RgbaColor.TryParseHex("#12345"u8, out _));
        Assert.False(RgbaColor.TryParseHex("#GG0000"u8, out _));
        Assert.False(RgbaColor.TryParseHex("#ÄÄ0000".AsSpan(), out _));
        Assert.Equal(0, new RgbaColor(1, 2, 3).FormatHex(stackalloc byte[4], includeAlpha: false));
        Assert.Equal(new RgbaColor(255, 0, 0), RgbaColor.FromHsv(360f, 1f, 1f));
        Assert.Equal(new RgbaColor(0, 0, 0), RgbaColor.FromHsv(float.NaN, float.NaN, float.NaN));
        Assert.Equal(ColorToken.FromHexRgba(0x112233FFu), new RgbaColor(0x11, 0x22, 0x33).ToColorToken());
        Assert.InRange(ColorPicker.CheckerCellSize(2000f, 40f), 8, 512);
    }

    [Fact]
    public async Task ColorPicker_SvGolden_RoundTripAll_PhysicalAxes()
    {
        var scene = new ColorScene { Value = new RgbaColor(255, 0, 0) };
        using RaviaTestHost<ColorScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 320f, LogicalHeight = 300f });
        _ = host.PumpAndSettle();

        bool update = string.Equals(Environment.GetEnvironmentVariable(ImageDiffer.UpdateGoldensEnvVar), "1", StringComparison.Ordinal);
        var diff = new GoldenDiffOptions { MaxChannelDelta = 4, UpdateMode = update ? true : null };
        await host.SetThemeAsync(RaviaThemeMode.Light);
        _ = host.PumpAndSettle();
        _ = await host.AssertMatchesGoldenAsync(GoldenPath("color-sv-light.png"), diff);

        // Pixel samples at the SV square corners (inset past the 6 pt radius): white, red, black, black.
        UiElementRef sv = (await host.FindByAriaLabelAsync("Saturation and brightness"))!;
        RgbaImage shot = await host.CaptureScreenshotAsync();
        AssertPixel(shot, sv.Bounds.X + 8f, sv.Bounds.Y + 8f, 255, 255, 255, tolerance: 24);
        AssertPixel(shot, sv.Bounds.X + sv.Bounds.Width - 8f, sv.Bounds.Y + 8f, 255, 0, 0, tolerance: 24);
        AssertPixel(shot, sv.Bounds.X + 8f, sv.Bounds.Y + sv.Bounds.Height - 8f, 0, 0, 0, tolerance: 24);
        AssertPixel(shot, sv.Bounds.X + sv.Bounds.Width - 8f, sv.Bounds.Y + sv.Bounds.Height - 8f, 0, 0, 0, tolerance: 24);

        await host.SetThemeAsync(RaviaThemeMode.Dark);
        _ = host.PumpAndSettle();
        _ = await host.AssertMatchesGoldenAsync(GoldenPath("color-sv-dark.png"), diff);

        await host.SetThemeAsync(RaviaThemeMode.Light);
        scene.Value = RgbaColor.FromHsv(200f, 0.6f, 0.8f);
        scene.MarkDirty();
        _ = host.PumpAndSettle();
        _ = await host.AssertMatchesGoldenAsync(GoldenPath("color-hue-light.png"), diff);

        // Physical axes under RTL: tapping 25 % across sets S ≈ 0.25 and hue ≈ 90°; Right raises S and hue.
        scene.Direction = TextDirection.Rtl;
        scene.Value = new RgbaColor(255, 0, 0);
        scene.MarkDirty();
        _ = host.PumpAndSettle();
        sv = (await host.FindByAriaLabelAsync("Saturation and brightness"))!;
        await host.TapAsync(UiTarget.At(sv.Bounds.X + (sv.Bounds.Width * 0.25f), sv.Bounds.Y + (sv.Bounds.Height * 0.5f)));
        _ = host.PumpAndSettle();
        ColorPicker picker = scene.PickerRef!;
        Assert.InRange(picker.CurrentSaturation, 0.22f, 0.28f);
        Assert.InRange(picker.CurrentBrightness, 0.47f, 0.53f);
        float s0 = picker.CurrentSaturation;
        await host.SendKeyAsync(KeyCode.Right);
        _ = host.PumpAndSettle();
        Assert.True(picker.CurrentSaturation > s0, "Right raises saturation (physical) under RTL.");
        await host.SendKeyAsync(KeyCode.Up, KeyModifiers.Shift);
        _ = host.PumpAndSettle();
        Assert.InRange(picker.CurrentBrightness, 0.59f, 0.61f);
        Assert.True(scene.Commits >= 2);

        UiElementRef hue = (await host.FindByAriaLabelAsync("Hue"))!;
        await host.TapAsync(UiTarget.At(hue.Bounds.X + (hue.Bounds.Width * 0.25f), hue.Bounds.Y + (hue.Bounds.Height * 0.5f)));
        _ = host.PumpAndSettle();
        Assert.InRange(picker.CurrentHue, 86f, 94f);
        float h0 = picker.CurrentHue;
        await host.SendKeyAsync(KeyCode.Right);
        _ = host.PumpAndSettle();
        Assert.Equal(MathF.Round(h0) + 1f, picker.CurrentHue, 0.01f);

        // Hue is preserved at S = 0 (greys) and V = 0 (black).
        await host.SendKeyAsync(KeyCode.End);
        _ = host.PumpAndSettle();
        Assert.Equal(359f, picker.CurrentHue, 0.01f);
        sv = (await host.FindByAriaLabelAsync("Saturation and brightness"))!;
        await host.TapAsync(UiTarget.At(sv.Bounds.X + 2f, sv.Bounds.Y + (sv.Bounds.Height * 0.5f)));
        _ = host.PumpAndSettle();
        Assert.Equal(0f, picker.CurrentSaturation, 0.02f);
        await host.SendKeyAsync(KeyCode.Home);
        _ = host.PumpAndSettle();
        Assert.Equal(0f, picker.CurrentSaturation);
        Assert.Equal(359f, picker.CurrentHue, 0.01f);
        Assert.Equal(scene.Value.R, scene.Value.G);
        scene.Value = new RgbaColor(10, 10, 10);
        scene.MarkDirty();
        _ = host.PumpAndSettle();
        Assert.Equal(359f, picker.CurrentHue, 0.01f);

        // Alpha strip: Home → 0, End → 255, arrows ±1 %.
        UiElementRef alpha = (await host.FindByAriaLabelAsync("Opacity"))!;
        await host.TapAsync(UiTarget.At(alpha.Bounds.X + (alpha.Bounds.Width * 0.5f), alpha.Bounds.Y + (alpha.Bounds.Height * 0.5f)));
        _ = host.PumpAndSettle();
        Assert.InRange(scene.Value.A, 120, 136);
        await host.SendKeyAsync(KeyCode.Home);
        _ = host.PumpAndSettle();
        Assert.Equal(0, scene.Value.A);
        await host.SendKeyAsync(KeyCode.Right, KeyModifiers.Shift);
        _ = host.PumpAndSettle();
        Assert.Equal(26, scene.Value.A);
        await host.SendKeyAsync(KeyCode.End);
        _ = host.PumpAndSettle();
        Assert.Equal(255, scene.Value.A);
        Assert.Empty(host.RunVisualLint(new VisualLintOptions { Rules = VisualLintRule.All }).Violations);
    }

    [Fact]
    public async Task ColorPicker_HexRgbSwatches_AndCompactPopover()
    {
        var scene = new ColorScene
        {
            Value = new RgbaColor(0x25, 0x63, 0xEB),
            ShowRgb = true,
            Swatches = [new RgbaColor(0xEF, 0x44, 0x44), new RgbaColor(0x10, 0xB9, 0x81, 0x80)],
        };
        using RaviaTestHost<ColorScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 360f, LogicalHeight = 420f });
        _ = host.PumpAndSettle();

        // Hex submit parses and commits; invalid text reverts.
        UiElementRef hex = (await host.FindByAriaLabelAsync("Hex color"))!;
        await host.EnterTextAsync(hex, "#00FF00", clearExisting: true);
        _ = host.PumpAndSettle();
        await host.SendKeyAsync(KeyCode.Enter);
        _ = host.PumpAndSettle();
        Assert.Equal(new RgbaColor(0, 255, 0, 255), scene.Value);
        int commits = scene.Commits;
        await host.EnterTextAsync(hex, "zz", clearExisting: true);
        await host.SendKeyAsync(KeyCode.Enter);
        _ = host.PumpAndSettle();
        Assert.Equal(new RgbaColor(0, 255, 0, 255), scene.Value);
        Assert.Equal(commits, scene.Commits);

        // RGB input.
        UiElementRef red = (await host.FindByAriaLabelAsync("Red"))!;
        await host.EnterTextAsync(red, "7", clearExisting: true);
        await host.SendKeyAsync(KeyCode.Enter);
        _ = host.PumpAndSettle();
        Assert.Equal(7, scene.Value.R);

        // Swatch click.
        UiElementRef first = (await host.FindByAriaLabelAsync("Swatch"))!;
        Assert.Equal(24f, first.Bounds.Width, 1);
        await host.TapAsync(UiTarget.At(first.Bounds.X + first.Bounds.Width + 6f + 12f, first.Bounds.Y + 12f));
        _ = host.PumpAndSettle();
        Assert.Equal(new RgbaColor(0x10, 0xB9, 0x81, 0x80), scene.Value);

        // Compact: trigger opens a popover; Escape closes it; the body stays mounted under DisplayNone.
        scene.Variant = ColorPickerVariant.Compact;
        scene.MarkDirty();
        _ = host.PumpAndSettle();
        Assert.Null(await host.FindByAriaLabelAsync("Saturation and brightness"));
        UiElementRef trigger = (await host.FindByAriaLabelAsync("Color"))!;
        await host.TapAsync(trigger);
        _ = host.PumpAndSettle();
        Assert.True(scene.PickerRef!.IsOpen);
        UiElementRef? popSv = await host.FindByAriaLabelAsync("Saturation and brightness");
        Assert.NotNull(popSv);
        Assert.True(popSv!.OverlayLayer > 0);
        await host.SendKeyAsync(KeyCode.Escape);
        _ = host.PumpAndSettle();
        Assert.False(scene.PickerRef.IsOpen);
        scene.PickerRef.Open();
        _ = host.PumpAndSettle();
        Assert.True(scene.PickerRef.IsOpen);
        scene.PickerRef.Close();
        _ = host.PumpAndSettle();
        Assert.False(scene.PickerRef.IsOpen);

        // Disabled: no interaction.
        scene.Disabled = true;
        scene.Variant = ColorPickerVariant.Inline;
        scene.MarkDirty();
        _ = host.PumpAndSettle();
        RgbaColor before = scene.Value;
        UiElementRef sv = (await host.FindByAriaLabelAsync("Saturation and brightness"))!;
        await host.TapAsync(UiTarget.At(sv.Bounds.X + 10f, sv.Bounds.Y + 10f));
        _ = host.PumpAndSettle();
        Assert.Equal(before, scene.Value);
    }

    private static void AssertPixel(RgbaImage image, float x, float y, int r, int g, int b, int tolerance)
    {
        (byte pr, byte pg, byte pb, _) = image.ReadPixel((int)x, (int)y);
        Assert.True(
            Math.Abs(pr - r) <= tolerance && Math.Abs(pg - g) <= tolerance && Math.Abs(pb - b) <= tolerance,
            $"Pixel ({x},{y}) = ({pr},{pg},{pb}); expected ≈ ({r},{g},{b}).");
    }

    internal sealed class ColorScene : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<RgbaColor> s_changed = static (o, v) =>
        {
            var s = (ColorScene)o;
            s.Value = v;
            s.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<RgbaColor> s_committed = static (o, _) => ((ColorScene)o).Commits++;

        public RgbaColor Value { get; set; }
        public bool ShowRgb { get; set; }
        public bool ShowAlpha { get; set; } = true;
        public bool ShowHex { get; set; } = true;
        public bool Disabled { get; set; }
        public ColorPickerVariant Variant { get; set; }
        public IReadOnlyList<RgbaColor>? Swatches { get; set; }
        public TextDirection Direction { get; set; } = TextDirection.Ltr;
        public int Commits { get; private set; }
        public ColorPicker? PickerRef { get; private set; }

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
                    Padding = Edges.All(16f),
                    Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
                };
                _ = b.OpenBox(in root);
                if (!b.TryGetChild(selfId, 1u, 0u, out ColorPicker? picker, out ComponentId id))
                {
                    picker = new ColorPicker();
                    id = b.MountChild(selfId, 1u, 0u, picker);
                }

                PickerRef = picker;
                picker.Value = Value;
                picker.ValueChanged = new RaviaCallback<RgbaColor>(this, s_changed);
                picker.OnValueCommitted = new RaviaCallback<RgbaColor>(this, s_committed);
                picker.ShowRgbInputs = ShowRgb;
                picker.ShowAlpha = ShowAlpha;
                picker.ShowHexInput = ShowHex;
                picker.Swatches = Swatches;
                picker.Variant = Variant;
                picker.Disabled = Disabled;
                b.RenderChild(picker, id, paramsChanged: true, forceRender: true);
                b.CloseBox();
            }
        }
    }
}
