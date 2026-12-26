using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ravia.Cli.Plugins;

/// <summary>
/// Frozen <c>M9.0</c> <c>D5</c> plugin diagnostic codes (<c>RAVPLG001</c>–<c>RAVPLG006</c>).
/// </summary>
public static class RaviaPluginDiagnosticCode
{
    /// <summary>Unknown or ambiguous plugin public ID.</summary>
    public const string UnknownOrAmbiguousId = "RAVPLG001";

    /// <summary>Invalid plugin manifest, app config, lock schema, identifier, permission, or unsafe metadata.</summary>
    public const string InvalidMetadataOrSchema = "RAVPLG002";

    /// <summary>Dependency, version, or capability provider conflict.</summary>
    public const string DependencyConflict = "RAVPLG003";

    /// <summary>Missing required target OS or RID support (never inferred across device/simulator).</summary>
    public const string MissingRequiredTarget = "RAVPLG004";

    /// <summary>Stale plugin mapping or lock input digest mismatch.</summary>
    public const string StaleMapping = "RAVPLG005";

    /// <summary>Invalid or non-constructible <c>IRaviaPlugin</c> entry point contract.</summary>
    public const string InvalidProvider = "RAVPLG006";
}

/// <summary>
/// Structured diagnostic emitted by <see cref="RaviaPluginManifestValidator"/> (<c>M9.0</c> <c>D5</c>).
/// </summary>
/// <param name="Code">Canonical <c>RAVPLG001</c>–<c>RAVPLG006</c> diagnostic code.</param>
/// <param name="FieldPath">JSON field path where the issue occurred.</param>
/// <param name="Message">Actionable human-readable diagnostic message.</param>
public sealed record RaviaPluginDiagnostic(
    string Code,
    string FieldPath,
    string Message);

/// <summary>
/// Result returned by <see cref="RaviaPluginManifestValidator"/> (<c>M9.0</c> <c>D5</c>).
/// </summary>
/// <param name="Diagnostics">All validation diagnostics; empty when valid.</param>
public sealed record RaviaPluginValidationResult(IReadOnlyList<RaviaPluginDiagnostic> Diagnostics)
{
    /// <summary>True when zero diagnostics were emitted.</summary>
    public bool IsValid => Diagnostics.Count == 0;
}

/// <summary>
/// Frozen v1 plugin kind distinguishing native-adapter plugins from pure portable control libraries (<c>M9.0</c> <c>D5</c>).
/// </summary>
public enum RaviaPluginKind
{
    /// <summary>Plugin requires one or more OS/RID adapter packages.</summary>
    Native = 0,

    /// <summary>Pure portable .NET/Ravia library requiring zero native OS adapter packages.</summary>
    Portable = 1,
}

/// <summary>
/// Platform-specific adapter specification inside <c>ravia/ravia.plugin.json</c> (schema v1, <c>M9.0</c> <c>D5</c>).
/// </summary>
public sealed class RaviaPluginPlatformSpecV1
{
    /// <summary>Adapter NuGet package ID (e.g., <c>Acme.BarcodeScanner.Windows</c>).</summary>
    [JsonPropertyName("package")]
    public string Package { get; set; } = string.Empty;

    /// <summary>Exact adapter NuGet package version.</summary>
    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    /// <summary>Exact supported runtime identifiers (e.g., <c>["win-x64", "win-arm64"]</c>).</summary>
    [JsonPropertyName("rids")]
    public List<string> Rids { get; set; } = new();

    /// <summary>Optional explicit simulator runtime identifiers (never inferred from device RIDs).</summary>
    [JsonPropertyName("simulatorRids")]
    public List<string>? SimulatorRids { get; set; }

    /// <summary>Optional minimum OS version (e.g., <c>"16.0"</c> or <c>"28.0"</c>).</summary>
    [JsonPropertyName("minOsVersion")]
    public string? MinOsVersion { get; set; }

