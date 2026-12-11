using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

internal sealed record DesktopHostInfo(
    string OsDescription,
    string Architecture,
    bool IsSupportedHost);

internal sealed record DevicesListReport(
    DesktopHostInfo Desktop,
    bool IosAvailable,
    string? IosWarning,
    IReadOnlyList<IosSimulatorInfo> IosSimulators,
    bool AndroidAvailable,
    string? AndroidWarning,
    IReadOnlyList<AndroidDeviceInfo> AndroidDevices,
    bool PhysicalIosAvailable = false,
    string? PhysicalIosWarning = null,
    IReadOnlyList<PhysicalIosDeviceInfo>? PhysicalIosDevices = null);

internal sealed record SchemaBreakpointEntry(string Prefix, float MinWidthPoints);

internal sealed record SchemaWindowSizeClassEntry(string Name, float MinWidthPoints, float? MaxWidthPoints);

internal sealed record SchemaWindowHeightClassEntry(string Name, float MinHeightPoints, float? MaxHeightPoints);

internal sealed record SchemaTokenEntry(string Token, string Description);

internal sealed record SchemaSemanticColorEntry(string Token, string ThemeColorId);

internal sealed record SchemaCustomThemeColorEntry(
    string Token,
    ushort SlotIndex,
    bool IsBuiltInOverride,
    string LightHexRgba,
    string DarkHexRgba);

internal sealed record SchemaNamedColorEntry(string Token, string HexRgba);

internal sealed record SchemaShadowPresetEntry(string Token, float OffsetY, float Blur, float Spread);

internal sealed record SchemaPrimitiveEntry(
    string Name,
    string Summary,
    IReadOnlyList<string> Attributes);

internal sealed record SchemaParameterEntry(
    string Name,
    string Type,
    bool IsCascading);

internal sealed record SchemaComponentEntry(
    string Name,
    string Namespace,
    string Assembly,
    bool AcceptsClass,
    IReadOnlyList<SchemaParameterEntry> Parameters);

internal sealed class RaviaSchemaDocument
{
    public string SchemaVersion { get; init; } = "1.0";
    public IReadOnlyList<SchemaBreakpointEntry>? ResponsiveBreakpoints { get; init; }
    public IReadOnlyList<SchemaWindowSizeClassEntry>? WindowSizeClasses { get; init; }
    public IReadOnlyList<SchemaWindowHeightClassEntry>? WindowHeightClasses { get; init; }
    public IReadOnlyList<string>? StateVariants { get; init; }
    public IReadOnlyDictionary<string, float>? SpacingScale { get; init; }
    public IReadOnlyDictionary<string, float>? RadiusScale { get; init; }
    public IReadOnlyDictionary<string, float>? FontSizes { get; init; }
    public IReadOnlyDictionary<string, ushort>? FontWeights { get; init; }
    public IReadOnlyList<SchemaShadowPresetEntry>? ShadowPresets { get; init; }
    public IReadOnlyList<SchemaSemanticColorEntry>? SemanticColors { get; init; }
    public IReadOnlyList<SchemaNamedColorEntry>? NamedColors { get; init; }
    public IReadOnlyList<SchemaTokenEntry>? UtilityTokens { get; init; }
    public IReadOnlyList<SchemaPrimitiveEntry>? Primitives { get; init; }
    public IReadOnlyList<SchemaComponentEntry>? BuiltInComponents { get; init; }
    public IReadOnlyList<SchemaComponentEntry>? ProjectComponents { get; init; }
    public IReadOnlyList<SchemaCustomThemeColorEntry>? CustomThemeColors { get; init; }
}

internal sealed record AssetCheckFailure(
    string Target,
    string RelativePath,
    string Reason);

internal sealed record AssetsGenerateReport(
    string Mode,
    bool Success,
    string ProjectOrRootPath,
    string Layout,
    IReadOnlyList<string> Targets,
    string? IconSvgPath,
    string? SplashSvgPath,
    string IconBackgroundHex,
    string SplashBackgroundHex,
    IReadOnlyList<string> GeneratedFiles,
    IReadOnlyList<string> CheckedFiles,
    IReadOnlyList<AssetCheckFailure> Failures);

[ExcludeFromCodeCoverage]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true)]
[JsonSerializable(typeof(RaviaSchemaDocument))]
[JsonSerializable(typeof(DevicesListReport))]
[JsonSerializable(typeof(PhysicalIosDeviceInfo))]
[JsonSerializable(typeof(IReadOnlyList<PhysicalIosDeviceInfo>))]
[JsonSerializable(typeof(AssetsGenerateReport))]
[JsonSerializable(typeof(AssetCheckFailure))]
internal sealed partial class RaviaCliJsonContext : JsonSerializerContext;
