using System.Text;

namespace Ravia.Cli.Commands;

/// <summary>
/// Encoded QR Code matrix (ISO/IEC 18004 Byte mode, Versions 1–6, Error Correction Level L, up to 134 UTF-8 bytes)
/// with high-contrast ANSI and plain UTF-8 half-block terminal renderers.
/// </summary>
internal sealed class QrCodeMatrix
{
    private readonly bool[] _modules;

    internal QrCodeMatrix(int version, int size, int maskPattern, bool[] modules)
    {
        Version = version;
        Size = size;
        MaskPattern = maskPattern;
        _modules = modules;
    }

    /// <summary>QR Code version (<c>1..6</c>).</summary>
    public int Version { get; }

    /// <summary>Side length in modules (<c>17 + 4 * Version</c>).</summary>
    public int Size { get; }

    /// <summary>Selected ISO 18004 mask pattern (<c>0..7</c>).</summary>
    public int MaskPattern { get; }

    /// <summary>Returns <c>true</c> when module (<paramref name="row"/>, <paramref name="col"/>) is dark.</summary>
    public bool this[int row, int col] =>
        row >= 0 && row < Size && col >= 0 && col < Size && _modules[(row * Size) + col];

    /// <summary>
    /// Renders the matrix using UTF-8 half-block glyphs (<c>█</c>, <c>▀</c>, <c>▄</c>, <c> </c>)
    /// with a quiet zone (default 2 modules) and optional high-contrast black-on-white ANSI styling.
    /// </summary>
    public string RenderTerminal(bool useAnsiHighContrast = true, int quietZone = 2)
    {
        int qz = Math.Max(1, quietZone);
        int total = Size + (qz * 2);
        var sb = new StringBuilder(total * total);

        for (int y = -qz; y < Size + qz; y += 2)
        {
            if (useAnsiHighContrast)
            {
                sb.Append("\x1b[30;47m");
            }

            for (int x = -qz; x < Size + qz; x++)
            {
                bool top = this[y, x];
                bool bottom = (y + 1) < (Size + qz) && this[y + 1, x];
                char glyph = (top, bottom) switch
                {
                    (true, true) => '\u2588',  // █
                    (true, false) => '\u2580', // ▀
                    (false, true) => '\u2584', // ▄
                    (false, false) => ' ',
                };
                sb.Append(glyph);
            }

            if (useAnsiHighContrast)
            {
                sb.Append("\x1b[0m");
            }

            if (y + 2 < Size + qz)
            {
                sb.Append('\n');
            }
        }

        return sb.ToString();
    }
}

/// <summary>
/// Pure-C# QR Code Byte-mode encoder scoped strictly to Versions 1–6 EC-L (up to 134 UTF-8 bytes)
/// with GF(256) Reed-Solomon error correction, BCH(15,5) format encoding, and 8-mask penalty selection.
/// </summary>
internal static class QrCodeEncoder
{
    /// <summary>Maximum UTF-8 payload byte length supported by Versions 1–6 EC-L (<c>134</c> bytes).</summary>
    public const int MaxPayloadBytes = 134;

    private readonly record struct VersionSpec(
        int Version,
        int Size,
        int ByteCapacity,
        int DataCodewords,
        int EcCodewordsPerBlock,
        int BlockCount,
        int[] AlignmentCenters);

    private static readonly VersionSpec[] Specs =
    [
        new(1, 21, 17, 19, 7, 1, []),
        new(2, 25, 32, 34, 10, 1, [6, 18]),
        new(3, 29, 53, 55, 15, 1, [6, 22]),
        new(4, 33, 78, 80, 20, 1, [6, 26]),
        new(5, 37, 106, 108, 26, 1, [6, 30]),
        new(6, 41, 134, 136, 18, 2, [6, 34]),
    ];

    private static readonly byte[] GfExp = BuildGfExp();
    private static readonly byte[] GfLog = BuildGfLog(GfExp);

    /// <summary>Encodes UTF-8 <paramref name="text"/> into a QR Code Version 1–6 EC-L matrix.</summary>
    public static QrCodeMatrix Encode(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        byte[] payload = Encoding.UTF8.GetBytes(text);
        return EncodeBytes(payload);
    }

