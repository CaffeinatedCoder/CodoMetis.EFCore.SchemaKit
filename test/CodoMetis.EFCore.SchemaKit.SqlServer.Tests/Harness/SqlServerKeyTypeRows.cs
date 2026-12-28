namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

/// <summary>
/// SQL Server's word for each store type as a key and as a column an index carries (#405), and
/// which of them the package refuses as a key. The server is asked again by
/// <c>What_the_server_takes_for_a_key_is_what_the_package_does_not_refuse</c>.
/// </summary>
internal static class SqlServerKeyTypeRows
{
    /// <param name="Type">The store type, as a model may state it.</param>
    /// <param name="AsAKey">The message the server refuses it with as a key, of either kind of index, or null where it takes it.</param>
    /// <param name="Carried">The same as an included column.</param>
    /// <param name="LeftToTheServer">True for a type the server refuses and the package does not: its name does not say what it is.</param>
    public sealed record Row(string Type, int? AsAKey = null, int? Carried = null, bool LeftToTheServer = false);

    /// <summary>An alias type of <c>nvarchar(max)</c> and one of <c>nvarchar(20)</c>, for the two rows that name them.</summary>
    public const string Aliases = "CREATE TYPE dbo.Endless FROM nvarchar(max); CREATE TYPE dbo.Short FROM nvarchar(20);";

    public static readonly Row[] All =
    [
        new("bigint"), new("int"), new("smallint"), new("tinyint"), new("bit"),
        new("decimal(18,2)"), new("numeric(38,0)"), new("money"), new("smallmoney"), new("float"), new("real"),
        new("date"), new("datetime"), new("datetime2"), new("datetimeoffset"), new("smalldatetime"), new("time"),
        new("char(10)"), new("varchar(10)"), new("varchar(8000)"), new("nchar(10)"), new("nvarchar(450)"), new("nvarchar(4000)"),
        new("binary(10)"), new("varbinary(900)"), new("varbinary(8000)"),
        new("uniqueidentifier"), new("rowversion"), new("timestamp"), new("sql_variant"), new("hierarchyid"), new("sysname"), new("dbo.Short"),

        // No length.
        new("varchar(max)", 1919), new("nvarchar(max)", 1919), new("varbinary(max)", 1919),
        new("text", 1919, 1999), new("ntext", 1919, 1999), new("image", 1919, 1999),

        // Types with an index of their own kind.
        new("xml", 1977), new("geography", 1978), new("geometry", 1978),

        // The same types under the other names SQL Server has for them, and in another form.
        new("char varying(max)", 1919), new("character varying(max)", 1919),
        new("national char varying(max)", 1919), new("national character varying(max)", 1919), new("binary varying(max)", 1919),
        new("national text", 1919, 1999), new("NVARCHAR(MAX)", 1919), new("nvarchar ( max )", 1919), new("Xml", 1977),

        // Refused by the server alone.
        new("dbo.Endless", 1919, LeftToTheServer: true), new("[nvarchar](max)", 1919), new("sys.geography", 1978), new("[sys].[nvarchar](max)", 1919), new("\"xml\"", 1977),
    ];
}
