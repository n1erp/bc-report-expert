using System.Data;
using System.Text;
using System.Xml.Linq;
using ReportExpert.Reporting.Design.Barcodes;

namespace ReportExpert.Reporting.Design.Tests.Barcodes;

/// <summary>Barcode items through the design service: toolbox, properties, binding, save/reopen and rendering.</summary>
public sealed class BarcodeDesignTests
{
    private static readonly XNamespace Rex = ReportBarcodes.Ns;

    [Fact]
    public async Task PlacingAQrCodeAddsADrawnImageWithBarcodeProperties()
    {
        using var fixture = new DesignFixture();
        var model = await fixture.Service.OpenFileAsync(fixture.WriteLayout(), CancellationToken.None);

        model = await fixture.Service.PlaceAsync(model.Id, "Barcode:QRCode", 5.5, 0.1, CancellationToken.None);

        var item = model.Items.Single(candidate => candidate.Barcode is not null);
        Assert.Equal("QRCode1", item.Name);
        Assert.Equal("Image", item.Kind);
        Assert.Equal("QRCode", item.Barcode!.Symbology);
        Assert.StartsWith("data:image/png;base64,", item.Barcode.PreviewDataUri, StringComparison.Ordinal);
        Assert.Null(item.Barcode.Problem);
        Assert.Equal("Barcode", model.SelectedKind);
        var keys = model.Properties!.SelectMany(section => section.Properties).Select(property => property.Key).ToArray();
        Assert.Contains("ErrorCorrection", keys);
        Assert.Contains("Encoding", keys);
        Assert.DoesNotContain("ShowText", keys);
        Assert.DoesNotContain("ImageValue", keys);
        Assert.DoesNotContain(model.Images!, image => image.Name.StartsWith(ReportBarcodes.ImagePrefix, StringComparison.Ordinal));

        var definition = await Definition(fixture, model.Id);
        var image = definition.Descendants().Single(element => element.Attribute("Name")?.Value == "QRCode1");
        Assert.Equal("Embedded", Child(image, "Source"));
        Assert.Equal("RexBarcode_QRCode1", Child(image, "Value"));
        Assert.Equal("QRCode", image.Element(Rex + "Barcode")?.Element(Rex + "Symbology")?.Value);
        Assert.Contains(definition.Descendants(), element => element.Name.LocalName == "EmbeddedImage" && element.Attribute("Name")?.Value == "RexBarcode_QRCode1");
    }

    [Fact]
    public async Task ValuesAreValidatedForTheSymbology()
    {
        using var fixture = new DesignFixture();
        var model = await fixture.Service.OpenFileAsync(fixture.WriteLayout(), CancellationToken.None);
        model = await fixture.Service.PlaceAsync(model.Id, "Barcode:EAN13", 4, 0.1, CancellationToken.None);
        var name = model.SelectedItem!;

        var refused = await Assert.ThrowsAsync<ReportDesignException>(() => fixture.Service.SetPropertyAsync(model.Id, name, "BarcodeValue", "ABC", CancellationToken.None));
        Assert.Equal(ReportCodes.InvalidBarcode, refused.Message);
        Assert.Contains("digits only", refused.Detail, StringComparison.Ordinal);

        var wrongCheck = await Assert.ThrowsAsync<ReportDesignException>(() => fixture.Service.SetPropertyAsync(model.Id, name, "BarcodeValue", "5901234123458", CancellationToken.None));
        Assert.Contains("check digit", wrongCheck.Detail, StringComparison.Ordinal);

        model = await fixture.Service.SetPropertyAsync(model.Id, name, "BarcodeValue", "400638133393", CancellationToken.None);
        Assert.Equal("400638133393", Item(model, name).Barcode!.DesignText);
        Assert.Null(Item(model, name).Barcode!.Problem);

        var unsupported = await Assert.ThrowsAsync<ReportDesignException>(() => fixture.Service.SetPropertyAsync(model.Id, name, "BarcodeValue", "=Code.Make(1)", CancellationToken.None));
        Assert.Equal(BarcodeExpression.Supported, unsupported.Detail);

        var colours = await Assert.ThrowsAsync<ReportDesignException>(() => fixture.Service.SetPropertyAsync(model.Id, name, "BarColor", "#FAFAFA", CancellationToken.None));
        Assert.Equal(ReportCodes.InvalidBarcode, colours.Message);
    }

