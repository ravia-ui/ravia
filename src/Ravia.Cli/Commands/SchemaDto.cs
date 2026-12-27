using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ravia.Diagnostics;
using Ravia.Testing.Devices;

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

internal sealed record SchemaStylePropertyEntry(
    string CanonicalName,
    string? Alias,
    string Family,
    string ValueKind,
    string LegalTargets,
    string ResetKind,
    string Capability,
    string Impact,
    string WebCssProperty);

internal sealed record SchemaCustomThemeTokenEntry(
    string Kind,
    string TokenName,
    string CssName,
    float ValuePx);

internal sealed record SchemaDesignSystemEntry(
    string Name,
    string NormalizedName,
    string RelativePath,
    IReadOnlyList<string> PublicClasses,
    IReadOnlyList<string> DeclaredScopes,
    IReadOnlyList<string> DeclaredVariants,
    IReadOnlyList<SchemaCustomThemeTokenEntry> ResolvedTokens);

internal sealed record StylesInitFileEntry(string Path, string Action);

internal sealed record StylesInitReport(
    string SchemaVersion,
    string ProjectPath,
    IReadOnlyList<string> Systems,
    bool DryRun,
    bool Modified,
    IReadOnlyList<StylesInitFileEntry> Files,
    IReadOnlyList<string> Notes);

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
    public IReadOnlyList<SchemaStylePropertyEntry>? StyleProperties { get; init; }
    public IReadOnlyList<SchemaCustomThemeTokenEntry>? CustomThemeTokens { get; init; }
    public IReadOnlyList<SchemaDesignSystemEntry>? DesignSystems { get; init; }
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

internal sealed class DoctorCheckStatusJsonConverter()
    : JsonStringEnumConverter<DoctorCheckStatus>(JsonNamingPolicy.CamelCase);

internal sealed record DoctorCheckResult(
    string Id,
    string Category,
    string Name,
    DoctorCheckStatus Status,
    bool Required,
    string Summary,
    string? Detail = null,
    string? FixCommand = null);

internal sealed record DoctorReport(
    string SchemaVersion,
    string HostOs,
    string HostArchitecture,
    string Target,
    bool Strict,
    DoctorCheckStatus OverallStatus,
    int ExitCode,
    IReadOnlyList<DoctorCheckResult> Checks,
    string? NativeMode = null);

internal sealed record PackageMacOsReport(
    string SchemaVersion,
    string AppName,
    string BundleIdentifier,
    string Executable,
    string ShortVersion,
    string BuildVersion,
    string Rid,
    string Configuration,
    string AppBundlePath,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? DmgPath,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? PkgPath,
    bool IconBundled,
    bool Signed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? SigningIdentity,
    bool HardenedRuntime,
    bool Verified,
    bool Notarized,
    bool Stapled,
    IReadOnlyList<string> BundledFrameworks,
    IReadOnlyList<string> BundledDylibs,
    IReadOnlyList<string> Warnings,
    int ExitCode);

[ExcludeFromCodeCoverage]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true,
    Converters = [
        typeof(JsonStringEnumConverter<OsDialogPlatform>),
        typeof(JsonStringEnumConverter<OsDialogAction>)
    ])]
[JsonSerializable(typeof(RaviaSchemaDocument))]
[JsonSerializable(typeof(SchemaStylePropertyEntry))]
[JsonSerializable(typeof(SchemaCustomThemeTokenEntry))]
[JsonSerializable(typeof(SchemaDesignSystemEntry))]
[JsonSerializable(typeof(StylesInitReport))]
[JsonSerializable(typeof(StylesInitFileEntry))]
[JsonSerializable(typeof(DevicesListReport))]
[JsonSerializable(typeof(PhysicalIosDeviceInfo))]
[JsonSerializable(typeof(IReadOnlyList<PhysicalIosDeviceInfo>))]
[JsonSerializable(typeof(AssetsGenerateReport))]
[JsonSerializable(typeof(AssetCheckFailure))]
[JsonSerializable(typeof(DoctorReport))]
[JsonSerializable(typeof(DoctorCheckResult))]
[JsonSerializable(typeof(DoctorCheckStatus))]
[JsonSerializable(typeof(PackageMacOsReport))]
[JsonSerializable(typeof(PackageIosReport))]
[JsonSerializable(typeof(PackageAndroidReport))]
[JsonSerializable(typeof(PackageWebReport))]
[JsonSerializable(typeof(PackageWebAssetEntry))]
[JsonSerializable(typeof(AddCommandReport))]
[JsonSerializable(typeof(AddFileEditEntry))]
[JsonSerializable(typeof(AddCatalogReport))]
[JsonSerializable(typeof(AddCatalogEntryDto))]
[JsonSerializable(typeof(RoutesCommandReport))]
[JsonSerializable(typeof(DiscoveredPageRoute))]
[JsonSerializable(typeof(WellKnownEmittedFile))]
[JsonSerializable(typeof(AppleAppSiteAssociationDocument))]
[JsonSerializable(typeof(AasaAppLinks))]
[JsonSerializable(typeof(AasaDetail))]
[JsonSerializable(typeof(AasaComponent))]
[JsonSerializable(typeof(AndroidAssetLinkStatement))]
[JsonSerializable(typeof(AndroidAssetLinkTarget))]
[JsonSerializable(typeof(IReadOnlyList<AndroidAssetLinkStatement>))]
[JsonSerializable(typeof(PluginCodegenReport))]
[JsonSerializable(typeof(PluginCodegenFileEntry))]
[JsonSerializable(typeof(PluginCodegenDiagnosticEntry))]
[JsonSerializable(typeof(RunPlannedCommand))]
[JsonSerializable(typeof(IReadOnlyList<RunPlannedCommand>))]
[JsonSerializable(typeof(RunExecutionPlanReport))]
[JsonSerializable(typeof(AnalyzeSizeReport))]
[JsonSerializable(typeof(AnalyzeSizeSectionEntry))]
[JsonSerializable(typeof(AnalyzeSizeSymbolEntry))]
[JsonSerializable(typeof(AnalyzeSizeBucketSummary))]
[JsonSerializable(typeof(AnalyzeSizeAssetEntry))]
[JsonSerializable(typeof(AnalyzeSizeMstatSummary))]
[JsonSerializable(typeof(AnalyzeWebSizeReport))]
[JsonSerializable(typeof(AnalyzeWebSizeCategorySummary))]
[JsonSerializable(typeof(AnalyzeWebSizeAssetEntry))]
[JsonSerializable(typeof(OsDialogResult))]
internal sealed partial class RaviaCliJsonContext : JsonSerializerContext;
