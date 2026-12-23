using System.Collections.Concurrent;

namespace ReportExpert.Reporting.Design.Barcodes;

/// <summary>
/// The barcode engine. Validates a value for a symbology and draws it as a PNG with whole pixels per module,
/// a quiet zone and, for linear codes, an optional human-readable line. Drawn images are cached by request,
/// so a report that prints the same value on many rows encodes it once.
/// </summary>
public sealed class BarcodeGenerator : IBarcodeGenerator
{
    /// <summary>Images larger than this (either side, in pixels) are drawn smaller.</summary>
    public const int MaxPixels = 4000;

    private const int CacheLimit = 512;

    private readonly ConcurrentDictionary<BarcodeRequest, BarcodeImage> cache = new();

    /// <summary>The instance the report engine uses.</summary>
    public static BarcodeGenerator Shared { get; } = new();

    /// <summary>How many drawn images are cached.</summary>
    public int CachedImages => cache.Count;

    public string? Validate(BarcodeSymbology symbology, string data, QrEncodingMode encoding = QrEncodingMode.Auto, QrErrorCorrection errorCorrection = QrErrorCorrection.M)
    {
        ArgumentNullException.ThrowIfNull(data);
        return symbology switch
        {
            BarcodeSymbology.QRCode => data.Length == 0 ? "Enter a value to encode." : QrEncoder.Validate(data, errorCorrection, encoding),
            BarcodeSymbology.Code128 => Code128Encoder.Validate(data),
            BarcodeSymbology.Code39 => Code39Encoder.Validate(data),
            _ => EanEncoder.Validate(symbology, data),
        };
    }

    /// <summary>Null when the colours can be used, otherwise why not.</summary>
    public static string? ValidateColors(string foreColor, string backColor)
    {
        if (!Rgba.TryParse(foreColor, out var fore) || fore.A == 0)
        {
            return $"\"{foreColor}\" is not a colour the bars can be drawn in. Use a colour name or #RRGGBB.";
        }

        if (!Rgba.TryParse(backColor, out var back))
        {
            return $"\"{backColor}\" is not a background colour. Use a colour name, #RRGGBB or Transparent.";
        }

        // Scanners need dark bars on a light background with enough contrast (WCAG ratio 3:1 or more).
        var ratio = (back.Luminance + 0.05) / (fore.Luminance + 0.05);
        return ratio < 3
            ? "The bar colour must be clearly darker than the background, or scanners cannot read the code."
            : null;
    }

    public BarcodeImage Generate(BarcodeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (cache.TryGetValue(request, out var cached))
        {
            return cached;
        }

        var image = Draw(request);
        if (cache.Count >= CacheLimit)
        {
            cache.Clear();
        }

        cache[request] = image;
        return image;
    }

    private BarcodeImage Draw(BarcodeRequest request)
    {
        var data = request.Data ?? "";
        if (Validate(request.Symbology, data, request.Encoding, request.ErrorCorrection) is { } problem)
        {
            throw new BarcodeFormatException(problem);
        }

        if (ValidateColors(request.ForeColor, request.BackColor) is { } colorProblem)
        {
            throw new BarcodeFormatException(colorProblem);
        }

        Rgba.TryParse(request.ForeColor, out var fore);
        Rgba.TryParse(request.BackColor, out var back);
        var quiet = request.QuietZone < 0 ? BarcodeSymbologies.DefaultQuietZone(request.Symbology) : Math.Min(request.QuietZone, 40);
        var width = Math.Clamp(request.WidthPixels, 16, MaxPixels);
        var height = Math.Clamp(request.HeightPixels, 16, MaxPixels);

        if (request.Symbology == BarcodeSymbology.QRCode)
        {
            var matrix = QrEncoder.Encode(data, request.ErrorCorrection, request.Encoding);
            var square = Square(matrix, quiet, Math.Min(width, height));
            return new BarcodeImage(PngWriter.Write(square, back, fore), square.GetLength(1), square.GetLength(0), data);
        }

        var code = request.Symbology switch
        {
            BarcodeSymbology.Code128 => Code128Encoder.Encode(data),
            BarcodeSymbology.Code39 => Code39Encoder.Encode(data),
            _ => EanEncoder.Encode(request.Symbology, data),
        };
        var pixels = Linear(code, quiet, width, height, request.ShowText);
        return new BarcodeImage(PngWriter.Write(pixels, back, fore), pixels.GetLength(1), pixels.GetLength(0), code.Text);
    }

    private static int ModulePixels(int modules, int target) => Math.Max(1, target / modules);

    private static bool[,] Square(bool[,] matrix, int quiet, int target)
    {
        var count = matrix.GetLength(0);
        var total = count + 2 * quiet;
        var scale = ModulePixels(total, target);
        var size = total * scale;
        var pixels = new bool[size, size];
        for (var row = 0; row < count; row++)
        {
            for (var column = 0; column < count; column++)
            {
                if (!matrix[row, column])
                {
                    continue;
                }

                var top = (row + quiet) * scale;
                var left = (column + quiet) * scale;
                for (var dy = 0; dy < scale; dy++)
                {
                    for (var dx = 0; dx < scale; dx++)
                    {
                        pixels[top + dy, left + dx] = true;
                    }
                }
            }
        }

        return pixels;
    }

    private static bool[,] Linear(LinearCode code, int quiet, int targetWidth, int targetHeight, bool showText)
    {
        var total = code.Modules.Length + 2 * quiet;
        var scale = ModulePixels(total, targetWidth);
        var width = total * scale;
        var barsWidth = code.Modules.Length * scale;

        var textScale = 0;
        var textBlock = 0;
        if (showText && code.Text.Length > 0)
        {
            // As large as fits under the bars, and no taller than a fifth of the image.
            textScale = Math.Max(1, Math.Min(barsWidth / Math.Max(1, LabelFont.Width(code.Text)), targetHeight / 5 / LabelFont.GlyphHeight));
            textBlock = (LabelFont.GlyphHeight + 3) * textScale;
        }

        var height = Math.Max(targetHeight, textBlock + Math.Max(8, scale * 10));
        var barHeight = height - textBlock;
        var pixels = new bool[height, width];
        for (var module = 0; module < code.Modules.Length; module++)
        {
            if (!code.Modules[module])
            {
                continue;
            }

            var left = (module + quiet) * scale;
            for (var y = 0; y < barHeight; y++)
            {
                for (var dx = 0; dx < scale; dx++)
                {
                    pixels[y, left + dx] = true;
                }
            }
        }

        if (textScale > 0)
        {
            var textWidth = LabelFont.Width(code.Text) * textScale;
            var left = Math.Max(0, (width - textWidth) / 2);
            LabelFont.Draw(pixels, code.Text, left, barHeight + 2 * textScale, textScale);
        }

        return pixels;
    }
}
