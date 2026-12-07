using System.Text.Json;

namespace Ravia.A2Ui;

internal static partial class A2UiBasicCatalogBinders
{
    private static void WriteBasicComponentSchema(Utf8JsonWriter writer, string componentType)
    {
        writer.WriteStartObject();
        writer.WriteString("type", "object");
        writer.WritePropertyName("properties");
        writer.WriteStartObject();

        switch (componentType)
        {
            case "Row":
            case "Column":
                WriteProp(writer, "children", "array", "Static child component IDs or dynamic ChildList template.");
                WriteProp(writer, "align", "string", "Cross-axis alignment (start, center, end, stretch).");
                WriteProp(writer, "justify", "string", "Main-axis distribution (start, center, end, spaceBetween, spaceAround, spaceEvenly).");
                break;
            case "List":
                WriteProp(writer, "children", "array", "Static child component IDs or dynamic ChildList template.");
                WriteProp(writer, "direction", "string", "Scroll axis (vertical or horizontal).");
                WriteProp(writer, "align", "string", "Cross-axis alignment.");
                break;
            case "Card":
                WriteProp(writer, "child", "string", "Child component ID.");
                break;
            case "Tabs":
                WriteProp(writer, "tabs", "array", "Array of { title, child } tab definitions.");
                break;
            case "Modal":
                WriteProp(writer, "trigger", "string", "Trigger component ID that opens the modal.");
                WriteProp(writer, "content", "string", "Content component ID displayed inside the modal.");
                break;
            case "Divider":
                WriteProp(writer, "axis", "string", "Orientation: horizontal or vertical.");
                break;
            case "Text":
                WriteProp(writer, "text", "string", "Dynamic text content supporting inline Markdown.");
                WriteProp(writer, "variant", "string", "Typography variant (h1, h2, h3, h4, h5, body, caption).");
                break;
            case "Image":
                WriteProp(writer, "url", "string", "Dynamic image URL validated against A2UiUrlPolicy.");
                WriteProp(writer, "alt", "string", "Accessible alt text.");
                WriteProp(writer, "fit", "string", "Image fit mode (contain, cover, fill, none, scale-down).");
                WriteProp(writer, "variant", "string", "Visual preset (icon, avatar, smallFeature, mediumFeature, largeFeature, header).");
                break;
            case "Icon":
                WriteProp(writer, "name", "string", "Semantic Basic Catalog icon identifier or custom SVG path.");
                break;
            case "Video":
                WriteProp(writer, "url", "string", "Dynamic video URL validated against A2UiUrlPolicy.");
                WriteProp(writer, "title", "string", "Optional title displayed on the video surface.");
                break;
            case "AudioPlayer":
                WriteProp(writer, "url", "string", "Dynamic audio URL validated against A2UiUrlPolicy.");
                WriteProp(writer, "description", "string", "Optional track description.");
                break;
            case "Button":
                WriteProp(writer, "child", "string", "Child component ID (usually Text or Icon).");
                WriteProp(writer, "variant", "string", "Visual style variant (primary, borderless, default).");
                WriteProp(writer, "action", "object", "Event or functionCall executed when clicked.");
                break;
            case "TextField":
                WriteProp(writer, "label", "string", "Visible field label.");
                WriteProp(writer, "value", "string", "Two-way bound text value.");
                WriteProp(writer, "placeholder", "string", "Optional placeholder text.");
                WriteProp(writer, "variant", "string", "Input variant (shortText, longText, number, obscured).");
                break;
            case "CheckBox":
                WriteProp(writer, "label", "string", "Visible checkbox label.");
                WriteProp(writer, "value", "boolean", "Two-way bound boolean state.");
                break;
            case "ChoicePicker":
                WriteProp(writer, "label", "string", "Visible picker label.");
                WriteProp(writer, "value", "string", "Two-way bound string or string-array selection.");
                WriteProp(writer, "options", "array", "Array of { label, value } options.");
                WriteProp(writer, "multipleSelection", "boolean", "Allows selecting multiple options.");
                WriteProp(writer, "displayStyle", "string", "Presentation mode (checkbox, chips, dropdown).");
                WriteProp(writer, "filterable", "boolean", "Shows a filter input.");
                break;
            case "Slider":
                WriteProp(writer, "label", "string", "Visible slider label.");
                WriteProp(writer, "value", "number", "Two-way bound numeric value.");
                WriteProp(writer, "min", "number", "Minimum value.");
                WriteProp(writer, "max", "number", "Maximum value.");
                WriteProp(writer, "steps", "number", "Discrete interval count.");
                break;
            case "DateTimeInput":
                WriteProp(writer, "label", "string", "Visible date/time field label.");
                WriteProp(writer, "value", "string", "Two-way bound ISO 8601 date/time string.");
                WriteProp(writer, "enableDate", "boolean", "Enables date selection.");
                WriteProp(writer, "enableTime", "boolean", "Enables time selection.");
                break;
        }

        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    private static void WriteProp(Utf8JsonWriter writer, string name, string type, string description)
    {
        writer.WritePropertyName(name);
        writer.WriteStartObject();
        writer.WriteString("type", type);
        writer.WriteString("description", description);
        writer.WriteEndObject();
    }
}
