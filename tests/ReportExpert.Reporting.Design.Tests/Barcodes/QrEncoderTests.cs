using System.Text;
using ReportExpert.Reporting.Design.Barcodes;

namespace ReportExpert.Reporting.Design.Tests.Barcodes;

public sealed class QrEncoderTests
{
    [Theory]
    [InlineData(1, QrErrorCorrection.L, 19)]
    [InlineData(1, QrErrorCorrection.M, 16)]
    [InlineData(1, QrErrorCorrection.Q, 13)]
    [InlineData(1, QrErrorCorrection.H, 9)]
    [InlineData(10, QrErrorCorrection.M, 216)]
    [InlineData(40, QrErrorCorrection.L, 2956)]
    [InlineData(40, QrErrorCorrection.M, 2334)]
    [InlineData(40, QrErrorCorrection.Q, 1666)]
    [InlineData(40, QrErrorCorrection.H, 1276)]
    public void DataCapacityMatchesTheStandard(int version, QrErrorCorrection level, int expected) =>
        Assert.Equal(expected, QrEncoder.DataCodewordCount(version, level));

    [Fact]
    public void EveryVersionAndLevelHasRoomForData()
    {
        for (var version = 1; version <= 40; version++)
        {
            var previous = int.MaxValue;
            foreach (var level in Enum.GetValues<QrErrorCorrection>())
            {
                var data = QrEncoder.DataCodewordCount(version, level);
                Assert.True(data > 0 && data < previous, $"version {version} level {level}");
                previous = data;
            }
        }
    }

    [Theory]
    [InlineData(QrErrorCorrection.L, 0, 0x77C4)]
    [InlineData(QrErrorCorrection.M, 0, 0x5412)]
    [InlineData(QrErrorCorrection.Q, 0, 0x355F)]
    [InlineData(QrErrorCorrection.H, 0, 0x1689)]
    public void FormatBitsMatchTheStandard(QrErrorCorrection level, int mask, int expected) =>
        Assert.Equal(expected, QrEncoder.FormatBits(level, mask));

    [Theory]
    [InlineData(2, new[] { 6, 18 })]
    [InlineData(7, new[] { 6, 22, 38 })]
    [InlineData(32, new[] { 6, 34, 60, 86, 112, 138 })]
    [InlineData(40, new[] { 6, 30, 58, 86, 114, 142, 170 })]
    public void AlignmentPatternsAreWhereTheStandardPutsThem(int version, int[] expected) =>
        Assert.Equal(expected, QrEncoder.AlignmentPositions(version, version * 4 + 17));

    /// <summary>The worked example "HELLO WORLD" at 1-M: data and Reed–Solomon codewords.</summary>
    [Fact]
    public void HelloWorldProducesTheKnownCodewords()
    {
        var (data, version) = QrEncoder.DataFor("HELLO WORLD", QrErrorCorrection.M, QrEncodingMode.Auto);

        Assert.Equal(1, version);
        Assert.Equal(new byte[] { 32, 91, 11, 120, 209, 114, 220, 77, 67, 64, 236, 17, 236, 17, 236, 17 }, data);
        var all = QrEncoder.AddErrorCorrection(data, version, QrErrorCorrection.M);
        Assert.Equal(new byte[] { 196, 35, 39, 119, 235, 215, 231, 226, 93, 23 }, all[16..]);
    }

    [Theory]
    [InlineData("01234567", QrEncodingMode.Auto, QrErrorCorrection.M)]
    [InlineData("HELLO WORLD", QrEncodingMode.Auto, QrErrorCorrection.Q)]
    [InlineData("https://example.com/pay?ref=INV-2026-00042&amount=1234.50", QrEncodingMode.Auto, QrErrorCorrection.M)]
    [InlineData("Facture n° 42 — Café Zürich", QrEncodingMode.Auto, QrErrorCorrection.H)]
    [InlineData("12345", QrEncodingMode.Byte, QrErrorCorrection.L)]
    public void EncodedSymbolsDecodeToTheirText(string text, QrEncodingMode mode, QrErrorCorrection level)
    {
        var matrix = QrEncoder.Encode(text, level, mode);

        var decoded = QrTestDecoder.Decode(matrix);

        Assert.Equal(text, decoded.Text);
        Assert.Equal(level, decoded.Level);
    }

    [Fact]
    public void LargeSymbolsUpToVersion40Decode()
    {
        var random = new Random(42);
        foreach (var length in new[] { 100, 400, 900, 1600, 2300 })
        {
            var text = new string(Enumerable.Range(0, length).Select(_ => (char)random.Next(33, 127)).ToArray());
            var matrix = QrEncoder.Encode(text, QrErrorCorrection.L, QrEncodingMode.Auto);
            Assert.Equal(text, QrTestDecoder.Decode(matrix).Text);
        }

        var largest = QrEncoder.Encode(new string('7', 7089), QrErrorCorrection.L, QrEncodingMode.Numeric);
        Assert.Equal(177, largest.GetLength(0));
    }

