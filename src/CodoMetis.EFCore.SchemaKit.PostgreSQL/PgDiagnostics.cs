using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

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
/// A key or a condition of an index or of an exclusion constraint reads a member of a JSON document
/// that is a date, a time, an interval or money. A query reads it as a cast of the document's text,
/// which depends on the session's settings, and PostgreSQL takes such a cast in neither (42P17).
/// </summary>
/// <param name="Object">The index or the constraint.</param>
/// <param name="Path">The member's path.</param>
/// <param name="StoreType">The type the member is cast to.</param>
public sealed record JsonMemberNotImmutable(string Object, string Path, string StoreType)
    : SchemaDiagnostic(JsonMemberNotImmutable.DiagnosticId)
{
    /// <summary>The id of such a member: <c>SK4002</c>.</summary>
    public const string DiagnosticId = "SK4002";

    /// <inheritdoc />
    public override string Message => $"{Id}: {PgStrings.JsonMemberCastNotImmutable(Object, Path, StoreType)}";

    /// <summary><c>object</c>, <c>path</c> and <c>storeType</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["object"] = Object,
        ["path"] = Path,
        ["storeType"] = StoreType,
    };
}

/// <summary>
/// A member of a JSON document has a name PostgreSQL reads as NULL in the path the queries write,
/// <c>null</c> in any case, or no name at all: what reads the member reads NULL in every row.
/// </summary>
/// <param name="Path">The member's path in the document.</param>
/// <param name="Name">The name in it that is read so.</param>
public sealed record JsonMemberReadAsNull(string Path, string Name)
    : SchemaDiagnostic(JsonMemberReadAsNull.DiagnosticId)
{
    /// <summary>The id of such a name: <c>SK4003</c>.</summary>
    public const string DiagnosticId = "SK4003";

    /// <inheritdoc />
    public override string Message => $"{Id}: {PgStrings.JsonPathNameReadAsNull(Path, Name)}";

    /// <summary><c>path</c> and <c>name</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["path"] = Path,
        ["name"] = Name,
    };
}

/// <summary>A key of an index names one of PostgreSQL's own operator classes, and its column has a type the class is not for.</summary>
/// <param name="Object">The index.</param>
/// <param name="OperatorClass">The class, with its schema where the declaration names it.</param>
/// <param name="Method">The access method.</param>
/// <param name="Path">The key's property path.</param>
/// <param name="StoreType">The column's type.</param>
public sealed record OperatorClassNotTaken(string Object, string OperatorClass, string Method, string Path, string StoreType)
    : SchemaDiagnostic(OperatorClassNotTaken.DiagnosticId)
{
    /// <summary>The id of such a class: <c>SK4004</c>.</summary>
    public const string DiagnosticId = "SK4004";

    /// <inheritdoc />
    public override string Message => $"{Id}: {PgStrings.OperatorClassNotForType(Object, OperatorClass, Method, Path, StoreType)}";

    /// <summary><c>object</c>, <c>operatorClass</c>, <c>method</c>, <c>path</c> and <c>storeType</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["object"] = Object,
        ["operatorClass"] = OperatorClass,
        ["method"] = Method,
        ["path"] = Path,
        ["storeType"] = StoreType,
    };
}

/// <summary>An index includes a member of a JSON document, which is no column: PostgreSQL carries columns and no expression.</summary>
/// <param name="Object">The index.</param>
/// <param name="Path">The member's path.</param>
public sealed record IncludedMember(string Object, string Path)
    : SchemaDiagnostic(IncludedMember.DiagnosticId)
{
    /// <summary>The id of such a member: <c>SK4005</c>.</summary>
    public const string DiagnosticId = "SK4005";

    /// <inheritdoc />
    public override string Message => $"{Id}: {PgStrings.IncludeNeedsAColumn(Object, Path)}";

    /// <summary><c>object</c> and <c>path</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["object"] = Object,
        ["path"] = Path,
    };
}
