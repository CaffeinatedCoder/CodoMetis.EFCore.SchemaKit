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
/// <param name="Table">The table, as the database names it: <c>dbo.Invoices</c>, or <c>Invoices</c> in the default schema.</param>
/// <param name="Index">The declared clustered index that is one too many.</param>
/// <param name="Holder">What is the table's clustered index already.</param>
/// <param name="WayOut">What to change in the model so that the table has one clustered index.</param>
public sealed record SecondClusteredIndex(string Table, string Index, string Holder, string WayOut)
    : SchemaDiagnostic(SecondClusteredIndex.DiagnosticId)
{
    /// <summary>The id of a second clustered index on a table: <c>SK3001</c>.</summary>
    public const string DiagnosticId = "SK3001";

    /// <inheritdoc />
    public override string Message
        => $"{Id}: {Index} is a clustered index of the table '{Table}', and {Holder} is its clustered index already. " +
           $"SQL Server keeps one clustered index for a table (Msg 1902). {WayOut}";

    /// <summary><c>table</c>, <c>index</c>, <c>holder</c> and <c>wayOut</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["index"] = Index,
        ["holder"] = Holder,
        ["wayOut"] = WayOut,
    };
}

/// <summary>
/// The condition of a declared nonclustered index, as the model makes SQL of it, is no filter SQL
/// Server takes: an <c>OR</c> a comparison that keeps its null rows was written with, a cast of
/// a column the compiler widened, a <c>NOT</c> or a <c>CASE</c> of a negation, or a column that
/// is computed. Which of them a lambda becomes is the model's to say, so this is a finding of the
/// model and not of the line the lambda is written on.
/// </summary>
/// <param name="Table">The table, as the database names it.</param>
/// <param name="Index">The declared index.</param>
/// <param name="Condition">The condition as the model stores it, with each column by its property's path in braces.</param>
/// <param name="Reason">Why SQL Server takes no filter of it.</param>
public sealed record FilterNotTaken(string Table, string Index, string Condition, string Reason)
    : SchemaDiagnostic(FilterNotTaken.DiagnosticId)
{
    /// <summary>The id of a condition SQL Server takes no filter of: <c>SK3002</c>.</summary>
    public const string DiagnosticId = "SK3002";

    /// <inheritdoc />
    public override string Message
        => $"{Id}: the condition of {Index} on the table '{Table}' is '{Condition}', and SQL Server takes no such filter: {Reason} " +
           $"{SqlServerStrings.WhatAFilterTakes} {SqlServerStrings.ByHand}";

    /// <summary><c>table</c>, <c>index</c>, <c>condition</c> and <c>reason</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["index"] = Index,
        ["condition"] = Condition,
        ["reason"] = Reason,
    };
}

/// <summary>
/// A key of a declared index is a column of a type SQL Server takes for no key, of a clustered
/// index or a nonclustered one: a type with <c>max</c>, such as the <c>nvarchar(max)</c> a string
/// property without a length has, a <c>text</c>, <c>ntext</c> or <c>image</c> (Msg 1919), an
/// <c>xml</c> (Msg 1977), a <c>geography</c> or a <c>geometry</c> (Msg 1978). EF Core gives the
/// column of an index of its own a length; a declared index changes no column.
/// </summary>
/// <remarks>
/// The type is the column's in the model, which is what the migration creates it with. So it is
/// not asked of a column the model gives no type: a computed one, whose type is its expression's
/// to the server, and one of a table that is excluded from migrations. The server judges those,
/// and every type nobody measured.
/// </remarks>
/// <param name="Table">The table, as the database names it.</param>
/// <param name="Index">The declared index.</param>
/// <param name="Property">The key, as the path of its property: <c>Name</c>, or <c>Address.City</c>.</param>
/// <param name="StoreType">The type of the key's column, as the model has it: <c>nvarchar(max)</c>.</param>
/// <param name="WayOut">What to change in the model so that the server takes the index.</param>
public sealed record KeyNotTaken(string Table, string Index, string Property, string StoreType, string WayOut)
    : SchemaDiagnostic(KeyNotTaken.DiagnosticId)
{
    /// <summary>The id of a key SQL Server does not take: <c>SK3003</c>.</summary>
    public const string DiagnosticId = "SK3003";

    /// <inheritdoc />
    public override string Message
        => $"{Id}: '{Property}' is a key of {Index} on the table '{Table}', and its column has the type '{StoreType}', " +
           $"which SQL Server does not take as the key of an index. {WayOut}";

    /// <summary><c>table</c>, <c>index</c>, <c>property</c>, <c>storeType</c> and <c>wayOut</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["index"] = Index,
        ["property"] = Property,
        ["storeType"] = StoreType,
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
/// <param name="Index">The declared index.</param>
/// <param name="Character">The character by its code: <c>U+2028</c>.</param>
/// <param name="WayOut">What to change in the model.</param>
public sealed record CharacterNotCarried(string Table, string Index, string Character, string WayOut)
    : SchemaDiagnostic(CharacterNotCarried.DiagnosticId)
{
    /// <summary>The id of a character no migration of EF Core's carries: <c>SK3006</c>.</summary>
    public const string DiagnosticId = "SK3006";

    /// <inheritdoc />
    public override string Message
        => $"{Id}: {Index} on the table '{Table}' holds the character {Character}. EF Core writes it into a migration as it is, where it ends " +
           $"a line of C#, so the migration would not compile, and SQL Server has no other way to write it here. {WayOut}";

    /// <summary><c>table</c>, <c>index</c>, <c>character</c> and <c>wayOut</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["index"] = Index,
        ["character"] = Character,
        ["wayOut"] = WayOut,
    };
}
