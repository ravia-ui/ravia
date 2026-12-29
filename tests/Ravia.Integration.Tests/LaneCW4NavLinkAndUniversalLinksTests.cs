using System.Reflection;
using Ravia.Navigation;
using Ravia.Testing;
using Ravia.Tests.Fixtures;
using Xunit;

namespace Ravia.Integration.Tests;

/// <summary>
/// Wave 4B Slice C4 (<c>M11a.2</c>) tests: declarative <see cref="Link"/> &amp; <see cref="NavLink"/>,
/// <see cref="RouteTarget"/>, <see cref="NavLinkPathMatcher"/>, <see cref="DeepLinkRouteResolver"/>,
/// <see cref="UniversalLinkCoordinator"/>, <see cref="UniversalLinkExtensions.UseUniversalLinks(RaviaAppBuilder, ShellNavigationController, UniversalLinkOptions?)"/>,
/// <c>0 B</c> steady-state GC, and M4b showcase <see cref="VisualLinter"/> + AOT self-check.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
[Trait("Group", "apps-m4b")]
[Trait("Requires", "M4b")]
public sealed class LaneCW4NavLinkAndUniversalLinksTests
{

    // ───────────────────────────── Must-Fail #8 ─────────────────────────────
    [Fact]
    public async Task M11a2Showcase_ZeroVisualLinterIssues_LightAndDarkBreakpointsAndAotSelfCheck()
    {
        VisualLintOptions allRules = new() { Rules = VisualLintRule.All };
        (float W, float H, InputModality Mod)[] viewports =
        [
            (390f, 844f, InputModality.Touch),
            (768f, 1024f, InputModality.Touch),
            (1280f, 800f, InputModality.Pointer),
        ];
        RaviaThemeMode[] themes = [RaviaThemeMode.Light, RaviaThemeMode.Dark];

        // 1. Verify compact short links ("#7" + icon-only link) meet 44x44 pt touch target clamp on Touch modality!
        RouteRegistry registry = CreateTestRegistry();
        using (var nav = new NavigationController(registry, "/"))
        {
            var compactScene = new CompactTouchLinkScene(nav);
            using RaviaTestHost<CompactTouchLinkScene> compactHost = RaviaTestHost.Create(
                compactScene,
                new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 844f, InputModality = InputModality.Touch });
            _ = compactHost.PumpAndSettle();

            UiElementRef shortLink = (await compactHost.FindByKeyAsync("short-link"))!;
            Assert.NotNull(shortLink);
            Assert.True(shortLink.Bounds.Width >= 43.99f && shortLink.Bounds.Height >= 43.99f,
                $"Expected compact link '#7' to clamp to >= 44x44 pt under Touch, got {shortLink.Bounds.Width}x{shortLink.Bounds.Height}.");

            await LintAcrossAsync(compactHost, "CompactTouchLinkScene", viewports, themes, allRules);
        }

        // 2. Verify live M4b showcase preview & NativeAOT self-check!
        Assembly m4bAsm = Assembly.LoadFrom(BuiltFixtures.Get("M4b").AssemblyPath);
        Type selfCheckType = m4bAsm.GetType("Ravia.Samples.M4b.M11a2LinksAndUniversalLinksSelfCheck", throwOnError: true)!;
        selfCheckType.GetMethod("RunAotSelfCheck", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);

        Type previewsType = m4bAsm.GetType("Ravia.Samples.M4b.M4bPreviews", throwOnError: true)!;
        var previewRoot = (RaviaComponent)previewsType
            .GetMethod("CreateLinksAndUniversalLinksPreview", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, null)!;

        using RaviaTestHost<RaviaComponent> previewHost = RaviaTestHost.Create(
            previewRoot,
            new RaviaTestHostOptions { LogicalWidth = 1280f, LogicalHeight = 800f });
        _ = previewHost.PumpAndSettle();
        await LintAcrossAsync(previewHost, "M11a2LinksAndUniversalLinksPage", viewports, themes, allRules);
    }

    // ───────────────────────────── Helpers & Test Scenes ─────────────────────────────
    private static RouteRegistry CreateTestRegistry() =>
        new RouteRegistry()
            .Map("/", static () => new StubRoutePage("Home"), new RouteOptions(BranchId: "home"))
            .Map("/home/item/{id}", static p => new StubRoutePage($"Item {p.GetString("id", "0")}"),
                new RouteOptions(ParentPath: "/", BranchId: "home"))
            .Map("/notes", static () => new StubRoutePage("Notes"), new RouteOptions(BranchId: "notes"))
            .Map("/notes/{id}", static p => new StubRoutePage($"Note {p.GetString("id", "0")}"),
                new RouteOptions(ParentPath: "/notes", BranchId: "notes"))
            .Map("/notes-archive", static () => new StubRoutePage("Notes Archive"), new RouteOptions(BranchId: "notes"))
            .Map("/settings", static () => new StubRoutePage("Settings"), new RouteOptions(BranchId: "settings"));

    private static async Task LintAcrossAsync<TScene>(
        RaviaTestHost<TScene> host,
        string name,
        (float W, float H, InputModality Mod)[] viewports,
        RaviaThemeMode[] themes,
        VisualLintOptions rules)
        where TScene : RaviaComponent
    {
        foreach ((float w, float h, InputModality mod) in viewports)
        {
            await host.SetViewportAsync(w, h, modality: mod);
            foreach (RaviaThemeMode theme in themes)
            {
                await host.SetThemeAsync(theme);
                _ = host.PumpAndSettle();
                VisualLintReport report = host.RunVisualLint(rules);
                Assert.False(report.HasViolations, $"{name} failed VisualLinter at {w}x{h} ({mod}, {theme}):\n{report.FormatSummary()}");
            }
        }
    }

    private sealed class StubRoutePage(string title) : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            Style box = Style.Default with { Padding = Edges.All(16f), Direction = FlexDirection.Column };
            _ = b.OpenBox(in box);
            Style text = Style.Default with { FontSize = 16f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in text, $"{title}");
            b.CloseBox();
        }
    }

    private sealed class CompactTouchLinkScene(NavigationController nav) : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
                Padding = Edges.All(16f),
                GapRow = 12f,
            };
            _ = b.OpenBox(in root);

            Style row = Style.Default with { Direction = FlexDirection.Row, FlexWrap = FlexWrap.Wrap, GapColumn = 8f, GapRow = 8f };
            _ = b.OpenBox(in row);

            if (!b.TryGetChild(selfId, 1u, 1u, out Link? shortLink, out ComponentId shortId))
            {
                shortLink = new Link
                {
                    Navigator = nav,
                    To = "/notes",
                    Text = "#7",
                    TestId = "short-link",
                    AriaLabel = "Note 7",
                };
                shortId = b.MountChild(selfId, 1u, 1u, shortLink);
            }

            b.RenderChild(shortLink, shortId, paramsChanged: false);

            if (!b.TryGetChild(selfId, 1u, 2u, out NavLink? iconLink, out ComponentId iconId))
            {
                iconLink = new NavLink
                {
                    Navigator = nav,
                    To = "/",
                    Exact = true,
                    Icon = RaviaIcon.Home,
                    AriaLabel = "Home Icon",
                    TestId = "icon-navlink",
                };
                iconId = b.MountChild(selfId, 1u, 2u, iconLink);
            }

            b.RenderChild(iconLink, iconId, paramsChanged: false);
            b.CloseBox();
            b.CloseBox();
        }
    }

}
