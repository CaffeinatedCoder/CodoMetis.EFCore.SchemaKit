using System.Collections.Frozen;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

/// <summary>
/// The store types SQL Server takes as a key of no index, clustered or nonclustered (#405), the
/// ones it carries in none, and the options a column of the table rules out (#559).
/// </summary>
/// <remarks>
/// <para>
/// Each name here is one the server refused as a key, asked type by type on SQL Server 2022, and
/// the types it took are held beside them
/// (<c>What_the_server_takes_for_a_key_is_what_the_package_does_not_refuse</c>). A type that is
/// not here is the server's to judge, one nobody asked about among them: an alias type
/// (<c>CREATE TYPE</c>), whose base type no model says, <c>json</c> and <c>vector</c>, which SQL
/// Server 2022 does not have, and a name written in brackets or with its schema.
/// </para>
/// <para>
/// How wide the keys of an index are together is another rule (Msg 1944, Msg 1946), and none of
/// this one.
/// </para>
/// <para>
/// A column the model says is sparse is no key of a clustered index, whatever its type, and a key
/// of a nonclustered one like any other (#559, <c>TakenGridLiveTests</c>).
/// </para>
/// </remarks>
internal static class SqlServerKeyTypes
{
    // With the names SQL Server has beside its own for the same types, without blanks and in any
    // case: "national character varying (MAX)" is nvarchar(max).
    private static readonly FrozenDictionary<string, string> WayOuts = new Dictionary<string, string>
    {
        ["varchar(max)"] = SqlServerStrings.WayOutOfAKeyWithoutALength,
        ["charvarying(max)"] = SqlServerStrings.WayOutOfAKeyWithoutALength,
        ["charactervarying(max)"] = SqlServerStrings.WayOutOfAKeyWithoutALength,
        ["nvarchar(max)"] = SqlServerStrings.WayOutOfAKeyWithoutALength,
        ["nationalcharvarying(max)"] = SqlServerStrings.WayOutOfAKeyWithoutALength,
        ["nationalcharactervarying(max)"] = SqlServerStrings.WayOutOfAKeyWithoutALength,
        ["varbinary(max)"] = SqlServerStrings.WayOutOfAKeyWithoutALength,
        ["binaryvarying(max)"] = SqlServerStrings.WayOutOfAKeyWithoutALength,
        ["text"] = SqlServerStrings.WayOutOfAKeyNoIndexCarries,
        ["ntext"] = SqlServerStrings.WayOutOfAKeyNoIndexCarries,
        ["nationaltext"] = SqlServerStrings.WayOutOfAKeyNoIndexCarries,
        ["image"] = SqlServerStrings.WayOutOfAKeyNoIndexCarries,
        ["xml"] = SqlServerStrings.WayOutOfAnXmlKey,
        ["geography"] = SqlServerStrings.WayOutOfASpatialKey,
        ["geometry"] = SqlServerStrings.WayOutOfASpatialKey,
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    // The three types no index carries (Msg 1999), under each name SQL Server has for them.
    private static readonly FrozenSet<string> LargeObjects =
        new[] { "text", "ntext", "nationaltext", "image" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static string WithoutBlanks(string storeType) => string.Concat(storeType.Where(character => !char.IsWhiteSpace(character)));

    private static bool IsLargeObject(IColumn column) => column.ComputedColumnSql is null && LargeObjects.Contains(WithoutBlanks(column.StoreType));

    // The types no key has are the ones that rule out ONLINE = ON for a clustered index of their
    // table, each asked of the server in a transaction that had written something (Msg 10635, #585,
    // TakenGridLiveTests). A computed column is not judged by the type the model has for it.
    private static bool RulesOutAnOnlineBuild(IColumn column) => column.ComputedColumnSql is null && WayOut(column.StoreType) is not null;

    /// <summary>
    /// What to change where the server takes no key of a type, or null where the type is not known
    /// to be one of those.
    /// </summary>
    public static string? WayOut(string storeType)
        => WayOuts.GetValueOrDefault(WithoutBlanks(storeType));

    /// <summary>
    /// The keys of a declared index that SQL Server does not take, as the context's own model maps
    /// their columns: each with its property's path, its column's type, whether the column is sparse
    /// and what to change.
    /// </summary>
    /// <param name="index">The declaration.</param>
    /// <param name="descriptor">The index as it was resolved in <paramref name="table" />: the column of each key.</param>
    /// <param name="table">The table the index landed on, with its columns as EF Core maps them.</param>
    public static IEnumerable<(string Property, string StoreType, bool Sparse, string WayOut)> NotTaken(SqlServerIndex index, SqlServerIndexDescriptor descriptor, ITable table)
    {
        // The model does not create this table, so its columns may be of other types than the
        // model has for them, and an index on one works today
        // (A_key_of_a_table_excluded_from_migrations_is_the_servers_to_judge).
        if (table.IsExcludedFromMigrations) yield break;

        foreach (var (key, resolved) in index.KeyList.Zip(descriptor.Keys))
        {
            // A member of a document is no column, and is said to be none (SK3004): the document's
            // own type is not what is wrong with it.
            if (!resolved.Column.IsColumn) continue;

            foreach (var read in resolved.Column.Dependencies.OfType<Dependency.Column>())
            {
                // A computed column has no type in its statement: the server gives it the
                // expression's, nvarchar(21) for one the model has as nvarchar(max)
                // (A_computed_key_is_the_type_of_its_expression_to_the_server).
                if (table.FindColumn(read.Name.Name) is not { ComputedColumnSql: null } column) continue;

                // Whether the column is sparse is said of it either way; it is against the index
                // where that is clustered.
                var sparse = IsSparse(column);
                if (WayOut(column.StoreType) is { } wayOut)
                    yield return (key.Path, column.StoreType, sparse, sparse && descriptor.IsClustered ? $"{wayOut} {SqlServerStrings.AndTheKeyIsSparse}" : wayOut);
                else if (sparse && descriptor.IsClustered)
                    yield return (key.Path, column.StoreType, sparse, SqlServerStrings.WayOutOfASparseKey);
            }
        }
    }

    /// <summary>The columns a declared index carries that SQL Server carries in none, each with its property's path and its type.</summary>
    public static IEnumerable<(string Property, string StoreType)> NotCarried(SqlServerIndex index, SqlServerIndexDescriptor descriptor, ITable table)
        => index is not SqlServerIndex.Nonclustered { Include: var include } || table.IsExcludedFromMigrations ? []
            : from carried in include.Zip(descriptor.Include, (path, column) => (Path: path, Column: column))
              from read in carried.Column.Dependencies.OfType<Dependency.Column>()
              let column = table.FindColumn(read.Name.Name)
              where column is not null && IsLargeObject(column)
              select (carried.Path, column.StoreType);

    /// <summary>
    /// The options of a declared index that a column of its table rules out, whether the index
    /// reads the column or not: each as the statement has it, with the first such column and what
    /// to change.
    /// </summary>
    public static IEnumerable<(string Option, string Column, string WayOut)> OptionsNotTaken(SqlServerIndexDescriptor descriptor, ITable table)
    {
        if (table.IsExcludedFromMigrations) yield break;

        if (descriptor.Compression != Compression.None && table.Columns.FirstOrDefault(IsSparse) is { } sparse)
            yield return ($"DATA_COMPRESSION = {(descriptor.Compression == Compression.Page ? "PAGE" : "ROW")}", sparse.Name, SqlServerStrings.WayOutOfACompressionBesideASparseColumn);

        // A nonclustered index is built online beside such a column.
        if (descriptor is { IsClustered: true, Online.Value: true } && table.Columns.FirstOrDefault(RulesOutAnOnlineBuild) is { } large)
            yield return ("ONLINE = ON", large.Name, SqlServerStrings.WayOutOfAnOnlineBuildBesideALargeObject);
    }

    // The provider's annotation, as its generator reads it. A name and no type of the provider's:
    // the type that holds the name is in an internal namespace of EF Core's (EF1001).
    private static bool IsSparse(IColumn column) => column.FindAnnotation("SqlServer:Sparse")?.Value is true;
}