    [Fact]
    public async Task ChangingSymbologyKeepsAValidValue()
    {
        using var fixture = new DesignFixture();
        var model = await fixture.Service.OpenFileAsync(fixture.WriteLayout(), CancellationToken.None);
        model = await fixture.Service.PlaceAsync(model.Id, "Barcode:QRCode", 4, 0.1, CancellationToken.None);
        var name = model.SelectedItem!;
        model = await fixture.Service.SetPropertyAsync(model.Id, name, "BarcodeValue", "Pay INV-42", CancellationToken.None);

        model = await fixture.Service.SetPropertyAsync(model.Id, name, "Symbology", "EAN8", CancellationToken.None);

        Assert.Equal(BarcodeSymbologies.Sample(BarcodeSymbology.Ean8), Item(model, name).Barcode!.Value);
        var keys = model.Properties!.SelectMany(section => section.Properties).Select(property => property.Key).ToArray();
        Assert.Contains("ShowText", keys);
        Assert.DoesNotContain("ErrorCorrection", keys);

        model = await fixture.Service.SetPropertyAsync(model.Id, name, "Symbology", "Code128", CancellationToken.None);
        Assert.Equal(BarcodeSymbologies.Sample(BarcodeSymbology.Ean8), Item(model, name).Barcode!.Value);
    }

