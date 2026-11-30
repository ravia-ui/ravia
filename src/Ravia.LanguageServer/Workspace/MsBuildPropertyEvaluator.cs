using System.Runtime.CompilerServices;
using Microsoft.Build.Evaluation;

namespace Ravia.LanguageServer.Workspace;

/// <summary>
/// Isolated MSBuild evaluation helper invoked strictly after <see cref="MsBuildProjectLoader.EnsureMsBuildRegistered"/>
/// so the JIT never resolves <c>Microsoft.Build</c> before <c>MSBuildLocator</c> registers the SDK assembly path.
/// </summary>
internal static class MsBuildPropertyEvaluator
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryEvaluateTargetFrameworks(
        string csprojPath,
        out string? evaluatedTargetFramework,
        out string? evaluatedTargetFrameworks)
    {
        evaluatedTargetFramework = null;
        evaluatedTargetFrameworks = null;

        var globalProps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["DesignTimeBuild"] = "true",
            ["BuildingInsideVisualStudio"] = "true",
        };

        using var collection = new ProjectCollection(globalProps);
        try
        {
            var project = new Microsoft.Build.Evaluation.Project(
                csprojPath,
                globalProperties: null,
                toolsVersion: null,
                projectCollection: collection,
                loadSettings: ProjectLoadSettings.IgnoreMissingImports |
                    ProjectLoadSettings.IgnoreInvalidImports |
                    ProjectLoadSettings.DoNotEvaluateElementsWithFalseCondition);

            string tfm = project.GetPropertyValue("TargetFramework").Trim();
            string tfms = project.GetPropertyValue("TargetFrameworks").Trim();
            evaluatedTargetFramework = tfm.Length > 0 ? tfm : null;
            evaluatedTargetFrameworks = tfms.Length > 0 ? tfms : null;
            return true;
        }
        finally
        {
            collection.UnloadAllProjects();
        }
    }
}
