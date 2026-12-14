using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ravia.Compiler.Diagnostics;
using Ravia.Compiler.NativeModules;

namespace Ravia.Cli.Commands;

/// <summary>Single <c>RAV070</c>–<c>RAV076</c> diagnostic surfaced by <c>ravia plugin codegen</c>.</summary>
internal sealed record PluginCodegenDiagnosticEntry(
    string Id,
    string FilePath,
    int Line,
    int Column,
    string Message);

/// <summary>Single generated or checked stub file entry emitted by <c>ravia plugin codegen --json</c>.</summary>
internal sealed record PluginCodegenFileEntry(
    string ModuleName,
    string RelativePath,
    string OutputPath,
    bool OverwriteExisting,
    string ExpectedSha256,
    string Status);

/// <summary>Machine-readable output emitted by <c>ravia plugin codegen --json</c>.</summary>
internal sealed record PluginCodegenReport(
    string SchemaVersion,
    string RootPath,
    bool CheckOnly,
    bool DryRun,
    IReadOnlyList<string> Modules,
    IReadOnlyList<PluginCodegenFileEntry> Files,
    IReadOnlyList<PluginCodegenDiagnosticEntry> Diagnostics,
    IReadOnlyList<string> Errors,
    int DriftCount,
    int ExitCode);

/// <summary>
/// Per-project Roslyn <c>CSharpCompilation</c> driver for <c>ravia plugin codegen</c>: invokes
/// <see cref="NativeModuleDiscovery.DiscoverOutcomes"/> and <see cref="NativeModuleStubEmitter.EmitAll"/>,
/// maps <c>apple/</c> and <c>android/</c> outputs into workspace <c>native/</c> directories with boundary
/// confinement, surfaces <c>RAV070</c>–<c>RAV076</c> errors, and enforces the <c>--check</c> policy
/// (SHA-256 on <c>OverwriteExisting == true</c>, existence-only on <c>OverwriteExisting == false</c>).
/// </summary>
internal static class PluginCodegenRunner
{
    private static readonly CSharpParseOptions ParseOptions =
        CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    private static readonly Lazy<ImmutableArray<MetadataReference>> DefaultReferences = new(LoadDefaultMetadataReferences);

