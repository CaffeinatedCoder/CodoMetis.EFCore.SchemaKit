using System.Text;

namespace CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;

/// <summary>
/// Parses a PostgreSQL scalar expression the way PostgreSQL's grammar does and prints it back in one
/// spelling, so two renderings compare equal exactly when PostgreSQL builds the same tree from them.
/// </summary>
/// <remarks>
/// The parity sweep compares the package's SQL with EF Core's for the same lambda. Comparing text
/// fails on things PostgreSQL never sees: a table alias, redundant parentheses, <c>x::int</c> against
/// <c>CAST(x AS integer)</c>, <c>int4</c> against <c>integer</c>. Stripping parentheses instead, as the
/// earlier piecemeal comparisons did, also hides a real difference: <c>(a OR b) AND c</c> and
/// <c>a OR b AND c</c> have the same tokens. So both sides are parsed with PostgreSQL's precedence
/// (<c>OR</c> &lt; <c>AND</c> &lt; <c>NOT</c> &lt; <c>IS</c> &lt; comparison &lt; other operators such as
/// <c>||</c> and <c>-&gt;&gt;</c> &lt; <c>+ -</c> &lt; <c>* / %</c> &lt; unary minus &lt; <c>::</c>) and printed fully
/// parenthesized. <c>AND</c> and <c>OR</c> chains are flattened, as the planner flattens them;
/// every other operator keeps its associativity, because an expression index matches only the
/// identical tree, and <c>(a || b) || c</c> is not <c>a || (b || c)</c> to it.
/// <para>
/// Beyond the parse, the planner rewrites some expressions before it compares an index with a
/// query (<c>eval_const_expressions</c>). Those rewrites are <see cref="Rules"/>, applied only when
/// the waiver file switches them on with its reason, so each one is a stated decision rather than a
/// silent normalization.
/// </para>
/// </remarks>
internal static class PostgresCanonicalForm
{
    /// <summary>
    /// The planner's rewrites a waiver may switch on: <c>negator</c> (<c>negate_clause</c>: NOT over a
    /// comparison becomes its negator, NOT is pushed through AND/OR and cancels itself),
    /// <c>boolean-equality</c> (<c>simplify_boolean_equality</c>: <c>x = TRUE</c> is <c>x</c>,
    /// <c>x = FALSE</c> is <c>NOT x</c>), and <c>integer-length</c> (<c>length()</c> returns
    /// <c>integer</c>, so a cast of it to <c>integer</c> is no node at all).
    /// </summary>
    public static readonly IReadOnlySet<string> Rules = new HashSet<string> { "negator", "boolean-equality", "integer-length" };

    /// <summary>
    /// What the depth-two sweep switches on beside <see cref="Rules" />, each asked of the planner by
    /// its live twin: <c>in-list</c> (<c>x IN (a, b)</c> is <c>x = a OR x = b</c> where a query's
    /// condition is proved from an index's), <c>known</c> (one side of an AND or an OR in the
    /// light of the other: what is joined to itself, and a null test beside what it settles),
    /// <c>constant</c> (what is known before a row is read: <c>NULL IS NULL</c>, <c>x AND TRUE</c>,
    /// <c>'a' || 'b'</c>), <c>implicit-cast</c> (the cast the parser puts around an operand of a
    /// <c>COALESCE</c> beside a wider one, or of <c>||</c>, by itself), and <c>digits</c> (one double written
    /// with other digits).
    /// </summary>
    public static readonly IReadOnlySet<string> DepthTwoRules = new HashSet<string> { "in-list", "known", "constant", "implicit-cast", "digits" };

    public static string Of(string sql, IReadOnlySet<string>? rules = null)
    {
        var parser = new Parser(Tokenize(sql));
        var node   = parser.ParseExpression();
        parser.ExpectEnd(sql);

        if (rules is not { Count: > 0 })
            return node.ToString();

        // To a fixed point: x <> TRUE becomes NOT x, which the negator rule may then take further.
        while (true)
        {
            var rewritten = Rewrite(node, rules);
            if (rewritten.ToString() == node.ToString())
                return rewritten.ToString();
            node = rewritten;
        }
    }

