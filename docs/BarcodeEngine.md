# Barcode engine

Technical notes on REX's barcode and QR-code engine (new in 3.0 "Colobus"), and how to use it from code. For
using barcodes in the designer, see [Barcodes.md](Barcodes.md).

## Goals

- **No dependencies.** The encoders, the PNG writer and the label font are REX's own code
  (`src/ReportExpert.Reporting.Design/Barcodes`). They use only the .NET base library, so the engine runs and is
  tested on Linux like the rest of `Reporting.Design`. No GDI+, no fonts, no NuGet packages.
- **Valid layouts everywhere.** A barcode is a standard RDL `Image`. Business Central, ReportViewer and other
  RDLC tools print it without REX.
- **Live data in REX.** Preview and export draw each barcode from the report's data, per row where needed.
- **Same rules for every front end.** The designer, `rdlc-mcp` and Rex all go through `IReportDesignService`;
  the barcode rules live in the engine only.

## Components

| Type | Responsibility |
| --- | --- |
| `BarcodeSymbology`, `QrErrorCorrection`, `QrEncodingMode`, `BarcodeRequest`, `BarcodeImage` | Public model (`BarcodeTypes.cs`) |
| `BarcodeSymbologies` | Names stored in layouts, display names, default quiet zones, samples |
| `IBarcodeGenerator` / `BarcodeGenerator` | Validation and drawing, with a cache keyed by request |
| `QrEncoder`, `ReedSolomon` | QR Code model 2 (ISO/IEC 18004): versions 1–40, levels L/M/Q/H, numeric, alphanumeric and byte (UTF-8) modes, all 8 masks with penalty scoring |
| `Code128Encoder` | Code 128 (ISO/IEC 15417) with automatic code sets A/B/C and the modulo-103 check symbol |
| `Code39Encoder` | Code 39 (ISO/IEC 16388), 3:1 wide-to-narrow ratio, no check character |
| `EanEncoder` | EAN-13, EAN-8 and UPC-A with GS1 check digits (added or verified) |
| `PngWriter`, `Rgba` | 1-bit indexed PNG with palette, optional transparency (`tRNS`) and 300 DPI (`pHYs`); colour parsing and luminance |
| `LabelFont` | 5×7 bitmap font for the human-readable line |
| `BarcodeExpression`, `BarcodeScope` | Parses and evaluates barcode values against row, parameters and aggregates |
| `ReportBarcodes` | RDL integration: settings element, design-time drawing, Properties pane keys, render-time binding |

## Drawing

`BarcodeGenerator.Generate(BarcodeRequest)`:

1. Validates the data for the symbology (`Validate`) and the colours (`ValidateColors`: parseable, bars not
   transparent, WCAG contrast ratio ≥ 3:1 with transparent counted as white).
2. Encodes it to modules: a square `bool[,]` for QR, a `bool[]` of bars for linear codes.
3. Scales it to the target size with a **whole number of pixels per module** (at least 1). A QR code is square
   and fits the smaller side. A linear code fills the width and the requested height, minus the text line.
4. Adds the quiet zone (default 4 modules for QR, 7 for EAN-8, 10 for the others; 0–40 allowed).
5. Optionally draws the text under linear codes with `LabelFont`, scaled to fit under the bars and at most a
   fifth of the height. Lower-case letters are drawn as capitals.
6. Writes a 1-bit PNG. A typical QR code is about 1 KB.

Images are capped at 4,000 pixels a side. The cache holds up to 512 images and is cleared when it is full.
`BarcodeRequest` is a record, so equal requests hit the cache. A report that prints the same value on many
rows encodes it once.

## Layout format

