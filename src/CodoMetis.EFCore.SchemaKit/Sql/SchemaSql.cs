using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Migrations.Internal;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit;

/// <summary>
/// Builds the statements of one schema object. A statement is an interpolated string whose literal
/// parts are the contributor's own code and whose holes take only values that went through the
/// dialect: there is no hole for a <see cref="string" />, so a name or a path cannot reach the DDL
/// unquoted.
/// </summary>
/// <remarks>
/// EF Core's <c>FromSql($"…")</c> is the precedent. There a hole becomes a parameter; here it becomes
/// a delimited identifier or resolved SQL.
/// </remarks>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public sealed partial class SchemaSql
{
    private readonly List<SqlOperation> _operations = [];

    internal SchemaSql(ISchemaDialect dialect) => Dialect = dialect;

    /// <summary>The dialect the statements are written in.</summary>
    public ISchemaDialect Dialect { get; }

    /// <summary>The statements so far, as the operations a migration carries.</summary>
    internal IReadOnlyList<SqlOperation> Operations => _operations;

    /// <summary>
    /// What the statements written next are for, in words a person reads: the planner says it
    /// before it hands the builder to a contributor or to the dialect.
    /// </summary>
    internal string? Subject { get; set; }

    /// <summary>Adds another builder's statements, in their order: a contributor's answer the planner keeps.</summary>
    internal void Append(SchemaSql other)
    {
        _operations.AddRange(other._operations);
        _findings.AddRange(other._findings);
    }

    // What was said against the parts of the statements, in their order.
    private readonly List<SchemaDiagnostic> _findings = [];

    /// <summary>What a dialect or a contributor said against a part of a statement that was added here.</summary>
    internal IReadOnlyList<SchemaDiagnostic> Findings => _findings;

    /// <summary>
    /// Adds one statement. The provider's statement terminator is appended; do not write one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// EF Core runs a statement of this kind exactly as it is. One without a terminator is accepted
    /// by <c>dotnet ef database update</c>, a bundle and <c>Migrate()</c>, and breaks every generated
    /// script, which is why the terminator is not the contributor's to remember.
    /// </para>
    /// <para>
    /// The dialect has the last word: a text no way of applying may change is written so that
    /// every way carries it (<see cref="ISchemaDialect.Carried" />).
    /// </para>
    /// <para>
    /// A <c>DROP … IF EXISTS</c> is refused. A drop that cannot fail hides an object that is already
    /// gone, which means the database and the snapshot disagree, and that is the thing to hear about.
    /// </para>
    /// <para>
    /// A statement with the transaction suppressed says which object it is for, as an annotation
    /// on its operation, which <c>migrations add</c> writes into the migration. Not every way of
    /// applying a migration carries such a statement
    /// (<see cref="ISchemaDialect.WhyNotOutsideTransaction" />), and the one that does not is known
    /// only when the SQL is generated, where nothing but the operation is at hand.
    /// </para>
    /// </remarks>
    /// <param name="sql">The statement, as an interpolated string.</param>
    /// <param name="suppressTransaction">True for a statement that cannot run in a transaction, such as <c>CREATE INDEX CONCURRENTLY</c>.</param>
    public void Statement([InterpolatedStringHandlerArgument("")] ref SqlHandler sql, bool suppressTransaction = false)
    {
        var (written, comment) = sql.ToText();
        _findings.AddRange(sql.Findings());
        var text = Checked(written, sql.Own());

        // The end is trimmed, a line break behind a comment with it, so the comment is ended here
        // and not by the contributor: the terminator would stand in it, and in a script the next
        // statement would belong to this one (#530).
        var statement = SqlText.Closed(text, comment - (written.Length - written.TrimStart().Length)) + Dialect.StatementTerminator;
        var operation = new SqlOperation { Sql = Dialect.Carried(statement), SuppressTransaction = suppressTransaction };
        if (suppressTransaction && Subject is not null)
            StatementStamp.Stamp(operation, Subject);

        _operations.Add(operation);
    }

    /// <summary>Composes a piece of SQL from the same kinds of value a statement takes.</summary>
    public SqlFragment Fragment([InterpolatedStringHandlerArgument("")] ref SqlHandler sql)
    {
        var (text, comment) = sql.ToText();
        return new SqlFragment(text, sql.Dependencies(), nameToken: null, comment: comment, findings: sql.Findings(), own: sql.Own());
    }

    /// <summary>The fragments, separated by commas.</summary>
    public SqlFragment List(IEnumerable<SqlFragment> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var list = items.ToList();
        SqlText text = new();
        foreach (var (at, item) in list.Index())
        {
            if (at > 0) text.Append(", ");
            text.Append(item);
        }

        return new SqlFragment(text.ToString(), [.. list.SelectMany(i => i.Dependencies).Distinct()], nameToken: null, comment: text.Comment, findings: [.. list.SelectMany(i => i.Findings)], own: string.Join(", ", list.Select(i => i.Own)));
    }

    /// <summary>The identifiers, delimited and separated by commas.</summary>
    public SqlFragment List(IEnumerable<Identifier> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var list = items.ToList();
        return new SqlFragment(
            string.Join(", ", list.Select(Dialect.Delimit)), ValueList<Dependency>.Empty, nameToken: null,
            findings: [.. list.Select(item => item.Finding).OfType<SchemaDiagnostic>()]);
    }

    /// <summary>A string literal, escaped by the provider. For messages and values, never for names.</summary>
    public SqlFragment Literal(string value) => Dialect.Literal(value);

    /// <summary>
    /// A statement as one string constant, for a database that runs a statement it is handed as
    /// a string: on SQL Server <c>EXEC(N'…')</c>, the way a statement that has to begin its batch,
    /// such as <c>CREATE TRIGGER</c>, stands anywhere in a migration (issue 156). The dialect
    /// writes it (<see cref="ISchemaDialect.StatementConstant" />), so a quote in a name or in a
    /// literal of the statement is escaped and its line breaks stay inside the constant.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The statement is held to what <see cref="Statement" /> holds one to: no text, a
    /// terminator of its own and a <c>DROP … IF EXISTS</c> are refused. Inside a constant the
    /// statement that carries it could not see them.
    /// </para>
    /// <para>
    /// The constant reads what the statement reads: it is a fragment, and goes into a statement
    /// through a hole like any other. Which statements have to be written this way is a
    /// provider's own rule, and the kernel has none.
    /// </para>
    /// <para>
    /// Not <see cref="Literal" />, which writes a value as the provider's queries write one: for
    /// a text with a line break SQL Server's is a <c>CONCAT</c>, which <c>EXEC</c> refuses
    /// (Msg 102).
    /// </para>
    /// <para>
    /// The constant is one closed piece: a line comment the statement ends with ends with the
    /// constant, and takes in nothing that is written behind it.
    /// </para>
    /// </remarks>
    /// <param name="statement">The statement, composed by <see cref="Fragment" />, without a terminator.</param>
    public SqlFragment StatementConstant(SqlFragment statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        var text = Checked(statement.Text, statement.Own);
        return new SqlFragment(
            Dialect.StatementConstant(text), statement.Dependencies, nameToken: null,
            findings: Dialect.AgainstAConstant(text) is { } finding ? [.. statement.Findings, finding] : statement.Findings);
    }

    // What every statement is held to, whether it is added or handed to the dialect as a
    // constant: trimmed, not empty, no terminator of its own and no DROP … IF EXISTS.
    private string Checked(string statement, string own)
    {
        var text = statement.Trim();
        if (text.Length == 0)
            throw new InvalidOperationException(SchemaKitStrings.EmptyStatement);
        if (text.EndsWith(Dialect.StatementTerminator, StringComparison.Ordinal))
            throw new InvalidOperationException(SchemaKitStrings.StatementHasTerminator(text, Dialect.StatementTerminator));
        // Asked of what the contributor wrote and of nothing it was handed: SQL written by hand may
        // hold the words in a comment, and refused for it, neither the object nor the way back to it
        // could be scaffolded (#545). And without what the statement quotes: a value or a name that
        // holds them is no drop.
        if (DropIfExists().IsMatch(Quoted().Replace(own, "''")))
            throw new InvalidOperationException(SchemaKitStrings.DropIfExists(text));

        return text;
    }

    [GeneratedRegex(@"\bDROP\b[^;]*\bIF\s+EXISTS\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DropIfExists();

    // A string literal with its doubled quotes, and a name delimited by double quotes, brackets or backticks.
    [GeneratedRegex("""'(?:[^']|'')*'|"(?:[^"]|"")*"|\[(?:[^\]]|\]\])*\]|`(?:[^`]|``)*`""", RegexOptions.CultureInvariant)]
    private static partial Regex Quoted();
}

/// <summary>
/// The interpolated-string handler behind <see cref="SchemaSql" />: one <c>AppendFormatted</c> per
/// kind of value that is safe to write, and none for <see cref="string" />.
/// </summary>
/// <remarks>
/// <para>
/// A hole with a <see cref="string" />, an <see cref="object" />, a format or an alignment does not
/// compile. That absence is the feature; adding an overload "for convenience" removes it.
/// </para>
/// <para>
/// A fragment that ends with a line comment of SQL written by hand is followed by a line break,
/// whatever the next part is, so nothing a contributor writes behind it is lost in the comment
/// (issue 546). A contributor writes none itself.
/// </para>
/// <para>
/// The guarantee is the holes'. The handler is public because the compiler builds it in the
/// contributor's assembly, so nothing stops a contributor from building one by hand and calling
/// <see cref="AppendLiteral" /> itself. Its parameter is <see cref="ConstantExpectedAttribute" />:
/// a value that is not a constant is <c>CA1857</c>, a warning in a contributor's build by default.
/// </para>
/// </remarks>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
[InterpolatedStringHandler]
public ref struct SqlHandler
{
    private readonly SqlText _text;
    private readonly ISchemaDialect _dialect;
    private readonly List<Dependency> _dependencies;
    private readonly List<SchemaDiagnostic> _findings;

    // The same without SQL written by hand: SqlFragment.Own of what is composed.
    private readonly StringBuilder _own;

    /// <summary>Called by the compiler.</summary>
    public SqlHandler(int literalLength, int formattedCount, SchemaSql sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        _dialect = sql.Dialect;
        _text = new SqlText(literalLength + formattedCount * 16);
        _dependencies = [];
        _findings = [];
        _own = new StringBuilder(literalLength + formattedCount * 16);
    }

    /// <summary>The contributor's own text: the literal parts of the interpolated string, which the compiler passes.</summary>
    /// <remarks>
    /// A constant, as the compiler passes it. Called by hand with a string built at run time, the
    /// text reaches the DDL as it is, which is what <c>CA1857</c> reports (#109).
    /// </remarks>
    public readonly void AppendLiteral([ConstantExpected] string literal)
    {
        _text.Append(literal);
        _own.Append(literal);
    }

    /// <summary>A name, delimited.</summary>
    public readonly void AppendFormatted(Identifier identifier)
    {
        ArgumentNullException.ThrowIfNull(identifier);
        Said(identifier.Finding);
        Hole(_dialect.Delimit(identifier));
    }

    /// <summary>A table, with its schema when it has one.</summary>
    public readonly void AppendFormatted(TableRef table)
    {
        ArgumentNullException.ThrowIfNull(table);
        Qualified(table.Schema, table.Name);
    }

    /// <summary>A schema-scoped object's name, with its schema when it has one.</summary>
    public readonly void AppendFormatted(QualifiedName name)
    {
        ArgumentNullException.ThrowIfNull(name);
        Qualified(name.Schema, name.Name);
    }

    /// <summary>A name the database defines: bare when it can be, delimited otherwise.</summary>
    public readonly void AppendFormatted(SqlName name)
    {
        ArgumentNullException.ThrowIfNull(name);
        Said(name.Finding);
        Hole(_dialect.Delimit(name));
    }

    /// <summary>An operator.</summary>
    public readonly void AppendFormatted(SqlOperator op)
    {
        ArgumentNullException.ThrowIfNull(op);
        Hole(op.Token);
    }

    /// <summary>SQL that SchemaKit produced.</summary>
    public readonly void AppendFormatted(SqlFragment fragment)
    {
        ArgumentNullException.ThrowIfNull(fragment);
        _text.Append(fragment);
        _own.Append(fragment.Own);

        // What the parts read, the whole reads: a dependency lost in composition is an operation of
        // EF Core's that can break the object unnoticed.
        foreach (var dependency in fragment.Dependencies)
        {
            if (!_dependencies.Contains(dependency)) _dependencies.Add(dependency);
        }

        foreach (var finding in fragment.Findings) Said(finding);
    }

    /// <summary>A whole number, in the invariant culture.</summary>
    public readonly void AppendFormatted(int value) => Hole(value.ToString(CultureInfo.InvariantCulture));

    /// <inheritdoc cref="AppendFormatted(int)" />
    public readonly void AppendFormatted(long value) => Hole(value.ToString(CultureInfo.InvariantCulture));

    internal readonly ValueList<Dependency> Dependencies() => [.. _dependencies];

    // A value and no words of the contributor's, whatever it is called.
    private readonly void Hole(string written)
    {
        _text.Append(written);
        _own.Append('?');
    }

    internal readonly string Own() => _own.ToString();

    internal readonly ValueList<SchemaDiagnostic> Findings() => [.. _findings];

    private readonly void Said(SchemaDiagnostic? finding)
    {
        if (finding is not null && !_findings.Contains(finding)) _findings.Add(finding);
    }

    internal readonly (string Text, int Comment) ToText() => (_text.ToString(), _text.Comment);

    private readonly void Qualified(Identifier? schema, Identifier name)
    {
        Said(schema?.Finding);
        Said(name.Finding);
        Hole(schema is null ? _dialect.Delimit(name) : $"{_dialect.Delimit(schema)}.{_dialect.Delimit(name)}");
    }
}
