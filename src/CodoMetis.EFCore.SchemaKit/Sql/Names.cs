using System.Diagnostics.CodeAnalysis;

namespace CodoMetis.EFCore.SchemaKit;

// The values a statement is built from. None has a public constructor that takes text and none
// converts from string: an identifier comes from the dialect, which checks it, and a fragment from
// the statement builder or the resolver. That is what makes "nothing reaches the DDL unquoted" a
// property of the types and not of a review.

/// <summary>
/// A name the dialect accepted: its length was checked when it was made, and it is delimited when it
/// is written. Made by <see cref="ISchemaDialect.Identifier" /> only.
/// </summary>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public sealed record Identifier
{
    // No part of what the name is: two identifiers of one name are equal, whatever was said of either.
    private readonly Operational<SchemaDiagnostic?> _finding;

    internal Identifier(string name, SchemaDiagnostic? finding = null)
    {
        Name = name;
        _finding = new Operational<SchemaDiagnostic?>(finding);
    }

    /// <summary>
    /// What the dialect has to say against the name, or null. A name with a finding is written
    /// like any other: the finding is of the context's own model, where an object is created by
    /// the name, and a snapshot that holds the name can be left (#545).
    /// </summary>
    public SchemaDiagnostic? Finding => _finding.Value;

    /// <summary>The name as declared, not delimited.</summary>
    public string Name { get; }

    /// <summary>The bare name, for messages. Statements take the value itself, never this text.</summary>
    public override string ToString() => Name;
}

/// <summary>
/// A table, with its schema. <see cref="Schema" /> is null for the provider's default schema.
/// </summary>
/// <param name="Schema">The schema, or null for the default one.</param>
/// <param name="Name">The table's name.</param>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public sealed record TableRef(Identifier? Schema, Identifier Name)
{
    /// <summary>
    /// The qualified name of an object that lives in this table's schema, such as a PostgreSQL index.
    /// </summary>
    /// <remarks>
    /// An unqualified <c>DROP INDEX "ix"</c> on PostgreSQL resolves through <c>search_path</c>: with an
    /// index of that name in two schemas it removes whichever comes first, not the one meant. Whether
    /// a kind of object takes a qualified name is the database's rule (a constraint and a trigger are
    /// named within their table and take none), so it is the contributor that calls this.
    /// </remarks>
    public QualifiedName Qualify(Identifier name) => new(Schema, name);

    /// <inheritdoc />
    public override string ToString() => Schema is null ? Name.Name : $"{Schema.Name}.{Name.Name}";
}

/// <summary>The name of an object that is named within a schema, with that schema.</summary>
/// <param name="Schema">The schema, or null for the default one.</param>
/// <param name="Name">The object's name.</param>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public sealed record QualifiedName(Identifier? Schema, Identifier Name)
{
    /// <inheritdoc />
    public override string ToString() => Schema is null ? Name.Name : $"{Schema.Name}.{Name.Name}";
}

