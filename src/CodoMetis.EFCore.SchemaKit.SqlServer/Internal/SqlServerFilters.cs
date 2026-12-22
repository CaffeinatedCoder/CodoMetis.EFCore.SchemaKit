using System.Collections.Frozen;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

/// <summary>
/// What SQL Server takes in the filter of an index, which is far less than it takes in a query:
/// a column compared with a constant, a null test, <c>IN</c> with constants, and those joined by
/// <c>AND</c>. A lambda that becomes anything else is refused here, before a migration exists.
/// </summary>
/// <remarks>
/// <para>
/// Measured on SQL Server 2022, form by form (<c>SqlServerFilterLiveTests</c> holds each row
/// against the server). Refused there: <c>OR</c>, <c>NOT</c>, <c>BETWEEN</c> and <c>LIKE</c>
/// (Msg 156), <c>NOT IN</c> (Msg 102), a function or an operator over a column, a cast of a
/// column, a column compared with a column, a constant on the left, a <c>CASE</c> and a
/// <c>COLLATE</c> (Msg 10735), a comparison with <c>NULL</c> (Msg 10620), a constant of a type
/// that ranks above the column's (Msg 10611) or of a type with <c>max</c> (Msg 10612), and a
/// computed column, persisted or not (Msg 10609). Taken: parentheses anywhere, and a constant
/// in a <c>CAST</c>.
/// </para>
/// <para>
/// Two moments. Where the lambda is written, <see cref="RequireForm" /> refuses what no model
/// can make a filter of: it reads the tree, so the refusal is on the consumer's line. At the
/// diff, of the context's own model, <see cref="RequireTaken" /> reads the condition as it is
/// stored, which is the SQL that would be sent: whether a comparison keeps its null rows with an
/// <c>OR</c>, whether a column is cast to a wider type and how a value is written are the
/// model's facts (<see cref="WhyNotTaken" />, #411). The second is the rule; the first is the
/// same rule where it can be known earlier.
/// </para>
/// <para>
/// SQL written by hand is not judged: it is the consumer's own, and the server's to take or
/// refuse. Only a lambda is promised a refusal before a migration exists.
/// </para>
/// </remarks>
internal static class SqlServerFilters
{
    // ── Where the lambda is written ──

    /// <summary>Refuses a condition no model can make a filter of.</summary>
    /// <param name="condition">The condition, which the translator has taken already.</param>
    /// <exception cref="NotSupportedException">The condition has a form SQL Server takes in no filter.</exception>
    public static void RequireForm(LambdaExpression condition)
    {
        if (condition.Parameters.Count == 1) Walk(condition.Body, condition, negated: false);
    }

    // The boolean structure, as the kernel's translator walks it: every negation is pushed down
    // to what it negates (SqlServerSpelling.KeepsNegation, #412), which turns an AND into an OR
    // and an OR into an AND. A comparison is not judged by its negation here: whether its
    // complement is one comparison or keeps null rows with an OR or a CASE is the model's to say.
    private static void Walk(Expression node, LambdaExpression lambda, bool negated)
    {
        node = Unconverted(node);

        switch (node)
        {
            case UnaryExpression { NodeType: ExpressionType.Not } not:
                Walk(not.Operand, lambda, !negated);
                return;

            case BinaryExpression { NodeType: ExpressionType.AndAlso or ExpressionType.OrElse } logical:
                // An || that is not negated is an OR, and an && under a negation is one. An ||
                // under a negation is an AND.
                if (logical.NodeType == ExpressionType.OrElse != negated)
                    throw new NotSupportedException(SqlServerStrings.FilterTakesNoOr(lambda.ToString(), logical.ToString()));

                Walk(logical.Left, lambda, negated);
                Walk(logical.Right, lambda, negated);
                return;

            case BinaryExpression
            {
                NodeType: ExpressionType.Equal or ExpressionType.NotEqual or ExpressionType.LessThan or ExpressionType.LessThanOrEqual
                    or ExpressionType.GreaterThan or ExpressionType.GreaterThanOrEqual,
            } comparison:
                Compared(comparison, lambda);
                return;
        }
    }

    private enum Side
    {
        Property,
        Value,
        ByHand,
        Computed,
    }

