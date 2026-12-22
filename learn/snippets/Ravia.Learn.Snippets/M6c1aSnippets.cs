using Ravia.Bridge;
using Ravia.Testing;

namespace Ravia.Learn.Snippets;

/// <summary>Compile-checked snippets demonstrating M6c.1a visual effects, accessibility, foldables, and Hero transitions.</summary>
public static class M6c1aSnippets
{
    public static StyleOverride BuildFrostedGlassAndFourLayerShadow() =>
        StyleOverride.Empty
            .WithBackdropBlur(24f)
            .WithBackdropSaturation(1.5f)
            .WithBackdropFallbackColor(ColorToken.FromTheme(ThemeColorId.Surface))
            .WithShadows(
                new ShadowLayer(0f, 1f, 3f, 0f, ColorToken.FromRgba(0, 0, 0, 48)),
                new ShadowLayer(0f, 4f, 12f, 0f, ColorToken.FromRgba(0, 0, 0, 40)),
                new ShadowLayer(0f, 12f, 28f, -4f, ColorToken.FromRgba(0, 0, 0, 32)),
                new ShadowLayer(0f, 24f, 48f, -8f, ColorToken.FromRgba(37, 99, 235, 36)));

    public static StyleOverride BuildAmbientGlowOrb() =>
        StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Accent, alphaScale: 90))
            .WithBlur(64f);

    public static void ConfigureSystemThemeFollow(RaviaAppBuilder builder)
    {
        builder.UseTheme(followMode: ThemeFollowMode.System);
    }

    public static void SimulateReducedTransparencyAndFoldableHinge<TRoot>(RaviaTestHost<TRoot> host)
        where TRoot : RaviaComponent
    {
        var reduced = new AccessibilityPreferences(
            prefersReducedMotion: true,
            prefersReducedTransparency: true,
            systemColorScheme: SystemColorScheme.Dark);
        _ = host.SetAccessibilityPreferences(in reduced);

        DisplayFeatureRect hinge = new(408f, 0f, 24f, 720f, DisplayFeatureKind.Hinge);
        _ = host.SetDisplayFeatures([hinge]);
    }

    public sealed class HeroBadgeCard : RaviaComponent
    {
        private static readonly HeroKey AvatarKey = HeroKey.From("profile-avatar");
        private AccessibilityPreferences _prefs;

        protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
        {
            if (b.TryReadCascadingValue(name: null, out AccessibilityPreferences next) && next != _prefs)
            {
                _prefs = next;
                return true;
            }

            return false;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style badge = Style.Default with
            {
                Width = Dimension.Px(80f),
                Height = Dimension.Px(80f),
                BorderRadius = Corners.All(16f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
            };
            uint badgeNode = b.Box(in badge, selfId.Value, 1u);
            b.RegisterHeroTarget(selfId, AvatarKey, badgeNode);
        }
    }
}
