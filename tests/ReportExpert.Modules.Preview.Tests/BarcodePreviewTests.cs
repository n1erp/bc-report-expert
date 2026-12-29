using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using ReportExpert.Modules.Preview.Services;

namespace ReportExpert.Modules.Preview.Tests;

/// <summary>
/// Barcodes in the RDLC preview with Business Central XML data: the layout file is loaded into ReportViewer by
/// <see cref="BcXmlReportRenderer"/>, so the barcodes must be drawn for the XML rows before it renders.
/// </summary>
public sealed class BarcodePreviewTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "rex-barcode-preview-" + Guid.NewGuid().ToString("N"));

    public BarcodePreviewTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void BarcodesAreDrawnPerXmlRow()
    {
        var (rdlc, xml) = Write(Layout("=\"ITEM-\" & Fields!ItemNo.Value"), "1896-S", "1900-S", "1906-S");
        var pdf = Path.Combine(_folder, "out.pdf");

        var error = BcXmlReportRenderer.TryRenderTablesToPdf(rdlc, BcXmlReportRenderer.ParseDataItems(xml), pdf);

        Assert.Null(error);
        // One Code 128 per row plus the QR code in the body.
        Assert.True(ImageCount(File.ReadAllBytes(pdf)) >= 4, "a barcode image per XML row and the fixed QR code");
        Assert.Contains("urn:n1erp:rex:barcode:1", File.ReadAllText(rdlc), StringComparison.Ordinal);
    }

    [Fact]
    public void RowsThatCannotBeDrawnAreReportedByRow()
    {
        var (rdlc, xml) = Write(Layout("=Fields!ItemNo.Value", "EAN13"), "5901234123457", "1900-S");

        var error = BcXmlReportRenderer.TryRenderTablesToPdf(rdlc, BcXmlReportRenderer.ParseDataItems(xml), Path.Combine(_folder, "bad.pdf"));

        Assert.NotNull(error);
        Assert.Contains("ItemBarcode, row 2", error, StringComparison.Ordinal);
    }

    private (string Rdlc, string Xml) Write(string layout, params string[] items)
    {
        var rdlc = Path.Combine(_folder, "Labels.rdlc");
        File.WriteAllText(rdlc, layout);
        var rows = string.Concat(items.Select(item =>
            $"<DataItem name=\"Item\"><Columns><Column name=\"ItemNo\">{item}</Column><Column name=\"DocumentNo\">103033</Column></Columns></DataItem>"));
        var xml = Path.Combine(_folder, "Labels.xml");
        File.WriteAllText(xml, $"<?xml version=\"1.0\" encoding=\"utf-8\"?><ReportDataSet name=\"Labels\" id=\"50100\"><DataItems>{rows}</DataItems></ReportDataSet>");
        return (rdlc, xml);
    }

    private static int ImageCount(byte[] pdf) =>
        Regex.Matches(Encoding.Latin1.GetString(pdf), @"/Subtype\s*/Image").Count;

    private static string Layout(string rowValue, string symbology = "Code128") => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <Report xmlns="http://schemas.microsoft.com/sqlserver/reporting/2016/01/reportdefinition" xmlns:rd="http://schemas.microsoft.com/SQLServer/reporting/reportdesigner" xmlns:rex="urn:n1erp:rex:barcode:1">
          <DataSources><DataSource Name="DataSource"><ConnectionProperties><DataProvider>SQL</DataProvider><ConnectString /></ConnectionProperties></DataSource></DataSources>
          <DataSets><DataSet Name="DataSet_Result"><Query><DataSourceName>DataSource</DataSourceName><CommandText /></Query>
            <Fields><Field Name="ItemNo"><DataField>ItemNo</DataField></Field><Field Name="DocumentNo"><DataField>DocumentNo</DataField></Field></Fields></DataSet></DataSets>
          <ReportSections><ReportSection><Body><ReportItems>
            <Image Name="InvoiceQr"><Source>Embedded</Source><Value>x</Value><Sizing>FitProportional</Sizing><Top>0in</Top><Left>4in</Left><Height>1in</Height><Width>1in</Width><Style />
              <rex:Barcode><rex:Symbology>QRCode</rex:Symbology><rex:Value>="INV:" &amp; First(Fields!DocumentNo.Value, "DataSet_Result")</rex:Value></rex:Barcode></Image>
            <Tablix Name="Lines"><TablixBody>
              <TablixColumns><TablixColumn><Width>1.5in</Width></TablixColumn><TablixColumn><Width>2.5in</Width></TablixColumn></TablixColumns>
              <TablixRows><TablixRow><Height>0.8in</Height><TablixCells>
                <TablixCell><CellContents><Textbox Name="ItemNo"><Paragraphs><Paragraph><TextRuns><TextRun><Value>=Fields!ItemNo.Value</Value></TextRun></TextRuns></Paragraph></Paragraphs></Textbox></CellContents></TablixCell>
                <TablixCell><CellContents><Image Name="ItemBarcode"><Source>Embedded</Source><Value>x</Value><Sizing>FitProportional</Sizing><Style />
                  <rex:Barcode><rex:Symbology>{symbology}</rex:Symbology><rex:Value>{System.Security.SecurityElement.Escape(rowValue)}</rex:Value><rex:ShowText>true</rex:ShowText></rex:Barcode></Image></CellContents></TablixCell>
              </TablixCells></TablixRow></TablixRows></TablixBody>
              <TablixColumnHierarchy><TablixMembers><TablixMember /><TablixMember /></TablixMembers></TablixColumnHierarchy>
              <TablixRowHierarchy><TablixMembers><TablixMember><Group Name="Details" /></TablixMember></TablixMembers></TablixRowHierarchy>
              <DataSetName>DataSet_Result</DataSetName><Top>1.2in</Top><Height>0.8in</Height><Width>4in</Width></Tablix>
          </ReportItems><Height>3in</Height></Body><Width>6in</Width><Page><PageHeight>11in</PageHeight><PageWidth>8.5in</PageWidth></Page></ReportSection></ReportSections>
        </Report>
        """;
}
