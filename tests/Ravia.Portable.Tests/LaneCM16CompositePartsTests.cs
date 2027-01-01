using Acme.Controls;
using Ravia.Controls;
using Xunit;
using static Ravia.Tests.LaneCM16CompositePartsTestsSupport;

namespace Ravia.Portable.Tests;

/// <summary>
/// Lane C Wave 9D (<c>C9c</c> — <c>M16e.2</c> Composite Parts) blocking Must-Fail verification suite
/// (<c>C9c-MF3</c>–<c>C9c-MF5</c> and <c>L7/L9</c>) covering <see cref="NumericField"/> per-part
/// states/IME/safety, <see cref="DataGrid"/> once-per-frame resolution/selection/virtualization,
/// <see cref="TreeView{TItem}"/> LTR/RTL depth indentation &amp; pre-resolved idle parts, and part safety invariants.
/// </summary>
public sealed class LaneCM16CompositePartsTests
{
    private const uint NumericRootKey = 0x4E55_4D52u;
    private const uint NumericInputKey = 0x4E55_4D49u;
    private const uint NumericDecBtnKey = 0x4E55_4D44u;
    private const uint NumericIncBtnKey = 0x4E55_4D50u;

    [Fact]
    public void C9c_MF3_NumericFieldPartsPerPartStatesImeTypographyAndSafety_T5()
    {
        StyleOverride inputPartOverride = StyleOverride.Empty
            .WithFontSize(16f)
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithBorderBottom(2f)
            .WithBackdropBlur(4f);
        StyleOverride decDisabled = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.AppBackground))
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.Danger));
        StyleOverride incHover = StyleOverride.Empty
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.BadgeText));
        StyleOverride hostileStepper = StyleOverride.Empty
            .WithWidth(Dimension.Px(10f))
            .WithHeight(Dimension.Px(10f))
            .WithBorderWidth(0f)
            .WithBorderBottom(2f);

        StyleRuleEntry[] rules =
        [
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldInput, Variant: M16FakeStyleProviders.PrimaryVariant), in inputPartOverride),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldDecrement, State: StyleConditionBucket.Disabled), in decDisabled),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldIncrement, State: StyleConditionBucket.Hover), in incHover),
            new(new StyleRuleLookupKey(RaviaControlStyleTargets.NumericField, RaviaControlStyleTargets.NumericFieldIncrement), in hostileStepper),
        ];
        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(DesignSystemId.FromName("NfParts"), "NfParts", rules: rules);

        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.AttachStyleProvider(provider);
        var scene = new NumericPartsScene();
        ComponentId rootId = host.MountRoot(scene);

        // Initial mount frame to obtain mounted child ComponentIds.
        InteractionSnapshot emptyInit = default;
        RenderHostFrame(arena, host, rootId, 600f, 360f, in emptyInit, InputModality.Pointer);

        // 1. Hover ONLY Increment while Value == Min (0): increment gets hover Accent bg + BadgeText icon tint;
        //    decrement matches disabled: (AppBackground + Danger icon tint); input keeps root typography (17pt) when @part input omits typography!
        var hoverInc = new InteractionSnapshot(hoveredComponentId: scene.NormalId.Value, hoveredStableKey: NumericIncBtnKey);
        RenderHostFrame(arena, host, rootId, 600f, 360f, in hoverInc, InputModality.Pointer);

        int decIdx = FindNodeIndex(arena, scene.NormalId.Value, NumericDecBtnKey);
        int incIdx = FindNodeIndex(arena, scene.NormalId.Value, NumericIncBtnKey);
        int inIdx = FindNodeIndex(arena, scene.NormalId.Value, NumericInputKey);

        Assert.Equal(ColorToken.FromTheme(ThemeColorId.AppBackground), arena.ActiveNodes[decIdx].Style.Background);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Danger), arena.ActiveNodes[(int)arena.ActiveNodes[decIdx].FirstChildIndex].Style.TextColor);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), arena.ActiveNodes[incIdx].Style.Background);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.BadgeText), arena.ActiveNodes[(int)arena.ActiveNodes[incIdx].FirstChildIndex].Style.TextColor);
        Assert.Equal(17f, arena.ActiveNodes[inIdx].Style.FontSize); // Root typography preserved (s_inputVisualDefaults did NOT clobber)!
        Assert.Equal(Dimension.Px(34f), arena.ActiveNodes[incIdx].Style.Height); // Hostile 10px height rejected!

        // Disabled NumericField preserves TextMuted when @part input omits TextColor!
        int disInIdx = FindNodeIndex(arena, scene.DisabledId.Value, NumericInputKey);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.TextMuted), arena.ActiveNodes[disInIdx].Style.TextColor);

        // Primary variant: @part input overrides root typography cleanly (16pt + Accent) AND keeps focus ring + IME working!
        var focusPrimaryInput = new InteractionSnapshot(focusedComponentId: scene.PrimaryId.Value, focusedStableKey: NumericInputKey, isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 600f, 360f, in focusPrimaryInput, InputModality.Pointer);
        int primInIdx = FindNodeIndex(arena, scene.PrimaryId.Value, NumericInputKey);
        Assert.Equal(16f, arena.ActiveNodes[primInIdx].Style.FontSize);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), arena.ActiveNodes[primInIdx].Style.TextColor);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), arena.ActiveNodes[primInIdx].Style.ShadowColor);
        Assert.Equal(2f, arena.ActiveNodes[primInIdx].Style.ShadowSpread);
        Assert.Equal("nf-primary-input", FindTestId(host, (uint)primInIdx));
        Assert.Equal(AccessibilityRole.SpinButton, FindAccessibilityRole(host, (uint)FindNodeIndex(arena, scene.PrimaryId.Value, NumericRootKey)));

        // IME/UTF-8 edit + submit + invalid-input revert on blur.
        Assert.True(host.TextInputStates.SetTextUtf8(scene.PrimaryId, NumericInputKey, "88"u8, host));
        var inputEvt = new UiEvent(UiEventKind.Input, stableKey: NumericInputKey);
        var submitEvt = new UiEvent(UiEventKind.Submit, stableKey: NumericInputKey);
        host.DispatchEvent(scene.PrimaryId, slotId: 1, in inputEvt);
        host.DispatchEvent(scene.PrimaryId, slotId: 1, in submitEvt);
        Assert.Equal(88.0, scene.PrimaryValue, precision: 3);

        // Render frame so parent pushes updated PrimaryValue=88 into NumericField.Value before invalid edit + blur revert.
        RenderHostFrame(arena, host, rootId, 600f, 360f, in focusPrimaryInput, InputModality.Pointer);
        Assert.True(host.TextInputStates.SetTextUtf8(scene.PrimaryId, NumericInputKey, "bad"u8, host));
        var blurEvt = new UiEvent(UiEventKind.Blur, stableKey: NumericInputKey);
        host.DispatchEvent(scene.PrimaryId, slotId: 1, in inputEvt);
        host.DispatchEvent(scene.PrimaryId, slotId: 1, in blurEvt);
        Assert.Equal(88.0, scene.PrimaryValue, precision: 3);
        Assert.True(host.TextInputStates.TryGetTextUtf8(scene.PrimaryId.Value, NumericInputKey, out ReadOnlySpan<byte> revertedUtf8));
        Assert.Equal("88", System.Text.Encoding.UTF8.GetString(revertedUtf8));

        // 2. Focused stepper under hostile border-0 + border-b-2 still enforces 2f FocusRing & clears per-side borders!
        var focusInc = new InteractionSnapshot(focusedComponentId: scene.NormalId.Value, focusedStableKey: NumericIncBtnKey, isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 600f, 360f, in focusInc, InputModality.Pointer);
        int focusedIncIdx = FindNodeIndex(arena, scene.NormalId.Value, NumericIncBtnKey);
        Assert.Equal(2f, arena.ActiveNodes[focusedIncIdx].Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), arena.ActiveNodes[focusedIncIdx].Style.BorderColor);
        Assert.False(arena.TryGetNodeLayoutExt((uint)focusedIncIdx, out NodeLayoutExt incExt) && incExt.HasPerSideBorders);

        // 3. Touch modality enforces 44pt root MinHeight + 44pt stepper width despite hostile 10px rule, preserving locked 42pt inner fit!
        InteractionSnapshot empty = default;
        RenderHostFrame(arena, host, rootId, 600f, 360f, in empty, InputModality.Touch);
        int touchRootIdx = FindNodeIndex(arena, scene.NormalId.Value, NumericRootKey);
        int touchIncIdx = FindNodeIndex(arena, scene.NormalId.Value, NumericIncBtnKey);
        Assert.True(arena.ActiveNodes[touchRootIdx].Style.MinHeight.Value >= 44f);
        Assert.Equal(Dimension.Px(44f), arena.ActiveNodes[touchIncIdx].Style.Width);
        Assert.Equal(Dimension.Px(42f), arena.ActiveNodes[touchIncIdx].Style.Height);

        // 4. Unstyled="true" strips input padding & stepper bg while keeping readable TextPrimary ink & SpinButton semantics.
        int unInIdx = FindNodeIndex(arena, scene.UnstyledId.Value, NumericInputKey);
        int unIncIdx = FindNodeIndex(arena, scene.UnstyledId.Value, NumericIncBtnKey);
        Assert.Equal(Edges.Zero, arena.ActiveNodes[unInIdx].Style.Padding);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.TextPrimary), arena.ActiveNodes[unInIdx].Style.TextColor);
        Assert.Equal(ColorToken.Transparent, arena.ActiveNodes[unIncIdx].Style.Background);
    }

    private static AccessibilityRole FindAccessibilityRole(ComponentHost host, uint nodeIndex) =>
        host.AccessibilityMetadata.TryGetNodeMetadata(nodeIndex, out NodeMetadataSnapshot snap) && snap.HasRoleOverride
            ? snap.RoleOverride
            : default;

    private static string? FindTestId(ComponentHost host, uint nodeIndex) =>
        host.AccessibilityMetadata.TryGetNodeMetadata(nodeIndex, out NodeMetadataSnapshot snap)
            ? snap.TestId
            : null;

    private sealed class NumericPartsScene : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<double> s_onPrimary = static (o, v) =>
        {
            var self = (NumericPartsScene)o;
            self.PrimaryValue = v;
            self.StateHasChanged();
        };

        private readonly RaviaCallback<double> _onPrimary;
        public double PrimaryValue { get; set; } = 20.0;
        public ComponentId NormalId { get; private set; }
        public ComponentId DisabledId { get; private set; }
        public ComponentId PrimaryId { get; private set; }
        public ComponentId UnstyledId { get; private set; }

        public NumericPartsScene() => _onPrimary = new RaviaCallback<double>(this, s_onPrimary);

        public override void Render(scoped ref FrameBuilder b)
        {
            _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), GapRow = 8f });
            if (!b.TryGetChild(b.OwnerId, 1u, 1u, out NumericField? n1, out ComponentId n1Id))
            {
                n1 = new NumericField { Value = 0.0, Min = 0.0, Max = 100.0, Style = StyleOverride.Empty.WithFontSize(17f) };
                n1Id = b.MountChild(b.OwnerId, 1u, 1u, n1);
            }

            NormalId = n1Id;
            b.RenderChild(n1, n1Id, paramsChanged: true);

            if (!b.TryGetChild(b.OwnerId, 2u, 1u, out NumericField? n2, out ComponentId n2Id))
            {
                n2 = new NumericField { Value = 10.0, Disabled = true };
                n2Id = b.MountChild(b.OwnerId, 2u, 1u, n2);
            }

            DisabledId = n2Id;
            b.RenderChild(n2, n2Id, paramsChanged: true);

            if (!b.TryGetChild(b.OwnerId, 3u, 1u, out NumericField? n3, out ComponentId n3Id))
            {
                n3 = new NumericField
                {
                    StyleVariant = M16FakeStyleProviders.PrimaryVariant,
                    Style = StyleOverride.Empty.WithFontSize(18f),
                    TestId = "nf-primary-input",
                    AriaLabel = "Primary numeric",
                };
                n3Id = b.MountChild(b.OwnerId, 3u, 1u, n3);
            }

            n3.Value = PrimaryValue;
            n3.ValueChanged = _onPrimary;
            PrimaryId = n3Id;
            b.RenderChild(n3, n3Id, paramsChanged: true);

            if (!b.TryGetChild(b.OwnerId, 4u, 1u, out NumericField? n4, out ComponentId n4Id))
            {
                n4 = new NumericField { Value = 12.0, Unstyled = true };
                n4Id = b.MountChild(b.OwnerId, 4u, 1u, n4);
            }

            UnstyledId = n4Id;
            b.RenderChild(n4, n4Id, paramsChanged: true);
            b.CloseCol();
        }
    }
}
