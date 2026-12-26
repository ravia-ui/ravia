using System.Text;
using Microsoft.Build.Framework;

namespace Ravia.App.Cng;

/// <summary>Single resolved plugin registration specification passed from MSBuild to CNG.</summary>
/// <param name="PluginId">Canonical plugin package identifier.</param>
/// <param name="EntryPoint">Fully-qualified <c>IRaviaPlugin</c> concrete class name.</param>
/// <param name="Package">Adapter NuGet package ID owning <paramref name="EntryPoint"/>.</param>
/// <param name="ManualRegistration">True when the app opted out of generated registration for this plugin.</param>
/// <param name="Dependencies">Optional inter-plugin dependency IDs for Kahn topological ordering.</param>
public sealed record RaviaPluginRegistrationSpec(
    string PluginId,
    string EntryPoint,
    string Package,
    bool ManualRegistration,
    IReadOnlyList<string> Dependencies);

/// <summary>
/// Deterministic topological sorter and static C# emitter for CNG-generated <c>RaviaPlugins.g.cs</c>
/// (zero reflection, NativeAOT-trim-safe, <c>RAVPLG003</c>/<c>RAVPLG006</c> validated).
/// </summary>
public static class RaviaPluginRegistrationGenerator
{
    /// <summary>Generated filename emitted inside <c>$(IntermediateOutputPath)ravia-cng/</c>.</summary>
    public const string GeneratedFileName = "RaviaPlugins.g.cs";

    /// <summary>
    /// Validates uniqueness and computes Kahn topological ordering over <paramref name="specs"/>
    /// (breaking ties canonically by ordinal <c>PluginId</c>). Emits <c>RAVPLG003</c> diagnostics on
    /// duplicate IDs, duplicate entry points, or dependency cycles.
    /// </summary>
    public static bool TryValidateAndOrder(
        IReadOnlyList<RaviaPluginRegistrationSpec> specs,
        out List<RaviaPluginRegistrationSpec> orderedAutoSpecs,
        out List<RaviaCngDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(specs);
        orderedAutoSpecs = new List<RaviaPluginRegistrationSpec>();
        diagnostics = new List<RaviaCngDiagnostic>();

        if (specs.Count == 0)
        {
            return true;
        }

        var byId = new Dictionary<string, RaviaPluginRegistrationSpec>(StringComparer.OrdinalIgnoreCase);
        var byEntryPoint = new Dictionary<string, string>(StringComparer.Ordinal);
        var canonicalIds = new List<string>(specs.Count);

        for (int i = 0; i < specs.Count; i++)
        {
            RaviaPluginRegistrationSpec spec = specs[i];
            if (string.IsNullOrWhiteSpace(spec.PluginId))
            {
                diagnostics.Add(new RaviaCngDiagnostic(
                    "RAVPLG002",
                    RaviaCngDiagnosticSeverity.Error,
                    $"RaviaPluginRegistration entry '{spec.EntryPoint}' is missing required PluginId metadata."));
                continue;
            }

            if (!RaviaPermissionCatalog.IsValidCSharpTypeName(spec.EntryPoint))
            {
                diagnostics.Add(new RaviaCngDiagnostic(
                    "RAVPLG006",
                    RaviaCngDiagnosticSeverity.Error,
                    $"Invalid IRaviaPlugin entryPoint '{spec.EntryPoint}' for plugin '{spec.PluginId}'. Specify a valid fully-qualified C# class name."));
                continue;
            }

            if (!byId.TryAdd(spec.PluginId, spec))
            {
                diagnostics.Add(new RaviaCngDiagnostic(
                    "RAVPLG003",
                    RaviaCngDiagnosticSeverity.Error,
                    $"Duplicate RaviaPluginRegistration entry for plugin '{spec.PluginId}'."));
                continue;
            }

            string normalizedEntryPoint = spec.EntryPoint.Trim();
            if (normalizedEntryPoint.StartsWith("global::", StringComparison.Ordinal))
            {
                normalizedEntryPoint = normalizedEntryPoint["global::".Length..];
            }

            if (!spec.ManualRegistration && !byEntryPoint.TryAdd(normalizedEntryPoint, spec.PluginId))
            {
                string existingOwner = byEntryPoint[normalizedEntryPoint];
                diagnostics.Add(new RaviaCngDiagnostic(
                    "RAVPLG003",
                    RaviaCngDiagnosticSeverity.Error,
                    $"Plugins '{existingOwner}' and '{spec.PluginId}' both declare entryPoint '{spec.EntryPoint}'."));
                continue;
            }

            canonicalIds.Add(spec.PluginId);
        }

        if (diagnostics.Count > 0)
        {
            return false;
        }

        canonicalIds.Sort(StringComparer.Ordinal);
        var inDegree = new Dictionary<string, int>(StringComparer.Ordinal);
        var dependents = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        for (int i = 0; i < canonicalIds.Count; i++)
        {
            inDegree[canonicalIds[i]] = 0;
            dependents[canonicalIds[i]] = new List<string>();
        }

        for (int i = 0; i < canonicalIds.Count; i++)
        {
            string id = canonicalIds[i];
            RaviaPluginRegistrationSpec spec = byId[id];
            if (spec.Dependencies.Count == 0)
            {
                continue;
            }

            var seenDeps = new HashSet<string>(StringComparer.Ordinal);
            for (int d = 0; d < spec.Dependencies.Count; d++)
            {
                string rawDep = spec.Dependencies[d];
                if (!byId.TryGetValue(rawDep, out RaviaPluginRegistrationSpec? depSpec))
                {
                    continue;
                }

                if (string.Equals(depSpec.PluginId, id, StringComparison.Ordinal))
                {
                    diagnostics.Add(new RaviaCngDiagnostic(
                        "RAVPLG003",
                        RaviaCngDiagnosticSeverity.Error,
                        $"Plugin dependency cycle detected: '{id}' depends on itself."));
                    return false;
                }

                if (seenDeps.Add(depSpec.PluginId))
                {
                    dependents[depSpec.PluginId].Add(id);
                    inDegree[id]++;
                }
            }
        }

        var ready = new SortedSet<string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, int> kvp in inDegree)
        {
            if (kvp.Value == 0)
            {
                ready.Add(kvp.Key);
            }
        }

