using Ravia.Controls;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.LaneCW3bSplitColorTests;

namespace Ravia.Rendering.Tests;

public sealed partial class LaneCW3bSplitColorTests
{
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
}
