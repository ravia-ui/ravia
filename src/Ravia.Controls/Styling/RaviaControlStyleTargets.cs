namespace Ravia.Controls;

/// <summary>
/// Canonical compile-time <see cref="StyleTargetId"/> and <see cref="StylePartId"/> constants for
/// built-in Ravia primitives and all 55 public concrete <c>Ravia.Controls</c> components, matching
/// the frozen <c>M16</c> stylesheet targeting contract with zero runtime reflection and <c>0 B</c>
/// lookup allocation.
/// </summary>
public static class RaviaControlStyleTargets
{
    // Built-in core primitives (3)

    /// <summary>Canonical target identifier for the built-in <c>&lt;Button&gt;</c> primitive (<c>ravia/Button</c>).</summary>
    public static readonly StyleTargetId Button = StyleTargetId.ForPrimitive("Button");

    /// <summary>Canonical target identifier for the built-in <c>&lt;Text&gt;</c> primitive (<c>ravia/Text</c>).</summary>
    public static readonly StyleTargetId Text = StyleTargetId.ForPrimitive("Text");

    /// <summary>Canonical target identifier for the built-in <c>&lt;Box&gt;</c> primitive (<c>ravia/Box</c>).</summary>
    public static readonly StyleTargetId Box = StyleTargetId.ForPrimitive("Box");

    // Adaptive (3)

    /// <summary>Canonical target identifier for <see cref="Controls.AdaptiveScaffold"/> (<c>Ravia.Controls/AdaptiveScaffold</c>).</summary>
    public static readonly StyleTargetId AdaptiveScaffold = StyleTargetId.ForQualified("Ravia.Controls/AdaptiveScaffold");

    /// <summary>Canonical target identifier for <see cref="Controls.NavigationDrawer"/> (<c>Ravia.Controls/NavigationDrawer</c>).</summary>
    public static readonly StyleTargetId NavigationDrawer = StyleTargetId.ForQualified("Ravia.Controls/NavigationDrawer");

    /// <summary>Canonical target identifier for <see cref="Controls.SplitView"/> (<c>Ravia.Controls/SplitView</c>).</summary>
    public static readonly StyleTargetId SplitView = StyleTargetId.ForQualified("Ravia.Controls/SplitView");

    // Color (1)

    /// <summary>Canonical target identifier for <see cref="Controls.ColorPicker"/> (<c>Ravia.Controls/ColorPicker</c>).</summary>
    public static readonly StyleTargetId ColorPicker = StyleTargetId.ForQualified("Ravia.Controls/ColorPicker");

    // Data (2)

    /// <summary>Canonical target identifier for <see cref="Controls.DataGrid"/> (<c>Ravia.Controls/DataGrid</c>).</summary>
    public static readonly StyleTargetId DataGrid = StyleTargetId.ForQualified("Ravia.Controls/DataGrid");

    /// <summary>Canonical target identifier for <see cref="TreeView{TItem}"/> (<c>Ravia.Controls/TreeView</c>).</summary>
    public static readonly StyleTargetId TreeView = StyleTargetId.ForQualified("Ravia.Controls/TreeView");

    // Disclosure (3)

    /// <summary>Canonical target identifier for <see cref="Controls.Accordion"/> (<c>Ravia.Controls/Accordion</c>).</summary>
    public static readonly StyleTargetId Accordion = StyleTargetId.ForQualified("Ravia.Controls/Accordion");

    /// <summary>Canonical target identifier for <see cref="Controls.AccordionItem"/> (<c>Ravia.Controls/AccordionItem</c>).</summary>
    public static readonly StyleTargetId AccordionItem = StyleTargetId.ForQualified("Ravia.Controls/AccordionItem");

    /// <summary>Canonical target identifier for <see cref="Controls.Expander"/> (<c>Ravia.Controls/Expander</c>).</summary>
    public static readonly StyleTargetId Expander = StyleTargetId.ForQualified("Ravia.Controls/Expander");

    // Feedback (3)

    /// <summary>Canonical target identifier for <see cref="Controls.CapabilityView"/> (<c>Ravia.Controls/CapabilityView</c>).</summary>
    public static readonly StyleTargetId CapabilityView = StyleTargetId.ForQualified("Ravia.Controls/CapabilityView");

