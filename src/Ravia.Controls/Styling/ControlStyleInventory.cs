namespace Ravia.Controls;

/// <summary>
/// Complete zero-reflection, prose-free styling inventory covering 100% of public concrete
/// <see cref="RaviaComponent"/> types in <c>Ravia.Controls</c> plus core <c>Button</c> and <c>Text</c>
/// primitive reference entries (0 B steady-state GC lookup).
/// </summary>
/// <remarks>
/// <see cref="ControlStyleDescriptor.EntryPoint"/>, <see cref="ControlStyleDescriptor.RequiresStyleVariantSelector"/>,
/// and <see cref="ControlStyleDescriptor.PlannedParts"/> reflect the live <c>C9b</c>/<c>C9c</c> adopted control
/// and published composite <c>@part</c> contract, while <see cref="ControlStyleDescriptor.Minima"/> and
/// <see cref="ControlStyleDescriptor.VisualDefaults"/> preserve the locked alpha.5 baseline snapshots used to detect visual drift.
/// </remarks>
internal static class ControlStyleInventory
{
    private const ControlStyleChannelSupport StyleOnly = ControlStyleChannelSupport.StyleOnly;
    private const ControlStyleChannelSupport StyleAndA11y = StyleOnly | ControlStyleChannelSupport.ReadsAccessibilityPreferences;
    private const ControlStyleChannelSupport StyleAndFx = StyleOnly | ControlStyleChannelSupport.FxPatch;
    private const ControlStyleChannelSupport StyleLayoutFx = StyleOnly | ControlStyleChannelSupport.LayoutPatch | ControlStyleChannelSupport.FxPatch;
    private const ControlStyleChannelSupport AllChannels = StyleLayoutFx | ControlStyleChannelSupport.VisualEffect;
    private const ControlStyleChannelSupport StyleAndExtra = StyleOnly | ControlStyleChannelSupport.HasExtraStyleSlots;

    private static readonly ControlStyleDescriptor[] s_entries =
    [
        // Core primitives (2)
        Prim(RaviaControlStyleTargets.Button, "Button",
            new(pointerMinHeightPt: 36f, touchMinHeightPt: 44f),
            new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 8f, ThemeColorId.TextPrimary, 13f, 1f, ControlFocusRingTarget.Root)),
        Prim(RaviaControlStyleTargets.Text, "Text",
            new(),
            new(ThemeColorId.Transparent, ThemeColorId.Transparent, 0f, 0f, ThemeColorId.TextPrimary, 14f, 1f, ControlFocusRingTarget.None)),

        // Adaptive (3)
        Ctrl("AdaptiveScaffold", ControlStyleCategory.Adaptive, ControlStyleEntryPoint.StyleOverride, false,
            new(36f, 44f), new(ThemeColorId.AppBackground, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleOnly),
        Ctrl("NavigationDrawer", ControlStyleCategory.Adaptive, ControlStyleEntryPoint.StyleOverride, false,
            new(40f, 44f), new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 8f, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleAndA11y),
        Ctrl("SplitView", ControlStyleCategory.Adaptive, ControlStyleEntryPoint.StyleOverride, false,
            new(0f, 44f), new(ThemeColorId.AppBackground, ThemeColorId.BorderSubtle, 1f, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleAndA11y),

        // Color (1)
        Ctrl("ColorPicker", ControlStyleCategory.Color, ControlStyleEntryPoint.StyleOverride, true,
            new(32f, 44f, invariants: ControlStructuralInvariants.ForcesLtrDirection),
            new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 8f, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleOnly),

        // Data (2)
        Ctrl("DataGrid", ControlStyleCategory.Data, ControlStyleEntryPoint.NullableStyleOverride, false,
            new(36f, 36f, invariants: ControlStructuralInvariants.ForcesLtrDirection | ControlStructuralInvariants.FixedDefaultRowHeight36Pt),
            new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 6f, ThemeColorId.TextPrimary, 13f, 1f, ControlFocusRingTarget.Root),
            StyleOnly, "header|row|cell"),
        Ctrl("TreeView", ControlStyleCategory.Data, ControlStyleEntryPoint.StyleOverride, false,
            new(32f, 44f, minHeightPt: 120f, invariants: ControlStructuralInvariants.EnforcesZeroRowGap | ControlStructuralInvariants.GenericComponent),
            new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 8f, ThemeColorId.TextPrimary, 13f, 1f, ControlFocusRingTarget.Row),
            StyleOnly, "row|toggle|label"),

