using System.Buffers.Binary;
using System.IO.Compression;
using ReportExpert.Reporting.Design.Barcodes;

namespace ReportExpert.Reporting.Design.Tests.Barcodes;

public sealed class BarcodeGeneratorTests
{
    [Fact]
    public void PngHasValidChunksAndThePixelsDrawn()
    {
        var pixels = new bool[3, 10];
        pixels[0, 0] = true;
        pixels[2, 9] = true;

        var png = PngWriter.Write(pixels, Rgba.White, Rgba.Black);
        var chunks = Chunks(png);

        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        Assert.Equal(["IHDR", "PLTE", "pHYs", "IDAT", "IEND"], chunks.Select(chunk => chunk.Type));
        Assert.All(chunks, chunk => Assert.True(chunk.CrcValid, chunk.Type));
        var header = chunks[0].Data;
        Assert.Equal(10, BinaryPrimitives.ReadInt32BigEndian(header));
        Assert.Equal(3, BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4)));
        using var inflated = new MemoryStream();
        using (var zlib = new ZLibStream(new MemoryStream(chunks[3].Data), CompressionMode.Decompress))
        {
            zlib.CopyTo(inflated);
        }

        var raw = inflated.ToArray();
        Assert.Equal(3 * 3, raw.Length);                 // three rows of filter byte + two bytes
        Assert.Equal(0x80, raw[1]);                      // (0,0) dark
        Assert.Equal(0x40, raw[2 * 3 + 2]);              // (2,9) dark
    }

    [Fact]
    public void TransparentBackgroundAddsATransparencyChunk()
    {
        Assert.True(Rgba.TryParse("Transparent", out var clear));

        var png = PngWriter.Write(new bool[1, 1], clear, Rgba.Black);

        Assert.Contains("tRNS", Chunks(png).Select(chunk => chunk.Type));
    }

    [Fact]
    public void QrImagesAreSquareWithWholePixelsPerModule()
    {
        var generator = new BarcodeGenerator();

        var image = generator.Generate(new BarcodeRequest(BarcodeSymbology.QRCode, "HELLO WORLD", 300, 200));

        // Version 1 (21 modules) plus a quiet zone of 4 on each side: 29 modules at 6 pixels.
        Assert.Equal(174, image.Width);
        Assert.Equal(image.Width, image.Height);
    }

    [Fact]
    public void LinearImagesFillTheRequestedHeightAndCarryTheCheckDigit()
    {
        var generator = new BarcodeGenerator();

        var image = generator.Generate(new BarcodeRequest(BarcodeSymbology.Ean13, "590123412345", 660, 240, ShowText: true));

        Assert.Equal("5901234123457", image.EncodedText);
        Assert.Equal(240, image.Height);
        Assert.Equal((95 + 20) * 5, image.Width);
    }

    [Fact]
    public void RepeatedRequestsAreServedFromTheCache()
    {
        var generator = new BarcodeGenerator();
        var request = new BarcodeRequest(BarcodeSymbology.Code128, "INV-0001", 600, 150);

        var first = generator.Generate(request);
        var second = generator.Generate(request with { });

        Assert.Same(first, second);
        Assert.Equal(1, generator.CachedImages);
    }

    [Theory]
    [InlineData("#FFFFFF", "#FFFFFF")]
    [InlineData("#777777", "#888888")]
    [InlineData("Transparent", "White")]
    [InlineData("notacolour", "White")]
    public void ColoursThatCannotScanAreRefused(string fore, string back)
    {
        Assert.NotNull(BarcodeGenerator.ValidateColors(fore, back));
        Assert.Throws<BarcodeFormatException>(() => new BarcodeGenerator().Generate(new BarcodeRequest(BarcodeSymbology.QRCode, "A", 100, 100, ForeColor: fore, BackColor: back)));
    }

    [Theory]
    [InlineData("#0F3D5E", "White")]
    [InlineData("Black", "Transparent")]
    [InlineData("#000", "#FFFFE0")]
    public void DarkOnLightColoursAreAccepted(string fore, string back) =>
        Assert.Null(BarcodeGenerator.ValidateColors(fore, back));

    [Fact]
    public void InvalidDataIsRefusedWithTheSymbologysReason()
    {
        var exception = Assert.Throws<BarcodeFormatException>(() => new BarcodeGenerator().Generate(new BarcodeRequest(BarcodeSymbology.Ean8, "ABC", 100, 100)));

        Assert.Contains("digits only", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EverySymbologyDrawsItsSample()
    {
        var generator = new BarcodeGenerator();
        foreach (var symbology in BarcodeSymbologies.All)
        {
            Assert.Null(generator.Validate(symbology, BarcodeSymbologies.Sample(symbology)));
            var image = generator.Generate(new BarcodeRequest(symbology, BarcodeSymbologies.Sample(symbology), 600, 300, ShowText: true));
            Assert.True(image.Png.Length > 50);
            Assert.True(BarcodeSymbologies.TryParse(BarcodeSymbologies.Name(symbology), out var parsed));
            Assert.Equal(symbology, parsed);
        }
    }

    private static List<(string Type, byte[] Data, bool CrcValid)> Chunks(byte[] png)
    {
        var result = new List<(string, byte[], bool)>();
        for (var offset = 8; offset < png.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(offset));
            var type = System.Text.Encoding.ASCII.GetString(png, offset + 4, 4);
            var data = png.AsSpan(offset + 8, length).ToArray();
            var crc = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset + 8 + length));
            var computed = PngWriter.Crc(0xFFFFFFFFu, png.AsSpan(offset + 4, length + 4)) ^ 0xFFFFFFFFu;
            result.Add((type, data, crc == computed));
            offset += 12 + length;
        }

        return result;
    }
}
