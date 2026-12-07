using System.Text.Json;

namespace Ravia.A2Ui;

internal static partial class A2UiBasicCatalogBinders
{
    private static void RegisterInputBinders(A2UiCatalogBuilder builder)
    {
        builder.AddComponent(new ButtonBinder());
        builder.AddComponent(new TextFieldBinder());
        builder.AddComponent(new CheckBoxBinder());
        builder.AddComponent(new ChoicePickerBinder());
        builder.AddComponent(new SliderBinder());
        builder.AddComponent(new DateTimeInputBinder());
    }

    private sealed class ButtonBinder : BasicBinderBase
    {
        public override string ComponentType => "Button";

        public override IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context)
        {
            var props = new A2UiButtonProps();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!reader.Read()) break;

                switch (prop)
                {
                    case "child":
                        if (reader.TokenType == JsonTokenType.String) props.ChildId = reader.GetString();
                        else reader.Skip();
                        break;
                    case "variant":
                        if (reader.TokenType == JsonTokenType.String) props.Variant = reader.GetString();
                        else reader.Skip();
                        break;
                    case "primary":
                        if (reader.TokenType == JsonTokenType.True) props.Variant = "primary";
                        else reader.Skip();
                        break;
                    case "action":
                        props.Action = context.ReadAction(ref reader);
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }

            return props;
        }
    }

    private sealed class TextFieldBinder : BasicBinderBase
    {
        public override string ComponentType => "TextField";

        public override IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context)
        {
            var props = new A2UiTextFieldProps();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!reader.Read()) break;

                switch (prop)
                {
                    case "label":
                        props.Label = context.ReadDynamicValue(ref reader);
                        break;
                    case "value":
                    case "text":
                        props.Value = context.ReadDynamicValue(ref reader);
                        break;
                    case "placeholder":
                        props.Placeholder = context.ReadDynamicValue(ref reader);
                        break;
                    case "variant":
                    case "textFieldType":
                        if (reader.TokenType == JsonTokenType.String && !string.IsNullOrWhiteSpace(reader.GetString()))
                        {
                            props.Variant = reader.GetString()!;
                        }
                        else
                        {
                            reader.Skip();
                        }

                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }

            return props;
        }
    }

    private sealed class CheckBoxBinder : BasicBinderBase
    {
        public override string ComponentType => "CheckBox";

        public override IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context)
        {
            var props = new A2UiCheckBoxProps();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!reader.Read()) break;

                switch (prop)
                {
                    case "label":
                        props.Label = context.ReadDynamicValue(ref reader);
                        break;
                    case "value":
                        props.Value = context.ReadDynamicValue(ref reader);
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }

            return props;
        }
    }

    private sealed class ChoicePickerBinder : BasicBinderBase
    {
        public override string ComponentType => "ChoicePicker";

        public override IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context)
        {
            var props = new A2UiChoicePickerProps();
            var options = new List<A2UiChoiceOption>(4);

            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!reader.Read()) break;

                switch (prop)
                {
                    case "label":
                        props.Label = context.ReadDynamicValue(ref reader);
                        break;
                    case "value":
                        props.Value = context.ReadDynamicValue(ref reader);
                        break;
                    case "options":
                        if (reader.TokenType == JsonTokenType.StartArray)
                        {
                            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                            {
                                if (reader.TokenType != JsonTokenType.StartObject)
                                {
                                    reader.Skip();
                                    continue;
                                }

                                A2UiDynamicValue optLabel = A2UiDynamicValue.Unset;
                                string? optVal = null;
                                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                                {
                                    string op = reader.GetString() ?? string.Empty;
                                    if (!reader.Read()) break;
                                    if (op == "label") optLabel = context.ReadDynamicValue(ref reader);
                                    else if (op == "value" && reader.TokenType == JsonTokenType.String) optVal = reader.GetString();
                                    else reader.Skip();
                                }

                                if (optVal is not null)
                                {
                                    options.Add(new A2UiChoiceOption(optLabel, optVal));
                                }
                            }
                        }
                        else
                        {
                            reader.Skip();
                        }

                        break;
                    case "multipleSelection":
                        props.MultipleSelection = A2UiProtocolParser.ReadBoolOrSkip(ref reader);
                        if (props.MultipleSelection) props.MutuallyExclusive = false;
                        break;
                    case "mutuallyExclusive":
                        props.MutuallyExclusive = A2UiProtocolParser.ReadBoolOrSkip(ref reader);
                        break;
                    case "maxAllowedSelections":
                        if (reader.TokenType == JsonTokenType.Number)
                        {
                            props.MaxAllowedSelections = A2UiProtocolParser.ReadFiniteInt32(ref reader);
                            if (props.MaxAllowedSelections > 1)
                            {
                                props.MultipleSelection = true;
                                props.MutuallyExclusive = false;
                            }
                        }
                        else
                        {
                            reader.Skip();
                        }

                        break;
                    case "displayStyle":
                        if (reader.TokenType == JsonTokenType.String && !string.IsNullOrWhiteSpace(reader.GetString()))
                        {
                            props.DisplayStyle = reader.GetString()!;
                        }
                        else
                        {
                            reader.Skip();
                        }

                        break;
                    case "variant":
                        if (reader.TokenType == JsonTokenType.String)
                        {
                            string? v = reader.GetString();
                            if (string.Equals(v, "multipleSelection", StringComparison.OrdinalIgnoreCase))
                            {
                                props.MultipleSelection = true;
                                props.MutuallyExclusive = false;
                            }
                            else if (string.Equals(v, "mutuallyExclusive", StringComparison.OrdinalIgnoreCase))
                            {
                                props.MultipleSelection = false;
                                props.MutuallyExclusive = true;
                            }
                        }
                        else
                        {
                            reader.Skip();
                        }

                        break;
                    case "filterable":
                        props.Filterable = A2UiProtocolParser.ReadBoolOrSkip(ref reader);
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }

            props.Options = options.Count == 0 ? Array.Empty<A2UiChoiceOption>() : options.ToArray();
            return props;
        }
    }

    private sealed class SliderBinder : BasicBinderBase
    {
        public override string ComponentType => "Slider";

        public override IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context)
        {
            var props = new A2UiSliderProps();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!reader.Read()) break;

                switch (prop)
                {
                    case "label":
                        props.Label = context.ReadDynamicValue(ref reader);
                        break;
                    case "value":
                        props.Value = context.ReadDynamicValue(ref reader);
                        break;
                    case "min":
                        if (reader.TokenType == JsonTokenType.Number) props.Min = A2UiProtocolParser.ReadFiniteDouble(ref reader);
                        else reader.Skip();
                        break;
                    case "max":
                        if (reader.TokenType == JsonTokenType.Number) props.Max = A2UiProtocolParser.ReadFiniteDouble(ref reader);
                        else reader.Skip();
                        break;
                    case "steps":
                    case "step":
                        if (reader.TokenType == JsonTokenType.Number) props.Steps = A2UiProtocolParser.ReadFiniteDouble(ref reader);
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

    private sealed class DateTimeInputBinder : BasicBinderBase
    {
        public override string ComponentType => "DateTimeInput";

        public override IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context)
        {
            var props = new A2UiDateTimeInputProps();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!reader.Read()) break;

                switch (prop)
                {
                    case "label":
                        props.Label = context.ReadDynamicValue(ref reader);
                        break;
                    case "value":
                        props.Value = context.ReadDynamicValue(ref reader);
                        break;
                    case "enableDate":
                        props.EnableDate = A2UiProtocolParser.ReadBoolOrSkip(ref reader);
                        break;
                    case "enableTime":
                        props.EnableTime = A2UiProtocolParser.ReadBoolOrSkip(ref reader);
                        break;
                    case "min":
                        if (reader.TokenType == JsonTokenType.String) props.Min = reader.GetString();
                        else reader.Skip();
                        break;
                    case "max":
                        if (reader.TokenType == JsonTokenType.String) props.Max = reader.GetString();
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
}
