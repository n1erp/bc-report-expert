# Barcodes and QR codes

REX 3.0 "Colobus" draws barcodes and QR codes in RDLC layouts with its own engine. No barcode font, custom
assembly or `<Code>` block is involved. A barcode can show fixed text, a parameter, or a dataset field, so a
table can print one barcode per row.

How the engine works and how to call it from code: [BarcodeEngine.md](BarcodeEngine.md).

## Add a barcode

1. Open a layout in the designer.
2. In the **Widgets** panel, open **Barcode & QR code** and click a symbology, or drag it onto the page.
3. Set its value in the Properties pane, in **Barcode › BarcodeValue**, or pick a field in **BarcodeField**.
   Double-clicking the barcode also opens the value in the expression editor.
4. Preview. REX draws every barcode from the report's data.

The design surface shows the barcode as it prints, on white paper whatever the theme. A badge in the top-right
corner marks:

| Badge | Meaning |
| --- | --- |
| Blue (data) | The value is an expression. The surface shows the symbology's sample; preview and export draw the real value. |
| Red (error) | The settings cannot be drawn. The tooltip says why. |

## Symbologies

| Toolbox | `Symbology` | Holds | Length | Typical use |
| --- | --- | --- | --- | --- |
| QR code | `QRCode` | Any text (UTF-8) | Up to 7,089 digits, 4,296 alphanumeric characters or 2,953 bytes at level L | URLs, payment data, invoice references |
| Code 128 | `Code128` | ASCII 0–127 | Up to 80 characters | Document and item numbers, shipping labels |
| Code 39 | `Code39` | `0-9 A-Z - . $ / + %` and space | Up to 60 characters | Older warehouse and industrial systems |
| EAN-13 | `EAN13` | Digits | 12 digits (check digit added) or 13 | Retail products (GTIN-13) |
| EAN-8 | `EAN8` | Digits | 7 digits (check digit added) or 8 | Small retail packages |
| UPC-A | `UPCA` | Digits | 11 digits (check digit added) or 12 | Retail products in North America |

Code 128 switches between its code sets by itself: it uses set C for runs of digits, so numbers are compact.

## Properties

All barcode settings are in the **Barcode** section of the Properties pane. The **Appearance**, **Position**,
**Visibility** and **Interactivity** sections work as for any image.

### Common settings