    private static readonly Dictionary<string, string> Negators = new()
    {
        ["="] = "<>", ["<>"] = "=", ["<"] = ">=", [">="] = "<", [">"] = "<=", ["<="] = ">",
    };

    private static Node Rewrite(Node node, IReadOnlySet<string> rules)
    {
        node = node switch
        {
            Binary binary   => binary with { Left = Rewrite(binary.Left, rules), Right = Rewrite(binary.Right, rules) },
            Logical logical => Logical.Of(logical.Operator, logical.Operands.Select(o => Rewrite(o, rules))),
            Prefix prefix   => prefix with { Operand = Rewrite(prefix.Operand, rules) },
            Is test         => test with { Operand = Rewrite(test.Operand, rules) },
            Call call       => call with { Arguments = call.Arguments.Select(a => Rewrite(a, rules)).ToList() },
            Cast cast       => cast with { Operand = Rewrite(cast.Operand, rules) },
            InList among    => among with { Operand = Rewrite(among.Operand, rules), Items = among.Items.Select(i => Rewrite(i, rules)).ToList() },
            Case @case      => new Case(@case.Branches.Select(b => (Rewrite(b.When, rules), Rewrite(b.Then, rules))).ToList(),
                                        @case.Else is null ? null : Rewrite(@case.Else, rules)),
            _               => node,
        };

        if (rules.Contains("negator") && node is Prefix { Operator: "NOT", Operand: var negated })
        {
            switch (negated)
            {
                case Binary binary when Negators.TryGetValue(binary.Operator, out var negator):
                    return binary with { Operator = negator };
                case Prefix { Operator: "NOT", Operand: var inner }:
                    return inner;
                case Is { Test: "NULL" or "NOT NULL" } test:
                    return test with { Test = test.Test == "NULL" ? "NOT NULL" : "NULL" };
                case Logical logical:
                    return Logical.Of(logical.Operator == "AND" ? "OR" : "AND", logical.Operands.Select(o => (Node)new Prefix("NOT", o)));
            }
        }

        if (rules.Contains("boolean-equality") && node is Binary { Operator: "=" or "<>" } equality)
        {
            var (operand, constant) = equality.Right is Leaf { Text: "TRUE" or "FALSE" } right ? (equality.Left, right.Text)
                                    : equality.Left is Leaf { Text: "TRUE" or "FALSE" } left   ? (equality.Right, left.Text)
                                                                                                : (null, null);
            if (operand is not null)
                return (constant == "TRUE") == (equality.Operator == "=") ? operand : new Prefix("NOT", operand);
        }

        if (rules.Contains("in-list") && node is InList list)
            return Logical.Of(list.Not ? "AND" : "OR", list.Items.Select(item => (Node)new Binary(list.Not ? "<>" : "=", list.Operand, item)));

        // Beside an operand of an AND, that operand holds; beside one of an OR, it does not. In an
        // order of their own, since the planner proves one clause from another wherever it stands.
        if (rules.Contains("known") && node is Logical joinedConditions)
        {
            var parts = joinedConditions.Operands.DistinctBy(o => o.ToString()).OrderBy(o => o.ToString(), StringComparer.Ordinal).ToList();
            for (var i = 0; i < parts.Count; i++)
                for (var j = 0; j < parts.Count; j++)
                    if (i != j)
                        parts[j] = Knowing(parts[j], parts[i], holds: joinedConditions.Operator == "AND");
            node = Logical.Of(joinedConditions.Operator, parts);

            // (a OR n) AND (b OR n) AND c is ((a AND b) OR n) AND c.
            if (node is Logical { Operands: var all } some
                && all.OfType<Logical>().SelectMany(side => side.Operands.Select(o => o.ToString()).Distinct()).GroupBy(text => text).Where(text => text.Count() > 1 && text.Count() < all.Count)
                      .Select(text => text.Key).OrderBy(text => text, StringComparer.Ordinal).FirstOrDefault() is { } common)
            {
                var having = all.OfType<Logical>().Where(side => side.Operands.Any(o => o.ToString() == common)).ToList();
                var rests  = having.Select(side => side.Operands.Where(o => o.ToString() != common).ToList()).ToList();
                if (rests.All(rest => rest.Count > 0))
                    node = Logical.Of(some.Operator,
                    [
                        .. all.Where(o => o is not Logical side || !having.Contains(side)),
                        Logical.Of(having[0].Operator, [having[0].Operands.First(o => o.ToString() == common), Logical.Of(some.Operator, rests.Select(rest => Logical.Of(having[0].Operator, rest)))]),
                    ]);
            }

            // (a OR n) AND (b OR n) is (a AND b) OR n: what both sides have stands once.
            if (node is Logical { Operands: var sides } outer && sides.All(o => o is Logical))
            {
                var inner = sides.Cast<Logical>().ToList();
                var shared = inner[0].Operands.Where(o => inner.All(i => i.Operands.Any(other => other.ToString() == o.ToString()))).ToList();
                // And (a OR n) AND n is n: a side that is nothing else decides.
                if (shared.Count > 0 && inner.Any(i => i.Operands.All(o => shared.Any(one => one.ToString() == o.ToString()))))
                    node = Logical.Of(inner[0].Operator, shared);
                else if (shared.Count > 0)
                    node = Logical.Of(inner[0].Operator, [.. shared, Logical.Of(outer.Operator, inner.Select(i => Logical.Of(i.Operator, i.Operands.Where(o => shared.All(one => one.ToString() != o.ToString())))))]);
            }
        }

        if (rules.Contains("constant"))
        {
            if (node is Is { Test: "NULL" or "NOT NULL", Operand: Leaf { IsConstant: true } known } knownTest)
                return new Leaf(known.Text == "NULL" == (knownTest.Test == "NULL") ? "TRUE" : "FALSE");
            if (node is Is { Test: "NULL" or "NOT NULL" } required && NeverNull(required.Operand))
                return new Leaf(required.Test == "NULL" ? "FALSE" : "TRUE");
            if (node is Logical logic && logic.Operands.Any(o => o is Leaf { Text: "TRUE" or "FALSE" }))
            {
                var (deciding, nothing) = logic.Operator == "AND" ? ("FALSE", "TRUE") : ("TRUE", "FALSE");
                if (logic.Operands.Any(o => o is Leaf leaf && leaf.Text == deciding)) return new Leaf(deciding);
                var rest = logic.Operands.Where(o => o is not Leaf leaf || leaf.Text != nothing).ToList();
                return rest.Count == 0 ? new Leaf(nothing) : Logical.Of(logic.Operator, rest);
            }

            if (node is Prefix { Operator: "NOT", Operand: Leaf { Text: "TRUE" or "FALSE" } flag })
                return new Leaf(flag.Text == "TRUE" ? "FALSE" : "TRUE");
            if (node is Binary { Operator: "||", Left: Leaf { Text: ['\'', ..] } a, Right: Leaf { Text: ['\'', ..] } b })
                return new Leaf(a.Text[..^1] + b.Text[1..]);
            // A null among the operands of a COALESCE is none of them, and one operand is itself.
            if (node is Call { Name: "coalesce" } nulls && nulls.Arguments.Any(o => o is Leaf { Text: "NULL" }) && nulls.Arguments.Where(o => o is not Leaf { Text: "NULL" }).ToList() is { Count: > 0 } known2)
                return known2.Count == 1 ? known2[0] : nulls with { Arguments = known2 };
        }

        if (rules.Contains("implicit-cast"))
        {
            if (node is Call { Name: "coalesce" } mixed && mixed.Arguments.Any(o => IsMadeByTheParser(o, mixed)))
                return mixed with { Arguments = mixed.Arguments.Select(o => IsMadeByTheParser(o, mixed) ? ((Cast)o).Operand : o).ToList() };
            if (node is Binary { Operator: "||" } joined && (joined.Left is Cast { Type: "text" } || joined.Right is Cast { Type: "text" }))
                return joined with { Left = joined.Left is Cast { Type: "text" } l ? l.Operand : joined.Left, Right = joined.Right is Cast { Type: "text" } t ? t.Operand : joined.Right };
        }

        if (rules.Contains("digits") && node is Leaf { Text: [>= '0' and <= '9', ..] } digits && digits.Text.Length > 17
            && double.Parse(digits.Text, System.Globalization.CultureInfo.InvariantCulture).ToString("R", System.Globalization.CultureInfo.InvariantCulture) is var shortest && shortest.Length < digits.Text.Length)
            return new Leaf(shortest);

        // Beside a double, 5 and 5.0 are the double 5. Beside a decimal they are two constants.
        if (rules.Contains("digits") && node is Binary { Operator: "=" or "<>" or "<" or "<=" or ">" or ">=" } doubles && (IsDouble(doubles.Left) || IsDouble(doubles.Right)))
            return doubles with { Left = AsDouble(doubles.Left), Right = AsDouble(doubles.Right) };

        if (rules.Contains("integer-length") && node is Cast { Type: "integer", Operand: Call { Name: "length" } length })
            return length;

        return node;
    }