    public static PluginCodegenReport Execute(
        string? projectArg,
        string baseDir,
        string? outputRootOverride,
        bool checkOnly,
        bool dryRun,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (!TryDiscoverProjects(projectArg, baseDir, out string rootBoundary, out List<string> csprojPaths, out string? discoverError))
        {
            return new PluginCodegenReport(
                SchemaVersion: "1.0",
                RootPath: projectArg ?? baseDir,
                CheckOnly: checkOnly,
                DryRun: dryRun,
                Modules: Array.Empty<string>(),
                Files: Array.Empty<PluginCodegenFileEntry>(),
                Diagnostics: Array.Empty<PluginCodegenDiagnosticEntry>(),
                Errors: [discoverError ?? "Failed to locate plugin projects."],
                DriftCount: 0,
                ExitCode: 2);
        }

        var modules = new List<string>();
        var fileEntries = new List<PluginCodegenFileEntry>();
        var diagnostics = new List<PluginCodegenDiagnosticEntry>();
        var errors = new List<string>();
        var seenOutputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int driftCount = 0;

        string? explicitOutputRoot = !string.IsNullOrWhiteSpace(outputRootOverride)
            ? Path.IsPathRooted(outputRootOverride)
                ? Path.GetFullPath(outputRootOverride)
                : Path.GetFullPath(Path.Combine(baseDir, outputRootOverride))
            : null;

        for (int p = 0; p < csprojPaths.Count; p++)
        {
            ct.ThrowIfCancellationRequested();
            string csprojPath = csprojPaths[p];
            string projDir = Path.GetDirectoryName(csprojPath) ?? rootBoundary;
            string? msbuildTarget = ReadRaviaNativeModuleTarget(csprojPath);
            (string? projAppleDir, string? projAndroidDir) = ResolveProjectTargetDirs(csprojPath, projDir, msbuildTarget, csprojPaths);

            CSharpCompilation compilation = BuildProjectCompilation(csprojPath, projDir, ct);
            ImmutableArray<NativeModuleDiscoveryOutcome> outcomes = NativeModuleDiscovery.DiscoverOutcomes(compilation, ct);

            for (int o = 0; o < outcomes.Length; o++)
            {
                NativeModuleDiscoveryOutcome outcome = outcomes[o];
                for (int d = 0; d < outcome.Diagnostics.Length; d++)
                {
                    NativeModuleDiagnostic diag = outcome.Diagnostics[d];
                    diagnostics.Add(new PluginCodegenDiagnosticEntry(
                        Id: diag.Id,
                        FilePath: diag.FilePath,
                        Line: diag.StartLine + 1,
                        Column: diag.StartCol + 1,
                        Message: FormatDiagnosticMessage(diag)));
                }

                NativeModuleModel? model = outcome.Model;
                if (model is null || !model.IsClassValid)
                {
                    continue;
                }

                if (model.DeclaredTarget == NativeModuleTargetKind.Auto && !string.IsNullOrWhiteSpace(msbuildTarget))
                {
                    model = model with { DeclaredTarget = model.ResolveEffectiveCSharpTarget(msbuildTarget) };
                }

                if (!modules.Contains(model.ModuleName, StringComparer.Ordinal))
                {
                    modules.Add(model.ModuleName);
                }

                NativeModuleStubBundle bundle = NativeModuleStubEmitter.EmitAll(model);
                ImmutableArray<NativeModuleStubFile> stubFiles = bundle.Files.AsImmutableArray();

                for (int f = 0; f < stubFiles.Length; f++)
                {
                    NativeModuleStubFile stub = stubFiles[f];
                    (string destPath, string boundaryDir) = ResolveStubOutputPath(
                        stub.RelativePath,
                        projDir,
                        projAppleDir,
                        projAndroidDir,
                        explicitOutputRoot);

                    if (!MacOsBundleBuilder.IsPathWithinBoundary(destPath, boundaryDir))
                    {
                        errors.Add($"Refusing output path '{destPath}' outside project boundary '{boundaryDir}'.");
                        continue;
                    }

                    if (!seenOutputs.Add(destPath))
                    {
                        continue;
                    }

                    string status = ApplyOrCheckStubFile(stub, destPath, checkOnly, dryRun, ref driftCount);
                    fileEntries.Add(new PluginCodegenFileEntry(
                        ModuleName: model.ModuleName,
                        RelativePath: stub.RelativePath,
                        OutputPath: destPath,
                        OverwriteExisting: stub.OverwriteExisting,
                        ExpectedSha256: stub.Sha256Hex,
                        Status: status));
                }
            }
        }

        int exitCode = diagnostics.Count > 0 || errors.Count > 0 || driftCount > 0 ? 1 : 0;

        return new PluginCodegenReport(
            SchemaVersion: "1.0",
            RootPath: rootBoundary,
            CheckOnly: checkOnly,
            DryRun: dryRun,
            Modules: modules,
            Files: fileEntries,
            Diagnostics: diagnostics,
            Errors: errors,
            DriftCount: driftCount,
            ExitCode: exitCode);
    }

