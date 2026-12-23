namespace ReportExpert.Reporting.Design.Barcodes;

/// <summary>The symbologies the barcode engine draws.</summary>
public enum BarcodeSymbology
{
    /// <summary>QR Code (ISO/IEC 18004), 2D.</summary>
    QRCode,

    /// <summary>Code 128 (ISO/IEC 15417), full ASCII, 1D.</summary>
    Code128,

    /// <summary>Code 39 (ISO/IEC 16388): digits, upper-case letters and <c>- . $ / + %</c> and space, 1D.</summary>
    Code39,

    /// <summary>EAN-13 (GTIN-13), 1D.</summary>
    Ean13,

    /// <summary>EAN-8 (GTIN-8), 1D.</summary>
    Ean8,

    /// <summary>UPC-A (GTIN-12), 1D.</summary>
    UpcA,
}

/// <summary>QR error correction level: the share of the symbol that can be damaged and still read.</summary>
public enum QrErrorCorrection
{
    /// <summary>About 7%.</summary>
    L,

    /// <summary>About 15%.</summary>
    M,

    /// <summary>About 25%.</summary>
    Q,

    /// <summary>About 30%.</summary>
    H,
}

/// <summary>How QR data is encoded. <see cref="Auto"/> picks the most compact mode the text allows.</summary>
public enum QrEncodingMode
{
    Auto,
    Numeric,
    Alphanumeric,
    Byte,
}

/// <summary>
/// What to draw. <see cref="WidthPixels"/> and <see cref="HeightPixels"/> are the target size; the image is
/// drawn with whole pixels per module, so it can be a little smaller. A QR code is always square.
/// </summary>
public sealed record BarcodeRequest(
    BarcodeSymbology Symbology,
    string Data,
    int WidthPixels,
    int HeightPixels,
    QrErrorCorrection ErrorCorrection = QrErrorCorrection.M,
    QrEncodingMode Encoding = QrEncodingMode.Auto,
    string ForeColor = "#000000",
    string BackColor = "#FFFFFF",
    int QuietZone = -1,
    bool ShowText = false);

/// <summary>A drawn barcode: PNG bytes, the pixel size and the text that was encoded (with any check digit).</summary>
public sealed record BarcodeImage(byte[] Png, int Width, int Height, string EncodedText);

/// <summary>Why a value cannot be drawn in a symbology. <see cref="Exception.Message"/> is shown to the user.</summary>
public sealed class BarcodeFormatException(string message) : Exception(message);

/// <summary>The barcode engine: validates values and draws them as PNG images.</summary>
public interface IBarcodeGenerator
{
    /// <summary>Draws a barcode. Throws <see cref="BarcodeFormatException"/> when the data does not fit the symbology.</summary>
    BarcodeImage Generate(BarcodeRequest request);

    /// <summary>Null when <paramref name="data"/> can be drawn in <paramref name="symbology"/>, otherwise the reason.</summary>
    string? Validate(BarcodeSymbology symbology, string data, QrEncodingMode encoding = QrEncodingMode.Auto, QrErrorCorrection errorCorrection = QrErrorCorrection.M);
}

/// <summary>Names, defaults and samples per symbology.</summary>
public static class BarcodeSymbologies
{
    public static IReadOnlyList<BarcodeSymbology> All { get; } = Enum.GetValues<BarcodeSymbology>();

    public static bool IsTwoDimensional(BarcodeSymbology symbology) => symbology == BarcodeSymbology.QRCode;

    /// <summary>The name stored in layouts and shown in the Properties pane.</summary>
    public static string Name(BarcodeSymbology symbology) => symbology switch
    {
        BarcodeSymbology.QRCode => "QRCode",
        BarcodeSymbology.Code128 => "Code128",
        BarcodeSymbology.Code39 => "Code39",
        BarcodeSymbology.Ean13 => "EAN13",
        BarcodeSymbology.Ean8 => "EAN8",
        _ => "UPCA",
    };

    public static string DisplayName(BarcodeSymbology symbology) => symbology switch
    {
        BarcodeSymbology.QRCode => "QR code",
        BarcodeSymbology.Code128 => "Code 128",
        BarcodeSymbology.Code39 => "Code 39",
        BarcodeSymbology.Ean13 => "EAN-13",
        BarcodeSymbology.Ean8 => "EAN-8",
        _ => "UPC-A",
    };

    public static bool TryParse(string? text, out BarcodeSymbology symbology)
    {
        foreach (var candidate in All)
        {
            if (string.Equals(Name(candidate), text?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                symbology = candidate;
                return true;
            }
        }

        symbology = BarcodeSymbology.QRCode;
        return false;
    }

    /// <summary>Quiet zone in modules: 4 for QR, 10 for the linear symbologies.</summary>
    public static int DefaultQuietZone(BarcodeSymbology symbology) => symbology switch
    {
        BarcodeSymbology.QRCode => 4,
        BarcodeSymbology.Ean8 => 7,
        _ => 10,
    };

    /// <summary>A valid value, used on a new item and on the design surface while the value is an expression.</summary>
    public static string Sample(BarcodeSymbology symbology) => symbology switch
    {
        BarcodeSymbology.QRCode => "Report Expert",
        BarcodeSymbology.Code128 => "REX-0001",
        BarcodeSymbology.Code39 => "REX-0001",
        BarcodeSymbology.Ean13 => "5901234123457",
        BarcodeSymbology.Ean8 => "96385074",
        _ => "036000291452",
    };
}
