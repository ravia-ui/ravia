using System.Buffers.Binary;
using System.Security;
using System.Text;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>
/// Handles inside-out macOS <c>codesign</c> + strict verification, locked Path B
/// (zero-<c>argv</c>-secret Keychain profile or App Store Connect <c>.p8</c> JWT)
/// <c>notarytool</c>/<c>stapler</c> orchestration, and <c>UDZO</c> <c>.dmg</c> +
/// non-relocatable <c>--component-plist</c> <c>.pkg</c> distribution archive creation.
/// </summary>
internal static class MacOsSignAndArchive
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static async Task SignAndVerifyAppAsync(
        string appBundleDir,
        string frameworksDir,
        MacOsPackageOptions opts,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        string identity = opts.SigningIdentity!;
        bool includeTimestamp = !string.Equals(identity, "-", StringComparison.Ordinal);

        // 1. Loose *.dylib in Contents/Frameworks/ (deterministic sorted order)
        if (Directory.Exists(frameworksDir))
        {
            string[] looseDylibs = Directory.GetFiles(frameworksDir, "*.dylib", SearchOption.TopDirectoryOnly);
            Array.Sort(looseDylibs, StringComparer.Ordinal);
            for (int i = 0; i < looseDylibs.Length; i++)
            {
                await RunCodesignAsync(runner, identity, opts.HardenedRuntime, includeTimestamp, entitlementsPath: null, looseDylibs[i], ct).ConfigureAwait(false);
            }

            // 2. *.framework bundles (nested non-symlink dylibs first without traversing directory symlinks, then the .framework itself)
            string[] frameworks = Directory.GetDirectories(frameworksDir, "*.framework", SearchOption.TopDirectoryOnly);
            Array.Sort(frameworks, StringComparer.Ordinal);
            for (int i = 0; i < frameworks.Length; i++)
            {
                string fwDir = frameworks[i];
                var innerDylibs = new List<string>();
                CollectNonSymlinkFiles(fwDir, ".dylib", innerDylibs);
                innerDylibs.Sort(StringComparer.Ordinal);
                for (int j = 0; j < innerDylibs.Count; j++)
                {
                    await RunCodesignAsync(runner, identity, opts.HardenedRuntime, includeTimestamp, entitlementsPath: null, innerDylibs[j], ct).ConfigureAwait(false);
                }

                await RunCodesignAsync(runner, identity, opts.HardenedRuntime, includeTimestamp, entitlementsPath: null, fwDir, ct).ConfigureAwait(false);
            }
        }

        // 3. Any auxiliary non-main files inside Contents/MacOS/ (e.g. CoreCLR Debug .dll / .json or native helpers like createdump).
        // Apple's codesign requires every sibling file in Contents/MacOS/ to be signed before sealing the outer .app;
        // native Mach-O helpers receive --options runtime when hardened runtime is enabled.
        // Release NativeAOT bundles only contain CFBundleExecutable in Contents/MacOS/ (0 extra calls).
        string macOsDir = Path.Combine(appBundleDir, "Contents", "MacOS");
        if (Directory.Exists(macOsDir))
        {
            string mainExePath = Path.Combine(macOsDir, opts.Executable);
            var auxMacOsFiles = new List<string>();
            CollectNonSymlinkFiles(macOsDir, extensionFilter: null, auxMacOsFiles);
            auxMacOsFiles.RemoveAll(p => string.Equals(p, mainExePath, StringComparison.Ordinal));
            auxMacOsFiles.Sort(StringComparer.Ordinal);
            for (int i = 0; i < auxMacOsFiles.Count; i++)
            {
                bool auxHardened = opts.HardenedRuntime && IsMachOBinary(auxMacOsFiles[i]);
                await RunCodesignAsync(runner, identity, auxHardened, includeTimestamp, entitlementsPath: null, auxMacOsFiles[i], ct).ConfigureAwait(false);
            }
        }

        // 4. Outer .app bundle (with optional --entitlements)
        await RunCodesignAsync(runner, identity, opts.HardenedRuntime, includeTimestamp, opts.EntitlementsPath, appBundleDir, ct).ConfigureAwait(false);

        if (opts.VerifySignature)
        {
            ProcessCommandResult verifyRes = await runner.RunAsync(
                "codesign",
                ["--verify", "--deep", "--strict", "--verbose=2", appBundleDir],
                ct).ConfigureAwait(false);
            if (verifyRes.ExitCode != 0)
            {
                string detail = string.IsNullOrWhiteSpace(verifyRes.StandardError) ? verifyRes.StandardOutput.Trim() : verifyRes.StandardError.Trim();
                throw new InvalidOperationException($"'codesign --verify --deep --strict' failed on '{appBundleDir}': {detail}");
            }
        }
    }

    public static async Task<(bool Notarized, bool Stapled, string? DmgPath, string? PkgPath)> NotarizeAndArchiveAsync(
        string finalAppPath,
        MacOsPackageOptions opts,
        IProcessCommandRunner runner,
        IDoctorEnvironment env,
        CancellationToken ct)
    {
        bool notarized = false;
        bool stapled = false;

        // Step 2: Notarize & staple .app BEFORE creating .dmg / .pkg so embedded .app is offline-stapled
        if (opts.Notarize)
        {
            await NotarizeAndStapleAppBundleAsync(finalAppPath, opts, runner, ct).ConfigureAwait(false);
            notarized = true;
            stapled = opts.Staple;
        }

        string? dmgPath = null;
        if (opts.CreateDmg)
        {
            dmgPath = await CreateDmgAsync(finalAppPath, opts, runner, env, ct).ConfigureAwait(false);
        }

        string? pkgPath = null;
        if (opts.CreatePkg)
        {
            pkgPath = await CreatePkgAsync(finalAppPath, opts, runner, env, ct).ConfigureAwait(false);
        }

        return (notarized, stapled, dmgPath, pkgPath);
    }

    private static async Task NotarizeAndStapleAppBundleAsync(
        string appPath,
        MacOsPackageOptions opts,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        string tempZip = Path.Combine(Path.GetTempPath(), $"ravia-notarize-{Guid.NewGuid():N}.zip");
        try
        {
            ProcessCommandResult zipRes = await runner.RunAsync(
                "ditto",
                ["-c", "-k", "--keepParent", appPath, tempZip],
                ct).ConfigureAwait(false);
            if (zipRes.ExitCode != 0)
            {
                throw new InvalidOperationException($"'ditto' failed while zipping '{appPath}' for notarization: {ExtractError(zipRes)}");
            }

            await SubmitToNotaryToolAsync(tempZip, opts, runner, ct).ConfigureAwait(false);

            if (opts.Staple)
            {
                await StapleArtifactAsync(appPath, runner, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            TryDeleteFile(tempZip);
        }
    }

    private static async Task<string> CreateDmgAsync(
        string appPath,
        MacOsPackageOptions opts,
        IProcessCommandRunner runner,
        IDoctorEnvironment env,
        CancellationToken ct)
    {
        string outDmgPath = Path.Combine(opts.OutDir, opts.AppName + ".dmg");
        if (!MacOsBundleBuilder.IsPathWithinBoundary(outDmgPath, opts.OutDir))
        {
            throw new InvalidOperationException($"DMG path '{outDmgPath}' escapes output directory '{opts.OutDir}'.");
        }

        string stageDir = Path.Combine(Path.GetTempPath(), $"ravia-dmg-stage-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stageDir);
        try
        {
            string stagedAppPath = Path.Combine(stageDir, opts.AppName + ".app");
            if (env.IsMacOS)
            {
                ProcessCommandResult dittoRes = await runner.RunAsync("ditto", [appPath, stagedAppPath], ct).ConfigureAwait(false);
                if (dittoRes.ExitCode != 0)
                {
                    throw new InvalidOperationException($"'ditto' failed while staging DMG bundle: {ExtractError(dittoRes)}");
                }
            }
            else
            {
                MacOsBundleBuilder.CopyDirectoryPreservingSymlinks(appPath, stagedAppPath, appPath);
            }

            string appsLink = Path.Combine(stageDir, "Applications");
            File.CreateSymbolicLink(appsLink, "/Applications");

            ProcessCommandResult hdiRes = await runner.RunAsync(
                "hdiutil",
                ["create", "-volname", opts.AppName, "-srcfolder", stageDir, "-ov", "-format", "UDZO", outDmgPath],
                ct).ConfigureAwait(false);
            if (hdiRes.ExitCode != 0)
            {
                string errText = ExtractError(hdiRes);
                string hint = errText.Contains("Resource busy", StringComparison.OrdinalIgnoreCase)
                    ? $" Unmount any existing volume first: hdiutil detach \"/Volumes/{opts.AppName}\""
                    : string.Empty;
                throw new InvalidOperationException($"'hdiutil create' failed (exit {hdiRes.ExitCode}): {errText}{hint}");
            }

            bool isDeveloperId = opts.SignEnabled && !string.Equals(opts.SigningIdentity, "-", StringComparison.Ordinal);
            if (isDeveloperId)
            {
                ProcessCommandResult signDmg = await runner.RunAsync(
                    "codesign",
                    ["--force", "--timestamp", "--sign", opts.SigningIdentity!, outDmgPath],
                    ct).ConfigureAwait(false);
                if (signDmg.ExitCode != 0)
                {
                    throw new InvalidOperationException($"'codesign' failed on DMG '{outDmgPath}': {ExtractError(signDmg)}");
                }
            }

            if (opts.Notarize)
            {
                await SubmitToNotaryToolAsync(outDmgPath, opts, runner, ct).ConfigureAwait(false);
                if (opts.Staple)
                {
                    await StapleArtifactAsync(outDmgPath, runner, ct).ConfigureAwait(false);
                }
            }

            return outDmgPath;
        }
        finally
        {
            MacOsBundleBuilder.TryDeleteDirectory(stageDir);
        }
    }

    private static async Task<string> CreatePkgAsync(
        string appPath,
        MacOsPackageOptions opts,
        IProcessCommandRunner runner,
        IDoctorEnvironment env,
        CancellationToken ct)
    {
        string outPkgPath = Path.Combine(opts.OutDir, opts.AppName + ".pkg");
        if (!MacOsBundleBuilder.IsPathWithinBoundary(outPkgPath, opts.OutDir))
        {
            throw new InvalidOperationException($"PKG path '{outPkgPath}' escapes output directory '{opts.OutDir}'.");
        }

        string pkgRootDir = Path.Combine(Path.GetTempPath(), $"ravia-pkg-root-{Guid.NewGuid():N}");
        string tmpPlist = Path.Combine(Path.GetTempPath(), $"ravia-pkg-components-{Guid.NewGuid():N}.plist");
        Directory.CreateDirectory(pkgRootDir);
        try
        {
            string stagedAppPath = Path.Combine(pkgRootDir, opts.AppName + ".app");
            if (env.IsMacOS)
            {
                ProcessCommandResult dittoRes = await runner.RunAsync("ditto", [appPath, stagedAppPath], ct).ConfigureAwait(false);
                if (dittoRes.ExitCode != 0)
                {
                    throw new InvalidOperationException($"'ditto' failed while staging PKG root bundle: {ExtractError(dittoRes)}");
                }
            }
            else
            {
                MacOsBundleBuilder.CopyDirectoryPreservingSymlinks(appPath, stagedAppPath, appPath);
            }

            string componentPlist = BuildNonRelocatableComponentPlist(opts.AppName + ".app");
            File.WriteAllText(tmpPlist, componentPlist, Utf8NoBom);

            var pkgArgs = new List<string>
            {
                "--root", pkgRootDir,
                "--component-plist", tmpPlist,
                "--identifier", opts.BundleIdentifier,
                "--version", opts.ShortVersion,
                "--install-location", "/Applications",
            };
            if (!string.IsNullOrWhiteSpace(opts.InstallerSigningIdentity))
            {
                pkgArgs.Add("--sign");
                pkgArgs.Add(opts.InstallerSigningIdentity);
            }

            pkgArgs.Add(outPkgPath);

            ProcessCommandResult pkgRes = await runner.RunAsync("pkgbuild", pkgArgs, ct).ConfigureAwait(false);
            if (pkgRes.ExitCode != 0)
            {
                throw new InvalidOperationException($"'pkgbuild' failed (exit {pkgRes.ExitCode}): {ExtractError(pkgRes)}");
            }

            if (opts.Notarize)
            {
                await SubmitToNotaryToolAsync(outPkgPath, opts, runner, ct).ConfigureAwait(false);
                if (opts.Staple)
                {
                    await StapleArtifactAsync(outPkgPath, runner, ct).ConfigureAwait(false);
                }
            }

            return outPkgPath;
        }
        finally
        {
            TryDeleteFile(tmpPlist);
            MacOsBundleBuilder.TryDeleteDirectory(pkgRootDir);
        }
    }

    private static void CollectNonSymlinkFiles(string directory, string? extensionFilter, List<string> results)
    {
        var dirInfo = new DirectoryInfo(directory);
        foreach (FileSystemInfo entry in dirInfo.EnumerateFileSystemInfos())
        {
            if (entry.LinkTarget is not null)
            {
                continue;
            }

            if (entry is DirectoryInfo subDir)
            {
                CollectNonSymlinkFiles(subDir.FullName, extensionFilter, results);
            }
            else if (entry is FileInfo file)
            {
                if (extensionFilter is null ||
                    file.Name.EndsWith(extensionFilter, StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(file.FullName);
                }
            }
        }
    }

    internal static bool IsMachOBinary(string path)
    {
        try
        {
            using FileStream fs = File.OpenRead(path);
            if (fs.Length < 4)
            {
                return false;
            }

            Span<byte> header = stackalloc byte[4];
            if (fs.Read(header) < 4)
            {
                return false;
            }

            uint magic = BinaryPrimitives.ReadUInt32BigEndian(header);
            return magic is 0xFEEDFACE or 0xFEEDFACF or 0xCEFAEDFE or 0xCFFAEDFE
                or 0xCAFEBABE or 0xBEBAFECA or 0xCAFEBABF or 0xBFBAFECA;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static async Task RunCodesignAsync(
        IProcessCommandRunner runner,
        string identity,
        bool hardenedRuntime,
        bool includeTimestamp,
        string? entitlementsPath,
        string targetPath,
        CancellationToken ct)
    {
        var args = new List<string>(10)
        {
            "--force",
            "--sign", identity,
        };
        if (hardenedRuntime)
        {
            args.Add("--options");
            args.Add("runtime");
        }

        if (includeTimestamp)
        {
            args.Add("--timestamp");
        }

        if (!string.IsNullOrWhiteSpace(entitlementsPath))
        {
            args.Add("--entitlements");
            args.Add(entitlementsPath);
        }

        args.Add(targetPath);

        ProcessCommandResult res = await runner.RunAsync("codesign", args, ct).ConfigureAwait(false);
        if (res.ExitCode != 0)
        {
            throw new InvalidOperationException($"'codesign' failed on '{targetPath}': {ExtractError(res)}");
        }
    }

    private static async Task SubmitToNotaryToolAsync(
        string artifactPath,
        MacOsPackageOptions opts,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        var args = new List<string>(10)
        {
            "notarytool",
            "submit",
            artifactPath,
            "--wait",
        };

        if (!string.IsNullOrWhiteSpace(opts.NotaryProfile))
        {
            args.Add("--keychain-profile");
            args.Add(opts.NotaryProfile);
        }
        else
        {
            args.Add("--key");
            args.Add(opts.NotaryKeyPath!);
            args.Add("--key-id");
            args.Add(opts.NotaryKeyId!);
            if (!string.IsNullOrWhiteSpace(opts.NotaryIssuer))
            {
                args.Add("--issuer");
                args.Add(opts.NotaryIssuer);
            }
        }

        ProcessCommandResult res = await runner.RunAsync("xcrun", args, ct).ConfigureAwait(false);
        if (res.ExitCode != 0)
        {
            throw new InvalidOperationException($"'xcrun notarytool submit' failed for '{Path.GetFileName(artifactPath)}': {ExtractError(res)}");
        }
    }

    private static async Task StapleArtifactAsync(
        string artifactPath,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        ProcessCommandResult res = await runner.RunAsync("xcrun", ["stapler", "staple", artifactPath], ct).ConfigureAwait(false);
        if (res.ExitCode != 0)
        {
            throw new InvalidOperationException($"'xcrun stapler staple' failed for '{Path.GetFileName(artifactPath)}': {ExtractError(res)}");
        }
    }

    internal static string BuildNonRelocatableComponentPlist(string appBundleName)
    {
        string escaped = SecurityElement.Escape(appBundleName) ?? appBundleName;
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <array>
              <dict>
                <key>BundleHasStrictIdentifier</key>
                <true/>
                <key>BundleIsRelocatable</key>
                <false/>
                <key>BundleIsVersionChecked</key>
                <true/>
                <key>BundleOverwriteAction</key>
                <string>upgrade</string>
                <key>RootRelativeBundlePath</key>
                <string>{escaped}</string>
              </dict>
            </array>
            </plist>
            """ + "\n";
    }

    private static string ExtractError(ProcessCommandResult res) =>
        string.IsNullOrWhiteSpace(res.StandardError) ? res.StandardOutput.Trim() : res.StandardError.Trim();

    private static void TryDeleteFile(string path)
    {
        if (File.Exists(path))
        {
            try
            {
                File.Delete(path);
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
    }
}