        var orderedAll = new List<RaviaPluginRegistrationSpec>(canonicalIds.Count);
        while (ready.Count > 0)
        {
            string nextId = ready.Min!;
            _ = ready.Remove(nextId);
            orderedAll.Add(byId[nextId]);

            List<string> children = dependents[nextId];
            for (int i = 0; i < children.Count; i++)
            {
                string child = children[i];
                int nextDegree = inDegree[child] - 1;
                inDegree[child] = nextDegree;
                if (nextDegree == 0)
                {
                    ready.Add(child);
                }
            }
        }

        if (orderedAll.Count < canonicalIds.Count)
        {
            List<string> cycleNodes = inDegree
                .Where(static kvp => kvp.Value > 0)
                .Select(static kvp => kvp.Key)
                .OrderBy(static id => id, StringComparer.Ordinal)
                .ToList();
            diagnostics.Add(new RaviaCngDiagnostic(
                "RAVPLG003",
                RaviaCngDiagnosticSeverity.Error,
                $"Plugin dependency cycle detected involving: {string.Join(", ", cycleNodes)}."));
            return false;
        }

        for (int i = 0; i < orderedAll.Count; i++)
        {
            if (!orderedAll[i].ManualRegistration)
            {
                orderedAutoSpecs.Add(orderedAll[i]);
            }
        }

