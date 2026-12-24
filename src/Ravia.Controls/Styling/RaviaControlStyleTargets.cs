namespace Ravia.Controls;

/// <summary>
/// Canonical compile-time <see cref="StyleTargetId"/> and <see cref="StylePartId"/> constants for
/// built-in Ravia primitives and <c>Ravia.Controls</c> components, matching the frozen <c>M16</c>
/// stylesheet targeting contract with zero runtime reflection and <c>0 B</c> lookup allocation.
/// </summary>
public static class RaviaControlStyleTargets
{
    /// <summary>Canonical target identifier for the built-in <c>&lt;Button&gt;</c> primitive (<c>ravia/Button</c>).</summary>
    public static readonly StyleTargetId Button = StyleTargetId.ForPrimitive("Button");

    /// <summary>Canonical target identifier for the built-in <c>&lt;Text&gt;</c> primitive (<c>ravia/Text</c>).</summary>
    public static readonly StyleTargetId Text = StyleTargetId.ForPrimitive("Text");

    /// <summary>Canonical target identifier for the built-in <c>&lt;Box&gt;</c> primitive (<c>ravia/Box</c>).</summary>
    public static readonly StyleTargetId Box = StyleTargetId.ForPrimitive("Box");

    /// <summary>Canonical target identifier for <see cref="Controls.Slider"/> (<c>Ravia.Controls/Slider</c>).</summary>
    public static readonly StyleTargetId Slider = StyleTargetId.ForQualified("Ravia.Controls/Slider");

    /// <summary>Canonical target identifier for <see cref="Controls.NumericField"/> (<c>Ravia.Controls/NumericField</c>).</summary>
    public static readonly StyleTargetId NumericField = StyleTargetId.ForQualified("Ravia.Controls/NumericField");

    /// <summary>Canonical target identifier for <see cref="Controls.DataGrid"/> (<c>Ravia.Controls/DataGrid</c>).</summary>
    public static readonly StyleTargetId DataGrid = StyleTargetId.ForQualified("Ravia.Controls/DataGrid");

    /// <summary>Canonical target identifier for <see cref="TreeView{TItem}"/> (<c>Ravia.Controls/TreeView</c>).</summary>
    public static readonly StyleTargetId TreeView = StyleTargetId.ForQualified("Ravia.Controls/TreeView");

    /// <summary>Canonical target identifier for <see cref="Controls.ConfirmDialog"/> (<c>Ravia.Controls/ConfirmDialog</c>).</summary>
    public static readonly StyleTargetId ConfirmDialog = StyleTargetId.ForQualified("Ravia.Controls/ConfirmDialog");

    /// <summary>Canonical target identifier for <see cref="Controls.InteractiveViewer"/> (<c>Ravia.Controls/InteractiveViewer</c>).</summary>
    public static readonly StyleTargetId InteractiveViewer = StyleTargetId.ForQualified("Ravia.Controls/InteractiveViewer");

    /// <summary>Canonical target identifier for <see cref="Controls.Accordion"/> (<c>Ravia.Controls/Accordion</c>).</summary>
    public static readonly StyleTargetId Accordion = StyleTargetId.ForQualified("Ravia.Controls/Accordion");

    /// <summary>Canonical target identifier for <see cref="Controls.CapabilityView"/> (<c>Ravia.Controls/CapabilityView</c>).</summary>
    public static readonly StyleTargetId CapabilityView = StyleTargetId.ForQualified("Ravia.Controls/CapabilityView");

    /// <summary>Canonical target identifier for <see cref="Controls.Checkbox"/> (<c>Ravia.Controls/Checkbox</c>).</summary>
    public static readonly StyleTargetId Checkbox = StyleTargetId.ForQualified("Ravia.Controls/Checkbox");

    /// <summary>Canonical target identifier for <see cref="Controls.Switch"/> (<c>Ravia.Controls/Switch</c>).</summary>
    public static readonly StyleTargetId Switch = StyleTargetId.ForQualified("Ravia.Controls/Switch");

    /// <summary>Canonical target identifier for <see cref="Controls.Chip"/> (<c>Ravia.Controls/Chip</c>).</summary>
    public static readonly StyleTargetId Chip = StyleTargetId.ForQualified("Ravia.Controls/Chip");

