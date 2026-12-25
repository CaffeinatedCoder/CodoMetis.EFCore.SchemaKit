using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL;

// What a consumer reads when the PostgreSQL package refuses a model at the diff, beside the
// kernel's own findings in the same SchemaValidationException. Like the kernel's, these carry no
// experimental mark: they are caught and read, not implemented. Their ids are of the package's
// own range, SK4xxx (#44), and permanent once they ship, as are the names of their details.

/// <summary>
/// A declared object's SQL, written by hand, has a line break inside a quote that SchemaKit cannot
/// write any other way. EF Core's idempotent script indents every line of a statement, the lines
/// inside a quote too, and PostgreSQL keeps a quoted text as it was sent, so that script would
/// build another object than the plain script and <c>Migrate()</c> do. The same finding is made for
/// U+0085, U+2028 and U+2029 in such a quote, at which C# ends a line: the migration would not compile.
/// </summary>
/// <remarks>
/// <para>
/// Most such texts are no finding: <c>x =&gt; x.Note == "first line\nsecond line"</c>, a literal
/// written by hand and a name are written on one line, which is the same object to PostgreSQL.
/// What is left is a literal behind <c>N</c>, <c>B</c> or <c>X</c>, one with <c>UESCAPE</c>, and
/// a quote that is never closed.
/// </para>
/// <para>
/// Refused on every path, not in an idempotent script alone: one model has one answer. A line
/// break between two words of SQL written by hand changes nothing and is not refused, nor is one
/// that ends a comment. A snapshot that holds such an object is read as it is, so that a migration
/// can take it out.
/// </para>
/// </remarks>
/// <param name="Table">The table, as the database names it: <c>app.notes</c>, or <c>notes</c> where the model states no schema.</param>
/// <param name="Object">The declared object.</param>
/// <param name="Part">What of the object it is: its <c>condition</c>, a <c>key</c>, an <c>element</c>.</param>
/// <param name="Quoted">The quoted text, with its quotes, each line break written as <c>\n</c> or <c>\r</c>, and one of the three characters as <c>\u2028</c>.</param>
/// <param name="WayOut">What to write in the model instead.</param>
public sealed record LineBreakInQuotes(string Table, string Object, string Part, string Quoted, string WayOut)
    : SchemaDiagnostic(LineBreakInQuotes.DiagnosticId)
{
    /// <summary>The id of a line break inside something a statement quotes: <c>SK4001</c>.</summary>
    public const string DiagnosticId = "SK4001";

    /// <summary>Whether it is a line break, or only one of the three characters no migration's code carries.</summary>
    internal bool IsLineBreak { get; init; } = true;

    /// <inheritdoc />
    public override string Message
        => $"{Id}: {Object} on the table '{Table}' has "
           + (IsLineBreak
               ? $"a line break inside a quote that cannot be written on one line for you, in its {Part}: {Quoted}. "
                 + "An idempotent script indents every line of a statement, inside a quote too, and would build another object than your model declares. "
               : $"a character inside a quote that cannot be written as its code for you, in its {Part}: {Quoted}. "
                 + "EF Core writes U+0085, U+2028 and U+2029 into a migration as they are, and C# ends a line at each, so the migration would not compile. ")
           + WayOut;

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
/// that is a date, a time, an interval, money, a range or an enum of PostgreSQL's. A query
/// reads it as a cast of the document's text, which PostgreSQL does not count as immutable and takes
/// in neither (42P17).
/// </summary>
/// <param name="Table">The table, as the database names it: <c>app.notes</c>, or <c>notes</c> where the model states no schema.</param>
/// <param name="Object">The declared index or exclusion constraint.</param>
/// <param name="Property">The member, as the path of its property.</param>
/// <param name="StoreType">The type the member is cast to.</param>
/// <param name="WayOut">What to change in the model.</param>
public sealed record JsonMemberNotImmutable(string Table, string Object, string Property, string StoreType, string WayOut)
    : SchemaDiagnostic(JsonMemberNotImmutable.DiagnosticId)
{
    /// <summary>Of a member, where the declaration is resolved: how findings call the object is not known there.</summary>
    internal JsonMemberNotImmutable(string property, string storeType) : this("", "", property, storeType, PgStrings.WayOutOfAMemberThatIsCast(storeType))
    {
    }

    /// <summary>The id of such a member: <c>SK4002</c>.</summary>
    public const string DiagnosticId = "SK4002";

    /// <inheritdoc />
    public override string Message => $"{Id}: {PgStrings.JsonMemberCastNotImmutable(Object, Table, Property, StoreType)} {WayOut}";

    /// <inheritdoc />
    protected override SchemaDiagnostic SaidOf(string declaredObject, string table) => this with { Object = declaredObject, Table = table };

    /// <summary><c>table</c>, <c>object</c>, <c>property</c>, <c>storeType</c> and <c>wayOut</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["object"] = Object,
        ["property"] = Property,
        ["storeType"] = StoreType,
        ["wayOut"] = WayOut,
    };
}

