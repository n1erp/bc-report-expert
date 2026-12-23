using System.Globalization;

namespace ReportExpert.Reporting.Design.Barcodes;

/// <summary>A linear barcode: one entry per module, true for a bar, without the quiet zone.</summary>
internal sealed record LinearCode(bool[] Modules, string Text);

/// <summary>Code 128 with automatic code set selection (A for control characters, B for text, C for digit runs).</summary>
internal static class Code128Encoder
{
    private const int StartA = 103;
    private const int StartB = 104;
    private const int StartC = 105;
    private const int Stop = 106;
    private const int SwitchA = 101;
    private const int SwitchB = 100;
    private const int SwitchC = 99;

    // Bar/space widths for symbol values 0–106; 106 is the stop symbol (seven elements).
    internal static readonly string[] Patterns =
    [
        "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312", "132212", "221213",
        "221312", "231212", "112232", "122132", "122231", "113222", "123122", "123221", "223211", "221132",
        "221231", "213212", "223112", "312131", "311222", "321122", "321221", "312212", "322112", "322211",
        "212123", "212321", "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313",
        "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121", "313121", "211331",
        "231131", "213113", "213311", "213131", "311123", "311321", "331121", "312113", "312311", "332111",
        "314111", "221411", "431111", "111224", "111422", "121124", "121421", "141122", "141221", "112214",
        "112412", "122114", "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111",
        "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112", "421211", "212141",
        "214121", "412121", "111143", "111341", "131141", "114113", "114311", "411113", "411311", "113141",
        "114131", "311141", "411131", "211412", "211214", "211232", "2331112",
    ];

    public static string? Validate(string text)
    {
        if (text.Length == 0)
        {
            return "Enter a value to encode.";
        }

        if (text.Length > 80)
        {
            return "Code 128 holds at most 80 characters.";
        }

        var bad = text.FirstOrDefault(ch => ch > 127);
        return bad == default ? null : $"Code 128 takes ASCII characters only; \"{bad}\" is not one.";
    }

    public static LinearCode Encode(string text)
    {
        if (Validate(text) is { } problem)
        {
            throw new BarcodeFormatException(problem);
        }

        var values = Values(text);
        var checksum = values[0];
        for (var index = 1; index < values.Count; index++)
        {
            checksum += values[index] * index;
        }

        values.Add(checksum % 103);
        values.Add(Stop);
        var modules = new List<bool>(values.Count * 11 + 2);
        foreach (var value in values)
        {
            var bar = true;
            foreach (var width in Patterns[value])
            {
                for (var count = 0; count < width - '0'; count++)
                {
                    modules.Add(bar);
                }

                bar = !bar;
            }
        }

        return new LinearCode([.. modules], text);
    }

    /// <summary>The symbol values from the start code to the last data symbol (no checksum, no stop).</summary>
    internal static List<int> Values(string text)
    {
        var values = new List<int>();
        var set = 0;
        var index = 0;
        while (index < text.Length)
        {
            var digits = DigitRun(text, index);
            // Code set C pays off for six digits, or four at the start or end of the value.
            var useC = set == 'C'
                ? digits >= 2
                : digits >= 6 || (digits >= 4 && (index == 0 || index + digits == text.Length));
            if (useC)
            {
                if (set != 'C' && digits % 2 == 1)
                {
                    // An odd run: the first digit goes in the current set (or B/A at the start) so C gets pairs.
                    EnsureTextSet(values, ref set, text[index]);
                    values.Add(TextValue(text[index], set));
                    index++;
                    continue;
                }

                if (set != 'C')
                {
                    values.Add(set == 0 ? StartC : SwitchC);
                    set = 'C';
                }

                values.Add((text[index] - '0') * 10 + (text[index + 1] - '0'));
                index += 2;
                continue;
            }

            EnsureTextSet(values, ref set, text[index]);
            values.Add(TextValue(text[index], set));
            index++;
        }

        return values;
    }

    private static void EnsureTextSet(List<int> values, ref int set, char next)
    {
        var needA = next < 32;
        var needB = next >= 96;
        if (set == 'A' && !needB || set == 'B' && !needA)
        {
            return;
        }

        var target = needA ? 'A' : 'B';
        values.Add(set == 0 ? (target == 'A' ? StartA : StartB) : (target == 'A' ? SwitchA : SwitchB));
        set = target;
    }

    private static int TextValue(char ch, int set) => set == 'A' && ch < 32 ? ch + 64 : ch - 32;

    private static int DigitRun(string text, int start)
    {
        var end = start;
        while (end < text.Length && char.IsAsciiDigit(text[end]))
        {
            end++;
        }

        return end - start;
    }
}

/// <summary>Code 39 without check character: 3:1 wide-to-narrow ratio, <c>*</c> start and stop.</summary>
internal static class Code39Encoder
{
    internal const string Charset = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%";

    // Nine elements (bar, space, …, bar); bit 8 is the first element, a set bit is a wide element.
    private static readonly int[] Encodings =
    [
        0x034, 0x121, 0x061, 0x160, 0x031, 0x130, 0x070, 0x025, 0x124, 0x064,
        0x109, 0x049, 0x148, 0x019, 0x118, 0x058, 0x00D, 0x10C, 0x04C, 0x01C,
        0x103, 0x043, 0x142, 0x013, 0x112, 0x052, 0x007, 0x106, 0x046, 0x016,
        0x181, 0x0C1, 0x1C0, 0x091, 0x190, 0x0D0, 0x085, 0x184, 0x0C4, 0x0A8,
        0x0A2, 0x08A, 0x02A,
    ];

