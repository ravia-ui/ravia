using System.Text.Json.Serialization;

namespace Ravia.Samples.M8c2a;

/// <summary>Native → page typed JSON RPC command sent to the embedded WebLab chart widget.</summary>
/// <param name="Action">Command verb (e.g. <c>"highlight"</c>).</param>
/// <param name="Index">Zero-based chart bar index to highlight.</param>
internal sealed record ChartCommand(
    [property: JsonPropertyName("action")] string Action,
    [property: JsonPropertyName("index")] int Index);

/// <summary>Page → native typed JSON RPC event posted by the embedded WebLab chart widget.</summary>
/// <param name="Index">Selected bar index.</param>
/// <param name="Value">Sample value at <paramref name="Index"/>.</param>
/// <param name="Source">Interaction source (<c>"click"</c> or <c>"button"</c>).</param>
internal sealed record ChartSelectionEvent(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("value")] int Value,
    [property: JsonPropertyName("source")] string Source);

/// <summary>Source-generated zero-reflection NativeAOT JSON serialization context for M8c2a WebLab.</summary>
[JsonSerializable(typeof(ChartCommand))]
[JsonSerializable(typeof(ChartSelectionEvent))]
internal sealed partial class WebLabJsonContext : JsonSerializerContext;