| Property | Values | Default | Notes |
| --- | --- | --- | --- |
| `Symbology` | See the table above | The toolbox choice | Changing it keeps the value if the new symbology can hold it. Otherwise the value becomes the new symbology's sample. |
| `BarcodeValue` | Text or an expression | A sample | See [Values and expressions](#values-and-expressions). Text is checked as you type it: an EAN-13 with letters or a wrong check digit is refused with the reason. |
| `BarcodeField` | A field of the item's dataset | — | Shortcut: sets `BarcodeValue` to `=Fields!<field>.Value`. |
| `QuietZone` | 0–40 modules | 4 for QR, 7 for EAN-8, 10 for others | The blank margin scanners need. Reduce it only when the item sits on a white area. |
| `BarColor` | Colour name or `#RRGGBB` | `#000000` | |
| `BarcodeBackground` | Colour name, `#RRGGBB` or `Transparent` | `#FFFFFF` | |
| `BcImageField` | A field of the item's dataset | — | See [Business Central](#business-central). |

Bars must be clearly darker than the background: REX refuses colours with a contrast ratio below 3:1,
because scanners cannot read them. `Transparent` counts as white paper.

### Linear barcodes (Code 128, Code 39, EAN, UPC)

| Property | Values | Default | Notes |
| --- | --- | --- | --- |
| `ShowText` | `true`, `false` | `true` | Prints the encoded text under the bars, with the check digit for EAN and UPC. |

### QR codes

| Property | Values | Default | Notes |
| --- | --- | --- | --- |
| `ErrorCorrection` | `L` (≈7 %), `M` (≈15 %), `Q` (≈25 %), `H` (≈30 %) | `M` | How much of the symbol can be damaged and still read. A higher level makes the code denser. Use `H` if a logo will cover part of the code. |
| `Encoding` | `Auto`, `Numeric`, `Alphanumeric`, `Byte` | `Auto` | `Auto` picks the most compact mode the text allows. `Numeric` takes digits only. `Alphanumeric` takes digits, capital letters, space and `$ % * + - . / :`. `Byte` takes any text, as UTF-8. |

The QR version (size) is chosen automatically: the smallest one that holds the value.

### Size

The barcode fills its item: a QR code is drawn square and centred, and a linear barcode fills the width. REX
draws at 300 DPI with a whole number of pixels per module, so bars stay sharp in print. For reliable scanning:

- QR codes: at least 2 cm (0.8 in) square for short values, larger for long ones.
- EAN-13 and UPC-A: about 3.7 cm × 2.6 cm (1.5 in × 1 in), the 100 % size.
- Code 128 and Code 39: give long values enough width. The narrowest bar should stay above about 0.25 mm.

## Values and expressions

`BarcodeValue` is either fixed text or an expression that starts with `=`. REX evaluates the expression when
it renders, so it supports the forms below. The expression editor offers the fields and parameters.

| Form | Example |
| --- | --- |
| A field of the current row | `=Fields!No_.Value` |
| A parameter | `=Parameters!DocumentNo.Value` |
| The first or last row of a dataset | `=First(Fields!CompanyName.Value, "DataSet_Result")` |
| Text | `="INV-"` |
| Joined with `&` | `="INV-" & Fields!No_.Value` |
| `Trim`, `LTrim`, `RTrim`, `UCase`, `LCase`, `CStr` | `=UCase(Trim(Fields!Code.Value))` |

Other expressions (arithmetic, `IIf`, `Format`, `Code.` functions) are refused with a message listing the
supported forms. To print a computed value, compute it in the dataset (in AL for Business Central), or in a
hidden text box's dataset field, and bind the barcode to that field.

Values read from data are converted with the invariant culture: `1234.5`, and dates as `2026-12-23`.

### One barcode per row

Put the barcode in a table or list row. A value that reads `Fields!…` then gives each row its own barcode, from
that row's data. Outside a data region, the value reads the first row of the report's first dataset, as a text
box does.

### Empty and invalid data

- An empty value prints nothing (for that row).
- A value the symbology cannot hold stops the preview with the item, the row and the reason, for example:
  *"CustomerBarcode, row 3: "AB-12" cannot be drawn as EAN-13. EAN-13 takes digits only."*

## Examples

**Invoice reference on a sales invoice**

- Symbology `Code128`, BarcodeValue `=Fields!No_SalesInvoiceHeader.Value`, ShowText `true`.

**Payment QR code (for example EPC / SEPA credit transfer)**

Build the payload in AL as one text field, with the lines the payment standard requires separated by line
feeds, and bind to it:

- Symbology `QRCode`, BarcodeField `PaymentQRText`, ErrorCorrection `M`, size 3 cm × 3 cm.

**Link to an online document**

- Symbology `QRCode`, BarcodeValue `="https://portal.example.com/invoices/" & Fields!No_.Value`.

**Product labels with EAN-13**

- A list with one cell per item; inside it, Symbology `EAN13`, BarcodeField `GTIN`. Values with 12 digits get
  their check digit; values with 13 digits are checked.

## Business Central

Business Central renders RDLC layouts on its own server, without REX. A barcode is saved as a standard RDL
`Image`, so the layout stays valid there:

| Value | What Business Central prints |
| --- | --- |
| Fixed text | The barcode, exactly as in REX (it is embedded in the layout). |
| An expression | The sample drawn on the design surface, **not** the row's value. The tooltip says so. |
| `BcImageField` set | The image in that dataset field: live values, one per row. |

To print live barcodes in Business Central, have the report's AL code encode the barcode image (for example
with Business Central's barcode image providers) and add it to the dataset as Base64 text. Then set
**BcImageField** to that column. The layout binds the image to
`=Convert.FromBase64String(Fields!<column>.Value)`. Keep `BarcodeValue` set to the text the image encodes, so
REX previews the same barcode from sample or attached data. If `BarcodeValue` is empty, REX shows the field's
image as it is.

The barcode settings are stored in a `rex:Barcode` element inside the image (namespace
`urn:n1erp:rex:barcode:1`). ReportViewer and Business Central skip it, and REX reads it back when the layout is
opened again. Report Builder may drop it when it saves the layout. The image then stays, but REX no longer
treats it as a barcode.

## Agents and Rex

The `rdlc-mcp` tools place and configure barcodes like any item: `place_rdl_report_item` with kind
`Barcode:QRCode`, `Barcode:Code128`, `Barcode:Code39`, `Barcode:EAN13`, `Barcode:EAN8` or `Barcode:UPCA`, then
`set_rdl_item_property` with the property names above. Rex uses the same tools.
