using System.Text;

namespace ReportExpert.Reporting.Design.Barcodes;

/// <summary>
/// QR Code model 2 encoder (ISO/IEC 18004): one segment in numeric, alphanumeric or byte (UTF-8) mode,
/// versions 1–40, error correction L/M/Q/H, and the mask with the lowest penalty.
/// </summary>
internal static class QrEncoder
{
    public const string AlphanumericCharset = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";

    public const int MinVersion = 1;

    public const int MaxVersion = 40;

    // Error correction codewords per block, indexed [level][version]; level order L, M, Q, H.
    private static readonly int[][] EccCodewordsPerBlock =
    [
        [-1, 7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30, 30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
        [-1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28],
        [-1, 13, 22, 18, 26, 18, 24, 18, 22, 20, 24, 28, 26, 24, 20, 30, 24, 28, 28, 26, 30, 28, 30, 30, 30, 30, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
        [-1, 17, 28, 22, 16, 22, 28, 26, 26, 24, 28, 24, 28, 22, 24, 24, 30, 28, 28, 26, 28, 30, 24, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
    ];

    // Error correction blocks, indexed [level][version].
    private static readonly int[][] ErrorCorrectionBlocks =
    [
        [-1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25],
        [-1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49],
        [-1, 1, 1, 2, 2, 4, 4, 6, 6, 8, 8, 8, 10, 12, 16, 12, 17, 16, 18, 21, 20, 23, 23, 25, 27, 29, 34, 34, 35, 38, 40, 43, 45, 48, 51, 53, 56, 59, 62, 65, 68],
        [-1, 1, 1, 2, 4, 4, 4, 5, 6, 8, 8, 11, 11, 16, 16, 18, 16, 19, 21, 25, 25, 25, 34, 30, 32, 35, 37, 40, 42, 45, 48, 51, 54, 57, 60, 63, 66, 70, 74, 77, 81],
    ];

    /// <summary>Encodes <paramref name="text"/>; the result is [row, column], true for a dark module.</summary>
    public static bool[,] Encode(string text, QrErrorCorrection level, QrEncodingMode mode)
    {
        var (resolved, payload, count) = Segment(text, mode);
        var version = ChooseVersion(resolved, payload.Count, level)
            ?? throw new BarcodeFormatException($"The text is too long for a QR code at error correction {level} ({Encoding.UTF8.GetByteCount(text)} bytes). Use a lower error correction level or shorter text.");
        var data = DataCodewords(resolved, payload, count, version, level);
        var codewords = AddErrorCorrection(data, version, level);
        return Draw(codewords, version, level);
    }

    /// <summary>Null when the text can be encoded in the mode at the level, otherwise why not.</summary>
    public static string? Validate(string text, QrErrorCorrection level, QrEncodingMode mode)
    {
        try
        {
            var (resolved, payload, _) = Segment(text, mode);
            return ChooseVersion(resolved, payload.Count, level) is null
                ? $"The text is too long for a QR code at error correction {level}."
                : null;
        }
        catch (BarcodeFormatException exception)
        {
            return exception.Message;
        }
    }

    /// <summary>The data codewords (before error correction) and the version chosen for them.</summary>
    internal static (byte[] Data, int Version) DataFor(string text, QrErrorCorrection level, QrEncodingMode mode)
    {
        var (resolved, payload, count) = Segment(text, mode);
        var version = ChooseVersion(resolved, payload.Count, level) ?? throw new BarcodeFormatException("Too long.");
        return (DataCodewords(resolved, payload, count, version, level), version);
    }

    internal static int BlockCount(int version, QrErrorCorrection level) => ErrorCorrectionBlocks[(int)level][version];

    internal static int EccPerBlock(int version, QrErrorCorrection level) => EccCodewordsPerBlock[(int)level][version];

    internal static int DataCodewordCount(int version, QrErrorCorrection level) =>
        RawDataModules(version) / 8 - EccCodewordsPerBlock[(int)level][version] * ErrorCorrectionBlocks[(int)level][version];

    internal static int RawDataModules(int version)
    {
        var result = (16 * version + 128) * version + 64;
        if (version >= 2)
        {
            var alignments = version / 7 + 2;
            result -= (25 * alignments - 10) * alignments - 55;
            if (version >= 7)
            {
                result -= 36;
            }
        }

        return result;
    }

    private static (QrEncodingMode Mode, List<bool> Payload, int Count) Segment(string text, QrEncodingMode mode)
    {
        if (mode == QrEncodingMode.Auto)
        {
            mode = text.Length > 0 && text.All(char.IsAsciiDigit)
                ? QrEncodingMode.Numeric
                : text.Length > 0 && text.All(ch => AlphanumericCharset.Contains(ch, StringComparison.Ordinal))
                    ? QrEncodingMode.Alphanumeric
                    : QrEncodingMode.Byte;
        }

        var bits = new List<bool>(text.Length * 8);
        switch (mode)
        {
            case QrEncodingMode.Numeric:
                if (!text.All(char.IsAsciiDigit))
                {
                    throw new BarcodeFormatException("Numeric mode takes digits only.");
                }

                for (var index = 0; index < text.Length; index += 3)
                {
                    var length = Math.Min(3, text.Length - index);
                    Append(bits, int.Parse(text.AsSpan(index, length), provider: System.Globalization.CultureInfo.InvariantCulture), length * 3 + 1);
                }

                return (mode, bits, text.Length);
            case QrEncodingMode.Alphanumeric:
                if (!text.All(ch => AlphanumericCharset.Contains(ch, StringComparison.Ordinal)))
                {
                    throw new BarcodeFormatException("Alphanumeric mode takes digits, upper-case letters, space and $ % * + - . / : only.");
                }

                for (var index = 0; index < text.Length; index += 2)
                {
                    if (index + 1 < text.Length)
                    {
                        Append(bits, AlphanumericCharset.IndexOf(text[index], StringComparison.Ordinal) * 45 + AlphanumericCharset.IndexOf(text[index + 1], StringComparison.Ordinal), 11);
                    }
                    else
                    {
                        Append(bits, AlphanumericCharset.IndexOf(text[index], StringComparison.Ordinal), 6);
                    }
                }

                return (mode, bits, text.Length);
            default:
                var bytes = Encoding.UTF8.GetBytes(text);
                foreach (var value in bytes)
                {
                    Append(bits, value, 8);
                }

                return (QrEncodingMode.Byte, bits, bytes.Length);
        }
    }

    private static int CountBits(QrEncodingMode mode, int version)
    {
        var range = version <= 9 ? 0 : version <= 26 ? 1 : 2;
        return mode switch
        {
            QrEncodingMode.Numeric => new[] { 10, 12, 14 }[range],
            QrEncodingMode.Alphanumeric => new[] { 9, 11, 13 }[range],
            _ => new[] { 8, 16, 16 }[range],
        };
    }

    private static int ModeIndicator(QrEncodingMode mode) => mode switch
    {
        QrEncodingMode.Numeric => 0x1,
        QrEncodingMode.Alphanumeric => 0x2,
        _ => 0x4,
    };

    private static int? ChooseVersion(QrEncodingMode mode, int payloadBits, QrErrorCorrection level)
    {
        for (var version = MinVersion; version <= MaxVersion; version++)
        {
            var countBits = CountBits(mode, version);
            var needed = 4 + countBits + payloadBits;
            if (needed <= DataCodewordCount(version, level) * 8)
            {
                return version;
            }
        }

        return null;
    }

    private static byte[] DataCodewords(QrEncodingMode mode, List<bool> payload, int count, int version, QrErrorCorrection level)
    {
        var capacity = DataCodewordCount(version, level) * 8;
        var bits = new List<bool>(capacity);
        Append(bits, ModeIndicator(mode), 4);
        Append(bits, count, CountBits(mode, version));
        bits.AddRange(payload);
        Append(bits, 0, Math.Min(4, capacity - bits.Count));
        Append(bits, 0, (8 - bits.Count % 8) % 8);
        for (var pad = 0xEC; bits.Count < capacity; pad ^= 0xEC ^ 0x11)
        {
            Append(bits, pad, 8);
        }

        var result = new byte[bits.Count / 8];
        for (var index = 0; index < bits.Count; index++)
        {
            if (bits[index])
            {
                result[index >> 3] |= (byte)(0x80 >> (index & 7));
            }
        }

        return result;
    }

    internal static byte[] AddErrorCorrection(byte[] data, int version, QrErrorCorrection level)
    {
        var blockCount = ErrorCorrectionBlocks[(int)level][version];
        var eccLength = EccCodewordsPerBlock[(int)level][version];
        var raw = RawDataModules(version) / 8;
        var shortBlocks = blockCount - raw % blockCount;
        var shortLength = raw / blockCount;
        var divisor = ReedSolomon.Generator(eccLength);
        var blocks = new List<byte[]>(blockCount);
        var offset = 0;
        for (var index = 0; index < blockCount; index++)
        {
            var dataLength = shortLength - eccLength + (index < shortBlocks ? 0 : 1);
            var chunk = data.AsSpan(offset, dataLength).ToArray();
            offset += dataLength;
            var ecc = ReedSolomon.Remainder(chunk, divisor);
            var block = new byte[shortLength + 1];
            chunk.CopyTo(block, 0);
            // Short blocks carry one placeholder byte so every block has the same length; it is skipped below.
            ecc.CopyTo(block, shortLength + 1 - eccLength);
            blocks.Add(block);
        }

        var result = new byte[raw];
        var position = 0;
        for (var column = 0; column < shortLength + 1; column++)
        {
            for (var row = 0; row < blockCount; row++)
            {
                if (column != shortLength - eccLength || row >= shortBlocks)
                {
                    result[position++] = blocks[row][column];
                }
            }
        }

        return result;
    }

    private static bool[,] Draw(byte[] codewords, int version, QrErrorCorrection level)
    {
        var size = version * 4 + 17;
        var modules = new bool[size, size];
        var function = new bool[size, size];
        DrawFunctionPatterns(modules, function, version, size);
        DrawCodewords(modules, function, codewords, size);

        var best = -1;
        var bestPenalty = int.MaxValue;
        for (var mask = 0; mask < 8; mask++)
        {
            ApplyMask(modules, function, mask, size);
            DrawFormatBits(modules, function, level, mask, size);
            var penalty = Penalty(modules, size);
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                best = mask;
            }

            ApplyMask(modules, function, mask, size);
        }

        ApplyMask(modules, function, best, size);
        DrawFormatBits(modules, function, level, best, size);
        return modules;
    }

    private static void DrawFunctionPatterns(bool[,] modules, bool[,] function, int version, int size)
    {
        for (var index = 0; index < size; index++)
        {
            Set(modules, function, 6, index, index % 2 == 0);
            Set(modules, function, index, 6, index % 2 == 0);
        }

        DrawFinder(modules, function, 3, 3, size);
        DrawFinder(modules, function, size - 4, 3, size);
        DrawFinder(modules, function, 3, size - 4, size);

        var positions = AlignmentPositions(version, size);
        var last = positions.Length - 1;
        for (var i = 0; i < positions.Length; i++)
        {
            for (var j = 0; j < positions.Length; j++)
            {
                if ((i == 0 && j == 0) || (i == 0 && j == last) || (i == last && j == 0))
                {
                    continue;
                }

                for (var dy = -2; dy <= 2; dy++)
                {
                    for (var dx = -2; dx <= 2; dx++)
                    {
                        Set(modules, function, positions[i] + dx, positions[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
                    }
                }
            }
        }

        // Reserve the format areas now; the real bits are drawn once the mask is known.
        DrawFormatBits(modules, function, QrErrorCorrection.L, 0, size);
        if (version >= 7)
        {
            var remainder = version;
            for (var index = 0; index < 12; index++)
            {
                remainder = (remainder << 1) ^ ((remainder >> 11) * 0x1F25);
            }

            var bits = version << 12 | remainder;
            for (var index = 0; index < 18; index++)
            {
                var dark = ((bits >> index) & 1) != 0;
                var a = size - 11 + index % 3;
                var b = index / 3;
                Set(modules, function, a, b, dark);
                Set(modules, function, b, a, dark);
            }
        }
    }

    internal static int[] AlignmentPositions(int version, int size)
    {
        if (version == 1)
        {
            return [];
        }

        var count = version / 7 + 2;
        var step = version == 32 ? 26 : (version * 4 + count * 2 + 1) / (count * 2 - 2) * 2;
        var result = new int[count];
        result[0] = 6;
        for (int index = count - 1, position = size - 7; index >= 1; index--, position -= step)
        {
            result[index] = position;
        }

        return result;
    }

    private static void DrawFinder(bool[,] modules, bool[,] function, int centerX, int centerY, int size)
    {
        for (var dy = -4; dy <= 4; dy++)
        {
            for (var dx = -4; dx <= 4; dx++)
            {
                var distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
                var x = centerX + dx;
                var y = centerY + dy;
                if (x >= 0 && x < size && y >= 0 && y < size)
                {
                    Set(modules, function, x, y, distance != 2 && distance != 4);
                }
            }
        }
    }

    internal static int FormatBits(QrErrorCorrection level, int mask)
    {
        var levelBits = level switch
        {
            QrErrorCorrection.L => 1,
            QrErrorCorrection.M => 0,
            QrErrorCorrection.Q => 3,
            _ => 2,
        };
        var data = levelBits << 3 | mask;
        var remainder = data;
        for (var index = 0; index < 10; index++)
        {
            remainder = (remainder << 1) ^ ((remainder >> 9) * 0x537);
        }

        return (data << 10 | remainder) ^ 0x5412;
    }

    private static void DrawFormatBits(bool[,] modules, bool[,] function, QrErrorCorrection level, int mask, int size)
    {
        var bits = FormatBits(level, mask);
        bool Bit(int index) => ((bits >> index) & 1) != 0;
        for (var index = 0; index <= 5; index++)
        {
            Set(modules, function, 8, index, Bit(index));
        }

        Set(modules, function, 8, 7, Bit(6));
        Set(modules, function, 8, 8, Bit(7));
        Set(modules, function, 7, 8, Bit(8));
        for (var index = 9; index < 15; index++)
        {
            Set(modules, function, 14 - index, 8, Bit(index));
        }

        for (var index = 0; index < 8; index++)
        {
            Set(modules, function, size - 1 - index, 8, Bit(index));
        }

        for (var index = 8; index < 15; index++)
        {
            Set(modules, function, 8, size - 15 + index, Bit(index));
        }

        Set(modules, function, 8, size - 8, true);
    }

    private static void DrawCodewords(bool[,] modules, bool[,] function, byte[] codewords, int size)
    {
        var bit = 0;
        var total = codewords.Length * 8;
        for (var right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
            {
                right = 5;
            }

            for (var vertical = 0; vertical < size; vertical++)
            {
                for (var j = 0; j < 2; j++)
                {
                    var x = right - j;
                    var upward = ((right + 1) & 2) == 0;
                    var y = upward ? size - 1 - vertical : vertical;
                    if (!function[y, x] && bit < total)
                    {
                        modules[y, x] = ((codewords[bit >> 3] >> (7 - (bit & 7))) & 1) != 0;
                        bit++;
                    }
                }
            }
        }
    }

    internal static bool MaskBit(int mask, int x, int y) => mask switch
    {
        0 => (x + y) % 2 == 0,
        1 => y % 2 == 0,
        2 => x % 3 == 0,
        3 => (x + y) % 3 == 0,
        4 => (x / 3 + y / 2) % 2 == 0,
        5 => x * y % 2 + x * y % 3 == 0,
        6 => (x * y % 2 + x * y % 3) % 2 == 0,
        _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
    };

    private static void ApplyMask(bool[,] modules, bool[,] function, int mask, int size)
    {
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                if (!function[y, x] && MaskBit(mask, x, y))
                {
                    modules[y, x] = !modules[y, x];
                }
            }
        }
    }

    private static int Penalty(bool[,] modules, int size)
    {
        var penalty = 0;
        for (var pass = 0; pass < 2; pass++)
        {
            for (var a = 0; a < size; a++)
            {
                var run = 1;
                for (var b = 1; b < size; b++)
                {
                    var current = pass == 0 ? modules[a, b] : modules[b, a];
                    var previous = pass == 0 ? modules[a, b - 1] : modules[b - 1, a];
                    if (current == previous)
                    {
                        run++;
                        continue;
                    }

                    if (run >= 5)
                    {
                        penalty += run - 2;
                    }

                    run = 1;
                }

                if (run >= 5)
                {
                    penalty += run - 2;
                }

                // Finder-like 1:1:3:1:1 runs with four light modules on one side.
                for (var b = 0; b + 10 < size; b++)
                {
                    if (Matches(modules, a, b, pass, size, Finder1) || Matches(modules, a, b, pass, size, Finder2))
                    {
                        penalty += 40;
                    }
                }
            }
        }

        var dark = 0;
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                if (modules[y, x])
                {
                    dark++;
                }

                if (y + 1 < size && x + 1 < size)
                {
                    var color = modules[y, x];
                    if (color == modules[y, x + 1] && color == modules[y + 1, x] && color == modules[y + 1, x + 1])
                    {
                        penalty += 3;
                    }
                }
            }
        }

        var total = size * size;
        var k = (Math.Abs(dark * 20 - total * 10) + total - 1) / total - 1;
        penalty += Math.Max(0, k) * 10;
        return penalty;
    }

