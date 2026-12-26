using CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

namespace CodoMetis.EFCore.SchemaKit.SqlServer;

// What a consumer reads when the SQL Server package refuses a model at the diff, beside the
// kernel's own findings in the same SchemaValidationException. Like the kernel's, these carry no
// experimental mark: they are caught and read, not implemented. Their ids are of the package's
// own range, SK3xxx (#44), and permanent once they ship, as are the names of their details.

/// <summary>
/// A clustered index declared on a table that has a clustered index already: SQL Server keeps one
/// for a table, and refuses a second (Msg 1902). What holds the table's clustered index is EF
/// Core's primary key, which is clustered unless the model says <c>HasKey(…).IsClustered(false)</c>,
/// a unique constraint or an index of EF Core's said to be clustered, or another declared one.
/// </summary>
/// <remarks>
/// Refused at the diff in every order a table can come to it in. The server refuses most of them
/// when the migration is applied; two it takes, a primary key that says nothing added beside the
/// declared index, or <c>IsClustered(false)</c> taken off it: the key is made nonclustered without
/// a word, and the model is one no path builds from nothing. On a table that is excluded from
/// migrations a primary key the model says nothing of is not judged: the model does not create it.
/// </remarks>
/// <param name="Table">The table, as the database names it: <c>dbo.Invoices</c>, or <c>Invoices</c> where the model states no schema.</param>
/// <param name="Object">The declared clustered index that is one too many.</param>
/// <param name="Holder">What is the table's clustered index already.</param>
/// <param name="WayOut">What to change in the model so that the table has one clustered index.</param>
public sealed record SecondClusteredIndex(string Table, string Object, string Holder, string WayOut)
    : SchemaDiagnostic(SecondClusteredIndex.DiagnosticId)
{
    /// <summary>The id of a second clustered index on a table: <c>SK3001</c>.</summary>
    public const string DiagnosticId = "SK3001";

    /// <inheritdoc />
    public override string Message
        => $"{Id}: {Object} is a clustered index of the table '{Table}', and {Holder} is its clustered index already. " +
           $"SQL Server keeps one clustered index for a table (Msg 1902). {WayOut}";

    /// <summary><c>table</c>, <c>object</c>, <c>holder</c> and <c>wayOut</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["object"] = Object,
        ["holder"] = Holder,
        ["wayOut"] = WayOut,
    };
}

/// <summary>
/// The condition of a declared nonclustered index, as the model makes SQL of it, is no filter SQL
/// Server takes: an <c>OR</c> a comparison that keeps its null rows was written with, a cast of
/// a column the compiler widened, a <c>NOT</c> or a <c>CASE</c> of a negation, a column that is
/// computed, or one of a type no filter reads. Which of them a lambda becomes is the model's to say, so this is a finding of the
/// model and not of the line the lambda is written on.
/// </summary>
/// <param name="Table">The table, as the database names it.</param>
/// <param name="Object">The declared index.</param>
/// <param name="Condition">The condition as the model stores it, with each column by its property's path in braces.</param>
/// <param name="Reason">Why SQL Server takes no filter of it.</param>
/// <param name="WayOut">What to write in the model instead.</param>
public sealed record FilterNotTaken(string Table, string Object, string Condition, string Reason, string WayOut)
    : SchemaDiagnostic(FilterNotTaken.DiagnosticId)
{
    /// <summary>The id of a condition SQL Server takes no filter of: <c>SK3002</c>.</summary>
    public const string DiagnosticId = "SK3002";

    /// <inheritdoc />
    public override string Message
        => $"{Id}: the condition of {Object} on the table '{Table}' is '{Condition}', and SQL Server takes no such filter: {Reason} {WayOut}";

    /// <summary><c>table</c>, <c>object</c>, <c>condition</c>, <c>reason</c> and <c>wayOut</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["object"] = Object,
        ["condition"] = Condition,
        ["reason"] = Reason,
        ["wayOut"] = WayOut,
    };
}