    private const int Asterisk = 0x094;

    public static string? Validate(string text)
    {
        if (text.Length == 0)
        {
            return "Enter a value to encode.";
        }

        if (text.Length > 60)
        {
            return "Code 39 holds at most 60 characters.";
        }

        var bad = text.FirstOrDefault(ch => !Charset.Contains(ch, StringComparison.Ordinal));
        return bad == default
            ? null
            : $"Code 39 takes digits, upper-case letters, space and - . $ / + % only; \"{bad}\" is not allowed.";
    }

    public static LinearCode Encode(string text)
    {
        if (Validate(text) is { } problem)
        {
            throw new BarcodeFormatException(problem);
        }

        var modules = new List<bool>();
        AddCharacter(modules, Asterisk);
        foreach (var ch in text)
        {
            modules.Add(false);
            AddCharacter(modules, Encodings[Charset.IndexOf(ch, StringComparison.Ordinal)]);
        }

        modules.Add(false);
        AddCharacter(modules, Asterisk);
        return new LinearCode([.. modules], text);
    }

    private static void AddCharacter(List<bool> modules, int encoding)
    {
        for (var element = 0; element < 9; element++)
        {
            var wide = (encoding >> (8 - element) & 1) != 0;
            var bar = element % 2 == 0;
            for (var count = 0; count < (wide ? 3 : 1); count++)
            {
                modules.Add(bar);
            }
        }
    }
}

/// <summary>EAN-13, EAN-8 and UPC-A. A value without its check digit gets one; a value with it is checked.</summary>
internal static class EanEncoder
{
    private static readonly string[] LeftOdd = ["0001101", "0011001", "0010011", "0111101", "0100011", "0110001", "0101111", "0111011", "0110111", "0001011"];

    private static readonly string[] Parity = ["LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG", "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL"];

    public static int Length(BarcodeSymbology symbology) => symbology switch
    {
        BarcodeSymbology.Ean13 => 13,
        BarcodeSymbology.Ean8 => 8,
        _ => 12,
    };

    public static string? Validate(BarcodeSymbology symbology, string text)
    {
        var length = Length(symbology);
        var name = BarcodeSymbologies.DisplayName(symbology);
        if (text.Length == 0)
        {
            return "Enter a value to encode.";
        }

        if (!text.All(char.IsAsciiDigit))
        {
            return $"{name} takes digits only.";
        }

        if (text.Length != length && text.Length != length - 1)
        {
            return $"{name} takes {length - 1} digits (the check digit is added) or {length} digits with the check digit.";
        }

        if (text.Length == length && CheckDigit(text[..^1]) != text[^1] - '0')
        {
            return $"The check digit of {text} is wrong; it should be {CheckDigit(text[..^1])}.";
        }

        return null;
    }

    /// <summary>The GS1 check digit: weights 3 and 1 from the rightmost data digit.</summary>
    public static int CheckDigit(string digits)
    {
        var sum = 0;
        for (var index = 0; index < digits.Length; index++)
        {
            var weight = (digits.Length - index) % 2 == 1 ? 3 : 1;
            sum += (digits[index] - '0') * weight;
        }

        return (10 - sum % 10) % 10;
    }

    public static LinearCode Encode(BarcodeSymbology symbology, string text)
    {
        if (Validate(symbology, text) is { } problem)
        {
            throw new BarcodeFormatException(problem);
        }

        var length = Length(symbology);
        var full = text.Length == length ? text : text + CheckDigit(text).ToString(CultureInfo.InvariantCulture);
        var modules = new List<bool>(95);
        if (symbology == BarcodeSymbology.Ean8)
        {
            Add(modules, "101");
            for (var index = 0; index < 4; index++)
            {
                Add(modules, LeftOdd[full[index] - '0']);
            }

            Add(modules, "01010");
            for (var index = 4; index < 8; index++)
            {
                Add(modules, Right(full[index] - '0'));
            }

            Add(modules, "101");
            return new LinearCode([.. modules], full);
        }

        // UPC-A is an EAN-13 whose first digit is 0.
        var ean = symbology == BarcodeSymbology.UpcA ? "0" + full : full;
        var parity = Parity[ean[0] - '0'];
        Add(modules, "101");
        for (var index = 1; index <= 6; index++)
        {
            var digit = ean[index] - '0';
            Add(modules, parity[index - 1] == 'L' ? LeftOdd[digit] : LeftEven(digit));
        }

        Add(modules, "01010");
        for (var index = 7; index <= 12; index++)
        {
            Add(modules, Right(ean[index] - '0'));
        }

        Add(modules, "101");
        return new LinearCode([.. modules], full);
    }

    private static string Right(int digit) => new(LeftOdd[digit].Select(ch => ch == '0' ? '1' : '0').ToArray());

    private static string LeftEven(int digit) => new(Right(digit).Reverse().ToArray());

    private static void Add(List<bool> modules, string pattern)
    {
        foreach (var ch in pattern)
        {
            modules.Add(ch == '1');
        }
    }
}
