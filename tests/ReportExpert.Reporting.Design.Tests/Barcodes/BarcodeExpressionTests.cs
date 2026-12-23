using ReportExpert.Reporting.Design.Barcodes;

namespace ReportExpert.Reporting.Design.Tests.Barcodes;

public sealed class BarcodeExpressionTests
{
    private static readonly BarcodeScope Scope = new(
        field => field switch { "No" => "C-001", "Amount" => 1234.5m, "Date" => new DateTime(2026, 12, 23), _ => null },
        parameter => parameter == "Company" ? " N1ERP " : null,
        (first, field, dataSet) => $"{(first ? "first" : "last")}:{field}:{dataSet ?? "-"}");

    [Theory]
    [InlineData("INV-42", "INV-42")]
    [InlineData("=Fields!No.Value", "C-001")]
    [InlineData("=\"INV-\" & Fields!No.Value", "INV-C-001")]
    [InlineData("=Fields!Amount.Value", "1234.5")]
    [InlineData("=Fields!Date.Value", "2026-12-23")]
    [InlineData("=Trim(Parameters!Company.Value) & \"|\" & Fields!No.Value", "N1ERP|C-001")]
    [InlineData("=UCase(\"abc\") & LCase(\"DEF\")", "ABCdef")]
    [InlineData("=First(Fields!No.Value, \"DataSet_Result\")", "first:No:DataSet_Result")]
    [InlineData("=Last(Fields!No.Value)", "last:No:-")]
    [InlineData("=\"say \"\"hi\"\"\"", "say \"hi\"")]
    [InlineData("=(\"A\" & \"B\") & 1", "AB1")]
    [InlineData("=fields!no.value", "")]
    public void Evaluates(string value, string expected)
    {
        Assert.True(BarcodeExpression.TryParse(value, out var expression, out var error), error);

        Assert.Equal(expected, expression.Evaluate(Scope));
    }

    [Theory]
    [InlineData("=Code.MakeQr(Fields!No.Value)")]
    [InlineData("=Fields!No.Value + 1")]
    [InlineData("=Fields!No")]
    [InlineData("=\"unterminated")]
    [InlineData("=Sum(Fields!Amount.Value)")]
    public void RefusesWhatItCannotEvaluate(string value)
    {
        Assert.False(BarcodeExpression.TryParse(value, out _, out var error));
        Assert.Equal(BarcodeExpression.Supported, error);
    }

    [Fact]
    public void KnowsWhetherAValueChangesPerRow()
    {
        BarcodeExpression.TryParse("=\"X\" & Fields!No.Value & Parameters!P.Value", out var perRow, out _);
        BarcodeExpression.TryParse("=First(Fields!No.Value) & Parameters!P.Value", out var once, out _);
        BarcodeExpression.TryParse("=\"A\" & \"B\"", out var constant, out _);

        Assert.True(perRow.UsesRowFields);
        Assert.Equal(["No"], perRow.RowFields);
        Assert.Equal(["P"], perRow.Parameters);
        Assert.False(once.UsesRowFields);
        Assert.False(once.IsConstant);
        Assert.True(constant.IsConstant);
        Assert.False(constant.IsLiteral);
    }
}
