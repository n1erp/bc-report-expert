using ReportExpert.Reporting.Design.Barcodes;

namespace ReportExpert.Reporting.Design.Tests.Barcodes;

public sealed class LinearEncoderTests
{
    [Fact]
    public void Code128PatternsAreElevenModulesAndDistinct()
    {
        Assert.Equal(107, Code128Encoder.Patterns.Length);
        Assert.All(Code128Encoder.Patterns[..106], pattern => Assert.Equal(11, pattern.Sum(ch => ch - '0')));
        Assert.Equal(13, Code128Encoder.Patterns[106].Sum(ch => ch - '0'));
        Assert.Equal(107, Code128Encoder.Patterns.Distinct().Count());
    }

    [Theory]
    [InlineData("Wikipedia", new[] { 104, 55, 73, 75, 73, 80, 69, 68, 73, 65 })]
    [InlineData("1234567890", new[] { 105, 12, 34, 56, 78, 90 })]
    [InlineData("12345", new[] { 104, 17, 99, 23, 45 })]
    [InlineData("INV123456789", new[] { 104, 41, 46, 54, 17, 99, 23, 45, 67, 89 })]
    [InlineData("\u0001A", new[] { 103, 65, 33 })]
    [InlineData("\u0001a", new[] { 103, 65, 100, 65 })]
    public void Code128ChoosesCompactCodeSets(string text, int[] expected) =>
        Assert.Equal(expected, Code128Encoder.Values(text));

    [Theory]
    [InlineData("Wikipedia")]
    [InlineData("INV-2026-000123456")]
    [InlineData("\u0002ABC\u000312345678abc")]
    [InlineData("0")]
    public void Code128SymbolsReadBack(string text)
    {
        var code = Code128Encoder.Encode(text);

        Assert.Equal(text, ReadCode128(code.Modules));
    }

    [Fact]
    public void Code128RefusesNonAscii() => Assert.NotNull(Code128Encoder.Validate("Café"));

    [Fact]
    public void Code39HasStartStopAndThreeToOneElements()
    {
        var code = Code39Encoder.Encode("A");

        // Three characters of 15 modules (6 narrow + 3 wide elements) and two gaps.
        Assert.Equal(47, code.Modules.Length);
        Assert.True(code.Modules[0]);
        Assert.True(code.Modules[^1]);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("A_B")]
    [InlineData("")]
    public void Code39RefusesCharactersOutsideItsSet(string text) => Assert.NotNull(Code39Encoder.Validate(text));

    [Theory]
    [InlineData("400638133393", 1)]
    [InlineData("590123412345", 7)]
    [InlineData("9638507", 4)]
    [InlineData("03600029145", 2)]
    public void Gs1CheckDigits(string digits, int expected) => Assert.Equal(expected, EanEncoder.CheckDigit(digits));

    [Theory]
    [InlineData(BarcodeSymbology.Ean13, "590123412345", "5901234123457", 95)]
    [InlineData(BarcodeSymbology.Ean13, "5901234123457", "5901234123457", 95)]
    [InlineData(BarcodeSymbology.Ean8, "9638507", "96385074", 67)]
    [InlineData(BarcodeSymbology.UpcA, "03600029145", "036000291452", 95)]
    public void EanAddsOrKeepsTheCheckDigit(BarcodeSymbology symbology, string input, string expected, int modules)
    {
        var code = EanEncoder.Encode(symbology, input);

        Assert.Equal(expected, code.Text);
        Assert.Equal(modules, code.Modules.Length);
        Assert.Equal(new[] { true, false, true }, code.Modules[..3]);
        Assert.Equal(new[] { true, false, true }, code.Modules[^3..]);
    }

    [Fact]
    public void UpcAIsAnEan13WithALeadingZero() =>
        Assert.Equal(EanEncoder.Encode(BarcodeSymbology.Ean13, "0036000291452").Modules, EanEncoder.Encode(BarcodeSymbology.UpcA, "036000291452").Modules);

    [Fact]
    public void Ean13DigitsReadBack()
    {
        var code = EanEncoder.Encode(BarcodeSymbology.Ean13, "5901234123457");

        Assert.Equal("5901234123457", ReadEan13(code.Modules));
    }

    [Theory]
    [InlineData(BarcodeSymbology.Ean13, "5901234123458", "check digit")]
    [InlineData(BarcodeSymbology.Ean13, "59012341234", "12 digits")]
    [InlineData(BarcodeSymbology.Ean8, "96385A7", "digits only")]
    public void EanRefusesBadValues(BarcodeSymbology symbology, string input, string reason) =>
        Assert.Contains(reason, EanEncoder.Validate(symbology, input), StringComparison.OrdinalIgnoreCase);

    private static string ReadCode128(bool[] modules)
    {
        var widths = new List<int>();
        for (var i = 0; i < modules.Length;)
        {
            var start = i;
            while (i < modules.Length && modules[i] == modules[start])
            {
                i++;
            }

            widths.Add(i - start);
        }

        var values = new List<int>();
        for (var i = 0; i + 6 <= widths.Count; i += 6)
        {
            var pattern = string.Concat(widths.Skip(i).Take(i + 7 == widths.Count ? 7 : 6));
            values.Add(Array.IndexOf(Code128Encoder.Patterns, pattern));
            if (i + 7 == widths.Count)
            {
                break;
            }
        }

        Assert.Equal(106, values[^1]);
        var data = values[..^2];
        var checksum = data[0];
        for (var i = 1; i < data.Count; i++)
        {
            checksum += data[i] * i;
        }

        Assert.Equal(checksum % 103, values[^2]);
        var set = data[0] switch { 103 => 'A', 104 => 'B', _ => 'C' };
        var text = new System.Text.StringBuilder();
        foreach (var value in data.Skip(1))
        {
            switch (set, value)
            {
                case ('C', < 100):
                    text.Append(value.ToString("00"));
                    break;
                case (_, 99):
                    set = 'C';
                    break;
                case ('A' or 'C', 100):
                    set = 'B';
                    break;
                case ('B' or 'C', 101):
                    set = 'A';
                    break;
                case ('A', _):
                    text.Append((char)(value < 64 ? value + 32 : value - 64));
                    break;
                default:
                    text.Append((char)(value + 32));
                    break;
            }
        }

        return text.ToString();
    }

    private static string ReadEan13(bool[] modules)
    {
        string[] left = ["0001101", "0011001", "0010011", "0111101", "0100011", "0110001", "0101111", "0111011", "0110111", "0001011"];
        string[] parity = ["LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG", "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL"];
        string Bits(int start) => string.Concat(modules.Skip(start).Take(7).Select(bit => bit ? '1' : '0'));
        var digits = new System.Text.StringBuilder();
        var pattern = new System.Text.StringBuilder();
        for (var i = 0; i < 6; i++)
        {
            var bits = Bits(3 + i * 7);
            var odd = Array.IndexOf(left, bits);
            var even = Array.IndexOf(left, new string(bits.Select(ch => ch == '0' ? '1' : '0').Reverse().ToArray()));
            pattern.Append(odd >= 0 ? 'L' : 'G');
            digits.Append(odd >= 0 ? odd : even);
        }

        for (var i = 0; i < 6; i++)
        {
            var bits = new string(Bits(50 + i * 7).Select(ch => ch == '0' ? '1' : '0').ToArray());
            digits.Append(Array.IndexOf(left, bits));
        }

        return Array.IndexOf(parity, pattern.ToString()) + digits.ToString();
    }
}
