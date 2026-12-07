using System.Text.Json;

namespace Ravia.A2Ui;

/// <summary>
/// Registration entry point and layout-component binders (<c>Row</c>, <c>Column</c>, <c>List</c>,
/// <c>Card</c>, <c>Tabs</c>, <c>Modal</c>, <c>Divider</c>) for the A2UI v1.0 Basic Catalog.
/// </summary>
internal static partial class A2UiBasicCatalogBinders
{
    internal static void RegisterAll(A2UiCatalogBuilder builder)
    {
        // Layout (7)
        builder.AddComponent(new RowBinder());
        builder.AddComponent(new ColumnBinder());
        builder.AddComponent(new ListBinder());
        builder.AddComponent(new CardBinder());
        builder.AddComponent(new TabsBinder());
        builder.AddComponent(new ModalBinder());
        builder.AddComponent(new DividerBinder());

        // Display & Media (5)
        RegisterDisplayBinders(builder);

        // Input & Interactive (6)
        RegisterInputBinders(builder);
    }

    internal abstract class BasicBinderBase : IA2UiComponentBinder
    {
        public string CatalogId => A2UiConstants.BasicCatalogId;
        public abstract string ComponentType { get; }
        public abstract IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context);

        // Basic Catalog rendering dispatches directly in A2UiSurface via A2UiBasicComponentKind fast switch.
        public void Render(scoped ref FrameBuilder b, ref A2UiRenderContext context, IA2UiParsedProps props)
        {
            _ = b;
            _ = context;
            _ = props;
        }

        public void WriteJsonSchema(Utf8JsonWriter writer) =>
            WriteBasicComponentSchema(writer, ComponentType);
    }

    private static A2UiFlexProps ParseFlexProps(ref Utf8JsonReader reader, in A2UiParseContext context)
    {
        var props = new A2UiFlexProps();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string prop = reader.GetString() ?? string.Empty;
            if (!reader.Read()) break;

            switch (prop)
            {
                case "children":
                    props.Children = context.ReadChildList(ref reader);
                    break;
                case "align":
                case "alignment":
                    if (reader.TokenType == JsonTokenType.String) props.Align = reader.GetString();
                    else reader.Skip();
                    break;
                case "justify":
                case "distribution":
                    if (reader.TokenType == JsonTokenType.String) props.Justify = reader.GetString();
                    else reader.Skip();
                    break;
                case "gap":
                    if (reader.TokenType == JsonTokenType.Number) props.Gap = A2UiProtocolParser.ReadFiniteFloat(ref reader);
                    else reader.Skip();
                    break;
                default:
                    reader.Skip();
                    break;
            }
        }

        return props;
    }

    private sealed class RowBinder : BasicBinderBase
    {
        public override string ComponentType => "Row";
        public override IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context) =>
            ParseFlexProps(ref reader, in context);
    }

    private sealed class ColumnBinder : BasicBinderBase
    {
        public override string ComponentType => "Column";
        public override IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context) =>
            ParseFlexProps(ref reader, in context);
    }

    private sealed class ListBinder : BasicBinderBase
    {
        public override string ComponentType => "List";

        public override IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context)
        {
            var props = new A2UiListProps();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!reader.Read()) break;

                switch (prop)
                {
                    case "children":
                        props.Children = context.ReadChildList(ref reader);
                        break;
                    case "direction":
                        {
                            string? dir = A2UiProtocolParser.ReadStringOrSkip(ref reader);
                            props.Horizontal = string.Equals(dir, "horizontal", StringComparison.OrdinalIgnoreCase);
                            break;
                        }
                    case "align":
                    case "alignment":
                        if (reader.TokenType == JsonTokenType.String) props.Align = reader.GetString();
                        else reader.Skip();
                        break;
                    case "gap":
                        if (reader.TokenType == JsonTokenType.Number) props.Gap = A2UiProtocolParser.ReadFiniteFloat(ref reader);
                        else reader.Skip();
                        break;
                    case "maxHeight":
                        if (reader.TokenType == JsonTokenType.Number) props.MaxHeight = A2UiProtocolParser.ReadFiniteFloat(ref reader);
                        else reader.Skip();
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }

            return props;
        }
    }

    private sealed class CardBinder : BasicBinderBase
    {
        public override string ComponentType => "Card";

        public override IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context)
        {
            _ = context;
            var props = new A2UiCardProps();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!reader.Read()) break;

                if (prop == "child" && reader.TokenType == JsonTokenType.String)
                {
                    props.ChildId = reader.GetString();
                }
                else
                {
                    reader.Skip();
                }
            }

            return props;
        }
    }

    private sealed class TabsBinder : BasicBinderBase
    {
        public override string ComponentType => "Tabs";

        public override IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context)
        {
            var props = new A2UiTabsProps();
            var list = new List<A2UiTabItem>(4);
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!reader.Read()) break;

                if ((prop == "tabs" || prop == "tabItems") && reader.TokenType == JsonTokenType.StartArray)
                {
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        if (reader.TokenType != JsonTokenType.StartObject)
                        {
                            reader.Skip();
                            continue;
                        }

                        A2UiDynamicValue title = A2UiDynamicValue.Unset;
                        string? childId = null;
                        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                        {
                            string tp = reader.GetString() ?? string.Empty;
                            if (!reader.Read()) break;
                            if (tp == "title") title = context.ReadDynamicValue(ref reader);
                            else if (tp == "child" && reader.TokenType == JsonTokenType.String) childId = reader.GetString();
                            else reader.Skip();
                        }

                        if (!string.IsNullOrEmpty(childId))
                        {
                            list.Add(new A2UiTabItem(title, childId));
                        }
                    }
                }
                else
                {
                    reader.Skip();
                }
            }

            props.Tabs = list.Count == 0 ? Array.Empty<A2UiTabItem>() : list.ToArray();
            return props;
        }
    }

    private sealed class ModalBinder : BasicBinderBase
    {
        public override string ComponentType => "Modal";

        public override IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context)
        {
            var props = new A2UiModalProps();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!reader.Read()) break;

                switch (prop)
                {
                    case "trigger":
                    case "entryPointChild":
                        if (reader.TokenType == JsonTokenType.String) props.TriggerChildId = reader.GetString();
                        else reader.Skip();
                        break;
                    case "content":
                    case "contentChild":
                        if (reader.TokenType == JsonTokenType.String) props.ContentChildId = reader.GetString();
                        else reader.Skip();
                        break;
                    case "title":
                        props.Title = context.ReadDynamicValue(ref reader);
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }

            return props;
        }
    }

    private sealed class DividerBinder : BasicBinderBase
    {
        public override string ComponentType => "Divider";

        public override IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context)
        {
            _ = context;
            var props = new A2UiDividerProps();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!reader.Read()) break;

                if (prop == "axis" && reader.TokenType == JsonTokenType.String)
                {
                    props.Vertical = string.Equals(reader.GetString(), "vertical", StringComparison.OrdinalIgnoreCase);
                }
                else
                {
                    reader.Skip();
                }
            }

            return props;
        }
    }
}
