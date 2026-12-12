using System.ComponentModel;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>
/// Stages native <c>.dylib</c>, <c>.framework</c>, and <c>.xcframework</c> dynamic macOS slices
/// into <c>Contents/Frameworks/</c> (preserving relative symlinks &amp; guarding duplicate basenames),
/// synthesizes missing <c>FMWK</c> <c>Info.plist</c> files, rewrites Mach-O rpaths &amp; install
/// names via <c>otool</c>/<c>install_name_tool</c>, and ensures 8-byte <c>LC_SYMTAB.stroff</c>
/// alignment before inside-out <c>codesign</c>.
/// </summary>
internal static partial class MacOsMachOAndFrameworks
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static async Task<(List<string> BundledFrameworks, List<string> BundledDylibs)> StageAndNormalizeAsync(
        MacOsPackageOptions opts,
        string publishDir,
        string appBundleDir,
        string mainExePath,
        string frameworksDir,
        bool isManagedCoreClrOutput,
        IProcessCommandRunner runner,
        List<string> warnings,
        TextWriter stderr,
        CancellationToken ct)
    {
        var stagedDylibSources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var stagedFrameworkNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string targetArch = string.Equals(opts.Rid, "osx-x64", StringComparison.OrdinalIgnoreCase) ? "x86_64" : "arm64";

        // 1. Auto-discover native outputs from publish directory
        StagePublishNativeDependencies(
            publishDir,
            opts.Rid,
            frameworksDir,
            isManagedCoreClrOutput,
            stagedDylibSources,
            stagedFrameworkNames);

        // 2. Stage explicit --framework / <RaviaMacOsFramework> inputs
        for (int i = 0; i < opts.FrameworkPaths.Count; i++)
        {
            string inputPath = opts.FrameworkPaths[i];
            if (inputPath.EndsWith(".xcframework", StringComparison.OrdinalIgnoreCase))
            {
                StageXcframeworkSlice(
                    inputPath,
                    targetArch,
                    frameworksDir,
                    stagedDylibSources,
                    stagedFrameworkNames,
                    warnings,
                    stderr);
            }
            else if (inputPath.EndsWith(".framework", StringComparison.OrdinalIgnoreCase))
            {
                StageFrameworkDirectory(inputPath, frameworksDir, inputPath, stagedFrameworkNames);
            }
            else if (inputPath.EndsWith(".dylib", StringComparison.OrdinalIgnoreCase))
            {
                StageDylibWithCollisionGuard(inputPath, frameworksDir, stagedDylibSources);
            }
            else
            {
                throw new InvalidOperationException(
                    $"Unsupported --framework input '{inputPath}' (expected .xcframework, .framework, or .dylib).");
            }
        }

        // 3. Repair incomplete .framework directories (e.g. RaviaCameraApple.framework lacking Info.plist)
        foreach (string fwName in stagedFrameworkNames.OrderBy(static n => n, StringComparer.Ordinal))
        {
            EnsureFrameworkInfoPlist(Path.Combine(frameworksDir, fwName), opts.BundleIdentifier);
        }

        // 4. Mach-O rpath, install-name & LC_SYMTAB.stroff normalization
        if (!opts.SignEnabled)
        {
            string skipMsg = "Skipped Mach-O rpath/install-name rewriting because --no-sign was specified (preserves arm64 linker ad-hoc signatures).";
            warnings.Add(skipMsg);
        }
        else
        {
            await NormalizeMachOBinariesAsync(
                publishDir,
                mainExePath,
                frameworksDir,
                targetArch,
                stagedDylibSources,
                stagedFrameworkNames,
                runner,
                warnings,
                ct).ConfigureAwait(false);
        }

        var sortedFrameworks = stagedFrameworkNames.OrderBy(static n => n, StringComparer.Ordinal).ToList();
        var sortedDylibs = stagedDylibSources.Keys.OrderBy(static n => n, StringComparer.Ordinal).ToList();
        return (sortedFrameworks, sortedDylibs);
    }

    private static void StagePublishNativeDependencies(
        string publishDir,
        string rid,
        string frameworksDir,
        bool isManagedCoreClrOutput,
        Dictionary<string, string> stagedDylibSources,
        HashSet<string> stagedFrameworkNames)
    {
        foreach (string dylib in Directory.GetFiles(publishDir, "*.dylib", SearchOption.TopDirectoryOnly))
        {
            if (!isManagedCoreClrOutput &&
                string.Equals(Path.GetFileName(dylib), "libravia_native.dylib", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            StageDylibWithCollisionGuard(dylib, frameworksDir, stagedDylibSources);
        }

        string ridNativeDir = Path.Combine(publishDir, "runtimes", rid, "native");
        if (Directory.Exists(ridNativeDir))
        {
            foreach (string dylib in Directory.GetFiles(ridNativeDir, "*.dylib", SearchOption.TopDirectoryOnly))
            {
                if (!isManagedCoreClrOutput &&
                    string.Equals(Path.GetFileName(dylib), "libravia_native.dylib", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                StageDylibWithCollisionGuard(dylib, frameworksDir, stagedDylibSources);
            }
        }

        foreach (string fwDir in Directory.GetDirectories(publishDir, "*.framework", SearchOption.TopDirectoryOnly))
        {
            StageFrameworkDirectory(fwDir, frameworksDir, fwDir, stagedFrameworkNames);
        }
    }

    private static void StageXcframeworkSlice(
        string xcframeworkPath,
        string targetArch,
        string frameworksDir,
        Dictionary<string, string> stagedDylibSources,
        HashSet<string> stagedFrameworkNames,
        List<string> warnings,
        TextWriter stderr)
    {
        if (!Directory.Exists(xcframeworkPath))
        {
            throw new DirectoryNotFoundException($"XCFramework not found: '{xcframeworkPath}'.");
        }

        string plistPath = Path.Combine(xcframeworkPath, "Info.plist");
        if (!File.Exists(plistPath))
        {
            throw new FileNotFoundException($"XCFramework '{xcframeworkPath}' is missing Info.plist.", plistPath);
        }

        XDocument doc = AssetsGenerator.LoadPlistXmlSafe(plistPath);
        XElement? rootDict = doc.Root?.Element("dict");
        XElement? librariesArray = rootDict is not null ? FindPlistDictValue(rootDict, "AvailableLibraries") : null;
        if (librariesArray is null || librariesArray.Name.LocalName != "array")
        {
            throw new InvalidDataException($"XCFramework '{xcframeworkPath}/Info.plist' is missing AvailableLibraries array.");
        }

        string? matchedLibId = null;
        string? matchedLibPath = null;
        var seenSlices = new List<string>();

        foreach (XElement libDict in librariesArray.Elements("dict"))
        {
            string platform = ReadPlistString(libDict, "SupportedPlatform") ?? string.Empty;
            string variant = ReadPlistString(libDict, "SupportedPlatformVariant") ?? string.Empty;
            List<string> archs = ReadPlistStringArray(libDict, "SupportedArchitectures");
            string libId = ReadPlistString(libDict, "LibraryIdentifier") ?? string.Empty;
            string libPath = ReadPlistString(libDict, "LibraryPath") ?? string.Empty;

            seenSlices.Add($"{platform}{(string.IsNullOrEmpty(variant) ? string.Empty : "-" + variant)}[{string.Join(',', archs)}]");

            if (string.Equals(platform, "macos", StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrEmpty(variant) &&
                archs.Contains(targetArch, StringComparer.OrdinalIgnoreCase))
            {
                matchedLibId = libId;
                matchedLibPath = libPath;
                break;
            }
        }

        if (string.IsNullOrEmpty(matchedLibId) || string.IsNullOrEmpty(matchedLibPath))
        {
            throw new InvalidOperationException(
                $"XCFramework '{xcframeworkPath}' has no native macOS ({targetArch}) slice (found: {string.Join(", ", seenSlices)}). " +
                "iOS and Mac Catalyst slices cannot be embedded in a macOS .app bundle.");
        }

        if (matchedLibPath.EndsWith(".a", StringComparison.OrdinalIgnoreCase))
        {
            string msg =
                $"Skipping static archive slice '{matchedLibPath}' from '{Path.GetFileName(xcframeworkPath)}': " +
                "static .a libraries are link-time inputs and cannot be embedded into Contents/Frameworks/ as runtime dynamic frameworks.";
            warnings.Add(msg);
            stderr.WriteLine("warning: " + msg);
            return;
        }

        string sliceFullPath = Path.GetFullPath(Path.Combine(xcframeworkPath, matchedLibId, matchedLibPath));
        if (!MacOsBundleBuilder.IsPathWithinBoundary(sliceFullPath, xcframeworkPath))
        {
            throw new InvalidOperationException(
                $"XCFramework slice path '{matchedLibId}/{matchedLibPath}' escapes '{xcframeworkPath}'.");
        }

        if (matchedLibPath.EndsWith(".framework", StringComparison.OrdinalIgnoreCase))
        {
            StageFrameworkDirectory(sliceFullPath, frameworksDir, sliceFullPath, stagedFrameworkNames);
        }
        else if (matchedLibPath.EndsWith(".dylib", StringComparison.OrdinalIgnoreCase))
        {
            StageDylibWithCollisionGuard(sliceFullPath, frameworksDir, stagedDylibSources);
        }
        else
        {
            throw new InvalidOperationException(
                $"Unsupported macOS XCFramework slice '{matchedLibPath}' in '{xcframeworkPath}' (expected .framework or .dylib).");
        }
    }

    private static void StageFrameworkDirectory(
        string sourceFwDir,
        string frameworksDir,
        string sourceBoundaryRoot,
        HashSet<string> stagedFrameworkNames)
    {
        if (!Directory.Exists(sourceFwDir))
        {
            throw new DirectoryNotFoundException($"Framework directory not found: '{sourceFwDir}'.");
        }

        string fwName = Path.GetFileName(sourceFwDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        string destFwDir = Path.Combine(frameworksDir, fwName);
        if (Directory.Exists(destFwDir))
        {
            Directory.Delete(destFwDir, recursive: true);
        }

        MacOsBundleBuilder.CopyDirectoryPreservingSymlinks(sourceFwDir, destFwDir, sourceBoundaryRoot);
        stagedFrameworkNames.Add(fwName);
    }

    internal static void StageDylibWithCollisionGuard(
        string sourceDylib,
        string frameworksDir,
        Dictionary<string, string> stagedDylibSources)
    {
        if (!File.Exists(sourceDylib))
        {
            throw new FileNotFoundException($"Dynamic library not found: '{sourceDylib}'.", sourceDylib);
        }

        string fileName = Path.GetFileName(sourceDylib);
        string destPath = Path.Combine(frameworksDir, fileName);

        if (stagedDylibSources.TryGetValue(fileName, out string? existingSource) && File.Exists(destPath))
        {
            if (FilesHaveIdenticalContent(destPath, sourceDylib))
            {
                return;
            }

            throw new InvalidOperationException(
                $"Duplicate dynamic library basename collision for '{fileName}': '{existingSource}' and '{sourceDylib}' have different contents.");
        }

        File.Copy(sourceDylib, destPath, overwrite: true);
        MacOsBundleBuilder.PreserveUnixFileMode(sourceDylib, destPath);
        stagedDylibSources[fileName] = sourceDylib;
    }

    private static void EnsureFrameworkInfoPlist(string fwDir, string appBundleId)
    {
        string flatPlist = Path.Combine(fwDir, "Info.plist");
        string resPlist = Path.Combine(fwDir, "Resources", "Info.plist");
        string versionedResDir = Path.Combine(fwDir, "Versions", "Current", "Resources");
        string versionedPlist = Path.Combine(versionedResDir, "Info.plist");

        if (File.Exists(flatPlist) || File.Exists(resPlist) || File.Exists(versionedPlist))
        {
            return;
        }

        string fwFileName = Path.GetFileName(fwDir);
        string fwStem = fwFileName.EndsWith(".framework", StringComparison.OrdinalIgnoreCase)
            ? fwFileName[..^".framework".Length]
            : fwFileName;

        string targetPlistPath;
        if (Directory.Exists(Path.Combine(fwDir, "Versions", "Current")))
        {
            Directory.CreateDirectory(versionedResDir);
            targetPlistPath = versionedPlist;
            string topResourcesLink = Path.Combine(fwDir, "Resources");
            var topResDirInfo = new DirectoryInfo(topResourcesLink);
            if (!topResDirInfo.Exists && topResDirInfo.LinkTarget is null)
            {
                Directory.CreateSymbolicLink(topResourcesLink, "Versions/Current/Resources");
            }
        }
        else
        {
            targetPlistPath = flatPlist;
        }

        string safeIdSegment = SanitizeBundleIdSegment(fwStem);
        string plist = BuildMinimalFrameworkInfoPlist(fwStem, $"{appBundleId}.framework.{safeIdSegment}");
        File.WriteAllText(targetPlistPath, plist, Utf8NoBom);
    }

    private static async Task NormalizeMachOBinariesAsync(
        string publishDir,
        string mainExePath,
        string frameworksDir,
        string targetArch,
        Dictionary<string, string> stagedDylibSources,
        HashSet<string> stagedFrameworkNames,
        IProcessCommandRunner runner,
        List<string> warnings,
        CancellationToken ct)
    {
        var mutatedBinaries = new HashSet<string>(StringComparer.Ordinal);

        // 1. Ensure @executable_path/../Frameworks rpath on main executable
        ProcessCommandResult otoolL;
        try
        {
            otoolL = await runner.RunAsync("otool", ["-l", "-arch", targetArch, mainExePath], ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException)
        {
            warnings.Add("otool not available on this host; skipped Mach-O rpath/install-name rewriting.");
            return;
        }

        if (otoolL.ExitCode != 0)
        {
            throw new InvalidOperationException($"'otool -l' failed on '{mainExePath}': {otoolL.StandardError.Trim()}");
        }

        HashSet<string> existingRpaths = ParseRpaths(otoolL.StandardOutput);
        if (!existingRpaths.Contains("@executable_path/../Frameworks"))
        {
            await RunInstallNameToolAsync(runner, ["-add_rpath", "@executable_path/../Frameworks", mainExePath], ct).ConfigureAwait(false);
            mutatedBinaries.Add(mainExePath);
        }

        // 2. Normalize -id on bundled dylibs and frameworks (only when otool -D differs!)
        var bfsQueue = new Queue<(string BinaryPath, bool IsMainExe, string? FrameworkRoot)>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        bfsQueue.Enqueue((mainExePath, true, null));

        foreach (string fileName in stagedDylibSources.Keys.OrderBy(static k => k, StringComparer.Ordinal))
        {
            string dylibPath = Path.Combine(frameworksDir, fileName);
            await EnsureInstallIdAsync(runner, targetArch, dylibPath, "@rpath/" + fileName, mutatedBinaries, ct).ConfigureAwait(false);
            bfsQueue.Enqueue((dylibPath, false, null));
        }

        foreach (string fwName in stagedFrameworkNames.OrderBy(static k => k, StringComparer.Ordinal))
        {
            string fwDir = Path.Combine(frameworksDir, fwName);
            (string? fwBin, string? targetId) = ResolveFrameworkBinaryAndId(fwDir, fwName);
            if (fwBin is not null && targetId is not null)
            {
                await EnsureInstallIdAsync(runner, targetArch, fwBin, targetId, mutatedBinaries, ct).ConfigureAwait(false);
                bfsQueue.Enqueue((fwBin, false, fwDir));
            }
        }

        // 3. BFS closure via otool -L -arch <arch>
        while (bfsQueue.Count > 0)
        {
            (string binPath, bool isMainExe, string? fwRoot) = bfsQueue.Dequeue();
            if (!visited.Add(binPath))
            {
                continue;
            }

            string? selfId = await QueryInstallIdAsync(runner, targetArch, binPath, ct).ConfigureAwait(false);
            ProcessCommandResult depsRes = await runner.RunAsync("otool", ["-L", "-arch", targetArch, binPath], ct).ConfigureAwait(false);
            if (depsRes.ExitCode != 0)
            {
                throw new InvalidOperationException($"'otool -L' failed on '{binPath}': {depsRes.StandardError.Trim()}");
            }

            List<string> deps = ParseOtoolDependencies(depsRes.StandardOutput);
            for (int i = 0; i < deps.Count; i++)
            {
                string dep = deps[i];
                if (IsSystemOrRpathReference(dep) ||
                    (!string.IsNullOrEmpty(selfId) && string.Equals(dep, selfId, StringComparison.Ordinal)))
                {
                    continue;
                }

                string? rewrittenRef = await ResolveAndStageDependencyAsync(
                    dep,
                    binPath,
                    isMainExe,
                    fwRoot,
                    publishDir,
                    frameworksDir,
                    targetArch,
                    stagedDylibSources,
                    stagedFrameworkNames,
                    mutatedBinaries,
                    bfsQueue,
                    runner,
                    ct).ConfigureAwait(false);

                if (rewrittenRef is not null && !string.Equals(rewrittenRef, dep, StringComparison.Ordinal))
                {
                    await RunInstallNameToolAsync(runner, ["-change", dep, rewrittenRef, binPath], ct).ConfigureAwait(false);
                    mutatedBinaries.Add(binPath);
                }
            }
        }

        // 4. Align LC_SYMTAB.stroff % 8 == 0 on every binary mutated by install_name_tool
        foreach (string mutated in mutatedBinaries.OrderBy(static p => p, StringComparer.Ordinal))
        {
            await AlignMachO64LinkeditStroffAsync(mutated, runner, ct).ConfigureAwait(false);
        }
    }

    private static async Task<string?> ResolveAndStageDependencyAsync(
        string dep,
        string binPath,
        bool isMainExe,
        string? fwRoot,
        string publishDir,
        string frameworksDir,
        string targetArch,
        Dictionary<string, string> stagedDylibSources,
        HashSet<string> stagedFrameworkNames,
        HashSet<string> mutatedBinaries,
        Queue<(string BinaryPath, bool IsMainExe, string? FrameworkRoot)> bfsQueue,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        if (dep.StartsWith("@executable_path/", StringComparison.Ordinal) ||
            dep.StartsWith("@loader_path/", StringComparison.Ordinal))
        {
            bool isLoaderPath = dep.StartsWith("@loader_path/", StringComparison.Ordinal);
            string rel = isLoaderPath ? dep["@loader_path/".Length..] : dep["@executable_path/".Length..];

            if (!isMainExe && isLoaderPath && fwRoot is not null)
            {
                // Preserve valid intra-framework @loader_path/ references.
                string loaderDir = Path.GetDirectoryName(binPath) ?? fwRoot;
                string checkPath = Path.GetFullPath(Path.Combine(loaderDir, rel));
                if (MacOsBundleBuilder.IsPathWithinBoundary(checkPath, fwRoot))
                {
                    return null;
                }
            }

            string candidateInPublish = Path.GetFullPath(Path.Combine(publishDir, rel));
            if (File.Exists(candidateInPublish) && candidateInPublish.EndsWith(".dylib", StringComparison.OrdinalIgnoreCase))
            {
                string fname = Path.GetFileName(candidateInPublish);
                bool wasAlreadyStaged = stagedDylibSources.ContainsKey(fname);
                StageDylibWithCollisionGuard(candidateInPublish, frameworksDir, stagedDylibSources);
                if (!wasAlreadyStaged)
                {
                    string stagedPath = Path.Combine(frameworksDir, fname);
                    await EnsureInstallIdAsync(runner, targetArch, stagedPath, "@rpath/" + fname, mutatedBinaries, ct).ConfigureAwait(false);
                    bfsQueue.Enqueue((stagedPath, false, null));
                }

                return "@rpath/" + fname;
            }

            if (TryMatchStagedRelative(rel, stagedDylibSources, stagedFrameworkNames, out string? stagedTarget))
            {
                return "@rpath/" + stagedTarget;
            }

            return null;
        }

        if (Path.IsPathRooted(dep))
        {
            string fileName = Path.GetFileName(dep);
            if (File.Exists(dep) && dep.EndsWith(".dylib", StringComparison.OrdinalIgnoreCase))
            {
                bool wasAlreadyStaged = stagedDylibSources.ContainsKey(fileName);
                StageDylibWithCollisionGuard(dep, frameworksDir, stagedDylibSources);
                if (!wasAlreadyStaged)
                {
                    string stagedPath = Path.Combine(frameworksDir, fileName);
                    await EnsureInstallIdAsync(runner, targetArch, stagedPath, "@rpath/" + fileName, mutatedBinaries, ct).ConfigureAwait(false);
                    bfsQueue.Enqueue((stagedPath, false, null));
                }

                return "@rpath/" + fileName;
            }

            if (TryMatchStagedRelative(dep, stagedDylibSources, stagedFrameworkNames, out string? matchedStaged))
            {
                return "@rpath/" + matchedStaged;
            }
        }

        return null;
    }

    private static bool TryMatchStagedRelative(
        string depOrRel,
        Dictionary<string, string> stagedDylibSources,
        HashSet<string> stagedFrameworkNames,
        out string? stagedRelative)
    {
        stagedRelative = null;
        string normalized = depOrRel.Replace('\\', '/');
        foreach (string fwName in stagedFrameworkNames)
        {
            string marker = fwName + "/";
            int searchFrom = 0;
            while (searchFrom < normalized.Length)
            {
                int idx = normalized.IndexOf(marker, searchFrom, StringComparison.OrdinalIgnoreCase);
                if (idx < 0)
                {
                    break;
                }

                if (idx == 0 || normalized[idx - 1] == '/')
                {
                    stagedRelative = normalized[idx..];
                    return true;
                }

                searchFrom = idx + 1;
            }
        }

        string fileName = Path.GetFileName(normalized);
        if (stagedDylibSources.ContainsKey(fileName))
        {
            stagedRelative = fileName;
            return true;
        }

        return false;
    }

    private static async Task EnsureInstallIdAsync(
        IProcessCommandRunner runner,
        string targetArch,
        string binaryPath,
        string targetId,
        HashSet<string> mutatedBinaries,
        CancellationToken ct)
    {
        string? currentId = await QueryInstallIdAsync(runner, targetArch, binaryPath, ct).ConfigureAwait(false);
        if (string.Equals(currentId, targetId, StringComparison.Ordinal))
        {
            return;
        }

        await RunInstallNameToolAsync(runner, ["-id", targetId, binaryPath], ct).ConfigureAwait(false);
        mutatedBinaries.Add(binaryPath);
    }

    private static async Task<string?> QueryInstallIdAsync(
        IProcessCommandRunner runner,
        string targetArch,
        string binaryPath,
        CancellationToken ct)
    {
        ProcessCommandResult res = await runner.RunAsync("otool", ["-D", "-arch", targetArch, binaryPath], ct).ConfigureAwait(false);
        if (res.ExitCode != 0)
        {
            return null;
        }

        string[] lines = res.StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].EndsWith(':'))
            {
                continue;
            }

            return lines[i];
        }

        return null;
    }

    internal static HashSet<string> ParseRpaths(string otoolLOutput)
    {
        var rpaths = new HashSet<string>(StringComparer.Ordinal);
        string[] lines = otoolLOutput.Split(['\r', '\n']);
        bool inRpathCmd = false;
        for (int i = 0; i < lines.Length; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.StartsWith("cmd ", StringComparison.Ordinal))
            {
                inRpathCmd = string.Equals(trimmed, "cmd LC_RPATH", StringComparison.Ordinal);
                continue;
            }

            if (inRpathCmd && trimmed.StartsWith("path ", StringComparison.Ordinal))
            {
                string rest = trimmed["path ".Length..];
                int offsetIdx = rest.LastIndexOf(" (offset ", StringComparison.Ordinal);
                string rpath = (offsetIdx > 0 ? rest[..offsetIdx] : rest).Trim();
                if (rpath.Length > 0)
                {
                    rpaths.Add(rpath);
                }

                inRpathCmd = false;
            }
        }

        return rpaths;
    }

    internal static List<string> ParseOtoolDependencies(string otoolLOutput)
    {
        var deps = new List<string>();
        string[] lines = otoolLOutput.Split(['\r', '\n']);
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (string.IsNullOrWhiteSpace(line) || line.TrimEnd().EndsWith(':'))
            {
                continue;
            }

            int compatIdx = line.LastIndexOf(" (compatibility version ", StringComparison.Ordinal);
            if (compatIdx <= 0)
            {
                continue;
            }

            string dep = line[..compatIdx].Trim();
            if (dep.Length > 0)
            {
                deps.Add(dep);
            }
        }

        return deps;
    }

    private static (string? BinaryPath, string? TargetId) ResolveFrameworkBinaryAndId(string fwDir, string fwName)
    {
        string stem = fwName.EndsWith(".framework", StringComparison.OrdinalIgnoreCase)
            ? fwName[..^".framework".Length]
            : fwName;
        string versionedBin = Path.Combine(fwDir, "Versions", "Current", stem);
        if (File.Exists(versionedBin))
        {
            return (versionedBin, $"@rpath/{fwName}/Versions/Current/{stem}");
        }

        string flatBin = Path.Combine(fwDir, stem);
        if (File.Exists(flatBin))
        {
            return (flatBin, $"@rpath/{fwName}/{stem}");
        }

        return (null, null);
    }

    private static async Task RunInstallNameToolAsync(
        IProcessCommandRunner runner,
        IReadOnlyList<string> args,
        CancellationToken ct)
    {
        ProcessCommandResult res = await runner.RunAsync("install_name_tool", args, ct).ConfigureAwait(false);
        if (res.ExitCode != 0)
        {
            string msg = string.IsNullOrWhiteSpace(res.StandardError) ? res.StandardOutput.Trim() : res.StandardError.Trim();
            throw new InvalidOperationException($"'install_name_tool {string.Join(' ', args)}' failed: {msg}");
        }
    }

    private static bool IsSystemOrRpathReference(string dep) =>
        dep.StartsWith("/System/Library/", StringComparison.Ordinal) ||
        dep.StartsWith("/usr/lib/", StringComparison.Ordinal) ||
        dep.StartsWith("@rpath/", StringComparison.Ordinal);

    private static bool FilesHaveIdenticalContent(string pathA, string pathB)
    {
        var fiA = new FileInfo(pathA);
        var fiB = new FileInfo(pathB);
        if (fiA.Length != fiB.Length)
        {
            return false;
        }

        byte[] hashA = SHA256.HashData(File.ReadAllBytes(pathA));
        byte[] hashB = SHA256.HashData(File.ReadAllBytes(pathB));
        return hashA.AsSpan().SequenceEqual(hashB);
    }

    private static XElement? FindPlistDictValue(XElement dict, string keyName)
    {
        List<XElement> children = dict.Elements().ToList();
        for (int i = 0; i < children.Count - 1; i++)
        {
            if (children[i].Name.LocalName == "key" &&
                string.Equals(children[i].Value, keyName, StringComparison.Ordinal))
            {
                return children[i + 1];
            }
        }

        return null;
    }

    private static string? ReadPlistString(XElement dict, string keyName)
    {
        XElement? val = FindPlistDictValue(dict, keyName);
        return val is { Name.LocalName: "string" } ? val.Value.Trim() : null;
    }

    private static List<string> ReadPlistStringArray(XElement dict, string keyName)
    {
        var list = new List<string>();
        XElement? arr = FindPlistDictValue(dict, keyName);
        if (arr is { Name.LocalName: "array" })
        {
            foreach (XElement s in arr.Elements("string"))
            {
                string val = s.Value.Trim();
                if (val.Length > 0) list.Add(val);
            }
        }

        return list;
    }

    private static string SanitizeBundleIdSegment(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (char.IsAsciiLetterOrDigit(c) || c is '.' or '-')
            {
                sb.Append(c);
            }
            else
            {
                sb.Append('-');
            }
        }

        string cleaned = sb.ToString().Trim('.', '-');
        return string.IsNullOrEmpty(cleaned) ? "framework" : cleaned;
    }

    private static string BuildMinimalFrameworkInfoPlist(string fwName, string bundleId)
    {
        string escName = SecurityElement.Escape(fwName) ?? fwName;
        string escId = SecurityElement.Escape(bundleId) ?? bundleId;
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
              <key>CFBundleExecutable</key>
              <string>{escName}</string>
              <key>CFBundleIdentifier</key>
              <string>{escId}</string>
              <key>CFBundleInfoDictionaryVersion</key>
              <string>6.0</string>
              <key>CFBundleName</key>
              <string>{escName}</string>
              <key>CFBundlePackageType</key>
              <string>FMWK</string>
              <key>CFBundleShortVersionString</key>
              <string>1.0.0</string>
              <key>CFBundleVersion</key>
              <string>1</string>
            </dict>
            </plist>
            """ + "\n";
    }
}