    /// <summary>Declared native asset kinds (e.g., <c>["xcframework"]</c>, <c>["aar"]</c>, <c>["dll"]</c>, <c>["so"]</c>).</summary>
    [JsonPropertyName("nativeAssetKinds")]
    public List<string>? NativeAssetKinds { get; set; }

    /// <summary>Fully-qualified public constructible <c>IRaviaPlugin</c> type name.</summary>
    [JsonPropertyName("entryPoint")]
    public string EntryPoint { get; set; } = string.Empty;

    /// <summary>Canonical <c>RaviaPermissionCatalog</c> permission names required on this platform.</summary>
    [JsonPropertyName("permissions")]
    public List<string>? Permissions { get; set; }

    /// <summary>Required logical capabilities guaranteed by this adapter (e.g., <c>"scanner.service"</c>).</summary>
    [JsonPropertyName("requiredCapabilities")]
    public List<string>? RequiredCapabilities { get; set; }

    /// <summary>Optional logical capabilities provided when supported (e.g., <c>"scanner.preview"</c>).</summary>
    [JsonPropertyName("optionalCapabilities")]
    public List<string>? OptionalCapabilities { get; set; }

    /// <summary>Optional JSON schema identifier or version for typed plugin options.</summary>
    [JsonPropertyName("optionsSchema")]
    public string? OptionsSchema { get; set; }

    /// <summary>Captures unexpected fields so unsafe script/command keys can be rejected cleanly.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>
/// Package-authored manifest shipped at <c>ravia/ravia.plugin.json</c> (schema v1, <c>M9.0</c> <c>D5</c>).
/// </summary>
[JsonConverter(typeof(RaviaPluginManifestV1JsonConverter))]
public sealed class RaviaPluginManifestV1
{
    /// <summary>Supported schema version constant (<c>1</c>).</summary>
    public const int SupportedSchemaVersion = 1;

    /// <summary>Schema version (must equal <see cref="SupportedSchemaVersion"/>).</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = SupportedSchemaVersion;

    /// <summary>Canonical public NuGet package ID.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>Package semantic version matching the containing NuGet package.</summary>
    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    /// <summary>Plugin kind (<c>"native"</c> or <c>"portable"</c>).</summary>
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "native";

    /// <summary>Supported Ravia framework SemVer range (e.g., <c>"&gt;=0.1.0-alpha.6 &lt;1.0.0"</c>).</summary>
    [JsonPropertyName("raviaVersionRange")]
    public string? RaviaVersionRange { get; set; }

    /// <summary>Per-OS adapter specifications keyed by lowercase OS name (<c>windows</c>, <c>linux</c>, <c>macos</c>, <c>ios</c>, <c>android</c>, <c>web</c>).</summary>
    [JsonPropertyName("platforms")]
    public Dictionary<string, RaviaPluginPlatformSpecV1>? Platforms { get; set; }

    /// <summary>Captures unexpected fields so unsafe script/command/import keys can be rejected cleanly.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    /// <summary>Parses <see cref="Kind"/> into the frozen <see cref="RaviaPluginKind"/> enum.</summary>
    public bool TryParseKind(out RaviaPluginKind parsedKind)
    {
        if (string.Equals(Kind, "native", StringComparison.Ordinal))
        {
            parsedKind = RaviaPluginKind.Native;
            return true;
        }

        if (string.Equals(Kind, "portable", StringComparison.Ordinal))
        {
            parsedKind = RaviaPluginKind.Portable;
            return true;
        }

        parsedKind = default;
        return false;
    }
}

/// <summary>
/// Explicit alternative OS adapter override declared inside <c>ravia.plugins.json</c> (<c>M9.0</c> <c>D5</c>).
/// </summary>
public sealed class RaviaPluginAdapterOverrideV1
{
    /// <summary>Replacement adapter NuGet package ID.</summary>
    [JsonPropertyName("package")]
    public string Package { get; set; } = string.Empty;

    /// <summary>Exact replacement adapter version.</summary>
    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    /// <summary>Optional exact supported runtime identifiers verified for this override.</summary>
    [JsonPropertyName("rids")]
    public List<string>? Rids { get; set; }

