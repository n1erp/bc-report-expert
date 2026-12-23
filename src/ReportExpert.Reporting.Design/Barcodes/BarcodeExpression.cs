using System.Globalization;
using System.Text;

namespace ReportExpert.Reporting.Design.Barcodes;

/// <summary>
/// The value of a barcode: plain text, or an expression REX evaluates while it renders, so each row of a
/// dataset gets its own barcode. Supported: string literals, <c>Fields!Name.Value</c>,
/// <c>Parameters!Name.Value</c>, <c>First(Fields!Name.Value[, "DataSet"])</c> and <c>Last(…)</c>,
/// <c>Trim/LTrim/RTrim/UCase/LCase/CStr(…)</c>, parentheses, and <c>&amp;</c> to join them.
/// </summary>
internal sealed class BarcodeExpression
{
    private readonly Node root;

    private BarcodeExpression(Node root, string? literal)
    {
        this.root = root;
        Literal = literal;
    }

    /// <summary>The text when the value is not an expression.</summary>
    public string? Literal { get; }

    public bool IsLiteral => Literal is not null;

    /// <summary>True when the value reads a field of the current row, so it differs per row.</summary>
    public bool UsesRowFields => root.Walk().Any(node => node is FieldNode);

    /// <summary>The row fields the value reads.</summary>
    public IReadOnlyList<string> RowFields => root.Walk().OfType<FieldNode>().Select(node => node.Name).Distinct(StringComparer.Ordinal).ToArray();

    /// <summary>The fields read through First/Last, with their dataset (null for the item's own).</summary>
    public IReadOnlyList<(string Field, string? DataSet)> AggregateFields => root.Walk().OfType<AggregateNode>().Select(node => (node.Field, node.DataSet)).ToArray();

    /// <summary>The parameters the value reads.</summary>
    public IReadOnlyList<string> Parameters => root.Walk().OfType<ParameterNode>().Select(node => node.Name).Distinct(StringComparer.Ordinal).ToArray();

    /// <summary>True when the value is fixed text or literals only, so it is known without data.</summary>
    public bool IsConstant => root.Walk().All(node => node is TextNode or CallNode or JoinNode);

    public const string Supported = "Barcode values can use text, Fields!Name.Value, Parameters!Name.Value, First(Fields!Name.Value) or Last(…), Trim, UCase, LCase and CStr, joined with &.";

    public static bool TryParse(string? value, out BarcodeExpression expression, out string? error)
    {
        value ??= "";
        error = null;
        if (!value.StartsWith('='))
        {
            expression = new BarcodeExpression(new TextNode(value), value);
            return true;
        }

        try
        {
            var parser = new Parser(value[1..]);
            var node = parser.ParseJoin();
            parser.SkipSpace();
            if (!parser.AtEnd)
            {
                throw new FormatException();
            }

            expression = new BarcodeExpression(node, null);
            return true;
        }
        catch (FormatException)
        {
            expression = new BarcodeExpression(new TextNode(""), "");
            error = Supported;
            return false;
        }
    }

    /// <summary>Evaluates the value. Missing fields, parameters or rows read as empty text.</summary>
    public string Evaluate(BarcodeScope scope) => root.Evaluate(scope);

