using Microsoft.Build.Locator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;

namespace Ravia.LanguageServer.Workspace;

internal sealed class LoadedMsBuildProject : IDisposable
{
    public required MSBuildWorkspace Workspace { get; init; }
    public required Project Project { get; init; }
    public required IReadOnlyDictionary<string, string> PeerRaviaFilesByComponent { get; init; }
    public required IReadOnlySet<string> EvaluatedReferencedProjectDirectories { get; init; }

    public void Dispose() => Workspace.Dispose();
}

/// <summary>
/// Thin project-scoped <see cref="MSBuildWorkspace"/> loader ensuring <see cref="MSBuildLocator"/>
/// is registered once and stripping only actively-projected open <c>.ravia</c> files from
/// <see cref="Project.AdditionalDocuments"/> so <c>Ravia.Compiler</c> never emits duplicate partial members.
/// </summary>
internal static class MsBuildProjectLoader
{
    private static readonly object LocatorLock = new();
    private static bool _locatorInitialized;

    public static bool EnsureMsBuildRegistered(TextWriter? logWriter = null)
    {
        lock (LocatorLock)
        {
            if (_locatorInitialized)
            {
                return MSBuildLocator.IsRegistered;
            }

            _locatorInitialized = true;
            try
            {
                if (!MSBuildLocator.IsRegistered && MSBuildLocator.CanRegister)
                {
                    MSBuildLocator.RegisterDefaults();
                }

                return MSBuildLocator.IsRegistered;
            }
            catch (Exception ex)
            {
                logWriter?.WriteLine($"[ravia-lsp] MSBuildLocator registration failed (using DirectCompilation fallback): {ex.Message}");
                return false;
            }
        }
    }

    public static async Task<LoadedMsBuildProject?> TryLoadProjectAsync(
        string csprojPath,
        string? preferredTfm,
        IReadOnlyDictionary<string, string> peerRaviaMap,
        TextWriter? logWriter,
        CancellationToken ct)
    {
        if (!EnsureMsBuildRegistered(logWriter))
        {
            return null;
        }

        string? targetFramework = ResolveGlobalTargetFramework(csprojPath, preferredTfm, logWriter);
        var props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["DesignTimeBuild"] = "true",
            ["BuildingInsideVisualStudio"] = "true",
        };
        if (!string.IsNullOrWhiteSpace(targetFramework))
        {
            props["TargetFramework"] = targetFramework!;
        }

        MSBuildWorkspace? workspace = null;
        try
        {
            workspace = MSBuildWorkspace.Create(props);
            Project project = await workspace.OpenProjectAsync(csprojPath, cancellationToken: ct).ConfigureAwait(false);
            project = XmlDocumentationResolver.EnsureProjectReferencesHaveXmlDocs(project);
            HashSet<string> evaluatedRefDirs = CollectEvaluatedReferencedProjectDirs(project);
            return new LoadedMsBuildProject
            {
                Workspace = workspace,
                Project = project,
                PeerRaviaFilesByComponent = peerRaviaMap,
                EvaluatedReferencedProjectDirectories = evaluatedRefDirs,
            };
        }
        catch (Exception ex)
        {
            logWriter?.WriteLine($"[ravia-lsp] MSBuildWorkspace failed for '{csprojPath}': {ex.Message}");
            workspace?.Dispose();
            return null;
        }
    }

    internal static string? ResolveGlobalTargetFramework(
        string csprojPath,
        string? fallbackMultiTargetFramework,
        TextWriter? logWriter = null)
    {
        if (!EnsureMsBuildRegistered(logWriter))
        {
            return fallbackMultiTargetFramework;
        }

        try
        {
            if (MsBuildPropertyEvaluator.TryEvaluateTargetFrameworks(
                    csprojPath,
                    out string? evaluatedTfm,
                    out string? evaluatedTfms))
            {
                if (!string.IsNullOrWhiteSpace(evaluatedTfm))
                {
                    return null;
                }

                if (!string.IsNullOrWhiteSpace(evaluatedTfms))
                {
                    return ProjectDiscovery.SelectPreferredTargetFramework(null, evaluatedTfms);
                }

                return null;
            }
        }
        catch (Exception ex)
        {
            logWriter?.WriteLine($"[ravia-lsp] MSBuild property evaluation failed for '{csprojPath}': {ex.Message}");
        }

        return fallbackMultiTargetFramework;
    }

    public static Project ExcludeOpenMarkupFromAdditionalDocuments(Project project, string openMarkupFilePath)
    {
        string normalizedOpen = Path.GetFullPath(openMarkupFilePath);
        var toRemove = new List<DocumentId>();
        foreach (TextDocument additional in project.AdditionalDocuments)
        {
            if (additional.FilePath is not null &&
                string.Equals(Path.GetFullPath(additional.FilePath), normalizedOpen, StringComparison.OrdinalIgnoreCase))
            {
                toRemove.Add(additional.Id);
            }
        }

        Project updated = project;
        for (int i = 0; i < toRemove.Count; i++)
        {
            updated = updated.RemoveAdditionalDocument(toRemove[i]);
        }

        return updated;
    }

    internal static HashSet<string> CollectEvaluatedReferencedProjectDirs(Project rootProject)
    {
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? rootDir = rootProject.FilePath is not null ? Path.GetDirectoryName(Path.GetFullPath(rootProject.FilePath)) : null;

        foreach (Project p in rootProject.Solution.Projects)
        {
            if (p.Id == rootProject.Id || string.IsNullOrEmpty(p.FilePath))
            {
                continue;
            }

            string? dir = Path.GetDirectoryName(Path.GetFullPath(p.FilePath!));
            if (!string.IsNullOrEmpty(dir) &&
                !string.Equals(dir, rootDir, StringComparison.OrdinalIgnoreCase))
            {
                dirs.Add(dir!);
            }
        }

        return dirs;
    }
}