    /// <summary>Canonical target identifier for <see cref="Controls.ProgressBar"/> (<c>Ravia.Controls/ProgressBar</c>).</summary>
    public static readonly StyleTargetId ProgressBar = StyleTargetId.ForQualified("Ravia.Controls/ProgressBar");

    /// <summary>Canonical target identifier for <see cref="Controls.Spinner"/> (<c>Ravia.Controls/Spinner</c>).</summary>
    public static readonly StyleTargetId Spinner = StyleTargetId.ForQualified("Ravia.Controls/Spinner");

    // Forms (2)

    /// <summary>Canonical target identifier for <see cref="Controls.Form"/> (<c>Ravia.Controls/Form</c>).</summary>
    public static readonly StyleTargetId Form = StyleTargetId.ForQualified("Ravia.Controls/Form");

    /// <summary>Canonical target identifier for <see cref="Controls.ValidationMessage"/> (<c>Ravia.Controls/ValidationMessage</c>).</summary>
    public static readonly StyleTargetId ValidationMessage = StyleTargetId.ForQualified("Ravia.Controls/ValidationMessage");

    // Inputs (11)

    /// <summary>Canonical target identifier for <see cref="Controls.Checkbox"/> (<c>Ravia.Controls/Checkbox</c>).</summary>
    public static readonly StyleTargetId Checkbox = StyleTargetId.ForQualified("Ravia.Controls/Checkbox");

    /// <summary>Canonical target identifier for <see cref="Controls.Chip"/> (<c>Ravia.Controls/Chip</c>).</summary>
    public static readonly StyleTargetId Chip = StyleTargetId.ForQualified("Ravia.Controls/Chip");

    /// <summary>Canonical target identifier for <see cref="Controls.FilterChip"/> (<c>Ravia.Controls/FilterChip</c>).</summary>
    public static readonly StyleTargetId FilterChip = StyleTargetId.ForQualified("Ravia.Controls/FilterChip");

    /// <summary>Canonical target identifier for <see cref="Controls.NumericField"/> (<c>Ravia.Controls/NumericField</c>).</summary>
    public static readonly StyleTargetId NumericField = StyleTargetId.ForQualified("Ravia.Controls/NumericField");

    /// <summary>Canonical target identifier for <see cref="RadioButton{TValue}"/> (<c>Ravia.Controls/RadioButton</c>).</summary>
    public static readonly StyleTargetId RadioButton = StyleTargetId.ForQualified("Ravia.Controls/RadioButton");

    /// <summary>Canonical target identifier for <see cref="RadioGroup{TValue}"/> (<c>Ravia.Controls/RadioGroup</c>).</summary>
    public static readonly StyleTargetId RadioGroup = StyleTargetId.ForQualified("Ravia.Controls/RadioGroup");

    /// <summary>Canonical target identifier for <see cref="Controls.RangeSlider"/> (<c>Ravia.Controls/RangeSlider</c>).</summary>
    public static readonly StyleTargetId RangeSlider = StyleTargetId.ForQualified("Ravia.Controls/RangeSlider");

    /// <summary>Canonical target identifier for <see cref="Controls.SegmentedControl"/> (<c>Ravia.Controls/SegmentedControl</c>).</summary>
    public static readonly StyleTargetId SegmentedControl = StyleTargetId.ForQualified("Ravia.Controls/SegmentedControl");

    /// <summary>Canonical target identifier for <see cref="Controls.Slider"/> (<c>Ravia.Controls/Slider</c>).</summary>
    public static readonly StyleTargetId Slider = StyleTargetId.ForQualified("Ravia.Controls/Slider");

    /// <summary>Canonical target identifier for <see cref="Controls.Switch"/> (<c>Ravia.Controls/Switch</c>).</summary>
    public static readonly StyleTargetId Switch = StyleTargetId.ForQualified("Ravia.Controls/Switch");

    /// <summary>Canonical target identifier for <see cref="Controls.TagInput"/> (<c>Ravia.Controls/TagInput</c>).</summary>
    public static readonly StyleTargetId TagInput = StyleTargetId.ForQualified("Ravia.Controls/TagInput");

    // Lists (3)