    [Fact]
    public async Task ABarcodeBindsToADatasetField()
    {
        using var fixture = new DesignFixture();
        var model = await fixture.Service.OpenFileAsync(fixture.WriteLayout(), CancellationToken.None);
        model = await fixture.Service.PlaceAsync(model.Id, "Barcode:Code128", 4, 0.1, CancellationToken.None);
        var name = model.SelectedItem!;
        var fieldOptions = model.Properties!.SelectMany(section => section.Properties).Single(property => property.Key == "BarcodeField").Options;
        Assert.Contains("No_Customer", fieldOptions!);

        model = await fixture.Service.SetPropertyAsync(model.Id, name, "BarcodeField", "No_Customer", CancellationToken.None);

        var barcode = Item(model, name).Barcode!;
        Assert.Equal("=Fields!No_Customer.Value", barcode.Value);
        Assert.True(barcode.Dynamic);
        Assert.Contains("BcImageField", barcode.Note, StringComparison.Ordinal);
        Assert.Equal(BarcodeSymbologies.Sample(BarcodeSymbology.Code128), barcode.DesignText);

        var missing = await Assert.ThrowsAsync<ReportDesignException>(() => fixture.Service.SetPropertyAsync(model.Id, name, "BarcodeValue", "=Fields!Nope.Value", CancellationToken.None));
        Assert.Contains("Nope", missing.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABusinessCentralImageFieldBindsTheImageToTheDataset()
    {
        using var fixture = new DesignFixture();
        var model = await fixture.Service.OpenFileAsync(fixture.WriteLayout(), CancellationToken.None);
        model = await fixture.Service.PlaceAsync(model.Id, "Barcode:QRCode", 4, 0.1, CancellationToken.None);
        var name = model.SelectedItem!;

        model = await fixture.Service.SetPropertyAsync(model.Id, name, "BcImageField", "CompanyName", CancellationToken.None);

        var image = (await Definition(fixture, model.Id)).Descendants().Single(element => element.Attribute("Name")?.Value == name);
        Assert.Equal("Database", Child(image, "Source"));
        Assert.Equal("=Convert.FromBase64String(Fields!CompanyName.Value)", Child(image, "Value"));
        Assert.Equal("image/png", Child(image, "MIMEType"));
        Assert.Null(Item(model, name).Barcode!.Note);
    }

    [Fact]
    public async Task RemovingABarcodeRemovesItsDrawingAndResizingRedrawsIt()
    {
        using var fixture = new DesignFixture();
        var model = await fixture.Service.OpenFileAsync(fixture.WriteLayout(), CancellationToken.None);
        model = await fixture.Service.PlaceAsync(model.Id, "Barcode:Code39", 4, 0.1, CancellationToken.None);
        var name = model.SelectedItem!;
        var before = EmbeddedData(await Definition(fixture, model.Id), ReportBarcodes.ImagePrefix + name);

        model = await fixture.Service.MoveAsync(model.Id, name, 4, 0.1, 3.0, 1.2, CancellationToken.None);
        var after = EmbeddedData(await Definition(fixture, model.Id), ReportBarcodes.ImagePrefix + name);
        Assert.NotEqual(before, after);

        model = await fixture.Service.RemoveItemAsync(model.Id, name, CancellationToken.None);
        Assert.Null(EmbeddedData(await Definition(fixture, model.Id), ReportBarcodes.ImagePrefix + name));
    }

    [Fact]
    public async Task BarcodesSurviveSavingAndReopening()
    {
        using var fixture = new DesignFixture();
        var path = fixture.WriteLayout();
        var model = await fixture.Service.OpenFileAsync(path, CancellationToken.None);
        model = await fixture.Service.PlaceAsync(model.Id, "Barcode:QRCode", 4, 0.1, CancellationToken.None);
        var name = model.SelectedItem!;
        model = await fixture.Service.SetPropertyAsync(model.Id, name, "ErrorCorrection", "H", CancellationToken.None);
        model = await fixture.Service.SetPropertyAsync(model.Id, name, "BarColor", "#0F3D5E", CancellationToken.None);
        model = await fixture.Service.SetPropertyAsync(model.Id, name, "BarcodeValue", "=\"CUST-\" & Fields!No_Customer.Value", CancellationToken.None);
        await fixture.Service.SaveToFileAsync(model.Id, path, CancellationToken.None);

        var reopened = await fixture.Service.OpenFileAsync(path, CancellationToken.None);
        reopened = await fixture.Service.OpenAsync(reopened.Id, name, CancellationToken.None) ?? throw new InvalidOperationException();

        var barcode = Item(reopened, name).Barcode!;
        Assert.Equal("QRCode", barcode.Symbology);
        Assert.Equal("=\"CUST-\" & Fields!No_Customer.Value", barcode.Value);
        var properties = reopened.Properties!.SelectMany(section => section.Properties).ToDictionary(property => property.Key, property => property.Value);
        Assert.Equal("H", properties["ErrorCorrection"]);
        Assert.Equal("#0F3D5E", properties["BarColor"]);
        Assert.Contains("rex:Barcode", File.ReadAllText(path), StringComparison.Ordinal);
    }

    /// <summary>
    /// The saved layout, with its <c>rex:Barcode</c> settings, loads in ReportViewer as it is — the processor
    /// Business Central uses — and prints the embedded drawing.
    /// </summary>
    [Fact]
    public async Task TheSavedLayoutRendersInReportViewerWithoutREX()
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        using var fixture = new DesignFixture();
        var model = await fixture.Service.OpenFileAsync(fixture.WriteLayout(), CancellationToken.None);
        model = await fixture.Service.PlaceAsync(model.Id, "Barcode:QRCode", 4, 0.1, CancellationToken.None);
        model = await fixture.Service.PlaceAsync(model.Id, "Barcode:EAN13", 0.1, -1, CancellationToken.None);
        var xml = Encoding.UTF8.GetString((await fixture.Service.DefinitionAsync(model.Id, CancellationToken.None)).Content);
        Assert.Contains("rex:Barcode", xml, StringComparison.Ordinal);

        var report = new Microsoft.Reporting.NETCore.LocalReport();
        report.LoadReportDefinition(new StringReader(xml));
        using var table = new DataTable("DataSet_Result");
        foreach (var field in new[] { "CompanyName", "No_Customer", "Name_Customer", "City_Customer", "BalanceLCY_Customer", "BalanceLCY_CustomerFormat", "CustomerListCaption" })
        {
            table.Columns.Add(field, field == "BalanceLCY_Customer" ? typeof(decimal) : typeof(string));
        }

        table.Rows.Add("N1ERP", "C0001", "Adatum", "Casablanca", 12.5m, "#,0.00", "Customers");
        report.DataSources.Add(new Microsoft.Reporting.NETCore.ReportDataSource("DataSet_Result", table));

        var excel = report.Render("EXCELOPENXML");
        Assert.Equal("PK", Encoding.ASCII.GetString(excel, 0, 2));
        if (OperatingSystem.IsWindows())
        {
            Assert.True(ImageCount(report.Render("PDF")) >= 2);
        }
    }

    [Fact]
    public async Task AFixedQrCodeRendersInPreviewAndExport()
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        using var fixture = new DesignFixture();
        var model = await fixture.Service.OpenFileAsync(fixture.WriteLayout(), CancellationToken.None);
        model = await fixture.Service.PlaceAsync(model.Id, "Barcode:QRCode", 5.5, 0.1, CancellationToken.None);
        model = await fixture.Service.SetPropertyAsync(model.Id, model.SelectedItem!, "BarcodeValue", "=\"Customers of \" & First(Fields!CompanyName.Value, \"DataSet_Result\")", CancellationToken.None);

        var excel = await fixture.Service.RenderAsync(model.Id, new Dictionary<string, string?>(), ReportOutputFormat.Excel, CancellationToken.None);
        Assert.Equal("PK", Encoding.ASCII.GetString(excel.Content, 0, 2));
        if (OperatingSystem.IsWindows())
        {
            var pdf = await fixture.Service.RenderAsync(model.Id, new Dictionary<string, string?>(), ReportOutputFormat.Pdf, CancellationToken.None);
            Assert.True(ImageCount(pdf.Content) >= 1);
        }
    }