/// <summary>
/// A name the database defines, not the model: an operator class, a collation, a filegroup, a
/// function. It says how it is written, and the dialect that made it decided that: delimited as
/// the provider delimits an identifier (<c>"C"</c>, <c>[PRIMARY]</c>), or bare, as it is
/// (<c>Latin1_General_100_CI_AS</c>). Made by <see cref="ISchemaDialect.Name" /> and
/// <see cref="ISchemaDialect.Collation" /> only.
/// </summary>
/// <remarks>
/// Which of the two a name is cannot be changed once it is made, and nothing but a dialect
/// makes one: a bare name is held to letters, digits and underscores where it is made
/// (<see cref="SchemaDialect.BareName" />), so that it carries nothing else into a statement.
/// </remarks>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public sealed record SqlName
{
    private readonly Operational<SchemaDiagnostic?> _finding;

    internal SqlName(string name, bool isBare, SchemaDiagnostic? finding = null)
    {
        Name = name;
        IsBare = isBare;
        _finding = new Operational<SchemaDiagnostic?>(finding);
    }

    /// <summary>What the dialect has to say against the name, or null, as for an <see cref="Identifier" />.</summary>
    public SchemaDiagnostic? Finding => _finding.Value;

    /// <summary>The name as given, not delimited.</summary>
    public string Name { get; }

    /// <summary>
    /// Whether the name is written as it is, with no delimiters. False for a name that is written
    /// as the provider delimits an identifier.
    /// </summary>
    public bool IsBare { get; }

    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>
/// An operator, checked against the dialect's operator grammar when it was made: it cannot carry
/// anything but operator characters into a statement. Made by <see cref="ISchemaDialect.Operator" /> only.
/// </summary>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public sealed record SqlOperator
{
    internal SqlOperator(string token) => Token = token;

    /// <summary>The operator's characters.</summary>
    public string Token { get; }

    /// <inheritdoc />
    public override string ToString() => Token;
}

/// <summary>
/// A piece of SQL SchemaKit produced: a resolved column, a resolved expression or predicate, a
/// literal, or what a contributor composed through <see cref="SchemaSql.Fragment" />. There is no
/// public constructor and no conversion from <see cref="string" />.
/// </summary>
/// <remarks>
/// Fragments compare by their text alone, which is what makes a descriptor's equality its diff
/// identity. What a fragment reads and the token a default name takes from it follow from where the
/// text came from and are not compared.
/// </remarks>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public sealed record SqlFragment
{
    internal SqlFragment(string text) : this(text, ValueList<Dependency>.Empty, null)
    {
    }

    internal SqlFragment(string text, ValueList<Dependency> dependencies, string? nameToken, bool isColumn = false, int comment = -1, ValueList<SchemaDiagnostic>? findings = null, string? own = null)
    {
        Text = text;
        Comment = comment;
        Findings = findings ?? [];
        Own = own ?? text;
        Dependencies = dependencies;
        NameToken = nameToken;
        IsColumn = isColumn;
    }

    internal string Text { get; }

    /// <summary>
    /// Where the last <c>--</c> of SQL written by hand stands in the text, negative for none:
    /// whoever writes something behind the fragment ends the line first (<see cref="SqlText" />).
    /// It is not compared, and the text has nothing written into it for it.
    /// </summary>
    internal int Comment { get; }

    /// <summary>
    /// What the SQL reads: the column of each placeholder the resolver replaced, or the whole table
    /// for SQL it was given without one. A fragment composed of others reads what they read. A
    /// descriptor lists these among its <see cref="ISchemaDescriptor.Dependencies" />.
    /// </summary>
    public ValueList<Dependency> Dependencies { get; }

    /// <summary>
    /// The text without the SQL written by hand in it, a question mark in the place of each piece:
    /// what a contributor or a package wrote, which is what a statement is held to.
    /// </summary>
    internal string Own { get; }

    /// <summary>
    /// What was said against the SQL, by the dialect or by a contributor. A fragment composed of
    /// others carries what they carry, and a finding reaches the consumer when it is of the
    /// context's own model and the fragment is in a statement that creates an object.
    /// </summary>
    public ValueList<SchemaDiagnostic> Findings { get; }

    /// <summary>
    /// The same SQL with a finding against it. For what a declaration says that the database would
    /// refuse or read otherwise than it is meant, found while the declaration is resolved: thrown
    /// there, it would keep a project whose snapshot holds the declaration from the migration that
    /// takes it out, since the way back creates it.
    /// </summary>
    /// <remarks>
    /// The finding is said of each object whose statement writes the SQL. A kind that names the
    /// object and its table overrides <see cref="SchemaDiagnostic.SaidOf" />, which hands it both.
    /// </remarks>
    /// <param name="finding">The finding, a kind of the package's own.</param>
    public SqlFragment WithFinding(SchemaDiagnostic finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        return new SqlFragment(Text, Dependencies, NameToken, IsColumn, Comment, [.. Findings, finding], Own);
    }

    /// <summary>
    /// What a default name takes from this fragment, when it is not the SQL itself: a column's name
    /// without its delimiters. Kept apart from the text so that a change of rendering does not
    /// rename the object.
    /// </summary>
    internal string? NameToken { get; }

    /// <summary>
    /// Whether this is one column by itself, as <see cref="TableResolver.Column" /> answers a
    /// path that has one. False for everything else, a member of a JSON document among it, which
    /// the same method answers with an expression. A contributor asks this, and not what the
    /// declaration held, where the database tells a column from an expression: a key that is an
    /// expression in parentheses of its own, a column and nothing else in a list of columns.
    /// </summary>
    public bool IsColumn { get; }

    /// <summary>Whether both are the same SQL text.</summary>
    public bool Equals(SqlFragment? other) => other is not null && string.Equals(Text, other.Text, StringComparison.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Text);

    /// <summary>
    /// The same SQL, with every column it reads read in this way. For where a contributor puts a
    /// fragment: as the object's condition, or among its included columns.
    /// </summary>
    /// <param name="role">How the object reads the fragment's columns.</param>
    public SqlFragment As(ColumnRole role)
        => new(Text, [.. Dependencies.Select(dependency => dependency is Dependency.Column column ? column with { Role = role } : dependency).Distinct()], NameToken, IsColumn, Comment, Findings, Own);

    /// <summary>A fragment with no text, for an optional clause that is absent.</summary>
    public static SqlFragment Empty { get; } = new("");

    /// <summary>Whether this is the empty fragment.</summary>
    public bool IsEmpty => Text.Length == 0;

    /// <summary>The SQL text, for messages and tests.</summary>
    public override string ToString() => Text;
}

/// <summary>
/// Where a schema object lives, which decides what its name must be unique among and what it is
/// dropped with.
/// </summary>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public closed record SchemaScope
{
    /// <summary>An object of one table: an index, a constraint, a trigger, a policy.</summary>
    /// <param name="Ref">The table.</param>
    public sealed record Table(TableRef Ref) : SchemaScope;

    /// <summary>An object of a schema that belongs to no table: a domain, a function.</summary>
    /// <param name="Name">The schema, or null for the default one.</param>
    public sealed record Schema(Identifier? Name) : SchemaScope;

    /// <summary>An object of the database as a whole: an extension.</summary>
    public sealed record Database : SchemaScope;
}
