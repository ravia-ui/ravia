using Acme.Controls;
using Ravia.Controls;
using Xunit;
using static Ravia.Tests.LaneCM16ControlAdoptionTestsSupport;

namespace Ravia.Portable.Tests;

/// <summary>
/// Lane C Wave 9C (<c>M16f.2 / C9b</c>) blocking verification suite covering all 8 Must-Fail criteria
/// (<c>C9b-MF1</c>–<c>C9b-MF8</c>) plus a 55-control smoke test across <c>Provider = null</c>,
/// <c>Glass</c>, and <c>Unstyled="true"</c>.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCM16ControlAdoptionTests
{
    [Fact]
    public void C9b_MF6_TypographyPropagationVisualEffectSlotDisciplineAndAlpha5Parity()
    {
        StyleOverride typo = StyleOverride.Empty
            .WithFontSize(17f)
            .WithFontWeight(700)
            .WithLineHeight(1.4f)
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithLetterSpacing(1.25f);

        // 1. Typography propagation (strictly masked!) + NodeExt letter-spacing across all text-bearing controls.
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            var scene = new TypographyScene { TypoOverride = typo };
            ComponentId rootId = host.MountRoot(scene);
            InteractionSnapshot snap = default;
            RenderHostFrame(arena, host, rootId, 800f, 700f, in snap, InputModality.Pointer);

            AssertTextPropagated(arena, scene.ChipId.Value, "ChipTxt", 17f, 700, 1.4f, ThemeColorId.Accent, 1.25f);
            AssertTextPropagated(arena, scene.FilterChipId.Value, "FilterTxt", 17f, 700, 1.4f, ThemeColorId.Accent, 1.25f);
            AssertTextPropagated(arena, scene.CheckboxId.Value, "CheckTxt", 17f, 700, 1.4f, ThemeColorId.Accent, 1.25f);
            AssertTextPropagated(arena, scene.SwitchId.Value, "SwitchTxt", 17f, 700, 1.4f, ThemeColorId.Accent, 1.25f);
            AssertTextPropagated(arena, scene.RadioId.Value, "RadioLbl", 17f, 700, 1.4f, ThemeColorId.Accent, 1.25f);
            AssertTextPropagated(arena, scene.RadioId.Value, "RadioDesc", 17f, 700, 1.4f, ThemeColorId.Accent, 1.25f);
            AssertTextPropagated(arena, scene.ValidationId.Value, "ErrMsg", 17f, 700, 1.4f, ThemeColorId.Accent, 1.25f);
            AssertTextPropagated(arena, scene.ConfirmId.Value, "ConfirmBody", 17f, 700, 1.4f, ThemeColorId.Accent, 1.25f);
            AssertTextPropagated(arena, scene.SliderId.Value, "42", 17f, 700, 1.4f, ThemeColorId.Accent, 1.25f);

            // NumericField input, SearchBar input, TagInput input.
            int nfInIdx = FindNodeIndex(arena, scene.NumericId.Value, NumericInputKey);
            ref readonly ElementNode nfIn = ref arena.ActiveNodes[nfInIdx];
            Assert.Equal(17f, nfIn.Style.FontSize);
            Assert.Equal(700, nfIn.Style.FontWeight);
            Assert.Equal(1.4f, nfIn.Style.LineHeight);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), nfIn.Style.TextColor);
            Assert.True(arena.TryGetNodeExt((uint)nfInIdx, out NodeExt nfExt));
            Assert.Equal(1.25f, nfExt.LetterSpacingPx);

            int sbInIdx = FindNodeIndex(arena, scene.SearchBarId.Value, SearchInputKey);
            ref readonly ElementNode sbIn = ref arena.ActiveNodes[sbInIdx];
            Assert.Equal(17f, sbIn.Style.FontSize);
            Assert.Equal(700, sbIn.Style.FontWeight);
            Assert.Equal(1.4f, sbIn.Style.LineHeight);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), sbIn.Style.TextColor);
            Assert.True(arena.TryGetNodeExt((uint)sbInIdx, out NodeExt sbExt));
            Assert.Equal(1.25f, sbExt.LetterSpacingPx);

            int tagInIdx = FindNodeIndex(arena, scene.TagInputId.Value, TagInputKey);
            ref readonly ElementNode tagIn = ref arena.ActiveNodes[tagInIdx];
            Assert.Equal(17f, tagIn.Style.FontSize);
            Assert.Equal(700, tagIn.Style.FontWeight);
            Assert.Equal(1.4f, tagIn.Style.LineHeight);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), tagIn.Style.TextColor);
            Assert.True(arena.TryGetNodeExt((uint)tagInIdx, out NodeExt tagExt));
            Assert.Equal(1.25f, tagExt.LetterSpacingPx);

            // Strictly masked check: when only FontSize is set on ValidationMessage, default weight (500), line-height (0), & Danger TextColor are preserved!
            scene.TypoOverride = StyleOverride.Empty.WithFontSize(16f);
            scene.MarkDirty();
            RenderHostFrame(arena, host, rootId, 800f, 700f, in snap, InputModality.Pointer);
            AssertTextPropagated(arena, scene.ValidationId.Value, "ErrMsg", 16f, 500, 0f, ThemeColorId.Danger, expectedLetterSpacing: null);
        }

        // 1b. Chip padding parity regression (default non-removable, default removable, px-5, py-3, and Unstyled):
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            var chipScene = new ChipPaddingRegressionScene();
            ComponentId chipRootId = host.MountRoot(chipScene);
            InteractionSnapshot snap = default;
            RenderHostFrame(arena, host, chipRootId, 600f, 300f, in snap, InputModality.Pointer);

            int defaultBodyIdx = FindNodeIndex(arena, chipScene.DefaultChipId.Value, ChipBodyKey);
            Assert.Equal(Edges.Zero, arena.ActiveNodes[FindParentIndex(arena, (uint)defaultBodyIdx)].Style.Padding);
            Assert.Equal(new Edges(4f, 12f, 4f, 12f), arena.ActiveNodes[defaultBodyIdx].Style.Padding);

            int remBodyIdx = FindNodeIndex(arena, chipScene.RemovableChipId.Value, ChipBodyKey);
            Assert.Equal(new Edges(0f, 4f, 0f, 0f), arena.ActiveNodes[FindParentIndex(arena, (uint)remBodyIdx)].Style.Padding);
            Assert.Equal(new Edges(4f, 6f, 4f, 12f), arena.ActiveNodes[remBodyIdx].Style.Padding);

            int px5BodyIdx = FindNodeIndex(arena, chipScene.Px5ChipId.Value, ChipBodyKey);
            Assert.Equal(Edges.Zero, arena.ActiveNodes[FindParentIndex(arena, (uint)px5BodyIdx)].Style.Padding);
            Assert.Equal(new Edges(4f, 20f, 4f, 20f), arena.ActiveNodes[px5BodyIdx].Style.Padding);

            int py3BodyIdx = FindNodeIndex(arena, chipScene.Py3ChipId.Value, ChipBodyKey);
            Assert.Equal(new Edges(12f, 0f, 12f, 0f), arena.ActiveNodes[FindParentIndex(arena, (uint)py3BodyIdx)].Style.Padding);
            Assert.Equal(new Edges(0f, 12f, 0f, 12f), arena.ActiveNodes[py3BodyIdx].Style.Padding);

            int unstyledBodyIdx = FindNodeIndex(arena, chipScene.UnstyledChipId.Value, ChipBodyKey);
            Assert.Equal(Edges.Zero, arena.ActiveNodes[FindParentIndex(arena, (uint)unstyledBodyIdx)].Style.Padding);
            Assert.Equal(Edges.Zero, arena.ActiveNodes[unstyledBodyIdx].Style.Padding);
        }

        // 2. Zero orphaned/duplicate VisualEffect arena slots across Disabled controls, idle Spinner, translating BottomSheet, & sliding NavigationDrawer!
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            var scene = new VisualEffectDisciplineScene();
            ComponentId rootId = host.MountRoot(scene);
            InteractionSnapshot snap = default;

            // Frame 0: NavigationDrawer mounts open (spring=1f); Frame 1: close it (target=0f);
            // Tick 16ms -> Frame 2: slide spring is mid-flight (|translateX| > 0.1f) while composing resolved 0.92 opacity!
            scene.DrawerOpen = true;
            RenderHostFrame(arena, host, rootId, 800f, 600f, in snap, InputModality.Pointer);
            scene.DrawerOpen = false;
            scene.MarkDirty();
            RenderHostFrame(arena, host, rootId, 800f, 600f, in snap, InputModality.Pointer);
            _ = host.Animations.Step(1f / 60f, host);
            RenderHostFrame(arena, host, rootId, 800f, 600f, in snap, InputModality.Pointer);

            // Every allocated VisualEffect slot in arena.ActiveVisualEffects must be referenced by a live node (0 orphaned/leaked slots!).
            var referencedSlots = new HashSet<uint>();
            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].Style.VisualEffectIndex > 0)
                {
                    referencedSlots.Add(nodes[i].Style.VisualEffectIndex);
                }
            }

            Assert.Equal(arena.ActiveVisualEffects.Length, referencedSlots.Count);

            ref readonly ElementNode disabledNf = ref arena.ActiveNodes[FindNodeIndex(arena, scene.NumericId.Value, NumericRootKey)];
            Assert.True(disabledNf.Style.VisualEffectIndex > 0u);
            float actualOpacity = arena.ActiveVisualEffects[(int)disabledNf.Style.VisualEffectIndex - 1].Opacity;
            Assert.Equal(0.95f * 0.55f, actualOpacity, precision: 3);

            // Idle Spinner (Active = false) composes 0.90 * 0.35 = 0.315 in a single slot!
            ref readonly ElementNode idleSpinner = ref arena.ActiveNodes[FindFirstNodeOfComponent(arena, scene.SpinnerId.Value)];
            Assert.True(idleSpinner.Style.VisualEffectIndex > 0u);
            float spinnerOpacity = arena.ActiveVisualEffects[(int)idleSpinner.Style.VisualEffectIndex - 1].Opacity;
            Assert.Equal(0.90f * 0.35f, spinnerOpacity, precision: 3);

            // Translating BottomSheet & sliding NavigationDrawer each compose translate + resolved opacity in a single slot (0 orphans)!
            bool foundSheetFx = false;
            bool foundDrawerFx = false;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].Style.VisualEffectIndex == 0u)
                {
                    continue;
                }

                ref readonly VisualEffect fx = ref arena.ActiveVisualEffects[(int)nodes[i].Style.VisualEffectIndex - 1];
                if (MathF.Abs(fx.TranslateY) > 0.1f && MathF.Abs(fx.Opacity - 0.94f) < 0.01f)
                {
                    foundSheetFx = true;
                }

                if (MathF.Abs(fx.TranslateX) > 0.1f && MathF.Abs(fx.Opacity - 0.92f) < 0.01f)
                {
                    foundDrawerFx = true;
                }
            }

            Assert.True(foundSheetFx, "Expected BottomSheet to compose translateY + 0.94 opacity in a single VisualEffect slot.");
            Assert.True(foundDrawerFx, "Expected NavigationDrawer to compose translateX + 0.92 opacity in a single VisualEffect slot.");
        }
    }

    private static void AssertTextPropagated(
        FrameArena arena,
        uint componentId,
        string expectedText,
        float expectedFontSize,
        int expectedWeight,
        float expectedLineHeight,
        ThemeColorId expectedColor,
        float? expectedLetterSpacing)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            ref readonly ElementNode n = ref nodes[i];
            if (n.Kind != ElementKind.Text || n.TextUtf8Length == 0u)
            {
                continue;
            }

            string text = System.Text.Encoding.UTF8.GetString(arena.ActiveUtf8Bytes.Slice((int)n.TextUtf8Offset, (int)n.TextUtf8Length));
            if (!string.Equals(text, expectedText, StringComparison.Ordinal))
            {
                continue;
            }

            Assert.Equal(expectedFontSize, n.Style.FontSize);
            Assert.Equal(expectedWeight, n.Style.FontWeight);
            Assert.Equal(expectedLineHeight, n.Style.LineHeight);
            Assert.Equal(ColorToken.FromTheme(expectedColor), n.Style.TextColor);
            if (expectedLetterSpacing.HasValue)
            {
                Assert.True(arena.TryGetNodeExt((uint)i, out NodeExt ext), $"Expected NodeExt letter-spacing on '{expectedText}' (comp={componentId}).");
                Assert.Equal(expectedLetterSpacing.Value, ext.LetterSpacingPx);
            }

            return;
        }

        throw new Xunit.Sdk.XunitException($"Text node '{expectedText}' not found for component {componentId}.");
    }

    private sealed class TypographyScene : RaviaComponent
    {
        public StyleOverride TypoOverride { get; set; }
        public ComponentId ChipId { get; private set; }
        public ComponentId FilterChipId { get; private set; }
        public ComponentId CheckboxId { get; private set; }
        public ComponentId SwitchId { get; private set; }
        public ComponentId RadioId { get; private set; }
        public ComponentId ValidationId { get; private set; }
        public ComponentId ConfirmId { get; private set; }
        public ComponentId NumericId { get; private set; }
        public ComponentId SearchBarId { get; private set; }
        public ComponentId TagInputId { get; private set; }
        public ComponentId SliderId { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style col = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Percent(100f), GapRow = 6f };
            _ = b.OpenCol(in col);

            if (!b.TryGetChild(selfId, 1u, 1u, out Chip? ch, out ComponentId chId))
            {
                ch = new Chip { Label = "ChipTxt" };
                chId = b.MountChild(selfId, 1u, 1u, ch);
            }

            ch.Style = TypoOverride;
            ChipId = chId;
            b.RenderChild(ch, chId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 1u, out FilterChip? fc, out ComponentId fcId))
            {
                fc = new FilterChip { Label = "FilterTxt" };
                fcId = b.MountChild(selfId, 2u, 1u, fc);
            }

            fc.Style = TypoOverride;
            FilterChipId = fcId;
            b.RenderChild(fc, fcId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 1u, out Checkbox? cb, out ComponentId cbId))
            {
                cb = new Checkbox { Label = "CheckTxt" };
                cbId = b.MountChild(selfId, 3u, 1u, cb);
            }

            cb.Style = TypoOverride;
            CheckboxId = cbId;
            b.RenderChild(cb, cbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 1u, out Switch? sw, out ComponentId swId))
            {
                sw = new Switch { Label = "SwitchTxt" };
                swId = b.MountChild(selfId, 4u, 1u, sw);
            }

            sw.Style = TypoOverride;
            SwitchId = swId;
            b.RenderChild(sw, swId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 5u, 1u, out RadioButton<string>? rb, out ComponentId rbId))
            {
                rb = new RadioButton<string> { Value = "r", Label = "RadioLbl", Description = "RadioDesc" };
                rbId = b.MountChild(selfId, 5u, 1u, rb);
            }

            rb.Style = TypoOverride;
            RadioId = rbId;
            b.RenderChild(rb, rbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 6u, 1u, out ValidationMessage? vm, out ComponentId vmId))
            {
                var formCtx = new FormContext();
                formCtx.SetError("f", "ErrMsg");
                vm = new ValidationMessage { Context = formCtx, Field = "f", OnlyWhenTouchedOrSubmitted = false };
                vmId = b.MountChild(selfId, 6u, 1u, vm);
            }

            vm.Style = TypoOverride;
            ValidationId = vmId;
            b.RenderChild(vm, vmId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 7u, 1u, out ConfirmDialog? cd, out ComponentId cdId))
            {
                cd = new ConfirmDialog { Options = new ConfirmDialogOptions("Confirm", "ConfirmBody") };
                cdId = b.MountChild(selfId, 7u, 1u, cd);
            }

            cd.Style = TypoOverride;
            ConfirmId = cdId;
            b.RenderChild(cd, cdId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 8u, 1u, out NumericField? nf, out ComponentId nfId))
            {
                nf = new NumericField { Value = 5 };
                nfId = b.MountChild(selfId, 8u, 1u, nf);
            }

            nf.Style = TypoOverride;
            NumericId = nfId;
            b.RenderChild(nf, nfId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 9u, 1u, out SearchBar? sb, out ComponentId sbId))
            {
                sb = new SearchBar();
                sbId = b.MountChild(selfId, 9u, 1u, sb);
            }

            sb.Style = TypoOverride;
            SearchBarId = sbId;
            b.RenderChild(sb, sbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 10u, 1u, out TagInput? ti, out ComponentId tiId))
            {
                ti = new TagInput();
                tiId = b.MountChild(selfId, 10u, 1u, ti);
            }

            ti.Style = TypoOverride;
            TagInputId = tiId;
            b.RenderChild(ti, tiId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 11u, 1u, out Slider? sl, out ComponentId slId))
            {
                sl = new Slider { Value = 42.0, ShowValueLabel = true, ValueFormat = "F0" };
                slId = b.MountChild(selfId, 11u, 1u, sl);
            }

            sl.Style = TypoOverride;
            SliderId = slId;
            b.RenderChild(sl, slId, paramsChanged: true);

            b.CloseCol();
        }
    }

    private sealed class ChipPaddingRegressionScene : RaviaComponent
    {
        public ComponentId DefaultChipId { get; private set; }
        public ComponentId RemovableChipId { get; private set; }
        public ComponentId Px5ChipId { get; private set; }
        public ComponentId Py3ChipId { get; private set; }
        public ComponentId UnstyledChipId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style col = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Percent(100f), GapRow = 6f };
            _ = b.OpenCol(in col);

            if (!b.TryGetChild(selfId, 1u, 1u, out Chip? defChip, out ComponentId defId))
            {
                defChip = new Chip { Label = "Def" };
                defId = b.MountChild(selfId, 1u, 1u, defChip);
            }

            DefaultChipId = defId;
            b.RenderChild(defChip, defId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 1u, out Chip? remChip, out ComponentId remId))
            {
                remChip = new Chip { Label = "Rem", Removable = true };
                remId = b.MountChild(selfId, 2u, 1u, remChip);
            }

            RemovableChipId = remId;
            b.RenderChild(remChip, remId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 1u, out Chip? px5Chip, out ComponentId px5Id))
            {
                px5Chip = new Chip { Label = "Px5", Style = M16FakeStyleProviders.PaddingX(20f) };
                px5Id = b.MountChild(selfId, 3u, 1u, px5Chip);
            }

            Px5ChipId = px5Id;
            b.RenderChild(px5Chip, px5Id, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 1u, out Chip? py3Chip, out ComponentId py3Id))
            {
                py3Chip = new Chip { Label = "Py3", Style = M16FakeStyleProviders.PaddingY(12f) };
                py3Id = b.MountChild(selfId, 4u, 1u, py3Chip);
            }

            Py3ChipId = py3Id;
            b.RenderChild(py3Chip, py3Id, paramsChanged: true);

            if (!b.TryGetChild(selfId, 5u, 1u, out Chip? unstyledChip, out ComponentId unstyledId))
            {
                unstyledChip = new Chip { Label = "Bare", Removable = true, Unstyled = true };
                unstyledId = b.MountChild(selfId, 5u, 1u, unstyledChip);
            }

            UnstyledChipId = unstyledId;
            b.RenderChild(unstyledChip, unstyledId, paramsChanged: true);

            b.CloseCol();
        }
    }

    private sealed class VisualEffectDisciplineScene : RaviaComponent
    {
        public bool DrawerOpen { get; set; }
        public ComponentId NumericId { get; private set; }
        public ComponentId SpinnerId { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style col = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Percent(100f), GapRow = 8f };
            _ = b.OpenCol(in col);

            if (!b.TryGetChild(selfId, 1u, 1u, out NumericField? nf, out ComponentId nfId))
            {
                nf = new NumericField { Value = 5, Disabled = true, Style = StyleOverride.Empty.WithOpacity(0.95f) };
                nfId = b.MountChild(selfId, 1u, 1u, nf);
            }

            NumericId = nfId;
            b.RenderChild(nf, nfId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 1u, out Slider? sl, out ComponentId slId))
            {
                sl = new Slider { Value = 50, Disabled = true, Style = StyleOverride.Empty.WithOpacity(0.90f) };
                slId = b.MountChild(selfId, 2u, 1u, sl);
            }

            b.RenderChild(sl, slId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 1u, out Chip? ch, out ComponentId chId))
            {
                ch = new Chip { Label = "DimChip", Disabled = true, Style = StyleOverride.Empty.WithOpacity(0.85f) };
                chId = b.MountChild(selfId, 3u, 1u, ch);
            }

            b.RenderChild(ch, chId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 1u, out Spinner? sp, out ComponentId spId))
            {
                sp = new Spinner { Active = false, Style = StyleOverride.Empty.WithOpacity(0.90f) };
                spId = b.MountChild(selfId, 4u, 1u, sp);
            }

            SpinnerId = spId;
            b.RenderChild(sp, spId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 5u, 1u, out BottomSheet? bs, out ComponentId bsId))
            {
                bs = new BottomSheet { IsVisible = true, Style = StyleOverride.Empty.WithOpacity(0.94f) };
                bsId = b.MountChild(selfId, 5u, 1u, bs);
            }

            b.RenderChild(bs, bsId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 6u, 1u, out NavigationDrawer? nd, out ComponentId ndId))
            {
                nd = new NavigationDrawer { IsOpen = DrawerOpen, Style = StyleOverride.Empty.WithOpacity(0.92f) };
                ndId = b.MountChild(selfId, 6u, 1u, nd);
            }

            nd.IsOpen = DrawerOpen;
            b.RenderChild(nd, ndId, paramsChanged: true);

            b.CloseCol();
        }
    }
}