    /// <summary>Canonical target identifier for <see cref="Controls.ColorPicker"/> (<c>Ravia.Controls/ColorPicker</c>).</summary>
    public static readonly StyleTargetId ColorPicker = StyleTargetId.ForQualified("Ravia.Controls/ColorPicker");

    /// <summary>Canonical target identifier for <see cref="Controls.Tabs"/> (<c>Ravia.Controls/Tabs</c>).</summary>
    public static readonly StyleTargetId Tabs = StyleTargetId.ForQualified("Ravia.Controls/Tabs");

    /// <summary>Canonical target identifier for <see cref="Controls.TabBar"/> (<c>Ravia.Controls/TabBar</c>).</summary>
    public static readonly StyleTargetId TabBar = StyleTargetId.ForQualified("Ravia.Controls/TabBar");

    /// <summary>Canonical target identifier for <see cref="Controls.Select"/> (<c>Ravia.Controls/Select</c>).</summary>
    public static readonly StyleTargetId Select = StyleTargetId.ForQualified("Ravia.Controls/Select");

    /// <summary>Canonical target identifier for <see cref="Controls.SearchBar"/> (<c>Ravia.Controls/SearchBar</c>).</summary>
    public static readonly StyleTargetId SearchBar = StyleTargetId.ForQualified("Ravia.Controls/SearchBar");

    /// <summary>Canonical target identifier for <see cref="Controls.ProgressBar"/> (<c>Ravia.Controls/ProgressBar</c>).</summary>
    public static readonly StyleTargetId ProgressBar = StyleTargetId.ForQualified("Ravia.Controls/ProgressBar");

    /// <summary>Canonical target identifier for <see cref="Controls.BottomSheet"/> (<c>Ravia.Controls/BottomSheet</c>).</summary>
    public static readonly StyleTargetId BottomSheet = StyleTargetId.ForQualified("Ravia.Controls/BottomSheet");

    /// <summary>Canonical target identifier for <see cref="Controls.Menu"/> (<c>Ravia.Controls/Menu</c>).</summary>
    public static readonly StyleTargetId Menu = StyleTargetId.ForQualified("Ravia.Controls/Menu");

    /// <summary>Published <c>@part track</c> identifier for <see cref="Controls.Slider"/>.</summary>
    public static readonly StylePartId SliderTrack = StylePartId.FromName("track");

    /// <summary>Published <c>@part fill</c> identifier for <see cref="Controls.Slider"/>.</summary>
    public static readonly StylePartId SliderFill = StylePartId.FromName("fill");

    /// <summary>Published <c>@part thumb</c> identifier for <see cref="Controls.Slider"/>.</summary>
    public static readonly StylePartId SliderThumb = StylePartId.FromName("thumb");

    /// <summary>Published <c>@part input</c> identifier for <see cref="Controls.NumericField"/>.</summary>
    public static readonly StylePartId NumericFieldInput = StylePartId.FromName("input");

    /// <summary>Published <c>@part decrement</c> identifier for <see cref="Controls.NumericField"/>.</summary>
    public static readonly StylePartId NumericFieldDecrement = StylePartId.FromName("decrement");

    /// <summary>Published <c>@part increment</c> identifier for <see cref="Controls.NumericField"/>.</summary>
    public static readonly StylePartId NumericFieldIncrement = StylePartId.FromName("increment");

    /// <summary>Published <c>@part header</c> identifier for <see cref="Controls.DataGrid"/>.</summary>
    public static readonly StylePartId DataGridHeader = StylePartId.FromName("header");

    /// <summary>Published <c>@part row</c> identifier for <see cref="Controls.DataGrid"/>.</summary>
    public static readonly StylePartId DataGridRow = StylePartId.FromName("row");

    /// <summary>Published <c>@part cell</c> identifier for <see cref="Controls.DataGrid"/>.</summary>
    public static readonly StylePartId DataGridCell = StylePartId.FromName("cell");

    /// <summary>Provisional <c>@part row</c> identifier for <see cref="TreeView{TItem}"/>.</summary>
    public static readonly StylePartId TreeViewRow = StylePartId.FromName("row");

    /// <summary>Provisional <c>@part toggle</c> identifier for <see cref="TreeView{TItem}"/>.</summary>
    public static readonly StylePartId TreeViewToggle = StylePartId.FromName("toggle");

    /// <summary>Provisional <c>@part label</c> identifier for <see cref="TreeView{TItem}"/>.</summary>
    public static readonly StylePartId TreeViewLabel = StylePartId.FromName("label");
}
