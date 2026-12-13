using System.Buffers.Binary;
using System.Globalization;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

internal sealed record AnalyzeSizeSectionEntry(
    string SegmentName,
    string SectionName,
    ulong VirtualAddress,
    long SizeBytes);

internal sealed record AnalyzeSizeSymbolEntry(
    string Name,
    string Bucket,
    string SectionName,
    long SizeBytes);

internal sealed record AnalyzeSizeBucketSummary(
    string Bucket,
    long SizeBytes,
    double Percentage,
    int SymbolCount);

internal sealed record AnalyzeSizeAssetEntry(
    string RelativePath,
    string Category,
    long SizeBytes);

internal sealed record AnalyzeSizeMstatSummary(
    string Path,
    int TypeCount,
    int MethodCount,
    int AssemblyRefCount,
    long FileSizeBytes);

internal sealed record AnalyzeSizeReport(
    string SchemaVersion,
    string InputPath,
    string BinaryPath,
    string Format,
    long BinarySizeBytes,
    long TotalBundleSizeBytes,
    bool IsStripped,
    IReadOnlyList<AnalyzeSizeSectionEntry> Sections,
    IReadOnlyList<AnalyzeSizeBucketSummary> Buckets,
    IReadOnlyList<AnalyzeSizeSymbolEntry> TopSymbols,
    IReadOnlyList<AnalyzeSizeAssetEntry> BundleAssets,
    AnalyzeSizeMstatSummary? Mstat,
    IReadOnlyList<string> Hints,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Cross-platform NativeAOT binary size analyzer with primary pure-C# 64-bit Mach-O
/// (<c>LC_SEGMENT_64</c>, <c>section_64</c>, <c>LC_SYMTAB</c>) parsing that clamps every symbol
/// delta strictly to its owning section end address, enriched with <c>nm</c>/<c>size</c>,
/// optional <c>.mstat</c> <see cref="PEReader"/> metadata, and <c>.app</c>/publish bundle walks.
/// </summary>
internal static class AnalyzeSizeAnalyzer
{
    private const uint MachO64Magic = 0xFEEDFACFu;
    private const uint FatMagicBigEndian = 0xCAFEBABEu;
    private const uint FatCigamLittleEndian = 0xBEBAFECAu;
    private const uint CpuTypeArm64 = 0x0100000Cu;
    private const uint CpuTypeX86_64 = 0x01000007u;
    private const uint LcSymtab = 0x02u;
    private const uint LcSegment64 = 0x19u;

    private const string BucketRaviaApp = "Ravia & App";
    private const string BucketRustNative = "Native Rust (ravia_native)";
    private const string BucketDotNetRuntime = ".NET NativeAOT Runtime & BCL";
    private const string BucketSystemOther = "System / C++ / Other";

    private readonly record struct RawSymbol(ulong Address, int SectionOrdinal, string Name);

    private readonly record struct MachOParseResult(
        bool IsMachO,
        string Format,
        List<AnalyzeSizeSectionEntry> Sections,
        List<RawSymbol> Symbols);

    public static async Task<AnalyzeSizeReport> AnalyzeAsync(
        string inputPath,
        string binaryPath,
        string? bundleOrDirRoot,
        string? explicitMstatPath,
        int topCount,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        int effectiveTop = Math.Clamp(topCount, 1, 200);
        long binarySize = new FileInfo(binaryPath).Length;
        var warnings = new List<string>();
        var hints = new List<string>();

        byte[] binaryBytes = await File.ReadAllBytesAsync(binaryPath, ct).ConfigureAwait(false);
        MachOParseResult machO = ParseMachO64(binaryBytes);

        List<AnalyzeSizeSectionEntry> sections = machO.Sections;
        List<AnalyzeSizeSymbolEntry> attributedSymbols = new();
        bool isStripped = false;

        if (machO.IsMachO)
        {
            if (machO.Symbols.Count > 0)
            {
                attributedSymbols = AttributeSymbolsWithSectionClamping(machO.Symbols, sections);
            }
            else
            {
                // Binary may have stripped local symbols; try nm enrichment while still clamping to Mach-O sections.
                List<RawSymbol> nmSyms = await TryRunNmAsync(binaryPath, runner, ct).ConfigureAwait(false);
                if (nmSyms.Count > 0)
                {
                    attributedSymbols = AttributeSymbolsWithSectionClamping(nmSyms, sections);
                }
                else
                {
                    isStripped = true;
                }
            }
        }
        else
        {
            // Non-Mach-O (ELF / PE / other): enrich via nm if available.
            List<RawSymbol> nmSyms = await TryRunNmAsync(binaryPath, runner, ct).ConfigureAwait(false);
            if (nmSyms.Count > 0)
            {
                attributedSymbols = AttributeSymbolsWithoutSections(nmSyms, binarySize);
            }
            else
            {
                isStripped = true;
            }
        }

        // Optional .mstat PEReader inspection (explicit or sibling <binary>.mstat).
        string? mstatPath = explicitMstatPath;
        if (string.IsNullOrWhiteSpace(mstatPath))
        {
            string sibling = binaryPath + ".mstat";
            if (File.Exists(sibling))
            {
                mstatPath = sibling;
            }
        }

        AnalyzeSizeMstatSummary? mstat = null;
        if (!string.IsNullOrWhiteSpace(mstatPath))
        {
            if (File.Exists(mstatPath))
            {
                mstat = TryReadMstat(mstatPath, warnings);
            }
            else
            {
                warnings.Add($"Specified .mstat file not found: '{mstatPath}'.");
            }
        }

        // Walk .app bundle or publish directory assets.
        List<AnalyzeSizeAssetEntry> assets = new();
        long totalBundleSize = binarySize;
        if (!string.IsNullOrWhiteSpace(bundleOrDirRoot) && Directory.Exists(bundleOrDirRoot))
        {
            assets = WalkBundleAssets(bundleOrDirRoot, out totalBundleSize);
        }

        // Bucket aggregation.
        List<AnalyzeSizeBucketSummary> buckets = ComputeBuckets(attributedSymbols, sections, binarySize);
        List<AnalyzeSizeSymbolEntry> topSymbols = attributedSymbols
            .OrderByDescending(static s => s.SizeBytes)
            .ThenBy(static s => s.Name, StringComparer.Ordinal)
            .Take(effectiveTop)
            .ToList();

        // Actionable size-reduction hints.
        BuildHints(binaryPath, binarySize, isStripped, attributedSymbols, assets, hints);

        string format = machO.IsMachO ? machO.Format : DetectNonMachOFormat(binaryBytes);
        return new AnalyzeSizeReport(
            SchemaVersion: "1.0",
            InputPath: inputPath,
            BinaryPath: binaryPath,
            Format: format,
            BinarySizeBytes: binarySize,
            TotalBundleSizeBytes: totalBundleSize,
            IsStripped: isStripped,
            Sections: sections,
            Buckets: buckets,
            TopSymbols: topSymbols,
            BundleAssets: assets,
            Mstat: mstat,
            Hints: hints,
            Warnings: warnings);
    }

    internal static string ClassifySymbolBucket(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return BucketSystemOther;
        }

        if (name.Contains("ravia_native", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("ravia_gpu", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("ravia_context", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("ravia_surface", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("ravia_image", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("wgpu", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("taffy", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("cosmic_text", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("rustybuzz", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("swash", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("resvg", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("zune_", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("core::", StringComparison.Ordinal) ||
            name.Contains("alloc::", StringComparison.Ordinal))
        {
            return BucketRustNative;
        }

        if (name.Contains("Ravia", StringComparison.OrdinalIgnoreCase))
        {
            return BucketRaviaApp;
        }

        if (name.Contains("System_", StringComparison.Ordinal) ||
            name.Contains("System.", StringComparison.Ordinal) ||
            name.Contains("S_P_", StringComparison.Ordinal) ||
            name.Contains("Microsoft_", StringComparison.Ordinal) ||
            name.StartsWith("_Rhp", StringComparison.Ordinal) ||
            name.StartsWith("Rhp", StringComparison.Ordinal) ||
            name.StartsWith("_Rh", StringComparison.Ordinal) ||
            name.Contains("NativeAOT", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("MethodTable", StringComparison.OrdinalIgnoreCase))
        {
            return BucketDotNetRuntime;
        }

        return BucketSystemOther;
    }

    private static MachOParseResult ParseMachO64(ReadOnlySpan<byte> data)
    {
        var sections = new List<AnalyzeSizeSectionEntry>();
        var symbols = new List<RawSymbol>();
        if (data.Length < 32)
        {
            return new MachOParseResult(false, "Unknown", sections, symbols);
        }

        int sliceOffset = 0;
        int sliceLength = data.Length;
        string format = "Mach-O 64-bit";

        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(data[..4]);
        uint magicBe = BinaryPrimitives.ReadUInt32BigEndian(data[..4]);
        if (magicBe == FatMagicBigEndian || magic == FatCigamLittleEndian)
        {
            if (!TrySelectFatSlice(data, out sliceOffset, out sliceLength))
            {
                return new MachOParseResult(false, "Mach-O Fat (no 64-bit slice)", sections, symbols);
            }

            format = "Mach-O 64-bit (Universal slice)";
        }

        if (sliceOffset < 0 || sliceLength < 32 || sliceOffset + sliceLength > data.Length)
        {
            return new MachOParseResult(false, "Unknown", sections, symbols);
        }

        ReadOnlySpan<byte> slice = data.Slice(sliceOffset, sliceLength);
        uint sliceMagic = BinaryPrimitives.ReadUInt32LittleEndian(slice[..4]);
        if (sliceMagic != MachO64Magic)
        {
            return new MachOParseResult(false, "Unknown", sections, symbols);
        }

        uint cpuType = BinaryPrimitives.ReadUInt32LittleEndian(slice.Slice(4, 4));
        string arch = cpuType == CpuTypeArm64 ? "arm64" : cpuType == CpuTypeX86_64 ? "x86_64" : $"cpu=0x{cpuType:X}";
        format = $"{format} ({arch})";

        uint ncmds = BinaryPrimitives.ReadUInt32LittleEndian(slice.Slice(16, 4));
        uint sizeofcmds = BinaryPrimitives.ReadUInt32LittleEndian(slice.Slice(20, 4));
        int cursor = 32;
        int endCmds = (int)Math.Min((long)slice.Length, 32L + sizeofcmds);

        uint symoff = 0;
        uint nsyms = 0;
        uint stroff = 0;
        uint strsize = 0;

        for (uint c = 0; c < ncmds && cursor + 8 <= endCmds; c++)
        {
            uint cmd = BinaryPrimitives.ReadUInt32LittleEndian(slice.Slice(cursor, 4));
            uint cmdsize = BinaryPrimitives.ReadUInt32LittleEndian(slice.Slice(cursor + 4, 4));
            if (cmdsize < 8 || cursor + cmdsize > slice.Length)
            {
                break;
            }

            if (cmd == LcSegment64 && cmdsize >= 72)
            {
                string segName = ReadNullTerminatedAscii(slice.Slice(cursor + 8, 16));
                uint nsects = BinaryPrimitives.ReadUInt32LittleEndian(slice.Slice(cursor + 64, 4));
                int sectCursor = cursor + 72;
                for (uint s = 0; s < nsects && sectCursor + 80 <= cursor + cmdsize; s++)
                {
                    string sectName = ReadNullTerminatedAscii(slice.Slice(sectCursor, 16));
                    string sectSegName = ReadNullTerminatedAscii(slice.Slice(sectCursor + 16, 16));
                    ulong addr = BinaryPrimitives.ReadUInt64LittleEndian(slice.Slice(sectCursor + 32, 8));
                    ulong size = BinaryPrimitives.ReadUInt64LittleEndian(slice.Slice(sectCursor + 40, 8));
                    sections.Add(new AnalyzeSizeSectionEntry(
                        string.IsNullOrEmpty(sectSegName) ? segName : sectSegName,
                        sectName,
                        addr,
                        (long)Math.Min(size, (ulong)long.MaxValue)));
                    sectCursor += 80;
                }
            }
            else if (cmd == LcSymtab && cmdsize >= 24)
            {
                symoff = BinaryPrimitives.ReadUInt32LittleEndian(slice.Slice(cursor + 8, 4));
                nsyms = BinaryPrimitives.ReadUInt32LittleEndian(slice.Slice(cursor + 12, 4));
                stroff = BinaryPrimitives.ReadUInt32LittleEndian(slice.Slice(cursor + 16, 4));
                strsize = BinaryPrimitives.ReadUInt32LittleEndian(slice.Slice(cursor + 20, 4));
            }

            cursor += (int)cmdsize;
        }

        if (nsyms > 0 && symoff > 0 && stroff > 0 &&
            (long)symoff + ((long)nsyms * 16L) <= slice.Length &&
            (long)stroff + strsize <= slice.Length)
        {
            ReadOnlySpan<byte> strTab = slice.Slice((int)stroff, (int)strsize);
            int symPos = (int)symoff;
            for (uint i = 0; i < nsyms; i++, symPos += 16)
            {
                uint nStrx = BinaryPrimitives.ReadUInt32LittleEndian(slice.Slice(symPos, 4));
                byte nType = slice[symPos + 4];
                byte nSect = slice[symPos + 5];
                ulong nValue = BinaryPrimitives.ReadUInt64LittleEndian(slice.Slice(symPos + 8, 8));

                // Skip STAB debug symbols (nType & 0xE0 != 0) and non-section symbols ((nType & 0x0E) != 0x0E).
                if ((nType & 0xE0) != 0 || (nType & 0x0E) != 0x0E || nSect == 0)
                {
                    continue;
                }

                if (nStrx >= strTab.Length)
                {
                    continue;
                }

                string symName = ReadNullTerminatedAscii(strTab[(int)nStrx..]);
                if (symName.Length == 0)
                {
                    continue;
                }

                symbols.Add(new RawSymbol(nValue, nSect, symName));
            }
        }

        return new MachOParseResult(true, format, sections, symbols);
    }

    private static bool TrySelectFatSlice(ReadOnlySpan<byte> data, out int offset, out int size)
    {
        offset = 0;
        size = 0;
        if (data.Length < 8)
        {
            return false;
        }

        uint nfat = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(4, 4));
        if (nfat == 0 || nfat > 32 || 8 + (nfat * 20) > data.Length)
        {
            return false;
        }

        int bestPriority = -1;
        for (uint i = 0; i < nfat; i++)
        {
            int pos = 8 + ((int)i * 20);
            uint cpuType = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(pos, 4));
            uint sliceOff = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(pos + 8, 4));
            uint sliceSz = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(pos + 12, 4));
            ulong sliceEnd = (ulong)sliceOff + sliceSz;
            if (sliceSz < 32u || sliceEnd > (ulong)data.Length || sliceOff > int.MaxValue || sliceSz > int.MaxValue)
            {
                continue;
            }

            int priority = cpuType == CpuTypeArm64 ? 3 : cpuType == CpuTypeX86_64 ? 2 : 1;
            if (priority > bestPriority)
            {
                bestPriority = priority;
                offset = (int)sliceOff;
                size = (int)sliceSz;
            }
        }

        return bestPriority >= 0;
    }

    private static List<AnalyzeSizeSymbolEntry> AttributeSymbolsWithSectionClamping(
        List<RawSymbol> rawSymbols,
        List<AnalyzeSizeSectionEntry> sections)
    {
        // Group symbols into their exact owning section_64 so deltas NEVER cross section boundaries!
        var bySection = new Dictionary<int, List<RawSymbol>>();
        for (int i = 0; i < rawSymbols.Count; i++)
        {
            RawSymbol sym = rawSymbols[i];
            int sectIdx = ResolveOwningSectionIndex(sym, sections);
            if (sectIdx < 0)
            {
                continue;
            }

            if (!bySection.TryGetValue(sectIdx, out List<RawSymbol>? list))
            {
                list = new List<RawSymbol>();
                bySection[sectIdx] = list;
            }

            list.Add(sym);
        }

        var results = new List<AnalyzeSizeSymbolEntry>(rawSymbols.Count);
        foreach (KeyValuePair<int, List<RawSymbol>> kvp in bySection)
        {
            AnalyzeSizeSectionEntry sec = sections[kvp.Key];
            ulong secEnd = SaturatingAdd(sec.VirtualAddress, (ulong)Math.Max(0L, sec.SizeBytes));
            List<RawSymbol> list = kvp.Value;
            list.Sort(static (a, b) =>
            {
                int cmp = a.Address.CompareTo(b.Address);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.Name, b.Name);
            });

            string qualifiedSection = $"{sec.SegmentName},{sec.SectionName}";
            for (int i = 0; i < list.Count; i++)
            {
                // Skip duplicate alias symbols sharing an identical address so byte spans are never double-counted.
                if (i > 0 && list[i].Address == list[i - 1].Address)
                {
                    continue;
                }

                ulong start = list[i].Address;
                if (start >= secEnd)
                {
                    continue;
                }

                ulong end = secEnd;
                for (int j = i + 1; j < list.Count; j++)
                {
                    if (list[j].Address > start)
                    {
                        end = Math.Min(secEnd, list[j].Address);
                        break;
                    }
                }

                long size = (long)Math.Min(end - start, (ulong)Math.Max(0L, sec.SizeBytes));
                if (size > 0)
                {
                    results.Add(new AnalyzeSizeSymbolEntry(
                        list[i].Name,
                        ClassifySymbolBucket(list[i].Name),
                        qualifiedSection,
                        size));
                }
            }
        }

        return results;
    }

    private static int ResolveOwningSectionIndex(RawSymbol sym, List<AnalyzeSizeSectionEntry> sections)
    {
        if (sym.SectionOrdinal >= 1 && sym.SectionOrdinal <= sections.Count)
        {
            AnalyzeSizeSectionEntry s = sections[sym.SectionOrdinal - 1];
            ulong end = SaturatingAdd(s.VirtualAddress, (ulong)Math.Max(0L, s.SizeBytes));
            if (sym.Address >= s.VirtualAddress && sym.Address < end)
            {
                return sym.SectionOrdinal - 1;
            }
        }

        for (int i = 0; i < sections.Count; i++)
        {
            AnalyzeSizeSectionEntry s = sections[i];
            ulong end = SaturatingAdd(s.VirtualAddress, (ulong)Math.Max(0L, s.SizeBytes));
            if (sym.Address >= s.VirtualAddress && sym.Address < end)
            {
                return i;
            }
        }

        return -1;
    }

    private static ulong SaturatingAdd(ulong a, ulong b) =>
        ulong.MaxValue - a < b ? ulong.MaxValue : a + b;

    private static List<AnalyzeSizeSymbolEntry> AttributeSymbolsWithoutSections(List<RawSymbol> rawSymbols, long binarySize)
    {
        rawSymbols.Sort(static (a, b) =>
        {
            int cmp = a.Address.CompareTo(b.Address);
            return cmp != 0 ? cmp : string.CompareOrdinal(a.Name, b.Name);
        });
        var results = new List<AnalyzeSizeSymbolEntry>(rawSymbols.Count);
        for (int i = 0; i < rawSymbols.Count; i++)
        {
            if (i > 0 && rawSymbols[i].Address == rawSymbols[i - 1].Address)
            {
                continue;
            }

            ulong start = rawSymbols[i].Address;
            long size = 0L;
            for (int j = i + 1; j < rawSymbols.Count; j++)
            {
                if (rawSymbols[j].Address > start)
                {
                    size = (long)Math.Min(rawSymbols[j].Address - start, (ulong)Math.Max(0L, binarySize));
                    break;
                }
            }

            // Clamp huge inter-segment gaps on non-Mach-O binaries to 16 MiB heuristic.
            if (size > 0 && size <= 16L * 1024L * 1024L)
            {
                results.Add(new AnalyzeSizeSymbolEntry(
                    rawSymbols[i].Name,
                    ClassifySymbolBucket(rawSymbols[i].Name),
                    "(unknown)",
                    size));
            }
        }

        return results;
    }

    private static async Task<List<RawSymbol>> TryRunNmAsync(
        string binaryPath,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        var list = new List<RawSymbol>();
        ProcessCommandResult res = await runner.RunAsync("nm", ["-n", "--defined-only", binaryPath], ct).ConfigureAwait(false);
        if (res.ExitCode != 0 || string.IsNullOrWhiteSpace(res.StandardOutput))
        {
            return list;
        }

        using var reader = new StringReader(res.StandardOutput);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            string trimmed = line.Trim();
            if (trimmed.Length < 4)
            {
                continue;
            }

            int sp1 = trimmed.IndexOf(' ');
            if (sp1 <= 0 || sp1 + 2 >= trimmed.Length)
            {
                continue;
            }

            if (!ulong.TryParse(trimmed.AsSpan(0, sp1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong addr))
            {
                continue;
            }

            int restIdx = sp1 + 1;
            while (restIdx < trimmed.Length && trimmed[restIdx] == ' ') restIdx++;
            if (restIdx + 2 >= trimmed.Length) continue;
            int sp2 = trimmed.IndexOf(' ', restIdx);
            if (sp2 < 0 || sp2 + 1 >= trimmed.Length) continue;
            string name = trimmed[(sp2 + 1)..].Trim();
            if (name.Length > 0)
            {
                list.Add(new RawSymbol(addr, 0, name));
            }
        }

        return list;
    }

    private static AnalyzeSizeMstatSummary? TryReadMstat(string mstatPath, List<string> warnings)
    {
        try
        {
            long fileLen = new FileInfo(mstatPath).Length;
            using FileStream fs = File.OpenRead(mstatPath);
            using var peReader = new PEReader(fs);
            if (!peReader.HasMetadata)
            {
                warnings.Add($"File '{mstatPath}' does not contain readable ECMA-335 .mstat metadata.");
                return null;
            }

            MetadataReader md = peReader.GetMetadataReader();
            return new AnalyzeSizeMstatSummary(
                mstatPath,
                md.TypeDefinitions.Count,
                md.MethodDefinitions.Count,
                md.AssemblyReferences.Count,
                fileLen);
        }
        catch (Exception ex) when (ex is BadImageFormatException or IOException)
        {
            warnings.Add($"Failed to read .mstat metadata '{mstatPath}': {ex.Message}");
            return null;
        }
    }

    private static List<AnalyzeSizeAssetEntry> WalkBundleAssets(string rootDir, out long totalBytes)
    {
        var entries = new List<AnalyzeSizeAssetEntry>();
        totalBytes = 0L;
        string[] files = Directory.GetFiles(rootDir, "*", SearchOption.AllDirectories);
        Array.Sort(files, StringComparer.Ordinal);

        for (int i = 0; i < files.Length; i++)
        {
            string file = files[i];
            long len = new FileInfo(file).Length;
            totalBytes += len;
            string rel = Path.GetRelativePath(rootDir, file).Replace('\\', '/');
            string ext = Path.GetExtension(file).ToLowerInvariant();
            string cat = ext switch
            {
                ".dylib" or ".so" or ".dll" or ".a" => "Native/Library",
                ".png" or ".jpg" or ".jpeg" or ".webp" or ".svg" or ".icns" => "Image/Icon",
                ".ttf" or ".otf" or ".woff2" => "Font",
                ".plist" or ".json" or ".xml" => "Metadata",
                _ => "Binary/Other",
            };
            entries.Add(new AnalyzeSizeAssetEntry(rel, cat, len));
        }

        entries.Sort(static (a, b) =>
        {
            int cmp = b.SizeBytes.CompareTo(a.SizeBytes);
            return cmp != 0 ? cmp : string.CompareOrdinal(a.RelativePath, b.RelativePath);
        });
        return entries;
    }

    private static List<AnalyzeSizeBucketSummary> ComputeBuckets(
        List<AnalyzeSizeSymbolEntry> symbols,
        List<AnalyzeSizeSectionEntry> sections,
        long binarySize)
    {
        var totals = new Dictionary<string, (long Bytes, int Count)>(StringComparer.Ordinal)
        {
            [BucketRaviaApp] = (0L, 0),
            [BucketRustNative] = (0L, 0),
            [BucketDotNetRuntime] = (0L, 0),
            [BucketSystemOther] = (0L, 0),
        };

        long attributedTotal = 0L;
        for (int i = 0; i < symbols.Count; i++)
        {
            AnalyzeSizeSymbolEntry sym = symbols[i];
            (long bytes, int count) = totals[sym.Bucket];
            totals[sym.Bucket] = (bytes + sym.SizeBytes, count + 1);
            attributedTotal += sym.SizeBytes;
        }

        if (attributedTotal == 0L && sections.Count > 0)
        {
            long secSum = 0L;
            for (int i = 0; i < sections.Count; i++)
            {
                secSum += Math.Max(0L, sections[i].SizeBytes);
            }

            totals[BucketSystemOther] = (secSum > 0 ? secSum : binarySize, 0);
            attributedTotal = secSum > 0 ? secSum : binarySize;
        }

        double denom = Math.Max(1.0, attributedTotal);
        return totals
            .Select(kvp => new AnalyzeSizeBucketSummary(
                kvp.Key,
                kvp.Value.Bytes,
                Math.Round((kvp.Value.Bytes / denom) * 100.0, 2),
                kvp.Value.Count))
            .OrderByDescending(static b => b.SizeBytes)
            .ToList();
    }

    private static void BuildHints(
        string binaryPath,
        long binarySize,
        bool isStripped,
        List<AnalyzeSizeSymbolEntry> symbols,
        List<AnalyzeSizeAssetEntry> assets,
        List<string> hints)
    {
        bool hasDiagnosticsSymbol = symbols.Any(static s =>
            s.Name.Contains("Ravia_Diagnostics", StringComparison.OrdinalIgnoreCase) ||
            s.Name.Contains("RaviaDiagnosticsAgent", StringComparison.OrdinalIgnoreCase));
        bool hasDiagnosticsAsset = assets.Any(static a =>
            a.RelativePath.Contains("Ravia.Diagnostics", StringComparison.OrdinalIgnoreCase));
        if (hasDiagnosticsSymbol || hasDiagnosticsAsset)
        {
            hints.Add("WARNING: Ravia.Diagnostics appears in this output. Ensure Release builds omit Ravia.Diagnostics (Ravia.Diagnostics.IsSupported=false) for 0 B overhead.");
        }

        int nativeDylibCount = assets.Count(static a =>
            a.RelativePath.EndsWith("libravia_native.dylib", StringComparison.OrdinalIgnoreCase) ||
            a.RelativePath.EndsWith("libravia_native.so", StringComparison.OrdinalIgnoreCase));
        if (nativeDylibCount > 1)
        {
            hints.Add($"Duplicate native core libraries detected ({nativeDylibCount} copies of libravia_native). Deduplicate sidecar copies in Contents/MacOS and Contents/Frameworks.");
        }

        bool hasIcuOrGlobalization = symbols.Any(static s =>
            s.Name.Contains("Globalization", StringComparison.OrdinalIgnoreCase) ||
            s.Name.Contains("icu", StringComparison.OrdinalIgnoreCase));
        if (hasIcuOrGlobalization)
        {
            hints.Add("Set <InvariantGlobalization>true</InvariantGlobalization> if full ICU culture tables are not required.");
        }

        if (!isStripped && binarySize >= 512 * 1024 && !binaryPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            hints.Add("Enable <StripSymbols>true</StripSymbols> (and <OptimizationPreference>Size</OptimizationPreference>) for smaller Release NativeAOT binaries.");
        }

        AnalyzeSizeAssetEntry? largeAsset = assets.FirstOrDefault(static a =>
            a.Category is "Image/Icon" or "Font" && a.SizeBytes >= 1024 * 1024);
        if (largeAsset is not null)
        {
            hints.Add($"Large bundled asset '{largeAsset.RelativePath}' ({largeAsset.SizeBytes / (1024.0 * 1024.0):F2} MiB). Consider WebP/subsetting.");
        }
    }

    private static string DetectNonMachOFormat(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 4 && data[0] == 0x7F && data[1] == (byte)'E' && data[2] == (byte)'L' && data[3] == (byte)'F')
        {
            return "ELF";
        }

        if (data.Length >= 2 && data[0] == (byte)'M' && data[1] == (byte)'Z')
        {
            return "PE/COFF";
        }

        return "Raw Binary";
    }

    private static string ReadNullTerminatedAscii(ReadOnlySpan<byte> bytes)
    {
        int len = bytes.IndexOf((byte)0);
        if (len < 0)
        {
            len = bytes.Length;
        }

        return len == 0 ? string.Empty : Encoding.ASCII.GetString(bytes[..len]);
    }
}
