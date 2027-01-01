using Ravia.Controls;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Targeted Wave 2B edge-case and fallback-contract tests across M7c/M8c.1 bridges,
/// <see cref="AccessibilityMetadataTable"/> v2 table lifecycle, <c>MacOsBridgeBuilderExtensions</c>,
/// and default host/scene interface contracts.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class Wave2BEdgeCaseCoverageTests
{
    [Fact]
    public void CustomScrollView_WithOffScreenVirtualizeGrid_InsideDisplayNone_SettlesToZeroIdleFrames()
    {
        using RaviaTestHost<DisplayNoneSliverHost> host = RaviaTestHost.Create(
            new DisplayNoneSliverHost(),
            new RaviaTestHostOptions { LogicalWidth = 1024f, LogicalHeight = 680f });
        _ = host.PumpAndSettle();
        Assert.True(host.Controller.TotalPresentedFrames <= 4, $"Expected hidden DisplayNone sliver host to settle quickly, rendered {host.Controller.TotalPresentedFrames} frames.");
        Assert.False(host.Controller.IsDirty);
        Assert.Equal(FrameStepKind.Idle, host.Controller.StepIfDirty().Kind);
    }

    [Fact]
    public async Task TimeSelector_ColonAndAmPm_AlignOnExactValueBoxCenterline_AndSupportManualDigitEntryZeroGc()
    {
        // 1. Verify exact vertical alignment (top, height, and centerline) of Hour, ":", Min, and AM/PM
        //    at both Pointer and Touch modalities + 0 VisualLinter issues.
        using RaviaTestHost<TimeSelectorManualHost> host = RaviaTestHost.Create(
            new TimeSelectorManualHost { Selected = new TimeOnly(14, 30), Use24Hour = false },
            new RaviaTestHostOptions { LogicalWidth = 600f, LogicalHeight = 320f });
        _ = host.PumpAndSettle();

        foreach ((float w, float h, InputModality mod) in new[]
                 {
                     (600f, 320f, InputModality.Pointer),
                     (390f, 320f, InputModality.Touch),
                 })
        {
            await host.SetViewportAsync(w, h, modality: mod);
            _ = host.PumpAndSettle();

            UiElementRef? hourBox = await host.FindByAriaLabelAsync("Hour");
            UiElementRef? minBox = await host.FindByAriaLabelAsync("Minute");
            UiElementRef? colon = await host.FindByTextAsync(":");
            UiElementRef? period = await host.FindByAriaLabelAsync("Toggle AM or PM");

            Assert.NotNull(hourBox);
            Assert.NotNull(minBox);
            Assert.NotNull(colon);
            Assert.NotNull(period);

            float hourCenterY = hourBox.Bounds.Y + (hourBox.Bounds.Height * 0.5f);
            float minCenterY = minBox.Bounds.Y + (minBox.Bounds.Height * 0.5f);
            float colonCenterY = colon.Bounds.Y + (colon.Bounds.Height * 0.5f);
            float periodCenterY = period.Bounds.Y + (period.Bounds.Height * 0.5f);

            Assert.InRange(MathF.Abs(hourBox.Bounds.Y - minBox.Bounds.Y), 0f, 0.5f);
            Assert.InRange(MathF.Abs(hourBox.Bounds.Y - period.Bounds.Y), 0f, 0.5f);
            Assert.InRange(MathF.Abs(hourBox.Bounds.Height - period.Bounds.Height), 0f, 0.5f);
            Assert.InRange(MathF.Abs(hourCenterY - minCenterY), 0f, 0.5f);
            Assert.InRange(MathF.Abs(hourCenterY - colonCenterY), 0f, 1.0f);
            Assert.InRange(MathF.Abs(hourCenterY - periodCenterY), 0f, 0.5f);

            VisualLintReport lint = host.RunVisualLint();
            Assert.False(lint.HasViolations, $"TimeSelector lint failed ({mod}):\n{lint.FormatSummary()}");
        }

        // 2. Double-click Hour -> enters manual edit mode ("__"), type '1' ("1_"), Backspace ("__"), type '1','1' -> 11:30 PM (23:30).
        await host.SetViewportAsync(600f, 320f, modality: InputModality.Pointer);
        _ = host.PumpAndSettle();

        UiElementRef? hourEl = await host.FindByAriaLabelAsync("Hour");
        UiElementRef? minEl = await host.FindByAriaLabelAsync("Minute");
        Assert.NotNull(hourEl);
        Assert.NotNull(minEl);
        float hx = hourEl.Bounds.X + (hourEl.Bounds.Width * 0.5f);
        float hy = hourEl.Bounds.Y + (hourEl.Bounds.Height * 0.5f);
        float mx = minEl.Bounds.X + (minEl.Bounds.Width * 0.5f);
        float my = minEl.Bounds.Y + (minEl.Bounds.Height * 0.5f);

        DoubleClickAt(host, hx, hy);
        Assert.True(host.Root.SelectorRef!.IsEditingManually);
        Assert.NotNull(await host.FindByTextAsync("__"));

        _ = host.Controller.HandleKeyDown(KeyCode.Digit1, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.NotNull(await host.FindByTextAsync("1_"));

        _ = host.Controller.HandleKeyDown(KeyCode.Backspace, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.NotNull(await host.FindByTextAsync("__"));

        _ = host.Controller.HandleKeyDown(KeyCode.Digit1, KeyModifiers.None);
        _ = host.PumpAndSettle();
        _ = host.Controller.HandleKeyDown(KeyCode.Digit1, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.False(host.Root.SelectorRef.IsEditingManually);
        Assert.Equal(new TimeOnly(23, 30), host.Root.Selected); // 11:30 PM preserved

        // 'A' switches to AM (11:30 AM), 'P' switches back to PM (11:30 PM).
        _ = host.Controller.HandleKeyDown(KeyCode.A, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(11, 30), host.Root.Selected);
        _ = host.Controller.HandleKeyDown(KeyCode.P, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(23, 30), host.Root.Selected);

        // Single-click Minute -> type '4','5' -> 23:45; type '7' -> immediate auto-commit 23:07.
        ClickAt(host, mx, my);
        _ = host.Controller.HandleKeyDown(KeyCode.Digit4, KeyModifiers.None);
        _ = host.PumpAndSettle();
        _ = host.Controller.HandleKeyDown(KeyCode.Digit5, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(23, 45), host.Root.Selected);

        _ = host.Controller.HandleKeyDown(KeyCode.Digit7, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(23, 7), host.Root.Selected);

        // 1-digit entry committed via Enter ('2' + Enter -> 23:02) and via Blur ('3' + click Hour -> 23:03).
        _ = host.Controller.HandleKeyDown(KeyCode.Digit2, KeyModifiers.None);
        _ = host.PumpAndSettle();
        _ = host.Controller.HandleKeyDown(KeyCode.Enter, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.Equal(new TimeOnly(23, 2), host.Root.Selected);

        _ = host.Controller.HandleKeyDown(KeyCode.Digit3, KeyModifiers.None);
        _ = host.PumpAndSettle();
        ClickAt(host, hx, hy);
        Assert.Equal(new TimeOnly(23, 3), host.Root.Selected);

        // Escape cancels pending manual entry without altering value.
        DoubleClickAt(host, hx, hy);
        _ = host.Controller.HandleKeyDown(KeyCode.Digit1, KeyModifiers.None);
        _ = host.PumpAndSettle();
        _ = host.Controller.HandleKeyDown(KeyCode.Escape, KeyModifiers.None);
        _ = host.PumpAndSettle();
        Assert.False(host.Root.SelectorRef.IsEditingManually);
        Assert.Equal(new TimeOnly(23, 3), host.Root.Selected);

        // 3. 24-hour mode + steady-state 0 B GC across manual double-click & digit entry.
        host.Root.Use24Hour = true;
        host.Root.NotifyChanged();
        _ = host.PumpAndSettle();

        UiElementRef? hour24El = await host.FindByAriaLabelAsync("Hour");
        Assert.NotNull(hour24El);
        float h24x = hour24El.Bounds.X + (hour24El.Bounds.Width * 0.5f);
        float h24y = hour24El.Bounds.Y + (hour24El.Bounds.Height * 0.5f);

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            DoubleClickAt(host, h24x, h24y);
            _ = host.Controller.HandleKeyDown(KeyCode.Digit1, KeyModifiers.None);
            _ = host.PumpAndSettle();
            _ = host.Controller.HandleKeyDown(KeyCode.Digit8, KeyModifiers.None);
            _ = host.PumpAndSettle();
            DoubleClickAt(host, h24x, h24y);
            _ = host.Controller.HandleKeyDown(KeyCode.Digit0, KeyModifiers.None);
            _ = host.PumpAndSettle();
            _ = host.Controller.HandleKeyDown(KeyCode.Digit9, KeyModifiers.None);
            _ = host.PumpAndSettle();
        }, warmupIterations: 2, measuredIterations: 8, label: "TimeSelector_ManualEntryZeroGc");

        Assert.Equal(new TimeOnly(9, 3), host.Root.Selected);
    }

    private static void ClickAt(RaviaTestHost host, float x, float y)
    {
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary, clickCount: 1));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary, clickCount: 1));
        _ = host.PumpAndSettle();
    }

    private static void DoubleClickAt(RaviaTestHost host, float x, float y)
    {
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary, clickCount: 1));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary, clickCount: 1));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary, clickCount: 2));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary, clickCount: 2));
        _ = host.PumpAndSettle();
    }

    private sealed class TimeSelectorManualHost : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<TimeOnly> s_onChanged = static (o, v) =>
        {
            var self = (TimeSelectorManualHost)o;
            self.Selected = v;
            self.StateHasChanged();
        };

        public TimeOnly Selected { get; set; } = new(14, 30);
        public bool Use24Hour { get; set; }
        public TimeSelector? SelectorRef { get; private set; }
        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                JustifyContent = JustifyContent.Center,
                AlignItems = AlignItems.Center,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);
            if (!b.TryGetChild(selfId, 1u, 0u, out TimeSelector? selector, out ComponentId selId))
            {
                selector = new TimeSelector();
                selId = b.MountChild(selfId, 1u, 0u, selector);
            }

            SelectorRef = selector;
            selector.Value = Selected;
            selector.Use24Hour = Use24Hour;
            selector.ValueChanged = new RaviaCallback<TimeOnly>(this, s_onChanged);
            b.RenderChild(selector, selId, paramsChanged: true, forceRender: false);
            b.CloseBox();
        }
    }

    private sealed class DisplayNoneSliverHost : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style hidden = Style.Default with { Flags = StyleFlags.DisplayNone };
            _ = b.OpenBox(in hidden);
            if (!b.TryGetChild(selfId, 1u, 0u, out LaneCW2SliverScrollTests.SliverShowcaseHost? inner, out ComponentId innerId))
            {
                inner = new LaneCW2SliverScrollTests.SliverShowcaseHost();
                innerId = b.MountChild(selfId, 1u, 0u, inner);
            }

            b.RenderChild(inner, innerId, paramsChanged: false, forceRender: false);
            b.CloseBox();
        }
    }
}