/// <summary>
/// A key of a declared index is a column of a type SQL Server takes for no key, of a clustered
/// index or a nonclustered one: a type with <c>max</c>, such as the <c>nvarchar(max)</c> a string
/// property without a length has, a <c>text</c>, <c>ntext</c> or <c>image</c> (Msg 1919), an
/// <c>xml</c> (Msg 1977), a <c>geography</c> or a <c>geometry</c> (Msg 1978). EF Core gives the
/// column of an index of its own a length; a declared index changes no column. And a key of a
/// clustered index is a column the model says is sparse, whatever its type (Msg 1919).
/// </summary>
/// <remarks>
/// The type is the column's in the model, which is what the migration creates it with. So it is
/// not asked of a column the model gives no type: a computed one, whose type is its expression's
/// to the server, and one of a table that is excluded from migrations. The server judges those,
/// and every type nobody measured.
/// </remarks>
/// <param name="Table">The table, as the database names it.</param>
/// <param name="Object">The declared index.</param>
/// <param name="Property">The key, as the path of its property: <c>Name</c>, or <c>Address.City</c>.</param>
/// <param name="StoreType">The type of the key's column, as the model has it: <c>nvarchar(max)</c>.</param>
/// <param name="Sparse">
/// Whether the model says the column is sparse, <c>IsSparse()</c>. No key of a clustered index is; a
/// key of a nonclustered one may be, and then the type is what is not taken.
/// </param>
/// <param name="WayOut">What to change in the model so that the server takes the index.</param>
public sealed record KeyNotTaken(string Table, string Object, string Property, string StoreType, bool Sparse, string WayOut)
    : SchemaDiagnostic(KeyNotTaken.DiagnosticId)
{
    /// <summary>The id of a key SQL Server does not take: <c>SK3003</c>.</summary>
    public const string DiagnosticId = "SK3003";

    /// <inheritdoc />
    public override string Message
        => $"{Id}: '{Property}' is a key of {Object} on the table '{Table}', and its column " +
           // A type that no index takes is the reason whatever else the column is. Where the type is
           // one a key has, that the column is sparse is the reason, and the type is not said to be.
           (Sparse && SqlServerKeyTypes.WayOut(StoreType) is null
               ? $"of the type '{StoreType}' is sparse, which the key of a clustered index cannot be on SQL Server."
               : $"{(Sparse ? "is sparse and " : "")}has the type '{StoreType}', which SQL Server does not take as the key of an index.") +
           $" {WayOut}";

    /// <summary>
    /// <c>table</c>, <c>object</c>, <c>property</c>, <c>storeType</c>, <c>sparse</c> and <c>wayOut</c>, as the
    /// properties of the same names; <c>sparse</c> is <c>true</c> or <c>false</c>.
    /// </summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["object"] = Object,
        ["property"] = Property,
        ["storeType"] = StoreType,
        ["sparse"] = Sparse ? "true" : "false",
        ["wayOut"] = WayOut,
    };
}

/// <summary>
/// An index reads a member of a JSON document, as a key, as a column it carries or in its filter: it
/// is made of columns, and a member is an expression over one.
/// </summary>
/// <param name="Table">The table, as the database names it.</param>
/// <param name="Object">The declared index.</param>
/// <param name="Column">The column that holds the document, by its name in the database.</param>
/// <param name="Member">The member, by its JSON names in the document: <c>Inner.City</c>.</param>
/// <param name="WayOut">What to change in the model.</param>
public sealed record MemberNotIndexed(string Table, string Object, string Column, string Member, string WayOut)
    : SchemaDiagnostic(MemberNotIndexed.DiagnosticId)
{
    /// <summary>Of a member, where the dialect writes it: the index that reads it is not known there.</summary>
    internal MemberNotIndexed(string column, string member) : this("", "", column, member, SqlServerStrings.WayOutOfAMember)
    {
    }

    /// <summary>The id of such a member: <c>SK3004</c>.</summary>
    public const string DiagnosticId = "SK3004";

    /// <inheritdoc />
    public override string Message => $"{Id}: {SqlServerStrings.NoIndexOnAMember(Object, Table, Column, Member)} {WayOut}";

    /// <inheritdoc />
    protected override SchemaDiagnostic SaidOf(string declaredObject, string table) => this with { Object = declaredObject, Table = table };

    /// <summary><c>table</c>, <c>object</c>, <c>column</c>, <c>member</c> and <c>wayOut</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["object"] = Object,
        ["column"] = Column,
        ["member"] = Member,
        ["wayOut"] = WayOut,
    };
}