    /// <summary>
    /// Whether the parser puts a cast around the operand of a <c>COALESCE</c> by itself: only where
    /// another operand is of that type without one. <c>COALESCE("NInt"::bigint, "NShort"::bigint)</c>
    /// without its casts is an integer, another expression.
    /// </summary>
    private static bool IsMadeByTheParser(Node node, Call coalesce) => node is Cast { Type: "bigint" or "integer" } cast && coalesce.Arguments.Any(other => IsOfType(other, cast.Type));

    private static bool IsOfType(Node node, string type) => node switch
    {
        Call { Name: "coalesce" } inner => inner.Arguments.Any(argument => IsOfType(argument, type)),
        Call { Name: "length" }         => type == "integer",
        Leaf { Text: ['"', ..] } column => typeof(ParityRow).GetProperty(column.Text.Trim('"')) is { } property
                                           && (Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType) == (type == "bigint" ? typeof(long) : typeof(int)),
        _                               => false,
    };

    /// <summary>The columns of <see cref="ParityRow" /> that cannot be null, by its annotations, which the model has not changed.</summary>
    private static readonly HashSet<string> Required = [.. typeof(ParityRow).GetProperties()
        .Where(p => new System.Reflection.NullabilityInfoContext().Create(p).ReadState == System.Reflection.NullabilityState.NotNull)
        .Select(p => $"\"{p.Name}\"")];