    private static string ApplyOrCheckStubFile(
        NativeModuleStubFile stub,
        string destPath,
        bool checkOnly,
        bool dryRun,
        ref int driftCount)
    {
        bool exists = File.Exists(destPath);

        if (checkOnly)
        {
            if (!exists)
            {
                driftCount++;
                return "missing";
            }

            if (!stub.OverwriteExisting)
            {
                // User-owned impl files (*Impl.swift, Default*Impl.kt): existence-only check.
                return "ok";
            }

            string existingNormalized = File.ReadAllText(destPath).Replace("\r\n", "\n").Replace('\r', '\n');
            string existingSha = ComputeSha256Hex(existingNormalized);
            if (!string.Equals(existingSha, stub.Sha256Hex, StringComparison.OrdinalIgnoreCase))
            {
                driftCount++;
                return "drifted";
            }

            return "ok";
        }

        if (!stub.OverwriteExisting && exists)
        {
            return "preserved";
        }

        if (exists)
        {
            string existingNormalized = File.ReadAllText(destPath).Replace("\r\n", "\n").Replace('\r', '\n');
            string existingSha = ComputeSha256Hex(existingNormalized);
            if (string.Equals(existingSha, stub.Sha256Hex, StringComparison.OrdinalIgnoreCase))
            {
                return "unchanged";
            }
        }

        if (!dryRun)
        {
            string? dir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(destPath, stub.Content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        return exists ? "updated" : "created";
    }

    private static (string? AppleDir, string? AndroidDir) ResolveProjectTargetDirs(
        string csprojPath,
        string projDir,
        string? msbuildTarget,
        IReadOnlyList<string> allProjects)
    {
        if (csprojPath.EndsWith(".Apple.csproj", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(msbuildTarget, "Apple", StringComparison.OrdinalIgnoreCase))
        {
            return (projDir, null);
        }

        if (csprojPath.EndsWith(".Android.csproj", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(msbuildTarget, "Android", StringComparison.OrdinalIgnoreCase))
        {
            return (null, projDir);
        }

        // For shared/multi-target projects, match sibling <Prefix>.Apple.csproj / <Prefix>.Android.csproj.
        string fileName = Path.GetFileName(csprojPath);
        string prefix = fileName.EndsWith(".Shared.csproj", StringComparison.OrdinalIgnoreCase)
            ? fileName[..^".Shared.csproj".Length]
            : fileName.EndsWith(".Abstractions.csproj", StringComparison.OrdinalIgnoreCase)
                ? fileName[..^".Abstractions.csproj".Length]
                : Path.GetFileNameWithoutExtension(fileName);

        string expectedApple = prefix + ".Apple.csproj";
        string expectedAndroid = prefix + ".Android.csproj";
        string? appleDir = null;
        string? androidDir = null;
        for (int i = 0; i < allProjects.Count; i++)
        {
            string candidateName = Path.GetFileName(allProjects[i]);
            if (appleDir is null && string.Equals(candidateName, expectedApple, StringComparison.OrdinalIgnoreCase))
            {
                appleDir = Path.GetDirectoryName(allProjects[i]);
            }
            else if (androidDir is null && string.Equals(candidateName, expectedAndroid, StringComparison.OrdinalIgnoreCase))
            {
                androidDir = Path.GetDirectoryName(allProjects[i]);
            }
        }

        return (appleDir, androidDir);
    }

    private static (string DestPath, string BoundaryDir) ResolveStubOutputPath(
        string relativePath,
        string projectDir,
        string? appleWorkspaceDir,
        string? androidWorkspaceDir,
        string? explicitOutputRoot)
    {
        string normalized = relativePath.Replace('\\', '/');
        if (explicitOutputRoot is not null)
        {
            return (Path.GetFullPath(Path.Combine(explicitOutputRoot, normalized)), explicitOutputRoot);
        }

        if (normalized.StartsWith("apple/", StringComparison.Ordinal))
        {
            string targetRoot = appleWorkspaceDir ?? projectDir;
            string rest = normalized["apple/".Length..];
            return (Path.GetFullPath(Path.Combine(targetRoot, "native", rest)), targetRoot);
        }

        if (normalized.StartsWith("android/", StringComparison.Ordinal))
        {
            string targetRoot = androidWorkspaceDir ?? projectDir;
            string rest = normalized["android/".Length..];
            return (Path.GetFullPath(Path.Combine(targetRoot, "native", rest)), targetRoot);
        }

        return (Path.GetFullPath(Path.Combine(projectDir, "native", normalized)), projectDir);
    }

    private static CSharpCompilation BuildProjectCompilation(string csprojPath, string projDir, CancellationToken ct)
    {
        var trees = new List<SyntaxTree>();
        string[] csFiles = Directory.GetFiles(projDir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !RunProjectResolver.IsIgnoredBuildPath(f, projDir))
            .OrderBy(static f => f, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        for (int i = 0; i < csFiles.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            string text = File.ReadAllText(csFiles[i]);
            trees.Add(CSharpSyntaxTree.ParseText(text, ParseOptions, path: csFiles[i], cancellationToken: ct));
        }

        string assemblyName = Path.GetFileNameWithoutExtension(csprojPath);
        var compilation = CSharpCompilation.Create(
            assemblyName: assemblyName,
            syntaxTrees: trees,
            references: DefaultReferences.Value,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

        if (compilation.GetTypeByMetadataName(NativeModuleAttributesSource.ModuleAttributeMetadataName) is null)
        {
            bool needsEmbedded = compilation.GetTypeByMetadataName("Microsoft.CodeAnalysis.EmbeddedAttribute") is null;
            SyntaxTree attrTree = CSharpSyntaxTree.ParseText(
                NativeModuleAttributesSource.BuildSource(needsEmbedded),
                ParseOptions,
                path: NativeModuleAttributesSource.HintName,
                cancellationToken: ct);
            compilation = compilation.AddSyntaxTrees(attrTree);
        }

        return compilation;
    }

    private static string? ReadRaviaNativeModuleTarget(string csprojPath)
    {
        try
        {
            XDocument doc = AssetsGenerator.LoadXmlSafe(csprojPath);
            XElement? el = doc.Descendants()
                .FirstOrDefault(static e => string.Equals(e.Name.LocalName, "RaviaNativeModuleTarget", StringComparison.OrdinalIgnoreCase));
            string? val = el?.Value.Trim();
            return string.IsNullOrWhiteSpace(val) ? null : val;
        }
        catch
        {
            return null;
        }
    }

    private static bool TryDiscoverProjects(
        string? projectArg,
        string baseDir,
        out string rootBoundary,
        out List<string> csprojPaths,
        out string? error)
    {
        rootBoundary = baseDir;
        csprojPaths = new List<string>();
        error = null;

        string candidate = string.IsNullOrWhiteSpace(projectArg)
            ? baseDir
            : Path.IsPathRooted(projectArg)
                ? Path.GetFullPath(projectArg)
                : Path.GetFullPath(Path.Combine(baseDir, projectArg));

        if (File.Exists(candidate))
        {
            if (candidate.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                rootBoundary = Path.GetDirectoryName(candidate) ?? baseDir;
                csprojPaths.Add(candidate);
                return true;
            }

            if (candidate.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
            {
                rootBoundary = Path.GetDirectoryName(candidate) ?? baseDir;
                try
                {
                    XDocument doc = AssetsGenerator.LoadXmlSafe(candidate);
                    foreach (XElement el in doc.Descendants().Where(static e => e.Name.LocalName == "Project"))
                    {
                        string? rel = (string?)el.Attribute("Path");
                        if (string.IsNullOrWhiteSpace(rel) || !rel.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        string full = Path.GetFullPath(Path.Combine(rootBoundary, rel.Replace('\\', Path.DirectorySeparatorChar)));
                        if (!MacOsBundleBuilder.IsPathWithinBoundary(full, rootBoundary))
                        {
                            error = $"Solution '{candidate}' references '{rel}' outside workspace boundary.";
                            return false;
                        }

                        if (File.Exists(full) && !full.EndsWith(".Tests.csproj", StringComparison.OrdinalIgnoreCase))
                        {
                            csprojPaths.Add(full);
                        }
                    }

                    if (csprojPaths.Count == 0)
                    {
                        error = $"Solution '{candidate}' contains no non-test .csproj entries.";
                        return false;
                    }

                    return true;
                }
                catch (Exception ex)
                {
                    error = $"Failed to parse solution '{candidate}': {ex.Message}";
                    return false;
                }
            }

            error = $"Unsupported project file '{projectArg}'. Expected a .csproj, .slnx, or directory.";
            return false;
        }

        if (Directory.Exists(candidate))
        {
            rootBoundary = candidate;
            string[] topCsproj = Directory.GetFiles(candidate, "*.csproj", SearchOption.TopDirectoryOnly);
            if (topCsproj.Length == 1)
            {
                csprojPaths.Add(topCsproj[0]);
                return true;
            }

            string[] found = Directory.GetFiles(candidate, "*.csproj", SearchOption.AllDirectories)
                .Where(p => !RunProjectResolver.IsIgnoredBuildPath(p, candidate) &&
                            !p.EndsWith(".Tests.csproj", StringComparison.OrdinalIgnoreCase))
                .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (found.Length == 0)
            {
                error = $"No non-test .csproj files found under '{candidate}'.";
                return false;
            }

            csprojPaths.AddRange(found);
            return true;
        }

        error = $"Project or directory not found: '{projectArg ?? candidate}'.";
        return false;
    }

    private static ImmutableArray<MetadataReference> LoadDefaultMetadataReferences()
    {
        var refs = new List<MetadataReference>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa && !string.IsNullOrWhiteSpace(tpa))
        {
            string[] paths = tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < paths.Length; i++)
            {
                string path = paths[i];
                if (File.Exists(path) && seen.Add(path))
                {
                    refs.Add(MetadataReference.CreateFromFile(path));
                }
            }
        }
        else
        {
            string corlib = typeof(object).Assembly.Location;
            if (!string.IsNullOrEmpty(corlib) && File.Exists(corlib))
            {
                refs.Add(MetadataReference.CreateFromFile(corlib));
            }
        }

        return refs.ToImmutableArray();
    }

    private static string FormatDiagnosticMessage(NativeModuleDiagnostic diag)
    {
        DiagnosticDescriptor descriptor = RaviaDiagnostics.Resolve(diag.Id);
        object[] args = diag.Arg2 is not null
            ? [diag.Arg0, diag.Arg1 ?? string.Empty, diag.Arg2]
            : diag.Arg1 is not null
                ? [diag.Arg0, diag.Arg1]
                : [diag.Arg0];
        return Diagnostic.Create(descriptor, diag.ToLocation(), args).GetMessage(CultureInfo.InvariantCulture);
    }

    private static string ComputeSha256Hex(string normalizedContent)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(normalizedContent);
        byte[] hash = SHA256.HashData(bytes);
        return Convert.ToHexStringLower(hash);
    }
}
