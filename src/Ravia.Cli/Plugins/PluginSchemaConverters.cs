using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ravia.Cli.Plugins;

internal static class RaviaPluginJsonGuards
{
    /// <summary>
    /// Scans the JSON value starting at <paramref name="probe"/> (copied by value from the active reader)
    /// and throws <see cref="JsonException"/> if any JSON object at any nesting depth declares duplicate property names.
    /// </summary>
    public static void AssertNoDuplicateProperties(ref Utf8JsonReader probe, string documentName)
    {
        if (probe.TokenType != JsonTokenType.StartObject)
        {
            return;
        }

        var objectScopes = new Stack<HashSet<string>>();
        objectScopes.Push(new HashSet<string>(StringComparer.Ordinal));
        var containerIsObject = new Stack<bool>();
        containerIsObject.Push(true);

        while (probe.Read())
        {
            switch (probe.TokenType)
            {
                case JsonTokenType.StartObject:
                    objectScopes.Push(new HashSet<string>(StringComparer.Ordinal));
                    containerIsObject.Push(true);
                    break;
                case JsonTokenType.EndObject:
                    _ = objectScopes.Pop();
                    _ = containerIsObject.Pop();
                    if (containerIsObject.Count == 0)
                    {
                        return;
                    }

                    break;
                case JsonTokenType.StartArray:
                    containerIsObject.Push(false);
                    break;
                case JsonTokenType.EndArray:
                    _ = containerIsObject.Pop();
                    if (containerIsObject.Count == 0)
                    {
                        return;
                    }

                    break;
                case JsonTokenType.PropertyName:
                    string propName = probe.GetString() ?? string.Empty;
                    if (!objectScopes.Peek().Add(propName))
                    {
                        throw new JsonException($"Duplicate JSON property '{propName}' in {documentName}.");
                    }

                    break;
            }
        }
    }
}

/// <summary>
/// Reflection-free, NativeAOT-safe <see cref="JsonConverter{T}"/> for <see cref="RaviaPluginManifestV1"/>
/// rejecting duplicate JSON properties at any nesting depth (<c>M9.0</c> <c>D5</c>).
/// </summary>
public sealed class RaviaPluginManifestV1JsonConverter : JsonConverter<RaviaPluginManifestV1>
{
    /// <inheritdoc />
    public override RaviaPluginManifestV1 Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("ravia.plugin.json root must be a JSON object.");
        }

        Utf8JsonReader probe = reader;
        RaviaPluginJsonGuards.AssertNoDuplicateProperties(ref probe, "ravia.plugin.json");

        var result = new RaviaPluginManifestV1 { SchemaVersion = 0, Kind = string.Empty };
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return result;
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException("Expected property name in ravia.plugin.json.");
            }

            string propName = reader.GetString() ?? string.Empty;
            if (!reader.Read())
            {
                throw new JsonException($"Unexpected end of JSON while reading '{propName}' in ravia.plugin.json.");
            }

            switch (propName)
            {
                case "schemaVersion":
                    result.SchemaVersion = reader.TokenType == JsonTokenType.Number
                        ? reader.GetInt32()
                        : throw new JsonException("'schemaVersion' must be an integer.");
                    break;
                case "id":
                    result.Id = reader.TokenType == JsonTokenType.Null
                        ? null!
                        : reader.TokenType == JsonTokenType.String
                            ? reader.GetString() ?? string.Empty
                            : throw new JsonException("'id' must be a string.");
                    break;
                case "version":
                    result.Version = reader.TokenType == JsonTokenType.Null
                        ? null!
                        : reader.TokenType == JsonTokenType.String
                            ? reader.GetString() ?? string.Empty
                            : throw new JsonException("'version' must be a string.");
                    break;
                case "kind":
                    result.Kind = reader.TokenType == JsonTokenType.Null
                        ? null!
                        : reader.TokenType == JsonTokenType.String
                            ? reader.GetString() ?? string.Empty
                            : throw new JsonException("'kind' must be a string.");
                    break;
                case "raviaVersionRange":
                    result.RaviaVersionRange = reader.TokenType == JsonTokenType.Null
                        ? null
                        : reader.TokenType == JsonTokenType.String
                            ? reader.GetString()
                            : throw new JsonException("'raviaVersionRange' must be a string.");
                    break;
                case "platforms":
                    result.Platforms = reader.TokenType == JsonTokenType.Null
                        ? null
                        : JsonSerializer.Deserialize(ref reader, RaviaPluginSchemaJsonContext.Default.DictionaryStringRaviaPluginPlatformSpecV1);
                    break;
                default:
                    result.ExtensionData ??= new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                    using (JsonDocument doc = JsonDocument.ParseValue(ref reader))
                    {
                        result.ExtensionData[propName] = doc.RootElement.Clone();
                    }

                    break;
            }
        }

        throw new JsonException("Unterminated ravia.plugin.json object.");
    }

    /// <inheritdoc />
    public override void Write(
        Utf8JsonWriter writer,
        RaviaPluginManifestV1 value,
        JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteStartObject();
        writer.WriteNumber("schemaVersion", value.SchemaVersion);
        writer.WriteString("id", value.Id);
        writer.WriteString("version", value.Version);
        writer.WriteString("kind", value.Kind);
        if (value.RaviaVersionRange is not null)
        {
            writer.WriteString("raviaVersionRange", value.RaviaVersionRange);
        }

        if (value.Platforms is not null)
        {
            writer.WritePropertyName("platforms");
            JsonSerializer.Serialize(writer, value.Platforms, RaviaPluginSchemaJsonContext.Default.DictionaryStringRaviaPluginPlatformSpecV1);
        }

        if (value.ExtensionData is not null)
        {
            foreach (KeyValuePair<string, JsonElement> kvp in value.ExtensionData)
            {
                writer.WritePropertyName(kvp.Key);
                kvp.Value.WriteTo(writer);
            }
        }

        writer.WriteEndObject();
    }
}