/// <summary>
/// The statement that creates an index holds text that is not carried as it is on every way a
/// migration is applied: a line break inside a string or inside a name, the index's own, its
/// table's or a column's, which EF Core's commands and an idempotent script each write otherwise.
/// In an index with a filter, whose statement is written as one string constant, also a backslash
/// at the end of a line, which no way carries, and a line that begins with <c>GO</c>, at which a
/// tool that cuts a script into batches may cut the statement too.
/// </summary>
/// <param name="Table">The table, as the database names it.</param>
/// <param name="Object">The declared index.</param>
/// <param name="Statement">The statement.</param>
/// <param name="Reason">Which of the three it is, and what comes of it.</param>
/// <param name="WayOut">What to write in the model instead.</param>
public sealed record TextNotCarried(string Table, string Object, string Statement, string Reason, string WayOut)
    : SchemaDiagnostic(TextNotCarried.DiagnosticId)
{
    /// <summary>Of a statement, where the dialect is asked about it: the index it creates is not known there.</summary>
    internal TextNotCarried(string statement, string reason, string wayOut) : this("", "", statement, reason, wayOut)
    {
    }

    /// <summary>The id of such a text: <c>SK3005</c>.</summary>
    public const string DiagnosticId = "SK3005";

    /// <inheritdoc />
    public override string Message
        => $"{Id}: the statement that creates {Object} on the table '{Table}' holds text that is not carried as it is on every way a migration is applied. " +
           $"{Reason} {WayOut} The statement: '{Statement}'.";

    /// <inheritdoc />
    protected override SchemaDiagnostic SaidOf(string declaredObject, string table) => this with { Object = declaredObject, Table = table };

    /// <summary><c>table</c>, <c>object</c>, <c>statement</c>, <c>reason</c> and <c>wayOut</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["object"] = Object,
        ["statement"] = Statement,
        ["reason"] = Reason,
        ["wayOut"] = WayOut,
    };
}

