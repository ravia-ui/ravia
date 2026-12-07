using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Ravia.A2Ui;

/// <summary>
/// Zero-reflection NativeAOT JSON Schema catalog manifest generator for advertising Ravia UI's
/// Basic Catalog and custom <c>[A2UiCatalogComponent]</c> catalogs to AI agents.
/// </summary>
public static class A2UiCatalogManifestWriter
{
    /// <summary>Writes the A2UI v1.0 JSON Schema catalog manifest for <paramref name="catalogId"/> into <paramref name="writer"/>.</summary>
    public static void WriteCatalogManifest(Utf8JsonWriter writer, A2UiCatalogRegistry registry, string catalogId)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentException.ThrowIfNullOrWhiteSpace(catalogId);

        registry.TryGetCatalogDescriptor(catalogId, out A2UiCatalogDescriptor desc);
        IReadOnlyList<IA2UiComponentBinder> components = registry.GetComponentsForCatalog(catalogId);

        writer.WriteStartObject();
        writer.WriteString("$schema", "https://json-schema.org/draft/2020-12/schema");
        writer.WriteString("version", A2UiConstants.ProtocolVersion);
        writer.WriteString("catalogId", catalogId);
        if (!string.IsNullOrEmpty(desc.Title))
        {
            writer.WriteString("title", desc.Title);
        }

        if (!string.IsNullOrEmpty(desc.Description))
        {
            writer.WriteString("description", desc.Description);
        }

        writer.WritePropertyName("components");
        writer.WriteStartObject();
        for (int i = 0; i < components.Count; i++)
        {
            IA2UiComponentBinder binder = components[i];
            writer.WritePropertyName(binder.ComponentType);
            binder.WriteJsonSchema(writer);
        }

        writer.WriteEndObject();

        writer.WritePropertyName("functions");
        writer.WriteStartObject();
        IReadOnlyList<IA2UiFunction> functions = registry.Functions.All;
        for (int i = 0; i < functions.Count; i++)
        {
            A2UiFunctionMetadata meta = functions[i].Metadata;
            if (!string.Equals(meta.CatalogId, catalogId, StringComparison.Ordinal))
            {
                continue;
            }

            writer.WritePropertyName(meta.Name);
            writer.WriteStartObject();
            writer.WriteString("allowedCallers", meta.AllowedCallers switch
            {
                A2UiAllowedCallers.RendererOnly => "rendererOnly",
                A2UiAllowedCallers.AgentOnly => "agentOnly",
                _ => "rendererOrAgent",
            });
            writer.WriteBoolean("requiresUserActivation", meta.RequiresUserActivation);
            if (!string.IsNullOrEmpty(meta.Description))
            {
                writer.WriteString("description", meta.Description);
            }

            if (!string.IsNullOrEmpty(meta.ReturnType))
            {
                writer.WriteString("returnType", meta.ReturnType);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    /// <summary>Serializes the JSON Schema catalog manifest for <paramref name="catalogId"/> to UTF-8 bytes.</summary>
    public static byte[] WriteCatalogManifestUtf8(A2UiCatalogRegistry registry, string catalogId, bool indented = false)
    {
        var buffer = new ArrayBufferWriter<byte>(1024);
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = indented }))
        {
            WriteCatalogManifest(writer, registry, catalogId);
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Serializes the JSON Schema catalog manifest for <paramref name="catalogId"/> to a JSON string.</summary>
    public static string WriteCatalogManifestJson(A2UiCatalogRegistry registry, string catalogId, bool indented = false) =>
        Encoding.UTF8.GetString(WriteCatalogManifestUtf8(registry, catalogId, indented));
}