        // Disclosure (3)
        Ctrl("Accordion", ControlStyleCategory.Disclosure, ControlStyleEntryPoint.StyleOverride, false,
            new(), new(), StyleAndExtra),
        Ctrl("AccordionItem", ControlStyleCategory.Disclosure, ControlStyleEntryPoint.StyleOverride, false,
            new(40f, 44f), new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 8f, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleAndExtra),
        Ctrl("Expander", ControlStyleCategory.Disclosure, ControlStyleEntryPoint.StyleOverride, false,
            new(40f, 44f), new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 8f, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleAndExtra),

        // Feedback (3)
        Ctrl("CapabilityView", ControlStyleCategory.Feedback, ControlStyleEntryPoint.StyleOverride, false,
            new(), new(ThemeColorId.SurfaceElevated, ThemeColorId.BorderSubtle, 1f, 10f), AllChannels | ControlStyleChannelSupport.ReadsAccessibilityPreferences),
        Ctrl("ProgressBar", ControlStyleCategory.Feedback, ControlStyleEntryPoint.StyleOverride, false,
            new(), new(ThemeColorId.SurfaceElevated, borderRadiusPt: 4f), StyleAndA11y),
        Ctrl("Spinner", ControlStyleCategory.Feedback, ControlStyleEntryPoint.StyleOverride, false,
            new(), new(textColor: ThemeColorId.Accent), StyleOnly),

        // Forms (2)
        Ctrl("Form", ControlStyleCategory.Form, ControlStyleEntryPoint.StyleOverride, false,
            new(), new(), StyleOnly),
        Ctrl("ValidationMessage", ControlStyleCategory.Form, ControlStyleEntryPoint.StyleOverride, false,
            new(), new(textColor: ThemeColorId.Danger, fontSizePt: 12f), StyleOnly),