    private static void Compared(BinaryExpression comparison, LambdaExpression lambda)
    {
        var entity = lambda.Parameters[0];
        var (left, right) = (SideOf(comparison.Left, entity), SideOf(comparison.Right, entity));

        // A test for null is written over the columns the operand is null through, whatever the
        // operand is: x.Tag.Trim() == null is [Tag] IS NULL. SQL written by hand is none of the
        // sides below, so a comparison with it is not judged.
        if (IsNull(comparison.Left, left) || IsNull(comparison.Right, right)) return;

        if (left == Side.Computed || right == Side.Computed)
            throw new NotSupportedException(SqlServerStrings.FilterComparesAColumn(lambda.ToString(), comparison.ToString()));

        if (left == Side.Property && right == Side.Property)
            throw new NotSupportedException(SqlServerStrings.FilterComparesWithAValue(lambda.ToString(), comparison.ToString()));

        if (left == Side.Value && right == Side.Property)
            throw new NotSupportedException(SqlServerStrings.FilterHasTheColumnFirst(lambda.ToString(), comparison.ToString()));
    }

    private static bool IsNull(Expression node, Side side)
        => side == Side.Value && Expression.Lambda(Unconverted(node)).Compile().DynamicInvoke() is null;

    // A property is a chain of members from the entity, under conversions and the Value of a
    // nullable. A member the spelling writes from its target, a string's Length, is computed
    // from a column, and so is a call, a concatenation and a ??.
    private static Side SideOf(Expression node, ParameterExpression entity)
    {
        node = Unconverted(node);
        if (IsByHand(node)) return Side.ByHand;

        var reads = new Reads(entity);
        reads.Visit(node);
        if (reads.ByHand) return Side.ByHand;
        if (!reads.Entity) return Side.Value;

        for (var current = node; ; )
        {
            current = Unconverted(current);
            if (ReferenceEquals(current, entity)) return Side.Property;

            // (x as Stay)!.GuestId: a property of a derived type that shares the table, which
            // the kernel takes as a step of the path (#85), as it takes (Stay)x.
            if (current is UnaryExpression { NodeType: ExpressionType.TypeAs, Operand: var cast } && ReferenceEquals(cast, entity)) return Side.Property;
            if (current is not MemberExpression { Expression: { } target } member || SqlServerSpelling.Instance.Members.ContainsKey(member.Member)
                || (Nullable.GetUnderlyingType(target.Type) is not null && member.Member.Name != nameof(Nullable<int>.Value)))
                return Side.Computed;

            current = target;
        }
    }

