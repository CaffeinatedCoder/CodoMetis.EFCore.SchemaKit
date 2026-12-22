using System.Collections.Frozen;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

/// <summary>
/// The store types SQL Server takes as a key of no index, clustered or nonclustered (#405).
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

    /// <summary>
    /// What to change where the server takes no key of a type, or null where the type is not known
    /// to be one of those.
    /// </summary>
    public static string? WayOut(string storeType)
        => WayOuts.GetValueOrDefault(string.Concat(storeType.Where(character => !char.IsWhiteSpace(character))));

    /// <summary>
    /// The keys of a declared index that SQL Server does not take, as the context's own model maps
    /// their columns: each with its property's path, its column's type and what to change.
    /// </summary>
    /// <param name="index">The declaration.</param>
    /// <param name="descriptor">The index as it was resolved in <paramref name="table" />: the column of each key.</param>
    /// <param name="table">The table the index landed on, with its columns as EF Core maps them.</param>
    public static IEnumerable<(string Property, string StoreType, string WayOut)> NotTaken(SqlServerIndex index, SqlServerIndexDescriptor descriptor, ITable table)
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
                if (table.FindColumn(read.Name.Name) is { ComputedColumnSql: null } column && WayOut(column.StoreType) is { } wayOut)
                    yield return (key.Path, column.StoreType, wayOut);
            }
        }
    }
}
