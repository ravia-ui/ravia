using System.Reflection;
using Acme.Controls;
using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Samples.M16.LaneC;
using Ravia.Samples.M16.Shared;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Lane C Wave 9A (<c>M16f.1 / C9a</c>) blocking verification suite for <see cref="RaviaControlStyleTargets"/>,
/// <see cref="ControlStyleInventory"/>, alpha.5-equivalent pre-adoption baselines for all 6 required controls
/// (<c>Button</c>, <c>Text</c>, <see cref="Slider"/>, <see cref="NumericField"/>, <see cref="DataGrid"/>,
/// <see cref="TreeView{TItem}"/>), <see cref="VisualLinter"/> matrix + fallback stimuli,
/// <see cref="LaneCShowcasePage"/> inside <see cref="M16ShowcaseShell"/>, and <c>0 B</c> steady-state GC
/// (<c>C9a-MF1</c>–<c>C9a-MF8</c>).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCM16ControlInventoryTests
{
    private const uint SliderTrackKey = 0x534C_4452u;
    private const uint NumericRootKey = 0x4E55_4D52u;
    private const uint NumericInputKey = 0x4E55_4D49u;
    private const uint NumericDecBtnKey = 0x4E55_4D44u;
    private const uint NumericIncBtnKey = 0x4E55_4D50u;
    private const uint GridRootKey = 0x4447_5254u;
    private const uint GridHeaderRowKey = 0x4447_4852u;
    private const uint TreeScrollKey = 0x5452_5356u;
    private const uint TreeRowKeySalt = 0x5452_5257u;

    [Fact]
    public void C9a_MF1_ControlInventoryCompletenessSignaturesVariantsAndTargetParity()
    {
        // 1. Public RaviaControlStyleTargets parity with frozen M16FakeStyleProviders byte-for-byte.
        Assert.Equal(M16FakeStyleProviders.ButtonTarget, RaviaControlStyleTargets.Button);
        Assert.Equal(M16FakeStyleProviders.TextTarget, RaviaControlStyleTargets.Text);
        Assert.Equal(M16FakeStyleProviders.BoxTarget, RaviaControlStyleTargets.Box);
        Assert.Equal(M16FakeStyleProviders.SliderTarget, RaviaControlStyleTargets.Slider);
        Assert.Equal(M16FakeStyleProviders.SliderThumbPart, RaviaControlStyleTargets.SliderThumb);

        Assert.Equal(StyleTargetId.ForQualified("Ravia.Controls/NumericField"), RaviaControlStyleTargets.NumericField);
        Assert.Equal(StyleTargetId.ForQualified("Ravia.Controls/DataGrid"), RaviaControlStyleTargets.DataGrid);
        Assert.Equal(StyleTargetId.ForQualified("Ravia.Controls/TreeView"), RaviaControlStyleTargets.TreeView);
        Assert.Equal(StyleTargetId.ForQualified("Ravia.Controls/ConfirmDialog"), RaviaControlStyleTargets.ConfirmDialog);
        Assert.Equal(StylePartId.FromName("track"), RaviaControlStyleTargets.SliderTrack);
        Assert.Equal(StylePartId.FromName("fill"), RaviaControlStyleTargets.SliderFill);
        Assert.Equal(StylePartId.FromName("input"), RaviaControlStyleTargets.NumericFieldInput);
        Assert.Equal(StylePartId.FromName("decrement"), RaviaControlStyleTargets.NumericFieldDecrement);
        Assert.Equal(StylePartId.FromName("increment"), RaviaControlStyleTargets.NumericFieldIncrement);
        Assert.Equal(StylePartId.FromName("header"), RaviaControlStyleTargets.DataGridHeader);
        Assert.Equal(StylePartId.FromName("row"), RaviaControlStyleTargets.DataGridRow);
        Assert.Equal(StylePartId.FromName("cell"), RaviaControlStyleTargets.DataGridCell);
        Assert.Equal(StylePartId.FromName("row"), RaviaControlStyleTargets.TreeViewRow);
        Assert.Equal(StylePartId.FromName("toggle"), RaviaControlStyleTargets.TreeViewToggle);
        Assert.Equal(StylePartId.FromName("label"), RaviaControlStyleTargets.TreeViewLabel);

        // 2. Reflection audit of 100% of public concrete RaviaComponent types in Ravia.Controls.
        Assembly controlsAsm = typeof(Slider).Assembly;
        Type[] reflectedControls = controlsAsm
            .GetTypes()
            .Where(static t => t.IsPublic && !t.IsAbstract && typeof(RaviaComponent).IsAssignableFrom(t))
            .OrderBy(static t => t.Name, StringComparer.Ordinal)
            .ToArray();

        Assert.True(reflectedControls.Length >= 50, $"Expected full Ravia.Controls catalog, found only {reflectedControls.Length} components.");
        Assert.Equal(
            0,
            controlsAsm.GetTypes().Count(static t => t.IsNestedPublic && !t.IsAbstract && typeof(RaviaComponent).IsAssignableFrom(t)));

        // Exhaustive audit of every public static StyleTargetId and StylePartId constant on RaviaControlStyleTargets.
        FieldInfo[] targetFields = typeof(RaviaControlStyleTargets).GetFields(BindingFlags.Public | BindingFlags.Static);
        int auditedTargets = 0;
        int auditedParts = 0;
        foreach (FieldInfo field in targetFields)
        {
            if (field.FieldType == typeof(StyleTargetId))
            {
                auditedTargets++;
                var id = (StyleTargetId)field.GetValue(null)!;
                Assert.True(id.IsValid, $"RaviaControlStyleTargets.{field.Name} must be valid.");
                bool isPrimitiveTarget = field.Name is "Button" or "Text" or "Box";
                StyleTargetId expected = isPrimitiveTarget
                    ? StyleTargetId.ForPrimitive(field.Name)
                    : StyleTargetId.ForQualified("Ravia.Controls/" + field.Name);
                Assert.Equal(expected, id);
                if (field.Name != "Box")
                {
                    Assert.True(
                        ControlStyleInventory.TryGetByTarget(id, out ControlStyleDescriptor targetDesc),
                        $"RaviaControlStyleTargets.{field.Name} must resolve in ControlStyleInventory.");
                    Assert.Equal(field.Name, targetDesc.ClrName);
                }
            }
            else if (field.FieldType == typeof(StylePartId))
            {
                auditedParts++;
                var partId = (StylePartId)field.GetValue(null)!;
                Assert.True(partId.IsValid, $"RaviaControlStyleTargets.{field.Name} must be valid.");
                (StyleTargetId ownerTarget, string expectedPartName) = field.Name switch
                {
                    "SliderTrack" => (RaviaControlStyleTargets.Slider, "track"),
                    "SliderFill" => (RaviaControlStyleTargets.Slider, "fill"),
                    "SliderThumb" => (RaviaControlStyleTargets.Slider, "thumb"),
                    "NumericFieldInput" => (RaviaControlStyleTargets.NumericField, "input"),
                    "NumericFieldDecrement" => (RaviaControlStyleTargets.NumericField, "decrement"),
                    "NumericFieldIncrement" => (RaviaControlStyleTargets.NumericField, "increment"),
                    "DataGridHeader" => (RaviaControlStyleTargets.DataGrid, "header"),
                    "DataGridRow" => (RaviaControlStyleTargets.DataGrid, "row"),
                    "DataGridCell" => (RaviaControlStyleTargets.DataGrid, "cell"),
                    "TreeViewRow" => (RaviaControlStyleTargets.TreeView, "row"),
                    "TreeViewToggle" => (RaviaControlStyleTargets.TreeView, "toggle"),
                    "TreeViewLabel" => (RaviaControlStyleTargets.TreeView, "label"),
                    _ => throw new Xunit.Sdk.XunitException($"Unhandled RaviaControlStyleTargets part field '{field.Name}'."),
                };
                Assert.Equal(StylePartId.FromName(expectedPartName), partId);
                Assert.True(ControlStyleInventory.TryGetByTarget(ownerTarget, out ControlStyleDescriptor ownerDesc));
                Assert.Contains(expectedPartName, ownerDesc.PlannedParts.Split('|'));
            }
        }

        Assert.Equal(58, auditedTargets);
        Assert.Equal(12, auditedParts);

        // Assert zero generic arity collisions when stripping `N.
        var reflectedByName = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (Type t in reflectedControls)
        {
            string shortName = StripGenericArity(t.Name);
            Assert.True(
                reflectedByName.TryAdd(shortName, t),
                $"Generic arity collision detected for Ravia.Controls component name '{shortName}'.");
        }

        // 3. Verify ControlStyleInventory.Entries has zero duplicates and covers 100% of reflected types + Button/Text primitives.
        ReadOnlySpan<ControlStyleDescriptor> entries = ControlStyleInventory.Entries;
        Assert.Equal(reflectedByName.Count + 2, entries.Length);
        Assert.Equal(entries.Length, ControlStyleInventory.Count);

        var seenTargets = new HashSet<ulong>();
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        var variantControls = new List<string>();
        int primitiveCount = 0;

        for (int i = 0; i < entries.Length; i++)
        {
            ControlStyleDescriptor d = entries[i];
            Assert.True(d.TargetId.IsValid, $"Invalid StyleTargetId on inventory entry '{d.ClrName}'.");
            Assert.False(string.IsNullOrWhiteSpace(d.ClrName));
            Assert.True(seenTargets.Add(d.TargetId.Value), $"Duplicate StyleTargetId on '{d.ClrName}'.");
            Assert.True(seenNames.Add(d.ClrName), $"Duplicate ClrName '{d.ClrName}'.");

            Assert.True(ControlStyleInventory.TryGetByTarget(d.TargetId, out ControlStyleDescriptor lookedUp));
            Assert.Equal(d.TargetId, lookedUp.TargetId);
            Assert.Equal(d.ClrName, lookedUp.ClrName);

            if (d.EntryPoint == ControlStyleEntryPoint.Primitive)
            {
                primitiveCount++;
                Assert.True(d.ClrName is "Button" or "Text", $"Unexpected primitive entry '{d.ClrName}'.");
                Assert.Equal(StyleTargetId.ForPrimitive(d.ClrName), d.TargetId);
                Assert.False(d.RequiresStyleVariantSelector);
                continue;
            }

            Assert.Equal(StyleTargetId.ForQualified("Ravia.Controls/" + d.ClrName), d.TargetId);
            Assert.True(
                reflectedByName.TryGetValue(d.ClrName, out Type? clrType),
                $"Inventory entry '{d.ClrName}' does not correspond to any public concrete RaviaComponent in Ravia.Controls.");

            PropertyInfo? styleProp = clrType!.GetProperty("Style", BindingFlags.Public | BindingFlags.Instance);
            ControlStyleEntryPoint expectedEntryPoint = styleProp is null
                ? ControlStyleEntryPoint.None
                : styleProp.PropertyType == typeof(StyleOverride)
                    ? ControlStyleEntryPoint.StyleOverride
                    : styleProp.PropertyType == typeof(StyleOverride?)
                        ? ControlStyleEntryPoint.NullableStyleOverride
                        : throw new Xunit.Sdk.XunitException($"Unexpected Style property type '{styleProp.PropertyType}' on '{d.ClrName}'.");
            Assert.Equal(expectedEntryPoint, d.EntryPoint);

            bool hasVariantProp = clrType.GetProperty("Variant", BindingFlags.Public | BindingFlags.Instance) is not null;
            Assert.Equal(hasVariantProp, d.RequiresStyleVariantSelector);
            if (d.RequiresStyleVariantSelector)
            {
                variantControls.Add(d.ClrName);
            }

            bool isGeneric = clrType.IsGenericTypeDefinition;
            Assert.Equal(isGeneric, (d.Minima.Invariants & ControlStructuralInvariants.GenericComponent) != 0);

            bool hasExtraStyleSlots = clrType
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Any(static p => p.Name != "Style" && (p.PropertyType == typeof(StyleOverride) || p.PropertyType == typeof(StyleOverride?)));
            Assert.Equal(hasExtraStyleSlots, (d.Channels & ControlStyleChannelSupport.HasExtraStyleSlots) != 0);
        }

        Assert.Equal(2, primitiveCount);
        foreach (string clrName in reflectedByName.Keys)
        {
            Assert.True(seenNames.Contains(clrName), $"Public concrete RaviaComponent '{clrName}' is missing from ControlStyleInventory.");
        }

        variantControls.Sort(StringComparer.Ordinal);
        Assert.Equal(["Chip", "ColorPicker", "TabBar", "Tabs"], variantControls);

        // Lookup misses (both invalid None early-return AND valid unregistered binary-search fallthrough) return false.
        Assert.False(ControlStyleInventory.TryGetByTarget(StyleTargetId.None, out ControlStyleDescriptor missing));
        Assert.Equal(default, missing);
        Assert.False(ControlStyleInventory.TryGetByTarget(RaviaControlStyleTargets.Box, out ControlStyleDescriptor missingBox));
        Assert.Equal(default, missingBox);
        Assert.False(ControlStyleInventory.TryGetByTarget(StyleTargetId.ForQualified("Acme/Unknown"), out ControlStyleDescriptor missingUnknown));
        Assert.Equal(default, missingUnknown);

        // Spot-check key pre-adoption descriptors required by C9b/C9c.
        Assert.True(ControlStyleInventory.TryGetByTarget(RaviaControlStyleTargets.NumericField, out ControlStyleDescriptor nf));
        Assert.Equal(ControlStyleEntryPoint.StyleOverride, nf.EntryPoint);
        Assert.Equal(36f, nf.Minima.PointerMinHeightPt);
        Assert.Equal(44f, nf.Minima.TouchMinHeightPt);
        Assert.Equal(ControlFocusRingTarget.InnerInputAndSteppers, nf.VisualDefaults.FocusRingTarget);
        Assert.False(nf.RequiresStyleVariantSelector);
        Assert.Equal("input|decrement|increment", nf.PlannedParts);
        Assert.True((nf.Minima.Invariants & ControlStructuralInvariants.InnerInputInset2Pt) != 0);

        Assert.True(ControlStyleInventory.TryGetByTarget(RaviaControlStyleTargets.Slider, out ControlStyleDescriptor sl));
        Assert.Equal(ControlStyleEntryPoint.StyleOverride, sl.EntryPoint);
        Assert.Equal(32f, sl.Minima.PointerMinHeightPt);
        Assert.Equal(44f, sl.Minima.TouchMinHeightPt);
        Assert.Equal(ControlFocusRingTarget.Thumb, sl.VisualDefaults.FocusRingTarget);
        Assert.Equal("track|fill|thumb", sl.PlannedParts);
        Assert.True((sl.Minima.Invariants & ControlStructuralInvariants.UnclippedHitBox) != 0);

        Assert.True(ControlStyleInventory.TryGetByTarget(RaviaControlStyleTargets.DataGrid, out ControlStyleDescriptor dg));
        Assert.Equal(ControlStyleEntryPoint.NullableStyleOverride, dg.EntryPoint);
        Assert.Equal("header|row|cell", dg.PlannedParts);
        Assert.True((dg.Minima.Invariants & ControlStructuralInvariants.ForcesLtrDirection) != 0);
        Assert.False((dg.Minima.Invariants & ControlStructuralInvariants.PreAdoptionFocusBorderOverwriteQuirk) != 0);

        Assert.True(ControlStyleInventory.TryGetByTarget(RaviaControlStyleTargets.TreeView, out ControlStyleDescriptor tv));
        Assert.Equal(ControlStyleEntryPoint.StyleOverride, tv.EntryPoint);
        Assert.Equal(120f, tv.Minima.MinHeightPt);
        Assert.Equal(32f, tv.Minima.PointerMinHeightPt);
        Assert.Equal(44f, tv.Minima.TouchMinHeightPt);
        Assert.Equal(ControlFocusRingTarget.Row, tv.VisualDefaults.FocusRingTarget);
        Assert.Equal("row|toggle|label", tv.PlannedParts);
        Assert.True((tv.Minima.Invariants & ControlStructuralInvariants.EnforcesZeroRowGap) != 0);

        Assert.True(ControlStyleInventory.TryGetByTarget(RaviaControlStyleTargets.ConfirmDialog, out ControlStyleDescriptor dlg));
        Assert.Equal(ControlStyleEntryPoint.StyleOverride, dlg.EntryPoint);
        Assert.True((dlg.Channels & ControlStyleChannelSupport.ReadsAccessibilityPreferences) != 0);

        Assert.True(ControlStyleInventory.TryGetByTarget(RaviaControlStyleTargets.InteractiveViewer, out ControlStyleDescriptor iv));
        Assert.Equal(ControlStyleEntryPoint.NullableStyleOverride, iv.EntryPoint);

        Assert.True(ControlStyleInventory.TryGetByTarget(RaviaControlStyleTargets.Accordion, out ControlStyleDescriptor acc));
        Assert.True((acc.Channels & ControlStyleChannelSupport.HasExtraStyleSlots) != 0);

        Assert.True(ControlStyleInventory.TryGetByTarget(RaviaControlStyleTargets.CapabilityView, out ControlStyleDescriptor cap));
        Assert.True((cap.Channels & ControlStyleChannelSupport.LayoutPatch) != 0);
        Assert.True((cap.Channels & ControlStyleChannelSupport.FxPatch) != 0);
        Assert.True((cap.Channels & ControlStyleChannelSupport.VisualEffect) != 0);
        Assert.True((cap.Channels & ControlStyleChannelSupport.ReadsAccessibilityPreferences) != 0);
    }

    [Fact]
    public void C9a_MF2_ButtonAndTextAlpha5PreAdoptionBaselines()
    {
        // (a) FrameBuilder.Button helper defaults: Pointer (36pt), Touch (44pt), hover & press visual defaults.
        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            var btnScene = new ButtonHelperBaselineScene();
            ComponentId rootId = host.MountRoot(btnScene);
            InteractionSnapshot snap = default;

            RenderHostFrame(arena, host, rootId, 480f, 320f, in snap, InputModality.Pointer);
            int btnIdx = FindNodeIndex(arena, rootId.Value, 10u);
            ref readonly ElementNode btn = ref arena.ActiveNodes[btnIdx];
            Assert.Equal(Dimension.Px(36f), btn.Style.MinHeight);
            Assert.Equal(Dimension.Auto, btn.Style.MinWidth);
            Assert.Equal(new Edges(8f, 14f, 8f, 14f), btn.Style.Padding);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.Surface), btn.Style.Background);
            Assert.Equal(1f, btn.Style.BorderWidth);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.BorderSubtle), btn.Style.BorderColor);
            Assert.Equal(Corners.All(8f), btn.Style.BorderRadius);

            uint labelIdx = btn.FirstChildIndex;
            Assert.NotEqual(ElementNode.NoneIndex, labelIdx);
            ref readonly ElementNode lbl = ref arena.ActiveNodes[(int)labelIdx];
            Assert.Equal(13f, lbl.Style.FontSize);
            Assert.Equal((ushort)600, lbl.Style.FontWeight);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.TextPrimary), lbl.Style.TextColor);

            // Hover & Press visual tints on FrameBuilder.Button helper.
            var hoverSnap = new InteractionSnapshot(hoveredComponentId: rootId.Value, hoveredStableKey: 10u);
            RenderHostFrame(arena, host, rootId, 480f, 320f, in hoverSnap, InputModality.Pointer);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.SurfaceHover), arena.ActiveNodes[FindNodeIndex(arena, rootId.Value, 10u)].Style.Background);

            var pressSnap = new InteractionSnapshot(pressedComponentId: rootId.Value, pressedStableKey: 10u);
            RenderHostFrame(arena, host, rootId, 480f, 320f, in pressSnap, InputModality.Pointer);
            Assert.Equal(ColorToken.FromTheme(ThemeColorId.SurfaceElevated), arena.ActiveNodes[FindNodeIndex(arena, rootId.Value, 10u)].Style.Background);

            // Touch modality: 44x44pt minimum.
            RenderHostFrame(arena, host, rootId, 480f, 320f, in snap, InputModality.Touch);
            ref readonly ElementNode touchBtn = ref arena.ActiveNodes[FindNodeIndex(arena, rootId.Value, 10u)];
            Assert.Equal(Dimension.Px(44f), touchBtn.Style.MinHeight);
            Assert.Equal(Dimension.Px(44f), touchBtn.Style.MinWidth);
        }

        // (b) <Button> primitive (ButtonDefaultStyle) + M16FakeStyleProviders Default / Glass / Compact oracle.
        Style btnDefault = FrameBuilder.ButtonDefaultStyle;
        Assert.Equal(Edges.Zero, btnDefault.Padding);
        Assert.Equal(ColorToken.Transparent, btnDefault.Background);
        Assert.Equal(0f, btnDefault.BorderWidth);
        Assert.Equal(FlexDirection.Row, btnDefault.Direction);
        Assert.Equal(AlignItems.Center, btnDefault.AlignItems);
        Assert.Equal(JustifyContent.Center, btnDefault.JustifyContent);

        // (c) <Text> primitive (Style.Default).
        Style textDefault = Style.Default;
        Assert.Equal(14f, textDefault.FontSize);
        Assert.Equal((ushort)400, textDefault.FontWeight);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.TextPrimary), textDefault.TextColor);
        Assert.Equal(0f, textDefault.LineHeight);

        using (var arena = new FrameArena())
        {
            var host = new ComponentHost();
            InteractionSnapshot snap = default;

            // Default provider: Button base (8/16), primary (Accent), editor (6/12), Text (14pt).
            host.AttachStyleProvider(M16FakeStyleProviders.Default);
            {
                FrameBuilder fb = arena.BeginFrame(640f, 360f, 1f, in snap, host);
                ComponentStyleContext defBtnCtx = fb.GetComponentStyle(RaviaControlStyleTargets.Button);
                Style defBtn = fb.BuildStyle(FrameBuilder.ButtonDefaultStyle, defBtnCtx.ResolveRoot(StyleOverride.None, StyleOverride.None));
                Assert.Equal(Edges.Symmetric(8f, 16f), defBtn.Padding);
                Assert.Equal(ColorToken.FromTheme(ThemeColorId.TextPrimary), defBtn.TextColor);

                ComponentStyleContext priCtx = fb.GetComponentStyle(RaviaControlStyleTargets.Button, variant: M16FakeStyleProviders.PrimaryVariant);
                Style priBtn = fb.BuildStyle(FrameBuilder.ButtonDefaultStyle, priCtx.ResolveRoot(StyleOverride.None, StyleOverride.None));
                Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), priBtn.Background);

                using (fb.PushStyleScope(M16FakeStyleProviders.EditorScope))
                {
                    ComponentStyleContext edCtx = fb.GetComponentStyle(RaviaControlStyleTargets.Button);
                    Style edBtn = fb.BuildStyle(FrameBuilder.ButtonDefaultStyle, edCtx.ResolveRoot(StyleOverride.None, StyleOverride.None));
                    Assert.Equal(Edges.Symmetric(6f, 12f), edBtn.Padding);
                }

                ComponentStyleContext txtCtx = fb.GetComponentStyle(RaviaControlStyleTargets.Text);
                Style resolvedText = fb.BuildStyle(Style.Default, txtCtx.ResolveRoot(StyleOverride.None, StyleOverride.None));
                Assert.Equal(14f, resolvedText.FontSize);
            }

            // Glass provider: Button base + px-5 + border-0 + backdrop-glass-none preserving inner shadow + Text (14pt).
            host.AttachStyleProvider(M16FakeStyleProviders.Glass);
            {
                FrameBuilder fb = arena.BeginFrame(640f, 360f, 1f, in snap, host);
                Style root = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
                _ = fb.OpenCol(in root);

                ComponentStyleContext glassCtx = fb.GetComponentStyle(RaviaControlStyleTargets.Button);
                StyleOverride glassBase = glassCtx.ResolveRoot(StyleOverride.None, StyleOverride.None);
                Style glassStyle = fb.BuildStyle(FrameBuilder.ButtonDefaultStyle, in glassBase);
                uint glassBtnIdx = fb.OpenButton(in glassStyle, stableKey: 20u);
                fb.ApplyStyleChannels(glassBtnIdx, in glassBase);
                fb.CloseButton();
                Assert.Equal(Edges.Symmetric(8f, 16f), glassStyle.Padding);
                Assert.Equal(1f, glassStyle.BorderWidth);
                Assert.Equal(Corners.All(12f), glassStyle.BorderRadius);
                Assert.Equal(Dimension.Px(96f), glassStyle.MinWidth);
                Assert.True(NodeHasFxKind(arena, glassBtnIdx, GpuFxKind.LiquidGlass));
                Assert.True(arena.GetNodeInnerShadows(glassBtnIdx).Length > 0);

                // px-5 + border-0 + backdrop-glass-none (preserves vertical padding 8pt, clears border 1->0, clears LiquidGlass while keeping InnerShadow).
                StyleOverride localOverrides = StyleOverride.Merge(
                    M16FakeStyleProviders.PaddingX(20f),
                    StyleOverride.Empty.WithBorderWidth(0f).ClearBackdropGlass());
                StyleOverride mergedGlass = glassCtx.ResolveRoot(StyleOverride.None, in localOverrides);
                Style mergedStyle = fb.BuildStyle(FrameBuilder.ButtonDefaultStyle, in mergedGlass);
                uint clearedIdx = fb.OpenButton(in mergedStyle, stableKey: 21u);
                fb.ApplyStyleChannels(clearedIdx, in mergedGlass);
                fb.CloseButton();

                Assert.Equal(new Edges(8f, 20f, 8f, 20f), mergedStyle.Padding);
                Assert.Equal(0f, mergedStyle.BorderWidth);
                Assert.False(NodeHasFxKind(arena, clearedIdx, GpuFxKind.LiquidGlass));
                Assert.True(arena.GetNodeInnerShadows(clearedIdx).Length > 0);

                ComponentStyleContext txtCtx = fb.GetComponentStyle(RaviaControlStyleTargets.Text);
                Style glassText = fb.BuildStyle(Style.Default, txtCtx.ResolveRoot(StyleOverride.None, StyleOverride.None));
                Assert.Equal(14f, glassText.FontSize);

                fb.CloseCol();
            }

            // Compact provider: Button base (4/8, w=120), editor (2/6), Text (13pt).
            host.AttachStyleProvider(M16FakeStyleProviders.Compact);
            {
                FrameBuilder fb = arena.BeginFrame(640f, 360f, 1f, in snap, host);
                ComponentStyleContext cmpCtx = fb.GetComponentStyle(RaviaControlStyleTargets.Button);
                Style cmpBtn = fb.BuildStyle(FrameBuilder.ButtonDefaultStyle, cmpCtx.ResolveRoot(StyleOverride.None, StyleOverride.None));
                Assert.Equal(Edges.Symmetric(4f, 8f), cmpBtn.Padding);
                Assert.Equal(Dimension.Px(120f), cmpBtn.Width);

                using (fb.PushStyleScope(M16FakeStyleProviders.EditorScope))
                {
                    ComponentStyleContext edCtx = fb.GetComponentStyle(RaviaControlStyleTargets.Button);
                    Style edBtn = fb.BuildStyle(FrameBuilder.ButtonDefaultStyle, edCtx.ResolveRoot(StyleOverride.None, StyleOverride.None));
                    Assert.Equal(Edges.Symmetric(2f, 6f), edBtn.Padding);
                }

                ComponentStyleContext txtCtx = fb.GetComponentStyle(RaviaControlStyleTargets.Text);
                Style cmpText = fb.BuildStyle(Style.Default, txtCtx.ResolveRoot(StyleOverride.None, StyleOverride.None));
                Assert.Equal(13f, cmpText.FontSize);
            }
        }
    }

    [Fact]
    public void C9a_MF3_SliderAlpha5PreAdoptionBaseline()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var scene = new SliderBaselineScene();
        ComponentId rootId = host.MountRoot(scene);
        InteractionSnapshot snap = default;

        // 1. Pointer baseline: 32pt hit container, MinWidth 60, ThumbHalfPt 10 padding, 4pt BorderStrong track, Accent fill, thumb focus ring, AccessibilityRole.Slider.
        RenderHostFrame(arena, host, rootId, 420f, 200f, in snap, InputModality.Pointer);
        int hitIdx = FindNodeIndex(arena, scene.SliderId.Value, SliderTrackKey);
        ref readonly ElementNode hit = ref arena.ActiveNodes[hitIdx];
        Assert.Equal(Dimension.Px(32f), hit.Style.Height);
        Assert.Equal(Dimension.Px(60f), hit.Style.MinWidth);
        Assert.Equal(new Edges(0f, 10f, 0f, 10f), hit.Style.Padding);
        Assert.Equal(AccessibilityRole.Slider, FindAccessibilityRole(host, (uint)hitIdx));

        uint trackIdx = hit.FirstChildIndex;
        Assert.NotEqual(ElementNode.NoneIndex, trackIdx);
        ref readonly ElementNode track = ref arena.ActiveNodes[(int)trackIdx];
        Assert.Equal(Dimension.Px(4f), track.Style.Height);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.BorderStrong), track.Style.Background);

        uint fillIdx = track.FirstChildIndex;
        Assert.NotEqual(ElementNode.NoneIndex, fillIdx);
        ref readonly ElementNode fill = ref arena.ActiveNodes[(int)fillIdx];
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), fill.Style.Background);

        uint thumbIdx = track.NextSiblingIndex;
        Assert.NotEqual(ElementNode.NoneIndex, thumbIdx);
        ref readonly ElementNode thumb = ref arena.ActiveNodes[(int)thumbIdx];
        Assert.Equal(2f, thumb.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), thumb.Style.BorderColor);

        // Focus ring renders on thumb (2.5f FocusRing).
        var focusedSnap = new InteractionSnapshot(
            focusedComponentId: scene.SliderId.Value,
            focusedStableKey: SliderTrackKey,
            isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 420f, 200f, in focusedSnap, InputModality.Pointer);
        hitIdx = FindNodeIndex(arena, scene.SliderId.Value, SliderTrackKey);
        thumbIdx = arena.ActiveNodes[(int)arena.ActiveNodes[hitIdx].FirstChildIndex].NextSiblingIndex;
        ref readonly ElementNode focusedThumb = ref arena.ActiveNodes[(int)thumbIdx];
        Assert.Equal(2.5f, focusedThumb.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), focusedThumb.Style.BorderColor);

        // 2. Touch baseline: 44pt hit height.
        RenderHostFrame(arena, host, rootId, 420f, 200f, in snap, InputModality.Touch);
        hitIdx = FindNodeIndex(arena, scene.SliderId.Value, SliderTrackKey);
        Assert.Equal(Dimension.Px(44f), arena.ActiveNodes[hitIdx].Style.Height);

        // 3. Non-vacuous merge: base (p-4 border bg-surface) + local (px-5 border-0 bg-transparent)
        //    -> vertical padding 16pt preserved, horizontal 20pt, border 1->0, bg transparent, role & drag preserved.
        StyleOverride baseCard = StyleOverride.Empty
            .WithPadding(Edges.All(16f))
            .WithBorderWidth(1f)
            .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BorderSubtle))
            .WithBackground(ColorToken.FromTheme(ThemeColorId.Surface));
        StyleOverride localPatch = StyleOverride.Merge(
            M16FakeStyleProviders.PaddingX(20f),
            StyleOverride.Empty.WithBorderWidth(0f).WithBackground(ColorToken.Transparent));
        scene.SliderStyle = StyleOverride.Merge(in baseCard, in localPatch);
        scene.MarkDirty();

        using var gpu = new RaviaGpuContext();
        RenderHostFrame(arena, host, rootId, 420f, 200f, in snap, InputModality.Pointer);
        gpu.ComputeLayout(arena);
        host.SyncPostLayoutMetrics(arena);
        RenderHostFrame(arena, host, rootId, 420f, 200f, in snap, InputModality.Pointer);
        gpu.ComputeLayout(arena);

        hitIdx = FindNodeIndex(arena, scene.SliderId.Value, SliderTrackKey);
        int outerIdx = FindParentNodeIndex(arena, (uint)hitIdx);
        ref readonly ElementNode outer = ref arena.ActiveNodes[outerIdx];
        Assert.Equal(new Edges(16f, 20f, 16f, 20f), outer.Style.Padding);
        Assert.Equal(0f, outer.Style.BorderWidth);
        Assert.Equal(ColorToken.Transparent, outer.Style.Background);
        Assert.Equal(AccessibilityRole.Slider, FindAccessibilityRole(host, (uint)hitIdx));

        // Drag interaction updates value and commits on PointerUp.
        LayoutBox hitBox = arena.ActiveLayoutBoxes[hitIdx];
        float startX = hitBox.X + 10f;
        float targetX = hitBox.X + hitBox.Width - 10f;
        float midY = hitBox.Y + (hitBox.Height * 0.5f);
        var down = new UiEvent(UiEventKind.PointerDown, pointerX: startX, pointerY: midY, stableKey: SliderTrackKey);
        var move = new UiEvent(UiEventKind.PointerMove, pointerX: targetX, pointerY: midY, stableKey: SliderTrackKey);
        var up = new UiEvent(UiEventKind.PointerUp, pointerX: targetX, pointerY: midY, stableKey: SliderTrackKey);
        host.DispatchEvent(scene.SliderId, ElementNode.SimpleEventSlot, in down);
        host.DispatchEvent(scene.SliderId, ElementNode.SimpleEventSlot, in move);
        host.DispatchEvent(scene.SliderId, ElementNode.SimpleEventSlot, in up);
        Assert.Equal(100.0, scene.SliderValue, precision: 3);
        Assert.Equal(1, scene.CommitCount);
    }

    [Fact]
    public void C9a_MF4_NumericFieldAlpha5PreAdoptionBaseline()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var scene = new NumericBaselineScene();
        ComponentId rootId = host.MountRoot(scene);
        InteractionSnapshot snap = default;

        // 1. Pointer baseline: 36pt root, 34pt inner input/steppers, Surface bg, BorderSubtle 1px, r=8, SpinButton role.
        RenderHostFrame(arena, host, rootId, 420f, 200f, in snap, InputModality.Pointer);
        int nfRootIdx = FindNodeIndex(arena, scene.NumericId.Value, NumericRootKey);
        int nfInputIdx = FindNodeIndex(arena, scene.NumericId.Value, NumericInputKey);
        int nfDecIdx = FindNodeIndex(arena, scene.NumericId.Value, NumericDecBtnKey);
        int nfIncIdx = FindNodeIndex(arena, scene.NumericId.Value, NumericIncBtnKey);

        ref readonly ElementNode nfRoot = ref arena.ActiveNodes[nfRootIdx];
        Assert.Equal(Dimension.Px(36f), nfRoot.Style.MinHeight);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Surface), nfRoot.Style.Background);
        Assert.Equal(1f, nfRoot.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.BorderSubtle), nfRoot.Style.BorderColor);
        Assert.Equal(Corners.All(8f), nfRoot.Style.BorderRadius);
        Assert.Equal(AccessibilityRole.SpinButton, FindAccessibilityRole(host, (uint)nfRootIdx));

        Assert.Equal(Dimension.Px(34f), arena.ActiveNodes[nfInputIdx].Style.Height);
        Assert.Equal(Dimension.Px(34f), arena.ActiveNodes[nfDecIdx].Style.Height);
        Assert.Equal(Dimension.Px(34f), arena.ActiveNodes[nfIncIdx].Style.Height);
        Assert.Equal("nf-baseline", FindTestId(host, (uint)nfInputIdx));

        // 2. Touch baseline: 44pt root, locked 42pt inner input/stepper fit.
        RenderHostFrame(arena, host, rootId, 420f, 200f, in snap, InputModality.Touch);
        Assert.Equal(Dimension.Px(44f), arena.ActiveNodes[FindNodeIndex(arena, scene.NumericId.Value, NumericRootKey)].Style.MinHeight);
        Assert.Equal(Dimension.Px(42f), arena.ActiveNodes[FindNodeIndex(arena, scene.NumericId.Value, NumericInputKey)].Style.Height);
        Assert.Equal(Dimension.Px(42f), arena.ActiveNodes[FindNodeIndex(arena, scene.NumericId.Value, NumericDecBtnKey)].Style.Height);
        Assert.Equal(Dimension.Px(42f), arena.ActiveNodes[FindNodeIndex(arena, scene.NumericId.Value, NumericIncBtnKey)].Style.Height);

        // 3. Inner input focus ring active when keyboard-focused (rendered via 2pt FocusRing shadow spread).
        var focusedInputSnap = new InteractionSnapshot(
            focusedComponentId: scene.NumericId.Value,
            focusedStableKey: NumericInputKey,
            isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 420f, 200f, in focusedInputSnap, InputModality.Pointer);
        ref readonly ElementNode focusedInput = ref arena.ActiveNodes[FindNodeIndex(arena, scene.NumericId.Value, NumericInputKey)];
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), focusedInput.Style.ShadowColor);
        Assert.Equal(2f, focusedInput.Style.ShadowSpread);

        // 4. Local px-5 + border-0 clears root border 1->0, applies 20pt horizontal padding, keeps steppers & editability working.
        scene.NumericStyle = StyleOverride.Merge(
            M16FakeStyleProviders.PaddingX(20f),
            StyleOverride.Empty.WithBorderWidth(0f));
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 420f, 200f, in snap, InputModality.Pointer);
        ref readonly ElementNode styledRoot = ref arena.ActiveNodes[FindNodeIndex(arena, scene.NumericId.Value, NumericRootKey)];
        Assert.Equal(0f, styledRoot.Style.BorderWidth);
        Assert.Equal(new Edges(0f, 20f, 0f, 20f), styledRoot.Style.Padding);

        // Stepper click increments value cleanly.
        var incClick = new UiEvent(UiEventKind.Click, stableKey: NumericIncBtnKey);
        host.DispatchEvent(scene.NumericId, ElementNode.SimpleEventSlot, in incClick);
        Assert.Equal(25.0, scene.NumericValue, precision: 3);

        // Input editability: write buffer + Submit commits value.
        Assert.True(host.TextInputStates.SetTextUtf8(scene.NumericId, NumericInputKey, "42"u8, host));
        var inputEvt = new UiEvent(UiEventKind.Input, stableKey: NumericInputKey);
        var submitEvt = new UiEvent(UiEventKind.Submit, stableKey: NumericInputKey);
        host.DispatchEvent(scene.NumericId, slotId: 1, in inputEvt);
        host.DispatchEvent(scene.NumericId, slotId: 1, in submitEvt);
        Assert.Equal(42.0, scene.NumericValue, precision: 3);
    }

    [Fact]
    public void C9a_MF5_DataGridAlpha5PreAdoptionBaseline()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var host = new ComponentHost();
        var scene = new DataGridBaselineScene { WrapInRtl = true };
        ComponentId rootId = host.MountRoot(scene);
        InteractionSnapshot snap = default;

        // 1. Default baseline under RTL parent: LTR isolation, Surface bg, 1px BorderSubtle, r=6, Table/TableRow roles, 36pt sticky header/row height.
        RenderHostFrame(arena, host, rootId, 460f, 240f, in snap, InputModality.Pointer);
        gpu.ComputeLayout(arena);
        host.SyncPostLayoutMetrics(arena);
        RenderHostFrame(arena, host, rootId, 460f, 240f, in snap, InputModality.Pointer);
        gpu.ComputeLayout(arena);

        int gridIdx = FindNodeIndex(arena, scene.GridId.Value, GridRootKey);
        ref readonly ElementNode gridRoot = ref arena.ActiveNodes[gridIdx];
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Surface), gridRoot.Style.Background);
        Assert.Equal(1f, gridRoot.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.BorderSubtle), gridRoot.Style.BorderColor);
        Assert.Equal(Corners.All(6f), gridRoot.Style.BorderRadius);
        Assert.Equal(AccessibilityRole.Table, FindAccessibilityRole(host, (uint)gridIdx));

        int headerRowIdx = FindNodeIndex(arena, scene.GridId.Value, GridHeaderRowKey);
        ref readonly ElementNode headerRow = ref arena.ActiveNodes[headerRowIdx];
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.SurfaceElevated), headerRow.Style.Background);
        Assert.Equal(Dimension.Px(36f), headerRow.Style.Height);
        Assert.Equal(AccessibilityRole.TableRow, FindAccessibilityRole(host, (uint)headerRowIdx));
        Assert.Equal(36f, scene.MountedGrid!.RowHeight);
        Assert.Equal(36f, scene.MountedGrid.HeaderHeight);

        // Verify LTR isolation under RTL parent: column 0 header X < column 1 header X.
        uint colHeaderStripIdx = headerRow.FirstChildIndex;
        uint col0Idx = arena.ActiveNodes[(int)colHeaderStripIdx].FirstChildIndex;
        uint col1Idx = arena.ActiveNodes[(int)col0Idx].NextSiblingIndex;
        LayoutBox col0Box = arena.ActiveLayoutBoxes[(int)col0Idx];
        LayoutBox col1Box = arena.ActiveLayoutBoxes[(int)col1Idx];
        Assert.True(col0Box.X < col1Box.X, $"Expected DataGrid LTR isolation under RTL parent (col0.X={col0Box.X}, col1.X={col1Box.X}).");

        // 2. Keyboard focus ring baseline (1.5px FocusRing) AND locked alpha.5 pre-adoption border-0 focus-border overwrite quirk.
        var focusedGridSnap = new InteractionSnapshot(
            focusedComponentId: scene.GridId.Value,
            focusedStableKey: GridRootKey,
            isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 460f, 240f, in focusedGridSnap, InputModality.Pointer);
        ref readonly ElementNode focusedRoot = ref arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridRootKey)];
        Assert.Equal(1.5f, focusedRoot.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), focusedRoot.Style.BorderColor);

        // Apply border-0 while focused: C9b Safety layer preserves the 1.5f FocusRing border;
        // when unfocused, border-0 cleanly clears the default 1px border to 0f.
        scene.GridStyle = StyleOverride.Empty.WithBorderWidth(0f);
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 460f, 240f, in focusedGridSnap, InputModality.Pointer);
        ref readonly ElementNode focusSafeRoot = ref arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridRootKey)];
        Assert.Equal(1.5f, focusSafeRoot.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), focusSafeRoot.Style.BorderColor);

        RenderHostFrame(arena, host, rootId, 460f, 240f, in snap, InputModality.Pointer);
        ref readonly ElementNode unfocusedClearedRoot = ref arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridRootKey)];
        Assert.Equal(0f, unfocusedClearedRoot.Style.BorderWidth);

        // 3. Under px-5, horizontal padding applies cleanly and keyboard selection navigation remains preserved.
        scene.GridStyle = M16FakeStyleProviders.PaddingX(20f);
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 460f, 240f, in focusedGridSnap, InputModality.Pointer);
        ref readonly ElementNode pxRoot = ref arena.ActiveNodes[FindNodeIndex(arena, scene.GridId.Value, GridRootKey)];
        Assert.Equal(new Edges(0f, 20f, 0f, 20f), pxRoot.Style.Padding);

        var rightKey = new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Right, stableKey: GridRootKey);
        host.DispatchEvent(scene.GridId, slotId: 5, in rightKey);
        Assert.False(scene.Selection.IsEmpty);
        Assert.Equal(new DataGridCell(0, 1), scene.Selection.Active);
    }

    [Fact]
    public void C9a_MF6_TreeViewAlpha5PreAdoptionBaseline()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var scene = new TreeViewBaselineScene();
        ComponentId rootId = host.MountRoot(scene);
        InteractionSnapshot snap = default;

        // 1. Pointer baseline: MinHeight 120, Surface bg, BorderSubtle 1px, r=8, inner content padding 4 & GapRow 0, Group role, 32pt rows.
        RenderHostFrame(arena, host, rootId, 420f, 260f, in snap, InputModality.Pointer);
        int scrollIdx = FindNodeIndex(arena, scene.TreeId.Value, TreeScrollKey);
        ref readonly ElementNode scroll = ref arena.ActiveNodes[scrollIdx];
        Assert.Equal(Dimension.Px(120f), scroll.Style.MinHeight);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Surface), scroll.Style.Background);
        Assert.Equal(1f, scroll.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.BorderSubtle), scroll.Style.BorderColor);
        Assert.Equal(Corners.All(8f), scroll.Style.BorderRadius);
        Assert.Equal(AccessibilityRole.Group, FindAccessibilityRole(host, (uint)scrollIdx));
        ref readonly ElementNode scrollContent = ref arena.ActiveNodes[(int)scroll.FirstChildIndex];
        Assert.Equal(Edges.All(4f), scrollContent.Style.Padding);
        Assert.Equal(0f, scrollContent.Style.GapRow);

        uint firstRowKey = TreeRowKeySalt ^ 1u;
        int firstRowIdx = FindNodeIndex(arena, scene.TreeId.Value, firstRowKey);
        Assert.Equal(Dimension.Px(32f), arena.ActiveNodes[firstRowIdx].Style.MinHeight);

        // Row focus ring (1px FocusRing).
        var focusedRowSnap = new InteractionSnapshot(
            focusedComponentId: scene.TreeId.Value,
            focusedStableKey: firstRowKey,
            isKeyboardFocus: true);
        RenderHostFrame(arena, host, rootId, 420f, 260f, in focusedRowSnap, InputModality.Pointer);
        ref readonly ElementNode focusedRow = ref arena.ActiveNodes[FindNodeIndex(arena, scene.TreeId.Value, firstRowKey)];
        Assert.Equal(1f, focusedRow.Style.BorderWidth);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.FocusRing), focusedRow.Style.BorderColor);

        // 2. Touch baseline: 44pt row MinHeight.
        RenderHostFrame(arena, host, rootId, 420f, 260f, in snap, InputModality.Touch);
        Assert.Equal(Dimension.Px(44f), arena.ActiveNodes[FindNodeIndex(arena, scene.TreeId.Value, firstRowKey)].Style.MinHeight);

        // 3. Structural invariant: local gap override is clamped back to GapRow == 0f; local px-5 preserves 4pt vertical padding & border-0 clears border.
        scene.TreeStyle = StyleOverride.Merge(
            StyleOverride.Empty.WithGap(14f).WithBorderWidth(0f),
            M16FakeStyleProviders.PaddingX(20f));
        scene.MarkDirty();
        RenderHostFrame(arena, host, rootId, 420f, 260f, in snap, InputModality.Pointer);
        ref readonly ElementNode styledScroll = ref arena.ActiveNodes[FindNodeIndex(arena, scene.TreeId.Value, TreeScrollKey)];
        ref readonly ElementNode styledContent = ref arena.ActiveNodes[(int)styledScroll.FirstChildIndex];
        Assert.Equal(0f, styledContent.Style.GapRow);
        Assert.Equal(new Edges(4f, 20f, 4f, 20f), styledContent.Style.Padding);
        Assert.Equal(0f, styledScroll.Style.BorderWidth);
    }

    [Fact]
    public async Task C9a_MF7_VisualLinterThemesTouchAndGlassOpaqueFallback()
    {
        // 1. LaneCShowcasePage standalone at 904x470 across Light, Dark, HighContrast Dark, and HighContrast Light.
        using (RaviaTestHost<LaneCShowcasePage> standaloneHost = RaviaTestHost.Create(
            new LaneCShowcasePage(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 904f,
                LogicalHeight = 470f,
                DpiScale = 1f,
                InputModality = InputModality.Pointer,
            }))
        {
            standaloneHost.ComponentHost.AttachStyleProvider(M16FakeStyleProviders.Default);
            standaloneHost.PumpAndSettle();

            AssertVisualLintAcrossFourThemes(standaloneHost, VisualLintOptions.Default);
        }

        // 2. LaneCShowcasePage mounted inside M16ShowcaseShell (tab = 3) at 960x620.
        var shell = new M16ShowcaseShell(initialTab: 3);
        using (RaviaTestHost<M16ShowcaseShell> shellHost = RaviaTestHost.Create(
            shell,
            new RaviaTestHostOptions
            {
                LogicalWidth = 960f,
                LogicalHeight = 620f,
                DpiScale = 1f,
                InputModality = InputModality.Pointer,
            }))
        {
            shell.AttachHost(shellHost.ComponentHost);
            shellHost.ComponentHost.AttachStyleProvider(M16FakeStyleProviders.Default);
            shellHost.PumpAndSettle();

            // Across Light, Dark, HighContrast Dark, and HighContrast Light:
            // verify 0 layout/overflow/truncation/overlap violations across entire shell + LaneCShowcasePage,
            // and 0 violations across all 5 rules inside the entire LaneCShowcasePage body (excluding only M16ShowcaseShell's own header pills at Y < 96pt).
            var shellSafeOptions = new VisualLintOptions
            {
                Rules = VisualLintRule.All,
                IgnoreNode = static n => n.Bounds.Bottom < 96f && n.Text is "Default" or "Glass" or "Compact" or "System" or "Light" or "Dark" or "Overview" or "Lane A" or "Lane B" or "Lane C" or "Lane D" or "Lane E",
            };
            var layoutOnlyAllNodes = new VisualLintOptions
            {
                Rules = VisualLintRule.ChildOverflow | VisualLintRule.TextTruncation | VisualLintRule.InteractiveOverlap,
            };

            ThemePalette[] allPalettes =
            [
                ThemePalettes.Light,
                ThemePalettes.Dark,
                CreateHighContrastDarkPalette(),
                CreateHighContrastLightPalette(),
            ];
            for (int i = 0; i < allPalettes.Length; i++)
            {
                shellHost.SetTheme(allPalettes[i]);
                shellHost.SetAccessibilityPreferences(new AccessibilityPreferences(prefersHighContrast: i >= 2));
                shellHost.PumpAndSettle();

                VisualLintReport layoutReport = shellHost.RunVisualLint(layoutOnlyAllNodes);
                Assert.False(layoutReport.HasViolations, $"Shell+LaneC layout violation on palette#{i}:\n{layoutReport.FormatSummary()}");

                VisualLintReport laneCReport = shellHost.RunVisualLint(shellSafeOptions);
                Assert.False(laneCReport.HasViolations, $"LaneCShowcasePage violation inside shell on palette#{i}:\n{laneCReport.FormatSummary()}");
            }
        }

        // 3. Touch-target matrix across all 6 controls under InputModality.Touch
        //    (explicit 44pt DataGrid touch config; locked 42pt alpha.5 NumericField inner fit explicitly accounted for).
        var touchScene = new TouchBaselineMatrixScene();
        using (RaviaTestHost<TouchBaselineMatrixScene> touchHost = RaviaTestHost.Create(
            touchScene,
            new RaviaTestHostOptions
            {
                LogicalWidth = 480f,
                LogicalHeight = 760f,
                DpiScale = 1f,
                InputModality = InputModality.Touch,
            }))
        {
            touchHost.ComponentHost.AttachStyleProvider(M16FakeStyleProviders.Default);
            touchHost.PumpAndSettle();

            // Verify NumericField's inner input/steppers are indeed the locked alpha.5 42pt fit (and nothing else fails 44pt).
            VisualLintReport rawTouch = touchHost.RunVisualLint(VisualLintOptions.Default);
            foreach (VisualLintViolation v in rawTouch.Violations)
            {
                Assert.Equal(VisualLintRule.TouchTargetSize, v.Rule);
                Assert.Equal(touchScene.NumericId.Value, touchHost.Arena.ActiveNodes[(int)v.NodeIndex].ComponentId);
                Assert.True(
                    v.Bounds.Height >= 41.9f && v.Bounds.Height <= 42.1f,
                    $"Unexpected touch violation outside locked 42pt NumericField inner fit: {v.Message} ({v.Bounds.Width}x{v.Bounds.Height})");
            }

            // Excluding NumericField's locked 42pt alpha.5 inner fit, 0 violations remain across all 6 controls under Touch.
            var touchOpts = new VisualLintOptions
            {
                Rules = VisualLintRule.All,
                IgnoreNode = n => n.ComponentId == touchScene.NumericId.Value &&
                    n.Bounds.Height is >= 41.9f and <= 42.1f,
            };
            touchHost.AssertNoVisualIssues(touchOpts);
        }

        // 4. RenderCapabilities.None + PrefersReducedTransparency opaque fallback on Button & Text Glass oracle.
        using (RaviaTestHost<GlassOracleScene> glassHost = RaviaTestHost.Create(
            new GlassOracleScene(),
            new RaviaTestHostOptions
            {
                LogicalWidth = 420f,
                LogicalHeight = 200f,
                DpiScale = 1f,
                RendererMode = RaviaRendererMode.SoftwareOnly,
                InitialRenderCapabilities = RenderCapabilities.AllGpu,
            }))
        {
            glassHost.ComponentHost.AttachStyleProvider(M16FakeStyleProviders.Glass);
            glassHost.PumpAndSettle();

            CapabilityFallbackReport capReport = await glassHost.AssertCapabilityDisabledFallbackAsync(
                RenderCapabilities.LiquidGlass | RenderCapabilities.InnerShadow,
                interactiveControlTarget: UiTarget.ByKey("glass-oracle-btn"));
            Assert.True(capReport.InteractiveControlHitTestable);
            Assert.Equal(0, capReport.IdleFramesSubmitted);

            ReducedTransparencyReport rtReport = await glassHost.AssertReducedTransparencyFallbackAsync();
            Assert.Equal(0, rtReport.IdleFramesSubmitted);
        }
    }

    [Fact]
    public void C9a_MF8_ZeroGcSteadyStateAndFileLocGates()
    {
        // 1. ControlStyleInventory.TryGetByTarget steady-state 0 B GC.
        StyleTargetId[] lookupTargets =
        [
            RaviaControlStyleTargets.Button,
            RaviaControlStyleTargets.Text,
            RaviaControlStyleTargets.Slider,
            RaviaControlStyleTargets.NumericField,
            RaviaControlStyleTargets.DataGrid,
            RaviaControlStyleTargets.TreeView,
            RaviaControlStyleTargets.ConfirmDialog,
            RaviaControlStyleTargets.Box,
            StyleTargetId.ForQualified("Acme/Unknown"),
            StyleTargetId.None,
        ];

        // Warm static tables.
        for (int i = 0; i < lookupTargets.Length; i++)
        {
            _ = ControlStyleInventory.TryGetByTarget(lookupTargets[i], out _);
        }

        long lookupBefore = GC.GetAllocatedBytesForCurrentThread();
        int hits = 0;
        for (int iter = 0; iter < 100; iter++)
        {
            for (int i = 0; i < lookupTargets.Length; i++)
            {
                if (ControlStyleInventory.TryGetByTarget(lookupTargets[i], out ControlStyleDescriptor d) && d.TargetId.IsValid)
                {
                    hits++;
                }
            }
        }

        long lookupAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(700, hits);
        Assert.Equal(0L, lookupAfter - lookupBefore);

        // 2. Steady-state 0 B GC for LaneCShowcasePage mounted inside M16ShowcaseShell (tab = 3) at 960x620
        //    (covers all 6 baseline controls + showcase shell idle & toggle!).
        using (var arena = new FrameArena())
        using (var gpu = new RaviaGpuContext())
        {
            var host = new ComponentHost();
            host.AttachStyleProvider(M16FakeStyleProviders.Glass);
            var shell = new M16ShowcaseShell(initialTab: 3);
            shell.AttachHost(host);
            ComponentId rootId = host.MountRoot(shell);
            InteractionSnapshot snap = default;

            // Warm up layout settle & caches.
            for (int i = 0; i < 4; i++)
            {
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(960f, 620f, 1f, in snap, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
                gpu.ComputeLayout(arena);
                host.SyncPostLayoutMetrics(arena);
            }

            // Idle steady-state re-renders must allocate 0 B.
            long idleBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10; i++)
            {
                host.BeginRenderFrame();
                FrameBuilder fb = arena.BeginFrame(960f, 620f, 1f, in snap, host);
                host.RenderRoot(ref fb, rootId);
                host.PruneUnvisitedChildren();
                Assert.True(fb.NodeCount > 0u);
                Assert.False(fb.Truncated);
            }

            long idleAfter = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, idleAfter - idleBefore);

            // Toggle px-5 and border-0 inside LaneCShowcasePage and verify non-vacuous state flips at 0 B GC.
            ComponentId laneCId = FindMountedChildId<LaneCShowcasePage>(arena, host);
            Assert.True(host.TryGetComponent(laneCId, out RaviaComponent? laneCComp));
            var laneCPage = Assert.IsType<LaneCShowcasePage>(laneCComp);
            var togglePx5 = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.TogglePx5Key);
            var toggleBorder0 = new UiEvent(UiEventKind.Click, stableKey: LaneCShowcasePage.ToggleBorder0Key);

            // Warm toggle path once.
            host.DispatchEvent(laneCId, ElementNode.SimpleEventSlot, in togglePx5);
            Assert.True(laneCPage.ApplyPx5);
            host.BeginRenderFrame();
            FrameBuilder warmToggleFb = arena.BeginFrame(960f, 620f, 1f, in snap, host);
            host.RenderRoot(ref warmToggleFb, rootId);
            host.PruneUnvisitedChildren();

            long toggleBefore = GC.GetAllocatedBytesForCurrentThread();
            host.DispatchEvent(laneCId, ElementNode.SimpleEventSlot, in toggleBorder0);
            host.BeginRenderFrame();
            FrameBuilder toggleFb1 = arena.BeginFrame(960f, 620f, 1f, in snap, host);
            host.RenderRoot(ref toggleFb1, rootId);
            host.PruneUnvisitedChildren();

            host.DispatchEvent(laneCId, ElementNode.SimpleEventSlot, in togglePx5);
            host.BeginRenderFrame();
            FrameBuilder toggleFb2 = arena.BeginFrame(960f, 620f, 1f, in snap, host);
            host.RenderRoot(ref toggleFb2, rootId);
            host.PruneUnvisitedChildren();
            long toggleAfter = GC.GetAllocatedBytesForCurrentThread();

            Assert.True(laneCPage.ApplyBorder0);
            Assert.False(laneCPage.ApplyPx5);
            Assert.Equal(0L, toggleAfter - toggleBefore);

            // Verify TreeView expand/collapse toggles persist across parent re-renders (ExpandedKeysChanged wired).
            ComponentId treeId = FindMountedChildId<TreeView<string>>(arena, host);
            Assert.True(host.TryGetComponent(treeId, out RaviaComponent? treeComp));
            var tree = Assert.IsType<TreeView<string>>(treeComp);
            Assert.Equal(4, tree.FlattenedRowCount); // Primitives (expanded: Button, Text) + Controls (collapsed)

            const uint treeToggleSalt = 0x5452_5447u;
            const ushort treeToggleSlot = 2;

            // Expand "Controls" (flatIndex 3 -> key = salt ^ 4)
            var expandControls = new UiEvent(UiEventKind.Click, stableKey: treeToggleSalt ^ 4u);
            host.DispatchEvent(treeId, treeToggleSlot, in expandControls);
            host.BeginRenderFrame();
            FrameBuilder expandFb = arena.BeginFrame(960f, 620f, 1f, in snap, host);
            host.RenderRoot(ref expandFb, rootId);
            host.PruneUnvisitedChildren();
            Assert.Equal(7, tree.FlattenedRowCount);

            // Collapse "Primitives" (flatIndex 0 -> key = salt ^ 1)
            var collapsePrimitives = new UiEvent(UiEventKind.Click, stableKey: treeToggleSalt ^ 1u);
            host.DispatchEvent(treeId, treeToggleSlot, in collapsePrimitives);
            host.BeginRenderFrame();
            FrameBuilder collapseFb = arena.BeginFrame(960f, 620f, 1f, in snap, host);
            host.RenderRoot(ref collapseFb, rootId);
            host.PruneUnvisitedChildren();
            Assert.Equal(5, tree.FlattenedRowCount);
        }

        // 3. File LOC gates on all C9a/C9b styling & showcase non-test files.
        string repoRoot = FindRepoRoot();
        (string RelPath, int MaxLoc)[] filesToCheck =
        [
            ("src/Ravia.Controls/Styling/RaviaControlStyleTargets.cs", 350),
            ("src/Ravia.Controls/Styling/ControlRootStyleHelper.cs", 350),
            ("src/Ravia.Controls/Styling/ControlStyleDescriptor.cs", 550),
            ("src/Ravia.Controls/Styling/ControlStyleInventory.cs", 550),
            ("samples/Ravia.Samples.M16/LaneC/LaneCControlStyleProviders.cs", 400),
            ("samples/Ravia.Samples.M16/LaneC/LaneCShowcasePage.cs", 1000),
        ];

        foreach ((string rel, int maxLoc) in filesToCheck)
        {
            string fullPath = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), $"Missing expected C9a file '{rel}'.");
            int loc = File.ReadLines(fullPath).Count();
            Assert.True(loc <= maxLoc, $"File '{rel}' has {loc} lines (limit {maxLoc}).");
        }
    }

    [Fact]
    public void C9a_Finding11_ControlStyleInventoryMatchesShippedPickerTagInputAndReorderableDefaults()
    {
        static void AssertControlDefaults(
            string controlName,
            RaviaComponent control,
            bool disabled,
            out float observedMinWidth,
            out float observedMinHeight,
            out float observedTriggerMinHeight,
            out float observedDisabledOpacity)
        {
            using var arena = new FrameArena();
            var host = new ComponentHost();
            ComponentId rootId = host.MountRoot(control);
            InteractionSnapshot snap = default;
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(600f, 300f, 1f, in snap, host, InputModality.Pointer);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();

            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            Assert.True(nodes.Length > 0, $"Expected rendered nodes for '{controlName}'.");

            observedMinWidth = nodes[0].Style.MinWidth.Unit == DimensionUnit.Pixels ? nodes[0].Style.MinWidth.Value : 0f;
            observedMinHeight = nodes[0].Style.MinHeight.Unit == DimensionUnit.Pixels ? nodes[0].Style.MinHeight.Value : 0f;
            observedTriggerMinHeight = observedMinHeight;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].Style.MinHeight.Unit == DimensionUnit.Pixels && nodes[i].Style.MinHeight.Value > 0f &&
                    (observedTriggerMinHeight == 0f || nodes[i].Style.MinHeight.Value < observedTriggerMinHeight))
                {
                    observedTriggerMinHeight = nodes[i].Style.MinHeight.Value;
                }
            }

            observedDisabledOpacity = 1f;
            if (disabled && nodes[0].Style.VisualEffectIndex > 0u)
            {
                observedDisabledOpacity = arena.ActiveVisualEffects[(int)nodes[0].Style.VisualEffectIndex - 1].Opacity;
            }
        }

        // 1. ComboBox<string>
        Assert.True(ControlStyleInventory.TryGetByTarget(StyleTargetId.ForQualified("Ravia.Controls/ComboBox"), out ControlStyleDescriptor comboDesc));
        var combo = new ComboBox<string> { Items = ["Alpha", "Beta"], Disabled = true };
        AssertControlDefaults("ComboBox", combo, disabled: true, out float comboMinW, out _, out float comboTrigH, out float comboOpacity);
        Assert.Equal(comboDesc.Minima.MinWidthPt, comboMinW);
        Assert.Equal(comboDesc.Minima.PointerMinHeightPt, comboTrigH);
        Assert.Equal(comboDesc.VisualDefaults.DisabledOpacity, comboOpacity, precision: 3);

        // 2. Select
        Assert.True(ControlStyleInventory.TryGetByTarget(StyleTargetId.ForQualified("Ravia.Controls/Select"), out ControlStyleDescriptor selectDesc));
        var select = new Select { Options = [new SelectOption("a", "Alpha")], Disabled = true };
        AssertControlDefaults("Select", select, disabled: true, out float selectMinW, out _, out float selectTrigH, out float selectOpacity);
        Assert.Equal(selectDesc.Minima.MinWidthPt, selectMinW);
        Assert.Equal(selectDesc.Minima.PointerMinHeightPt, selectTrigH);
        Assert.Equal(selectDesc.VisualDefaults.DisabledOpacity, selectOpacity, precision: 3);

        // 3. TagInput
        Assert.True(ControlStyleInventory.TryGetByTarget(StyleTargetId.ForQualified("Ravia.Controls/TagInput"), out ControlStyleDescriptor tagDesc));
        var tagInput = new TagInput { Tags = ["One"], Disabled = true };
        AssertControlDefaults("TagInput", tagInput, disabled: true, out float tagMinW, out float tagRootH, out _, out float tagOpacity);
        Assert.Equal(tagDesc.Minima.MinWidthPt, tagMinW);
        Assert.Equal(tagDesc.Minima.PointerMinHeightPt, tagRootH);
        Assert.Equal(tagDesc.VisualDefaults.DisabledOpacity, tagOpacity, precision: 3);

        // 4. ReorderableList<string>
        Assert.True(ControlStyleInventory.TryGetByTarget(StyleTargetId.ForQualified("Ravia.Controls/ReorderableList"), out ControlStyleDescriptor reorderDesc));
        var reorder = new ReorderableList<string> { Items = ["Item 1", "Item 2"] };
        AssertControlDefaults("ReorderableList", reorder, disabled: false, out _, out float reorderMinH, out _, out _);
        Assert.Equal(reorderDesc.Minima.MinHeightPt, reorderMinH);
    }

    private static void AssertVisualLintAcrossFourThemes<TRoot>(RaviaTestHost<TRoot> host, VisualLintOptions options)
        where TRoot : RaviaComponent
    {
        (string Name, ThemePalette Palette, bool HighContrast)[] matrix =
        [
            ("Light", ThemePalettes.Light, false),
            ("Dark", ThemePalettes.Dark, false),
            ("HighContrastDark", CreateHighContrastDarkPalette(), true),
            ("HighContrastLight", CreateHighContrastLightPalette(), true),
        ];

        foreach ((string name, ThemePalette palette, bool hc) in matrix)
        {
            host.SetTheme(palette);
            host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersHighContrast: hc));
            host.PumpAndSettle();
            VisualLintReport report = host.RunVisualLint(options);
            Assert.False(report.HasViolations, $"VisualLinter failed on {name}:\n{report.FormatSummary()}");
        }
    }

    private static ThemePalette CreateHighContrastDarkPalette()
    {
        ThemePalette p = ThemePalettes.Dark;
        p.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0x000000FF));
        p.SetColor(ThemeColorId.Surface, ThemeColorRgba.FromHexRgba(0x0B0E14FF));
        p.SetColor(ThemeColorId.SurfaceElevated, ThemeColorRgba.FromHexRgba(0x141923FF));
        p.SetColor(ThemeColorId.BorderSubtle, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.BorderStrong, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.TextPrimary, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.TextSecondary, ThemeColorRgba.FromHexRgba(0xE2E8F0FF));
        p.SetColor(ThemeColorId.Accent, ThemeColorRgba.FromHexRgba(0x38E8FFFF));
        return p;
    }

    private static ThemePalette CreateHighContrastLightPalette()
    {
        ThemePalette p = ThemePalettes.Light;
        p.SetColor(ThemeColorId.AppBackground, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.Surface, ThemeColorRgba.FromHexRgba(0xFFFFFFFF));
        p.SetColor(ThemeColorId.SurfaceElevated, ThemeColorRgba.FromHexRgba(0xF1F5F9FF));
        p.SetColor(ThemeColorId.BorderSubtle, ThemeColorRgba.FromHexRgba(0x000000FF));
        p.SetColor(ThemeColorId.BorderStrong, ThemeColorRgba.FromHexRgba(0x000000FF));
        p.SetColor(ThemeColorId.TextPrimary, ThemeColorRgba.FromHexRgba(0x000000FF));
        p.SetColor(ThemeColorId.TextSecondary, ThemeColorRgba.FromHexRgba(0x0F172AFF));
        p.SetColor(ThemeColorId.Accent, ThemeColorRgba.FromHexRgba(0x0044CCFF));
        return p;
    }

    private static string StripGenericArity(string name)
    {
        int tick = name.IndexOf('`');
        return tick >= 0 ? name[..tick] : name;
    }

    private static void RenderHostFrame(
        FrameArena arena,
        ComponentHost host,
        ComponentId rootId,
        float width,
        float height,
        in InteractionSnapshot snap,
        InputModality modality = InputModality.Pointer)
    {
        host.BeginRenderFrame();
        FrameBuilder fb = arena.BeginFrame(width, height, 1f, in snap, host, modality);
        host.RenderRoot(ref fb, rootId);
    }

    private static int FindNodeIndex(FrameArena arena, uint componentId, uint stableKey)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].ComponentId == componentId && nodes[i].StableKey == stableKey)
            {
                return i;
            }
        }

        throw new Xunit.Sdk.XunitException($"Node ({componentId}, 0x{stableKey:X8}) not found in arena.");
    }

    private static int FindParentNodeIndex(FrameArena arena, uint childIndex)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            uint c = nodes[i].FirstChildIndex;
            while (c != ElementNode.NoneIndex)
            {
                if (c == childIndex)
                {
                    return i;
                }

                c = nodes[(int)c].NextSiblingIndex;
            }
        }

        throw new Xunit.Sdk.XunitException($"Parent of node #{childIndex} not found.");
    }

    private static AccessibilityRole FindAccessibilityRole(ComponentHost host, uint nodeIndex)
    {
        return host.AccessibilityMetadata.TryGetNodeMetadata(nodeIndex, out NodeMetadataSnapshot snap) && snap.HasRoleOverride
            ? snap.RoleOverride
            : default;
    }

    private static string? FindTestId(ComponentHost host, uint nodeIndex)
    {
        return host.AccessibilityMetadata.TryGetTestIdForNode(nodeIndex, out string? testId) ? testId : null;
    }

    private static bool NodeHasFxKind(FrameArena arena, uint nodeIndex, GpuFxKind kind)
    {
        ReadOnlySpan<GpuFxDescriptor> fxs = arena.GetNodeFxDescriptors(nodeIndex);
        for (int i = 0; i < fxs.Length; i++)
        {
            if (fxs[i].Kind == kind)
            {
                return true;
            }
        }

        return false;
    }

    private static ComponentId FindMountedChildId<TChild>(FrameArena arena, ComponentHost host)
        where TChild : RaviaComponent
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            uint cid = nodes[i].ComponentId;
            if (cid != 0u && host.TryGetComponent(new ComponentId(cid), out RaviaComponent? comp) && comp is TChild)
            {
                return new ComponentId(cid);
            }
        }

        throw new Xunit.Sdk.XunitException($"Mounted child component '{typeof(TChild).Name}' not found.");
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RaviaUi.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate RaviaUi repository root.");
    }

    private sealed class ButtonHelperBaselineScene : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            Style root = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.OpenCol(in root);
            _ = b.Button("Save"u8, key: 10u);
            b.CloseCol();
        }
    }

    private sealed class SliderBaselineScene : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<double> s_onChanged = static (o, v) =>
        {
            var self = (SliderBaselineScene)o;
            self.SliderValue = v;
            self.StateHasChanged();
        };

        private static readonly RaviaCallbackDelegate<double> s_onCommitted = static (o, _) =>
        {
            ((SliderBaselineScene)o).CommitCount++;
        };

        private readonly RaviaCallback<double> _onChanged;
        private readonly RaviaCallback<double> _onCommitted;

        public SliderBaselineScene()
        {
            _onChanged = new RaviaCallback<double>(this, s_onChanged);
            _onCommitted = new RaviaCallback<double>(this, s_onCommitted);
        }

        public double SliderValue { get; set; } = 40.0;
        public int CommitCount { get; private set; }
        public StyleOverride SliderStyle { get; set; } = StyleOverride.None;
        public ComponentId SliderId { get; private set; }
        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(12f),
            };
            _ = b.OpenCol(in root);
            if (!b.TryGetChild(selfId, 1u, 1u, out Slider? sl, out ComponentId slId))
            {
                sl = new Slider();
                slId = b.MountChild(selfId, 1u, 1u, sl);
            }

            SliderId = slId;
            sl.Value = SliderValue;
            sl.Min = 0.0;
            sl.Max = 100.0;
            sl.Step = 5.0;
            sl.ShowValueLabel = true;
            sl.ValueFormat = "F0";
            sl.AriaLabel = "Baseline slider";
            sl.TestId = "sl-baseline";
            sl.ValueChanged = _onChanged;
            sl.ValueCommitted = _onCommitted;
            sl.Style = SliderStyle;
            b.RenderChild(sl, slId, paramsChanged: true);
            b.CloseCol();
        }
    }

    private sealed class NumericBaselineScene : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate<double> s_onChanged = static (o, v) =>
        {
            var self = (NumericBaselineScene)o;
            self.NumericValue = v;
            self.StateHasChanged();
        };

        private readonly RaviaCallback<double> _onChanged;

        public NumericBaselineScene() => _onChanged = new RaviaCallback<double>(this, s_onChanged);

        public double NumericValue { get; set; } = 20.0;
        public StyleOverride NumericStyle { get; set; } = StyleOverride.None;
        public ComponentId NumericId { get; private set; }
        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(12f),
            };
            _ = b.OpenCol(in root);
            if (!b.TryGetChild(selfId, 1u, 1u, out NumericField? nf, out ComponentId nfId))
            {
                nf = new NumericField();
                nfId = b.MountChild(selfId, 1u, 1u, nf);
            }

            NumericId = nfId;
            nf.Value = NumericValue;
            nf.Min = 0.0;
            nf.Max = 200.0;
            nf.Step = 5.0;
            nf.ShowSteppers = true;
            nf.AriaLabel = "Baseline numeric";
            nf.TestId = "nf-baseline";
            nf.ValueChanged = _onChanged;
            nf.Style = NumericStyle;
            b.RenderChild(nf, nfId, paramsChanged: true);
            b.CloseCol();
        }
    }

    private sealed class DataGridBaselineScene : RaviaComponent
    {
        private static readonly float[] s_colWidths = [120f, 120f, 120f];
        private static readonly string[] s_headers = ["Control", "Entry", "Parts"];

        private static readonly RenderFragmentDelegate<DataGridHeaderContext> s_headerDelegate =
            static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in DataGridHeaderContext ctx) =>
            {
                Style s = Style.Default with
                {
                    FontSize = 12f,
                    FontWeight = 600,
                    Padding = new Edges(0f, 8f, 0f, 8f),
                    TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                };
                string label = (uint)ctx.ColumnIndex < (uint)s_headers.Length ? s_headers[ctx.ColumnIndex] : "Col";
                _ = fb.Text(in s, $"{label}");
            };

        private static readonly RenderFragmentDelegate<DataGridCellContext> s_cellDelegate =
            static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in DataGridCellContext ctx) =>
            {
                Style s = Style.Default with
                {
                    FontSize = 12f,
                    Padding = new Edges(0f, 8f, 0f, 8f),
                    TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                };
                _ = fb.Text(in s, $"R{ctx.RowIndex}C{ctx.ColumnIndex}");
            };

        private static readonly RaviaCallbackDelegate<DataGridCellRange> s_onSelectionChanged = static (o, range) =>
        {
            var self = (DataGridBaselineScene)o;
            self.Selection = range;
            self.StateHasChanged();
        };

        private readonly RaviaCallback<DataGridCellRange> _onSelectionChanged;

        public DataGridBaselineScene() => _onSelectionChanged = new RaviaCallback<DataGridCellRange>(this, s_onSelectionChanged);

        public bool WrapInRtl { get; set; }
        public StyleOverride? GridStyle { get; set; }
        public DataGridCellRange Selection { get; set; } = new(new DataGridCell(0, 0), new DataGridCell(0, 0));
        public ComponentId GridId { get; private set; }
        public DataGrid? MountedGrid { get; private set; }
        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            if (WrapInRtl)
            {
                using (b.PushDirection(TextDirection.Rtl))
                {
                    RenderBody(ref b);
                }
            }
            else
            {
                RenderBody(ref b);
            }
        }

        private void RenderBody(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(8f),
            };
            _ = b.OpenCol(in root);
            if (!b.TryGetChild(selfId, 1u, 1u, out DataGrid? grid, out ComponentId gId))
            {
                grid = new DataGrid();
                gId = b.MountChild(selfId, 1u, 1u, grid);
            }

            GridId = gId;
            MountedGrid = grid;
            grid.RowCount = 4;
            grid.ColumnCount = 3;
            grid.ColumnWidths = s_colWidths;
            grid.Selection = Selection;
            grid.SelectionChanged = _onSelectionChanged;
            grid.ColumnHeaderTemplate = new RenderFragment<DataGridHeaderContext>(this, selfId, s_headerDelegate, 1u);
            grid.CellTemplate = new RenderFragment<DataGridCellContext>(this, selfId, s_cellDelegate, 2u);
            grid.AriaLabel = "Baseline grid";
            grid.TestId = "dg-baseline";
            grid.Style = GridStyle;
            b.RenderChild(grid, gId, paramsChanged: true);
            b.CloseCol();
        }
    }

    private sealed class TreeViewBaselineScene : RaviaComponent
    {
        private static readonly string[] s_roots = ["Primitives", "Inputs"];
        private static readonly string[] s_primitiveChildren = ["Button", "Text"];
        private static readonly string[] s_inputChildren = ["Slider", "NumericField"];
        private static readonly string[] s_expanded = ["Primitives"];
        private static readonly Func<string, string> s_identity = static s => s;
        private static readonly Func<string, IReadOnlyList<string>?> s_children = static s =>
            s == "Primitives" ? s_primitiveChildren
            : s == "Inputs" ? s_inputChildren
            : null;

        public StyleOverride TreeStyle { get; set; } = StyleOverride.None;
        public ComponentId TreeId { get; private set; }
        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(8f),
            };
            _ = b.OpenCol(in root);
            if (!b.TryGetChild(selfId, 1u, 1u, out TreeView<string>? tv, out ComponentId tvId))
            {
                tv = new TreeView<string>();
                tvId = b.MountChild(selfId, 1u, 1u, tv);
            }

            TreeId = tvId;
            tv.Items = s_roots;
            tv.KeySelector = s_identity;
            tv.ItemTextSelector = s_identity;
            tv.ChildrenSelector = s_children;
            tv.ExpandedKeys = s_expanded;
            tv.AriaLabel = "Baseline tree";
            tv.TestId = "tv-baseline";
            tv.Style = TreeStyle;
            b.RenderChild(tv, tvId, paramsChanged: true);
            b.CloseCol();
        }
    }

    private sealed class TouchBaselineMatrixScene : RaviaComponent
    {
        private static readonly float[] s_colWidths = [140f, 140f];
        private static readonly string[] s_roots = ["Controls"];
        private static readonly Func<string, string> s_identity = static s => s;

        private static readonly RenderFragmentDelegate<DataGridHeaderContext> s_headerDelegate =
            static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in DataGridHeaderContext ctx) =>
            {
                Style s = Style.Default with { FontSize = 13f, FontWeight = 600, Padding = new Edges(0f, 8f, 0f, 8f), TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
                _ = fb.Text(in s, $"H{ctx.ColumnIndex}");
            };

        private static readonly RenderFragmentDelegate<DataGridCellContext> s_cellDelegate =
            static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in DataGridCellContext ctx) =>
            {
                Style s = Style.Default with { FontSize = 13f, Padding = new Edges(0f, 8f, 0f, 8f), TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
                _ = fb.Text(in s, $"C{ctx.RowIndex},{ctx.ColumnIndex}");
            };

        public ComponentId NumericId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                GapRow = 10f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenCol(in root);

            // 1. FrameBuilder.Button + <Text> + <Button> primitive.
            Style row = Style.Default with { Direction = FlexDirection.Row, GapColumn = 10f, AlignItems = AlignItems.Center };
            _ = b.OpenRow(in row);
            _ = b.Button("Touch Btn"u8, key: 10u);
            Style primBtn = FrameBuilder.ButtonDefaultStyle with
            {
                MinWidth = Dimension.Px(88f),
                MinHeight = Dimension.Px(44f),
                Padding = Edges.Symmetric(8f, 14f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                BorderRadius = Corners.All(8f),
            };
            _ = b.OpenButton(in primBtn, selfId.Value, 11u, InteractionFlags.Clickable | InteractionFlags.Focusable, ElementNode.SimpleEventSlot);
            Style primTxt = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in primTxt, "Prim Btn"u8, stableKey: 12u);
            b.CloseButton();
            b.CloseRow();

            // 2. Slider
            if (!b.TryGetChild(selfId, 2u, 1u, out Slider? sl, out ComponentId slId))
            {
                sl = new Slider();
                slId = b.MountChild(selfId, 2u, 1u, sl);
            }

            sl.Value = 50.0;
            sl.AriaLabel = "Touch slider";
            b.RenderChild(sl, slId, paramsChanged: true);

            // 3. NumericField (root 44pt, locked alpha.5 inner input/steppers 42pt)
            if (!b.TryGetChild(selfId, 3u, 1u, out NumericField? nf, out ComponentId nfId))
            {
                nf = new NumericField();
                nfId = b.MountChild(selfId, 3u, 1u, nf);
            }

            NumericId = nfId;
            nf.Value = 12.0;
            nf.AriaLabel = "Touch numeric";
            b.RenderChild(nf, nfId, paramsChanged: true);

            // 4. DataGrid with explicit 44pt touch RowHeight / HeaderHeight
            if (!b.TryGetChild(selfId, 4u, 1u, out DataGrid? dg, out ComponentId dgId))
            {
                dg = new DataGrid();
                dgId = b.MountChild(selfId, 4u, 1u, dg);
            }

            dg.RowCount = 2;
            dg.ColumnCount = 2;
            dg.HeaderHeight = 44f;
            dg.RowHeight = 44f;
            dg.ColumnWidths = s_colWidths;
            dg.ColumnHeaderTemplate = new RenderFragment<DataGridHeaderContext>(this, selfId, s_headerDelegate, 1u);
            dg.CellTemplate = new RenderFragment<DataGridCellContext>(this, selfId, s_cellDelegate, 2u);
            dg.AriaLabel = "Touch grid";
            dg.Style = StyleOverride.Empty.WithHeight(Dimension.Px(140f));
            b.RenderChild(dg, dgId, paramsChanged: true);

            // 5. TreeView
            if (!b.TryGetChild(selfId, 5u, 1u, out TreeView<string>? tv, out ComponentId tvId))
            {
                tv = new TreeView<string>();
                tvId = b.MountChild(selfId, 5u, 1u, tv);
            }

            tv.Items = s_roots;
            tv.KeySelector = s_identity;
            tv.ItemTextSelector = s_identity;
            tv.AriaLabel = "Touch tree";
            tv.Style = StyleOverride.Empty.WithHeight(Dimension.Px(130f));
            b.RenderChild(tv, tvId, paramsChanged: true);

            b.CloseCol();
        }
    }

    private sealed class GlassOracleScene : RaviaComponent
    {
        private static readonly StyleOverride s_glassVisualFallback = StyleOverride.Empty
            .WithBackdropFallbackColor(ColorToken.FromTheme(ThemeColorId.Surface), true);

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
            _ = b.OpenCol(in root);

            ComponentStyleContext textCtx = b.GetComponentStyle(RaviaControlStyleTargets.Text);
            Style textStyle = b.BuildStyle(Style.Default, textCtx.ResolveRoot(StyleOverride.None, StyleOverride.None));
            _ = b.Text(in textStyle, "Glass Oracle Text"u8, stableKey: 10u);

            ComponentStyleContext btnCtx = b.GetComponentStyle(RaviaControlStyleTargets.Button);
            StyleOverride resolvedBtn = btnCtx.ResolveRoot(in s_glassVisualFallback, StyleOverride.None);
            Style btnStyle = b.BuildStyle(FrameBuilder.ButtonDefaultStyle, in resolvedBtn);
            uint btnIdx = b.OpenButton(
                in btnStyle,
                selfId.Value,
                11u,
                InteractionFlags.Clickable | InteractionFlags.Focusable,
                ElementNode.SimpleEventSlot);
            b.ApplyStyleChannels(btnIdx, in resolvedBtn);
            b.SetTestId(btnIdx, selfId.Value, 11u, "glass-oracle-btn");
            Style btnLabelStyle = Style.Default with
            {
                FontSize = 14f,
                FontWeight = 600,
                TextColor = btnStyle.TextColor,
            };
            _ = b.Text(in btnLabelStyle, "Glass Action"u8, stableKey: 12u);
            b.CloseButton();

            b.CloseCol();
        }
    }
}
