using Acme.Controls;

namespace Ravia.Samples.M16.Shared;

/// <summary>
/// Shared <c>M16.0</c> overview scene rendering the non-friend two-assembly controls
/// (<c>Acme.Controls.Toolbar</c>, <c>Panel</c>, <c>Meter</c>, <c>Button</c>) alongside
/// <c>&lt;StyleScope Name="editor"&gt;</c>, <c>px-5</c>, and effect-clear isolation.
/// </summary>
public sealed class M16SharedOverviewScene : RaviaComponent
{
    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        IStyleProvider activeProvider = b.ActiveStyleProvider ?? M16FakeStyleProviders.Glass;

        Ravia.Style colStyle = Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            GapRow = 12f,
            Width = Dimension.Percent(100f),
        };
        _ = b.OpenCol(in colStyle, componentId: b.OwnerId.Value, stableKey: 1u);

        Ravia.Style subtitleStyle = Ravia.Style.Default with
        {
            FontSize = 14f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        _ = b.Text(in subtitleStyle, $"Frozen M16.0 Contract Overview — Active Provider: {activeProvider.Name} (v{activeProvider.Version})", stableKey: 2u);

        // Toolbar + Acme/Button + primitive Button with px-5 override.
        RenderMountedChild(ref b, 10u, static () => new Toolbar());
        RenderMountedChild(ref b, 11u, static () => new Button { Label = "Acme/Button" });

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
                FontSize = 14f,
                TextColor = applyStyle.TextColor,
            };
            _ = b.Text(in applyText, "Apply (editor + primary + px-5)"u8, stableKey: 21u);
            b.CloseButton();
        }

        // Packaged non-friend Panel + Meter (@part fill) + StyleScope component instance.
        RenderMountedChild(ref b, 12u, static () => new Panel());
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
