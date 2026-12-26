using System.Text.Json.Serialization;

namespace Ravia.Cli.Plugins;

/// <summary>Single file mutation entry emitted by plugin CLI commands (<c>--json</c>).</summary>
public sealed record RaviaPluginEditEntry(
    string Path,
    string Kind,
    string Action);

/// <summary>Credential-redacted NuGet feed source metadata emitted in CLI JSON reports.</summary>
public sealed record RaviaPluginSourceReport(
    string Name,
    string Location,
    bool IsLocal);

/// <summary>Per-target resolution summary emitted in CLI JSON reports.</summary>
public sealed record RaviaPluginTargetReport(
    string PluginId,
    string Os,
    string Rid,
    string Status,
    string? AdapterPackage,
    string? AdapterVersion,
    string? EntryPoint,
    bool IsOverride,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<string> NativeAssetKinds,
    IReadOnlyList<string> RequiredCapabilities,
    IReadOnlyList<string> OptionalCapabilities,
    string? Note = null);

/// <summary>Structured <c>RAVPLG001</c>–<c>RAVPLG006</c> diagnostic entry in CLI JSON reports.</summary>
public sealed record RaviaPluginDiagnosticReport(
    string Code,
    string FieldPath,
    string Message);

/// <summary>Disambiguation candidate package emitted when a plugin ID is unknown or ambiguous (<c>RAVPLG001</c>).</summary>
public sealed record RaviaPluginCandidateReport(
    string Id,
    string Version,
    IReadOnlyList<string> Publishers,
    string SourceName,
    string SourceLocation);

/// <summary>Plugin summary entry emitted by <c>ravia plugin list --json</c>.</summary>
public sealed record RaviaPluginListItemReport(
    string Id,
    string Version,
    bool Optional,
    bool ManualRegistration,
    IReadOnlyList<string>? Platforms,
    IReadOnlyList<RaviaPluginTargetReport> Targets);

/// <summary>
/// Machine-readable report emitted by <c>ravia add &lt;PublicId&gt;</c> and
/// <c>ravia plugin check|restore|update|remove</c> when <c>--json</c> is specified.
/// </summary>
public sealed record RaviaPluginCommandReport(
    string SchemaVersion,
    string Command,
    bool Succeeded,
    int ExitCode,
    bool DryRun,
    bool Modified,
    string? WorkspaceRoot,
    string? InputDigest,
    bool CpmEnabled,
    IReadOnlyList<RaviaPluginSourceReport> Sources,
    IReadOnlyList<RaviaPluginEditEntry> Edits,
    IReadOnlyList<RaviaPluginTargetReport> Targets,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<string> NativeAssets,
    IReadOnlyList<RaviaPluginDiagnosticReport> Diagnostics,
    IReadOnlyList<RaviaPluginCandidateReport> Candidates,
    IReadOnlyList<string> Notes,
    string? Error = null);

/// <summary>Machine-readable report emitted by <c>ravia plugin list --json</c>.</summary>
public sealed record RaviaPluginListReport(
    string SchemaVersion,
    bool Succeeded,
    int ExitCode,
    string? WorkspaceRoot,
    bool CpmEnabled,
    IReadOnlyList<RaviaPluginListItemReport> Plugins,
    IReadOnlyList<RaviaPluginDiagnosticReport> Diagnostics,
    string? Error = null);

/// <summary>Machine-readable report emitted by <c>ravia plugin verify &lt;target&gt; --json</c>.</summary>
public sealed record RaviaPluginVerifyReport(
    string SchemaVersion,
    bool Succeeded,
    int ExitCode,
    string TargetPath,
    string? PluginId,
    string? Version,
    string? Kind,
    string? ContentHash,
    IReadOnlyList<RaviaPluginDiagnosticReport> Diagnostics,
    string? Error = null,
    IReadOnlyList<string>? Notes = null);

/// <summary>
/// Reflection-free, NativeAOT-safe source-generated JSON serialization context for all <c>M9c.1</c>
/// plugin CLI <c>--json</c> reports (camelCase, indented, omitting nulls).
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(RaviaPluginCommandReport))]
[JsonSerializable(typeof(RaviaPluginListReport))]
[JsonSerializable(typeof(RaviaPluginVerifyReport))]
public sealed partial class RaviaPluginCliJsonContext : JsonSerializerContext;