    private static bool IsDouble(Node node) => node is Leaf { Text: "\"Dbl\"" or "\"NDbl\"" } || node is Call { Name: "coalesce" } first && first.Arguments.Any(IsDouble);

    private static Node AsDouble(Node node)
        => node is Leaf { Text: [>= '0' and <= '9', ..] } number ? new Leaf(double.Parse(number.Text, System.Globalization.CultureInfo.InvariantCulture).ToString("R", System.Globalization.CultureInfo.InvariantCulture)) : node;

    // What the planner knows of a column declared NOT NULL, and of what is computed from columns:
    // every function here is strict, and a COALESCE is null only when every operand is.
    private static bool NeverNull(Node node) => node switch
    {
        Leaf { IsConstant: true } constant => constant.Text != "NULL",
        Leaf column                        => Required.Contains(column.Text),
        Call { Name: "coalesce" } first    => first.Arguments.Any(NeverNull),
        Call function                      => function.Arguments.All(argument => NeverNull(argument) || argument is Leaf { Text: "E" }),
        Binary { Operator: "||" } joined   => NeverNull(joined.Left) && NeverNull(joined.Right),
        Cast cast                          => NeverNull(cast.Operand),
        _                                  => false,
    };

    private static Node Knowing(Node node, Node known, bool holds)
    {
        if (node.ToString() == known.ToString())
            return new Leaf(holds ? "TRUE" : "FALSE");
        if (node is not Prefix && known is Prefix { Operator: "NOT", Operand: var not } && node.ToString() == not.ToString()
            || node is Prefix { Operator: "NOT", Operand: var itself } && itself.ToString() == known.ToString())
            return new Leaf(holds ? "FALSE" : "TRUE");
        if (node is Is { Test: "NULL" or "NOT NULL" } test && known is Is { Test: "NULL" or "NOT NULL" } other && test.Operand.ToString() == other.Operand.ToString())
            return new Leaf(holds ? "FALSE" : "TRUE");

        return node switch
        {
            Logical logical                    => Logical.Of(logical.Operator, logical.Operands.Select(o => Knowing(o, known, holds))),
            Prefix { Operator: "NOT" } negated => negated with { Operand = Knowing(negated.Operand, known, holds) },
            _                                  => node,
        };
    }