```xml
<Image Name="QRCode1">
  <Source>Embedded</Source>
  <Value>RexBarcode_QRCode1</Value>
  <Sizing>FitProportional</Sizing>
  <Top>0.1in</Top><Left>5.5in</Left><Height>1.00in</Height><Width>1.00in</Width>
  <Style><Border><Style>None</Style></Border></Style>
  <rex:Barcode xmlns:rex="urn:n1erp:rex:barcode:1">
    <rex:Symbology>QRCode</rex:Symbology>
    <rex:Value>="INV-" &amp; Fields!No_.Value</rex:Value>
    <rex:ErrorCorrection>M</rex:ErrorCorrection>
    <rex:Encoding>Auto</rex:Encoding>
    <rex:ForeColor>#000000</rex:ForeColor>
    <rex:BackColor>#FFFFFF</rex:BackColor>
    <rex:QuietZone></rex:QuietZone>          <!-- empty: the symbology's default -->
    <rex:ShowText>false</rex:ShowText>
    <rex:ImageField></rex:ImageField>
  </rex:Barcode>
</Image>
...
<EmbeddedImages>
  <EmbeddedImage Name="RexBarcode_QRCode1"><MIMEType>image/png</MIMEType><ImageData>…</ImageData></EmbeddedImage>
</EmbeddedImages>
```

- The RDL schema lets report items carry elements from other namespaces, and processors skip them.
  `BarcodeDesignTests.TheSavedLayoutRendersInReportViewerWithoutREX` loads a saved layout in ReportViewer as
  it is, to keep it that way.
- The settings element is not a `CustomProperty` on purpose: a custom property value starting with `=` is
  evaluated by the processor, which would compile the barcode expression in Business Central.
- The embedded drawing is named `RexBarcode_<item>`. It belongs to the item: the image manager does not list
  it, and it is removed with the item.
- With `ImageField` set, the image is bound to the dataset instead: `Source` `Database`, `Value`
  `=Convert.FromBase64String(Fields!<field>.Value)`, `MIMEType` `image/png`. No drawing is embedded.

## Design time

`ReportBarcodes.Refresh` runs in `ReportDesignService.Prepare`, which runs after every change (`ChangeAsync`).
It brings each barcode's image in line with its settings and its current size, and deletes the drawings of
removed barcodes. Moving, resizing, copying, pasting and undo therefore need no barcode-specific code.

The drawing shows the value when it is known without data (text, or literals only). Otherwise it shows the
symbology's sample (`BarcodeSymbologies.Sample`). `ReportBarcodes.Describe` builds the `DesignBarcode` that
`DesignItem.Barcode` carries to the designer: the preview data URI, whether the value is dynamic, a `Problem`
(why it cannot be drawn) and a `Note` (Business Central advice).

`ReportPropertySheet` resolves a barcode image to the kind `Barcode`, with the keys `Symbology`,
`BarcodeValue`, `BarcodeField`, `ErrorCorrection` and `Encoding` (QR only), `ShowText` (linear only),
`QuietZone`, `BarColor`, `BarcodeBackground` and `BcImageField`. `ReportBarcodes.Set` validates each change
and throws `ReportDesignException(ReportCodes.InvalidBarcode, detail)`; the detail is the user-facing reason.

## Render time

```mermaid
sequenceDiagram
    participant R as ReportRenderer
    participant D as ReportDataSources
    participant B as ReportBarcodes
    participant G as BarcodeGenerator
    participant X as ReportExportService
    R->>D: read each dataset
    D-->>R: DataTables
    R->>B: PrepareForRender(document, tables, parameters)
    loop each barcode image
        B->>B: evaluate the value's scope (data region dataset, parameters, First/Last)
        alt value reads row fields
            B->>G: Generate per row (cached)
            B->>B: add byte[] column RexBarcode_<item>, a Field, bind Image to it
        else fixed for the report
            B->>G: Generate once
            B->>B: embed RexBarcode_<item>, bind Image to it
        end
    end
    R->>R: write report.rdlc
    R->>X: ExportAsync(rdlc, tables, …)
```

- The dataset is that of the nearest data region (`Tablix` or `Chart` with a `DataSetName`), or the report's
  first dataset.
- A row whose value is empty gets `DBNull` and prints nothing. A value that cannot be drawn throws
  `InvalidBarcode` naming the item, the row and the reason.