    /// <summary>Encodes raw <paramref name="payload"/> bytes into a QR Code Version 1–6 EC-L matrix.</summary>
    public static QrCodeMatrix EncodeBytes(ReadOnlySpan<byte> payload)
    {
        if (payload.Length > MaxPayloadBytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(payload),
                $"QR payload length {payload.Length} bytes exceeds Version 6 EC-L limit ({MaxPayloadBytes} bytes).");
        }

        VersionSpec spec = SelectVersion(payload.Length);
        byte[] dataCodewords = EncodeByteModeDataCodewords(payload, spec.DataCodewords);
        byte[] finalCodewords = BuildInterleavedCodewords(dataCodewords, spec);

        int size = spec.Size;
        bool[] functionMask = new bool[size * size];
        bool[] baseModules = new bool[size * size];

        DrawFunctionPatterns(baseModules, functionMask, spec);
        PlaceDataBits(baseModules, functionMask, size, finalCodewords);

        int bestMask = 0;
        int bestPenalty = int.MaxValue;
        bool[]? bestModules = null;

        for (int mask = 0; mask < 8; mask++)
        {
            bool[] candidate = (bool[])baseModules.Clone();
            ApplyMask(candidate, functionMask, size, mask);
            DrawFormatBits(candidate, size, ComputeFormatBitsEcL(mask));
            int penalty = ComputePenaltyScore(candidate, size);
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                bestMask = mask;
                bestModules = candidate;
            }
        }

        return new QrCodeMatrix(spec.Version, size, bestMask, bestModules!);
    }

    /// <summary>Computes ISO 18004 15-bit BCH(15,5) masked format bits for EC Level L (<c>01</c>) and <paramref name="maskPattern"/>.</summary>
    internal static int ComputeFormatBitsEcL(int maskPattern)
    {
        int data = (0b01 << 3) | (maskPattern & 0b111);
        int rem = data << 10;
        for (int bit = 14; bit >= 10; bit--)
        {
            if (((rem >> bit) & 1) != 0)
            {
                rem ^= 0x537 << (bit - 10);
            }
        }

        return ((data << 10) | rem) ^ 0x5412;
    }

    /// <summary>Computes GF(256) Reed-Solomon parity bytes for <paramref name="data"/>.</summary>
    internal static byte[] ComputeReedSolomonEc(ReadOnlySpan<byte> data, int ecCount)
    {
        byte[] gen = BuildRsGenerator(ecCount);
        byte[] rem = new byte[ecCount];
        for (int i = 0; i < data.Length; i++)
        {
            byte factor = (byte)(data[i] ^ rem[0]);
            Array.Copy(rem, 1, rem, 0, ecCount - 1);
            rem[ecCount - 1] = 0;
            if (factor != 0)
            {
                for (int j = 0; j < ecCount; j++)
                {
                    rem[j] ^= GfMul(gen[j], factor);
                }
            }
        }

        return rem;
    }

    /// <summary>Evaluates Reed-Solomon syndromes over a full codeword block (<c>data || ec</c>); all zeros confirm validity.</summary>
    internal static byte[] EvaluateReedSolomonSyndromes(ReadOnlySpan<byte> codewordBlock, int ecCount)
    {
        byte[] syndromes = new byte[ecCount];
        for (int j = 0; j < ecCount; j++)
        {
            byte root = GfExp[j];
            byte acc = 0;
            for (int i = 0; i < codewordBlock.Length; i++)
            {
                acc = (byte)(GfMul(acc, root) ^ codewordBlock[i]);
            }

            syndromes[j] = acc;
        }

        return syndromes;
    }

    private static VersionSpec SelectVersion(int byteCount)
    {
        for (int i = 0; i < Specs.Length; i++)
        {
            if (byteCount <= Specs[i].ByteCapacity)
            {
                return Specs[i];
            }
        }

        return Specs[^1];
    }

    private static byte[] EncodeByteModeDataCodewords(ReadOnlySpan<byte> payload, int targetDataCodewords)
    {
        var bits = new List<bool>(targetDataCodewords * 8);
        AppendBits(bits, 0b0100, 4); // Byte mode indicator
        AppendBits(bits, payload.Length, 8); // 8-bit character count (Versions 1..9)

        for (int i = 0; i < payload.Length; i++)
        {
            AppendBits(bits, payload[i], 8);
        }

        int totalBits = targetDataCodewords * 8;
        int terminator = Math.Min(4, totalBits - bits.Count);
        AppendBits(bits, 0, terminator);

        while (bits.Count % 8 != 0)
        {
            bits.Add(false);
        }

        byte[] result = new byte[targetDataCodewords];
        int byteIdx = 0;
        for (int i = 0; i < bits.Count; i += 8)
        {
            byte val = 0;
            for (int b = 0; b < 8; b++)
            {
                val = (byte)((val << 1) | (bits[i + b] ? 1 : 0));
            }

            result[byteIdx++] = val;
        }

        bool toggle = true;
        while (byteIdx < targetDataCodewords)
        {
            result[byteIdx++] = toggle ? (byte)0xEC : (byte)0x11;
            toggle = !toggle;
        }

        return result;
    }

    private static byte[] BuildInterleavedCodewords(byte[] dataCodewords, VersionSpec spec)
    {
        int blocks = spec.BlockCount;
        int dataPerBlock = spec.DataCodewords / blocks;
        int ecPerBlock = spec.EcCodewordsPerBlock;

        byte[][] dataBlocks = new byte[blocks][];
        byte[][] ecBlocks = new byte[blocks][];
        for (int b = 0; b < blocks; b++)
        {
            dataBlocks[b] = new byte[dataPerBlock];
            Array.Copy(dataCodewords, b * dataPerBlock, dataBlocks[b], 0, dataPerBlock);
            ecBlocks[b] = ComputeReedSolomonEc(dataBlocks[b], ecPerBlock);
        }

        byte[] output = new byte[spec.DataCodewords + (blocks * ecPerBlock)];
        int pos = 0;
        for (int i = 0; i < dataPerBlock; i++)
        {
            for (int b = 0; b < blocks; b++)
            {
                output[pos++] = dataBlocks[b][i];
            }
        }

        for (int i = 0; i < ecPerBlock; i++)
        {
            for (int b = 0; b < blocks; b++)
            {
                output[pos++] = ecBlocks[b][i];
            }
        }

        return output;
    }

    private static void DrawFunctionPatterns(bool[] modules, bool[] isFunc, VersionSpec spec)
    {
        int size = spec.Size;

        // Timing patterns (row 6 and col 6).
        for (int i = 0; i < size; i++)
        {
            SetFunc(modules, isFunc, size, 6, i, (i & 1) == 0);
            SetFunc(modules, isFunc, size, i, 6, (i & 1) == 0);
        }

        // Three finder patterns + 1-module light separators.
        DrawFinder(modules, isFunc, size, 3, 3);
        DrawFinder(modules, isFunc, size, 3, size - 4);
        DrawFinder(modules, isFunc, size, size - 4, 3);

        // Alignment patterns (Versions 2..6).
        int[] centers = spec.AlignmentCenters;
        for (int i = 0; i < centers.Length; i++)
        {
            for (int j = 0; j < centers.Length; j++)
            {
                bool onFinder = (i == 0 && j == 0) ||
                    (i == 0 && j == centers.Length - 1) ||
                    (i == centers.Length - 1 && j == 0);
                if (!onFinder)
                {
                    DrawAlignment(modules, isFunc, size, centers[i], centers[j]);
                }
            }
        }

        // Reserve format info modules + mandatory dark module at (size - 8, 8).
        ReserveFormatAreas(modules, isFunc, size);
        SetFunc(modules, isFunc, size, size - 8, 8, true);
    }

    private static void DrawFinder(bool[] modules, bool[] isFunc, int size, int centerRow, int centerCol)
    {
        for (int dr = -4; dr <= 4; dr++)
        {
            for (int dc = -4; dc <= 4; dc++)
            {
                int r = centerRow + dr;
                int c = centerCol + dc;
                if (r < 0 || r >= size || c < 0 || c >= size)
                {
                    continue;
                }

                int dist = Math.Max(Math.Abs(dr), Math.Abs(dc));
                bool dark = dist != 2 && dist != 4;
                SetFunc(modules, isFunc, size, r, c, dark);
            }
        }
    }

    private static void DrawAlignment(bool[] modules, bool[] isFunc, int size, int centerRow, int centerCol)
    {
        for (int dr = -2; dr <= 2; dr++)
        {
            for (int dc = -2; dc <= 2; dc++)
            {
                int dist = Math.Max(Math.Abs(dr), Math.Abs(dc));
                bool dark = dist != 1;
                SetFunc(modules, isFunc, size, centerRow + dr, centerCol + dc, dark);
            }
        }
    }

    private static void ReserveFormatAreas(bool[] modules, bool[] isFunc, int size)
    {
        for (int i = 0; i <= 8; i++)
        {
            if (i != 6)
            {
                SetFunc(modules, isFunc, size, 8, i, false);
                SetFunc(modules, isFunc, size, i, 8, false);
            }
        }

        for (int i = 0; i < 8; i++)
        {
            SetFunc(modules, isFunc, size, 8, size - 1 - i, false);
        }

        for (int i = 0; i < 7; i++)
        {
            SetFunc(modules, isFunc, size, size - 1 - i, 8, false);
        }
    }

    private static void DrawFormatBits(bool[] modules, int size, int formatBits)
    {
        // Top-left horizontal (bits 14..7) & vertical (bits 6..0).
        int[] topLeftCols = [0, 1, 2, 3, 4, 5, 7, 8];
        for (int i = 0; i < 8; i++)
        {
            bool bit = ((formatBits >> (14 - i)) & 1) != 0;
            modules[(8 * size) + topLeftCols[i]] = bit;
        }

        int[] topLeftRows = [7, 5, 4, 3, 2, 1, 0];
        for (int i = 0; i < 7; i++)
        {
            bool bit = ((formatBits >> (6 - i)) & 1) != 0;
            modules[(topLeftRows[i] * size) + 8] = bit;
        }

        // Bottom-left vertical (bits 14..8) & top-right horizontal (bits 7..0).
        for (int i = 0; i < 7; i++)
        {
            bool bit = ((formatBits >> (14 - i)) & 1) != 0;
            modules[((size - 1 - i) * size) + 8] = bit;
        }

        for (int i = 0; i < 8; i++)
        {
            bool bit = ((formatBits >> (7 - i)) & 1) != 0;
            modules[(8 * size) + (size - 8 + i)] = bit;
        }
    }

    private static void PlaceDataBits(bool[] modules, bool[] isFunc, int size, byte[] codewords)
    {
        int bitIdx = 0;
        int totalBits = codewords.Length * 8;
        bool upward = true;

        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
            {
                right = 5;
            }

            for (int vert = 0; vert < size; vert++)
            {
                int row = upward ? (size - 1 - vert) : vert;
                for (int dx = 0; dx < 2; dx++)
                {
                    int col = right - dx;
                    int idx = (row * size) + col;
                    if (isFunc[idx])
                    {
                        continue;
                    }

                    bool dark = false;
                    if (bitIdx < totalBits)
                    {
                        dark = ((codewords[bitIdx >> 3] >> (7 - (bitIdx & 7))) & 1) != 0;
                        bitIdx++;
                    }

                    modules[idx] = dark;
                }
            }

            upward = !upward;
        }
    }

    private static void ApplyMask(bool[] modules, bool[] isFunc, int size, int mask)
    {
        for (int r = 0; r < size; r++)
        {
            for (int c = 0; c < size; c++)
            {
                int idx = (r * size) + c;
                if (isFunc[idx])
                {
                    continue;
                }

                bool invert = mask switch
                {
                    0 => ((r + c) & 1) == 0,
                    1 => (r & 1) == 0,
                    2 => c % 3 == 0,
                    3 => (r + c) % 3 == 0,
                    4 => (((r / 2) + (c / 3)) & 1) == 0,
                    5 => ((r * c) % 2) + ((r * c) % 3) == 0,
                    6 => ((((r * c) % 2) + ((r * c) % 3)) & 1) == 0,
                    7 => ((((r + c) % 2) + ((r * c) % 3)) & 1) == 0,
                    _ => false,
                };

                if (invert)
                {
                    modules[idx] = !modules[idx];
                }
            }
        }
    }

    private static int ComputePenaltyScore(bool[] modules, int size)
    {
        int penalty = 0;

        // Rule 1: adjacent runs >= 5.
        for (int r = 0; r < size; r++)
        {
            int runLen = 1;
            bool runColor = modules[r * size];
            for (int c = 1; c < size; c++)
            {
                bool cur = modules[(r * size) + c];
                if (cur == runColor)
                {
                    runLen++;
                }
                else
                {
                    if (runLen >= 5) penalty += 3 + (runLen - 5);
                    runColor = cur;
                    runLen = 1;
                }
            }

            if (runLen >= 5) penalty += 3 + (runLen - 5);
        }

        for (int c = 0; c < size; c++)
        {
            int runLen = 1;
            bool runColor = modules[c];
            for (int r = 1; r < size; r++)
            {
                bool cur = modules[(r * size) + c];
                if (cur == runColor)
                {
                    runLen++;
                }
                else
                {
                    if (runLen >= 5) penalty += 3 + (runLen - 5);
                    runColor = cur;
                    runLen = 1;
                }
            }

            if (runLen >= 5) penalty += 3 + (runLen - 5);
        }

        // Rule 2: 2x2 same-color blocks.
        for (int r = 0; r < size - 1; r++)
        {
            for (int c = 0; c < size - 1; c++)
            {
                bool color = modules[(r * size) + c];
                if (color == modules[(r * size) + c + 1] &&
                    color == modules[((r + 1) * size) + c] &&
                    color == modules[((r + 1) * size) + c + 1])
                {
                    penalty += 3;
                }
            }
        }

        // Rule 4: dark/light balance.
        int darkCount = 0;
        for (int i = 0; i < modules.Length; i++)
        {
            if (modules[i]) darkCount++;
        }

        int pct = (darkCount * 100) / modules.Length;
        penalty += (Math.Abs(pct - 50) / 5) * 10;
        return penalty;
    }

    private static void SetFunc(bool[] modules, bool[] isFunc, int size, int r, int c, bool dark)
    {
        int idx = (r * size) + c;
        modules[idx] = dark;
        isFunc[idx] = true;
    }

    private static void AppendBits(List<bool> bits, int value, int bitCount)
    {
        for (int i = bitCount - 1; i >= 0; i--)
        {
            bits.Add(((value >> i) & 1) != 0);
        }
    }

    private static byte[] BuildGfExp()
    {
        byte[] exp = new byte[512];
        int x = 1;
        for (int i = 0; i < 255; i++)
        {
            exp[i] = (byte)x;
            x <<= 1;
            if ((x & 0x100) != 0)
            {
                x ^= 0x11D;
            }
        }

        for (int i = 255; i < 512; i++)
        {
            exp[i] = exp[i - 255];
        }

        return exp;
    }

    private static byte[] BuildGfLog(byte[] exp)
    {
        byte[] log = new byte[256];
        for (int i = 0; i < 255; i++)
        {
            log[exp[i]] = (byte)i;
        }

        return log;
    }

    private static byte GfMul(byte a, byte b) =>
        a == 0 || b == 0 ? (byte)0 : GfExp[GfLog[a] + GfLog[b]];

    private static byte[] BuildRsGenerator(int degree)
    {
        byte[] poly = new byte[degree];
        poly[degree - 1] = 1;
        byte root = 1;
        for (int i = 0; i < degree; i++)
        {
            for (int j = 0; j < degree; j++)
            {
                poly[j] = GfMul(poly[j], root);
                if (j + 1 < degree)
                {
                    poly[j] ^= poly[j + 1];
                }
            }

            root = GfMul(root, 2);
        }

        return poly;
    }
}
