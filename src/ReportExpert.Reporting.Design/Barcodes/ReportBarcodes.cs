using System.Data;
using System.Globalization;
using System.Xml.Linq;
using ReportExpert.Rdl.Core;

namespace ReportExpert.Reporting.Design.Barcodes;

/// <summary>
/// Barcode report items. A barcode is an RDL <c>Image</c> that carries its settings in a
/// <c>rex:Barcode</c> element (namespace <see cref="Ns"/>), which ReportViewer and Business Central skip.
/// <list type="bullet">
/// <item>In the saved layout the image is the drawn barcode, embedded as <c>RexBarcode_&lt;item&gt;</c>, so the
/// layout prints in any RDLC host. When <c>BcImageField</c> is set, the image is bound to that dataset field
/// instead (a Base64 PNG that Business Central's barcode providers produce in AL).</item>
/// <item>When REX renders, <see cref="PrepareForRender"/> evaluates the value for the data: once for a fixed
/// value, or once per row (into an extra image column of the dataset) when it reads row fields.</item>
/// </list>
/// </summary>
internal static class ReportBarcodes
{
    public static readonly XNamespace Ns = "urn:n1erp:rex:barcode:1";

    public const string ImagePrefix = "RexBarcode_";

    /// <summary>Resolution barcodes are drawn at.</summary>
    public const double DotsPerInch = 300;

    public static IReadOnlyList<string> SymbologyNames { get; } = BarcodeSymbologies.All.Select(BarcodeSymbologies.Name).ToArray();

    public static IReadOnlyList<string> ErrorCorrections { get; } = Enum.GetNames<QrErrorCorrection>();

    public static IReadOnlyList<string> Encodings { get; } = Enum.GetNames<QrEncodingMode>();

    public static IReadOnlyList<string> Switches { get; } = ["true", "false"];

    public sealed record Settings(
        BarcodeSymbology Symbology,
        string Value,
        QrErrorCorrection ErrorCorrection = QrErrorCorrection.M,
        QrEncodingMode Encoding = QrEncodingMode.Auto,
        string ForeColor = "#000000",
        string BackColor = "#FFFFFF",
        int QuietZone = -1,
        bool ShowText = true,
        string ImageField = "");

    public static bool IsBarcode(XElement element) =>
        element.Name.LocalName == "Image" && element.Element(Ns + "Barcode") is not null;

    public static IEnumerable<XElement> All(RdlDocument document) =>
        document.Root.Descendants(document.Ns + "Image").Where(IsBarcode).ToArray();