- Parameters are the values the renderer passes to ReportViewer, with the values data sources received as a
  fallback (expression defaults such as `=Today()` evaluated by `ReportDefaultExpressions`).
- `PrepareForRender` runs on the render copy only. The stored layout is not changed.

## Using the engine from code

The generator is registered by `AddReportDesign()`:

```csharp
using ReportExpert.Reporting.Design.Barcodes;

var generator = serviceProvider.GetRequiredService<IBarcodeGenerator>();   // or BarcodeGenerator.Shared

if (generator.Validate(BarcodeSymbology.Ean13, "590123412345") is { } problem)
{
    Console.WriteLine(problem);
}

var image = generator.Generate(new BarcodeRequest(
    BarcodeSymbology.QRCode,
    "https://example.com/invoices/INV-0042",
    WidthPixels: 600,
    HeightPixels: 600,
    ErrorCorrection: QrErrorCorrection.Q,
    ForeColor: "#0F3D5E",
    BackColor: "Transparent"));

File.WriteAllBytes("invoice-qr.png", image.Png);   // image.Width × image.Height pixels, 300 DPI
```

To add a barcode to a layout, use the design service like the toolbox does:

```csharp
var model = await design.OpenFileAsync(path, ct);
model = await design.PlaceAsync(model.Id, "Barcode:Code128", leftInches: 0.5, topInches: 0.2, ct);
var item = model.SelectedItem!;
model = await design.SetPropertyAsync(model.Id, item, "BarcodeField", "No_", ct);
model = await design.SetPropertyAsync(model.Id, item, "ShowText", "true", ct);
await design.SaveToFileAsync(model.Id, path, ct);
```

### Adding a symbology

1. Add the value to `BarcodeSymbology`, and its name, display name, quiet zone and a valid sample to
   `BarcodeSymbologies`.
2. Write the encoder in `Barcodes/` (return a `LinearCode`, or a `bool[,]` for 2D) with a `Validate` method
   whose messages tell the user what to change.
3. Route it in `BarcodeGenerator.Validate` and `Draw`.
4. Add a toolbox entry in `ReportCenterViewModel.Designer.cs` (`Barcode:<Name>`).
5. Tests: known vectors and a read-back in `tests/ReportExpert.Reporting.Design.Tests/Barcodes`. Then check
   real images with an independent decoder, as described below.

## Testing

`tests/ReportExpert.Reporting.Design.Tests/Barcodes`:

| Test class | Covers |
| --- | --- |
| `QrEncoderTests` | Capacity, format bits and alignment positions from the standard; the "HELLO WORLD" 1-M codewords; read-back through an independent decoder (`QrTestDecoder`: format bits, unmasking, Reed–Solomon syndromes, segment decoding) up to version 40 |
| `LinearEncoderTests` | Code 128 patterns, code-set choice and read-back with checksum; Code 39 structure; GS1 check digits; EAN-13 read-back; UPC-A = EAN-13 with a leading 0 |
| `BarcodeGeneratorTests` | PNG chunks, CRCs and pixels; sizes; cache; colour rules |
| `BarcodeExpressionTests` | Supported and refused expressions, per-row detection |
| `BarcodeDesignTests` | Toolbox, properties, validation, field binding, `BcImageField`, resize/remove, save and reopen, ReportViewer loading the saved layout, PDF/Excel/Word rendering with one barcode per row, row errors |
| `DesignToolTests` (MCP) | An agent places and configures a QR code |

PDF checks run on Windows only (ReportViewer measures text with GDI+).

Before 3.0 was released, the generated images were also decoded with independent readers: zxing-cpp and
OpenCV. That covered 172 symbols (QR versions 1–40 at every level and mode, and random Code 128 including
control characters), the EAN/UPC samples, and a PDF exported by the full pipeline with 25 per-row QR codes.
To repeat this after changing an encoder, write the images to a folder (as `BarcodeGenerator.Generate` returns
them) and decode them with `zxing-cpp`. Compare raw bytes for Code 128 values with control characters.
