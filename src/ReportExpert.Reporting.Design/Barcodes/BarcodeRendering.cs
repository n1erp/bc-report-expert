using System.Data;
using ReportExpert.Rdl.Core;

namespace ReportExpert.Reporting.Design.Barcodes;

/// <summary>
/// Barcode support for hosts that load a layout file into ReportViewer themselves (the preview window, the
/// RDLC preview with Business Central XML data, and export): call <see cref="Prepare"/> with the definition and
/// the tables about to be bound, then load and bind what it returns.
/// </summary>
public static class BarcodeRendering
{
    /// <summary>A definition ready for ReportViewer and the tables to bind to it, by dataset name.</summary>
    public sealed record PreparedReport(string Definition, IReadOnlyList<DataTable> Tables);

    /// <summary>Whether a definition holds barcode items at all.</summary>
    public static bool HasBarcodes(string definition) =>
        definition.Contains(ReportBarcodes.Ns.NamespaceName, StringComparison.Ordinal);

    /// <summary>
    /// Draws the barcodes of <paramref name="definition"/> for this data: a fixed value becomes an embedded
    /// image, a value that reads row fields becomes an image column of its dataset. Each table's
    /// <see cref="DataTable.TableName"/> must be the name of the dataset it is bound to. The tables passed in are
    /// not changed: when the layout has barcodes, the result holds copies. A layout without barcodes is returned
    /// as it is.
    /// </summary>
    /// <exception cref="InvalidOperationException">A barcode cannot be drawn, for example a row value that the
    /// symbology does not accept; the message names the item and the row.</exception>
    public static PreparedReport Prepare(string definition, IReadOnlyList<DataTable> tables, IReadOnlyDictionary<string, object?>? parameters = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(tables);
        if (!HasBarcodes(definition))
        {
            return new PreparedReport(definition, tables);
        }

        var copies = tables.Select(table => table.Copy()).ToArray();
        var document = RdlDocument.Parse(definition);
        try
        {
            ReportBarcodes.PrepareForRender(document, copies, parameters ?? new Dictionary<string, object?>(StringComparer.Ordinal));
        }
        catch (ReportDesignException exception)
        {
            var message = ReportMessages.For(exception.Message);
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(exception.Detail) ? message : message + " " + exception.Detail,
                exception);
        }

        ReportDefinitionGuard.RemoveEmptyCollections(document);
        return new PreparedReport(document.Serialize(), copies);
    }
}