    /// <summary>Canonical target identifier for <see cref="Controls.Dismissible"/> (<c>Ravia.Controls/Dismissible</c>).</summary>
    public static readonly StyleTargetId Dismissible = StyleTargetId.ForQualified("Ravia.Controls/Dismissible");

    /// <summary>Canonical target identifier for <see cref="ReorderableList{TItem}"/> (<c>Ravia.Controls/ReorderableList</c>).</summary>
    public static readonly StyleTargetId ReorderableList = StyleTargetId.ForQualified("Ravia.Controls/ReorderableList");

    /// <summary>Canonical target identifier for <see cref="Controls.SwipeableRow"/> (<c>Ravia.Controls/SwipeableRow</c>).</summary>
    public static readonly StyleTargetId SwipeableRow = StyleTargetId.ForQualified("Ravia.Controls/SwipeableRow");

    // Media (2)

    /// <summary>Canonical target identifier for <see cref="Controls.Carousel"/> (<c>Ravia.Controls/Carousel</c>).</summary>
    public static readonly StyleTargetId Carousel = StyleTargetId.ForQualified("Ravia.Controls/Carousel");

    /// <summary>Canonical target identifier for <see cref="Controls.PagerView"/> (<c>Ravia.Controls/PagerView</c>).</summary>
    public static readonly StyleTargetId PagerView = StyleTargetId.ForQualified("Ravia.Controls/PagerView");

    // Overlays (4)

    /// <summary>Canonical target identifier for <see cref="Controls.BottomSheet"/> (<c>Ravia.Controls/BottomSheet</c>).</summary>
    public static readonly StyleTargetId BottomSheet = StyleTargetId.ForQualified("Ravia.Controls/BottomSheet");

    /// <summary>Canonical target identifier for <see cref="Controls.ConfirmDialog"/> (<c>Ravia.Controls/ConfirmDialog</c>).</summary>
    public static readonly StyleTargetId ConfirmDialog = StyleTargetId.ForQualified("Ravia.Controls/ConfirmDialog");

    /// <summary>Canonical target identifier for <see cref="Controls.Menu"/> (<c>Ravia.Controls/Menu</c>).</summary>
    public static readonly StyleTargetId Menu = StyleTargetId.ForQualified("Ravia.Controls/Menu");

    /// <summary>Canonical target identifier for <see cref="Controls.OverlayHost"/> (<c>Ravia.Controls/OverlayHost</c>).</summary>
    public static readonly StyleTargetId OverlayHost = StyleTargetId.ForQualified("Ravia.Controls/OverlayHost");

    // Pickers (10)

    /// <summary>Canonical target identifier for <see cref="Autocomplete{TItem}"/> (<c>Ravia.Controls/Autocomplete</c>).</summary>
    public static readonly StyleTargetId Autocomplete = StyleTargetId.ForQualified("Ravia.Controls/Autocomplete");

    /// <summary>Canonical target identifier for <see cref="Controls.Calendar"/> (<c>Ravia.Controls/Calendar</c>).</summary>
    public static readonly StyleTargetId Calendar = StyleTargetId.ForQualified("Ravia.Controls/Calendar");

    /// <summary>Canonical target identifier for <see cref="ComboBox{TItem}"/> (<c>Ravia.Controls/ComboBox</c>).</summary>
    public static readonly StyleTargetId ComboBox = StyleTargetId.ForQualified("Ravia.Controls/ComboBox");

    /// <summary>Canonical target identifier for <see cref="Controls.DatePicker"/> (<c>Ravia.Controls/DatePicker</c>).</summary>
    public static readonly StyleTargetId DatePicker = StyleTargetId.ForQualified("Ravia.Controls/DatePicker");

    /// <summary>Canonical target identifier for <see cref="Controls.DateRangePicker"/> (<c>Ravia.Controls/DateRangePicker</c>).</summary>
    public static readonly StyleTargetId DateRangePicker = StyleTargetId.ForQualified("Ravia.Controls/DateRangePicker");

    /// <summary>Canonical target identifier for <see cref="Controls.DateTimePicker"/> (<c>Ravia.Controls/DateTimePicker</c>).</summary>
    public static readonly StyleTargetId DateTimePicker = StyleTargetId.ForQualified("Ravia.Controls/DateTimePicker");

