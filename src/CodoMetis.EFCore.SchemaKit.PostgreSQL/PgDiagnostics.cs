namespace CodoMetis.EFCore.SchemaKit.PostgreSQL;

// What a consumer reads when the PostgreSQL package refuses a model at the diff, beside the
// kernel's own findings in the same SchemaValidationException. Like the kernel's, these carry no
// experimental mark: they are caught and read, not implemented. Their ids are of the package's
// own range, SK4xxx (#44), and permanent once they ship, as are the names of their details.

/// <summary>
/// A declared object's statement has a line break inside something it quotes: a text such as
/// <c>'first line⏎second line'</c> in a condition or a key, or a name. EF Core's idempotent script
/// indents every line of a statement, the lines inside a quote too, and PostgreSQL keeps a quoted
/// text as it was sent, so that script would build another object than the plain script and
/// <c>Migrate()</c> do.
/// </summary>
/// <remarks>
/// Refused on every path, not in an idempotent script alone: one model has one answer. A line
/// break between two words of SQL written by hand changes nothing and is not refused, nor is one
/// that ends a comment. A snapshot that holds such an object is read as it is, so that a migration
/// can take it out.
/// </remarks>
/// <param name="Table">The table, as the database names it: <c>app.notes</c>, or <c>notes</c> in the default schema.</param>
/// <param name="Object">The declared object.</param>
/// <param name="Part">What of the object it is: its <c>condition</c>, a <c>key</c>, an <c>element</c>, its <c>name</c>.</param>
/// <param name="Quoted">The quoted text, with its quotes, each line break written as <c>\n</c> or <c>\r</c>.</param>
/// <param name="WayOut">What to write in the model instead.</param>
public sealed record LineBreakInQuotes(string Table, string Object, string Part, string Quoted, string WayOut)
    : SchemaDiagnostic(LineBreakInQuotes.DiagnosticId)
{
    /// <summary>The id of a line break inside something a statement quotes: <c>SK4001</c>.</summary>
    public const string DiagnosticId = "SK4001";

    /// <inheritdoc />
    public override string Message
        => $"{Id}: {Object} on the table '{Table}' has a line break inside a quote, in its {Part}: {Quoted}. An idempotent script indents "
           + $"every line of a statement, inside a quote too, and would build another object than your model declares. {WayOut}";

    /// <summary><c>table</c>, <c>object</c>, <c>part</c>, <c>quoted</c> and <c>wayOut</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["object"] = Object,
        ["part"] = Part,
        ["quoted"] = Quoted,
        ["wayOut"] = WayOut,
    };
}

/// <summary>
/// A key of a declared index, or an element of a declared exclusion constraint, is a column of a
/// type PostgreSQL does not take there: the access method has no operator class that is the type's
/// default (42704), the type's <c>=</c> is none an exclusion constraint can use (42809, 42883), or
/// the key states a collation and the type has none (42804).
/// </summary>
/// <remarks>
/// The type is the column's in the model. A type the package does not know (a domain, an enum, one
/// of an extension nobody asked about) is the server's to judge, and so is a type an extension
/// PostgreSQL brings has an operator class for, a key that names its class, an expression, and a
/// table that is excluded from migrations.
/// </remarks>
/// <param name="Table">The table, as the database names it: <c>app.notes</c>, or <c>notes</c> in the default schema.</param>
/// <param name="Object">The declared object.</param>
/// <param name="Property">The key or the element, as the path of its property.</param>
/// <param name="StoreType">The type of its column, as the model has it: <c>json</c>.</param>
/// <param name="Use">What the column is there: <c>a key of a gin index</c>, <c>an element compared by =</c>, <c>a key with the collation 'C'</c>.</param>
/// <param name="WayOut">What to change in the model so that the server takes the object.</param>
public sealed record ColumnTypeNotTaken(string Table, string Object, string Property, string StoreType, string Use, string WayOut)
    : SchemaDiagnostic(ColumnTypeNotTaken.DiagnosticId)
{
    /// <summary>The id of a key PostgreSQL does not take: <c>SK4006</c>.</summary>
    public const string DiagnosticId = "SK4006";

    /// <inheritdoc />
    public override string Message
        => $"{Id}: {Object} on the table '{Table}' has '{Property}' as {Use}, and PostgreSQL does not take a column of the type '{StoreType}' there. {WayOut}";

    /// <summary><c>table</c>, <c>object</c>, <c>property</c>, <c>storeType</c>, <c>use</c> and <c>wayOut</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["object"] = Object,
        ["property"] = Property,
        ["storeType"] = StoreType,
        ["use"] = Use,
        ["wayOut"] = WayOut,
    };
}

/// <summary>
/// A declared index or exclusion constraint reads a generated column that is not stored: as a key or
/// an element, as a column it carries, in an expression or in its condition. PostgreSQL has a virtual
/// column from 18 on, and no index over one (0A000).
/// </summary>
/// <param name="Table">The table, as the database names it.</param>
/// <param name="Object">The declared object.</param>
/// <param name="Property">The generated column, as the path of its property.</param>
/// <param name="WayOut">What to change in the model so that the server takes the object.</param>
public sealed record VirtualColumnNotTaken(string Table, string Object, string Property, string WayOut)
    : SchemaDiagnostic(VirtualColumnNotTaken.DiagnosticId)
{
    /// <summary>The id of an index or an exclusion constraint over a virtual column: <c>SK4007</c>.</summary>
    public const string DiagnosticId = "SK4007";

    /// <inheritdoc />
    public override string Message
        => $"{Id}: {Object} on the table '{Table}' reads '{Property}', a generated column that is not stored, and PostgreSQL has no index and no exclusion constraint over one (0A000). {WayOut}";

    /// <summary><c>table</c>, <c>object</c>, <c>property</c> and <c>wayOut</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["object"] = Object,
        ["property"] = Property,
        ["wayOut"] = WayOut,
    };
}
