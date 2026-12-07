namespace Ravia.A2Ui;

/// <summary>Parsed properties for Basic Catalog <c>Row</c> and <c>Column</c>.</summary>
internal sealed class A2UiFlexProps : IA2UiParsedProps
{
    public A2UiChildList Children;
    public string? Align;
    public string? Justify;
    public float Gap = 8f;
}

/// <summary>Parsed properties for Basic Catalog <c>List</c>.</summary>
internal sealed class A2UiListProps : IA2UiParsedProps
{
    public A2UiChildList Children;
    public bool Horizontal;
    public string? Align;
    public float Gap = 8f;
    public float? MaxHeight;
}

/// <summary>Parsed properties for Basic Catalog <c>Card</c>.</summary>
internal sealed class A2UiCardProps : IA2UiParsedProps
{
    public string? ChildId;
}

/// <summary>Single tab definition inside Basic Catalog <c>Tabs</c>.</summary>
internal readonly record struct A2UiTabItem(A2UiDynamicValue Title, string ChildId);

/// <summary>Parsed properties for Basic Catalog <c>Tabs</c>.</summary>
internal sealed class A2UiTabsProps : IA2UiParsedProps
{
    public A2UiTabItem[] Tabs = Array.Empty<A2UiTabItem>();
}

/// <summary>Parsed properties for Basic Catalog <c>Modal</c>.</summary>
internal sealed class A2UiModalProps : IA2UiParsedProps
{
    public string? TriggerChildId;
    public string? ContentChildId;
    public A2UiDynamicValue Title;
}

/// <summary>Parsed properties for Basic Catalog <c>Divider</c>.</summary>
internal sealed class A2UiDividerProps : IA2UiParsedProps
{
    public bool Vertical;
}

/// <summary>Parsed properties for Basic Catalog <c>Text</c>.</summary>
internal sealed class A2UiTextProps : IA2UiParsedProps
{
    public A2UiDynamicValue Text;
    public string? Variant;
}

/// <summary>Parsed properties for Basic Catalog <c>Image</c>.</summary>
internal sealed class A2UiImageProps : IA2UiParsedProps
{
    public A2UiDynamicValue Url;
    public A2UiDynamicValue Alt;
    public string? Fit;
    public string? Variant;
    public float? Width;
    public float? Height;
}

/// <summary>Parsed properties for Basic Catalog <c>Icon</c>.</summary>
internal sealed class A2UiIconProps : IA2UiParsedProps
{
    public A2UiDynamicValue Name;
    public string? CustomSvgPath;
    public float Size = 20f;
}

/// <summary>Parsed properties for Basic Catalog <c>Video</c>.</summary>
internal sealed class A2UiVideoProps : IA2UiParsedProps
{
    public A2UiDynamicValue Url;
    public A2UiDynamicValue Title;
}

/// <summary>Parsed properties for Basic Catalog <c>AudioPlayer</c>.</summary>
internal sealed class A2UiAudioPlayerProps : IA2UiParsedProps
{
    public A2UiDynamicValue Url;
    public A2UiDynamicValue Description;
}

/// <summary>Parsed properties for Basic Catalog <c>Button</c>.</summary>
internal sealed class A2UiButtonProps : IA2UiParsedProps
{
    public string? ChildId;
    public string? Variant;
    public A2UiAction? Action;
}

/// <summary>Parsed properties for Basic Catalog <c>TextField</c>.</summary>
internal sealed class A2UiTextFieldProps : IA2UiParsedProps
{
    public A2UiDynamicValue Label;
    public A2UiDynamicValue Value;
    public A2UiDynamicValue Placeholder;
    public string Variant = "shortText";
}

/// <summary>Parsed properties for Basic Catalog <c>CheckBox</c>.</summary>
internal sealed class A2UiCheckBoxProps : IA2UiParsedProps
{
    public A2UiDynamicValue Label;
    public A2UiDynamicValue Value;
}

/// <summary>Single selectable option inside Basic Catalog <c>ChoicePicker</c>.</summary>
internal readonly record struct A2UiChoiceOption(A2UiDynamicValue Label, string Value);

/// <summary>Parsed properties for Basic Catalog <c>ChoicePicker</c>.</summary>
internal sealed class A2UiChoicePickerProps : IA2UiParsedProps
{
    public A2UiDynamicValue Label;
    public A2UiDynamicValue Value;
    public A2UiChoiceOption[] Options = Array.Empty<A2UiChoiceOption>();
    public bool MultipleSelection;
    public bool MutuallyExclusive = true;
    public int? MaxAllowedSelections;
    public string DisplayStyle = "checkbox";
    public bool Filterable;

    public bool IsMultiSelect =>
        MultipleSelection || (!MutuallyExclusive && MaxAllowedSelections != 1);
}

/// <summary>Parsed properties for Basic Catalog <c>Slider</c>.</summary>
internal sealed class A2UiSliderProps : IA2UiParsedProps
{
    public A2UiDynamicValue Label;
    public A2UiDynamicValue Value;
    public double Min;
    public double Max = 100d;
    public double Steps;
}

/// <summary>Parsed properties for Basic Catalog <c>DateTimeInput</c>.</summary>
internal sealed class A2UiDateTimeInputProps : IA2UiParsedProps
{
    public A2UiDynamicValue Label;
    public A2UiDynamicValue Value;
    public bool EnableDate = true;
    public bool EnableTime;
    public string? Min;
    public string? Max;
}
