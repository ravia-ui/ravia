using System.Globalization;
using System.Security;
using System.Text;
using System.Xml.Linq;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>
/// Assembles an atomic macOS <c>.app</c> bundle from <c>dotnet publish</c> or <c>--publish-dir</c>,
/// generates UTF-8 BOM-free <c>Info.plist</c> &amp; <c>PkgInfo</c>, reuses or rasterizes
/// <c>AppIcon.icns</c>, and coordinates Mach-O normalization, signing, notarization, and archiving.
/// </summary>
internal static class MacOsBundleBuilder
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static async Task<PackageMacOsReport> ExecuteAsync(
        MacOsPackageOptions opts,
        IProcessCommandRunner runner,
        IDoctorEnvironment env,
        TextWriter stderr,
        Func<ISvgAssetRasterizer>? rasterizerFactory,
        CancellationToken ct)
    {
        var warnings = new List<string>();
        Directory.CreateDirectory(opts.OutDir);

        string? tempPublishDir = null;
        string? stagingAppDir = null;
        try
        {
            string publishDir = await ResolvePublishDirectoryAsync(opts, runner, ct).ConfigureAwait(false);
            if (opts.PublishDir is null)
            {
                tempPublishDir = publishDir;
            }

            string sourceExe = Path.Combine(publishDir, opts.Executable);
            if (!File.Exists(sourceExe))
            {
                throw new FileNotFoundException(
                    $"Published macOS executable '{opts.Executable}' not found in '{publishDir}'. Pass --executable <name> if your assembly name differs.",
                    sourceExe);
            }

            bool isManagedCoreClrOutput = File.Exists(Path.Combine(publishDir, opts.Executable + ".dll"));
            CheckHardenedRuntimeDebugJitWarning(opts, isManagedCoreClrOutput, warnings, stderr);

            stagingAppDir = Path.Combine(opts.OutDir, $".{opts.AppName}.app.staging.{Guid.NewGuid():N}");
            if (!IsPathWithinBoundary(stagingAppDir, opts.OutDir))
            {
                throw new InvalidOperationException($"Staging path '{stagingAppDir}' escapes output directory '{opts.OutDir}'.");
            }

            string contentsDir = Path.Combine(stagingAppDir, "Contents");
            string macOsDir = Path.Combine(contentsDir, "MacOS");
            string resourcesDir = Path.Combine(contentsDir, "Resources");
            string frameworksDir = Path.Combine(contentsDir, "Frameworks");
            Directory.CreateDirectory(macOsDir);
            Directory.CreateDirectory(resourcesDir);
            Directory.CreateDirectory(frameworksDir);

            string destExe = Path.Combine(macOsDir, opts.Executable);
            File.Copy(sourceExe, destExe, overwrite: true);
            SetExecutableMode0755(destExe);

            CopyNonNativePublishFiles(publishDir, macOsDir, opts.Executable, isManagedCoreClrOutput);

            bool iconBundled = StageAppIcon(opts, resourcesDir, rasterizerFactory, warnings);

            string infoPlistXml = BuildInfoPlistXml(opts, iconBundled);
            File.WriteAllText(Path.Combine(contentsDir, "Info.plist"), infoPlistXml, Utf8NoBom);
            File.WriteAllBytes(Path.Combine(contentsDir, "PkgInfo"), Encoding.ASCII.GetBytes("APPL????"));

            (List<string> bundledFrameworks, List<string> bundledDylibs) =
                await MacOsMachOAndFrameworks.StageAndNormalizeAsync(
                    opts,
                    publishDir,
                    stagingAppDir,
                    destExe,
                    frameworksDir,
                    isManagedCoreClrOutput,
                    runner,
                    warnings,
                    stderr,
                    ct).ConfigureAwait(false);

            bool signed = false;
            bool verified = false;
            if (opts.SignEnabled)
            {
                await MacOsSignAndArchive.SignAndVerifyAppAsync(
                    stagingAppDir,
                    frameworksDir,
                    opts,
                    runner,
                    ct).ConfigureAwait(false);
                signed = true;
                verified = opts.VerifySignature;
            }

            string finalAppPath = Path.Combine(opts.OutDir, opts.AppName + ".app");
            SwapDirectoryAtomically(stagingAppDir, finalAppPath);
            stagingAppDir = null;

            (bool notarized, bool stapled, string? dmgPath, string? pkgPath) =
                await MacOsSignAndArchive.NotarizeAndArchiveAsync(
                    finalAppPath,
                    opts,
                    runner,
                    env,
                    ct).ConfigureAwait(false);

            return new PackageMacOsReport(
                SchemaVersion: "1.0",
                AppName: opts.AppName,
                BundleIdentifier: opts.BundleIdentifier,
                Executable: opts.Executable,
                ShortVersion: opts.ShortVersion,
                BuildVersion: opts.BuildVersion,
                Rid: opts.Rid,
                Configuration: opts.Configuration,
                AppBundlePath: finalAppPath,
                DmgPath: dmgPath,
                PkgPath: pkgPath,
                IconBundled: iconBundled,
                Signed: signed,
                SigningIdentity: signed ? opts.SigningIdentity : null,
                HardenedRuntime: signed && opts.HardenedRuntime,
                Verified: verified,
                Notarized: notarized,
                Stapled: stapled,
                BundledFrameworks: bundledFrameworks,
                BundledDylibs: bundledDylibs,
                Warnings: warnings,
                ExitCode: 0);
        }
        finally
        {
            TryDeleteDirectory(stagingAppDir);
            TryDeleteDirectory(tempPublishDir);
        }
    }

    private static async Task<string> ResolvePublishDirectoryAsync(
        MacOsPackageOptions opts,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        if (opts.PublishDir is not null)
        {
            return opts.PublishDir;
        }

        if (string.IsNullOrWhiteSpace(opts.ProjectPath))
        {
            throw new InvalidOperationException("Either --project or --publish-dir must be provided.");
        }

        string tempOut = Path.Combine(Path.GetTempPath(), $"ravia-pkg-publish-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempOut);

        var args = new List<string>
        {
            "publish",
            opts.ProjectPath,
            "-c", opts.Configuration,
            "-r", opts.Rid,
        };
        if (!string.IsNullOrWhiteSpace(opts.PublishTargetFramework))
        {
            args.Add("-f");
            args.Add(opts.PublishTargetFramework);
        }

        args.Add("-o");
        args.Add(tempOut);

        ProcessCommandResult res = await runner.RunAsync("dotnet", args, ct).ConfigureAwait(false);
        if (res.ExitCode != 0)
        {
            TryDeleteDirectory(tempOut);
            string detail = string.IsNullOrWhiteSpace(res.StandardError) ? res.StandardOutput.Trim() : res.StandardError.Trim();
            throw new InvalidOperationException($"'dotnet publish' failed with exit code {res.ExitCode}: {detail}");
        }

        return tempOut;
    }

    private static void CheckHardenedRuntimeDebugJitWarning(
        MacOsPackageOptions opts,
        bool isManagedCoreClrOutput,
        List<string> warnings,
        TextWriter stderr)
    {
        if (!opts.SignEnabled || !opts.HardenedRuntime || !isManagedCoreClrOutput)
        {
            return;
        }

        bool hasAllowJit = false;
        if (opts.EntitlementsPath is not null)
        {
            XDocument doc = AssetsGenerator.LoadPlistXmlSafe(opts.EntitlementsPath);
            XElement? dict = doc.Root?.Element("dict");
            if (dict is not null)
            {
                List<XElement> children = dict.Elements().ToList();
                for (int i = 0; i < children.Count - 1; i++)
                {
                    if (children[i].Name.LocalName == "key" &&
                        string.Equals(children[i].Value, "com.apple.security.cs.allow-jit", StringComparison.Ordinal) &&
                        children[i + 1].Name.LocalName == "true")
                    {
                        hasAllowJit = true;
                        break;
                    }
                }
            }
        }

        if (!hasAllowJit)
        {
            string msg =
                $"Hardened Runtime is enabled for non-AOT CoreCLR build ('{opts.Executable}.dll' detected) without 'com.apple.security.cs.allow-jit' in entitlements. " +
                "CoreCLR JIT will crash at runtime unless you publish with '-c Release' (NativeAOT) or add '<key>com.apple.security.cs.allow-jit</key><true/>' to --entitlements.";
            warnings.Add(msg);
            stderr.WriteLine("warning: " + msg);
        }
    }

    private static void CopyNonNativePublishFiles(
        string publishDir,
        string macOsDir,
        string executableName,
        bool isManagedCoreClrOutput)
    {
        var sourceInfo = new DirectoryInfo(publishDir);
        foreach (FileSystemInfo entry in sourceInfo.EnumerateFileSystemInfos())
        {
            string name = entry.Name;
            if (string.Equals(name, executableName, StringComparison.Ordinal))
            {
                continue;
            }

            if (ShouldSkipPublishEntry(name, entry is DirectoryInfo, isManagedCoreClrOutput))
            {
                continue;
            }

            if (entry is DirectoryInfo subDir)
            {
                if (string.Equals(name, "runtimes", StringComparison.OrdinalIgnoreCase))
                {
                    CopyNonNativeRuntimesSubtree(subDir.FullName, Path.Combine(macOsDir, name), publishDir);
                }
                else
                {
                    CopyDirectoryPreservingSymlinks(subDir.FullName, Path.Combine(macOsDir, name), publishDir);
                }
            }
            else if (entry is FileInfo file)
            {
                string destFile = Path.Combine(macOsDir, name);
                if (file.LinkTarget is not null)
                {
                    RecreateSafeSymlink(file, destFile, publishDir);
                }
                else
                {
                    File.Copy(file.FullName, destFile, overwrite: true);
                    PreserveUnixFileMode(file.FullName, destFile);
                }
            }
        }
    }

    private static void CopyNonNativeRuntimesSubtree(string srcRuntimes, string dstRuntimes, string boundaryRoot)
    {
        var dirInfo = new DirectoryInfo(srcRuntimes);
        foreach (FileSystemInfo entry in dirInfo.EnumerateFileSystemInfos())
        {
            string name = entry.Name;
            string dst = Path.Combine(dstRuntimes, name);

            if (entry.LinkTarget is not null)
            {
                Directory.CreateDirectory(dstRuntimes);
                RecreateSafeSymlink(entry, dst, boundaryRoot);
                continue;
            }

            if (entry is DirectoryInfo subDir)
            {
                CopyNonNativeRuntimesSubtree(subDir.FullName, dst, boundaryRoot);
            }
            else if (entry is FileInfo file)
            {
                if (name.EndsWith(".dylib", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".dbg", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                Directory.CreateDirectory(dstRuntimes);
                File.Copy(file.FullName, dst, overwrite: true);
                PreserveUnixFileMode(file.FullName, dst);
            }
        }
    }

    private static bool ShouldSkipPublishEntry(string name, bool isDirectory, bool isManagedCoreClrOutput)
    {
        if (name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".dbg", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".dSYM", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".dylib", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".framework", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!isDirectory && !isManagedCoreClrOutput &&
            string.Equals(name, "libravia_native.dylib", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static bool StageAppIcon(
        MacOsPackageOptions opts,
        string resourcesDir,
        Func<ISvgAssetRasterizer>? rasterizerFactory,
        List<string> warnings)
    {
        string destIcns = Path.Combine(resourcesDir, "AppIcon.icns");

        // 1. Explicit CLI --icon (.icns or .svg) always takes precedence
        if (opts.IconIsExplicitCli && !string.IsNullOrWhiteSpace(opts.IconPath))
        {
            if (opts.IconPath.EndsWith(".icns", StringComparison.OrdinalIgnoreCase))
            {
                CopyValidatedIcns(opts.IconPath, destIcns);
                return true;
            }

            if (opts.IconPath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            {
                RasterizeSvgToIcns(opts.IconPath, destIcns, opts.IconBackgroundHex, opts.IconPaddingRaw, rasterizerFactory);
                return true;
            }

            throw new InvalidOperationException($"Unsupported --icon file '{opts.IconPath}' (expected .icns or .svg).");
        }

        // 2. Project pre-built AppIcon.icns (zero GPU!)
        string? discoveredIcns = FindPrebuiltIcns(opts);
        if (discoveredIcns is not null)
        {
            CopyValidatedIcns(discoveredIcns, destIcns);
            return true;
        }

        // 3. Fallback to <RaviaIcon> SVG from .csproj
        if (!string.IsNullOrWhiteSpace(opts.IconPath) &&
            opts.IconPath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) &&
            File.Exists(opts.IconPath))
        {
            RasterizeSvgToIcns(opts.IconPath, destIcns, opts.IconBackgroundHex, opts.IconPaddingRaw, rasterizerFactory);
            return true;
        }

        warnings.Add("No AppIcon.icns or <RaviaIcon> SVG found; bundling .app without a custom Finder icon.");
        return false;
    }

    private static string? FindPrebuiltIcns(MacOsPackageOptions opts)
    {
        string?[] candidates =
        [
            opts.ProjectDir is not null ? Path.Combine(opts.ProjectDir, "Platforms", "Desktop", "AppIcon.icns") : null,
            opts.ProjectDir is not null ? Path.Combine(opts.ProjectDir, "AppIcon.icns") : null,
            opts.SharedProjectDir is not null ? Path.Combine(opts.SharedProjectDir, "Platforms", "Desktop", "AppIcon.icns") : null,
            opts.SharedProjectDir is not null ? Path.Combine(opts.SharedProjectDir, "AppIcon.icns") : null,
        ];

        for (int i = 0; i < candidates.Length; i++)
        {
            if (candidates[i] is not null && File.Exists(candidates[i]))
            {
                return candidates[i];
            }
        }

        return null;
    }

    private static void CopyValidatedIcns(string sourceIcns, string destIcns)
    {
        byte[] bytes = File.ReadAllBytes(sourceIcns);
        if (!IcnsWriter.TryInspectIcns(bytes, out Dictionary<string, (int Width, int Height, byte ColorType)> chunks, out string? err) || chunks.Count == 0)
        {
            throw new InvalidDataException($"Invalid macOS icon '{sourceIcns}': {err}");
        }

        File.WriteAllBytes(destIcns, bytes);
    }

    private static void RasterizeSvgToIcns(
        string svgPath,
        string destIcns,
        string? bgHex,
        string? paddingRaw,
        Func<ISvgAssetRasterizer>? rasterizerFactory)
    {
        if (!AssetsGenerator.TryParseOpaqueHexColor(bgHex, out byte r, out byte g, out byte b, out string normHex, out string? hexErr))
        {
            throw new InvalidOperationException(hexErr ?? $"Invalid icon background color '{bgHex}'.");
        }

        float padding = 0.08f;
        if (!string.IsNullOrWhiteSpace(paddingRaw) &&
            float.TryParse(paddingRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedPad))
        {
            padding = Math.Clamp(parsedPad, 0f, 0.40f);
        }

        var plan = new AssetsGenerationPlan(
            DisplayRootPath: Path.GetDirectoryName(destIcns) ?? Environment.CurrentDirectory,
            LayoutName: "desktop",
            IconSvgPath: svgPath,
            SplashSvgPath: svgPath,
            IconBackgroundHex: normHex,
            IconBgR: r,
            IconBgG: g,
            IconBgB: b,
            SplashBackgroundHex: normHex,
            SplashBgR: r,
            SplashBgG: g,
            SplashBgB: b,
            IconPaddingRatio: padding,
            SplashScaleRatio: 0.45f,
            IosRootDir: null,
            AndroidRootDir: null,
            MacOsIcnsPath: destIcns,
            EmitIconset: false);

        using ISvgAssetRasterizer rasterizer = rasterizerFactory is not null
            ? rasterizerFactory()
            : new GpuOffscreenSvgAssetRasterizer();
        _ = AssetsGenerator.GenerateAll(plan, rasterizer);

        byte[] icnsBytes = File.ReadAllBytes(destIcns);
        if (!IcnsWriter.TryInspectIcns(icnsBytes, out Dictionary<string, (int Width, int Height, byte ColorType)> chunks, out string? err) || chunks.Count == 0)
        {
            throw new InvalidDataException($"Generated AppIcon.icns failed validation: {err}");
        }
    }

    internal static string BuildInfoPlistXml(MacOsPackageOptions opts, bool iconBundled)
    {
        var sb = new StringBuilder(1024);
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sb.AppendLine("<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">");
        sb.AppendLine("<plist version=\"1.0\">");
        sb.AppendLine("<dict>");

        AppendPlistString(sb, "CFBundleDevelopmentRegion", "en");
        AppendPlistString(sb, "CFBundleExecutable", opts.Executable);
        AppendPlistString(sb, "CFBundleIdentifier", opts.BundleIdentifier);
        AppendPlistString(sb, "CFBundleInfoDictionaryVersion", "6.0");
        AppendPlistString(sb, "CFBundleName", opts.AppName);
        AppendPlistString(sb, "CFBundleDisplayName", opts.DisplayName);
        AppendPlistString(sb, "CFBundlePackageType", "APPL");
        AppendPlistString(sb, "CFBundleShortVersionString", opts.ShortVersion);
        AppendPlistString(sb, "CFBundleVersion", opts.BuildVersion);
        if (iconBundled)
        {
            AppendPlistString(sb, "CFBundleIconFile", "AppIcon");
        }

        AppendPlistString(sb, "LSMinimumSystemVersion", opts.MinMacOsVersion);
        if (!string.IsNullOrWhiteSpace(opts.CategoryType))
        {
            AppendPlistString(sb, "LSApplicationCategoryType", opts.CategoryType);
        }

        sb.AppendLine("  <key>NSHighResolutionCapable</key>");
        sb.AppendLine("  <true/>");
        sb.AppendLine("  <key>NSSupportsAutomaticGraphicsSwitching</key>");
        sb.AppendLine("  <true/>");

        if (opts.UrlSchemes.Count > 0)
        {
            sb.AppendLine("  <key>CFBundleURLTypes</key>");
            sb.AppendLine("  <array>");
            sb.AppendLine("    <dict>");
            sb.AppendLine("      <key>CFBundleTypeRole</key>");
            sb.AppendLine("      <string>Editor</string>");
            sb.AppendLine("      <key>CFBundleURLName</key>");
            sb.Append("      <string>").Append(EscapeXml(opts.BundleIdentifier)).AppendLine("</string>");
            sb.AppendLine("      <key>CFBundleURLSchemes</key>");
            sb.AppendLine("      <array>");
            for (int i = 0; i < opts.UrlSchemes.Count; i++)
            {
                sb.Append("        <string>").Append(EscapeXml(opts.UrlSchemes[i])).AppendLine("</string>");
            }

            sb.AppendLine("      </array>");
            sb.AppendLine("    </dict>");
            sb.AppendLine("  </array>");
        }

        foreach (KeyValuePair<string, string> kv in opts.UsageDescriptions.OrderBy(static k => k.Key, StringComparer.Ordinal))
        {
            AppendPlistString(sb, kv.Key, kv.Value);
        }

        sb.AppendLine("</dict>");
        sb.AppendLine("</plist>");
        return sb.ToString();
    }

    internal static string StripSemVerForPlist(string rawVersion)
    {
        if (string.IsNullOrWhiteSpace(rawVersion))
        {
            return "1.0.0";
        }

        string trimmed = rawVersion.Trim();
        int cut = trimmed.IndexOfAny(['-', '+']);
        string core = cut >= 0 ? trimmed[..cut] : trimmed;
        return string.IsNullOrWhiteSpace(core) ? "1.0.0" : core;
    }

    internal static string DeriveNumericBuildVersion(string rawVersion)
    {
        string stripped = StripSemVerForPlist(rawVersion);
        var parts = stripped.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var numeric = new List<string>(parts.Length);
        for (int i = 0; i < parts.Length; i++)
        {
            if (int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= 0)
            {
                numeric.Add(n.ToString(CultureInfo.InvariantCulture));
            }
        }

        return numeric.Count > 0 ? string.Join('.', numeric) : "1";
    }

    internal static bool IsPathWithinBoundary(string candidatePath, string rootBoundary)
    {
        StringComparison cmp = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        string boundary = Path.GetFullPath(rootBoundary)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string candidate = Path.GetFullPath(candidatePath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(candidate, boundary, cmp))
        {
            return true;
        }

        return candidate.StartsWith(boundary + Path.DirectorySeparatorChar, cmp);
    }

    internal static void CopyDirectoryPreservingSymlinks(
        string sourceDir,
        string destDir,
        string sourceBoundaryRoot)
    {
        Directory.CreateDirectory(destDir);
        var dirInfo = new DirectoryInfo(sourceDir);
        foreach (FileSystemInfo entry in dirInfo.EnumerateFileSystemInfos())
        {
            string destEntry = Path.Combine(destDir, entry.Name);
            if (entry.LinkTarget is not null)
            {
                RecreateSafeSymlink(entry, destEntry, sourceBoundaryRoot);
                continue;
            }

            if (entry is DirectoryInfo subDir)
            {
                CopyDirectoryPreservingSymlinks(subDir.FullName, destEntry, sourceBoundaryRoot);
            }
            else if (entry is FileInfo file)
            {
                File.Copy(file.FullName, destEntry, overwrite: true);
                PreserveUnixFileMode(file.FullName, destEntry);
            }
        }
    }

    internal static void RecreateSafeSymlink(
        FileSystemInfo sourceEntry,
        string destPath,
        string sourceBoundaryRoot)
    {
        string linkTarget = sourceEntry.LinkTarget!;
        if (Path.IsPathRooted(linkTarget))
        {
            throw new InvalidOperationException(
                $"Refusing to copy absolute symlink '{sourceEntry.FullName}' -> '{linkTarget}' into portable macOS bundle.");
        }

        string parentDir = Path.GetDirectoryName(sourceEntry.FullName) ?? sourceBoundaryRoot;
        string resolvedTarget = Path.GetFullPath(Path.Combine(parentDir, linkTarget));

        if (!IsPathWithinBoundary(resolvedTarget, sourceBoundaryRoot))
        {
            throw new InvalidOperationException(
                $"Refusing to copy symlink '{sourceEntry.FullName}' -> '{linkTarget}' because resolved target escapes boundary '{sourceBoundaryRoot}'.");
        }

        var existingFile = new FileInfo(destPath);
        var existingDir = new DirectoryInfo(destPath);
        if (existingFile.LinkTarget is not null || existingDir.LinkTarget is not null)
        {
            if (OperatingSystem.IsWindows() && existingDir.Exists) Directory.Delete(destPath);
            else File.Delete(destPath);
        }
        else if (existingDir.Exists)
        {
            Directory.Delete(destPath, recursive: true);
        }
        else if (existingFile.Exists)
        {
            File.Delete(destPath);
        }

        if (sourceEntry is DirectoryInfo)
        {
            Directory.CreateSymbolicLink(destPath, linkTarget);
        }
        else
        {
            File.CreateSymbolicLink(destPath, linkTarget);
        }
    }

    internal static void SetExecutableMode0755(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
    }

    internal static void PreserveUnixFileMode(string sourcePath, string destPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            UnixFileMode mode = File.GetUnixFileMode(sourcePath);
            File.SetUnixFileMode(destPath, mode);
        }
    }

    internal static void SwapDirectoryAtomically(string stagingDir, string finalDir)
    {
        string? backupDir = null;
        try
        {
            if (Directory.Exists(finalDir))
            {
                backupDir = finalDir + ".old." + Guid.NewGuid().ToString("N");
                Directory.Move(finalDir, backupDir);
            }

            Directory.Move(stagingDir, finalDir);
            TryDeleteDirectory(backupDir);
            backupDir = null;
        }
        catch
        {
            if (backupDir is not null && Directory.Exists(backupDir) && !Directory.Exists(finalDir))
            {
                try
                {
                    Directory.Move(backupDir, finalDir);
                }
                catch (IOException)
                {
                    // Best-effort rollback.
                }
            }

            throw;
        }
    }

    internal static void TryDeleteDirectory(string? dir)
    {
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
        {
            return;
        }

        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup.
        }
    }

    private static void AppendPlistString(StringBuilder sb, string key, string value)
    {
        sb.Append("  <key>").Append(EscapeXml(key)).AppendLine("</key>");
        sb.Append("  <string>").Append(EscapeXml(value)).AppendLine("</string>");
    }

    private static string EscapeXml(string value) =>
        SecurityElement.Escape(value) ?? value;
}