    public static Settings Read(XElement image)
    {
        var settings = image.Element(Ns + "Barcode");
        string Value(string name) => settings?.Element(Ns + name)?.Value ?? "";
        BarcodeSymbologies.TryParse(Value("Symbology"), out var symbology);
        return new Settings(
            symbology,
            Value("Value"),
            Enum.TryParse<QrErrorCorrection>(Value("ErrorCorrection"), true, out var level) ? level : QrErrorCorrection.M,
            Enum.TryParse<QrEncodingMode>(Value("Encoding"), true, out var mode) ? mode : QrEncodingMode.Auto,
            Value("ForeColor") is { Length: > 0 } fore ? fore : "#000000",
            Value("BackColor") is { Length: > 0 } back ? back : "#FFFFFF",
            int.TryParse(Value("QuietZone"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var quiet) ? quiet : -1,
            !string.Equals(Value("ShowText"), "false", StringComparison.OrdinalIgnoreCase),
            Value("ImageField"));
    }

    /// <summary>The <c>rex:Barcode</c> element for <paramref name="settings"/>.</summary>
    public static XElement Element(Settings settings) => new(
        Ns + "Barcode",
        new XAttribute(XNamespace.Xmlns + "rex", Ns.NamespaceName),
        new XElement(Ns + "Symbology", BarcodeSymbologies.Name(settings.Symbology)),
        new XElement(Ns + "Value", settings.Value),
        new XElement(Ns + "ErrorCorrection", settings.ErrorCorrection.ToString()),
        new XElement(Ns + "Encoding", settings.Encoding.ToString()),
        new XElement(Ns + "ForeColor", settings.ForeColor),
        new XElement(Ns + "BackColor", settings.BackColor),
        new XElement(Ns + "QuietZone", settings.QuietZone < 0 ? "" : settings.QuietZone.ToString(CultureInfo.InvariantCulture)),
        new XElement(Ns + "ShowText", settings.ShowText ? "true" : "false"),
        new XElement(Ns + "ImageField", settings.ImageField));

    public static void Write(XElement image, Settings settings)
    {
        image.Element(Ns + "Barcode")?.Remove();
        image.Add(Element(settings));
    }

    /// <summary>A new barcode image's settings for a toolbox kind such as <c>Barcode:QRCode</c>.</summary>
    public static Settings NewSettings(string kind)
    {
        var name = kind.StartsWith("Barcode:", StringComparison.Ordinal) ? kind[8..] : "QRCode";
        if (!BarcodeSymbologies.TryParse(name, out var symbology))
        {
            throw new ReportDesignException(ReportCodes.InvalidItem);
        }

        return new Settings(symbology, BarcodeSymbologies.Sample(symbology), ShowText: !BarcodeSymbologies.IsTwoDimensional(symbology));
    }

    /// <summary>
    /// Brings every barcode's image in line with its settings: the embedded drawing (or the dataset field
    /// binding), and removes drawings of barcodes that were deleted. Runs after every design change.
    /// </summary>
    public static void Refresh(RdlDocument document)
    {
        var ns = document.Ns;
        var keep = new HashSet<string>(StringComparer.Ordinal);
        foreach (var image in All(document))
        {
            var settings = Read(image);
            var name = image.Attribute("Name")?.Value ?? "";
            if (settings.ImageField.Length > 0)
            {
                BindToField(image, ns, "=Convert.FromBase64String(Fields!" + settings.ImageField + ".Value)");
                continue;
            }

            var imageName = ImagePrefix + name;
            keep.Add(imageName);
            Embed(document, imageName, Draw(settings, DesignText(settings).Text, image, ns, fallbackToSample: true).Png);
            BindToEmbedded(image, ns, imageName);
        }

        var images = document.Root.Element(ns + "EmbeddedImages");
        foreach (var orphan in images?.Elements(ns + "EmbeddedImage").Where(image =>
                     (image.Attribute("Name")?.Value ?? "").StartsWith(ImagePrefix, StringComparison.Ordinal)
                     && !keep.Contains(image.Attribute("Name")!.Value)).ToArray() ?? [])
        {
            orphan.Remove();
        }
    }

    /// <summary>What the designer shows for a barcode item.</summary>
    public static DesignBarcode Describe(RdlDocument document, XElement image)
    {
        var settings = Read(image);
        var (text, dynamic, problem) = DesignText(settings);
        problem ??= BarcodeGenerator.ValidateColors(settings.ForeColor, settings.BackColor);
        if (problem is null && BarcodeExpression.TryParse(settings.Value, out var expression, out _) && expression.UsesRowFields)
        {
            var fields = ScopeFields(document, image);
            var missing = expression.RowFields.FirstOrDefault(field => !fields.Contains(field, StringComparer.Ordinal));
            if (missing is not null)
            {
                problem = $"The field \"{missing}\" is not in the dataset {ScopeDataSet(document, image) ?? "of this item"}.";
            }
        }

        string? note = null;
        if (dynamic && settings.ImageField.Length == 0)
        {
            note = "REX draws this barcode from your data in preview and export. In Business Central the layout prints the sample shown here; set BcImageField to a dataset field that carries the barcode image (from an AL barcode provider) to print live values there.";
        }

        string dataUri;
        try
        {
            dataUri = "data:image/png;base64," + Convert.ToBase64String(Draw(settings, text, image, document.Ns, fallbackToSample: true).Png);
        }
        catch (BarcodeFormatException exception)
        {
            problem ??= exception.Message;
            dataUri = "";
        }

        return new DesignBarcode(BarcodeSymbologies.Name(settings.Symbology), settings.Value, dataUri, text, dynamic, settings.ImageField, problem, note);
    }

    public static string Get(XElement image, string key)
    {
        var settings = Read(image);
        return key switch
        {
            "Symbology" => BarcodeSymbologies.Name(settings.Symbology),
            "BarcodeValue" => settings.Value,
            "BarcodeField" => FieldOf(settings.Value) ?? "",
            "ErrorCorrection" => settings.ErrorCorrection.ToString(),
            "Encoding" => settings.Encoding.ToString(),
            "ShowText" => settings.ShowText ? "true" : "false",
            "QuietZone" => (settings.QuietZone < 0 ? BarcodeSymbologies.DefaultQuietZone(settings.Symbology) : settings.QuietZone).ToString(CultureInfo.InvariantCulture),
            "BarColor" => settings.ForeColor,
            "BarcodeBackground" => settings.BackColor,
            "BcImageField" => settings.ImageField,
            _ => throw new ReportDesignException(ReportCodes.InvalidItem),
        };
    }

    /// <summary>Changes one setting; null resets it. Values that cannot be drawn are refused with the reason.</summary>
    public static void Set(RdlDocument document, XElement image, string key, string? value)
    {
        var settings = Read(image);
        var next = key switch
        {
            "Symbology" => WithSymbology(settings, value),
            "BarcodeValue" => settings with { Value = string.IsNullOrEmpty(value) ? (settings.ImageField.Length > 0 ? "" : BarcodeSymbologies.Sample(settings.Symbology)) : value },
            "BarcodeField" => settings with { Value = string.IsNullOrEmpty(value) ? BarcodeSymbologies.Sample(settings.Symbology) : "=Fields!" + value + ".Value" },
            "ErrorCorrection" => settings with { ErrorCorrection = value is null ? QrErrorCorrection.M : Enum.Parse<QrErrorCorrection>(value, true) },
            "Encoding" => settings with { Encoding = value is null ? QrEncodingMode.Auto : Enum.Parse<QrEncodingMode>(value, true) },
            "ShowText" => settings with { ShowText = value is null ? !BarcodeSymbologies.IsTwoDimensional(settings.Symbology) : value == "true" },
            "QuietZone" => settings with { QuietZone = value is null ? -1 : int.Parse(value, CultureInfo.InvariantCulture) },
            "BarColor" => settings with { ForeColor = value ?? "#000000" },
            "BarcodeBackground" => settings with { BackColor = value ?? "#FFFFFF" },
            "BcImageField" => settings with { ImageField = value ?? "" },
            _ => throw new ReportDesignException(ReportCodes.InvalidItem),
        };

        Check(document, image, next, key);
        Write(image, next);
    }

    private static Settings WithSymbology(Settings settings, string? value)
    {
        if (!BarcodeSymbologies.TryParse(value ?? "QRCode", out var symbology))
        {
            throw new ReportDesignException(ReportCodes.InvalidValue);
        }

        var next = settings with { Symbology = symbology, QuietZone = -1, ShowText = !BarcodeSymbologies.IsTwoDimensional(symbology) };
        // Fixed text that the new symbology cannot hold (letters in an EAN-13) becomes its sample.
        if (!next.Value.StartsWith('=') && BarcodeGenerator.Shared.Validate(symbology, next.Value, next.Encoding, next.ErrorCorrection) is not null)
        {
            next = next with { Value = BarcodeSymbologies.Sample(symbology) };
        }

        return next;
    }

    private static void Check(RdlDocument document, XElement image, Settings settings, string key)
    {
        if (BarcodeGenerator.ValidateColors(settings.ForeColor, settings.BackColor) is { } colors)
        {
            throw new ReportDesignException(ReportCodes.InvalidBarcode, colors);
        }

        if (settings.QuietZone is < -1 or > 40)
        {
            throw new ReportDesignException(ReportCodes.InvalidBarcode, "The quiet zone is 0 to 40 modules.");
        }

        var fields = ScopeFields(document, image);
        if (settings.ImageField.Length > 0 && !fields.Contains(settings.ImageField, StringComparer.Ordinal))
        {
            throw new ReportDesignException(ReportCodes.InvalidBarcode, $"\"{settings.ImageField}\" is not a field of the dataset {ScopeDataSet(document, image)}.");
        }

        if (settings.Value.Length == 0)
        {
            if (settings.ImageField.Length == 0)
            {
                throw new ReportDesignException(ReportCodes.InvalidBarcode, "Enter a value to encode.");
            }

            return;
        }

        if (!BarcodeExpression.TryParse(settings.Value, out var expression, out var error))
        {
            throw new ReportDesignException(ReportCodes.InvalidBarcode, error);
        }

        if (key is "BarcodeValue" or "BarcodeField")
        {
            var missing = expression.RowFields.FirstOrDefault(field => !fields.Contains(field, StringComparer.Ordinal));
            if (missing is not null)
            {
                throw new ReportDesignException(ReportCodes.InvalidBarcode, $"The field \"{missing}\" is not in the dataset {ScopeDataSet(document, image) ?? "of this item"}.");
            }
        }

        if (expression.IsConstant
            && BarcodeGenerator.Shared.Validate(settings.Symbology, expression.Evaluate(BarcodeScope.Empty), settings.Encoding, settings.ErrorCorrection) is { } problem)
        {
            throw new ReportDesignException(ReportCodes.InvalidBarcode, problem);
        }
    }

    /// <summary>
    /// Turns barcode items into plain images for one render: a fixed value becomes an embedded image, a value
    /// that reads row fields becomes an image column added to its dataset's table and fields.
    /// </summary>
    public static void PrepareForRender(RdlDocument document, IReadOnlyList<DataTable> tables, IReadOnlyDictionary<string, object?> parameters)
    {
        var ns = document.Ns;
        foreach (var image in All(document))
        {
            var settings = Read(image);
            var name = image.Attribute("Name")?.Value ?? "";
            image.Element(Ns + "Barcode")?.Remove();
            if (settings.Value.Length == 0)
            {
                // Bound to a Business Central image field and nothing for REX to draw: the field is shown as it is.
                continue;
            }

            if (!BarcodeExpression.TryParse(settings.Value, out var expression, out var error))
            {
                throw new ReportDesignException(ReportCodes.InvalidBarcode, name + ": " + error);
            }

            var dataSetName = ScopeDataSet(document, image);
            var table = tables.FirstOrDefault(candidate => string.Equals(candidate.TableName, dataSetName, StringComparison.Ordinal));
            var scope = new BarcodeScope(
                field => table is { Rows.Count: > 0 } && table.Columns.Contains(field) ? table.Rows[0][field] : null,
                parameter => parameters.TryGetValue(parameter, out var found) ? found : null,
                (first, field, dataSet) =>
                {
                    var source = tables.FirstOrDefault(candidate => string.Equals(candidate.TableName, dataSet ?? dataSetName, StringComparison.Ordinal));
                    if (source is null || source.Rows.Count == 0 || !source.Columns.Contains(field))
                    {
                        return null;
                    }

                    return source.Rows[first ? 0 : source.Rows.Count - 1][field];
                });

            if (!expression.UsesRowFields)
            {
                var text = expression.Evaluate(scope);
                var imageName = ImagePrefix + name;
                var png = text.Length == 0 ? BlankPng.Value : Draw(settings, text, image, ns, fallbackToSample: false, name).Png;
                Embed(document, imageName, png);
                BindToEmbedded(image, ns, imageName);
                continue;
            }

            if (table is null)
            {
                throw new ReportDesignException(ReportCodes.InvalidBarcode, $"{name}: the value reads fields, but the barcode is not in a data region and the report has no dataset to read them from.");
            }

            var missing = expression.RowFields.FirstOrDefault(field => !table.Columns.Contains(field));
            if (missing is not null)
            {
                throw new ReportDesignException(ReportCodes.InvalidBarcode, $"{name}: the field \"{missing}\" is not in the dataset {dataSetName}.");
            }

            var column = ImagePrefix + name;
            for (var index = 2; table.Columns.Contains(column); index++)
            {
                column = ImagePrefix + name + index.ToString(CultureInfo.InvariantCulture);
            }

            table.Columns.Add(column, typeof(byte[]));
            for (var rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
            {
                var row = table.Rows[rowIndex];
                var rowScope = new BarcodeScope(field => table.Columns.Contains(field) ? row[field] : null, scope.Parameter, scope.Aggregate);
                var text = expression.Evaluate(rowScope);
                row[column] = text.Length == 0
                    ? DBNull.Value
                    : Draw(settings, text, image, ns, fallbackToSample: false, $"{name}, row {rowIndex + 1}").Png;
            }

            var dataSet = document.Descendants("DataSet").First(candidate => string.Equals(candidate.Attribute("Name")?.Value, dataSetName, StringComparison.Ordinal));
            var fieldsElement = dataSet.Element(ns + "Fields");
            if (fieldsElement is null)
            {
                fieldsElement = new XElement(ns + "Fields");
                dataSet.Add(fieldsElement);
            }

            fieldsElement.Add(new XElement(ns + "Field", new XAttribute("Name", column), new XElement(ns + "DataField", column)));
            BindToField(image, ns, "=Fields!" + column + ".Value");
        }
    }

    /// <summary>The dataset a barcode reads row fields from: its data region's, or the report's first.</summary>
    public static string? ScopeDataSet(RdlDocument document, XElement image)
    {
        var ns = document.Ns;
        var region = image.Ancestors().FirstOrDefault(ancestor => ancestor.Name.LocalName is "Tablix" or "Chart" && ancestor.Element(ns + "DataSetName") is not null);
        return region?.Element(ns + "DataSetName")?.Value ?? ReportDataSetEditor.Names(document).FirstOrDefault();
    }

    public static IReadOnlyList<string> ScopeFields(RdlDocument document, XElement image) =>
        ScopeDataSet(document, image) is { } dataSet
            ? ReportDataSetEditor.Fields(document, dataSet).Select(field => field.Name).ToArray()
            : [];

    private static (string Text, bool Dynamic, string? Problem) DesignText(Settings settings)
    {
        var sample = BarcodeSymbologies.Sample(settings.Symbology);
        if (settings.Value.Length == 0)
        {
            return (sample, true, null);
        }

        if (!BarcodeExpression.TryParse(settings.Value, out var expression, out var error))
        {
            return (sample, true, error);
        }

        if (!expression.IsConstant)
        {
            return (sample, true, null);
        }

        var text = expression.Evaluate(BarcodeScope.Empty);
        var problem = BarcodeGenerator.Shared.Validate(settings.Symbology, text, settings.Encoding, settings.ErrorCorrection);
        return problem is null ? (text, false, null) : (sample, false, problem);
    }

    private static BarcodeImage Draw(Settings settings, string text, XElement image, XNamespace ns, bool fallbackToSample, string? label = null)
    {
        var (widthInches, heightInches) = ItemSize(image, ns);
        var width = Pixels(widthInches);
        var height = Pixels(heightInches);
        var request = new BarcodeRequest(settings.Symbology, text, width, height, settings.ErrorCorrection, settings.Encoding, settings.ForeColor, settings.BackColor, settings.QuietZone, settings.ShowText && !BarcodeSymbologies.IsTwoDimensional(settings.Symbology));
        try
        {
            return BarcodeGenerator.Shared.Generate(request);
        }
        catch (BarcodeFormatException exception) when (!fallbackToSample)
        {
            throw new ReportDesignException(ReportCodes.InvalidBarcode, $"{label}: \"{Shorten(text)}\" cannot be drawn as {BarcodeSymbologies.DisplayName(settings.Symbology)}. {exception.Message}", exception);
        }
        catch (BarcodeFormatException)
        {
            // Bad colours draw in black on white so the item stays visible on the design surface.
            var safe = request with { Data = BarcodeSymbologies.Sample(settings.Symbology), ForeColor = "#000000", BackColor = "#FFFFFF", Encoding = QrEncodingMode.Auto };
            return BarcodeGenerator.Shared.Generate(safe);
        }
    }

    private static int Pixels(double inches) => (int)Math.Round((inches > 0 ? inches : 1) * DotsPerInch);

    /// <summary>
    /// The item's size in inches. An image in a table cell has no size of its own: it fills the cell, so the
    /// cell's columns (with its column span) and row give the size.
    /// </summary>
    internal static (double Width, double Height) ItemSize(XElement image, XNamespace ns)
    {
        var width = Dimension.ToInches(image.Element(ns + "Width")?.Value);
        var height = Dimension.ToInches(image.Element(ns + "Height")?.Value);
        if ((width > 0 && height > 0) || image.Parent?.Name.LocalName != "CellContents")
        {
            return (width, height);
        }

        var contents = image.Parent;
        var cell = contents.Parent;
        var row = cell?.Parent?.Parent;
        var body = row?.Parent?.Parent;
        if (cell is null || row?.Name.LocalName != "TablixRow" || body?.Name.LocalName != "TablixBody")
        {
            return (width, height);
        }

        var column = cell.ElementsBeforeSelf(ns + "TablixCell").Sum(previous =>
            Math.Max(1, int.TryParse(previous.Element(ns + "CellContents")?.Element(ns + "ColSpan")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var span) ? span : 1));
        var columnSpan = int.TryParse(contents.Element(ns + "ColSpan")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ownSpan) ? Math.Max(1, ownSpan) : 1;
        var cellWidth = body.Element(ns + "TablixColumns")?.Elements(ns + "TablixColumn")
            .Skip(column).Take(columnSpan)
            .Sum(tablixColumn => Dimension.ToInches(tablixColumn.Element(ns + "Width")?.Value)) ?? 0;
        var rowHeight = Dimension.ToInches(row.Element(ns + "Height")?.Value);
        return (width > 0 ? width : cellWidth, height > 0 ? height : rowHeight);
    }

    private static string Shorten(string text) => text.Length > 60 ? text[..57] + "..." : text;

    private static string? FieldOf(string value)
    {
        const string prefix = "=Fields!";
        return value.StartsWith(prefix, StringComparison.Ordinal) && value.EndsWith(".Value", StringComparison.Ordinal)
               && value[prefix.Length..^".Value".Length] is { Length: > 0 } name && name.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_')
            ? name
            : null;
    }

    private static void Embed(RdlDocument document, string name, byte[] png)
    {
        var ns = document.Ns;
        var images = document.Root.Element(ns + "EmbeddedImages");
        if (images is null)
        {
            images = new XElement(ns + "EmbeddedImages");
            document.Root.Add(images);
        }

        var data = Convert.ToBase64String(png);
        var existing = images.Elements(ns + "EmbeddedImage").FirstOrDefault(image => image.Attribute("Name")?.Value == name);
        if (existing is not null)
        {
            existing.SetElementValue(ns + "MIMEType", "image/png");
            existing.SetElementValue(ns + "ImageData", data);
            return;
        }

        images.Add(new XElement(ns + "EmbeddedImage", new XAttribute("Name", name), new XElement(ns + "MIMEType", "image/png"), new XElement(ns + "ImageData", data)));
    }

    private static void BindToEmbedded(XElement image, XNamespace ns, string imageName)
    {
        SetChild(image, ns, "Source", "Embedded", null);
        SetChild(image, ns, "Value", imageName, ns + "Source");
        image.Element(ns + "MIMEType")?.Remove();
    }

    private static void BindToField(XElement image, XNamespace ns, string expression)
    {
        SetChild(image, ns, "Source", "Database", null);
        SetChild(image, ns, "Value", expression, ns + "Source");
        SetChild(image, ns, "MIMEType", "image/png", ns + "Value");
    }

    private static void SetChild(XElement parent, XNamespace ns, string name, string value, XName? after)
    {
        var child = parent.Element(ns + name);
        if (child is not null)
        {
            child.Value = value;
            return;
        }

        child = new XElement(ns + name, value);
        if (after is not null && parent.Element(after) is { } anchor)
        {
            anchor.AddAfterSelf(child);
        }
        else
        {
            parent.AddFirst(child);
        }
    }

    private static readonly Lazy<byte[]> BlankPng = new(() => PngWriter.Write(new bool[1, 1], new Rgba(255, 255, 255, 0), Rgba.Black));
}