    // ── Tokens ──

    private enum TokenKind { Word, QuotedIdentifier, String, Number, Symbol, End }

    private sealed record Token(TokenKind Kind, string Text)
    {
        public bool IsWord(string word) => Kind == TokenKind.Word && string.Equals(Text, word, StringComparison.OrdinalIgnoreCase);

        public bool IsSymbol(string symbol) => Kind == TokenKind.Symbol && Text == symbol;
    }

    private static readonly string[] Symbols =
        ["->>", "#>>", "::", "->", "#>", "||", "<>", "!=", "<=", ">=", "@>", "<@", "=", "<", ">", "+", "-", "*", "/", "%", "^",
         "(", ")", ",", "[", "]", "."];

    private static List<Token> Tokenize(string sql)
    {
        var tokens = new List<Token>();
        var i      = 0;

        while (i < sql.Length)
        {
            var ch = sql[i];

            if (char.IsWhiteSpace(ch))
            {
                i++;
                continue;
            }

            if ((ch is 'E' or 'e') && i + 1 < sql.Length && sql[i + 1] == '\'')
            {
                i++;
                tokens.Add(new Token(TokenKind.String, ReadQuoted(sql, ref i, '\'', escapes: true)));
                continue;
            }

            if (ch == '\'')
            {
                tokens.Add(new Token(TokenKind.String, ReadQuoted(sql, ref i, '\'', escapes: false)));
                continue;
            }

            if (ch == '"')
            {
                tokens.Add(new Token(TokenKind.QuotedIdentifier, ReadQuoted(sql, ref i, '"', escapes: false)));
                continue;
            }

            if (char.IsDigit(ch))
            {
                var start = i;
                while (i < sql.Length && (char.IsDigit(sql[i]) || sql[i] == '.' && i + 1 < sql.Length && char.IsDigit(sql[i + 1])))
                    i++;
                if (i < sql.Length && sql[i] is 'e' or 'E' && i + 1 < sql.Length && (char.IsDigit(sql[i + 1]) || sql[i + 1] is '+' or '-'))
                {
                    i += 2;
                    while (i < sql.Length && char.IsDigit(sql[i]))
                        i++;
                }

                tokens.Add(new Token(TokenKind.Number, sql[start..i]));
                continue;
            }

            if (char.IsLetter(ch) || ch is '_' or '@')
            {
                var start = i;
                i++;
                while (i < sql.Length && (char.IsLetterOrDigit(sql[i]) || sql[i] == '_'))
                    i++;
                tokens.Add(new Token(TokenKind.Word, sql[start..i]));
                continue;
            }

            var symbol = Symbols.FirstOrDefault(s => string.CompareOrdinal(sql, i, s, 0, s.Length) == 0)
                      ?? throw new FormatException($"Unexpected '{ch}' at {i} in: {sql}");
            tokens.Add(new Token(TokenKind.Symbol, symbol));
            i += symbol.Length;
        }

        tokens.Add(new Token(TokenKind.End, ""));
        return tokens;
    }

