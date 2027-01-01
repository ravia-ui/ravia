using Ravia.Controls;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class M4cVisualLinterTests
{
    private sealed class CleanProfileForm : RaviaComponent
    {
        public string Name { get; set; } = string.Empty;
        public bool Alerts { get; set; } = true;
        public bool Saved { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            uint rootIdx = b.OpenBox(in root, selfId.Value, 1u);
            b.SetTestId(rootIdx, selfId.Value, 1u, "profile-root");

            Style title = Style.Default with
            {
                FontSize = 18f,
                FontWeight = 700,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.Text(in title, "Profile Settings"u8);

            // TextInput with Placeholder (must NOT cause ChildOverflow, TextTruncation, or WcagContrast false positives)
            Style inputStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                MinHeight = Dimension.Px(44f),
                Padding = Edges.All(10f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            uint inputIdx = b.TextInput(
                in inputStyle,
                Name,
                hasControlledValue: true,
                placeholderUtf8: "Display name"u8,
                isPassword: false,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: 2u,
                interaction: InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput,
                eventSlotId: 1);
            b.SetTestId(inputIdx, selfId.Value, 2u, "display-name-input");

            // Indeterminate ProgressBar + Slider + Switch + TextArea (zero false positives on real Ravia.Controls)
            if (!b.TryGetChild(selfId, 1u, 0u, out ProgressBar? pb, out ComponentId pbId))
            {
                pb = new ProgressBar();
                pbId = b.MountChild(selfId, 1u, 0u, pb);
            }

            pb.Indeterminate = true;
            b.RenderChild(pb, pbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 0u, out Slider? sl, out ComponentId slId))
            {
                sl = new Slider();
                slId = b.MountChild(selfId, 2u, 0u, sl);
            }

            sl.TestId = "profile-slider";
            sl.Value = 50;
            b.RenderChild(sl, slId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 0u, out Switch? sw, out ComponentId swId))
            {
                sw = new Switch();
                swId = b.MountChild(selfId, 3u, 0u, sw);
            }

            sw.TestId = "profile-switch";
            sw.Value = Alerts;
            sw.Label = "Alerts";
            b.RenderChild(sw, swId, paramsChanged: true);

            // TextArea with placeholder (internal text subtree must NOT falsely trigger ChildOverflow or TextTruncation)
            Style taStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(64f),
                Padding = Edges.All(8f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            uint taIdx = b.TextArea(
                in taStyle,
                value: string.Empty,
                hasControlledValue: true,
                placeholderUtf8: "Bio notes..."u8,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: 6u,
                interaction: InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput,
                eventSlotId: 3);
            b.SetTestId(taIdx, selfId.Value, 6u, "bio-textarea");

            // ScrollView with children exceeding viewport height (must NOT falsely trigger ChildOverflow)
            Style scrollStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(60f),
                Direction = FlexDirection.Column,
                Overflow = OverflowMode.Clip,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.OpenScrollView(in scrollStyle, ScrollDirection.Vertical, showScrollbar: false, componentId: selfId.Value, stableKey: 7u);
            for (int i = 0; i < 4; i++)
            {
                Style row = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(30f), FlexShrink = 0f };
                _ = b.Box(in row, selfId.Value, (uint)(100 + i));
            }

            b.CloseScrollView();

            // Nested clickable parent-child (ancestor-descendant pair must NOT falsely trigger InteractiveOverlap)
            Style outerCard = Style.Default with
            {
                Width = Dimension.Percent(100f),
                MinHeight = Dimension.Px(52f),
                Padding = Edges.All(4f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            _ = b.OpenBox(in outerCard, selfId.Value, 8u, InteractionFlags.Clickable, 4);
            Style innerAction = FrameBuilder.ButtonDefaultStyle with
            {
                MinWidth = Dimension.Px(88f),
                MinHeight = Dimension.Px(44f),
                Padding = new Edges(10f, 16f, 10f, 16f),
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            };
            _ = b.OpenButton(in innerAction, selfId.Value, 9u, InteractionFlags.Clickable | InteractionFlags.Focusable, 5);
            Style innerTxt = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in innerTxt, "Details"u8);
            b.CloseButton();
            b.CloseBox();

            // Wrapped overflow-hidden text that fits cleanly (must NOT falsely trigger TextTruncation)
            Style wrapped = Style.Default with
            {
                Width = Dimension.Px(300f),
                Height = Dimension.Px(48f),
                Overflow = OverflowMode.Clip,
                FontSize = 14f,
                LineHeight = 20f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.Text(in wrapped, "Short wrapped note"u8);

            // Explicit truncate ellipsis text (must NOT trigger TextTruncation when FlagExplicitEllipsis == false)
            Style ellipsis = Style.Default with
            {
                Width = Dimension.Px(60f),
                Height = Dimension.Px(22f),
                Overflow = OverflowMode.Clip,
                Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
                FontSize = 14f,
                LineHeight = 20f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.Text(in ellipsis, "Very long intentionally truncated text"u8);

            // 44pt+ AA-compliant button
            Style btn = FrameBuilder.ButtonDefaultStyle with
            {
                MinWidth = Dimension.Px(88f),
                MinHeight = Dimension.Px(44f),
                Padding = new Edges(10f, 16f, 10f, 16f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderStrong),
            };
            uint btnIdx = b.OpenButton(in btn, selfId.Value, 3u, InteractionFlags.Clickable | InteractionFlags.Focusable, 2);
            b.SetTestId(btnIdx, selfId.Value, 3u, "save-btn");
            Style btnTxt = Style.Default with { FontSize = 14f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in btnTxt, "Save"u8);
            b.CloseButton();

            b.CloseBox();
        }
    }

    private sealed class DefectiveScene : RaviaComponent
    {
        public bool TriggerOverflow { get; set; }
        public bool TriggerNoWrapTruncation { get; set; }
        public bool TriggerWrappedTruncation { get; set; }
        public bool TriggerOverlap { get; set; }
        public bool TriggerSmallTouchTarget { get; set; }
        public bool TriggerLowContrast { get; set; }
        public bool DimLowContrast { get; set; }
        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromRgba(0x10, 0x10, 0x10, 0xFF),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            if (TriggerOverflow)
            {
                Style parent = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(40f) };
                _ = b.OpenBox(in parent, selfId.Value, 10u);
                Style child = Style.Default with
                {
                    Width = Dimension.Px(160f),
                    Height = Dimension.Px(40f),
                    FlexShrink = 0f,
                    Background = ColorToken.FromRgba(0x40, 0x40, 0xFF, 0xFF),
                };
                uint cIdx = b.Box(in child, selfId.Value, 11u);
                b.SetTestId(cIdx, selfId.Value, 11u, "overflow-child");
                b.CloseBox();
            }

            if (TriggerNoWrapTruncation)
            {
                Style txt = Style.Default with
                {
                    Width = Dimension.Px(40f),
                    Height = Dimension.Px(22f),
                    Overflow = OverflowMode.Clip,
                    Flags = StyleFlags.TextNoWrap,
                    FontSize = 16f,
                    LineHeight = 20f,
                    TextColor = ColorToken.FromRgba(0xFF, 0xFF, 0xFF, 0xFF),
                };
                uint tIdx = b.Text(in txt, "Unclipped Single Line Text That Overflows"u8, selfId.Value, 20u);
                b.SetTestId(tIdx, selfId.Value, 20u, "trunc-single");
            }

            if (TriggerWrappedTruncation)
            {
                Style txt = Style.Default with
                {
                    Width = Dimension.Px(60f),
                    Height = Dimension.Px(18f),
                    Overflow = OverflowMode.Clip,
                    FontSize = 16f,
                    LineHeight = 22f,
                    TextColor = ColorToken.FromRgba(0xFF, 0xFF, 0xFF, 0xFF),
                };
                uint tIdx = b.Text(in txt, "Many wrapped words that definitely require several vertical lines"u8, selfId.Value, 21u);
                b.SetTestId(tIdx, selfId.Value, 21u, "trunc-wrap");
            }

            if (TriggerOverlap)
            {
                Style hostBox = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(80f) };
                _ = b.OpenBox(in hostBox, selfId.Value, 30u);

                Style btnA = Style.Default with
                {
                    Position = PositionMode.Absolute,
                    Inset = new Edges(0f, float.NaN, float.NaN, 0f),
                    Width = Dimension.Px(80f),
                    Height = Dimension.Px(48f),
                    Background = ColorToken.FromRgba(0x30, 0x30, 0x30, 0xFF),
                };
                uint aIdx = b.Box(in btnA, selfId.Value, 31u, InteractionFlags.Clickable, 1);
                b.SetTestId(aIdx, selfId.Value, 31u, "overlap-a");

                Style btnB = btnA with { Inset = new Edges(0f, float.NaN, float.NaN, 40f) };
                uint bIdx = b.Box(in btnB, selfId.Value, 32u, InteractionFlags.Clickable, 2);
                b.SetTestId(bIdx, selfId.Value, 32u, "overlap-b");

                b.CloseBox();
            }

            if (TriggerSmallTouchTarget)
            {
                Style tiny = Style.Default with
                {
                    Width = Dimension.Px(28f),
                    Height = Dimension.Px(24f),
                    Background = ColorToken.FromRgba(0x40, 0x40, 0x40, 0xFF),
                };
                uint tinyIdx = b.Box(in tiny, selfId.Value, 40u, InteractionFlags.Clickable, 3);
                b.SetTestId(tinyIdx, selfId.Value, 40u, "tiny-btn");
            }

            if (TriggerLowContrast)
            {
                Style card = Style.Default with
                {
                    Width = Dimension.Px(200f),
                    Height = Dimension.Px(40f),
                    Padding = Edges.All(8f),
                    Background = ColorToken.FromRgba(0x80, 0x80, 0x80, 0x80), // Translucent gray over #101010 -> ~#484848
                };
                if (DimLowContrast)
                {
                    var fx = new VisualEffect(0f, 0f, 1f, 1f, 0.5f);
                    b.AttachVisualEffect(ref card, in fx);
                }

                _ = b.OpenBox(in card, selfId.Value, 50u);
                Style lowTxt = Style.Default with
                {
                    FontSize = 14f,
                    TextColor = ColorToken.FromRgba(0x60, 0x60, 0x60, 0xFF), // Low contrast vs ~#484848
                };
                uint lIdx = b.Text(in lowTxt, "Hard to read"u8, selfId.Value, 51u);
                b.SetTestId(lIdx, selfId.Value, 51u, "low-contrast-text");
                b.CloseBox();
            }

            b.CloseBox();
        }
    }

    [Fact]
    public async Task CleanProfileForm_PassesAssertNoVisualIssues_UnderTouchDarkAndLight()
    {
        using RaviaTestHost<CleanProfileForm> host = RaviaTestHost.Create(
            new CleanProfileForm(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 390f,
                LogicalHeight = 844f,
                DpiScale = 2f,
                InputModality = InputModality.Touch,
            });

        // Must pass with 0 violations on Dark theme.
        host.AssertNoVisualIssues();

        // Must also pass on Light theme.
        await host.SetThemeAsync(RaviaThemeMode.Light);
        host.AssertNoVisualIssues();
    }

    [Fact]
    public void VisualLinter_FlagsAllFiveDefectClasses_AndHonorsAllowListsAndOptions()
    {
        using RaviaTestHost<DefectiveScene> host = RaviaTestHost.Create(
            new DefectiveScene
            {
                TriggerOverflow = true,
                TriggerNoWrapTruncation = true,
                TriggerWrappedTruncation = true,
                TriggerOverlap = true,
                TriggerSmallTouchTarget = true,
                TriggerLowContrast = true,
            },
            new RaviaTestHostOptions
            {
                LogicalWidth = 400f,
                LogicalHeight = 500f,
                InputModality = InputModality.Touch,
            });

        VisualLintReport report = host.RunVisualLint();
        Assert.True(report.HasViolations);
        Assert.NotEmpty(report.Filter(VisualLintRule.ChildOverflow));
        Assert.True(report.Filter(VisualLintRule.TextTruncation).Count >= 2);
        Assert.NotEmpty(report.Filter(VisualLintRule.InteractiveOverlap));
        Assert.NotEmpty(report.Filter(VisualLintRule.TouchTargetSize));
        Assert.NotEmpty(report.Filter(VisualLintRule.WcagContrast));
        Assert.Contains("VisualLint found", report.FormatSummary(), StringComparison.Ordinal);

        // AssertNoVisualIssues throws RaviaAssertionException populated with LintViolations.
        RaviaAssertionException ex = Assert.Throws<RaviaAssertionException>(() => host.AssertNoVisualIssues());
        Assert.Equal(report.Violations.Count, ex.LintViolations.Count);

        // IgnoredTestIds cleanly suppresses targeted nodes.
        VisualLintReport suppressed = host.RunVisualLint(new VisualLintOptions
        {
            IgnoredTestIds = new HashSet<string>(StringComparer.Ordinal)
            {
                "overflow-child",
                "trunc-single",
                "trunc-wrap",
                "overlap-a",
                "overlap-b",
                "tiny-btn",
                "low-contrast-text",
            },
        });
        Assert.False(suppressed.HasViolations);
        Assert.Equal("VisualLint: 0 issues.", suppressed.FormatSummary());

        // Dimmed/disabled text (< 0.99 opacity) is exempt by default (WCAG 2.1 SC 1.4.3), checked when CheckDisabledControls = true.
        host.Root.DimLowContrast = true;
        host.Root.NotifyChanged();
        _ = host.Pump();
        Assert.Empty(host.RunVisualLint(new VisualLintOptions { Rules = VisualLintRule.WcagContrast }).Violations);
        Assert.NotEmpty(host.RunVisualLint(new VisualLintOptions { Rules = VisualLintRule.WcagContrast, CheckDisabledControls = true }).Violations);
    }

    [Fact]
    public async Task TouchTargetSize_SkipsUnderPointerModality_UnlessAlwaysCheckTouchTargetsIsEnabled()
    {
        using RaviaTestHost<DefectiveScene> host = RaviaTestHost.Create(
            new DefectiveScene { TriggerSmallTouchTarget = true },
            new RaviaTestHostOptions { InputModality = InputModality.Pointer });

        // Pointer modality -> 0 touch target violations by default.
        Assert.Empty(host.RunVisualLint(new VisualLintOptions { Rules = VisualLintRule.TouchTargetSize }).Violations);

        // Opt-in AlwaysCheckTouchTargets flags it even under Pointer.
        Assert.NotEmpty(host.RunVisualLint(new VisualLintOptions
        {
            Rules = VisualLintRule.TouchTargetSize,
            AlwaysCheckTouchTargets = true,
        }).Violations);

        // Switching to Touch modality flags it automatically.
        await host.SetViewportAsync(800f, 600f, dpiScale: 1f, modality: InputModality.Touch);
        Assert.NotEmpty(host.RunVisualLint(new VisualLintOptions { Rules = VisualLintRule.TouchTargetSize }).Violations);
    }

    private sealed class LargeContrastScene : RaviaComponent
    {
        public bool FailLargeThreshold { get; set; }
        public void NotifyChanged() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 8f,
                Background = ColorToken.FromRgba(0x10, 0x10, 0x10, 0xFF),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            // #767676 on #101010 -> ~4.19:1 (passes 3.0:1 large text, fails 4.5:1 normal text).
            // #505050 on #101010 -> ~2.36:1 (fails 3.0:1 large text too).
            ColorToken largeColor = FailLargeThreshold
                ? ColorToken.FromRgba(0x50, 0x50, 0x50, 0xFF)
                : ColorToken.FromRgba(0x76, 0x76, 0x76, 0xFF);
            Style largeTxt = Style.Default with { FontSize = 20f, TextColor = largeColor };
            uint lIdx = b.Text(in largeTxt, "Large Heading"u8, selfId.Value, 2u);
            b.SetTestId(lIdx, selfId.Value, 2u, "large-heading");

            Style normalTxt = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromRgba(0x76, 0x76, 0x76, 0xFF) };
            uint nIdx = b.Text(in normalTxt, "Normal Body"u8, selfId.Value, 3u);
            b.SetTestId(nIdx, selfId.Value, 3u, "normal-body");

            // Unset FontSize (0 -> default 14pt) with FontWeight 700 is WCAG large text (passes 3.0:1 at ~4.19:1).
            Style boldDefaultTxt = Style.Default with { FontSize = 0f, FontWeight = 700, TextColor = ColorToken.FromRgba(0x76, 0x76, 0x76, 0xFF) };
            uint bIdx = b.Text(in boldDefaultTxt, "Default Size Bold"u8, selfId.Value, 4u);
            b.SetTestId(bIdx, selfId.Value, 4u, "bold-default");

            b.CloseBox();
        }
    }

    private sealed class EdgeParityScene : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 8f,
                Background = ColorToken.FromRgba(0x10, 0x10, 0x10, 0xFF),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            // Per-axis OverflowY = Clip with MaxHeight truncation (Overflow stays Visible).
            Style clippedY = Style.Default with
            {
                Width = Dimension.Px(60f),
                MaxHeight = Dimension.Px(18f),
                OverflowY = OverflowAxis.Clip,
                FontSize = 16f,
                LineHeight = 22f,
                TextColor = ColorToken.FromRgba(0xFF, 0xFF, 0xFF, 0xFF),
            };
            uint tyIdx = b.Text(in clippedY, "Wrapped text clipped solely by max-h and overflow-y-hidden"u8, selfId.Value, 2u);
            b.SetTestId(tyIdx, selfId.Value, 2u, "maxh-trunc");

            // Invisible ancestor (Opacity = 0) containing an OverlayPortal -> portal MUST be culled!
            Style hiddenWrap = Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(40f) };
            var hiddenFx = new VisualEffect(0f, 0f, 1f, 1f, 0f);
            b.AttachVisualEffect(ref hiddenWrap, in hiddenFx);
            _ = b.OpenBox(in hiddenWrap, selfId.Value, 3u);
            Style ovStyle = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f), Background = ColorToken.FromRgba(0x20, 0x20, 0x20, 0xFF) };
            uint ovIdx = b.OpenOverlay(in ovStyle, OverlayPlacement.ViewportCenter, 0, false, false, false, selfId.Value, 4u);
            b.SetTestId(ovIdx, selfId.Value, 4u, "culled-overlay");
            b.CloseOverlay();
            b.CloseBox();

            b.CloseBox();
        }
    }

    [Fact]
    public async Task EdgeParity_DetectsMaxHeightOverflowYTruncation_AndCullsOverlaysUnderInvisibleAncestors()
    {
        using RaviaTestHost<EdgeParityScene> host = RaviaTestHost.Create(new EdgeParityScene());
        Assert.Null(await host.FindByKeyAsync("culled-overlay"));

        VisualLintReport report = host.RunVisualLint(new VisualLintOptions { Rules = VisualLintRule.TextTruncation });
        Assert.Contains(report.Violations, v => v.TestId == "maxh-trunc");
    }

    [Fact]
    public void WcagContrast_EnforcesLargeText3To1_AndNormalText4Point5To1_Thresholds()
    {
        using RaviaTestHost<LargeContrastScene> host = RaviaTestHost.Create(new LargeContrastScene());

        // At ~4.19:1, normal 14pt text fails (needs 4.5:1) while large 20pt text passes (needs 3.0:1).
        VisualLintReport midReport = host.RunVisualLint(new VisualLintOptions { Rules = VisualLintRule.WcagContrast });
        Assert.Single(midReport.Violations);
        Assert.Equal("normal-body", midReport.Violations[0].TestId);

        // At ~2.36:1, large 20pt text ALSO fails (below 3.0:1).
        host.Root.FailLargeThreshold = true;
        host.Root.NotifyChanged();
        _ = host.Pump();
        VisualLintReport lowReport = host.RunVisualLint(new VisualLintOptions { Rules = VisualLintRule.WcagContrast });
        Assert.Equal(2, lowReport.Violations.Count);
        Assert.Contains(lowReport.Violations, v => v.TestId == "large-heading");
        Assert.Contains(lowReport.Violations, v => v.TestId == "normal-body");
    }
}