/// <summary>
/// A member of a JSON document has a name PostgreSQL reads as NULL in the path the queries write,
/// <c>null</c> in any case, or no name at all: what reads the member reads NULL in every row.
/// </summary>
/// <param name="Table">The table, as the database names it.</param>
/// <param name="Object">The declared object that reads the member.</param>
/// <param name="Column">The column that holds the document, by its name in the database.</param>
/// <param name="Member">The member, by its JSON names in the document: <c>Inner.null</c>.</param>
/// <param name="Name">The name of those that is read so.</param>
/// <param name="WayOut">What to change in the model.</param>
public sealed record JsonMemberReadAsNull(string Table, string Object, string Column, string Member, string Name, string WayOut)
    : SchemaDiagnostic(JsonMemberReadAsNull.DiagnosticId)
{
    /// <summary>Of a member, where the dialect writes it: the object that reads it is not known there.</summary>
    internal JsonMemberReadAsNull(string column, string member, string name) : this("", "", column, member, name, PgStrings.WayOutOfANameReadAsNull)
    {
    }

    /// <summary>The id of such a name: <c>SK4003</c>.</summary>
    public const string DiagnosticId = "SK4003";

    /// <inheritdoc />
    public override string Message => $"{Id}: {PgStrings.JsonPathNameReadAsNull(Object, Table, Column, Member, Name)} {WayOut}";

    /// <inheritdoc />
    protected override SchemaDiagnostic SaidOf(string declaredObject, string table) => this with { Object = declaredObject, Table = table };

    /// <summary><c>table</c>, <c>object</c>, <c>column</c>, <c>member</c>, <c>name</c> and <c>wayOut</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["object"] = Object,
        ["column"] = Column,
        ["member"] = Member,
        ["name"] = Name,
        ["wayOut"] = WayOut,
    };
}

/// <summary>A key of an index names one of PostgreSQL's own operator classes, and its column has a type the class is not for.</summary>
/// <param name="Table">The table, as the database names it.</param>
/// <param name="Object">The declared index.</param>
/// <param name="Property">The key, as the path of its property.</param>
/// <param name="OperatorClass">The class, with its schema where the declaration names it.</param>
/// <param name="Method">The access method.</param>
/// <param name="StoreType">The column's type.</param>
/// <param name="WayOut">What to change in the model.</param>
public sealed record OperatorClassNotTaken(string Table, string Object, string Property, string OperatorClass, string Method, string StoreType, string WayOut)
    : SchemaDiagnostic(OperatorClassNotTaken.DiagnosticId)
{
    /// <summary>The id of such a class: <c>SK4004</c>.</summary>
    public const string DiagnosticId = "SK4004";

    /// <inheritdoc />
    public override string Message => $"{Id}: {PgStrings.OperatorClassNotForType(Object, Table, OperatorClass, Method, Property, StoreType)} {WayOut}";

    /// <summary>
    /// <c>table</c>, <c>object</c>, <c>property</c>, <c>operatorClass</c>, <c>method</c>, <c>storeType</c> and
    /// <c>wayOut</c>, as the properties of the same names.
    /// </summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["object"] = Object,
        ["property"] = Property,
        ["operatorClass"] = OperatorClass,
        ["method"] = Method,
        ["storeType"] = StoreType,
        ["wayOut"] = WayOut,
    };
}

/// <summary>An index includes a member of a JSON document, which is no column: PostgreSQL carries columns and no expression.</summary>
/// <param name="Table">The table, as the database names it.</param>
/// <param name="Object">The declared index.</param>
/// <param name="Property">The member, as the path of its property.</param>
/// <param name="WayOut">What to change in the model.</param>
public sealed record IncludedMember(string Table, string Object, string Property, string WayOut)
    : SchemaDiagnostic(IncludedMember.DiagnosticId)
{
    /// <summary>Of a member, where the index is resolved: how findings call the index is not known there.</summary>
    internal IncludedMember(string property) : this("", "", property, PgStrings.WayOutOfAnIncludedMember)
    {
    }

    /// <summary>The id of such a member: <c>SK4005</c>.</summary>
    public const string DiagnosticId = "SK4005";

    /// <inheritdoc />
    public override string Message => $"{Id}: {PgStrings.IncludeNeedsAColumn(Object, Table, Property)} {WayOut}";

    /// <inheritdoc />
    protected override SchemaDiagnostic SaidOf(string declaredObject, string table) => this with { Object = declaredObject, Table = table };

    /// <summary><c>table</c>, <c>object</c>, <c>property</c> and <c>wayOut</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["object"] = Object,
        ["property"] = Property,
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
/// <param name="Table">The table, as the database names it: <c>app.notes</c>, or <c>notes</c> where the model states no schema.</param>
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