    [Fact]
    public void TextTooLongIsRefusedWithAReason()
    {
        var problem = QrEncoder.Validate(new string('x', 3000), QrErrorCorrection.H, QrEncodingMode.Auto);

        Assert.Contains("too long", problem, StringComparison.OrdinalIgnoreCase);
        Assert.Throws<BarcodeFormatException>(() => QrEncoder.Encode(new string('x', 3000), QrErrorCorrection.H, QrEncodingMode.Auto));
    }

    [Theory]
    [InlineData("12A", QrEncodingMode.Numeric)]
    [InlineData("lower", QrEncodingMode.Alphanumeric)]
    public void AForcedModeRefusesTextItCannotHold(string text, QrEncodingMode mode) =>
        Assert.NotNull(QrEncoder.Validate(text, QrErrorCorrection.M, mode));
}

/// <summary>
/// A QR reader for clean matrices, written apart from the encoder: it finds the level and mask from the format
/// bits, unmasks, reads the codewords, checks every block's Reed–Solomon syndromes and decodes the segment.
/// </summary>
internal static class QrTestDecoder
{
    private static readonly int[] Exp = new int[512];
    private static readonly int[] Log = new int[256];

    static QrTestDecoder()
    {
        var x = 1;
        for (var i = 0; i < 255; i++)
        {
            Exp[i] = x;
            Log[x] = i;
            x <<= 1;
            if (x >= 256)
            {
                x ^= 0x11D;
            }
        }

        for (var i = 255; i < 512; i++)
        {
            Exp[i] = Exp[i - 255];
        }
    }

    public static (string Text, QrErrorCorrection Level, int Mask) Decode(bool[,] m)
    {
        var size = m.GetLength(0);
        var version = (size - 17) / 4;
        Assert.Equal(size, version * 4 + 17);
        AssertFinder(m, 0, 0);
        AssertFinder(m, size - 7, 0);
        AssertFinder(m, 0, size - 7);

        int format = 0, second = 0;
        int[] firstX = [8, 8, 8, 8, 8, 8, 8, 8, 7, 5, 4, 3, 2, 1, 0];
        int[] firstY = [0, 1, 2, 3, 4, 5, 7, 8, 8, 8, 8, 8, 8, 8, 8];
        for (var i = 0; i < 15; i++)
        {
            format |= (m[firstY[i], firstX[i]] ? 1 : 0) << i;
            var (sx, sy) = i < 8 ? (size - 1 - i, 8) : (8, size - 15 + i);
            second |= (m[sy, sx] ? 1 : 0) << i;
        }

        Assert.Equal(format, second);
        Assert.True(m[size - 8, 8], "dark module");
        var (level, mask) = (from l in Enum.GetValues<QrErrorCorrection>()
                             from k in Enumerable.Range(0, 8)
                             where QrEncoder.FormatBits(l, k) == format
                             select (l, k)).Single();

        var function = FunctionMap(size, version);
        var bits = new List<bool>();
        var upward = false;
        for (var right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
            {
                right = 5;
            }

            // Column pairs alternate direction, starting upward at the right edge.
            upward = !upward;
            for (var v = 0; v < size; v++)
            {
                var y = upward ? size - 1 - v : v;
                for (var j = 0; j < 2; j++)
                {
                    var x = right - j;
                    if (!function[y, x])
                    {
                        bits.Add(m[y, x] ^ MaskAt(mask, x, y));
                    }
                }
            }
        }

        var total = QrEncoder.RawDataModules(version) / 8;
        var codewords = new byte[total];
        for (var i = 0; i < total * 8; i++)
        {
            if (bits[i])
            {
                codewords[i / 8] |= (byte)(0x80 >> (i % 8));
            }
        }

        var blocks = QrEncoder.BlockCount(version, level);
        var ecc = QrEncoder.EccPerBlock(version, level);
        var shortBlocks = blocks - total % blocks;
        var shortData = total / blocks - ecc;
        var blockData = Enumerable.Range(0, blocks).Select(b => new List<byte>()).ToArray();
        var blockEcc = Enumerable.Range(0, blocks).Select(b => new List<byte>()).ToArray();
        var index = 0;
        for (var i = 0; i < shortData + 1; i++)
        {
            for (var b = 0; b < blocks; b++)
            {
                if (i < shortData || b >= shortBlocks)
                {
                    blockData[b].Add(codewords[index++]);
                }
            }
        }

        for (var i = 0; i < ecc; i++)
        {
            for (var b = 0; b < blocks; b++)
            {
                blockEcc[b].Add(codewords[index++]);
            }
        }

        var data = new List<byte>();
        for (var b = 0; b < blocks; b++)
        {
            var block = blockData[b].Concat(blockEcc[b]).ToArray();
            for (var i = 0; i < ecc; i++)
            {
                Assert.True(Syndrome(block, i) == 0, $"block {b} syndrome {i}");
            }

            data.AddRange(blockData[b]);
        }

        return (Segment(data.ToArray(), version), level, mask);
    }