    private static readonly bool[] Finder1 = [true, false, true, true, true, false, true, false, false, false, false];

    private static readonly bool[] Finder2 = [false, false, false, false, true, false, true, true, true, false, true];

    private static bool Matches(bool[,] modules, int a, int b, int pass, int size, bool[] pattern)
    {
        for (var index = 0; index < pattern.Length; index++)
        {
            var value = pass == 0 ? modules[a, b + index] : modules[b + index, a];
            if (value != pattern[index])
            {
                return false;
            }
        }

        return true;
    }

    private static void Set(bool[,] modules, bool[,] function, int x, int y, bool dark)
    {
        modules[y, x] = dark;
        function[y, x] = true;
    }

    private static void Append(List<bool> bits, int value, int length)
    {
        for (var index = length - 1; index >= 0; index--)
        {
            bits.Add(((value >> index) & 1) != 0);
        }
    }
}

/// <summary>Reed–Solomon error correction over GF(256) with the QR polynomial x^8+x^4+x^3+x^2+1.</summary>
internal static class ReedSolomon
{
    public static byte[] Generator(int degree)
    {
        var result = new byte[degree];
        result[degree - 1] = 1;
        var root = 1;
        for (var index = 0; index < degree; index++)
        {
            for (var j = 0; j < degree; j++)
            {
                result[j] = Multiply(result[j], root);
                if (j + 1 < degree)
                {
                    result[j] ^= result[j + 1];
                }
            }

            root = Multiply(root, 0x02);
        }

        return result;
    }

    public static byte[] Remainder(ReadOnlySpan<byte> data, byte[] divisor)
    {
        var result = new byte[divisor.Length];
        foreach (var value in data)
        {
            var factor = value ^ result[0];
            Array.Copy(result, 1, result, 0, result.Length - 1);
            result[^1] = 0;
            for (var index = 0; index < result.Length; index++)
            {
                result[index] ^= Multiply(divisor[index], factor);
            }
        }

        return result;
    }

    public static byte Multiply(int x, int y)
    {
        var z = 0;
        for (var index = 7; index >= 0; index--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> index) & 1) * x;
        }

        return (byte)z;
    }
}