        // Inputs (11)
        Ctrl("Checkbox", ControlStyleCategory.Input, ControlStyleEntryPoint.StyleOverride, false,
            new(32f, 44f), new(borderRadiusPt: 8f, disabledOpacity: 0.55f, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleAndA11y),
        Ctrl("Chip", ControlStyleCategory.Input, ControlStyleEntryPoint.StyleOverride, true,
            new(30f, 44f), new(borderRadiusPt: 999f, fontSizePt: 13f, disabledOpacity: 0.55f, focusRingTarget: ControlFocusRingTarget.Root), StyleOnly),
        Ctrl("FilterChip", ControlStyleCategory.Input, ControlStyleEntryPoint.StyleOverride, false,
            new(32f, 44f), new(borderRadiusPt: 999f, fontSizePt: 13f, disabledOpacity: 0.55f, focusRingTarget: ControlFocusRingTarget.Root), StyleOnly),
        Ctrl("NumericField", ControlStyleCategory.Input, ControlStyleEntryPoint.StyleOverride, false,
            new(36f, 44f, invariants: ControlStructuralInvariants.InnerInputInset2Pt | ControlStructuralInvariants.TouchHeight42PtInnerFitQuirk),
            new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 8f, ThemeColorId.TextPrimary, 14f, 0.55f, ControlFocusRingTarget.InnerInputAndSteppers),
            StyleOnly, "input|decrement|increment"),
        Ctrl("RadioButton", ControlStyleCategory.Input, ControlStyleEntryPoint.StyleOverride, false,
            new(34f, 44f, invariants: ControlStructuralInvariants.GenericComponent),
            new(borderRadiusPt: 8f, disabledOpacity: 0.55f, focusRingTarget: ControlFocusRingTarget.Root), StyleOnly),
        Ctrl("RadioGroup", ControlStyleCategory.Input, ControlStyleEntryPoint.StyleOverride, false,
            new(invariants: ControlStructuralInvariants.GenericComponent), new(), StyleOnly),
        Ctrl("RangeSlider", ControlStyleCategory.Input, ControlStyleEntryPoint.StyleOverride, false,
            new(32f, 44f, minWidthPt: 120f, invariants: ControlStructuralInvariants.UnclippedHitBox),
            new(disabledOpacity: 0.55f, focusRingTarget: ControlFocusRingTarget.Thumb), StyleOnly),
        Ctrl("SegmentedControl", ControlStyleCategory.Input, ControlStyleEntryPoint.StyleOverride, false,
            new(36f, 44f), new(ThemeColorId.SurfaceElevated, ThemeColorId.BorderSubtle, 1f, 10f, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleOnly),
        Ctrl("Slider", ControlStyleCategory.Input, ControlStyleEntryPoint.StyleOverride, false,
            new(32f, 44f, minWidthPt: 80f, invariants: ControlStructuralInvariants.UnclippedHitBox),
            new(ThemeColorId.Transparent, ThemeColorId.Transparent, 0f, 0f, ThemeColorId.TextSecondary, 13f, 0.55f, ControlFocusRingTarget.Thumb),
            StyleOnly, "track|fill|thumb"),
        Ctrl("Switch", ControlStyleCategory.Input, ControlStyleEntryPoint.StyleOverride, false,
            new(32f, 44f), new(borderRadiusPt: 8f, disabledOpacity: 0.55f, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleOnly),
        Ctrl("TagInput", ControlStyleCategory.Input, ControlStyleEntryPoint.StyleOverride, false,
            new(40f, 44f, minWidthPt: 180f), new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 8f, disabledOpacity: 0.55f, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleOnly),

        // Lists (3)
        Ctrl("Dismissible", ControlStyleCategory.List, ControlStyleEntryPoint.StyleOverride, false,
            new(), new(focusRingTarget: ControlFocusRingTarget.Root), StyleAndA11y),
        Ctrl("ReorderableList", ControlStyleCategory.List, ControlStyleEntryPoint.StyleOverride, false,
            new(40f, 44f, minHeightPt: 120f, invariants: ControlStructuralInvariants.EnforcesZeroRowGap | ControlStructuralInvariants.GenericComponent),
            new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 8f, focusRingTarget: ControlFocusRingTarget.Row), StyleOnly),
        Ctrl("SwipeableRow", ControlStyleCategory.List, ControlStyleEntryPoint.StyleOverride, false,
            new(36f, 44f), new(ThemeColorId.Surface, focusRingTarget: ControlFocusRingTarget.Root), StyleAndA11y),

        // Media (2)
        Ctrl("Carousel", ControlStyleCategory.Media, ControlStyleEntryPoint.StyleOverride, false,
            new(32f, 44f), new(focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleOnly),
        Ctrl("PagerView", ControlStyleCategory.Media, ControlStyleEntryPoint.StyleOverride, false,
            new(), new(focusRingTarget: ControlFocusRingTarget.Root), StyleOnly),

        // Overlays (4)
        Ctrl("BottomSheet", ControlStyleCategory.Overlay, ControlStyleEntryPoint.StyleOverride, false,
            new(36f, 44f), new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 14f, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleAndA11y),
        Ctrl("ConfirmDialog", ControlStyleCategory.Overlay, ControlStyleEntryPoint.StyleOverride, false,
            new(36f, 44f), new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 8f, focusRingTarget: ControlFocusRingTarget.InteractiveChild),
            StyleAndA11y),
        Ctrl("Menu", ControlStyleCategory.Overlay, ControlStyleEntryPoint.StyleOverride, false,
            new(34f, 44f), new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 10f, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleAndA11y),
        Ctrl("OverlayHost", ControlStyleCategory.Overlay, ControlStyleEntryPoint.StyleOverride, false,
            new(32f, 44f), new(ThemeColorId.Surface, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleAndA11y),

        // Pickers (10)
        Ctrl("Autocomplete", ControlStyleCategory.Picker, ControlStyleEntryPoint.StyleOverride, false,
            new(36f, 44f, invariants: ControlStructuralInvariants.EnforcesZeroRowGap | ControlStructuralInvariants.GenericComponent),
            new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 8f, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleOnly),
        Ctrl("Calendar", ControlStyleCategory.Picker, ControlStyleEntryPoint.StyleOverride, false,
            new(34f, 44f), new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 10f, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleOnly),
        Ctrl("ComboBox", ControlStyleCategory.Picker, ControlStyleEntryPoint.StyleOverride, false,
            new(36f, 44f, minWidthPt: 140f, invariants: ControlStructuralInvariants.EnforcesZeroRowGap | ControlStructuralInvariants.GenericComponent),
            new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 8f, disabledOpacity: 0.55f, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleOnly),
        Ctrl("DatePicker", ControlStyleCategory.Picker, ControlStyleEntryPoint.StyleOverride, false,
            new(36f, 44f), new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 8f, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleOnly),
        Ctrl("DateRangePicker", ControlStyleCategory.Picker, ControlStyleEntryPoint.StyleOverride, false,
            new(36f, 44f), new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 8f, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleOnly),
        Ctrl("DateTimePicker", ControlStyleCategory.Picker, ControlStyleEntryPoint.StyleOverride, false,
            new(36f, 44f), new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 8f, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleOnly),
        Ctrl("SearchBar", ControlStyleCategory.Picker, ControlStyleEntryPoint.StyleOverride, false,
            new(36f, 44f), new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 8f, focusRingTarget: ControlFocusRingTarget.InnerInputAndSteppers), StyleOnly),
        Ctrl("Select", ControlStyleCategory.Picker, ControlStyleEntryPoint.StyleOverride, false,
            new(36f, 44f, minWidthPt: 140f, invariants: ControlStructuralInvariants.EnforcesZeroRowGap),
            new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 8f, disabledOpacity: 0.55f, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleOnly),
        Ctrl("TimePicker", ControlStyleCategory.Picker, ControlStyleEntryPoint.StyleOverride, false,
            new(36f, 44f), new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 8f, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleOnly),
        Ctrl("TimeSelector", ControlStyleCategory.Picker, ControlStyleEntryPoint.StyleOverride, false,
            new(36f, 44f), new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f, 10f, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleOnly),

        // Slivers (7)
        Ctrl("CustomScrollView", ControlStyleCategory.Sliver, ControlStyleEntryPoint.StyleOverride, false,
            new(), new(), StyleOnly),
        Ctrl("SliverAppBar", ControlStyleCategory.Sliver, ControlStyleEntryPoint.StyleOverride, false,
            new(), new(ThemeColorId.Surface, ThemeColorId.BorderSubtle, 1f), StyleLayoutFx),
        Ctrl("SliverBox", ControlStyleCategory.Sliver, ControlStyleEntryPoint.StyleOverride, false,
            new(), new(), StyleAndFx),
        Ctrl("SliverHeader", ControlStyleCategory.Sliver, ControlStyleEntryPoint.StyleOverride, false,
            new(), new(ThemeColorId.SurfaceElevated, ThemeColorId.BorderSubtle, 1f), StyleLayoutFx),
        Ctrl("SliverList", ControlStyleCategory.Sliver, ControlStyleEntryPoint.StyleOverride, false,
            new(invariants: ControlStructuralInvariants.GenericComponent), new(), StyleOnly),
        Ctrl("SliverSection", ControlStyleCategory.Sliver, ControlStyleEntryPoint.StyleOverride, false,
            new(), new(), StyleAndFx),
        Ctrl("VirtualizeGrid", ControlStyleCategory.Sliver, ControlStyleEntryPoint.StyleOverride, false,
            new(invariants: ControlStructuralInvariants.GenericComponent), new(), StyleOnly),

        // Tabs / Navigation (3)
        Ctrl("TabBar", ControlStyleCategory.Navigation, ControlStyleEntryPoint.StyleOverride, true,
            new(40f, 44f), new(ThemeColorId.Surface, focusRingTarget: ControlFocusRingTarget.InteractiveChild), StyleOnly),
        Ctrl("Tabs", ControlStyleCategory.Navigation, ControlStyleEntryPoint.StyleOverride, true,
            new(), new(), StyleOnly),
        Ctrl("TabView", ControlStyleCategory.Navigation, ControlStyleEntryPoint.StyleOverride, false,
            new(), new(), StyleOnly),

        // Viewers (1)
        Ctrl("InteractiveViewer", ControlStyleCategory.Viewer, ControlStyleEntryPoint.NullableStyleOverride, false,
            new(), new(focusRingTarget: ControlFocusRingTarget.Root), StyleAndA11y),
    ];