    /// <summary>Optional expected <c>IRaviaPlugin</c> entry point override.</summary>
    [JsonPropertyName("entryPoint")]
    public string? EntryPoint { get; set; }
}

/// <summary>
/// Single application plugin entry in <c>ravia.plugins.json</c>, serialized as either a bare version string
/// (<c>"2.4.0"</c>) or a configuration object (<c>M9.0</c> <c>D5</c>).
/// </summary>
[JsonConverter(typeof(RaviaPluginSelectionV1JsonConverter))]
public sealed class RaviaPluginSelectionV1
{
    /// <summary>Exact requested public plugin version.</summary>
    public string Version { get; set; } = string.Empty;

    /// <summary>True when missing target adapters degrade to portable fallback instead of failing resolution.</summary>
    public bool Optional { get; set; }

    /// <summary>True when the application opts out of generated CNG <c>UsePlugin(...)</c> wiring for this plugin.</summary>
    public bool ManualRegistration { get; set; }

    /// <summary>Optional OS allowlist restricting adapter and permission installation to named targets.</summary>
    public List<string>? Platforms { get; set; }

    /// <summary>Optional explicit per-OS replacement adapters (e.g., community Linux adapter).</summary>
    public Dictionary<string, RaviaPluginAdapterOverrideV1>? Adapters { get; set; }

    /// <summary>
    /// True when this selection can be serialized compactly as a bare version string.
    /// An explicitly supplied <see cref="Platforms"/> list (even empty <c>[]</c>) is preserved as an object.
    /// </summary>
    [JsonIgnore]
    public bool IsBareVersion =>
        !Optional &&
        !ManualRegistration &&
        Platforms is null &&
        (Adapters is null || Adapters.Count == 0);
}

/// <summary>
/// Reflection-free, NativeAOT-safe <see cref="JsonConverter{T}"/> supporting both bare string and object
/// representations of <see cref="RaviaPluginSelectionV1"/> in <c>ravia.plugins.json</c> (<c>M9.0</c> <c>D5</c>).
/// </summary>
public sealed class RaviaPluginSelectionV1JsonConverter : JsonConverter<RaviaPluginSelectionV1>
{
    /// <inheritdoc />
    public override bool HandleNull => true;

    /// <inheritdoc />
    public override RaviaPluginSelectionV1 Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            throw new JsonException("Plugin selection entry cannot be null.");
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            return new RaviaPluginSelectionV1 { Version = reader.GetString() ?? string.Empty };
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("Plugin selection entry must be either a version string or a JSON object.");
        }