/// <summary>
/// Reflection-free, NativeAOT-safe <see cref="JsonConverter{T}"/> for <see cref="RaviaPluginsLockV1"/>
/// rejecting duplicate JSON properties at any nesting depth (<c>M9.0</c> <c>D5</c>).
/// </summary>
public sealed class RaviaPluginsLockV1JsonConverter : JsonConverter<RaviaPluginsLockV1>
{
    /// <inheritdoc />
    public override RaviaPluginsLockV1 Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("ravia.plugins.lock.json root must be a JSON object.");
        }

        Utf8JsonReader probe = reader;
        RaviaPluginJsonGuards.AssertNoDuplicateProperties(ref probe, "ravia.plugins.lock.json");

        var result = new RaviaPluginsLockV1();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return result;
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException("Expected property name in ravia.plugins.lock.json.");
            }

            string propName = reader.GetString() ?? string.Empty;
            if (!reader.Read())
            {
                throw new JsonException($"Unexpected end of JSON while reading '{propName}' in ravia.plugins.lock.json.");
            }

            switch (propName)
            {
                case "schemaVersion":
                    result.SchemaVersion = reader.TokenType == JsonTokenType.Number
                        ? reader.GetInt32()
                        : throw new JsonException("'schemaVersion' must be an integer.");
                    break;
                case "resolverVersion":
                    result.ResolverVersion = reader.TokenType == JsonTokenType.Null
                        ? null!
                        : reader.TokenType == JsonTokenType.String
                            ? reader.GetString() ?? string.Empty
                            : throw new JsonException("'resolverVersion' must be a string.");
                    break;
                case "inputDigest":
                    result.InputDigest = reader.TokenType == JsonTokenType.Null
                        ? null!
                        : reader.TokenType == JsonTokenType.String
                            ? reader.GetString() ?? string.Empty
                            : throw new JsonException("'inputDigest' must be a string.");
                    break;
                case "plugins":
                    result.Plugins = reader.TokenType == JsonTokenType.Null
                        ? null
                        : JsonSerializer.Deserialize(ref reader, RaviaPluginSchemaJsonContext.Default.ListRaviaPluginLockEntryV1);
                    break;
                default:
                    result.ExtensionData ??= new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                    using (JsonDocument doc = JsonDocument.ParseValue(ref reader))
                    {
                        result.ExtensionData[propName] = doc.RootElement.Clone();
                    }

                    break;
            }
        }

        throw new JsonException("Unterminated ravia.plugins.lock.json object.");
    }

    /// <inheritdoc />
    public override void Write(
        Utf8JsonWriter writer,
        RaviaPluginsLockV1 value,
        JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteStartObject();
        writer.WriteNumber("schemaVersion", value.SchemaVersion);
        writer.WriteString("resolverVersion", value.ResolverVersion);
        writer.WriteString("inputDigest", value.InputDigest);
        writer.WritePropertyName("plugins");
        if (value.Plugins is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            JsonSerializer.Serialize(writer, value.Plugins, RaviaPluginSchemaJsonContext.Default.ListRaviaPluginLockEntryV1);
        }

        if (value.ExtensionData is not null)
        {
            foreach (KeyValuePair<string, JsonElement> kvp in value.ExtensionData)
            {
                writer.WritePropertyName(kvp.Key);
                kvp.Value.WriteTo(writer);
            }
        }

        writer.WriteEndObject();
    }
}