        return true;
    }

    /// <summary>Generates deterministic UTF-8 C# source for <c>RaviaPlugins.g.cs</c>.</summary>
    public static string GenerateSource(
        string? rootNamespace,
        string? assemblyId,
        IReadOnlyList<RaviaPluginRegistrationSpec> orderedAutoSpecs,
        bool emitModuleInitializer,
        IReadOnlyList<RaviaPluginRegistrationSpec>? manualSpecs = null)
    {
        ArgumentNullException.ThrowIfNull(orderedAutoSpecs);
        string ns = RaviaWebEntrypointGenerator.SanitizeNamespace(rootNamespace);
        string safeAsmId = RaviaEntrypointGenerator.EscapeCSharpString(
            string.IsNullOrWhiteSpace(assemblyId) ? ns : assemblyId.Trim());

        var sb = new StringBuilder(1024);
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.Append("namespace ").AppendLine(ns);
        sb.AppendLine("{");
        sb.AppendLine("    internal static class RaviaGeneratedPlugins");
        sb.AppendLine("    {");

        for (int i = 0; i < orderedAutoSpecs.Count; i++)
        {
            RaviaPluginRegistrationSpec spec = orderedAutoSpecs[i];
            if (spec.Dependencies.Count == 0)
            {
                sb.Append("        private static readonly string[] s_deps_")
                  .Append(i)
                  .AppendLine(" = global::System.Array.Empty<string>();");
            }
            else
            {
                sb.Append("        private static readonly string[] s_deps_")
                  .Append(i)
                  .Append(" = new string[] { ");
                for (int d = 0; d < spec.Dependencies.Count; d++)
                {
                    if (d > 0)
                    {
                        sb.Append(", ");
                    }

                    sb.Append('"')
                      .Append(RaviaEntrypointGenerator.EscapeCSharpString(spec.Dependencies[d]))
                      .Append('"');
                }

                sb.AppendLine(" };");
            }
        }

        if (orderedAutoSpecs.Count > 0)
        {
            sb.AppendLine();
        }

        sb.AppendLine("        internal static void Register(global::Ravia.RaviaAppBuilder builder)");
        sb.AppendLine("        {");
        sb.AppendLine("            global::System.ArgumentNullException.ThrowIfNull(builder);");
        if (manualSpecs is not null)
        {
            for (int i = 0; i < manualSpecs.Count; i++)
            {
                RaviaPluginRegistrationSpec manualSpec = manualSpecs[i];
                if (!manualSpec.ManualRegistration || string.IsNullOrWhiteSpace(manualSpec.PluginId))
                {
                    continue;
                }

                string normalizedEntry = manualSpec.EntryPoint.Trim();
                if (normalizedEntry.StartsWith("global::", StringComparison.Ordinal))
                {
                    normalizedEntry = normalizedEntry["global::".Length..];
                }

                if (string.IsNullOrWhiteSpace(normalizedEntry))
                {
                    continue;
                }

                sb.Append("            builder.RegisterManualPluginAlias(\"")
                  .Append(RaviaEntrypointGenerator.EscapeCSharpString(manualSpec.PluginId))
                  .Append("\", \"")
                  .Append(RaviaEntrypointGenerator.EscapeCSharpString(normalizedEntry))
                  .Append('"');
                for (int d = 0; d < manualSpec.Dependencies.Count; d++)
                {
                    sb.Append(", \"")
                      .Append(RaviaEntrypointGenerator.EscapeCSharpString(manualSpec.Dependencies[d]))
                      .Append('"');
                }

                sb.AppendLine(");");
            }
        }

        for (int i = 0; i < orderedAutoSpecs.Count; i++)
        {
            RaviaPluginRegistrationSpec spec = orderedAutoSpecs[i];
            string pluginIdLit = RaviaEntrypointGenerator.EscapeCSharpString(spec.PluginId);
            string trimmedEntry = spec.EntryPoint.Trim();
            string entryType = trimmedEntry.StartsWith("global::", StringComparison.Ordinal)
                ? trimmedEntry
                : "global::" + trimmedEntry;
            sb.Append("            builder.UseGeneratedPlugin(\"")
              .Append(pluginIdLit)
              .Append("\", new ")
              .Append(entryType)
              .Append("(), s_deps_")
              .Append(i)
              .AppendLine(");");
        }

        sb.AppendLine("        }");

        if (emitModuleInitializer)
        {
            sb.AppendLine();
            sb.AppendLine("        [global::System.Runtime.CompilerServices.ModuleInitializer]");
            sb.AppendLine("        internal static void Initialize()");
            sb.AppendLine("        {");
            sb.Append("            global::Ravia.RaviaGeneratedPluginRegistry.SetDefaultRegistrar(\"")
              .Append(safeAsmId)
              .AppendLine("\", Register);");
            sb.AppendLine("        }");
        }

        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }
}

/// <summary>
/// MSBuild task validating <c>@(RaviaPluginRegistration)</c> items against <c>@(ReferencePath)</c>
/// metadata (<c>RAVPLG003</c>/<c>RAVPLG006</c>) and synthesizing deterministic <c>RaviaPlugins.g.cs</c>
/// with stale-file pruning under <c>$(IntermediateOutputPath)ravia-cng/</c>.
/// </summary>
public sealed class GenerateRaviaPluginRegistrationTask : RaviaCngTaskBase
{
    private static readonly string[] s_managedFiles = [RaviaPluginRegistrationGenerator.GeneratedFileName];

    /// <summary>Output directory (<c>$(IntermediateOutputPath)ravia-cng</c>).</summary>
    [Required]
    public string OutputDirectory { get; set; } = string.Empty;

    /// <summary>Project <c>RootNamespace</c>.</summary>
    public string? RootNamespace { get; set; }

    /// <summary>Project <c>AssemblyName</c> used as the unique registrar identifier.</summary>
    public string? AssemblyName { get; set; }

    /// <summary>Resolved plugin registration items emitted by <c>ravia.plugins.generated.props</c>.</summary>
    public ITaskItem[]? PluginRegistrations { get; set; }

    /// <summary>Resolved compile-time <c>@(ReferencePath)</c> assemblies inspected via <see cref="RaviaPluginMetadataIndex"/>.</summary>
    public ITaskItem[]? ReferenceAssemblies { get; set; }