        var result = new RaviaPluginSelectionV1();
        int seenFields = 0;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return result;
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException("Expected property name in plugin selection object.");
            }

            string propName = reader.GetString() ?? string.Empty;
            if (!reader.Read())
            {
                throw new JsonException("Unexpected end of JSON while reading plugin selection.");
            }

            switch (propName)
            {
                case "version":
                    MarkUniqueField(ref seenFields, 1 << 0, propName, "plugin selection");
                    result.Version = reader.TokenType == JsonTokenType.String
                        ? reader.GetString() ?? string.Empty
                        : throw new JsonException("'version' must be a string.");
                    break;
                case "optional":
                    MarkUniqueField(ref seenFields, 1 << 1, propName, "plugin selection");
                    result.Optional = reader.TokenType is JsonTokenType.True or JsonTokenType.False
                        ? reader.GetBoolean()
                        : throw new JsonException("'optional' must be a boolean.");
                    break;
                case "manualRegistration":
                    MarkUniqueField(ref seenFields, 1 << 2, propName, "plugin selection");
                    result.ManualRegistration = reader.TokenType is JsonTokenType.True or JsonTokenType.False
                        ? reader.GetBoolean()
                        : throw new JsonException("'manualRegistration' must be a boolean.");
                    break;
                case "platforms":
                    MarkUniqueField(ref seenFields, 1 << 3, propName, "plugin selection");
                    result.Platforms = reader.TokenType == JsonTokenType.Null
                        ? null
                        : ReadStringList(ref reader, "platforms");
                    break;
                case "adapters":
                    MarkUniqueField(ref seenFields, 1 << 4, propName, "plugin selection");
                    result.Adapters = reader.TokenType == JsonTokenType.Null
                        ? null
                        : ReadAdaptersMap(ref reader);
                    break;
                default:
                    throw new JsonException($"Unsupported property '{propName}' in ravia.plugins.json entry.");
            }
        }

        throw new JsonException("Unterminated plugin selection object.");
    }

    /// <inheritdoc />
    public override void Write(
        Utf8JsonWriter writer,
        RaviaPluginSelectionV1 value,
        JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.IsBareVersion)
        {
            writer.WriteStringValue(value.Version);
            return;
        }

        writer.WriteStartObject();
        writer.WriteString("version", value.Version);
        if (value.Optional)
        {
            writer.WriteBoolean("optional", true);
        }

        if (value.ManualRegistration)
        {
            writer.WriteBoolean("manualRegistration", true);
        }

        if (value.Platforms is not null)
        {
            writer.WritePropertyName("platforms");
            writer.WriteStartArray();
            for (int i = 0; i < value.Platforms.Count; i++)
            {
                writer.WriteStringValue(value.Platforms[i]);
            }

            writer.WriteEndArray();
        }

        if (value.Adapters is { Count: > 0 })
        {
            writer.WritePropertyName("adapters");
            writer.WriteStartObject();
            foreach (KeyValuePair<string, RaviaPluginAdapterOverrideV1> kvp in value.Adapters)
            {
                if (kvp.Value is null)
                {
                    throw new JsonException($"Adapter override for '{kvp.Key}' cannot be null.");
                }

                writer.WritePropertyName(kvp.Key);
                writer.WriteStartObject();
                writer.WriteString("package", kvp.Value.Package);
                writer.WriteString("version", kvp.Value.Version);
                if (kvp.Value.Rids is not null)
                {
                    writer.WritePropertyName("rids");
                    writer.WriteStartArray();
                    for (int i = 0; i < kvp.Value.Rids.Count; i++)
                    {
                        writer.WriteStringValue(kvp.Value.Rids[i]);
                    }

                    writer.WriteEndArray();
                }

                if (!string.IsNullOrWhiteSpace(kvp.Value.EntryPoint))
                {
                    writer.WriteString("entryPoint", kvp.Value.EntryPoint);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    private static List<string> ReadStringList(ref Utf8JsonReader reader, string fieldName)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException($"'{fieldName}' must be a JSON string array.");
        }

        var list = new List<string>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                return list;
            }

            if (reader.TokenType != JsonTokenType.String)
            {
                throw new JsonException($"'{fieldName}' elements must be strings.");
            }

            list.Add(reader.GetString() ?? string.Empty);
        }

        throw new JsonException($"Unterminated array for '{fieldName}'.");
    }

    private static Dictionary<string, RaviaPluginAdapterOverrideV1> ReadAdaptersMap(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("'adapters' must be a JSON object.");
        }

        var map = new Dictionary<string, RaviaPluginAdapterOverrideV1>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return map;
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException("Expected OS key in 'adapters'.");
            }

            string osKey = reader.GetString() ?? string.Empty;
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException($"Adapter override '{osKey}' must be a JSON object.");
            }

            var ov = new RaviaPluginAdapterOverrideV1();
            int seenAdapterFields = 0;
            bool sawEndObject = false;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    sawEndObject = true;
                    break;
                }

                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    throw new JsonException($"Expected property name in adapter override '{osKey}'.");
                }

                string field = reader.GetString() ?? string.Empty;
                if (!reader.Read())
                {
                    throw new JsonException($"Unexpected end of JSON in adapter override '{osKey}'.");
                }

                if (field == "rids")
                {
                    MarkUniqueField(ref seenAdapterFields, 1 << 3, field, $"adapter override '{osKey}'");
                    ov.Rids = reader.TokenType == JsonTokenType.Null
                        ? null
                        : ReadStringList(ref reader, "rids");
                    continue;
                }

                if (field == "entryPoint" && reader.TokenType == JsonTokenType.Null)
                {
                    MarkUniqueField(ref seenAdapterFields, 1 << 2, field, $"adapter override '{osKey}'");
                    ov.EntryPoint = null;
                    continue;
                }

                if (reader.TokenType != JsonTokenType.String)
                {
                    throw new JsonException($"Property '{field}' in adapter override '{osKey}' must be a string.");
                }

                string val = reader.GetString() ?? string.Empty;
                switch (field)
                {
                    case "package":
                        MarkUniqueField(ref seenAdapterFields, 1 << 0, field, $"adapter override '{osKey}'");
                        ov.Package = val;
                        break;
                    case "version":
                        MarkUniqueField(ref seenAdapterFields, 1 << 1, field, $"adapter override '{osKey}'");
                        ov.Version = val;
                        break;
                    case "entryPoint":
                        MarkUniqueField(ref seenAdapterFields, 1 << 2, field, $"adapter override '{osKey}'");
                        ov.EntryPoint = val;
                        break;
                    default:
                        throw new JsonException($"Unsupported property '{field}' in adapter override '{osKey}'.");
                }
            }

            if (!sawEndObject)
            {
                throw new JsonException($"Unterminated adapter override object for '{osKey}'.");
            }

            if (!map.TryAdd(osKey, ov))
            {
                throw new JsonException($"Duplicate adapter override key '{osKey}' in 'adapters'.");
            }
        }

        throw new JsonException("Unterminated 'adapters' object.");
    }

    private static void MarkUniqueField(ref int seenMask, int bit, string fieldName, string containerName)
    {
        if ((seenMask & bit) != 0)
        {
            throw new JsonException($"Duplicate property '{fieldName}' in {containerName}.");
        }

        seenMask |= bit;
    }
}

