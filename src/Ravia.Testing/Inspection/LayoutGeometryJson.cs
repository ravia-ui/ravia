using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ravia.Gpu;

namespace Ravia.Testing;

/// <summary>
/// NativeAOT source-generated JSON serialization context for <c>Ravia.Testing</c> Layout Geometry JSON
/// dumps, shared <see cref="IRaviaDriver"/> wire DTOs, and <c>M14</c> parity/benchmark reports
/// (zero runtime reflection, zero <c>IL2026</c>/<c>IL3050</c>).
/// </summary>
[ExcludeFromCodeCoverage]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true,
    Converters = [typeof(JsonStringEnumConverter<ElementKind>), typeof(JsonStringEnumConverter<AccessibilityRole>), typeof(JsonStringEnumConverter<InputModality>), typeof(JsonStringEnumConverter<OverflowMode>), typeof(JsonStringEnumConverter<UiTargetKind>), typeof(JsonStringEnumConverter<TextMatchMode>), typeof(JsonStringEnumConverter<ScrollSearchDirection>), typeof(JsonStringEnumConverter<RaviaThemeMode>), typeof(JsonStringEnumConverter<VisualLintRule>), typeof(JsonStringEnumConverter<M14BenchmarkWorkloadKind>), typeof(JsonStringEnumConverter<RaviaRendererMode>), typeof(JsonStringEnumConverter<RaviaRendererBackendKind>), typeof(JsonStringEnumConverter<RaviaRendererFailureStage>), typeof(JsonStringEnumConverter<RaviaStatus>)])]
[JsonSerializable(typeof(UiTreeSnapshot))]
[JsonSerializable(typeof(UiTreeNode))]
[JsonSerializable(typeof(UiElementRef))]
[JsonSerializable(typeof(UiTarget))]
[JsonSerializable(typeof(UiRect))]
[JsonSerializable(typeof(UiPoint))]
[JsonSerializable(typeof(FrameMetricsSnapshot))]
[JsonSerializable(typeof(RuntimeErrorRecord))]
[JsonSerializable(typeof(SettleResult))]
[JsonSerializable(typeof(VisualLintReport))]
[JsonSerializable(typeof(VisualLintViolation))]
[JsonSerializable(typeof(PreviewRunManifest))]
[JsonSerializable(typeof(PreviewArtifactEntry))]
[JsonSerializable(typeof(PreviewErrorEntry))]
[JsonSerializable(typeof(M14BenchmarkReport))]
[JsonSerializable(typeof(M14BenchmarkEntry))]
[JsonSerializable(typeof(M14BenchmarkResolution))]
[JsonSerializable(typeof(PixelParitySummaryJson))]
[JsonSerializable(typeof(FlatFillRegionResult))]
[JsonSerializable(typeof(ParityExclusionRegion))]
[JsonSerializable(typeof(LayoutParityReport))]
[JsonSerializable(typeof(LayoutNodeDrift))]
public sealed partial class RaviaTestingJsonContext : JsonSerializerContext;

[ExcludeFromCodeCoverage]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false,
    Converters = [typeof(JsonStringEnumConverter<ElementKind>), typeof(JsonStringEnumConverter<AccessibilityRole>), typeof(JsonStringEnumConverter<InputModality>), typeof(JsonStringEnumConverter<OverflowMode>), typeof(JsonStringEnumConverter<UiTargetKind>), typeof(JsonStringEnumConverter<TextMatchMode>), typeof(JsonStringEnumConverter<ScrollSearchDirection>), typeof(JsonStringEnumConverter<RaviaThemeMode>), typeof(JsonStringEnumConverter<VisualLintRule>), typeof(JsonStringEnumConverter<M14BenchmarkWorkloadKind>), typeof(JsonStringEnumConverter<RaviaRendererMode>), typeof(JsonStringEnumConverter<RaviaRendererBackendKind>), typeof(JsonStringEnumConverter<RaviaRendererFailureStage>), typeof(JsonStringEnumConverter<RaviaStatus>)])]
[JsonSerializable(typeof(UiTreeSnapshot))]
[JsonSerializable(typeof(M14BenchmarkReport))]
[JsonSerializable(typeof(M14BenchmarkEntry))]
[JsonSerializable(typeof(M14BenchmarkResolution))]
[JsonSerializable(typeof(PixelParitySummaryJson))]
[JsonSerializable(typeof(FlatFillRegionResult))]
[JsonSerializable(typeof(ParityExclusionRegion))]
[JsonSerializable(typeof(LayoutParityReport))]
[JsonSerializable(typeof(LayoutNodeDrift))]
internal sealed partial class RaviaTestingCompactJsonContext : JsonSerializerContext;

/// <summary>
/// NativeAOT-safe serializer and artifact bundle writer for Ravia Layout Geometry JSON dumps.
/// </summary>
public static class LayoutGeometryJson
{
    /// <summary>Serializes <paramref name="snapshot"/> to deterministic Layout Geometry JSON without reflection.</summary>
    public static string Serialize(UiTreeSnapshot snapshot, bool indented = true)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return indented
            ? JsonSerializer.Serialize(snapshot, RaviaTestingJsonContext.Default.UiTreeSnapshot)
            : JsonSerializer.Serialize(snapshot, RaviaTestingCompactJsonContext.Default.UiTreeSnapshot);
    }

    /// <summary>Deserializes a <see cref="UiTreeSnapshot"/> from Layout Geometry JSON without reflection.</summary>
    public static UiTreeSnapshot Deserialize(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        return JsonSerializer.Deserialize(json, RaviaTestingJsonContext.Default.UiTreeSnapshot)
            ?? throw new JsonException("Deserialized UiTreeSnapshot was null.");
    }

    /// <summary>Writes <paramref name="snapshot"/> to <paramref name="path"/> (creating parent directories if needed).</summary>
    public static void SaveToFile(UiTreeSnapshot snapshot, string path, bool indented = true)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(path, Serialize(snapshot, indented));
    }

    /// <summary>
    /// Writes a paired screenshot PNG (<c>&lt;name&gt;.png</c>) and Layout Geometry JSON (<c>&lt;name&gt;.layout.json</c>)
    /// into <paramref name="directory"/> for human and AI visual inspection.
    /// </summary>
    public static (string PngPath, string LayoutJsonPath) SaveArtifactBundle(
        string directory,
        string name,
        RgbaImage screenshot,
        UiTreeSnapshot tree,
        bool indented = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(screenshot);
        ArgumentNullException.ThrowIfNull(tree);

        Directory.CreateDirectory(directory);
        string pngPath = Path.Combine(directory, name + ".png");
        string jsonPath = Path.Combine(directory, name + ".layout.json");
        screenshot.SavePng(pngPath);
        SaveToFile(tree, jsonPath, indented);
        return (pngPath, jsonPath);
    }
}
