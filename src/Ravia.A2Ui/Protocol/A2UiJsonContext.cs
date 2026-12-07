using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ravia.A2Ui;

/// <summary>
/// NativeAOT-compatible DTO representing a wire protocol error payload.
/// </summary>
public sealed class A2UiErrorWireDto
{
    /// <summary>Canonical error code string.</summary>
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    /// <summary>Human-readable error message.</summary>
    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    /// <summary>Optional target surface identifier.</summary>
    [JsonPropertyName("surfaceId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SurfaceId { get; set; }

    /// <summary>Optional JSON pointer or component path.</summary>
    [JsonPropertyName("path")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Path { get; set; }
}

/// <summary>
/// NativeAOT-compatible DTO representing a standalone A2UI v1.0 error envelope.
/// </summary>
public sealed class A2UiErrorEnvelopeDto
{
    /// <summary>Protocol version (<c>"1.0"</c>).</summary>
    [JsonPropertyName("version")]
    public string Version { get; set; } = A2UiConstants.ProtocolVersion;

    /// <summary>Error payload.</summary>
    [JsonPropertyName("error")]
    public A2UiErrorWireDto Error { get; set; } = new();
}

/// <summary>
/// NativeAOT <see cref="JsonSerializerContext"/> providing zero-reflection metadata for A2UI v1.0 DTOs.
/// </summary>
[ExcludeFromCodeCoverage]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(A2UiErrorWireDto))]
[JsonSerializable(typeof(A2UiErrorEnvelopeDto))]
public sealed partial class A2UiJsonContext : JsonSerializerContext;

/// <summary>
/// Zero-reflection, NativeAOT-safe serializer emitting canonical A2UI v1.0 <c>renderer_to_agent</c> JSON envelopes.
/// </summary>
public static class A2UiProtocolSerializer
{
    /// <summary>Writes <paramref name="message"/> as a canonical A2UI v1.0 JSON object into <paramref name="writer"/>.</summary>
    public static void WriteMessage(Utf8JsonWriter writer, in A2UiClientMessage message, A2UiDataModel? dataModel = null)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.WriteStartObject();
        writer.WriteString("version", A2UiConstants.ProtocolVersion);

        switch (message.Kind)
        {
            case A2UiClientMessageKind.Action:
                writer.WritePropertyName(A2UiConstants.ActionKey);
                writer.WriteStartObject();
                writer.WriteString("name", message.Name ?? string.Empty);
                writer.WriteString("surfaceId", message.SurfaceId ?? string.Empty);
                writer.WriteString("sourceComponentId", message.SourceComponentId ?? string.Empty);
                writer.WriteString("timestamp", message.Timestamp ?? DateTimeOffset.UtcNow.ToString("O"));
                if (!string.IsNullOrEmpty(message.UserMessage))
                {
                    writer.WriteString("userMessage", message.UserMessage);
                }

                writer.WritePropertyName("context");
                WritePropertyObject(writer, message.Payload, dataModel);
                writer.WriteEndObject();

                if (message.DataModelSnapshotUtf8 is { Length: > 0 } snapshot)
                {
                    writer.WritePropertyName("metadata");
                    writer.WriteStartObject();
                    writer.WritePropertyName("dataModel");
                    writer.WriteRawValue(snapshot, skipInputValidation: true);
                    writer.WriteEndObject();
                }

                break;

            case A2UiClientMessageKind.CallAgentFunction:
                writer.WritePropertyName(A2UiConstants.CallAgentFunctionKey);
                writer.WriteStartObject();
                writer.WriteString("surfaceId", message.SurfaceId ?? string.Empty);
                writer.WriteString("functionCallId", message.FunctionCallId ?? string.Empty);
                writer.WritePropertyName("call");
                writer.WriteStartObject();
                writer.WriteString("@call", message.Name ?? string.Empty);
                if (!string.IsNullOrEmpty(message.CatalogId))
                {
                    writer.WriteString("catalogId", message.CatalogId);
                }

                writer.WritePropertyName("args");
                WritePropertyObject(writer, message.Payload, dataModel);
                writer.WriteEndObject();
                writer.WriteEndObject();
                break;

            case A2UiClientMessageKind.RendererFunctionResponse:
                writer.WritePropertyName(A2UiConstants.RendererFunctionResponseKey);
                writer.WriteStartObject();
                writer.WriteString("functionCallId", message.FunctionCallId ?? string.Empty);
                if (message.HasError)
                {
                    writer.WritePropertyName("error");
                    WriteErrorObject(writer, in message.Error);
                }
                else
                {
                    writer.WritePropertyName("value");
                    WriteScalarOrContainer(writer, in message.ReturnValue, dataModel);
                }

                writer.WriteEndObject();
                break;

            case A2UiClientMessageKind.Error:
                writer.WritePropertyName(A2UiConstants.ErrorKey);
                WriteErrorObject(writer, in message.Error);
                break;
        }

        writer.WriteEndObject();
    }

    /// <summary>Serializes <paramref name="message"/> to UTF-8 JSON bytes with zero reflection.</summary>
    public static byte[] SerializeToUtf8Bytes(in A2UiClientMessage message, A2UiDataModel? dataModel = null)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteMessage(writer, in message, dataModel);
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Serializes <paramref name="message"/> to a UTF-16 JSON string with zero reflection.</summary>
    public static string SerializeToString(in A2UiClientMessage message, A2UiDataModel? dataModel = null) =>
        Encoding.UTF8.GetString(SerializeToUtf8Bytes(in message, dataModel));

    /// <summary>Serializes <paramref name="dataModel"/> to UTF-8 JSON bytes for <c>sendDataModel</c> snapshots.</summary>
    public static byte[] SerializeDataModelUtf8(A2UiDataModel dataModel)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            dataModel.WriteTo(writer);
        }

        return buffer.WrittenSpan.ToArray();
    }

    private static void WriteErrorObject(Utf8JsonWriter writer, in A2UiProtocolError error)
    {
        writer.WriteStartObject();
        writer.WriteString("code", error.WireCode);
        writer.WriteString("message", error.Message);
        if (!string.IsNullOrEmpty(error.SurfaceId))
        {
            writer.WriteString("surfaceId", error.SurfaceId);
        }

        if (!string.IsNullOrEmpty(error.Path))
        {
            writer.WriteString("path", error.Path);
        }

        writer.WriteEndObject();
    }

    private static void WritePropertyObject(Utf8JsonWriter writer, A2UiResolvedProperty[]? properties, A2UiDataModel? dataModel)
    {
        writer.WriteStartObject();
        if (properties is not null)
        {
            for (int i = 0; i < properties.Length; i++)
            {
                writer.WritePropertyName(properties[i].Name);
                A2UiValue pv = properties[i].Value;
                WriteScalarOrContainer(writer, in pv, dataModel);
            }
        }

        writer.WriteEndObject();
    }

    private static void WriteScalarOrContainer(Utf8JsonWriter writer, in A2UiValue value, A2UiDataModel? dataModel)
    {
        if (dataModel is not null)
        {
            dataModel.WriteValue(writer, in value);
            return;
        }

        switch (value.Kind)
        {
            case A2UiValueKind.Boolean:
                writer.WriteBooleanValue(value.BoolValue);
                break;
            case A2UiValueKind.Number:
                if (double.IsFinite(value.NumberValue))
                {
                    writer.WriteNumberValue(value.NumberValue);
                }
                else
                {
                    writer.WriteNullValue();
                }

                break;
            case A2UiValueKind.String:
                writer.WriteStringValue(value.AsUtf8Span());
                break;
            default:
                writer.WriteNullValue();
                break;
        }
    }
}