/// <summary>
/// A column a declared index carries is a <c>text</c>, an <c>ntext</c> or an <c>image</c>, which SQL
/// Server carries in no index (Msg 1999). It carries every other type, those with <c>max</c> and
/// the ones that are no key among them.
/// </summary>
/// <remarks>
/// As for a key (<see cref="KeyNotTaken" />), a computed column and a table that is excluded from
/// migrations are the server's to judge.
/// </remarks>
/// <param name="Table">The table, as the database names it.</param>
/// <param name="Object">The declared index.</param>
/// <param name="Property">The carried column, as the path of its property.</param>
/// <param name="StoreType">The type of the column, as the model has it: <c>ntext</c>.</param>
/// <param name="WayOut">What to change in the model so that the server takes the index.</param>
public sealed record CarriedColumnNotTaken(string Table, string Object, string Property, string StoreType, string WayOut)
    : SchemaDiagnostic(CarriedColumnNotTaken.DiagnosticId)
{
    /// <summary>The id of a carried column SQL Server does not take: <c>SK3007</c>.</summary>
    public const string DiagnosticId = "SK3007";

    /// <inheritdoc />
    public override string Message
        => $"{Id}: '{Property}' is a carried column of {Object} on the table '{Table}', and its column has the type '{StoreType}', " +
           $"which SQL Server carries in no index (Msg 1999). {WayOut}";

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
/// An option of a declared index that a column of its table rules out, also a column the index does
/// not read: a compression of rows or pages on a table with a sparse column (Msg 10622), and
/// <c>online:</c> for a clustered index on a table with a <c>text</c>, an <c>ntext</c> or an
/// <c>image</c> column (Msg 2725), or with one of a <c>max</c> type, an <c>xml</c>, a
/// <c>geography</c> or a <c>geometry</c> (Msg 10635).
/// </summary>
/// <remarks>
/// The model is refused whichever migrations lead to it. SQL Server adds a <c>text</c> column beside
/// a clustered index that was built online before, and never builds that index online again. Beside
/// the other types it builds the index online only where the transaction has written nothing before,
/// as in a migration that adds the index alone. So <c>EnsureCreated()</c>, a create script and a
/// migration that creates the table with the index fail, and a database whose migrations came one
/// after the other can have the index. Without <c>online:</c> it is the same index.
/// </remarks>
/// <param name="Table">The table, as the database names it.</param>
/// <param name="Object">The declared index.</param>
/// <param name="Option">The option, as the statement has it: <c>DATA_COMPRESSION = PAGE</c>, <c>ONLINE = ON</c>.</param>
/// <param name="Column">The first column of the table that rules it out, by its name in the database.</param>
/// <param name="WayOut">What to change in the model so that the server takes the index.</param>
public sealed record OptionNotTaken(string Table, string Object, string Option, string Column, string WayOut)
    : SchemaDiagnostic(OptionNotTaken.DiagnosticId)
{
    /// <summary>The id of an option of an index that a column of its table rules out: <c>SK3008</c>.</summary>
    public const string DiagnosticId = "SK3008";

    /// <inheritdoc />
    public override string Message
        => $"{Id}: {Object} on the table '{Table}' is declared with {Option}, and SQL Server does not build it so on a table with the column '{Column}'. {WayOut}";

    /// <summary><c>table</c>, <c>object</c>, <c>option</c>, <c>column</c> and <c>wayOut</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["object"] = Object,
        ["option"] = Option,
        ["column"] = Column,
        ["wayOut"] = WayOut,
    };
}

/// <summary>
/// A declared index holds one of the three characters EF Core's code generator writes into a
/// migration as they are and C# ends a line at, U+0085, U+2028 and U+2029: in a value its
/// condition compares with, in SQL written by hand, or in a name. The migration that creates or
/// drops the index would not compile, and SQL Server has no other way to write the character
/// where an index holds it: a literal has no escapes there, and a filter takes no function
/// (Msg 10735).
/// </summary>
/// <remarks>One finding for each character. A snapshot that holds one is read as it is.</remarks>
/// <param name="Table">The table, as the database names it.</param>
/// <param name="Object">The declared index.</param>
/// <param name="Character">The character by its code: <c>U+2028</c>.</param>
/// <param name="WayOut">What to change in the model.</param>
public sealed record CharacterNotCarried(string Table, string Object, string Character, string WayOut)
    : SchemaDiagnostic(CharacterNotCarried.DiagnosticId)
{
    /// <summary>The id of a character no migration of EF Core's carries: <c>SK3006</c>.</summary>
    public const string DiagnosticId = "SK3006";

    /// <inheritdoc />
    public override string Message
        => $"{Id}: {Object} on the table '{Table}' holds the character {Character}. EF Core writes it into a migration as it is, where it ends " +
           $"a line of C#, so the migration would not compile, and SQL Server has no other way to write it here. {WayOut}";

    /// <summary><c>table</c>, <c>object</c>, <c>character</c> and <c>wayOut</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["object"] = Object,
        ["character"] = Character,
        ["wayOut"] = WayOut,
    };
}
