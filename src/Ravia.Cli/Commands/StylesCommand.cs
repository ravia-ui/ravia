using System.Text;
using System.Text.Json;
using Ravia.Compiler.Styling;

namespace Ravia.Cli.Commands;

/// <summary>
/// Implements <c>ravia styles init</c> to adopt compile-time M16 global styling (<c>ravia.theme.css</c>,
/// <c>Styles/*.ravia.css</c>, and <c>App.cs</c> appearance wiring) in an existing Ravia project with zero new NuGet packages.
/// </summary>
internal static class StylesCommand
{
    private const string StylesheetSuffix = ".ravia.css";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    internal readonly record struct PlannedWrite(
        string Path,
        string Content,
        string Action,
        byte[]? ExpectedOriginalBytes = null)
    {
        public bool IsNew => string.Equals(Action, "create", StringComparison.Ordinal);
    }

    internal readonly record struct CommittedWrite(
        string Path,
        byte[]? OriginalBytes,
        byte[] WrittenBytes)
    {
        public bool WasCreated => OriginalBytes is null;
    }

    public static Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        string? workingDirectory = null,
        CancellationToken ct = default) =>
        RunCoreAsync(args, stdout, stderr, workingDirectory, ct);

    private static async Task<int> RunCoreAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        string? workingDirectory,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (args.Count == 0 || args[0] is "-h" or "--help" or "help")
        {
            WriteRootHelp(stdout);
            return 0;
        }

        string subcommand = args[0].ToLowerInvariant();
        if (!string.Equals(subcommand, "init", StringComparison.Ordinal))
        {
            await stderr.WriteLineAsync($"Unknown 'ravia styles' subcommand '{args[0]}'. Expected 'init'.").ConfigureAwait(false);
            return 2;
        }

        string[] rest = args.Count > 1 ? args.Skip(1).ToArray() : Array.Empty<string>();
        return await RunInitAsync(rest, stdout, stderr, workingDirectory, ct).ConfigureAwait(false);
    }

    private static async Task<int> RunInitAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        string? workingDirectory,
        CancellationToken ct)
    {
        if (!TryParseInitArgs(
                args,
                out string? projectArg,
                out List<string> requestedSystems,
                out bool dryRun,
                out bool force,
                out bool noWire,
                out bool asJson,
                out bool showHelp,
                out string? parseError))
        {
            await stderr.WriteLineAsync(parseError!).ConfigureAwait(false);
            return 2;
        }

        if (showHelp)
        {
            WriteInitHelp(stdout);
            return 0;
        }

        string baseDir = string.IsNullOrWhiteSpace(workingDirectory)
            ? Environment.CurrentDirectory
            : Path.GetFullPath(workingDirectory);

        if (!AddCommand.TryResolveWorkspace(projectArg, baseDir, out AddCommand.AddWorkspace? ws, out string? resolveError) ||
            ws is null)
        {
            await stderr.WriteLineAsync(resolveError ?? "Could not resolve target Ravia project.").ConfigureAwait(false);
            return 2;
        }

        string coreDir = Path.GetDirectoryName(ws.CoreProjectPath) ?? baseDir;
        string stylesDir = Path.Combine(coreDir, "Styles");
        string themeJsonPath = Path.Combine(coreDir, "ravia.theme.json");
        string themeCssPath = Path.Combine(coreDir, "ravia.theme.css");

        var notes = new List<string>();
        var files = new List<StylesInitFileEntry>();

        // Preflight 1: destination path conflicts (e.g., regular file blocking 'Styles' directory).
        if (File.Exists(stylesDir))
        {
            await stderr.WriteLineAsync(
                $"Cannot create styles directory '{stylesDir}' because a regular file already exists at that path. Remove or rename '{stylesDir}' and re-run 'ravia styles init'.").ConfigureAwait(false);
            return 2;
        }

        if (Directory.Exists(themeCssPath))
        {
            await stderr.WriteLineAsync(
                $"Cannot create '{themeCssPath}' because a directory already exists at that path.").ConfigureAwait(false);
            return 2;
        }

        // Preflight 2: existing ravia.theme.json collision (RAV034).
        if (File.Exists(themeJsonPath))
        {
            if (!force)
            {
                await stderr.WriteLineAsync(
                    $"Existing '{themeJsonPath}' detected. Migrate custom colors from ravia.theme.json into ravia.theme.css first, " +
                    "or re-run with '--force' to scaffold ravia.theme.css alongside it (then deduplicate overlapping color keys to avoid RAV034).").ConfigureAwait(false);
                return 2;
            }

            notes.Add(
                "Existing 'ravia.theme.json' was left untouched (--force). Deduplicate any overlapping '--color-*' keys between ravia.theme.json and ravia.theme.css to avoid RAV034.");
        }

        // Preflight 3: .csproj theme & stylesheet inclusion checks (AdditionalFiles Remove / EnableDefaultRaviaStylesheetItems=false / RaviaStylesheet Remove).
        // Pass planned post-write files and Styles/ directory so Exists(...) conditions reflect the post-init build state.
        bool isCaseSensitive = StylesProjectConfig.DetectDirectoryCaseSensitivity(coreDir, ws.CoreProjectPath);
        StringComparer pathComparer = isCaseSensitive
            ? StringComparer.Ordinal
            : StringComparer.OrdinalIgnoreCase;
        var plannedPostWriteFiles = new HashSet<string>(pathComparer) { themeCssPath };
        for (int i = 0; i < requestedSystems.Count; i++)
        {
            plannedPostWriteFiles.Add(Path.Combine(stylesDir, requestedSystems[i] + StylesheetSuffix));
        }

        var plannedPostWriteDirs = new HashSet<string>(pathComparer) { stylesDir };
        StylesProjectConfig projectConfig = StylesProjectConfig.Load(
            ws.CoreProjectPath,
            coreDir,
            assumedExistingFiles: plannedPostWriteFiles,
            assumedExistingDirectories: plannedPostWriteDirs,
            forceCaseSensitive: isCaseSensitive);
        if (!projectConfig.IsThemeFileIncluded("ravia.theme.css"))
        {
            if (!noWire)
            {
                await stderr.WriteLineAsync(
                    $"Project '{Path.GetFileName(ws.CoreProjectPath)}' excludes 'ravia.theme.css' from compilation " +
                    "(e.g., <AdditionalFiles Remove=\"ravia.theme.css\" />), so generated RaviaThemeTokens and stylesheet var(--color-*) / var(--spacing-*) tokens would be missing. " +
                    "Remove the <AdditionalFiles Remove=\"ravia.theme.css\" /> exclusion, explicitly include ravia.theme.css in <AdditionalFiles>, or re-run with '--no-wire' to scaffold files without wiring App.cs.").ConfigureAwait(false);
                return 2;
            }

            notes.Add(
                $"Project '{Path.GetFileName(ws.CoreProjectPath)}' currently excludes 'ravia.theme.css' from compilation; re-enable it in <AdditionalFiles> before compiling Styles/*.ravia.css or wiring App.cs.");
        }

        var excludedSystems = new List<string>();
        for (int i = 0; i < requestedSystems.Count; i++)
        {
            string sysName = requestedSystems[i];
            if (!projectConfig.IsStylesheetIncluded($"Styles/{sysName}{StylesheetSuffix}"))
            {
                excludedSystems.Add(sysName);
            }
        }

        if (excludedSystems.Count > 0)
        {
            string excludedList = string.Join(", ", excludedSystems);
            if (!noWire)
            {
                await stderr.WriteLineAsync(
                    $"Project '{Path.GetFileName(ws.CoreProjectPath)}' excludes stylesheet compilation for design system(s): {excludedList} " +
                    "(e.g., EnableDefaultRaviaStylesheetItems=false without matching <RaviaStylesheet Include> / <AdditionalFiles Include>, or an explicit <RaviaStylesheet Remove>). " +
                    "Enable default stylesheet items, include the stylesheets explicitly in the .csproj, or re-run with '--no-wire' to scaffold files without wiring App.cs.").ConfigureAwait(false);
                return 2;
            }

            notes.Add(
                $"Project '{Path.GetFileName(ws.CoreProjectPath)}' currently excludes {excludedList} from stylesheet compilation; add matching <RaviaStylesheet Include> or <AdditionalFiles Include> items before wiring App.cs.");
        }

        // Preflight 4: case-insensitive normalized filename collisions inside Styles/ (RAV093 on case-sensitive FS).
        if (TryFindCaseVariantCollisions(stylesDir, requestedSystems, out List<string> caseCollisions))
        {
            await stderr.WriteLineAsync(
                $"Case-variant stylesheet collision detected in 'Styles/': {string.Join("; ", caseCollisions)}. " +
                "Remove or rename the colliding stylesheet(s) to avoid RAV093 duplicate design system names.").ConfigureAwait(false);
            return 2;
        }

        // Preflight 5: build complete write plan and check exact-match collisions without --force
        // BEFORE reading existing file contents (so locked/unreadable rejected collisions don't fail on read).
        var plannedWrites = new List<PlannedWrite>(2 + requestedSystems.Count);
        var candidateTargets = new List<(string Path, string Content)>(1 + requestedSystems.Count)
        {
            (themeCssPath, StylesTemplates.ThemeCss + "\n"),
        };

        for (int i = 0; i < requestedSystems.Count; i++)
        {
            string sysName = requestedSystems[i];
            string sysPath = Path.Combine(stylesDir, sysName + StylesheetSuffix);
            if (Directory.Exists(sysPath))
            {
                await stderr.WriteLineAsync(
                    $"Cannot create '{sysPath}' because a directory already exists at that path.").ConfigureAwait(false);
                return 2;
            }

            candidateTargets.Add((sysPath, StylesTemplates.GetSystemCss(sysName) + "\n"));
        }

        if (!force)
        {
            var collisions = new List<string>();
            for (int i = 0; i < candidateTargets.Count; i++)
            {
                if (File.Exists(candidateTargets[i].Path))
                {
                    collisions.Add(Path.GetRelativePath(coreDir, candidateTargets[i].Path).Replace('\\', '/'));
                }
            }

            if (collisions.Count > 0)
            {
                await stderr.WriteLineAsync(
                    $"Refusing to overwrite existing styling file(s): {string.Join(", ", collisions)}. Re-run with '--force' to overwrite.").ConfigureAwait(false);
                return 2;
            }
        }

        for (int i = 0; i < candidateTargets.Count; i++)
        {
            (string targetPath, string targetContent) = candidateTargets[i];
            (byte[]? existingBytes, string? readError) = await TryReadExistingBytesSafeAsync(targetPath, ct).ConfigureAwait(false);
            if (readError is not null)
            {
                await stderr.WriteLineAsync(readError).ConfigureAwait(false);
                return 2;
            }

            plannedWrites.Add(new PlannedWrite(
                targetPath,
                targetContent,
                existingBytes is not null ? "overwrite" : "create",
                ExpectedOriginalBytes: existingBytes));
        }

        // Advisory notes.
        if (!string.IsNullOrWhiteSpace(ws.WebProjectPath))
        {
            notes.Add(
                $"Detected sibling Web head '{Path.GetFileName(ws.WebProjectPath)}'. Ensure the Web project references or links ravia.theme.css and Styles/*.ravia.css for Web CSS cascade parity.");
        }

        bool omitsDefault = !requestedSystems.Contains("Default", StringComparer.Ordinal);
        if (omitsDefault)
        {
            notes.Add(
                "Requested --systems omits 'Default'; Ravia.Compiler synthesizes an implicit Default system (registered alongside requested providers). " +
                "Note: cross-system public classes require coverage in every selectable system including Default (RAV096) — add Styles/Default.ravia.css to expose shared public classes.");
        }

        // Preflight 6: prepare & syntax-validate App.cs edit in memory BEFORE writing ANY files to disk.
        if (!noWire)
        {
            byte[]? originalAppBytes = null;
            if (!string.IsNullOrWhiteSpace(ws.AppCsPath))
            {
                (byte[]? readAppBytes, string? appReadError) = await TryReadExistingBytesSafeAsync(ws.AppCsPath, ct).ConfigureAwait(false);
                if (appReadError is not null)
                {
                    await stderr.WriteLineAsync(appReadError).ConfigureAwait(false);
                    return 2;
                }

                originalAppBytes = readAppBytes;
            }
            if (originalAppBytes is null || string.IsNullOrWhiteSpace(ws.AppCsPath))
            {
                notes.Add("No App.cs found in core project; wire UseTheme(...) and UseStyleProviders(...) manually.");
            }
            else
            {
                string rootNs = AddCommand.ReadRootNamespace(ws.CoreProjectPath);
                string originalAppCs = DecodeUtf8Text(originalAppBytes);
                if (StylesAppWiring.TryWireAppCs(
                        originalAppCs,
                        rootNs,
                        requestedSystems,
                        omitsDefault,
                        notes,
                        out string updatedAppCs))
                {
                    plannedWrites.Add(new PlannedWrite(ws.AppCsPath, updatedAppCs, "update", ExpectedOriginalBytes: originalAppBytes));
                }
            }
        }
        else
        {
            notes.Add("Skipped App.cs wiring (--no-wire).");
        }

        ct.ThrowIfCancellationRequested();

        // Commit phase: write atomically with rollback on failure so no half-initialized project is left behind.
        bool modified = false;
        if (dryRun)
        {
            for (int i = 0; i < plannedWrites.Count; i++)
            {
                files.Add(new StylesInitFileEntry(plannedWrites[i].Path, plannedWrites[i].Action));
                modified = true;
            }
        }
        else
        {
            (bool commitOk, bool committedAny) = await CommitPlannedWritesAsync(
                plannedWrites,
                stylesDir,
                files,
                stderr,
                ct,
                onAfterFileWrite: null,
                forceOverwrite: force).ConfigureAwait(false);
            if (!commitOk)
            {
                return 2;
            }

            modified = committedAny;
        }

        var report = new StylesInitReport(
            SchemaVersion: "1.0",
            ProjectPath: ws.CoreProjectPath,
            Systems: requestedSystems,
            DryRun: dryRun,
            Modified: modified,
            Files: files,
            Notes: notes);

        if (asJson)
        {
            string json = JsonSerializer.Serialize(report, RaviaCliJsonContext.Default.StylesInitReport);
            await stdout.WriteLineAsync(json).ConfigureAwait(false);
        }
        else
        {
            await WriteHumanInitOutputAsync(report, coreDir, stdout).ConfigureAwait(false);
        }

        return 0;
    }

    private static bool TryFindCaseVariantCollisions(
        string stylesDir,
        IReadOnlyList<string> requestedSystems,
        out List<string> collisions)
    {
        collisions = new List<string>();
        if (!Directory.Exists(stylesDir))
        {
            return false;
        }

        string[] existingEntries;
        try
        {
            existingEntries = Directory.GetFiles(stylesDir);
        }
        catch
        {
            return false;
        }

        for (int i = 0; i < existingEntries.Length; i++)
        {
            string existingFileName = Path.GetFileName(existingEntries[i]);
            if (!existingFileName.EndsWith(StylesheetSuffix, StringComparison.OrdinalIgnoreCase) ||
                existingFileName.Length <= StylesheetSuffix.Length)
            {
                continue;
            }

            string existingStem = existingFileName[..^StylesheetSuffix.Length];
            string existingNorm = ResolvedStylesheetCatalog.NormalizeSystemName(existingStem);

            for (int r = 0; r < requestedSystems.Count; r++)
            {
                string requested = requestedSystems[r];
                string canonicalFileName = requested + StylesheetSuffix;
                string requestedNorm = ResolvedStylesheetCatalog.NormalizeSystemName(requested);
                if (string.Equals(existingNorm, requestedNorm, StringComparison.Ordinal) &&
                    !string.Equals(existingFileName, canonicalFileName, StringComparison.Ordinal))
                {
                    collisions.Add($"existing 'Styles/{existingFileName}' collides with 'Styles/{canonicalFileName}'");
                }
            }
        }

        return collisions.Count > 0;
    }

    internal static async Task<(bool Succeeded, bool Modified)> CommitPlannedWritesAsync(
        IReadOnlyList<PlannedWrite> plannedWrites,
        string stylesDir,
        List<StylesInitFileEntry> files,
        TextWriter stderr,
        CancellationToken ct,
        Func<string, Task>? onAfterFileWrite = null,
        bool forceOverwrite = false)
    {
        bool stylesDirExistedBefore = Directory.Exists(stylesDir);
        var committedWrites = new List<CommittedWrite>(plannedWrites.Count);
        bool modified = false;
        string? concurrentErrorDetail = null;

        try
        {
            for (int i = 0; i < plannedWrites.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                PlannedWrite plan = plannedWrites[i];
                byte[] newBytes = Utf8NoBom.GetBytes(plan.Content);

                if (plan.IsNew)
                {
                    string? dir = Path.GetDirectoryName(plan.Path);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    FileStream? createStream = null;
                    try
                    {
                        createStream = new FileStream(
                            plan.Path,
                            FileMode.CreateNew,
                            FileAccess.Write,
                            FileShare.None,
                            bufferSize: 4096,
                            useAsync: true);
                    }
                    catch (IOException ex) when (File.Exists(plan.Path))
                    {
                        if (!forceOverwrite)
                        {
                            concurrentErrorDetail =
                                $"Destination file '{plan.Path}' appeared concurrently after preflight. Refusing to overwrite without '--force'. Re-run with '--force' to overwrite ({ex.Message})";
                            throw;
                        }
                    }

                    if (createStream is not null)
                    {
                        bool createCommitted = false;
                        try
                        {
                            await createStream.WriteAsync(newBytes, ct).ConfigureAwait(false);
                            await createStream.FlushAsync(ct).ConfigureAwait(false);
                            committedWrites.Add(new CommittedWrite(plan.Path, OriginalBytes: null, WrittenBytes: newBytes));
                            createCommitted = true;
                        }
                        finally
                        {
                            if (!createCommitted && !OperatingSystem.IsWindows())
                            {
                                TryDeleteFileBestEffort(plan.Path);
                            }

                            await createStream.DisposeAsync().ConfigureAwait(false);
                            if (!createCommitted && OperatingSystem.IsWindows())
                            {
                                TryDeleteFileBestEffort(plan.Path);
                            }
                        }
                    }
                    else
                    {
                        // --force concurrent create fallback: open existing file exclusively and capture its bytes for rollback.
                        await using FileStream overwriteStream = new(
                            plan.Path,
                            FileMode.Open,
                            FileAccess.ReadWrite,
                            FileShare.None,
                            bufferSize: 4096,
                            useAsync: true);
                        byte[] existingBytes = await ReadAllBytesFromStreamAsync(overwriteStream, ct).ConfigureAwait(false);
                        await WriteBytesInPlaceWithRestoreAsync(
                            overwriteStream,
                            plan.Path,
                            existingBytes,
                            newBytes,
                            committedWrites,
                            ct).ConfigureAwait(false);
                    }
                }
                else
                {
                    FileStream updateStream;
                    try
                    {
                        updateStream = new FileStream(
                            plan.Path,
                            FileMode.Open,
                            FileAccess.ReadWrite,
                            FileShare.None,
                            bufferSize: 4096,
                            useAsync: true);
                    }
                    catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                    {
                        concurrentErrorDetail =
                            $"Destination file '{plan.Path}' was deleted after preflight. Refusing to recreate it; re-run 'ravia styles init'.";
                        throw;
                    }

                    await using (updateStream.ConfigureAwait(false))
                    {
                        byte[] currentBytes = await ReadAllBytesFromStreamAsync(updateStream, ct).ConfigureAwait(false);
                        if (plan.ExpectedOriginalBytes is null ||
                            !currentBytes.AsSpan().SequenceEqual(plan.ExpectedOriginalBytes))
                        {
                            concurrentErrorDetail =
                                $"Destination file '{plan.Path}' was modified externally after preflight. Refusing to overwrite intervening changes; re-run 'ravia styles init'.";
                            throw new IOException(concurrentErrorDetail);
                        }

                        await WriteBytesInPlaceWithRestoreAsync(
                            updateStream,
                            plan.Path,
                            plan.ExpectedOriginalBytes,
                            newBytes,
                            committedWrites,
                            ct).ConfigureAwait(false);
                    }
                }

                files.Add(new StylesInitFileEntry(plan.Path, plan.Action));
                modified = true;

                if (onAfterFileWrite is not null)
                {
                    await onAfterFileWrite(plan.Path).ConfigureAwait(false);
                }
            }

            return (true, modified);
        }
        catch (OperationCanceledException)
        {
            List<string> failedRollbacks = RollbackWrites(committedWrites, stylesDir, stylesDirExistedBefore);
            if (failedRollbacks.Count > 0)
            {
                await stderr.WriteLineAsync(FormatCancellationRollbackFailureMessage(failedRollbacks)).ConfigureAwait(false);
            }

            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            List<string> failedRollbacks = RollbackWrites(committedWrites, stylesDir, stylesDirExistedBefore);
            string detail = concurrentErrorDetail ?? ex.Message;
            await stderr.WriteLineAsync(FormatWriteFailureMessage(detail, failedRollbacks)).ConfigureAwait(false);
            return (false, false);
        }
    }

    internal static string FormatCancellationRollbackFailureMessage(IReadOnlyList<string> failedRollbacks) =>
        $"Operation canceled while writing styling files. Rollback could not restore/delete the following path(s): {string.Join("; ", failedRollbacks)}";

    internal static string FormatWriteFailureMessage(string errorMessage, IReadOnlyList<string> failedRollbacks) =>
        failedRollbacks.Count == 0
            ? $"Failed to write styling files (all partial changes were rolled back): {errorMessage}"
            : $"Failed to write styling files: {errorMessage}. Rollback could not restore/delete the following path(s): {string.Join("; ", failedRollbacks)}";

    internal static List<string> RollbackWrites(
        IReadOnlyList<CommittedWrite> committedWrites,
        string stylesDir,
        bool stylesDirExistedBefore)
    {
        var failedRollbackPaths = new List<string>();

        for (int i = committedWrites.Count - 1; i >= 0; i--)
        {
            CommittedWrite entry = committedWrites[i];
            try
            {
                if (entry.WasCreated)
                {
                    FileStream fs;
                    try
                    {
                        fs = new FileStream(entry.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                    }
                    catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                    {
                        continue;
                    }

                    using (fs)
                    {
                        byte[] currentBytes = ReadAllBytesFromStream(fs);
                        if (!currentBytes.AsSpan().SequenceEqual(entry.WrittenBytes))
                        {
                            failedRollbackPaths.Add($"{entry.Path} (externally modified after write; left untouched)");
                            continue;
                        }

                        if (!OperatingSystem.IsWindows())
                        {
                            File.Delete(entry.Path);
                        }
                    }

                    if (OperatingSystem.IsWindows() && File.Exists(entry.Path))
                    {
                        File.Delete(entry.Path);
                    }
                }
                else
                {
                    using var fs = new FileStream(entry.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                    byte[] currentBytes = ReadAllBytesFromStream(fs);
                    if (!currentBytes.AsSpan().SequenceEqual(entry.WrittenBytes))
                    {
                        failedRollbackPaths.Add($"{entry.Path} (externally modified after write; left untouched)");
                        continue;
                    }

                    byte[] original = entry.OriginalBytes!;
                    fs.Seek(0, SeekOrigin.Begin);
                    fs.SetLength(0);
                    fs.Write(original, 0, original.Length);
                    fs.Flush();
                }
            }
            catch (Exception ex)
            {
                string op = entry.WasCreated ? "delete" : "restore";
                failedRollbackPaths.Add($"{entry.Path} ({op} failed: {ex.Message})");
            }
        }

        if (!stylesDirExistedBefore && Directory.Exists(stylesDir))
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(stylesDir).Any())
                {
                    Directory.Delete(stylesDir);
                }
            }
            catch (Exception ex)
            {
                failedRollbackPaths.Add($"{stylesDir} (directory cleanup failed: {ex.Message})");
            }
        }

        return failedRollbackPaths;
    }

    private static async Task WriteBytesInPlaceWithRestoreAsync(
        FileStream stream,
        string path,
        byte[] originalBytes,
        byte[] newBytes,
        List<CommittedWrite> committedWrites,
        CancellationToken ct)
    {
        try
        {
            stream.Seek(0, SeekOrigin.Begin);
            stream.SetLength(0);
            await stream.WriteAsync(newBytes, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
            committedWrites.Add(new CommittedWrite(path, originalBytes, newBytes));
        }
        catch
        {
            try
            {
                stream.Seek(0, SeekOrigin.Begin);
                stream.SetLength(0);
                stream.Write(originalBytes, 0, originalBytes.Length);
                stream.Flush();
            }
            catch
            {
                committedWrites.Add(new CommittedWrite(path, originalBytes, newBytes));
            }

            throw;
        }
    }

    private static async Task<(byte[]? Bytes, string? Error)> TryReadExistingBytesSafeAsync(string path, CancellationToken ct)
    {
        try
        {
            byte[] bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            return (bytes, null);
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return (null, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, $"Cannot read '{path}': {ex.Message}");
        }
    }

    private static string DecodeUtf8Text(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        using var reader = new StreamReader(ms, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static async Task<byte[]> ReadAllBytesFromStreamAsync(FileStream stream, CancellationToken ct)
    {
        stream.Seek(0, SeekOrigin.Begin);
        using var ms = new MemoryStream(stream.Length is > 0 and <= int.MaxValue ? (int)stream.Length : 0);
        await stream.CopyToAsync(ms, ct).ConfigureAwait(false);
        return ms.ToArray();
    }

    private static byte[] ReadAllBytesFromStream(FileStream stream)
    {
        stream.Seek(0, SeekOrigin.Begin);
        using var ms = new MemoryStream(stream.Length is > 0 and <= int.MaxValue ? (int)stream.Length : 0);
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static void TryDeleteFileBestEffort(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup of an incomplete newly created file.
        }
    }

    private static async Task WriteHumanInitOutputAsync(StylesInitReport report, string coreDir, TextWriter stdout)
    {
        string prefix = report.DryRun ? "[dry-run] " : string.Empty;
        await stdout.WriteLineAsync(
            $"{prefix}Initialized Ravia design systems ({string.Join(", ", report.Systems)}) for '{Path.GetFileName(report.ProjectPath)}':").ConfigureAwait(false);
        for (int i = 0; i < report.Files.Count; i++)
        {
            StylesInitFileEntry f = report.Files[i];
            string rel = Path.GetRelativePath(coreDir, f.Path).Replace('\\', '/');
            await stdout.WriteLineAsync($"  [{f.Action}] {rel}").ConfigureAwait(false);
        }

        for (int i = 0; i < report.Notes.Count; i++)
        {
            await stdout.WriteLineAsync($"Note: {report.Notes[i]}").ConfigureAwait(false);
        }
    }

    private static bool TryParseInitArgs(
        IReadOnlyList<string> args,
        out string? projectArg,
        out List<string> systems,
        out bool dryRun,
        out bool force,
        out bool noWire,
        out bool asJson,
        out bool showHelp,
        out string? error)
    {
        projectArg = null;
        systems = new List<string>(StylesTemplates.DefaultSystems);
        dryRun = false;
        force = false;
        noWire = false;
        asJson = false;
        showHelp = false;
        error = null;

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "-h":
                case "--help":
                    showHelp = true;
                    return true;
                case "--dry-run":
                    dryRun = true;
                    break;
                case "--force":
                    force = true;
                    break;
                case "--no-wire":
                    noWire = true;
                    break;
                case "--json":
                    asJson = true;
                    break;
                case "-p":
                case "--project":
                    if (i + 1 >= args.Count)
                    {
                        error = $"Missing value for '{arg}'.";
                        return false;
                    }

                    projectArg = args[++i];
                    break;
                case "--systems":
                    if (i + 1 >= args.Count)
                    {
                        error = "Missing value for '--systems' (expected comma-separated list of default, glass, compact).";
                        return false;
                    }

                    string rawList = args[++i];
                    var parsed = new List<string>();
                    foreach (string part in rawList.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (!StylesTemplates.TryNormalizeSystemName(part, out string canonical))
                        {
                            error = $"Unsupported design system '{part}' for '--systems'. Expected one or more of: default, glass, compact.";
                            return false;
                        }

                        if (!parsed.Contains(canonical, StringComparer.Ordinal))
                        {
                            parsed.Add(canonical);
                        }
                    }

                    if (parsed.Count == 0)
                    {
                        error = "Option '--systems' requires at least one design system (default, glass, compact).";
                        return false;
                    }

                    systems = parsed;
                    break;
                default:
                    error = $"Unknown option '{arg}' for 'ravia styles init'. Run 'ravia styles init --help' for usage.";
                    return false;
            }
        }

        return true;
    }

    private static void WriteRootHelp(TextWriter stdout)
    {
        stdout.WriteLine("Usage: ravia styles <subcommand> [options]");
        stdout.WriteLine();
        stdout.WriteLine("Subcommands:");
        stdout.WriteLine("  init    Scaffold ravia.theme.css, Styles/*.ravia.css design systems, and App.cs appearance wiring");
    }

    private static void WriteInitHelp(TextWriter stdout)
    {
        stdout.WriteLine("Usage: ravia styles init [options]");
        stdout.WriteLine();
        stdout.WriteLine("Scaffold compile-time M16 global styling (ravia.theme.css + Styles/*.ravia.css) into an existing Ravia app.");
        stdout.WriteLine();
        stdout.WriteLine("Options:");
        stdout.WriteLine("  -p, --project <path>      Target .csproj, .slnx, or directory (default: current directory)");
        stdout.WriteLine("      --systems <csv>       Systems to scaffold (default: default,glass,compact)");
        stdout.WriteLine("      --dry-run             Preview changes without writing files");
        stdout.WriteLine("      --force               Overwrite existing styling files or scaffold alongside ravia.theme.json");
        stdout.WriteLine("      --no-wire             Skip wiring UseTheme/UseStyleProviders in App.cs");
        stdout.WriteLine("      --json                Emit camelCase JSON output");
        stdout.WriteLine("  -h, --help                Show this help message");
    }
}