    /// <summary>Text for a value read from data or a parameter, as the report would show it with no format.</summary>
    internal static string Text(object? value) => value switch
    {
        null or DBNull => "",
        string text => text,
        string[] many => string.Join(", ", many),
        DateTime date => date.TimeOfDay == TimeSpan.Zero ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : date.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    private abstract record Node
    {
        public abstract string Evaluate(BarcodeScope scope);

        public virtual IEnumerable<Node> Walk() => [this];
    }

    private sealed record TextNode(string Text) : Node
    {
        public override string Evaluate(BarcodeScope scope) => Text;
    }

    private sealed record FieldNode(string Name) : Node
    {
        public override string Evaluate(BarcodeScope scope) => Text(scope.Field(Name));
    }

    private sealed record ParameterNode(string Name) : Node
    {
        public override string Evaluate(BarcodeScope scope) => Text(scope.Parameter(Name));
    }

    private sealed record AggregateNode(bool First, string Field, string? DataSet) : Node
    {
        public override string Evaluate(BarcodeScope scope) => Text(scope.Aggregate(First, Field, DataSet));
    }

    private sealed record CallNode(string Function, Node Argument) : Node
    {
        public override string Evaluate(BarcodeScope scope)
        {
            var value = Argument.Evaluate(scope);
            return Function switch
            {
                "TRIM" => value.Trim(),
                "LTRIM" => value.TrimStart(),
                "RTRIM" => value.TrimEnd(),
                "UCASE" => value.ToUpperInvariant(),
                "LCASE" => value.ToLowerInvariant(),
                _ => value,
            };
        }

        public override IEnumerable<Node> Walk() => [this, .. Argument.Walk()];
    }

    private sealed record JoinNode(IReadOnlyList<Node> Parts) : Node
    {
        public override string Evaluate(BarcodeScope scope) => string.Concat(Parts.Select(part => part.Evaluate(scope)));

        public override IEnumerable<Node> Walk() => [this, .. Parts.SelectMany(part => part.Walk())];
    }

    private sealed class Parser(string text)
    {
        private static readonly string[] Functions = ["TRIM", "LTRIM", "RTRIM", "UCASE", "LCASE", "CSTR"];

        private int position;

        public bool AtEnd => position >= text.Length;

        public void SkipSpace()
        {
            while (!AtEnd && char.IsWhiteSpace(text[position]))
            {
                position++;
            }
        }

        public Node ParseJoin()
        {
            var parts = new List<Node> { ParsePrimary() };
            while (true)
            {
                SkipSpace();
                if (AtEnd || text[position] != '&')
                {
                    break;
                }

                position++;
                parts.Add(ParsePrimary());
            }

            return parts.Count == 1 ? parts[0] : new JoinNode(parts);
        }

        private Node ParsePrimary()
        {
            SkipSpace();
            if (AtEnd)
            {
                throw new FormatException();
            }

            var ch = text[position];
            if (ch == '"')
            {
                return new TextNode(ReadString());
            }

            if (char.IsAsciiDigit(ch))
            {
                var start = position;
                while (!AtEnd && (char.IsAsciiDigit(text[position]) || text[position] == '.'))
                {
                    position++;
                }

                return new TextNode(text[start..position]);
            }

            if (ch == '(')
            {
                position++;
                var inner = ParseJoin();
                Expect(')');
                return inner;
            }

            var word = ReadIdentifier();
            if (Accept('!'))
            {
                var name = ReadIdentifier();
                Expect('.');
                if (!string.Equals(ReadIdentifier(), "Value", StringComparison.OrdinalIgnoreCase))
                {
                    throw new FormatException();
                }

                return word.ToUpperInvariant() switch
                {
                    "FIELDS" => new FieldNode(name),
                    "PARAMETERS" => new ParameterNode(name),
                    _ => throw new FormatException(),
                };
            }

            var upper = word.ToUpperInvariant();
            Expect('(');
            if (upper is "FIRST" or "LAST")
            {
                SkipSpace();
                if (!string.Equals(ReadIdentifier(), "Fields", StringComparison.OrdinalIgnoreCase))
                {
                    throw new FormatException();
                }

                Expect('!');
                var field = ReadIdentifier();
                Expect('.');
                if (!string.Equals(ReadIdentifier(), "Value", StringComparison.OrdinalIgnoreCase))
                {
                    throw new FormatException();
                }

                string? dataSet = null;
                SkipSpace();
                if (Accept(','))
                {
                    SkipSpace();
                    dataSet = ReadString();
                }

                Expect(')');
                return new AggregateNode(upper == "FIRST", field, dataSet);
            }

            if (!Functions.Contains(upper, StringComparer.Ordinal))
            {
                throw new FormatException();
            }

            var argument = ParseJoin();
            Expect(')');
            return new CallNode(upper, argument);
        }

        private string ReadString()
        {
            if (text[position] != '"')
            {
                throw new FormatException();
            }

            position++;
            var builder = new StringBuilder();
            while (true)
            {
                if (AtEnd)
                {
                    throw new FormatException();
                }

                var ch = text[position++];
                if (ch != '"')
                {
                    builder.Append(ch);
                    continue;
                }

                if (!AtEnd && text[position] == '"')
                {
                    builder.Append('"');
                    position++;
                    continue;
                }

                return builder.ToString();
            }
        }

        private string ReadIdentifier()
        {
            SkipSpace();
            var start = position;
            while (!AtEnd && (char.IsAsciiLetterOrDigit(text[position]) || text[position] == '_'))
            {
                position++;
            }

            if (position == start || !(char.IsAsciiLetter(text[start]) || text[start] == '_'))
            {
                throw new FormatException();
            }

            return text[start..position];
        }

        private bool Accept(char ch)
        {
            SkipSpace();
            if (!AtEnd && text[position] == ch)
            {
                position++;
                return true;
            }

            return false;
        }

        private void Expect(char ch)
        {
            if (!Accept(ch))
            {
                throw new FormatException();
            }
        }
    }
}

/// <summary>Where a barcode expression reads its values from.</summary>
internal sealed class BarcodeScope(
    Func<string, object?>? field = null,
    Func<string, object?>? parameter = null,
    Func<bool, string, string?, object?>? aggregate = null)
{
    public static BarcodeScope Empty { get; } = new();

    public object? Field(string name) => field?.Invoke(name);

    public object? Parameter(string name) => parameter?.Invoke(name);

    public object? Aggregate(bool first, string fieldName, string? dataSet) => aggregate?.Invoke(first, fieldName, dataSet);
}
