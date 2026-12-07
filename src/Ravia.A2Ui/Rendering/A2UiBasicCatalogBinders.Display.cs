using System.Text.Json;

namespace Ravia.A2Ui;

internal static partial class A2UiBasicCatalogBinders
{
    private static void RegisterDisplayBinders(A2UiCatalogBuilder builder)
    {
        builder.AddComponent(new TextBinder());
        builder.AddComponent(new ImageBinder());
        builder.AddComponent(new IconBinder());
        builder.AddComponent(new VideoBinder());
        builder.AddComponent(new AudioPlayerBinder());
    }

    private sealed class TextBinder : BasicBinderBase
    {
        public override string ComponentType => "Text";

        public override IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context)
        {
            var props = new A2UiTextProps();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!reader.Read()) break;

                switch (prop)
                {
                    case "text":
                    case "value":
                        props.Text = context.ReadDynamicValue(ref reader);
                        break;
                    case "variant":
                    case "usageHint":
                        if (reader.TokenType == JsonTokenType.String) props.Variant = reader.GetString();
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

    private sealed class ImageBinder : BasicBinderBase
    {
        public override string ComponentType => "Image";

        public override IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context)
        {
            var props = new A2UiImageProps();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!reader.Read()) break;

                switch (prop)
                {
                    case "url":
                    case "src":
                        props.Url = context.ReadDynamicValue(ref reader);
                        break;
                    case "alt":
                        props.Alt = context.ReadDynamicValue(ref reader);
                        break;
                    case "fit":
                        if (reader.TokenType == JsonTokenType.String) props.Fit = reader.GetString();
                        else reader.Skip();
                        break;
                    case "variant":
                    case "usageHint":
                        if (reader.TokenType == JsonTokenType.String) props.Variant = reader.GetString();
                        else reader.Skip();
                        break;
                    case "width":
                        if (reader.TokenType == JsonTokenType.Number) props.Width = A2UiProtocolParser.ReadFiniteFloat(ref reader);
                        else reader.Skip();
                        break;
                    case "height":
                        if (reader.TokenType == JsonTokenType.Number) props.Height = A2UiProtocolParser.ReadFiniteFloat(ref reader);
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

    private sealed class IconBinder : BasicBinderBase
    {
        public override string ComponentType => "Icon";

        public override IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context)
        {
            var props = new A2UiIconProps();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!reader.Read()) break;

                switch (prop)
                {
                    case "name":
                        if (reader.TokenType == JsonTokenType.StartObject)
                        {
                            // Could be { "@path": ... }, { "@call": ... }, or { "path": "M..." } custom SVG path.
                            Utf8JsonReader peek = reader;
                            string? svgPath = null;
                            bool isDynamic = false;
                            while (peek.Read() && peek.TokenType != JsonTokenType.EndObject)
                            {
                                string k = peek.GetString() ?? string.Empty;
                                if (!peek.Read()) break;
                                if (k is "@path" or "@call")
                                {
                                    isDynamic = true;
                                    peek.Skip();
                                }
                                else if (k == "path" && peek.TokenType == JsonTokenType.String)
                                {
                                    svgPath = peek.GetString();
                                }
                                else
                                {
                                    peek.Skip();
                                }
                            }

                            if (!isDynamic && !string.IsNullOrEmpty(svgPath))
                            {
                                props.CustomSvgPath = svgPath;
                                reader.Skip();
                            }
                            else
                            {
                                props.Name = context.ReadDynamicValue(ref reader);
                            }
                        }
                        else
                        {
                            props.Name = context.ReadDynamicValue(ref reader);
                        }

                        break;
                    case "size":
                        if (reader.TokenType == JsonTokenType.Number) props.Size = A2UiProtocolParser.ReadFiniteFloat(ref reader);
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

    private sealed class VideoBinder : BasicBinderBase
    {
        public override string ComponentType => "Video";

        public override IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context)
        {
            var props = new A2UiVideoProps();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!reader.Read()) break;

                switch (prop)
                {
                    case "url":
                    case "src":
                        props.Url = context.ReadDynamicValue(ref reader);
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

    private sealed class AudioPlayerBinder : BasicBinderBase
    {
        public override string ComponentType => "AudioPlayer";

        public override IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context)
        {
            var props = new A2UiAudioPlayerProps();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!reader.Read()) break;

                switch (prop)
                {
                    case "url":
                    case "src":
                        props.Url = context.ReadDynamicValue(ref reader);
                        break;
                    case "description":
                    case "title":
                        props.Description = context.ReadDynamicValue(ref reader);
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
