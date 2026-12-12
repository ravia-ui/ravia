using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

/// <summary>Classification of an edit made to a <c>.ravia</c> or <c>.razor</c> source file.</summary>
internal enum RaviaDiffKind
{
    NoChange,
    StyleClassOnly,
    StructuralChange,
}

/// <summary>Single line-scoped <c>Class="..."</c> edit extracted by <see cref="RaviaClassDiffEngine"/>.</summary>
internal sealed record RaviaClassEdit(
    int Line,
    string BaselineClasses,
    string NewClasses,
    bool IsResettableSubset,
    string? RebuildReason = null);

/// <summary>Diff result returned by <see cref="RaviaClassDiffEngine.Diff"/>.</summary>
internal sealed record RaviaFileDiffResult(
    RaviaDiffKind Kind,
    IReadOnlyList<RaviaClassEdit> Edits,
    bool AllTokensResettable,
    string? Reason = null);

/// <summary>
/// Pure-C#, zero-Roslyn line diff engine classifying <c>.ravia</c>/<c>.razor</c> saves into
/// fast-path resettable <c>Class="..."</c> patches vs. structural edits requiring incremental rebuild.
/// </summary>
internal static class RaviaClassDiffEngine
{
    public static RaviaFileDiffResult Diff(string baselineContent, string updatedContent)
    {
        ArgumentNullException.ThrowIfNull(baselineContent);
        ArgumentNullException.ThrowIfNull(updatedContent);

        string normOld = NormalizeLineEndings(baselineContent);
        string normNew = NormalizeLineEndings(updatedContent);
        if (string.Equals(normOld, normNew, StringComparison.Ordinal))
        {
            return new RaviaFileDiffResult(RaviaDiffKind.NoChange, Array.Empty<RaviaClassEdit>(), AllTokensResettable: true);
        }

        string[] oldLines = normOld.Split('\n');
        string[] newLines = normNew.Split('\n');
        if (oldLines.Length != newLines.Length)
        {
            return new RaviaFileDiffResult(
                RaviaDiffKind.StructuralChange,
                Array.Empty<RaviaClassEdit>(),
                AllTokensResettable: false,
                Reason: "Line count changed.");
        }

        var edits = new List<RaviaClassEdit>();
        bool allResettable = true;
        string? firstReason = null;

        for (int i = 0; i < oldLines.Length; i++)
        {
            if (string.Equals(oldLines[i], newLines[i], StringComparison.Ordinal))
            {
                continue;
            }

            if (!TryExtractPureClassLineEdit(oldLines[i], newLines[i], out string oldClasses, out string newClasses, out string? structuralReason))
            {
                return new RaviaFileDiffResult(
                    RaviaDiffKind.StructuralChange,
                    Array.Empty<RaviaClassEdit>(),
                    AllTokensResettable: false,
                    Reason: structuralReason ?? $"Non-style edit on line {i + 1}.");
            }

            bool resettable = RaviaDiagnosticsAgent.TryBuildResettableSourcePatch(
                oldClasses,
                newClasses,
                out _,
                out _,
                out _,
                out string? patchReason);

            if (!resettable)
            {
                allResettable = false;
                firstReason ??= patchReason;
            }

            edits.Add(new RaviaClassEdit(i + 1, oldClasses, newClasses, resettable, patchReason));
        }

        if (edits.Count == 0)
        {
            return new RaviaFileDiffResult(RaviaDiffKind.NoChange, Array.Empty<RaviaClassEdit>(), AllTokensResettable: true);
        }

        return new RaviaFileDiffResult(
            RaviaDiffKind.StyleClassOnly,
            edits,
            AllTokensResettable: allResettable,
            Reason: firstReason);
    }

    private static bool TryExtractPureClassLineEdit(
        string oldLine,
        string newLine,
        out string oldClasses,
        out string newClasses,
        out string? structuralReason)
    {
        oldClasses = string.Empty;
        newClasses = string.Empty;
        structuralReason = null;

        if (!TryLocateSingleClassAttribute(oldLine, out int oldValStart, out int oldValLen) ||
            !TryLocateSingleClassAttribute(newLine, out int newValStart, out int newValLen))
        {
            structuralReason = "Line does not contain a single static Class=\"...\" attribute.";
            return false;
        }

        // Compare exact prefix and suffix outside the Class="..." attribute value to guarantee zero tag/text/attribute changes.
        ReadOnlySpan<char> oldPrefix = oldLine.AsSpan(0, oldValStart);
        ReadOnlySpan<char> newPrefix = newLine.AsSpan(0, newValStart);
        ReadOnlySpan<char> oldSuffix = oldLine.AsSpan(oldValStart + oldValLen);
        ReadOnlySpan<char> newSuffix = newLine.AsSpan(newValStart + newValLen);

        if (!oldPrefix.SequenceEqual(newPrefix) || !oldSuffix.SequenceEqual(newSuffix))
        {
            structuralReason = "Markup, tag name, or other attributes changed alongside Class.";
            return false;
        }

        oldClasses = oldLine.Substring(oldValStart, oldValLen);
        newClasses = newLine.Substring(newValStart, newValLen);

        if (oldClasses.Contains('@') || newClasses.Contains('@'))
        {
            structuralReason = "Dynamic @(...) expression inside Class attribute requires rebuild.";
            return false;
        }

        return true;
    }

    private static bool TryLocateSingleClassAttribute(string line, out int valueStart, out int valueLength)
    {
        valueStart = -1;
        valueLength = 0;

        int foundCount = 0;
        int pos = 0;
        while (pos < line.Length)
        {
            int idx = line.IndexOf("Class", pos, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                break;
            }

            // Must be preceded by whitespace (an XML attribute boundary, not e.g. `MyClass=`).
            if (idx > 0 && !char.IsWhiteSpace(line[idx - 1]))
            {
                pos = idx + 5;
                continue;
            }

            int cursor = idx + 5;
            while (cursor < line.Length && char.IsWhiteSpace(line[cursor]))
            {
                cursor++;
            }

            if (cursor >= line.Length || line[cursor] != '=')
            {
                pos = idx + 5;
                continue;
            }

            cursor++;
            while (cursor < line.Length && char.IsWhiteSpace(line[cursor]))
            {
                cursor++;
            }

            if (cursor >= line.Length || (line[cursor] != '"' && line[cursor] != '\''))
            {
                return false;
            }

            char quote = line[cursor];
            int start = cursor + 1;
            int end = line.IndexOf(quote, start);
            if (end < 0)
            {
                return false;
            }

            foundCount++;
            if (foundCount > 1)
            {
                return false;
            }

            valueStart = start;
            valueLength = end - start;
            pos = end + 1;
        }

        return foundCount == 1;
    }

    private static string NormalizeLineEndings(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
}
