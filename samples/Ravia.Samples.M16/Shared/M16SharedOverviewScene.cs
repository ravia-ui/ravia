using Acme.Controls;

namespace Ravia.Samples.M16.Shared;

/// <summary>
/// Shared <c>M16.0</c> overview scene rendering the non-friend two-assembly controls
/// (<c>Acme.Controls.Toolbar</c>, <c>Panel</c>, <c>Meter</c>, <c>Button</c>) alongside
/// <c>&lt;StyleScope Name="editor"&gt;</c>, <c>px-5</c>, and effect-clear isolation.
/// </summary>
public sealed class M16SharedOverviewScene : RaviaComponent
{
    private static readonly StyleOverride s_toolbarStyle = StyleOverride.Empty
        .WithMinHeight(Dimension.Px(46f))
        .WithBackdropBlur(12f)
        .WithBackdropSaturation(1.35f)
        .WithBackdropFallbackColor(ColorToken.FromTheme(ThemeColorId.SurfaceElevated), forceSolid: false);

    private static readonly StyleOverride s_panelStyle = StyleOverride.Empty
        .WithMinHeight(Dimension.Px(82f))
        .WithBackdropBlur(12f)
        .WithBackdropSaturation(1.35f)
        .WithBackdropFallbackColor(ColorToken.FromTheme(ThemeColorId.Surface), forceSolid: false);

    private static readonly StyleOverride s_glassBlur = StyleOverride.Empty
        .WithBackdropBlur(12f)
        .WithBackdropSaturation(1.35f)
        .WithBackdropFallbackColor(ColorToken.FromTheme(ThemeColorId.Surface), forceSolid: false);

    private static readonly RenderFragmentDelegate s_toolbarContent = static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
    {
        Ravia.Style lbl = Ravia.Style.Default with
        {
            FontSize = 15f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        _ = fb.Text(in lbl, "Acme/Toolbar — Glass refracts & blurs the backdrop behind this bar"u8, stableKey: 101u);
    };

    private static readonly RenderFragmentDelegate s_panelContent = static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
    {
        Ravia.Style head = Ravia.Style.Default with
        {
            FontSize = 15f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        Ravia.Style body = Ravia.Style.Default with
        {
            FontSize = 14f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        _ = fb.Text(in head, "Acme/Panel — Packaged Non-Friend Control Surface"u8, stableKey: 102u);
        _ = fb.Text(in body, "Toggle Default / Glass / Compact above to see Liquid Glass refraction, Fresnel rim, and frosted blur."u8, stableKey: 103u);
    };

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        IStyleProvider activeProvider = b.ActiveStyleProvider ?? M16FakeStyleProviders.Glass;
        bool isGlass = activeProvider.Id == M16FakeStyleProviders.GlassId;

        Ravia.Style colStyle = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 12f,
            Width = Dimension.Percent(100f),
        };
        _ = b.OpenCol(in colStyle, componentId: b.OwnerId.Value, stableKey: 1u);

        Ravia.Style subtitleStyle = Ravia.Style.Default with
        {
            FontSize = 15f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        _ = b.Text(in subtitleStyle, $"Frozen M16.0 Contract Overview — Active Provider: {activeProvider.Name} (v{activeProvider.Version})", stableKey: 2u);

        // Toolbar + Acme/Button + primitive Button with px-5 override.
        if (!b.TryGetChild(b.OwnerId, 10u, 10u, out Toolbar? toolbar, out ComponentId toolbarId))
        {
            toolbar = new Toolbar { ChildContent = new RenderFragment(this, b.OwnerId, s_toolbarContent) };
            toolbarId = b.MountChild(b.OwnerId, 10u, 10u, toolbar);
        }

        toolbar.Style = isGlass ? s_toolbarStyle : StyleOverride.Empty.WithMinHeight(Dimension.Px(46f));
        b.RenderChild(toolbar, toolbarId, paramsChanged: true);

        if (!b.TryGetChild(b.OwnerId, 11u, 11u, out Button? acmeBtn, out ComponentId acmeBtnId))
        {
            acmeBtn = new Button { Label = "Acme/Button" };
            acmeBtnId = b.MountChild(b.OwnerId, 11u, 11u, acmeBtn);
        }

        acmeBtn.Style = isGlass
            ? StyleOverride.Merge(in s_glassBlur, StyleOverride.Empty.WithFontSize(15f))
            : StyleOverride.Empty.WithFontSize(15f);
        b.RenderChild(acmeBtn, acmeBtnId, paramsChanged: true);

        // Scoped editor section proving StyleScope pushes visual placement scope without emitting a node.
        using (StyleScopeHandle scope = b.PushStyleScope(M16FakeStyleProviders.EditorScope))
        {
            ComponentStyleContext btnCtx = b.GetComponentStyle(
                M16FakeStyleProviders.ButtonTarget,
                variant: M16FakeStyleProviders.PrimaryVariant);
            StyleOverride resolvedApply = btnCtx.ResolveRoot(
                StyleOverride.None,
                M16FakeStyleProviders.PaddingX(20f));
            Ravia.Style applyStyle = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolvedApply);
            uint applyIdx = b.OpenButton(in applyStyle, componentId: b.OwnerId.Value, stableKey: 20u);
            b.ApplyStyleChannels(applyIdx, in resolvedApply);
            Ravia.Style applyText = Ravia.Style.Default with
            {
                FontSize = 15f,
                TextColor = applyStyle.TextColor,
            };
            _ = b.Text(in applyText, "Apply (editor + primary + px-5)"u8, stableKey: 21u);
            b.CloseButton();
        }

        // Packaged non-friend Panel + Meter (@part fill) + StyleScope component instance.
        if (!b.TryGetChild(b.OwnerId, 12u, 12u, out Panel? panel, out ComponentId panelId))
        {
            panel = new Panel { ChildContent = new RenderFragment(this, b.OwnerId, s_panelContent) };
            panelId = b.MountChild(b.OwnerId, 12u, 12u, panel);
        }

        panel.Style = isGlass ? s_panelStyle : StyleOverride.Empty.WithMinHeight(Dimension.Px(82f));
        b.RenderChild(panel, panelId, paramsChanged: true);

        RenderMountedChild(ref b, 13u, static () => new Meter { Value = 0.72f });
        RenderMountedChild(ref b, 14u, static () => new StyleScope { Name = "editor" });

        b.CloseCol();
    }

    private static void RenderMountedChild<TChild>(ref FrameBuilder b, uint key, Func<TChild> factory)
        where TChild : RaviaComponent
    {
        if (!b.TryGetChild(b.OwnerId, key, key, out TChild? mounted, out ComponentId childId))
        {
            mounted = factory();
            childId = b.MountChild(b.OwnerId, key, key, mounted);
        }

        b.RenderChild(mounted, childId, paramsChanged: false);
    }
}