    private static string Segment(byte[] data, int version)
    {
        var position = 0;
        int Read(int count)
        {
            var value = 0;
            for (var i = 0; i < count; i++, position++)
            {
                value = value << 1 | ((data[position / 8] >> (7 - position % 8)) & 1);
            }

            return value;
        }

        var range = version <= 9 ? 0 : version <= 26 ? 1 : 2;
        var mode = Read(4);
        switch (mode)
        {
            case 1:
            {
                var count = Read(new[] { 10, 12, 14 }[range]);
                var text = new StringBuilder();
                for (; count >= 3; count -= 3)
                {
                    text.Append(Read(10).ToString("000"));
                }

                if (count == 2)
                {
                    text.Append(Read(7).ToString("00"));
                }
                else if (count == 1)
                {
                    text.Append(Read(4));
                }

                return text.ToString();
            }

            case 2:
            {
                const string charset = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";
                var count = Read(new[] { 9, 11, 13 }[range]);
                var text = new StringBuilder();
                for (; count >= 2; count -= 2)
                {
                    var pair = Read(11);
                    text.Append(charset[pair / 45]).Append(charset[pair % 45]);
                }

                if (count == 1)
                {
                    text.Append(charset[Read(6)]);
                }

                return text.ToString();
            }

            case 4:
            {
                var count = Read(new[] { 8, 16, 16 }[range]);
                var bytes = Enumerable.Range(0, count).Select(_ => (byte)Read(8)).ToArray();
                return Encoding.UTF8.GetString(bytes);
            }

            default:
                throw new Xunit.Sdk.XunitException($"Unexpected mode {mode}.");
        }
    }

    private static int Syndrome(byte[] block, int power)
    {
        var result = 0;
        foreach (var coefficient in block)
        {
            result = Multiply(result, Exp[power]) ^ coefficient;
        }

        return result;
    }

    private static int Multiply(int a, int b) => a == 0 || b == 0 ? 0 : Exp[Log[a] + Log[b]];

    private static bool MaskAt(int mask, int x, int y) => mask switch
    {
        0 => (y + x) % 2 == 0,
        1 => y % 2 == 0,
        2 => x % 3 == 0,
        3 => (y + x) % 3 == 0,
        4 => (y / 2 + x / 3) % 2 == 0,
        5 => y * x % 2 + y * x % 3 == 0,
        6 => (y * x % 2 + y * x % 3) % 2 == 0,
        _ => ((y + x) % 2 + y * x % 3) % 2 == 0,
    };

    private static bool[,] FunctionMap(int size, int version)
    {
        var map = new bool[size, size];
        void Fill(int x0, int y0, int w, int h)
        {
            for (var y = y0; y < y0 + h; y++)
            {
                for (var x = x0; x < x0 + w; x++)
                {
                    map[y, x] = true;
                }
            }
        }

        Fill(0, 0, 9, 9);
        Fill(size - 8, 0, 8, 9);
        Fill(0, size - 8, 9, 8);
        Fill(6, 0, 1, size);
        Fill(0, 6, size, 1);
        var centres = QrEncoder.AlignmentPositions(version, size);
        foreach (var cx in centres)
        {
            foreach (var cy in centres)
            {
                // Alignment patterns go everywhere except over the three finder patterns.
                var overFinder = (cx < 9 && cy < 9) || (cx >= size - 8 && cy < 9) || (cx < 9 && cy >= size - 8);
                if (!overFinder)
                {
                    Fill(cx - 2, cy - 2, 5, 5);
                }
            }
        }

        if (version >= 7)
        {
            Fill(size - 11, 0, 3, 6);
            Fill(0, size - 11, 6, 3);
        }

        return map;
    }

    private static void AssertFinder(bool[,] m, int left, int top)
    {
        for (var y = 0; y < 7; y++)
        {
            for (var x = 0; x < 7; x++)
            {
                var ring = Math.Max(Math.Abs(x - 3), Math.Abs(y - 3));
                Assert.Equal(ring != 2, m[top + y, left + x]);
            }
        }
    }
}