    private static readonly ulong[] s_sortedTargetValues;
    private static readonly int[] s_sortedEntryIndices;

    static ControlStyleInventory()
    {
        int n = s_entries.Length;
        var keys = new ulong[n];
        var indices = new int[n];
        for (int i = 0; i < n; i++)
        {
            keys[i] = s_entries[i].TargetId.Value;
            indices[i] = i;
        }

        Array.Sort(keys, indices);
        s_sortedTargetValues = keys;
        s_sortedEntryIndices = indices;
    }

    /// <summary>Read-only span of all cataloged pre-adoption control style descriptors (0 B GC).</summary>
    public static ReadOnlySpan<ControlStyleDescriptor> Entries => s_entries;

    /// <summary>Total number of cataloged entries (55 concrete <c>Ravia.Controls</c> components + 2 primitives).</summary>
    public static int Count => s_entries.Length;

    /// <summary>
    /// Looks up the pre-adoption <see cref="ControlStyleDescriptor"/> for <paramref name="targetId"/>
    /// in <c>O(log N)</c> time with <c>0 B</c> GC allocation.
    /// </summary>
    public static bool TryGetByTarget(StyleTargetId targetId, out ControlStyleDescriptor descriptor)
    {
        if (!targetId.IsValid)
        {
            descriptor = default;
            return false;
        }

        ulong key = targetId.Value;
        ulong[] keys = s_sortedTargetValues;
        int lo = 0;
        int hi = keys.Length - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            ulong cur = keys[mid];
            if (cur == key)
            {
                descriptor = s_entries[s_sortedEntryIndices[mid]];
                return true;
            }

            if (cur < key)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        descriptor = default;
        return false;
    }

    private static ControlStyleDescriptor Prim(
        StyleTargetId targetId,
        string name,
        ControlStructuralMinima minima,
        ControlVisualDefaults visualDefaults) =>
        new(
            targetId,
            name,
            ControlStyleCategory.Primitive,
            ControlStyleEntryPoint.Primitive,
            requiresStyleVariantSelector: false,
            minima,
            visualDefaults,
            AllChannels);

    private static ControlStyleDescriptor Ctrl(
        string clrName,
        ControlStyleCategory category,
        ControlStyleEntryPoint entryPoint,
        bool requiresStyleVariantSelector,
        ControlStructuralMinima minima,
        ControlVisualDefaults visualDefaults,
        ControlStyleChannelSupport channels,
        string plannedParts = "") =>
        new(
            StyleTargetId.ForQualified(string.Concat("Ravia.Controls/", clrName)),
            clrName,
            category,
            entryPoint,
            requiresStyleVariantSelector,
            minima,
            visualDefaults,
            channels,
            plannedParts);
}
