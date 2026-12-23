using System.Buffers.Binary;
using System.IO.Compression;

namespace ReportExpert.Reporting.Design.Barcodes;

/// <summary>
/// Writes a two-colour image as a 1-bit indexed PNG: palette entry 0 is the background, 1 the foreground.
/// A transparent background gets a tRNS entry. 300 DPI is recorded so reports size the image correctly.
/// </summary>
internal static class PngWriter
{
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[] Write(bool[,] pixels, Rgba background, Rgba foreground, int dotsPerInch = 300)
    {
        var height = pixels.GetLength(0);
        var width = pixels.GetLength(1);
        using var output = new MemoryStream();
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(0), width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 1; // bit depth
        header[9] = 3; // indexed colour
        Chunk(output, "IHDR", header);
        Chunk(output, "PLTE", [background.R, background.G, background.B, foreground.R, foreground.G, foreground.B]);
        if (background.A < 255 || foreground.A < 255)
        {
            Chunk(output, "tRNS", [background.A, foreground.A]);
        }

        var physical = new byte[9];
        var perMetre = (int)Math.Round(dotsPerInch / 0.0254);
        BinaryPrimitives.WriteInt32BigEndian(physical.AsSpan(0), perMetre);
        BinaryPrimitives.WriteInt32BigEndian(physical.AsSpan(4), perMetre);
        physical[8] = 1;
        Chunk(output, "pHYs", physical);

        var stride = (width + 7) / 8;
        var raw = new byte[(stride + 1) * height];
        for (var y = 0; y < height; y++)
        {
            var row = y * (stride + 1);
            for (var x = 0; x < width; x++)
            {
                if (pixels[y, x])
                {
                    raw[row + 1 + (x >> 3)] |= (byte)(0x80 >> (x & 7));
                }
            }
        }

        using (var compressed = new MemoryStream())
        {
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            {
                zlib.Write(raw);
            }

            Chunk(output, "IDAT", compressed.ToArray());
        }

        Chunk(output, "IEND", []);
        return output.ToArray();
    }

    private static void Chunk(Stream output, string type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        output.Write(length);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);
        var crc = Crc(Crc(0xFFFFFFFFu, typeBytes), data) ^ 0xFFFFFFFFu;
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        output.Write(crcBytes);
    }

    internal static uint Crc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var value in data)
        {
            crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}

/// <summary>An 8-bit RGBA colour.</summary>
internal readonly record struct Rgba(byte R, byte G, byte B, byte A = 255)
{
    public static readonly Rgba Black = new(0, 0, 0);

    public static readonly Rgba White = new(255, 255, 255);

    /// <summary>Relative luminance (0 black – 1 white), with a transparent colour counted as white paper.</summary>
    public double Luminance
    {
        get
        {
            if (A == 0)
            {
                return 1;
            }

            static double Channel(byte value)
            {
                var c = value / 255.0;
                return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * Channel(R) + 0.7152 * Channel(G) + 0.0722 * Channel(B);
        }
    }

    private static readonly Dictionary<string, Rgba> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Black"] = Black,
        ["White"] = White,
        ["Transparent"] = new(255, 255, 255, 0),
        ["Red"] = new(255, 0, 0),
        ["DarkRed"] = new(139, 0, 0),
        ["Green"] = new(0, 128, 0),
        ["DarkGreen"] = new(0, 100, 0),
        ["Blue"] = new(0, 0, 255),
        ["DarkBlue"] = new(0, 0, 139),
        ["Navy"] = new(0, 0, 128),
        ["Maroon"] = new(128, 0, 0),
        ["Purple"] = new(128, 0, 128),
        ["Teal"] = new(0, 128, 128),
        ["Gray"] = new(128, 128, 128),
        ["DimGray"] = new(105, 105, 105),
        ["DarkSlateGray"] = new(47, 79, 79),
        ["Silver"] = new(192, 192, 192),
        ["LightGray"] = new(211, 211, 211),
        ["WhiteSmoke"] = new(245, 245, 245),
        ["Ivory"] = new(255, 255, 240),
        ["Yellow"] = new(255, 255, 0),
        ["LightYellow"] = new(255, 255, 224),
        ["Orange"] = new(255, 165, 0),
    };

    /// <summary>Parses <c>#RGB</c>, <c>#RRGGBB</c>, <c>#AARRGGBB</c> (as RDL writes alpha first) or a common colour name.</summary>
    public static bool TryParse(string? text, out Rgba color)
    {
        color = Black;
        var value = text?.Trim() ?? "";
        if (Named.TryGetValue(value, out color))
        {
            return true;
        }

        if (!value.StartsWith('#') || !value[1..].All(char.IsAsciiHexDigit))
        {
            return false;
        }

        var hex = value[1..];
        static byte Byte(string hex, int index) => Convert.ToByte(hex.Substring(index, 2), 16);
        switch (hex.Length)
        {
            case 3:
                color = new Rgba(Convert.ToByte(new string(hex[0], 2), 16), Convert.ToByte(new string(hex[1], 2), 16), Convert.ToByte(new string(hex[2], 2), 16));
                return true;
            case 6:
                color = new Rgba(Byte(hex, 0), Byte(hex, 2), Byte(hex, 4));
                return true;
            case 8:
                color = new Rgba(Byte(hex, 2), Byte(hex, 4), Byte(hex, 6), Byte(hex, 0));
                return true;
            default:
                return false;
        }
    }
}