/// <summary>
/// Reflection-free, NativeAOT-safe <see cref="JsonConverter{T}"/> for <see cref="RaviaPluginsAppConfigV1.Plugins"/>
/// rejecting exact and case-insensitive duplicate plugin keys before deserialization can overwrite them (<c>M9.0</c> <c>D5</c>).
/// </summary>
public sealed class RaviaPluginSelectionMapJsonConverter : JsonConverter<Dictionary<string, RaviaPluginSelectionV1>>
{
    private static readonly RaviaPluginSelectionV1JsonConverter s_selectionConverter = new();

    /// <inheritdoc />
    public override Dictionary<string, RaviaPluginSelectionV1>? Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("'plugins' must be a JSON object.");
        }

        var map = new Dictionary<string, RaviaPluginSelectionV1>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return map;
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException("Expected plugin package ID key in 'plugins'.");
            }

            string pluginId = reader.GetString() ?? string.Empty;
            if (!reader.Read())
            {
                throw new JsonException($"Unexpected end of JSON while reading plugin '{pluginId}'.");
            }

            RaviaPluginSelectionV1 selection = s_selectionConverter.Read(ref reader, typeof(RaviaPluginSelectionV1), options);
            if (!map.TryAdd(pluginId, selection))
            {
                throw new JsonException($"Duplicate plugin declaration '{pluginId}' in 'plugins'.");
            }
        }

        throw new JsonException("Unterminated 'plugins' object.");
    }

    /// <inheritdoc />
    public override void Write(
        Utf8JsonWriter writer,
        Dictionary<string, RaviaPluginSelectionV1> value,
        JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteStartObject();
        foreach (KeyValuePair<string, RaviaPluginSelectionV1> kvp in value)
        {
            writer.WritePropertyName(kvp.Key);
            s_selectionConverter.Write(writer, kvp.Value, options);
        }

        writer.WriteEndObject();
    }
}

