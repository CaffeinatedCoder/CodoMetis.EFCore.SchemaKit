using System.Collections;
using System.Collections.Frozen;
using System.Net;
using System.Net.NetworkInformation;
using System.Numerics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

// The pairs of a store type and a C# type whose values and operands somebody has asked PostgreSQL 16 and 18 about, and the order of an
// enum type (#715, #720).
internal sealed partial class NpgsqlSpelling
{
    // The columns of the value grid, and no other: Each_pair_on_the_list_is_a_column_of_the_grid_and_each_column_is_on_it holds the two
    // to each other, so a line here is a line there first, with the servers' word. A type is here by the server's own name, with
    // any length, precision and scale: the grid has each with one. An array is here without them alone, since Npgsql's literal
    // of a numeric(10,2)[] is cast to that and cut; the two a ulong[] and a char[] have by themselves are here with theirs. An array whose
    // elements can be null is another column of the grid.
    private static readonly FrozenDictionary<string, Type[]> Measured = new Dictionary<string, Type[]>
    {
        ["smallint"] = [typeof(short), typeof(byte), typeof(sbyte), typeof(ushort), typeof(bool)],
        ["integer"] = [typeof(int), typeof(uint), typeof(ushort), typeof(byte), typeof(sbyte), typeof(short), typeof(bool)],
        ["bigint"] = [typeof(long), typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(ulong)],
        ["numeric"] = [typeof(decimal), typeof(BigInteger), typeof(float), typeof(double), typeof(ulong), typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long)],
        ["real"] = [typeof(float)],
        ["double precision"] = [typeof(double), typeof(float)],
        ["money"] = [typeof(decimal)],
        ["boolean"] = [typeof(bool)],
        ["text"] = [typeof(string), typeof(Guid), typeof(bool)],
        ["character varying"] = [typeof(string), typeof(Guid), typeof(bool)],
        ["character"] = [typeof(string), typeof(char)],
        ["name"] = [typeof(string)],
        ["citext"] = [typeof(string)],
        ["bytea"] = [typeof(byte[])],
        ["uuid"] = [typeof(Guid)],
        ["date"] = [typeof(DateOnly), typeof(DateTime)],
        ["time without time zone"] = [typeof(TimeOnly), typeof(TimeSpan)],
        ["time with time zone"] = [typeof(DateTimeOffset)],
        ["timestamp without time zone"] = [typeof(DateTime)],
        ["timestamp with time zone"] = [typeof(DateTime), typeof(DateTimeOffset)],
        ["interval"] = [typeof(TimeSpan)],
        ["json"] = [typeof(string), typeof(JsonDocument), typeof(JsonElement)],
        ["jsonb"] = [typeof(string), typeof(JsonDocument), typeof(JsonElement)],
        ["xml"] = [typeof(string)],
        ["jsonpath"] = [typeof(string)],
        ["inet"] = [typeof(IPAddress), typeof(NpgsqlInet)],
        ["cidr"] = [typeof(IPNetwork)],
        ["macaddr"] = [typeof(PhysicalAddress)],
        ["macaddr8"] = [typeof(PhysicalAddress)],
        ["bit"] = [typeof(BitArray)],
        ["bit varying"] = [typeof(BitArray)],
        ["point"] = [typeof(NpgsqlPoint)],
        ["line"] = [typeof(NpgsqlLine)],
        ["lseg"] = [typeof(NpgsqlLSeg)],
        ["box"] = [typeof(NpgsqlBox)],
        ["path"] = [typeof(NpgsqlPath)],
        ["polygon"] = [typeof(NpgsqlPolygon)],
        ["circle"] = [typeof(NpgsqlCircle)],
        ["tsvector"] = [typeof(NpgsqlTsVector)],
        ["tsquery"] = [typeof(NpgsqlTsQuery)],
        ["oid"] = [typeof(uint)],
        ["xid"] = [typeof(uint)],
        ["xid8"] = [typeof(ulong)],
        ["cid"] = [typeof(uint)],
        ["pg_lsn"] = [typeof(NpgsqlLogSequenceNumber)],
        ["int4range"] = [typeof(NpgsqlRange<int>)],
        ["int8range"] = [typeof(NpgsqlRange<long>)],
        ["numrange"] = [typeof(NpgsqlRange<decimal>)],
        ["daterange"] = [typeof(NpgsqlRange<DateOnly>), typeof(NpgsqlRange<DateTime>)],
        ["tsrange"] = [typeof(NpgsqlRange<DateTime>)],
        ["tstzrange"] = [typeof(NpgsqlRange<DateTime>), typeof(NpgsqlRange<DateTimeOffset>)],
        ["int4multirange"] = [typeof(NpgsqlRange<int>[])],
        ["int8multirange"] = [typeof(NpgsqlRange<long>[])],
        ["nummultirange"] = [typeof(NpgsqlRange<decimal>[])],
        ["datemultirange"] = [typeof(NpgsqlRange<DateOnly>[])],
        ["tsmultirange"] = [typeof(NpgsqlRange<DateTime>[])],
        ["tstzmultirange"] = [typeof(NpgsqlRange<DateTime>[]), typeof(NpgsqlRange<DateTimeOffset>[])],
        ["hstore"] = [typeof(Dictionary<string, string>)],
        ["ltree"] = [typeof(LTree), typeof(string)],
        ["lquery"] = [typeof(string)],
        ["ltxtquery"] = [typeof(string)],
        ["cube"] = [typeof(NpgsqlCube)],
        ["seg"] = [typeof(string)],

