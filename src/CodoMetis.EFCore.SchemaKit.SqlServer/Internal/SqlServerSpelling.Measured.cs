using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

// The pairs of a store type and a C# type whose values somebody has asked SQL Server 2022 about (#715).
internal sealed partial class SqlServerSpelling
{
    // The columns of the value grid, and no other: Each_pair_on_the_list_is_a_column_of_the_grid_and_each_column_is_on_it holds the two
    // to each other, so a line here is a line there first, with the server's word. A type is here by the server's own name, with
    // any length, precision and scale.
    private static readonly FrozenDictionary<string, Type[]> Measured = new Dictionary<string, Type[]>
    {
        ["bigint"] = [typeof(long), typeof(uint), typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int)],
        ["int"] = [typeof(int), typeof(ushort), typeof(byte), typeof(sbyte), typeof(short), typeof(bool)],
        ["smallint"] = [typeof(short), typeof(sbyte), typeof(byte), typeof(bool)],
        ["tinyint"] = [typeof(byte), typeof(bool)],
        ["bit"] = [typeof(bool)],
        ["decimal"] = [typeof(decimal), typeof(ulong), typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long)],
        ["money"] = [typeof(decimal)],
        ["smallmoney"] = [typeof(decimal)],
        ["float"] = [typeof(double), typeof(float)],
        ["real"] = [typeof(float)],
        ["date"] = [typeof(DateOnly), typeof(DateTime)],
        ["datetime"] = [typeof(DateTime)],
        ["datetime2"] = [typeof(DateTime)],
        ["datetimeoffset"] = [typeof(DateTimeOffset)],
        ["smalldatetime"] = [typeof(DateTime)],
        ["time"] = [typeof(TimeOnly), typeof(TimeSpan)],
        ["char"] = [typeof(string), typeof(Guid), typeof(bool)],
        ["varchar"] = [typeof(string), typeof(Guid), typeof(bool)],
        ["nchar"] = [typeof(string)],
        ["nvarchar"] = [typeof(string), typeof(char), typeof(Guid)],
        ["text"] = [typeof(string)],
        ["ntext"] = [typeof(string)],
        ["xml"] = [typeof(string)],
        ["binary"] = [typeof(byte[])],
        ["varbinary"] = [typeof(byte[])],
        ["image"] = [typeof(byte[])],
        ["hierarchyid"] = [typeof(byte[])],
        ["geography"] = [typeof(byte[])],
        ["geometry"] = [typeof(byte[])],
        ["uniqueidentifier"] = [typeof(Guid)],
        ["sql_variant"] = [typeof(object)],
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>The names SQL Server and EF Core have for the same types, which a model may state.</summary>
    internal static readonly FrozenDictionary<string, string> Aliases = new Dictionary<string, string>
    {
        ["binary varying"] = "varbinary",
        ["char varying"] = "varchar",
        ["character varying"] = "varchar",
        ["character"] = "char",
        ["dec"] = "decimal",
        ["numeric"] = "decimal",
        ["integer"] = "int",
        ["double precision"] = "float",
        ["national char varying"] = "nvarchar",
        ["national character varying"] = "nvarchar",
        ["national character"] = "nchar",
        ["national char"] = "nchar",
        ["national text"] = "ntext",
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>The list, for the test that holds it to the grid.</summary>
    internal static IEnumerable<(string StoreType, Type Type)> MeasuredPairs => Measured.SelectMany(store => store.Value.Select(type => (store.Key, type)));

    /// <inheritdoc />
    public override bool IsMeasured(SpelledOperand column)
        => column.StoreType is { } storeType && MeasuredName(storeType) is { } name && Measured.TryGetValue(name, out var types) && types.Contains(column.Type);

    // A float(24) is a real, whatever EF Core maps it as: of the float the one without a precision and the one with 53 bits are
    // the type that was asked. A name in brackets or with its schema, an alias type among them, is none.
    private static string? MeasuredName(string storeType)
    {
        if (NameAndFacets().Match(storeType) is not { Success: true } stated) return null;

        var name = string.Join(' ', stated.Groups["name"].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        name = Aliases.GetValueOrDefault(name, name);
        return string.Equals(name, "float", StringComparison.OrdinalIgnoreCase) && stated.Groups["facets"] is { Success: true } facets && facets.Value.Trim() is not "53" ? null : name;
    }

    [GeneratedRegex(@"\A\s*(?<name>[A-Za-z_][A-Za-z0-9_ ]*?)\s*(?:\((?<facets>[^()]*)\)\s*)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex NameAndFacets();
}
