using System.Collections.Frozen;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

// The pairs of a store type and a C# type whose values somebody has asked SQL Server 2022 about (#715).
internal sealed partial class SqlServerSpelling
{
    // The columns of the value grid, and no other: Each_pair_on_the_list_is_a_column_of_the_grid_and_each_column_is_on_it holds the two
    // to each other, so a line here is a line there first, with the server's word. A type is here by the server's own name, with
    // any length, precision and scale.
    private static readonly FrozenDictionary<string, Type[]> Measured = new Dictionary<string, Type[]>
    {
        ["bigint"] = [typeof(long), typeof(ulong), typeof(uint), typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int)],
        ["int"] = [typeof(int), typeof(uint), typeof(ushort), typeof(byte), typeof(sbyte), typeof(short), typeof(bool)],
        ["smallint"] = [typeof(short), typeof(ushort), typeof(sbyte), typeof(byte), typeof(bool)],
        ["tinyint"] = [typeof(byte), typeof(sbyte), typeof(bool)],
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

    // EF Core knows a type by its bare name. Under any other, [datetime] or sys.datetime, it takes the C# type's own mapping, and the
    // literal has seven digits, which the server does not read as a datetime. These are the pairs for which that is another text than the grid has.
    private static readonly FrozenDictionary<string, Type[]> UnderTheBareNameAlone = new Dictionary<string, Type[]>
    {
        ["date"] = [typeof(DateTime)],
        ["datetime"] = [typeof(DateTime)],
        ["datetime2"] = [typeof(DateTime)],
        ["smalldatetime"] = [typeof(DateTime)],
        ["datetimeoffset"] = [typeof(DateTimeOffset)],
        ["bigint"] = [typeof(ulong), typeof(ushort), typeof(int)],
        ["int"] = [typeof(uint), typeof(byte), typeof(sbyte), typeof(short), typeof(bool)],
        ["smallint"] = [typeof(ushort), typeof(bool)],
        ["tinyint"] = [typeof(sbyte), typeof(bool)],
        ["decimal"] = [typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long)],
        ["float"] = [typeof(float)],
        ["char"] = [typeof(Guid), typeof(bool)],
        ["varchar"] = [typeof(Guid), typeof(bool)],
        ["nvarchar"] = [typeof(Guid)],
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The list, for the test that holds it to the grid.</summary>
    internal static IEnumerable<(string StoreType, Type Type)> MeasuredPairs => Measured.SelectMany(store => store.Value.Select(type => (store.Key, type)));

    // A float(24) is a real, whatever EF Core maps it as: of the float the one without a precision and the one with 53 bits are
    // the type that was asked.
    /// <inheritdoc />
    public override bool IsMeasured(SpelledOperand column)
        => column.StoreType is { } storeType && SqlServerStoreTypes.Read(storeType) is var (name, facets) && !(name is "float" && facets is not (null or "53"))
           && Measured.TryGetValue(name, out var types) && types.Contains(column.Type)
           && (IsAsEFCoreKnowsIt(storeType, name) || !(UnderTheBareNameAlone.GetValueOrDefault(name) ?? []).Contains(column.Type));

    // Three names EF Core compares by their very text: beside a DATETIME it writes seven digits too, and the server takes no filter with them (Msg 10612).
    private static bool IsAsEFCoreKnowsIt(string storeType, string name)
        => SqlServerStoreTypes.IsBare(storeType) && (name is not ("date" or "datetime" or "smalldatetime") || storeType == name);
}
