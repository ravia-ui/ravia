using System.Buffers.Binary;
using System.Text;
using Ravia.Diagnostics;

namespace Ravia.Cli.Commands;

internal static partial class MacOsMachOAndFrameworks
{
    private const uint MachO64Magic = 0xFEEDFACF;
    private const uint FatMagic32 = 0xCAFEBABE;
    private const uint FatMagic64 = 0xCAFEBABF;
    private const uint CpuTypeArm64 = 0x0100000C;
    private const uint LcSymtab = 0x2;
    private const uint LcDysymtab = 0xB;
    private const uint LcSegment64 = 0x19;
    private const uint LcCodeSignature = 0x1D;
    private const uint LcDyldInfo = 0x22;
    private const uint LcDyldInfoOnly = 0x80000022;

    internal static async Task AlignMachO64LinkeditStroffAsync(
        string binaryPath,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        if (!File.Exists(binaryPath))
        {
            return;
        }

        byte[] raw = File.ReadAllBytes(binaryPath);
        if (raw.Length < 32)
        {
            return;
        }

        uint bigMagic = BinaryPrimitives.ReadUInt32BigEndian(raw.AsSpan(0, 4));
        if (bigMagic is FatMagic32 or FatMagic64)
        {
            await AlignFatMachO64Async(binaryPath, raw, runner, ct).ConfigureAwait(false);
            return;
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(0, 4)) != MachO64Magic)
        {
            return;
        }

        MachOLinkeditLayout layout = ParseMachOLinkeditLayout(raw);
        if (!layout.IsValid || layout.Stroff % 8 == 0)
        {
            return;
        }

        if (layout.HasCodeSignature)
        {
            await RemoveCodeSignatureAsync(binaryPath, runner, ct).ConfigureAwait(false);
            raw = File.ReadAllBytes(binaryPath);
            layout = ParseMachOLinkeditLayout(raw);
            if (!layout.IsValid || layout.Stroff % 8 == 0)
            {
                return;
            }
        }

