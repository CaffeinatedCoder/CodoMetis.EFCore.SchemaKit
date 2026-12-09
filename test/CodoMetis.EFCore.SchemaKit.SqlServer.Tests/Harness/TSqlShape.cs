namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

/// <summary>
/// The tree SQL Server builds from an expression, written out with every group in parentheses:
/// two texts with the same shape are the same expression to the server, whatever parentheses
/// each was written with. For the forms the spelling and the provider's queries write and no
/// others; anything else is a <see cref="FormatException" />, never a guess.
/// </summary>
/// <remarks>
/// The precedence is T-SQL's: <c>OR</c>, <c>AND</c>, <c>NOT</c>, a comparison or a null test,
/// <c>+</c> and <c>-</c>, then a call, a <c>CASE</c>, a <c>CAST</c>, a literal or a column.
/// <c>AND</c>, <c>OR</c> and <c>+</c> are written as one list however they were grouped. The
/// live sweep holds the same pairs on the server, by the rows each selects.
/// </remarks>
internal static class TSqlShape
{
    public static string Of(string sql)
    {
        var parser = new Parser(Tokens(sql));
        var shape = parser.Or();
        return parser.AtEnd ? shape.Text : throw new FormatException($"'{parser.Peek}' was not expected in: {sql}");
    }

    private sealed record Node(string Kind, string Text, IReadOnlyList<Node> Parts);

    private static List<string> Tokens(string sql)
    {
        List<string> tokens = [];
        var i = 0;
        while (i < sql.Length)
        {
            var c = sql[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c == '\'' || (c == 'N' && i + 1 < sql.Length && sql[i + 1] == '\''))
            {
                var start = i;
                i = sql.IndexOf('\'', i) + 1;
                while (true)
                {
                    var end = sql.IndexOf('\'', i);
                    if (end < 0) throw new FormatException($"A literal without its end in: {sql}");
                    i = end + 1;
                    if (i < sql.Length && sql[i] == '\'') i++;
                    else break;
                }

                tokens.Add(sql[start..i]);
            }
            else if (c == '[')
            {
                var end = sql.IndexOf(']', i);
                tokens.Add(sql[i..(end + 1)]);
                i = end + 1;
            }
            else if (char.IsDigit(c))
            {
                var start = i;
                while (i < sql.Length && (char.IsLetterOrDigit(sql[i]) || sql[i] == '.' || ((sql[i] is '+' or '-') && sql[i - 1] is 'E' or 'e'))) i++;
                tokens.Add(sql[start..i]);
            }
            else if (char.IsLetter(c) || c is '_' or '@')
            {
                var start = i;
                while (i < sql.Length && (char.IsLetterOrDigit(sql[i]) || sql[i] is '_' or '@')) i++;
                tokens.Add(sql[start..i].ToUpperInvariant());
            }
            else if (i + 1 < sql.Length && sql.AsSpan(i, 2) is "<>" or "<=" or ">=" or "!=")
            {
                tokens.Add(sql.Substring(i, 2));
                i += 2;
            }
            else
            {
                tokens.Add(c.ToString());
                i++;
            }
        }

        return tokens;
    }

    private sealed class Parser(List<string> tokens)
    {
        private int _at;

        public bool AtEnd => _at >= tokens.Count;

        public string Peek => AtEnd ? "the end" : tokens[_at];

        private string Next() => AtEnd ? throw new FormatException("The text ends too early.") : tokens[_at++];

        private bool Take(string token)
        {
            if (AtEnd || tokens[_at] != token) return false;
            _at++;
            return true;
        }

        private void Expect(string token)
        {
            if (!Take(token)) throw new FormatException($"'{token}' was expected and '{Peek}' is there.");
        }

        public Node Or() => List("OR", And);

        private Node And() => List("AND", Not);

        // One list for a chain of the same operator, however it was grouped.
        private Node List(string op, Func<Node> part)
        {
            List<Node> parts = [];
            do
            {
                var next = part();
                if (next.Kind == op) parts.AddRange(next.Parts);
                else parts.Add(next);
            }
            while (Take(op));

            return parts.Count == 1 ? parts[0] : new Node(op, "(" + string.Join($" {op} ", parts.Select(p => p.Text)) + ")", parts);
        }

        private Node Not() => Take("NOT") ? Leaf($"NOT {Not().Text}") : Comparison();

        private Node Comparison()
        {
            var left = Sum();
            if (Take("IS"))
            {
                var not = Take("NOT");
                Expect("NULL");
                return Leaf($"({left.Text} IS {(not ? "NOT " : "")}NULL)");
            }

            if (!AtEnd && tokens[_at] is "=" or "<>" or "<" or "<=" or ">" or ">=")
            {
                var op = Next();
                return Leaf($"({left.Text} {op} {Sum().Text})");
            }

            return left;
        }

        private Node Sum() => List("+", Primary);

        private Node Primary()
        {
            var token = Next();
            switch (token)
            {
                case "(":
                {
                    var inner = Or();
                    Expect(")");
                    return inner;
                }

                case "-":
                    return Leaf("-" + Primary().Text);

                case "CASE":
                {
                    Expect("WHEN");
                    var when = Or();
                    Expect("THEN");
                    var then = Or();
                    Expect("ELSE");
                    var otherwise = Or();
                    Expect("END");
                    return Leaf($"CASE WHEN {when.Text} THEN {then.Text} ELSE {otherwise.Text} END");
                }

                case "CAST":
                {
                    Expect("(");
                    var value = Or();
                    Expect("AS");
                    var type = Next();
                    if (Take("("))
                    {
                        type += "(";
                        while (!Take(")")) type += Next();
                        type += ")";
                    }

                    Expect(")");
                    return Leaf($"CAST({value.Text} AS {type})");
                }
            }

            if (token is ")" or "," or "=" or "<>" or "<" or "<=" or ">" or ">=" or "AND" or "OR" or "THEN" or "ELSE" or "END" or "AS")
                throw new FormatException($"'{token}' stands where a value was expected.");

            if (!Take("(")) return Leaf(token);

            // A call.
            List<string> arguments = [];
            if (!Take(")"))
            {
                do arguments.Add(Or().Text);
                while (Take(","));
                Expect(")");
            }

            return Leaf($"{token}({string.Join(", ", arguments)})");
        }

        private static Node Leaf(string text) => new("", text, []);
    }
}
