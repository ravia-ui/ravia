using System.Reflection;
using Ravia.Controls;
using Ravia.Host;
using Ravia.Testing;
using Ravia.Tests.Fixtures;
using Xunit;

namespace Ravia.Integration.Tests;

[Collection("GlobalRegistryAndZeroGc")]
[Trait("Group", "apps-m4b")]
[Trait("Requires", "M4b")]
public sealed class LaneCW3aTreeDrawerMenuTests
{

    // Must-Fail #8
    [Fact]
    public async Task LaneCW3a_NestedMenu_OcclusionEscapeAndVisualLinter()
    {
        using RaviaTestHost<NestedMenuScene> host = RaviaTestHost.Create(
            new NestedMenuScene(),
            new RaviaTestHostOptions { LogicalWidth = 1024f, LogicalHeight = 768f });
        _ = host.PumpAndSettle();

        // Open root menu -> hover level-1 submenu ("Export As") -> hover level-2 submenu ("Vector Formats") -> click leaf ("SVG 1.1").
        await host.TapAsync(UiTarget.ByKey("menu-trigger"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.MenuOpen);

        UiElementRef? exportEl = await host.FindByAriaLabelAsync("Export As");
        Assert.NotNull(exportEl);
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, exportEl.ClippedBounds.CenterX, exportEl.ClippedBounds.CenterY));
        _ = host.PumpAndSettle();