    // Returns the value, not the spelling: 'a''b' and E'a\'b' are the same constant to PostgreSQL.
    private static string ReadQuoted(string sql, ref int i, char quote, bool escapes)
    {
        var value = new StringBuilder();
        i++;

        while (true)
        {
            if (i >= sql.Length)
                throw new FormatException($"Unterminated {quote} in: {sql}");

            var ch = sql[i];

            if (escapes && ch == '\\' && i + 1 < sql.Length)
            {
                value.Append(sql[i + 1] switch { 't' => '\t', 'n' => '\n', 'r' => '\r', 'b' => '\b', 'f' => '\f', var other => other });
                i += 2;
                continue;
            }

            if (ch == quote)
            {
                if (i + 1 < sql.Length && sql[i + 1] == quote)
                {
                    value.Append(quote);
                    i += 2;
                    continue;
                }

                i++;
                return value.ToString();
            }

            value.Append(ch);
            i++;
        }
    }

    // ── Tree ──

    private abstract record Node;

    private sealed record Leaf(string Text) : Node
    {
        public bool IsConstant => Text is "NULL" or "TRUE" or "FALSE" || Text is ['\'' or (>= '0' and <= '9') or '-', ..];

        public override string ToString() => Text;
    }

    private sealed record Binary(string Operator, Node Left, Node Right) : Node
    {
        public override string ToString() => $"({Left} {Operator} {Right})";
    }

    private sealed record Logical(string Operator, IReadOnlyList<Node> Operands) : Node
    {
        // The planner flattens AND/OR chains whatever their parentheses, so the canonical form does too.
        public static Node Of(string op, IEnumerable<Node> operands)
        {
            var flat = operands.SelectMany(o => o is Logical l && l.Operator == op ? l.Operands : [o]).ToList();
            return flat.Count == 1 ? flat[0] : new Logical(op, flat);
        }

        public override string ToString() => "(" + string.Join($" {Operator} ", Operands) + ")";
    }

    private sealed record Prefix(string Operator, Node Operand) : Node
    {
        public override string ToString() => $"{Operator}({Operand})";
    }

    private sealed record Is(Node Operand, string Test) : Node
    {
        public override string ToString() => $"({Operand} IS {Test})";
    }

    private sealed record InList(Node Operand, IReadOnlyList<Node> Items, bool Not) : Node
    {
        public override string ToString() => $"({Operand} {(Not ? "NOT IN" : "IN")} ({string.Join(", ", Items)}))";
    }

    private sealed record Call(string Name, IReadOnlyList<Node> Arguments) : Node
    {
        public override string ToString() => $"{Name}({string.Join(", ", Arguments)})";
    }

    private sealed record Cast(Node Operand, string Type) : Node
    {
        public override string ToString() => $"CAST({Operand} AS {Type})";
    }

    private sealed record Case(IReadOnlyList<(Node When, Node Then)> Branches, Node? Else) : Node
    {
        public override string ToString()
            => "CASE" + string.Concat(Branches.Select(b => $" WHEN {b.When} THEN {b.Then}")) + (Else is null ? "" : $" ELSE {Else}") + " END";
    }

    // ── Grammar, by PostgreSQL's operator precedence ──

    private sealed class Parser(List<Token> tokens)
    {
        private int _position;

        private Token Current => tokens[_position];

        private Token Next() => tokens[_position++];

        private void Expect(Func<Token, bool> match, string what)
        {
            if (!match(Current))
                throw new FormatException($"Expected {what} at '{Current.Text}'.");
            _position++;
        }

        public void ExpectEnd(string sql)
        {
            if (Current.Kind != TokenKind.End)
                throw new FormatException($"Unexpected '{Current.Text}' after a complete expression in: {sql}");
        }

        public Node ParseExpression() => ParseOr();

        private Node ParseOr() => ParseChain("OR", ParseAnd);

        private Node ParseAnd() => ParseChain("AND", ParseNot);

        private Node ParseChain(string keyword, Func<Node> operand)
        {
            var operands = new List<Node> { operand() };
            while (Current.IsWord(keyword))
            {
                _position++;
                operands.Add(operand());
            }

            return Logical.Of(keyword, operands);
        }