        byte[] aligned = AlignThinMachO64Slice(raw, layout, binaryPath);
        WriteFileAtomicallyPreservingMode(binaryPath, aligned);
    }

    private static async Task AlignFatMachO64Async(
        string binaryPath,
        byte[] raw,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        if (!TryParseFatSlices(raw, out bool isFat64, out List<FatSliceEntry> slices))
        {
            return;
        }

        if (!AnyFatSliceNeedsAlignment(raw, slices, out bool anyHasCodeSig))
        {
            return;
        }

        if (anyHasCodeSig)
        {
            await RemoveCodeSignatureAsync(binaryPath, runner, ct).ConfigureAwait(false);
            raw = File.ReadAllBytes(binaryPath);
            if (!TryParseFatSlices(raw, out isFat64, out slices) ||
                !AnyFatSliceNeedsAlignment(raw, slices, out _))
            {
                return;
            }
        }

        int entrySize = isFat64 ? 32 : 20;
        ulong headerEnd = 8UL + ((ulong)slices.Count * (ulong)entrySize);
        var alignedSlices = new List<(FatSliceEntry Entry, byte[] Bytes)>(slices.Count);

        for (int i = 0; i < slices.Count; i++)
        {
            FatSliceEntry entry = slices[i];
            ReadOnlySpan<byte> sliceSpan = raw.AsSpan((int)entry.Offset, (int)entry.Size);
            byte[] sliceBytes;
            if (sliceSpan.Length >= 32 &&
                BinaryPrimitives.ReadUInt32LittleEndian(sliceSpan[..4]) == MachO64Magic)
            {
                MachOLinkeditLayout layout = ParseMachOLinkeditLayout(sliceSpan);
                sliceBytes = layout.IsValid && layout.Stroff % 8 != 0
                    ? AlignThinMachO64Slice(sliceSpan, layout, binaryPath)
                    : sliceSpan.ToArray();
            }
            else
            {
                sliceBytes = sliceSpan.ToArray();
            }

            alignedSlices.Add((entry, sliceBytes));
        }

        // Preserve original offset order while repacking with exact 1 << align boundaries
        alignedSlices.Sort(static (a, b) => a.Entry.Offset.CompareTo(b.Entry.Offset));
        var newOffsets = new ulong[alignedSlices.Count];
        ulong cursor = headerEnd;
        for (int i = 0; i < alignedSlices.Count; i++)
        {
            uint shift = Math.Min(alignedSlices[i].Entry.Align, 20u);
            ulong alignBytes = 1UL << (int)shift;
            cursor = ((cursor + alignBytes - 1UL) / alignBytes) * alignBytes;
            newOffsets[i] = cursor;
            cursor += (ulong)alignedSlices[i].Bytes.Length;
        }

        if (cursor > int.MaxValue || (!isFat64 && cursor > uint.MaxValue))
        {
            throw new InvalidOperationException($"Repacked universal Mach-O binary '{binaryPath}' exceeds supported size.");
        }

        byte[] output = new byte[(int)cursor];
        BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(0, 4), isFat64 ? FatMagic64 : FatMagic32);
        BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(4, 4), (uint)alignedSlices.Count);

        for (int i = 0; i < alignedSlices.Count; i++)
        {
            FatSliceEntry entry = alignedSlices[i].Entry;
            byte[] data = alignedSlices[i].Bytes;
            ulong newOff = newOffsets[i];
            int hdrPos = 8 + (i * entrySize);

            BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(hdrPos, 4), entry.CpuType);
            BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(hdrPos + 4, 4), entry.CpuSubType);
            if (isFat64)
            {
                BinaryPrimitives.WriteUInt64BigEndian(output.AsSpan(hdrPos + 8, 8), newOff);
                BinaryPrimitives.WriteUInt64BigEndian(output.AsSpan(hdrPos + 16, 8), (ulong)data.Length);
                BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(hdrPos + 24, 4), entry.Align);
                BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(hdrPos + 28, 4), 0u);
            }
            else
            {
                BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(hdrPos + 8, 4), (uint)newOff);
                BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(hdrPos + 12, 4), (uint)data.Length);
                BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(hdrPos + 16, 4), entry.Align);
            }

            Buffer.BlockCopy(data, 0, output, (int)newOff, data.Length);
        }

        WriteFileAtomicallyPreservingMode(binaryPath, output);
    }

    private static bool TryParseFatSlices(ReadOnlySpan<byte> raw, out bool isFat64, out List<FatSliceEntry> slices)
    {
        slices = new List<FatSliceEntry>();
        isFat64 = false;
        if (raw.Length < 8)
        {
            return false;
        }

        uint magic = BinaryPrimitives.ReadUInt32BigEndian(raw[..4]);
        if (magic != FatMagic32 && magic != FatMagic64)
        {
            return false;
        }

        isFat64 = magic == FatMagic64;
        uint count = BinaryPrimitives.ReadUInt32BigEndian(raw.Slice(4, 4));
        int entrySize = isFat64 ? 32 : 20;
        if (count == 0 || count > 64 || 8UL + ((ulong)count * (ulong)entrySize) > (ulong)raw.Length)
        {
            return false;
        }

        for (uint i = 0; i < count; i++)
        {
            int pos = 8 + ((int)i * entrySize);
            uint cpuType = BinaryPrimitives.ReadUInt32BigEndian(raw.Slice(pos, 4));
            uint cpuSubType = BinaryPrimitives.ReadUInt32BigEndian(raw.Slice(pos + 4, 4));
            ulong offset;
            ulong size;
            uint align;
            if (isFat64)
            {
                offset = BinaryPrimitives.ReadUInt64BigEndian(raw.Slice(pos + 8, 8));
                size = BinaryPrimitives.ReadUInt64BigEndian(raw.Slice(pos + 16, 8));
                align = BinaryPrimitives.ReadUInt32BigEndian(raw.Slice(pos + 24, 4));
            }
            else
            {
                offset = BinaryPrimitives.ReadUInt32BigEndian(raw.Slice(pos + 8, 4));
                size = BinaryPrimitives.ReadUInt32BigEndian(raw.Slice(pos + 12, 4));
                align = BinaryPrimitives.ReadUInt32BigEndian(raw.Slice(pos + 16, 4));
            }

            if (offset > (ulong)raw.Length || size > (ulong)raw.Length - offset || offset > int.MaxValue || size > int.MaxValue)
            {
                return false;
            }

            slices.Add(new FatSliceEntry(cpuType, cpuSubType, offset, size, align));
        }

        return true;
    }

    private static bool AnyFatSliceNeedsAlignment(
        ReadOnlySpan<byte> raw,
        List<FatSliceEntry> slices,
        out bool anyHasCodeSignature)
    {
        bool needsAlign = false;
        anyHasCodeSignature = false;
        for (int i = 0; i < slices.Count; i++)
        {
            ReadOnlySpan<byte> slice = raw.Slice((int)slices[i].Offset, (int)slices[i].Size);
            if (slice.Length >= 32 && BinaryPrimitives.ReadUInt32LittleEndian(slice[..4]) == MachO64Magic)
            {
                MachOLinkeditLayout layout = ParseMachOLinkeditLayout(slice);
                if (layout.IsValid && layout.Stroff % 8 != 0)
                {
                    needsAlign = true;
                    if (layout.HasCodeSignature)
                    {
                        anyHasCodeSignature = true;
                    }
                }
            }
        }

        return needsAlign;
    }

    private static byte[] AlignThinMachO64Slice(
        ReadOnlySpan<byte> raw,
        MachOLinkeditLayout layout,
        string binaryPath)
    {
        uint pad = (8 - (layout.Stroff % 8)) % 8;
        ulong linkeditEnd = layout.LinkeditFileoff + layout.LinkeditFilesize;
        ulong strEnd = (ulong)layout.Stroff + layout.Strsize;
        if (layout.OtherEnd > layout.Stroff ||
            layout.Stroff < layout.LinkeditFileoff ||
            strEnd > linkeditEnd ||
            linkeditEnd > (ulong)raw.Length)
        {
            throw new InvalidOperationException(
                $"Unexpected Mach-O LINKEDIT layout in '{binaryPath}' (otherEnd={layout.OtherEnd}, stroff={layout.Stroff}, strsize={layout.Strsize}, linkeditEnd={linkeditEnd}, len={raw.Length}).");
        }

        for (int i = (int)strEnd; i < raw.Length; i++)
        {
            if (raw[i] != 0)
            {
                throw new InvalidOperationException($"Non-zero trailing data after LC_SYMTAB string pool in '{binaryPath}'.");
            }
        }

        byte[] aligned = new byte[raw.Length + pad];
        raw[..(int)layout.Stroff].CopyTo(aligned);
        raw[(int)layout.Stroff..].CopyTo(aligned.AsSpan((int)(layout.Stroff + pad)));

        BinaryPrimitives.WriteUInt32LittleEndian(aligned.AsSpan(layout.SymtabPos + 16, 4), layout.Stroff + pad);

        ulong newFilesize = layout.LinkeditFilesize + pad;
        ulong pageSize = layout.CpuType == CpuTypeArm64 ? 0x4000UL : 0x1000UL;
        ulong roundedVmsize = ((newFilesize + pageSize - 1) / pageSize) * pageSize;
        ulong newVmsize = Math.Max(layout.LinkeditVmsize, roundedVmsize);

        BinaryPrimitives.WriteUInt64LittleEndian(aligned.AsSpan(layout.LinkeditPos + 24, 8), layout.LinkeditVmaddr);
        BinaryPrimitives.WriteUInt64LittleEndian(aligned.AsSpan(layout.LinkeditPos + 32, 8), newVmsize);
        BinaryPrimitives.WriteUInt64LittleEndian(aligned.AsSpan(layout.LinkeditPos + 40, 8), layout.LinkeditFileoff);
        BinaryPrimitives.WriteUInt64LittleEndian(aligned.AsSpan(layout.LinkeditPos + 48, 8), newFilesize);

        return aligned;
    }

    private static async Task RemoveCodeSignatureAsync(
        string binaryPath,
        IProcessCommandRunner runner,
        CancellationToken ct)
    {
        ProcessCommandResult rmRes = await runner.RunAsync("codesign", ["--remove-signature", binaryPath], ct).ConfigureAwait(false);
        if (rmRes.ExitCode != 0)
        {
            throw new InvalidOperationException($"'codesign --remove-signature' failed on '{binaryPath}': {rmRes.StandardError.Trim()}");
        }
    }

    private static void WriteFileAtomicallyPreservingMode(string binaryPath, byte[] bytes)
    {
        string tmpPath = $"{binaryPath}.align.tmp.{Guid.NewGuid():N}";
        File.WriteAllBytes(tmpPath, bytes);
        MacOsBundleBuilder.PreserveUnixFileMode(binaryPath, tmpPath);
        File.Move(tmpPath, binaryPath, overwrite: true);
    }

    private static MachOLinkeditLayout ParseMachOLinkeditLayout(ReadOnlySpan<byte> buf)
    {
        if (buf.Length < 32)
        {
            return default;
        }

        uint cpuType = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(4, 4));
        uint ncmds = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(16, 4));
        uint sizeofcmds = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(20, 4));
        ulong cmdsEnd = 32UL + sizeofcmds;
        if (cmdsEnd > (ulong)buf.Length)
        {
            return default;
        }

        int off = 32;
        bool hasSymtab = false;
        int symtabPos = 0;
        uint stroff = 0;
        uint strsize = 0;
        bool hasLinkedit = false;
        int linkeditPos = 0;
        ulong vmaddr = 0, vmsize = 0, fileoff = 0, filesize = 0;
        ulong maxNonLinkeditEnd = 0;
        bool hasCodesig = false;
        ulong otherEnd = 0;

        for (uint i = 0; i < ncmds; i++)
        {
            if ((ulong)off + 8UL > cmdsEnd)
            {
                return default;
            }

            uint cmd = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(off, 4));
            uint cmdsize = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(off + 4, 4));
            if (cmdsize < 8 || (ulong)off + cmdsize > cmdsEnd)
            {
                return default;
            }

            if (cmd == LcSymtab && cmdsize >= 24)
            {
                hasSymtab = true;
                symtabPos = off;
                uint symoff = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(off + 8, 4));
                uint nsyms = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(off + 12, 4));
                stroff = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(off + 16, 4));
                strsize = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(off + 20, 4));
                if (nsyms > 0)
                {
                    otherEnd = Math.Max(otherEnd, symoff + ((ulong)nsyms * 16UL));
                }
            }
            else if (cmd == LcDysymtab && cmdsize >= 80)
            {
                otherEnd = MaxTableEnd(otherEnd, buf, off + 32, entryBytes: 8UL);  // tocoff / ntoc
                otherEnd = MaxTableEnd(otherEnd, buf, off + 40, entryBytes: 56UL); // modtaboff / nmodtab (dylib_module_64)
                otherEnd = MaxTableEnd(otherEnd, buf, off + 48, entryBytes: 4UL);  // extrefsymoff / nextrefsyms
                otherEnd = MaxTableEnd(otherEnd, buf, off + 56, entryBytes: 4UL);  // indirectsymoff / nindirectsyms
                otherEnd = MaxTableEnd(otherEnd, buf, off + 64, entryBytes: 8UL);  // extreloff / nextrel
                otherEnd = MaxTableEnd(otherEnd, buf, off + 72, entryBytes: 8UL);  // locreloff / nlocrel
            }
            else if (cmd == LcSegment64 && cmdsize >= 56)
            {
                ReadOnlySpan<byte> segBytes = buf.Slice(off + 8, 16);
                int nul = segBytes.IndexOf((byte)0);
                string segName = Encoding.ASCII.GetString(nul >= 0 ? segBytes[..nul] : segBytes);
                ulong segVmaddr = BinaryPrimitives.ReadUInt64LittleEndian(buf.Slice(off + 24, 8));
                ulong segVmsize = BinaryPrimitives.ReadUInt64LittleEndian(buf.Slice(off + 32, 8));
                ulong segFileoff = BinaryPrimitives.ReadUInt64LittleEndian(buf.Slice(off + 40, 8));
                ulong segFilesize = BinaryPrimitives.ReadUInt64LittleEndian(buf.Slice(off + 48, 8));
                if (string.Equals(segName, "__LINKEDIT", StringComparison.Ordinal))
                {
                    hasLinkedit = true;
                    linkeditPos = off;
                    vmaddr = segVmaddr;
                    vmsize = segVmsize;
                    fileoff = segFileoff;
                    filesize = segFilesize;
                }
                else if (segFilesize > 0)
                {
                    maxNonLinkeditEnd = Math.Max(maxNonLinkeditEnd, segFileoff + segFilesize);
                }
            }
            else if (cmd == LcCodeSignature)
            {
                hasCodesig = true;
            }
            else if (cmd is 0x26 or 0x29 or 0x2B or 0x2E or 0x36 or 0x80000033 or 0x80000034 && cmdsize >= 16)
            {
                uint doff = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(off + 8, 4));
                uint dsize = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(off + 12, 4));
                if (dsize > 0)
                {
                    otherEnd = Math.Max(otherEnd, doff + (ulong)dsize);
                }
            }
            else if (cmd is LcDyldInfo or LcDyldInfoOnly && cmdsize >= 48)
            {
                for (int p = 0; p < 5; p++)
                {
                    uint doff = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(off + 8 + (p * 8), 4));
                    uint dsize = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(off + 12 + (p * 8), 4));
                    if (dsize > 0)
                    {
                        otherEnd = Math.Max(otherEnd, doff + (ulong)dsize);
                    }
                }
            }

            off += (int)cmdsize;
        }

        if (!hasSymtab || !hasLinkedit || fileoff < maxNonLinkeditEnd || fileoff + filesize > (ulong)buf.Length)
        {
            return default;
        }

        return new MachOLinkeditLayout(
            IsValid: true,
            cpuType,
            symtabPos,
            stroff,
            strsize,
            linkeditPos,
            vmaddr,
            vmsize,
            fileoff,
            filesize,
            hasCodesig,
            otherEnd);
    }

    private static ulong MaxTableEnd(ulong currentMax, ReadOnlySpan<byte> buf, int pairOffset, ulong entryBytes)
    {
        uint tableOff = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(pairOffset, 4));
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(pairOffset + 4, 4));
        return count > 0 ? Math.Max(currentMax, tableOff + ((ulong)count * entryBytes)) : currentMax;
    }

    private readonly record struct FatSliceEntry(
        uint CpuType,
        uint CpuSubType,
        ulong Offset,
        ulong Size,
        uint Align);

    private readonly record struct MachOLinkeditLayout(
        bool IsValid,
        uint CpuType,
        int SymtabPos,
        uint Stroff,
        uint Strsize,
        int LinkeditPos,
        ulong LinkeditVmaddr,
        ulong LinkeditVmsize,
        ulong LinkeditFileoff,
        ulong LinkeditFilesize,
        bool HasCodeSignature,
        ulong OtherEnd);
}
