using Xunit;

namespace Ravia.Controls.Tests;

/// <summary>
/// Lane C Wave 9A (<c>M16f.1 / C9a</c>) blocking verification suite for <see cref="RaviaControlStyleTargets"/>,
/// <see cref="ControlStyleInventory"/>, and alpha.5-equivalent pre-adoption baselines for all 6 required controls
/// (<c>Button</c>, <c>Text</c>, <see cref="Slider"/>, <see cref="NumericField"/>, <see cref="DataGrid"/>,
/// <see cref="TreeView{TItem}"/>) (<c>C9a-MF1</c>–<c>C9a-MF6</c>, <c>Finding11</c>).
/// Sample showcase tests (<c>C9a-MF7</c>, <c>C9a-MF8</c>) live in <c>Ravia.Samples.M16.Tests</c>.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCM16ControlInventoryTests
{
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
}