        private Node ParseNot()
        {
            if (!Current.IsWord("NOT"))
                return ParseIs();

            _position++;
            return new Prefix("NOT", ParseNot());
        }

        private Node ParseIs()
        {
            var operand = ParseComparison();

            while (Current.IsWord("IS"))
            {
                _position++;
                var not = Current.IsWord("NOT");
                if (not)
                    _position++;

                var test = Next();
                operand = new Is(operand, (not ? "NOT " : "") + test.Text.ToUpperInvariant());
            }

            return operand;
        }

        private Node ParseComparison()
        {
            var left = ParseOther();

            if (Current.Kind == TokenKind.Symbol && Current.Text is "=" or "<>" or "!=" or "<" or ">" or "<=" or ">=")
            {
                var op = Next().Text;
                return new Binary(op == "!=" ? "<>" : op, left, ParseOther());
            }

            if (Current.IsWord("IN") || Current.IsWord("NOT") && tokens[_position + 1].IsWord("IN"))
            {
                var not = Current.IsWord("NOT");
                _position += not ? 2 : 1;
                Expect(t => t.IsSymbol("("), "(");
                return new InList(left, ParseList(")"), not);
            }

            if (Current.IsWord("LIKE") || Current.IsWord("ILIKE"))
            {
                var op = Next().Text.ToUpperInvariant();
                return new Binary(op, left, ParseOther());
            }

            return left;
        }

        // Every operator PostgreSQL has no dedicated precedence for: ||, ->>, #>>, ->, #>, @>, <@.
        private Node ParseOther()
        {
            var left = ParseAdditive();
            while (Current.Kind == TokenKind.Symbol && Current.Text is "||" or "->>" or "#>>" or "->" or "#>" or "@>" or "<@")
            {
                var op = Next().Text;
                left = new Binary(op, left, ParseAdditive());
            }

            return left;
        }

        private Node ParseAdditive()
        {
            var left = ParseMultiplicative();
            while (Current.IsSymbol("+") || Current.IsSymbol("-"))
            {
                var op = Next().Text;
                left = new Binary(op, left, ParseMultiplicative());
            }

            return left;
        }

        private Node ParseMultiplicative()
        {
            var left = ParseUnary();
            while (Current.IsSymbol("*") || Current.IsSymbol("/") || Current.IsSymbol("%"))
            {
                var op = Next().Text;
                left = new Binary(op, left, ParseUnary());
            }

            return left;
        }

        private Node ParseUnary()
        {
            if (!Current.IsSymbol("-"))
                return ParsePostfix();

            _position++;
            var operand = ParseUnary();

            // PostgreSQL folds a minus in front of a numeric constant into the constant.
            return operand is Leaf { Text: var number } && number.Length > 0 && char.IsDigit(number[0])
                       ? new Leaf("-" + number)
                       : new Prefix("-", operand);
        }

        private Node ParsePostfix()
        {
            var node = ParsePrimary();

            while (true)
            {
                if (Current.IsSymbol("::"))
                {
                    _position++;
                    node = TypedLiteral(node, ParseType());
                }
                else if (Current.IsSymbol("["))
                {
                    _position++;
                    var index = ParseExpression();
                    Expect(t => t.IsSymbol("]"), "]");
                    node = new Binary("[]", node, index);
                }
                else
                    return node;
            }
        }

        private Node ParsePrimary()
        {
            var token = Next();

            switch (token.Kind)
            {
                case TokenKind.Number:
                    return new Leaf(token.Text);

                case TokenKind.String:
                    return new Leaf("'" + token.Text.Replace("'", "''") + "'");

                case TokenKind.QuotedIdentifier:
                    return new Leaf("\"" + token.Text + "\"");

                case TokenKind.Symbol when token.Text == "(":
                {
                    var inner = ParseExpression();
                    Expect(t => t.IsSymbol(")"), ")");
                    return inner;
                }

                case TokenKind.Word:
                    return ParseWord(token);
            }

            throw new FormatException($"Unexpected '{token.Text}'.");
        }