    /// <summary>When <c>true</c>, emits a head-only <c>[ModuleInitializer]</c> registering into <c>RaviaGeneratedPluginRegistry</c>.</summary>
    public bool EmitModuleInitializer { get; set; } = true;

    /// <summary>When <c>true</c> (default), validates each auto-registered entry point against <see cref="ReferenceAssemblies"/> (<c>RAVPLG006</c>).</summary>
    public bool ValidateMetadata { get; set; } = true;

    /// <summary>Output generated C# compile items (0 or 1 item).</summary>
    [Output]
    public ITaskItem[] GeneratedCompileItems { get; private set; } = [];

    /// <summary>Output generated file writes for incremental clean tracking.</summary>
    [Output]
    public ITaskItem[] GeneratedFileWrites { get; private set; } = [];

    /// <inheritdoc />
    public override bool Execute()
    {
        List<RaviaPluginRegistrationSpec> specs = ParseSpecs(PluginRegistrations);

        if (!RaviaPluginRegistrationGenerator.TryValidateAndOrder(
                specs,
                out List<RaviaPluginRegistrationSpec> orderedAutoSpecs,
                out List<RaviaCngDiagnostic> orderDiagnostics))
        {
            _ = LogDiagnostics(orderDiagnostics);
            return false;
        }

        if (orderedAutoSpecs.Count == 0)
        {
            CngFileWriter.PruneStaleFiles(OutputDirectory, s_managedFiles, Array.Empty<string>());
            GeneratedCompileItems = [];
            GeneratedFileWrites = [];
            return true;
        }

        if (ValidateMetadata)
        {
            using var metadataIndex = new RaviaPluginMetadataIndex();
            if (ReferenceAssemblies is not null)
            {
                for (int i = 0; i < ReferenceAssemblies.Length; i++)
                {
                    metadataIndex.TryAddAssemblyFile(ReferenceAssemblies[i].ItemSpec);
                }
            }

            bool allValid = true;
            for (int i = 0; i < orderedAutoSpecs.Count; i++)
            {
                RaviaPluginRegistrationSpec spec = orderedAutoSpecs[i];
                RaviaPluginMetadataCheckResult check = metadataIndex.VerifyEntryPoint(spec.Package, spec.EntryPoint);
                if (!check.IsValid)
                {
                    allValid = false;
                    LogError("RAVPLG006", $"Plugin '{spec.PluginId}': {check.ErrorMessage}");
                }
            }

            if (!allValid)
            {
                return false;
            }
        }

        string rawNs = string.IsNullOrWhiteSpace(RootNamespace)
            ? (string.IsNullOrWhiteSpace(AssemblyName) ? "RaviaApp" : AssemblyName.Trim())
            : RootNamespace.Trim();
        string asmId = string.IsNullOrWhiteSpace(AssemblyName) ? rawNs : AssemblyName.Trim();

        List<RaviaPluginRegistrationSpec> manualSpecs = specs
            .Where(static s => s.ManualRegistration)
            .OrderBy(static s => s.PluginId, StringComparer.Ordinal)
            .ToList();

        string source = RaviaPluginRegistrationGenerator.GenerateSource(
            rawNs,
            asmId,
            orderedAutoSpecs,
            EmitModuleInitializer,
            manualSpecs);

        string fullPath = Path.GetFullPath(Path.Combine(OutputDirectory, RaviaPluginRegistrationGenerator.GeneratedFileName));
        _ = CngFileWriter.WriteIfChanged(fullPath, source);

        GeneratedCompileItems = [CreateItem(fullPath, "Visible", "false")];
        GeneratedFileWrites = [CreateItem(fullPath)];
        return true;
    }

    private static List<RaviaPluginRegistrationSpec> ParseSpecs(ITaskItem[]? items)
    {
        var list = new List<RaviaPluginRegistrationSpec>();
        if (items is null || items.Length == 0)
        {
            return list;
        }

        for (int i = 0; i < items.Length; i++)
        {
            ITaskItem item = items[i];
            string entryPoint = item.ItemSpec?.Trim() ?? string.Empty;
            string pluginId = item.GetMetadata("PluginId")?.Trim() ?? string.Empty;
            string package = item.GetMetadata("Package")?.Trim() ?? string.Empty;
            bool manual = string.Equals(item.GetMetadata("ManualRegistration"), "true", StringComparison.OrdinalIgnoreCase);
            string rawDeps = item.GetMetadata("Dependencies") ?? string.Empty;
            string[] deps = string.IsNullOrWhiteSpace(rawDeps)
                ? Array.Empty<string>()
                : rawDeps.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            list.Add(new RaviaPluginRegistrationSpec(pluginId, entryPoint, package, manual, deps));
        }

        return list;
    }
}