/// <summary>
/// Reflection-free, NativeAOT-safe <see cref="JsonConverter{T}"/> for <see cref="RaviaPluginsAppConfigV1"/>
/// rejecting duplicate root-level JSON properties (such as repeated <c>"plugins"</c> blocks) while
/// preserving unrecognized root keys in <see cref="RaviaPluginsAppConfigV1.ExtensionData"/> (<c>M9.0</c> <c>D5</c>).
/// </summary>
public sealed class RaviaPluginsAppConfigV1JsonConverter : JsonConverter<RaviaPluginsAppConfigV1>
{
    private static readonly RaviaPluginSelectionMapJsonConverter s_pluginsMapConverter = new();

    /// <inheritdoc />
    public override RaviaPluginsAppConfigV1 Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException("ravia.plugins.json root must be a JSON object.");
        }

        Utf8JsonReader probe = reader;
        RaviaPluginJsonGuards.AssertNoDuplicateProperties(ref probe, "ravia.plugins.json");

        var result = new RaviaPluginsAppConfigV1 { Plugins = null! };
        var seenRootProps = new HashSet<string>(StringComparer.Ordinal);
        bool sawPlugins = false;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                if (!sawPlugins)
                {
                    result.Plugins = null!;
                }

                return result;
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException("Expected property name in ravia.plugins.json root object.");
            }

            string propName = reader.GetString() ?? string.Empty;
            if (!seenRootProps.Add(propName))
            {
                throw new JsonException($"Duplicate root property '{propName}' in ravia.plugins.json.");
            }

            if (!reader.Read())
            {
                throw new JsonException($"Unexpected end of JSON while reading root property '{propName}'.");
            }

            if (string.Equals(propName, "plugins", StringComparison.Ordinal))
            {
                sawPlugins = true;
                result.Plugins = s_pluginsMapConverter.Read(ref reader, typeof(Dictionary<string, RaviaPluginSelectionV1>), options)!;
            }
            else
            {
                result.ExtensionData ??= new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                using JsonDocument doc = JsonDocument.ParseValue(ref reader);
                result.ExtensionData[propName] = doc.RootElement.Clone();
            }
        }

        throw new JsonException("Unterminated ravia.plugins.json root object.");
    }

    /// <inheritdoc />
    public override void Write(
        Utf8JsonWriter writer,
        RaviaPluginsAppConfigV1 value,
        JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteStartObject();
        writer.WritePropertyName("plugins");
        if (value.Plugins is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            s_pluginsMapConverter.Write(writer, value.Plugins, options);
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
/// Workspace-root application plugin intent manifest (<c>ravia.plugins.json</c>, <c>M9.0</c> <c>D5</c>).
/// </summary>
[JsonConverter(typeof(RaviaPluginsAppConfigV1JsonConverter))]
public sealed class RaviaPluginsAppConfigV1
{
    /// <summary>Map of canonical public plugin IDs to version strings or detailed selections.</summary>
    [JsonPropertyName("plugins")]
    [JsonConverter(typeof(RaviaPluginSelectionMapJsonConverter))]
    public Dictionary<string, RaviaPluginSelectionV1> Plugins { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Captures unexpected root fields so forbidden script/credential metadata can be rejected.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>
/// Resolved per-RID adapter record inside <c>ravia.plugins.lock.json</c> (<c>M9.0</c> <c>D5</c>).
/// </summary>
public sealed class RaviaPluginLockAdapterV1
{
    /// <summary>Target OS name.</summary>
    [JsonPropertyName("os")]
    public string Os { get; set; } = string.Empty;

    /// <summary>Exact resolved runtime identifiers.</summary>
    [JsonPropertyName("rids")]
    public List<string> Rids { get; set; } = new();

    /// <summary>Adapter package ID.</summary>
    [JsonPropertyName("package")]
    public string Package { get; set; } = string.Empty;

    /// <summary>Exact adapter version.</summary>
    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    /// <summary>Resolved <c>IRaviaPlugin</c> entry point type.</summary>
    [JsonPropertyName("entryPoint")]
    public string EntryPoint { get; set; } = string.Empty;

    /// <summary>Scoped permissions contributed by this adapter.</summary>
    [JsonPropertyName("permissions")]
    public List<string> Permissions { get; set; } = new();

    /// <summary>True when selected via an explicit app <c>adapters</c> override.</summary>
    [JsonPropertyName("isOverride")]
    public bool IsOverride { get; set; }

    /// <summary>Captures unexpected adapter fields so forbidden local paths/timestamps/secrets are rejected.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>
/// Single resolved plugin record inside <c>ravia.plugins.lock.json</c> (<c>M9.0</c> <c>D5</c>).
/// </summary>
public sealed class RaviaPluginLockEntryV1
{
    /// <summary>Canonical public plugin ID.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>Exact resolved public plugin version.</summary>
    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    /// <summary>SHA-256 content hash of the public package metadata/archive.</summary>
    [JsonPropertyName("contentHash")]
    public string ContentHash { get; set; } = string.Empty;

    /// <summary>True when CNG static registration is disabled for this plugin.</summary>
    [JsonPropertyName("manualRegistration")]
    public bool ManualRegistration { get; set; }

    /// <summary>
    /// Optional sorted list of declared workspace plugin IDs that this plugin depends on via its public
    /// package <c>.nuspec</c> (used for deterministic Kahn topological registration ordering; omitted when empty).
    /// </summary>
    [JsonPropertyName("dependencies")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Dependencies { get; set; }

    /// <summary>Resolved target-specific adapters (portable metadata only for inactive targets).</summary>
    [JsonPropertyName("adapters")]
    public List<RaviaPluginLockAdapterV1> Adapters { get; set; } = new();

    /// <summary>Captures unexpected entry fields so forbidden local paths/timestamps/secrets are rejected.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>
/// Deterministic cross-machine plugin lock file (<c>ravia.plugins.lock.json</c>, schema v1, <c>M9.0</c> <c>D5</c>).
/// Must never record local cache paths, machine timestamps, or feed credentials.
/// </summary>
[JsonConverter(typeof(RaviaPluginsLockV1JsonConverter))]
public sealed class RaviaPluginsLockV1
{
    /// <summary>Schema version (<c>1</c>; defaults to <c>0</c> so omitted JSON fields are rejected by <see cref="RaviaPluginManifestValidator.ValidateLock"/>).</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; }

    /// <summary>Resolver implementation version (must be explicitly present in serialized lock files).</summary>
    [JsonPropertyName("resolverVersion")]
    public string ResolverVersion { get; set; } = string.Empty;

    /// <summary>Normalized SHA-256 digest of <c>ravia.plugins.json</c> and declared application targets.</summary>
    [JsonPropertyName("inputDigest")]
    public string InputDigest { get; set; } = string.Empty;

    /// <summary>Deterministic list of resolved plugins ordered canonically by ID (must be explicitly present in serialized lock files).</summary>
    [JsonPropertyName("plugins")]
    public List<RaviaPluginLockEntryV1>? Plugins { get; set; }

    /// <summary>Captures unexpected fields (such as forbidden machine timestamps or local paths).</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>
/// Source-generated <see cref="JsonSerializerContext"/> for <c>M9.0</c> <c>D5</c> plugin v1 schemas (zero reflection).
/// </summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNameCaseInsensitive = false)]
[JsonSerializable(typeof(RaviaPluginManifestV1))]
[JsonSerializable(typeof(Dictionary<string, RaviaPluginPlatformSpecV1>))]
[JsonSerializable(typeof(RaviaPluginsAppConfigV1))]
[JsonSerializable(typeof(RaviaPluginsLockV1))]
[JsonSerializable(typeof(List<RaviaPluginLockEntryV1>))]
public sealed partial class RaviaPluginSchemaJsonContext : JsonSerializerContext;
