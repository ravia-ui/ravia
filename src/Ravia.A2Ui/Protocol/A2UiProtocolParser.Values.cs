using System.Text.Json;

namespace Ravia.A2Ui;

internal static partial class A2UiProtocolParser
{
    internal static string? ReadStringOrSkip(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return reader.GetString();
        }

        reader.Skip();
        return null;
    }

    internal static bool ReadBoolOrSkip(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.True)
        {
            return true;
        }

        if (reader.TokenType == JsonTokenType.False)
        {
            return false;
        }

        reader.Skip();
        return false;
    }

    internal static double ReadFiniteDouble(ref Utf8JsonReader reader)
    {
        if (!reader.TryGetDouble(out double value) || !double.IsFinite(value))
        {
            throw new JsonException("JSON number is outside the finite IEEE-754 double range.");
        }

        return value;
    }

    internal static float ReadFiniteFloat(ref Utf8JsonReader reader)
    {
        float narrowed = (float)ReadFiniteDouble(ref reader);
        if (!float.IsFinite(narrowed))
        {
            throw new JsonException("JSON number is outside the finite IEEE-754 single-precision range.");
        }

        return narrowed;
    }

    internal static int ReadFiniteInt32(ref Utf8JsonReader reader)
    {
        double value = ReadFiniteDouble(ref reader);
        if (value < int.MinValue || value > int.MaxValue || Math.Truncate(value) != value)
        {
            throw new JsonException("JSON number is outside the 32-bit integer range.");
        }

        return (int)value;
    }

    private static A2UiValue ReadScalarOrRaw(ref Utf8JsonReader reader)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null: return A2UiValue.Null;
            case JsonTokenType.True: return A2UiValue.True;
            case JsonTokenType.False: return A2UiValue.False;
            case JsonTokenType.Number: return A2UiValue.FromNumber(ReadFiniteDouble(ref reader));
            case JsonTokenType.String: return A2UiValue.FromString(reader.GetString());
            default:
                reader.Skip();
                return A2UiValue.Undefined;
        }
    }

    internal static A2UiDynamicValue ReadDynamicValue(ref Utf8JsonReader reader, int maxDepth, int depth = 0)
    {
        if (depth > maxDepth)
        {
            reader.Skip();
            return A2UiDynamicValue.Unset;
        }

        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return A2UiDynamicValue.FromLiteral(A2UiValue.Null);
            case JsonTokenType.True:
                return A2UiDynamicValue.FromLiteral(A2UiValue.True);
            case JsonTokenType.False:
                return A2UiDynamicValue.FromLiteral(A2UiValue.False);
            case JsonTokenType.Number:
                return A2UiDynamicValue.FromLiteral(A2UiValue.FromNumber(ReadFiniteDouble(ref reader)));
            case JsonTokenType.String:
                return A2UiDynamicValue.FromLiteral(A2UiValue.FromString(reader.GetString()));
            case JsonTokenType.StartArray:
                {
                    var dynItems = new List<A2UiDynamicValue>(4);
                    var strItems = new List<string>(4);
                    bool allStrings = true;
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        if (reader.TokenType == JsonTokenType.String)
                        {
                            string s = reader.GetString() ?? string.Empty;
                            strItems.Add(s);
                            dynItems.Add(A2UiDynamicValue.FromLiteral(A2UiValue.FromString(s)));
                        }
                        else
                        {
                            allStrings = false;
                            dynItems.Add(ReadDynamicValue(ref reader, maxDepth, depth + 1));
                        }
                    }

                    if (allStrings && dynItems.Count > 0)
                    {
                        return A2UiDynamicValue.FromStringArray(strItems.ToArray());
                    }

                    return A2UiDynamicValue.FromDynamicList(dynItems.ToArray());
                }

            case JsonTokenType.StartObject:
                {
                    string? path = null;
                    string? callName = null;
                    string? catalogId = null;
                    A2UiNamedArg[]? args = null;
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        string prop = reader.GetString() ?? string.Empty;
                        if (!reader.Read())
                        {
                            break;
                        }

                        switch (prop)
                        {
                            case "@path":
                                path = ReadStringOrSkip(ref reader);
                                break;
                            case "@call":
                                callName = ReadStringOrSkip(ref reader);
                                break;
                            case "catalogId":
                            case "@catalogId":
                                catalogId = ReadStringOrSkip(ref reader);
                                break;
                            case "args":
                                args = ReadNamedArgs(ref reader, maxDepth, depth + 1);
                                break;
                            default:
                                reader.Skip();
                                break;
                        }
                    }

                    if (path is not null)
                    {
                        return A2UiDynamicValue.FromPath(path);
                    }

                    if (!string.IsNullOrEmpty(callName))
                    {
                        return A2UiDynamicValue.FromCall(new A2UiFunctionCall(callName, catalogId, args ?? Array.Empty<A2UiNamedArg>()));
                    }

                    return A2UiDynamicValue.Unset;
                }

            default:
                reader.Skip();
                return A2UiDynamicValue.Unset;
        }
    }

    internal static A2UiFunctionCall? ReadFunctionCallObject(ref Utf8JsonReader reader, int maxDepth, int depth = 0)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            return null;
        }

        string? name = null;
        string? catalogId = null;
        A2UiNamedArg[]? args = null;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string prop = reader.GetString() ?? string.Empty;
            if (!reader.Read())
            {
                break;
            }

            switch (prop)
            {
                case "@call":
                case "call":
                case "name":
                    name = ReadStringOrSkip(ref reader);
                    break;
                case "catalogId":
                case "@catalogId":
                    catalogId = ReadStringOrSkip(ref reader);
                    break;
                case "args":
                    args = ReadNamedArgs(ref reader, maxDepth, depth + 1);
                    break;
                default:
                    reader.Skip();
                    break;
            }
        }

        return string.IsNullOrEmpty(name) ? null : new A2UiFunctionCall(name, catalogId, args ?? Array.Empty<A2UiNamedArg>());
    }

    internal static A2UiNamedArg[] ReadNamedArgs(ref Utf8JsonReader reader, int maxDepth, int depth = 0)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            return Array.Empty<A2UiNamedArg>();
        }

        var list = new List<A2UiNamedArg>(4);
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string name = reader.GetString() ?? string.Empty;
            if (!reader.Read())
            {
                break;
            }

            list.Add(new A2UiNamedArg(name, ReadDynamicValue(ref reader, maxDepth, depth + 1)));
        }

        return list.Count == 0 ? Array.Empty<A2UiNamedArg>() : list.ToArray();
    }

    internal static A2UiChildList ReadChildList(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.StartArray)
        {
            return A2UiChildList.FromIds(ReadStringArray(ref reader));
        }

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            string? componentId = null;
            string? path = null;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!reader.Read())
                {
                    break;
                }

                if (prop == "componentId" && reader.TokenType == JsonTokenType.String)
                {
                    componentId = reader.GetString();
                }
                else if ((prop == "path" || prop == "@path") && reader.TokenType == JsonTokenType.String)
                {
                    path = reader.GetString();
                }
                else
                {
                    reader.Skip();
                }
            }

            if (!string.IsNullOrEmpty(componentId) && !string.IsNullOrEmpty(path))
            {
                return A2UiChildList.FromTemplate(componentId, path);
            }

            return A2UiChildList.Empty;
        }

        reader.Skip();
        return A2UiChildList.Empty;
    }

    internal static string[] ReadStringArray(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return Array.Empty<string>();
        }

        var list = new List<string>(4);
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType == JsonTokenType.String)
            {
                list.Add(reader.GetString() ?? string.Empty);
            }
            else
            {
                reader.Skip();
            }
        }

        return list.Count == 0 ? Array.Empty<string>() : list.ToArray();
    }

    internal static A2UiAction? ReadAction(ref Utf8JsonReader reader, int maxDepth)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            return null;
        }

        A2UiAction? result = null;
        string? directEventName = null;
        A2UiNamedArg[]? directContext = null;
        A2UiDynamicValue directUserMessage = A2UiDynamicValue.Unset;

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string prop = reader.GetString() ?? string.Empty;
            if (!reader.Read())
            {
                break;
            }

            switch (prop)
            {
                case "event":
                    if (reader.TokenType == JsonTokenType.StartObject)
                    {
                        string? name = null;
                        A2UiNamedArg[]? ctx = null;
                        A2UiDynamicValue userMsg = A2UiDynamicValue.Unset;
                        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                        {
                            string ep = reader.GetString() ?? string.Empty;
                            if (!reader.Read()) break;
                            if (ep == "name" && reader.TokenType == JsonTokenType.String) name = reader.GetString();
                            else if (ep == "context") ctx = ReadNamedArgs(ref reader, maxDepth, 1);
                            else if (ep == "userMessage") userMsg = ReadDynamicValue(ref reader, maxDepth, 1);
                            else reader.Skip();
                        }

                        if (!string.IsNullOrEmpty(name))
                        {
                            result = new A2UiAction(name, ctx, userMsg);
                        }
                    }
                    else
                    {
                        reader.Skip();
                    }

                    break;

                case "functionCall":
                    {
                        A2UiFunctionCall? call = ReadFunctionCallObject(ref reader, maxDepth, 1);
                        if (call is not null)
                        {
                            result = new A2UiAction(call);
                        }

                        break;
                    }

                case "name":
                    directEventName = ReadStringOrSkip(ref reader);
                    break;
                case "context":
                    directContext = ReadNamedArgs(ref reader, maxDepth, 1);
                    break;
                case "userMessage":
                    directUserMessage = ReadDynamicValue(ref reader, maxDepth, 1);
                    break;
                default:
                    reader.Skip();
                    break;
            }
        }

        if (result is null && !string.IsNullOrEmpty(directEventName))
        {
            result = new A2UiAction(directEventName, directContext, directUserMessage);
        }

        return result;
    }

    private static A2UiAccessibility ReadAccessibility(ref Utf8JsonReader reader, int maxDepth)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            return default;
        }

        A2UiDynamicValue label = A2UiDynamicValue.Unset;
        A2UiDynamicValue description = A2UiDynamicValue.Unset;
        A2UiAccessibilityLive live = A2UiAccessibilityLive.Off;
        bool hidden = false;

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string prop = reader.GetString() ?? string.Empty;
            if (!reader.Read())
            {
                break;
            }

            switch (prop)
            {
                case "label":
                    label = ReadDynamicValue(ref reader, maxDepth, 1);
                    break;
                case "description":
                    description = ReadDynamicValue(ref reader, maxDepth, 1);
                    break;
                case "live":
                    string? mode = ReadStringOrSkip(ref reader);
                    live = mode switch
                    {
                        "polite" => A2UiAccessibilityLive.Polite,
                        "assertive" => A2UiAccessibilityLive.Assertive,
                        _ => A2UiAccessibilityLive.Off,
                    };
                    break;
                case "hidden":
                    hidden = ReadBoolOrSkip(ref reader);
                    break;
                default:
                    reader.Skip();
                    break;
            }
        }

        return new A2UiAccessibility(label, description, live, hidden);
    }

    private static A2UiCheckRule[]? ReadChecks(ref Utf8JsonReader reader, int maxDepth)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return null;
        }

        var list = new List<A2UiCheckRule>(2);
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                reader.Skip();
                continue;
            }

            A2UiDynamicValue condition = A2UiDynamicValue.Unset;
            A2UiDynamicValue message = A2UiDynamicValue.Unset;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!reader.Read()) break;
                if (prop == "condition")
                {
                    condition = ReadDynamicValue(ref reader, maxDepth, 1);
                }
                else if (prop == "message")
                {
                    message = ReadDynamicValue(ref reader, maxDepth, 1);
                }
                else
                {
                    reader.Skip();
                }
            }

            if (!condition.IsUnset)
            {
                list.Add(new A2UiCheckRule(condition, message));
            }
        }

        return list.Count == 0 ? null : list.ToArray();
    }
}