        ["integer[]"] = [typeof(int[]), typeof(int?[]), typeof(ushort[]), typeof(ushort?[])],
        ["bigint[]"] = [typeof(long[]), typeof(long?[]), typeof(uint[]), typeof(uint?[])],
        ["ltree[]"] = [typeof(LTree[])],
        ["text[]"] = [typeof(string[]), typeof(Uri[])],
        ["citext[]"] = [typeof(string[])],
        ["uuid[]"] = [typeof(Guid[]), typeof(Guid?[])],
        ["daterange[]"] = [typeof(NpgsqlRange<DateOnly>[])],
        ["point[]"] = [typeof(NpgsqlPoint[])],
        ["json[]"] = [typeof(string[])],
        ["smallint[]"] = [typeof(short[]), typeof(short?[]), typeof(sbyte[]), typeof(sbyte?[]), typeof(byte[]), typeof(byte?[])],
        ["numeric[]"] = [typeof(decimal[]), typeof(decimal?[]), typeof(BigInteger[]), typeof(BigInteger?[])],
        ["numeric(20,0)[]"] = [typeof(ulong[]), typeof(ulong?[])],
        ["character(1)[]"] = [typeof(char[]), typeof(char?[])],
        ["bytea[]"] = [typeof(byte[][])],
        ["inet[]"] = [typeof(IPAddress[])],
        ["boolean[]"] = [typeof(bool[]), typeof(bool?[])],
        ["real[]"] = [typeof(float[]), typeof(float?[])],
        ["double precision[]"] = [typeof(double[]), typeof(double?[])],
        ["character varying[]"] = [typeof(string[])],
        ["date[]"] = [typeof(DateOnly[]), typeof(DateOnly?[])],
        ["time without time zone[]"] = [typeof(TimeOnly[]), typeof(TimeOnly?[])],
        ["interval[]"] = [typeof(TimeSpan[]), typeof(TimeSpan?[])],
        ["timestamp without time zone[]"] = [typeof(DateTime[]), typeof(DateTime?[])],
        ["timestamp with time zone[]"] = [typeof(DateTime[]), typeof(DateTime?[]), typeof(DateTimeOffset[]), typeof(DateTimeOffset?[])],
    }.ToFrozenDictionary(StringComparer.Ordinal);

    // Npgsql knows a type by its bare name. Under any other, pg_catalog.timestamp or "timestamp", it takes the C# type's own mapping, and the
    // literal is a TIMESTAMPTZ. These are the pairs for which that is another text than the grid has, so nobody has asked about them there.
    private static readonly FrozenDictionary<string, Type[]> UnderTheBareNameAlone = new Dictionary<string, Type[]>
    {
        ["smallint"] = [typeof(ushort), typeof(bool)],
        ["integer"] = [typeof(uint), typeof(bool)],
        ["bigint"] = [typeof(ulong)],
        ["numeric"] = [typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long)],
        ["double precision"] = [typeof(float)],
        ["text"] = [typeof(Guid), typeof(bool)],
        ["character varying"] = [typeof(Guid), typeof(bool)],
        ["date"] = [typeof(DateTime)],
        ["time without time zone"] = [typeof(TimeSpan)],
        ["time with time zone"] = [typeof(DateTimeOffset)],
        ["timestamp without time zone"] = [typeof(DateTime)],
        ["timestamp without time zone[]"] = [typeof(DateTime[]), typeof(DateTime?[])],
        ["macaddr8"] = [typeof(PhysicalAddress)],
        ["xid"] = [typeof(uint)],
        ["xid8"] = [typeof(ulong)],
        ["cid"] = [typeof(uint)],
        ["daterange"] = [typeof(NpgsqlRange<DateTime>)],
        ["tsrange"] = [typeof(NpgsqlRange<DateTime>)],
        ["tstzrange"] = [typeof(NpgsqlRange<DateTimeOffset>)],
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The list, for the test that holds it to the grid.</summary>
    internal static IEnumerable<(string StoreType, Type Type)> MeasuredPairs => Measured.SelectMany(store => store.Value.Select(type => (store.Key, type)));

    // An enum that is stored without a converter is in an enum type of PostgreSQL's, whatever the model named it: MapEnum has
    // its labels, and the grid has two. In a json column it is the document, which nobody asked about.
    /// <inheritdoc />
    public override bool IsMeasured(SpelledOperand column)
    {
        if (column.StoreType is not { } storeType) return false;

        var type = ArrayOf(column.Type);
        if ((type.IsArray ? Nullable.GetUnderlyingType(type.GetElementType()!) ?? type.GetElementType()! : type).IsEnum)
            return PgKeyTypes.ElementOf(storeType) is not ("json" or "jsonb");

        return (PgKeyTypes.NameWithArrayOf(storeType) ?? ArrayWithFacets(storeType)) is { } name && Measured.TryGetValue(name, out var types) && types.Contains(type)
               && (PgKeyTypes.IsBare(storeType) || !(UnderTheBareNameAlone.GetValueOrDefault(name) ?? []).Contains(type));
    }

    // numeric(20,0)[] for pg_catalog.numeric(20, 0)[]: of an array the facets are a part of what was asked.
    private static string? ArrayWithFacets(string storeType)
        => PgKeyTypes.ElementOf(storeType) is { } element && Facets().Match(storeType) is { Success: true } facets
            ? $"{element}{string.Concat(facets.Value.Where(character => !char.IsWhiteSpace(character)))}[]"
            : null;

    // A list is an array to Npgsql, whichever type a model gives it: an interface a List<T> is, or a class that is an IList<T>, a consumer's own among
    // them. It hands out its elements in their order, so its literal is the array's, and the list above has it as that. No set, which has an order of
    // its own, and no queue or stack: EF Core throws when it tracks one. A path and a polygon are lists of points and stand on the list as themselves.
    internal static Type ArrayOf(Type type)
    {
        if (type.IsArray || ByThemselves.Contains(type)
            || type.GetInterfaces().Prepend(type).FirstOrDefault(one => one.IsGenericType && one.GetGenericTypeDefinition() == typeof(IEnumerable<>)) is not { } several) return type;

        var element = several.GetGenericArguments()[0];
        return type.IsAssignableFrom(typeof(List<>).MakeGenericType(element)) || type.IsAssignableTo(typeof(IList<>).MakeGenericType(element)) && !type.IsAssignableTo(typeof(IReadOnlySet<>).MakeGenericType(element))
                   ? element.MakeArrayType()
                   : type;
    }

    private static readonly FrozenSet<Type> ByThemselves = Measured.Values.SelectMany(types => types).ToFrozenSet();

    // PostgreSQL orders an enum by the order its labels were created in. MapEnum has them created in alphabetical order, so
    // x.Priority > Priority.Low over high, low, medium is true of medium alone (#720). Labels the model declares in the order of
    // the values are no exception (decided by the maintainer on 2026-12-27): for a type a database has already Npgsql writes nothing
    // that changes the order, so no model says which one that is.
    /// <inheritdoc />
    public override string? WhyNotOrdered(string storeType) => PgStrings.OrderOfTheLabels(storeType);
}