    /// <summary>A barcode in a table's detail row: one drawing per row, from that row's field.</summary>
    [Fact]
    public async Task ABarcodeInATableRowRendersOnePerRow()
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        using var fixture = new DesignFixture();
        var model = await fixture.Service.OpenFileAsync(fixture.WriteLayout("RowBarcodes.rdlc", LayoutWithRowBarcode(BarcodeSymbology.Code128, "=\"C-\" & Fields!No_Customer.Value")), CancellationToken.None);
        model = await fixture.Service.OpenAsync(model.Id, "CustomerBarcode", CancellationToken.None) ?? throw new InvalidOperationException();
        // Items in table cells are drawn by the table grid, so the barcode is reached through its properties.
        Assert.Equal("Barcode", model.SelectedKind);
        var properties = model.Properties!.SelectMany(section => section.Properties).ToDictionary(property => property.Key, property => property.Value);
        Assert.Equal("=\"C-\" & Fields!No_Customer.Value", properties["BarcodeValue"]);

        var word = await fixture.Service.RenderAsync(model.Id, new Dictionary<string, string?>(), ReportOutputFormat.Word, CancellationToken.None);
        Assert.Equal("PK", Encoding.ASCII.GetString(word.Content, 0, 2));
        if (OperatingSystem.IsWindows())
        {
            var pdf = await fixture.Service.RenderAsync(model.Id, new Dictionary<string, string?>(), ReportOutputFormat.Pdf, CancellationToken.None);
            Assert.True(ImageCount(pdf.Content) >= 3, "one barcode image per sample row");
        }
    }

    [Fact]
    public async Task RowDataThatCannotBeDrawnNamesTheRow()
    {
        using var fixture = new DesignFixture();
        var model = await fixture.Service.OpenFileAsync(fixture.WriteLayout("BadRows.rdlc", LayoutWithRowBarcode(BarcodeSymbology.Ean13, "=Fields!Name_Customer.Value")), CancellationToken.None);

        var failure = await Assert.ThrowsAsync<ReportDesignException>(() => fixture.Service.RenderAsync(model.Id, new Dictionary<string, string?>(), ReportOutputFormat.Excel, CancellationToken.None));

        Assert.Equal(ReportCodes.InvalidBarcode, failure.Message);
        Assert.Contains("CustomerBarcode, row 1", failure.Detail, StringComparison.Ordinal);
        Assert.Contains("EAN-13", failure.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void PreparingForRenderAddsAnImageColumnAndField()
    {
        var document = Rdl.Core.RdlDocument.Parse(LayoutWithRowBarcode(BarcodeSymbology.QRCode, "=Fields!No_Customer.Value"));
        using var table = new DataTable("DataSet_Result");
        table.Columns.Add("No_Customer", typeof(string));
        table.Rows.Add("C0001");
        table.Rows.Add("C0002");
        table.Rows.Add(DBNull.Value);

        ReportBarcodes.PrepareForRender(document, [table], new Dictionary<string, object?>());

        Assert.Equal(typeof(byte[]), table.Columns["RexBarcode_CustomerBarcode"]!.DataType);
        Assert.IsType<byte[]>(table.Rows[0]["RexBarcode_CustomerBarcode"]);
        Assert.NotEqual((byte[])table.Rows[0]["RexBarcode_CustomerBarcode"], (byte[])table.Rows[1]["RexBarcode_CustomerBarcode"]);
        Assert.Equal(DBNull.Value, table.Rows[2]["RexBarcode_CustomerBarcode"]);
        var image = document.Root.Descendants().Single(element => element.Attribute("Name")?.Value == "CustomerBarcode");
        Assert.Equal("=Fields!RexBarcode_CustomerBarcode.Value", Child(image, "Value"));
        Assert.Null(image.Element(Rex + "Barcode"));
        Assert.Contains(document.Root.Descendants(), element => element.Name.LocalName == "Field" && element.Attribute("Name")?.Value == "RexBarcode_CustomerBarcode");
    }

    /// <summary>Hosts that load the layout file into ReportViewer themselves (workspace preview, export).</summary>
    [Fact]
    public void PreparingALayoutFileForAViewerLeavesTheCallersTablesAlone()
    {
        var definition = LayoutWithRowBarcode(BarcodeSymbology.Code128, "=\"C-\" & Fields!No_Customer.Value");
        using var table = new DataTable("DataSet_Result");
        table.Columns.Add("No_Customer", typeof(string));
        table.Rows.Add("C0001");
        table.Rows.Add("C0002");

        var prepared = BarcodeRendering.Prepare(definition, [table]);

        Assert.False(table.Columns.Contains("RexBarcode_CustomerBarcode"));
        var bound = Assert.Single(prepared.Tables);
        Assert.Equal("DataSet_Result", bound.TableName);
        Assert.IsType<byte[]>(bound.Rows[1]["RexBarcode_CustomerBarcode"]);
        Assert.DoesNotContain(ReportBarcodes.Ns.NamespaceName, prepared.Definition, StringComparison.Ordinal);
        Assert.Contains("=Fields!RexBarcode_CustomerBarcode.Value", prepared.Definition, StringComparison.Ordinal);

        // Prepared twice from the same tables (a preview refresh): still one image column.
        var again = BarcodeRendering.Prepare(definition, [table]);
        Assert.False(again.Tables[0].Columns.Contains("RexBarcode_CustomerBarcode2"));
    }

    [Fact]
    public void PreparingALayoutWithoutBarcodesChangesNothing()
    {
        var definition = ReportTemplates.Read(ReportTemplates.All.Single(template => template.FileName == "bc-customer-list.rdlc"));
        using var table = new DataTable("DataSet_Result");
        IReadOnlyList<DataTable> tables = [table];

        var prepared = BarcodeRendering.Prepare(definition, tables);

        Assert.Same(definition, prepared.Definition);
        Assert.Same(tables, prepared.Tables);
    }

    [Fact]
    public void AViewerHostGetsAReadableMessageForRowsThatCannotBeDrawn()
    {
        var definition = LayoutWithRowBarcode(BarcodeSymbology.Ean13, "=Fields!No_Customer.Value");
        using var table = new DataTable("DataSet_Result");
        table.Columns.Add("No_Customer", typeof(string));
        table.Rows.Add("590123412345");
        table.Rows.Add("not a number");

        var failure = Assert.Throws<InvalidOperationException>(() => BarcodeRendering.Prepare(definition, [table]));

        Assert.StartsWith(ReportMessages.For(ReportCodes.InvalidBarcode), failure.Message, StringComparison.Ordinal);
        Assert.Contains("CustomerBarcode, row 2", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ABarcodeInATableCellIsDrawnForTheCellSize()
    {
        var document = Rdl.Core.RdlDocument.Parse(LayoutWithRowBarcode(BarcodeSymbology.Code128, "=Fields!No_Customer.Value"));
        var ns = document.Ns;
        var image = document.Root.Descendants(ns + "Image").Single();
        var body = image.Ancestors(ns + "TablixBody").Single();
        var cityColumn = body.Element(ns + "TablixColumns")!.Elements(ns + "TablixColumn").ElementAt(2);
        var detailRow = image.Ancestors(ns + "TablixRow").Single();

        var (width, height) = ReportBarcodes.ItemSize(image, ns);

        Assert.Equal(Rdl.Core.Dimension.ToInches(cityColumn.Element(ns + "Width")!.Value), width, 3);
        Assert.Equal(Rdl.Core.Dimension.ToInches(detailRow.Element(ns + "Height")!.Value), height, 3);
    }

    [Fact]
    public async Task LongQrTextIsKeptWhole()
    {
        using var fixture = new DesignFixture();
        var model = await fixture.Service.OpenFileAsync(fixture.WriteLayout(), CancellationToken.None);
        model = await fixture.Service.PlaceAsync(model.Id, "Barcode:QRCode", 4, 0.1, CancellationToken.None);
        var text = string.Concat(Enumerable.Range(0, 60).Select(index => $"Line {index:00}; "));

        model = await fixture.Service.SetPropertyAsync(model.Id, model.SelectedItem!, "BarcodeValue", text, CancellationToken.None);

        Assert.Equal(text.Trim(), Item(model, model.SelectedItem!).Barcode!.Value);
        Assert.True(text.Trim().Length > 500);
    }

    /// <summary>The Business Central customer list with the City column replaced by a barcode of each row.</summary>
    private static string LayoutWithRowBarcode(BarcodeSymbology symbology, string value)
    {
        var document = XDocument.Parse(DesignFixture.BusinessCentralLayout);
        var ns = document.Root!.Name.Namespace;
        var city = document.Descendants(ns + "Textbox").Single(textbox => textbox.Attribute("Name")?.Value == "City_Customer");
        city.ReplaceWith(new XElement(
            ns + "Image",
            new XAttribute("Name", "CustomerBarcode"),
            new XElement(ns + "Source", "Embedded"),
            new XElement(ns + "Value", "RexBarcode_CustomerBarcode"),
            new XElement(ns + "Sizing", "FitProportional"),
            new XElement(ns + "Style"),
            ReportBarcodes.Element(new ReportBarcodes.Settings(symbology, value, ShowText: false))));
        return document.ToString();
    }

    private static async Task<XDocument> Definition(DesignFixture fixture, Guid id) =>
        XDocument.Parse(Encoding.UTF8.GetString((await fixture.Service.DefinitionAsync(id, CancellationToken.None)).Content));

    private static string? Child(XElement element, string name) => element.Elements().FirstOrDefault(child => child.Name.LocalName == name)?.Value;

    private static string? EmbeddedData(XDocument definition, string name) =>
        definition.Descendants().FirstOrDefault(element => element.Name.LocalName == "EmbeddedImage" && element.Attribute("Name")?.Value == name)
            ?.Elements().FirstOrDefault(child => child.Name.LocalName == "ImageData")?.Value;

    private static DesignItem Item(ReportDesignModel model, string name) => model.Items.Single(item => item.Name == name);

    /// <summary>Image XObjects in a PDF.</summary>
    private static int ImageCount(byte[] pdf)
    {
        var text = Encoding.Latin1.GetString(pdf);
        return System.Text.RegularExpressions.Regex.Matches(text, @"/Subtype\s*/Image").Count;
    }
}