    /// <summary>Canonical target identifier for <see cref="Controls.SearchBar"/> (<c>Ravia.Controls/SearchBar</c>).</summary>
    public static readonly StyleTargetId SearchBar = StyleTargetId.ForQualified("Ravia.Controls/SearchBar");

    /// <summary>Canonical target identifier for <see cref="Controls.Select"/> (<c>Ravia.Controls/Select</c>).</summary>
    public static readonly StyleTargetId Select = StyleTargetId.ForQualified("Ravia.Controls/Select");

    /// <summary>Canonical target identifier for <see cref="Controls.TimePicker"/> (<c>Ravia.Controls/TimePicker</c>).</summary>
    public static readonly StyleTargetId TimePicker = StyleTargetId.ForQualified("Ravia.Controls/TimePicker");

    /// <summary>Canonical target identifier for <see cref="Controls.TimeSelector"/> (<c>Ravia.Controls/TimeSelector</c>).</summary>
    public static readonly StyleTargetId TimeSelector = StyleTargetId.ForQualified("Ravia.Controls/TimeSelector");

    // Slivers (7)

    /// <summary>Canonical target identifier for <see cref="Controls.CustomScrollView"/> (<c>Ravia.Controls/CustomScrollView</c>).</summary>
    public static readonly StyleTargetId CustomScrollView = StyleTargetId.ForQualified("Ravia.Controls/CustomScrollView");

    /// <summary>Canonical target identifier for <see cref="Controls.SliverAppBar"/> (<c>Ravia.Controls/SliverAppBar</c>).</summary>
    public static readonly StyleTargetId SliverAppBar = StyleTargetId.ForQualified("Ravia.Controls/SliverAppBar");

    /// <summary>Canonical target identifier for <see cref="Controls.SliverBox"/> (<c>Ravia.Controls/SliverBox</c>).</summary>
    public static readonly StyleTargetId SliverBox = StyleTargetId.ForQualified("Ravia.Controls/SliverBox");

    /// <summary>Canonical target identifier for <see cref="Controls.SliverHeader"/> (<c>Ravia.Controls/SliverHeader</c>).</summary>
    public static readonly StyleTargetId SliverHeader = StyleTargetId.ForQualified("Ravia.Controls/SliverHeader");

    /// <summary>Canonical target identifier for <see cref="SliverList{TItem}"/> (<c>Ravia.Controls/SliverList</c>).</summary>
    public static readonly StyleTargetId SliverList = StyleTargetId.ForQualified("Ravia.Controls/SliverList");

    /// <summary>Canonical target identifier for <see cref="Controls.SliverSection"/> (<c>Ravia.Controls/SliverSection</c>).</summary>
    public static readonly StyleTargetId SliverSection = StyleTargetId.ForQualified("Ravia.Controls/SliverSection");

    /// <summary>Canonical target identifier for <see cref="VirtualizeGrid{TItem}"/> (<c>Ravia.Controls/VirtualizeGrid</c>).</summary>
    public static readonly StyleTargetId VirtualizeGrid = StyleTargetId.ForQualified("Ravia.Controls/VirtualizeGrid");

    // Tabs / Navigation (3)

    /// <summary>Canonical target identifier for <see cref="Controls.TabBar"/> (<c>Ravia.Controls/TabBar</c>).</summary>
    public static readonly StyleTargetId TabBar = StyleTargetId.ForQualified("Ravia.Controls/TabBar");

    /// <summary>Canonical target identifier for <see cref="Controls.Tabs"/> (<c>Ravia.Controls/Tabs</c>).</summary>
    public static readonly StyleTargetId Tabs = StyleTargetId.ForQualified("Ravia.Controls/Tabs");

    /// <summary>Canonical target identifier for <see cref="Controls.TabView"/> (<c>Ravia.Controls/TabView</c>).</summary>
    public static readonly StyleTargetId TabView = StyleTargetId.ForQualified("Ravia.Controls/TabView");

    // Viewers (1)

    /// <summary>Canonical target identifier for <see cref="Controls.InteractiveViewer"/> (<c>Ravia.Controls/InteractiveViewer</c>).</summary>
    public static readonly StyleTargetId InteractiveViewer = StyleTargetId.ForQualified("Ravia.Controls/InteractiveViewer");

    // Published / Provisional Composite Parts (12 — activated in Wave 9D C9c)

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