        private Node ParseWord(Token word)
        {
            // A table alias: p."Name" is the column "Name" to an expression over one table.
            if (Current.IsSymbol(".") && tokens[_position + 1].Kind == TokenKind.QuotedIdentifier)
            {
                _position++;
                return ParsePrimary();
            }

            var upper = word.Text.ToUpperInvariant();

            switch (upper)
            {
                case "TRUE" or "FALSE" or "NULL":
                    return new Leaf(upper);

                case "CAST":
                {
                    Expect(t => t.IsSymbol("("), "(");
                    var operand = ParseExpression();
                    Expect(t => t.IsWord("AS"), "AS");
                    var type = ParseType();
                    Expect(t => t.IsSymbol(")"), ")");
                    return TypedLiteral(operand, type);
                }

                case "ARRAY":
                {
                    Expect(t => t.IsSymbol("["), "[");
                    var elements = ParseList("]");
                    return new Call("ARRAY", elements);
                }

                case "CASE":
                {
                    var branches = new List<(Node, Node)>();
                    Node? otherwise = null;
                    while (Current.IsWord("WHEN"))
                    {
                        _position++;
                        var when = ParseExpression();
                        Expect(t => t.IsWord("THEN"), "THEN");
                        branches.Add((when, ParseExpression()));
                    }

                    if (Current.IsWord("ELSE"))
                    {
                        _position++;
                        otherwise = ParseExpression();
                    }

                    Expect(t => t.IsWord("END"), "END");
                    return new Case(branches, otherwise);
                }
            }

            if (Current.IsSymbol("("))
            {
                _position++;
                return new Call(word.Text.ToLowerInvariant(), ParseList(")"));
            }

            return new Leaf(word.Text);
        }

        private List<Node> ParseList(string close)
        {
            var items = new List<Node>();
            if (Current.IsSymbol(close))
            {
                _position++;
                return items;
            }

            while (true)
            {
                items.Add(ParseExpression());
                if (Current.IsSymbol(close))
                {
                    _position++;
                    return items;
                }

                Expect(t => t.IsSymbol(","), ", or " + close);
            }
        }

        // 'A'::text is the text constant 'A' to the parser, the same Const an untyped 'A' becomes
        // where text is expected; any other cast stays a node.
        private static Node TypedLiteral(Node operand, string type)
            => type == "text" && operand is Leaf { Text: ['\'', ..] } ? operand : new Cast(operand, type);

        // What may stand behind a type and is no word of one: x::bigint OR y IS NULL.
        private static readonly HashSet<string> AfterAType = new(["AS", "OR", "AND", "IS", "THEN", "ELSE", "WHEN", "END", "IN", "NOT", "LIKE", "ILIKE"], StringComparer.OrdinalIgnoreCase);

        private string ParseType()
        {
            var words = new List<string>();
            while (Current.Kind == TokenKind.Word && !AfterAType.Contains(Current.Text))
                words.Add(Next().Text.ToLowerInvariant());

            var type = TypeAliases.GetValueOrDefault(string.Join(" ", words), string.Join(" ", words));

            if (Current.IsSymbol("("))
            {
                _position++;
                type += "(" + string.Join(",", ParseList(")")) + ")";
            }

            while (Current.IsSymbol("["))
            {
                _position++;
                Expect(t => t.IsSymbol("]"), "]");
                type += "[]";
            }

            return type;
        }
    }

    // The names PostgreSQL's parser maps onto one type before it builds the tree.
    private static readonly Dictionary<string, string> TypeAliases = new()
    {
        ["int"]                         = "integer",
        ["int4"]                        = "integer",
        ["int8"]                        = "bigint",
        ["int2"]                        = "smallint",
        ["float8"]                      = "double precision",
        ["float4"]                      = "real",
        ["bool"]                        = "boolean",
        ["varchar"]                     = "character varying",
        ["timestamp"]                   = "timestamp without time zone",
        ["timestamptz"]                 = "timestamp with time zone",
        ["decimal"]                     = "numeric",
    };
}