        UiElementRef? vecEl = await host.FindByAriaLabelAsync("Vector Formats");
        Assert.NotNull(vecEl);
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, vecEl.ClippedBounds.CenterX, vecEl.ClippedBounds.CenterY));
        _ = host.PumpAndSettle();

        UiElementRef? svgEl = await host.FindByAriaLabelAsync("SVG 1.1");
        Assert.NotNull(svgEl);

        // Verify background click occlusion: clicking the submenu row does NOT hit background button behind it!
        await host.TapAsync(UiTarget.ByAriaLabel("SVG 1.1"));
        _ = host.PumpAndSettle();
        Assert.Equal("export-svg", host.Root.LastSelected);
        Assert.False(host.Root.MenuOpen);
        Assert.Equal(0, host.Root.BackgroundClicks);

        // Reopen, open 2 submenu levels via keyboard Right, pop 1 level via Escape (root focus preserved!).
        await host.TapAsync(UiTarget.ByKey("menu-trigger"));
        _ = host.PumpAndSettle();
        Assert.Equal(0, host.Root.MenuRef!.ActiveDepth);

        await host.SendKeyAsync(KeyCode.Down); // highlight "Export As"
        await host.SendKeyAsync(KeyCode.Right); // open depth 1
        _ = host.PumpAndSettle();
        Assert.Equal(1, host.Root.MenuRef.ActiveDepth);

        // Exercise Up/Down/Home/End/Left inside submenu before Escape pop.
        await host.SendKeyAsync(KeyCode.Down);
        await host.SendKeyAsync(KeyCode.Up);
        await host.SendKeyAsync(KeyCode.End);
        await host.SendKeyAsync(KeyCode.Home);
        await host.SendKeyAsync(KeyCode.Left); // closes depth 1 back to depth 0
        _ = host.PumpAndSettle();
        Assert.Equal(0, host.Root.MenuRef.ActiveDepth);
        await host.SendKeyAsync(KeyCode.Right); // reopen depth 1 for Escape test
        _ = host.PumpAndSettle();
        Assert.Equal(1, host.Root.MenuRef.ActiveDepth);

        uint focusedBeforePop = host.Scene.Interaction.FocusedComponentId;
        await host.SendKeyAsync(KeyCode.Escape); // pops 1 level back to depth 0!
        _ = host.PumpAndSettle();
        Assert.True(host.Root.MenuOpen);
        Assert.Equal(0, host.Root.MenuRef.ActiveDepth);
        Assert.Equal(focusedBeforePop, host.Scene.Interaction.FocusedComponentId);

        // Outside click closes the entire menu and fires OnDismiss.
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 950f, 700f, PointerButton.Primary));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 950f, 700f, PointerButton.Primary));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.MenuOpen);
        Assert.Equal(1, host.Root.DismissCount);

        // Verify live M4b showcase assembly: M8a2aPickersTreesMenusSelfCheck + VisualLinter across Compact/Medium/Expanded!
        Assembly m4bAsm = Assembly.LoadFrom(BuiltFixtures.Get("M4b").AssemblyPath);
        Type selfCheckType = m4bAsm.GetType("Ravia.Samples.M4b.M8a2aPickersTreesMenusSelfCheck", throwOnError: true)!;
        selfCheckType.GetMethod("RunAotSelfCheck", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);

        Type previewsType = m4bAsm.GetType("Ravia.Samples.M4b.M4bPreviews", throwOnError: true)!;
        var page = (RaviaComponent)previewsType.GetMethod("CreatePickersTreesMenusPreview", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null)!;
        using RaviaTestHost<RaviaComponent> pageHost = RaviaTestHost.Create(
            page,
            new RaviaTestHostOptions { LogicalWidth = 1280f, LogicalHeight = 800f });

        VisualLintOptions allRules = new() { Rules = VisualLintRule.All };
        (float W, float H, InputModality Mod)[] viewports =
        [
            (390f, 844f, InputModality.Touch),
            (768f, 1024f, InputModality.Pointer),
            (1280f, 800f, InputModality.Pointer),
        ];
        RaviaThemeMode[] themes = [RaviaThemeMode.Dark, RaviaThemeMode.Light];

        foreach ((float w, float h, InputModality mod) in viewports)
        {
            await pageHost.SetViewportAsync(w, h, modality: mod);
            foreach (RaviaThemeMode theme in themes)
            {
                await pageHost.SetThemeAsync(theme);
                _ = pageHost.PumpAndSettle();
                VisualLintReport report = pageHost.RunVisualLint(allRules);
                Assert.False(report.HasViolations, $"M8a2aPickersTreesMenusPage failed VisualLinter at {w}x{h} ({mod}, {theme}):\n{report.FormatSummary()}");
            }
        }
    }

    private sealed class NestedMenuScene : RaviaComponent
    {
        private const uint TriggerBtnKey = 1u;
        private const uint BgBtnKey = 2u;
        private const ushort TriggerSlot = 1;
        private const ushort BgSlot = 2;

        private static readonly RaviaMenuItem[] s_items =
        [
            new("new", "New File", RaviaIcon.File),
            new("export", "Export As", RaviaIcon.Share)
            {
                SubItems =
                [
                    new("png", "PNG", RaviaIcon.Image, Shortcut: "⌘P"),
                    new("vector", "Vector Formats", RaviaIcon.Edit)
                    {
                        SubItems =
                        [
                            new("export-svg", "SVG 1.1", RaviaIcon.File),
                            new("export-pdf", "PDF", RaviaIcon.Download),
                        ],
                    },
                ],
            },
        ];

        private static readonly RenderFragmentDelegate s_trigger = static (o, ref b, id, _) =>
        {
            Style btn = Style.Default with
            {
                MinHeight = Dimension.Px(40f),
                Padding = new Edges(8f, 14f, 8f, 14f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
                BorderRadius = Corners.All(8f),
                Flags = StyleFlags.RoleButton,
            };
            uint idx = b.OpenBox(in btn, id.Value, TriggerBtnKey, InteractionFlags.Clickable | InteractionFlags.Focusable, TriggerSlot);
            b.SetTestId(idx, id.Value, TriggerBtnKey, "menu-trigger");
            Style t = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.Surface) };
            _ = b.Text(in t, "Open Menu"u8);
            b.CloseBox();
        };

        private static readonly RaviaCallbackDelegate<bool> s_onOpen = static (o, v) =>
        {
            var self = (NestedMenuScene)o;
            self.MenuOpen = v;
            self.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate<string> s_onSelect = static (o, id) =>
        {
            var self = (NestedMenuScene)o;
            self.LastSelected = id;
            self.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate s_onDismiss = static o =>
        {
            var self = (NestedMenuScene)o;
            self.DismissCount++;
            self.StateHasChanged();
        };

        public bool MenuOpen { get; set; }
        public string? LastSelected { get; set; }
        public int DismissCount { get; set; }
        public int BackgroundClicks { get; set; }
        public Menu? MenuRef { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(24f),
                GapRow = 24f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 1u, 0u, out Menu? menu, out ComponentId menuId))
            {
                menu = new Menu();
                menuId = b.MountChild(selfId, 1u, 0u, menu);
            }

            MenuRef = menu;
            menu.IsOpen = MenuOpen;
            menu.IsOpenChanged = new RaviaCallback<bool>(this, s_onOpen);
            menu.Items = s_items;
            menu.OnSelect = new RaviaCallback<string>(this, s_onSelect);
            menu.OnDismiss = new RaviaCallback(this, s_onDismiss);
            menu.Trigger = new RenderFragment(this, selfId, s_trigger);
            b.RenderChild(menu, menuId, paramsChanged: true, forceRender: true);

            // Large background button sitting underneath where extended submenus float to verify occludesPointer: true.
            Style bgBtn = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Px(400f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                Flags = StyleFlags.RoleButton,
            };
            _ = b.OpenBox(in bgBtn, selfId.Value, BgBtnKey, InteractionFlags.Clickable, BgSlot);
            b.CloseBox();

            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click) return;
            if (slotId == TriggerSlot)
            {
                MenuOpen = !MenuOpen;
                StateHasChanged();
            }
            else if (slotId == BgSlot)
            {
                BackgroundClicks++;
            }
        }
    }
}
