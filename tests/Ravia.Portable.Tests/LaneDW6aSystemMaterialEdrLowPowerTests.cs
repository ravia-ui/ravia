using Ravia.Bridge;
using Ravia.Host;
using Xunit;
using static Ravia.Tests.LaneDW6aSystemMaterialEdrLowPowerTestsSupport;

namespace Ravia.Portable.Tests;

public sealed class LaneDW6aSystemMaterialEdrLowPowerTests
{
    // MF-5: Low Power Mode propagates to FramePacketFlags, freezes FX animations, and updates IDeviceInfo.
    [Fact]
    public void MF5_LowPowerMode_PropagatesToFramePacket_FreezesFxAnimations_AndUpdatesDeviceInfo()
    {
        using var arena = new FrameArena();
        var renderer = new FakeFrameRenderer();
        var root = new LowPowerObserverComponent();
        var scene = new ComponentScene<LowPowerObserverComponent>(root);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(800f, 600f, 2f));
        var deviceInfo = new InMemoryDeviceInfo { IsLowPowerModeEnabled = false };

        // Baseline: normal power mode allows FX animation.
        _ = controller.StepIfDirty();
        Assert.Equal(FramePacketFlags.None, arena.BuildPacket().FrameFlags & FramePacketFlags.LowPowerMode);
        Assert.False(root.ObservedLowPowerMode);
        Assert.True(FxFallbackPolicy.ShouldAnimateFx(controller.AccessibilityPreferences, RenderCapabilities.AllGpu, RenderCapabilities.ShimmerAndBeam));
        Assert.False(deviceInfo.IsLowPowerModeEnabled);

        // Toggle OS Low Power Mode ON.
        deviceInfo.IsLowPowerModeEnabled = true;
        AccessibilityPreferences lowPowerPrefs = AccessibilityPreferences.Default.WithLowPowerMode(true);
        FrameStepResult step = controller.UpdateAccessibilityPreferences(in lowPowerPrefs);
        Assert.Equal(FrameStepKind.FullRender, step.Kind);
        Assert.Equal(FramePacketFlags.LowPowerMode, arena.BuildPacket().FrameFlags & FramePacketFlags.LowPowerMode);
        Assert.True(root.ObservedLowPowerMode);
        Assert.False(FxFallbackPolicy.ShouldAnimateFx(controller.AccessibilityPreferences, RenderCapabilities.AllGpu, RenderCapabilities.ShimmerAndBeam));
        Assert.True(deviceInfo.IsLowPowerModeEnabled);

        // Toggle OS Low Power Mode OFF -> restores FX animation eligibility.
        deviceInfo.IsLowPowerModeEnabled = false;
        AccessibilityPreferences normalPrefs = AccessibilityPreferences.Default.WithLowPowerMode(false);
        step = controller.UpdateAccessibilityPreferences(in normalPrefs);
        Assert.Equal(FrameStepKind.FullRender, step.Kind);
        Assert.Equal(FramePacketFlags.None, arena.BuildPacket().FrameFlags & FramePacketFlags.LowPowerMode);
        Assert.False(root.ObservedLowPowerMode);
        Assert.True(FxFallbackPolicy.ShouldAnimateFx(controller.AccessibilityPreferences, RenderCapabilities.AllGpu, RenderCapabilities.ShimmerAndBeam));
    }

    private sealed class LowPowerObserverComponent : RaviaComponent
    {
        public bool ObservedLowPowerMode { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            ObservedLowPowerMode = b.Arena is { AccessibilityPreferences.LowPowerMode: true };
            Style s = Style.Default with
            {
                Width = Dimension.Percent(1f),
                Height = Dimension.Percent(1f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in s, selfId.Value, 1u);
            b.CloseBox();
        }
    }
}