    private static Expression Unconverted(Expression node)
    {
        while (node is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } conversion) node = conversion.Operand;
        return node;
    }

    private static bool IsByHand(Expression node)
        => node is MethodCallExpression { Method: { Name: nameof(Sql.Raw), DeclaringType: var type } } && type == typeof(Sql);

    private sealed class Reads(ParameterExpression entity) : ExpressionVisitor
    {
        public bool Entity { get; private set; }

        public bool ByHand { get; private set; }

        protected override Expression VisitParameter(ParameterExpression node)
        {
            Entity |= ReferenceEquals(node, entity);
            return node;
        }

        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            ByHand |= IsByHand(node);
            return base.VisitMethodCall(node);
        }
    }

    // ── What is written into the statement ──

    /// <summary>
    /// The condition without a statement terminator at its end, which only SQL written by hand
    /// has. The server took one inside <c>EXEC</c>, so snapshots hold such conditions, and the
    /// kernel takes no statement that brings its own (issue 156): left on, neither the index nor
    /// the way back to it could be scaffolded (issue 511).
    /// </summary>
    /// <remarks>
    /// <para>
    /// As the kernel looks for one, with the blanks and the line breaks behind it passed over,
    /// and as often as there is one: the server reads <c>;;</c> as two ends of one statement.
    /// What stands before it stays as written, a line break that ends a comment too: without
    /// that one the comment would take in the options behind the condition. A terminator anywhere
    /// else is the consumer's own, and a condition without one at its end is handed back as it is.
    /// </para>
    /// <para>
    /// The declaration keeps what was written. A condition that is nothing but terminators is
    /// handed back as well, for the kernel to refuse: without its text the index would be one
    /// over every row, in a migration that applies.
    /// </para>
    /// </remarks>
    /// <param name="filter">The condition as it is stored: segments.</param>
    /// <param name="terminator">The provider's statement terminator.</param>
    public static SqlTemplate WithoutTerminator(SqlTemplate filter, string terminator)
    {
        List<SqlSegment> segments = [.. filter.Segments];
        var found = false;

        while (segments.Count > 0)
        {
            var text = segments[^1] switch
            {
                SqlSegment.Raw raw      => raw.Sql,
                SqlSegment.Text written => written.Sql,
                _                       => null,
            };
            if (text is null) break;

            var kept = text;
            while (kept.TrimEnd() is var trimmed && trimmed.EndsWith(terminator, StringComparison.Ordinal))
            {
                kept = trimmed[..^terminator.Length];
                found = true;
            }

            // Nothing left of this segment: the one before it is the end now.
            if (string.IsNullOrWhiteSpace(kept))
            {
                segments.RemoveAt(segments.Count - 1);
                continue;
            }

            segments[^1] = segments[^1] is SqlSegment.Raw ? new SqlSegment.Raw(kept) : new SqlSegment.Text(kept);
            break;
        }

        return found && segments.Count > 0 ? SqlTemplate.Of(segments) : filter;
    }

    // ── At the diff, of the context's own model ──

    /// <summary>
    /// Why SQL Server takes no filter of the condition of a declared index, as the context's own
    /// model makes SQL of it, or null where it takes one: the form of the condition as it is
    /// stored, and then whether a column it reads is computed or of a type no filter reads, which
    /// the relational model says.
    /// </summary>
    /// <remarks>
    /// Asked by the contributor's <c>Check</c>, of the context's own model alone, wherever it
    /// stands in a diff (#411). A member of a JSON document is not looked for here: the dialect
    /// refuses one wherever an index reads it, before anything is checked.
    /// </remarks>
    /// <param name="index">The declaration, whose condition is bound in the context's own model.</param>
    /// <param name="descriptor">The index as it was resolved in <paramref name="table" />: the columns its condition reads.</param>
    /// <param name="table">The table the index landed on, with its columns as EF Core maps them.</param>
    public static string? WhyNotTaken(SqlServerIndex.Nonclustered index, SqlServerIndexDescriptor descriptor, ITable table)
    {
        if (index.Where is not { Template: { IsBound: true } filter }) return null;
        if (RequireTaken(filter) is { } reason) return reason;

        List<string> read = [.. descriptor.Where.Dependencies.OfType<Dependency.Column>().Select(column => column.Name.Name).Distinct(StringComparer.Ordinal)];
        foreach (var name in read)
        {
            if (table.FindColumn(name) is not { } column) continue;
            if (column.ComputedColumnSql is not null) return SqlServerStrings.FilterReadsAComputedColumn(name);

            // The model does not create the table, so the column may be of another type (#405).
            if (!table.IsExcludedFromMigrations && ClrTypes.Contains(column.StoreType.Trim())) return SqlServerStrings.FilterReadsAClrType(name, column.StoreType);
        }

        if (table.IsExcludedFromMigrations) return null;

        // The paths in the order the condition names them, which is the order the resolver recorded
        // their columns in. Two paths to one column are not told apart, and nothing is said then.
        var tokens = Tokens(filter);
        List<string> paths = [.. tokens.Where(token => token.Kind is TokenKind.Column).Select(token => token.Text).Distinct(StringComparer.Ordinal)];
        if (paths.Count != read.Count) return null;

        foreach (var (path, name) in paths.Zip(read))
        {
            if (table.FindColumn(name) is { } column && WithoutEquality.Contains(column.StoreType.Trim()) && Compares(tokens, path))
                return SqlServerStrings.FilterComparesAType(name, column.StoreType);
        }

        return null;
    }

    // The types whose columns the server reads in no filter (Msg 10619), and those it has no
    // comparison with a value for (Msg 402): asked type by type on SQL Server 2022 (#559,
    // TakenGridLiveTests). An alias type and a name in brackets are the server's to judge.
    private static readonly FrozenSet<string> ClrTypes = FrozenSet.Create(StringComparer.OrdinalIgnoreCase, "hierarchyid", "geography", "geometry");
    private static readonly FrozenSet<string> WithoutEquality = FrozenSet.Create(StringComparer.OrdinalIgnoreCase, "text", "ntext", "national text", "image", "xml");

    // A column and then a sign of comparison, with the parentheses of the operand between them. SQL
    // written by hand is a token of its own and is not read.
    private static bool Compares(List<Token> tokens, string path)
    {
        for (var at = 0; at < tokens.Count; at++)
        {
            if (tokens[at] is not { Kind: TokenKind.Column } token || token.Text != path) continue;

            var next = at + 1;
            while (next < tokens.Count && tokens[next] is { Kind: TokenKind.Sign, Text: ")" }) next++;
            if (next < tokens.Count && tokens[next] is { Kind: TokenKind.Sign, Text: "=" or "<>" or "<" or "<=" or ">" or ">=" }) return true;
        }

        return false;
    }

    /// <summary>
    /// Why the server takes no filter of this condition, or null where it takes one. A condition
    /// that is SQL written by hand and nothing else is not read.
    /// </summary>
    /// <param name="filter">The condition as it is stored: segments.</param>
    public static string? RequireTaken(SqlTemplate filter)
    {
        var tokens = Tokens(filter);
        if (tokens.TrueForAll(token => token.Kind is TokenKind.Column or TokenKind.ByHand)) return null;

        var reader = new Reader(tokens);
        return reader.Conjunction() ?? (reader.AtEnd ? null : reader.Unexpected());
    }

    private enum TokenKind
    {
        Column,
        ByHand,
        Literal,
        Word,
        Sign,
    }

    private readonly record struct Token(TokenKind Kind, string Text);

    // A column and SQL written by hand are each one token, whatever they hold. The text between
    // them is the kernel's, the spelling's and the mapping's: words, signs, numbers and quoted
    // literals, in which nothing is looked for.
    private static List<Token> Tokens(SqlTemplate filter)
    {
        List<Token> tokens = [];
        foreach (var segment in filter.Segments)
        {
            switch (segment)
            {
                case SqlSegment.Column column:
                    tokens.Add(new Token(TokenKind.Column, column.Path));
                    break;
                case SqlSegment.Raw raw:
                    tokens.Add(new Token(TokenKind.ByHand, raw.Sql));
                    break;
                case SqlSegment.Text text:
                    Tokens(text.Sql, tokens);
                    break;
            }
        }

        return tokens;
    }

    private static void Tokens(string sql, List<Token> tokens)
    {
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
                while (i <= sql.Length)
                {
                    var end = sql.IndexOf('\'', i);
                    if (end < 0)
                    {
                        i = sql.Length;
                        break;
                    }

                    i = end + 1;
                    if (i < sql.Length && sql[i] == '\'') i++;
                    else break;
                }

                tokens.Add(new Token(TokenKind.Literal, sql[start..i]));
            }
            else if (char.IsAsciiDigit(c))
            {
                var start = i;
                while (i < sql.Length && (char.IsAsciiLetterOrDigit(sql[i]) || sql[i] == '.' || (sql[i] is '+' or '-' && sql[i - 1] is 'E' or 'e'))) i++;
                tokens.Add(new Token(TokenKind.Literal, sql[start..i]));
            }
            else if (char.IsLetter(c) || c == '_')
            {
                var start = i;
                while (i < sql.Length && (char.IsLetterOrDigit(sql[i]) || sql[i] == '_')) i++;
                tokens.Add(new Token(TokenKind.Word, sql[start..i].ToUpperInvariant()));
            }
            else if (i + 1 < sql.Length && sql.AsSpan(i, 2) is "<>" or "<=" or ">=")
            {
                tokens.Add(new Token(TokenKind.Sign, sql.Substring(i, 2)));
                i += 2;
            }
            else
            {
                tokens.Add(new Token(TokenKind.Sign, c.ToString()));
                i++;
            }
        }
    }

    // conjunction := term (AND term)*
    // term        := '(' by hand ')' [rest] | '(' conjunction ')' | operand rest
    // operand     := column | '(' operand ')'
    // rest        := IS [NOT] NULL | (= <> < <= > >=) constant
    // constant    := [-] literal | CAST '(' [-] literal AS type ')'
    // type        := word ['(' number [',' number] ')']
    //
    // Each method answers null where it read its part, and the reason where it could not.
    private sealed class Reader(List<Token> tokens)
    {
        private int _at;

        public bool AtEnd => _at >= tokens.Count;

        private Token? Peek => AtEnd ? null : tokens[_at];

        private bool Is(TokenKind kind, string? text = null, int ahead = 0)
            => _at + ahead < tokens.Count && tokens[_at + ahead] is var token && token.Kind == kind && (text is null || token.Text == text);

        private bool Take(TokenKind kind, string? text = null)
        {
            if (!Is(kind, text)) return false;
            _at++;
            return true;
        }

        public string Unexpected() => Peek switch
        {
            null                                 => SqlServerStrings.FilterEndsEarly,
            { Kind: TokenKind.Word, Text: "OR" } => SqlServerStrings.FilterHasAnOr,
            { Kind: TokenKind.Word, Text: "NOT" } => SqlServerStrings.FilterHasANot,
            { Kind: TokenKind.Word, Text: "CASE" } => SqlServerStrings.FilterHasACase,
            { Kind: TokenKind.Word, Text: "CAST" } => SqlServerStrings.FilterCastsAColumn,
            { Kind: TokenKind.Column } column    => SqlServerStrings.FilterHasAColumnThere(column.Text),
            { Kind: TokenKind.ByHand }           => SqlServerStrings.FilterHasSqlByHandThere,
            { Kind: TokenKind.Literal } literal  => SqlServerStrings.FilterHasAValueFirst(literal.Text),
            var token                            => SqlServerStrings.FilterHasSomethingElse(token.Value.Text),
        };

        public string? Conjunction()
        {
            do
            {
                if (Term() is { } reason) return reason;
            }
            while (Take(TokenKind.Word, "AND"));

            return null;
        }

        private string? Term()
        {
            if (Is(TokenKind.Sign, "(") && !OpensAnOperand())
            {
                _at++;
                if (ByHand())
                {
                    if (!Take(TokenKind.Sign, ")")) return Unexpected();
                    return StartsARest() ? Rest() : null;
                }

                if (Conjunction() is { } reason) return reason;
                return Take(TokenKind.Sign, ")") ? null : Unexpected();
            }

            return Operand() ?? Rest();
        }

        // SQL written by hand with the columns it names by a path: one group, read by nobody.
        private bool ByHand()
        {
            var start = _at;
            var found = false;
            while (Is(TokenKind.Column) || Is(TokenKind.ByHand))
            {
                found |= Is(TokenKind.ByHand);
                _at++;
            }

            if (found) return true;
            _at = start;
            return false;
        }

        // ( … ( column ) … ) with nothing else inside.
        private bool OpensAnOperand()
        {
            var depth = 0;
            while (Is(TokenKind.Sign, "(", depth)) depth++;
            if (!Is(TokenKind.Column, ahead: depth)) return false;

            for (var i = 1; i <= depth; i++)
                if (!Is(TokenKind.Sign, ")", depth + i)) return false;

            return true;
        }

        private string? Operand()
        {
            if (Take(TokenKind.Sign, "("))
            {
                if (Operand() is { } reason) return reason;
                return Take(TokenKind.Sign, ")") ? null : Unexpected();
            }

            return Take(TokenKind.Column) ? null : Unexpected();
        }

        private bool StartsARest()
            => Is(TokenKind.Word, "IS") || (Peek is { Kind: TokenKind.Sign, Text: "=" or "<>" or "<" or "<=" or ">" or ">=" });

        private string? Rest()
        {
            if (Take(TokenKind.Word, "IS"))
            {
                Take(TokenKind.Word, "NOT");
                return Take(TokenKind.Word, "NULL") ? null : Unexpected();
            }

            if (!StartsARest()) return Unexpected();
            _at++;
            return Constant();
        }

        private string? Constant()
        {
            if (!Take(TokenKind.Word, "CAST")) return Literal();

            if (!Take(TokenKind.Sign, "(")) return Unexpected();
            if (Literal() is { } reason) return reason;
            if (!Take(TokenKind.Word, "AS") || !Take(TokenKind.Word)) return Unexpected();

            if (Take(TokenKind.Sign, "("))
            {
                // A type with max is one the server compares no column with (Msg 10612).
                if (Is(TokenKind.Word, "MAX")) return SqlServerStrings.FilterHasAValueOfMax;
                if (!Take(TokenKind.Literal)) return Unexpected();
                if (Take(TokenKind.Sign, ",") && !Take(TokenKind.Literal)) return Unexpected();
                if (!Take(TokenKind.Sign, ")")) return Unexpected();
            }

            return Take(TokenKind.Sign, ")") ? null : Unexpected();
        }

        private string? Literal()
        {
            Take(TokenKind.Sign, "-");
            return Take(TokenKind.Literal) ? null : Unexpected();
        }
    }
}
