using System.Collections;
using System.Collections.Frozen;
using System.Net;
using System.Net.NetworkInformation;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

// The pairs of a store type and a C# type whose values and operands somebody has asked PostgreSQL 16 and 18 about, and the order of an
// enum type (#715, #720).
internal sealed partial class NpgsqlSpelling
{
    // The columns of the value grid, and no other: Each_pair_on_the_list_is_a_column_of_the_grid_and_each_column_is_on_it holds the two
    // to each other, so a line here is a line there first, with the servers' word. A type is here by the server's own name, with
    // any length, precision and scale: the grid has each with one. An array is here without them alone, since Npgsql's literal
    // of a numeric(10,2)[] is cast to that and cut.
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
        ["tstzmultirange"] = [typeof(NpgsqlRange<DateTime>[])],
        ["hstore"] = [typeof(Dictionary<string, string>)],
        ["ltree"] = [typeof(LTree), typeof(string)],
        ["lquery"] = [typeof(string)],
        ["ltxtquery"] = [typeof(string)],
        ["cube"] = [typeof(NpgsqlCube)],
        ["seg"] = [typeof(string)],

        ["integer[]"] = [typeof(int[])],
        ["bigint[]"] = [typeof(long[])],
        ["ltree[]"] = [typeof(LTree[])],
        ["text[]"] = [typeof(string[])],
        ["citext[]"] = [typeof(string[])],
        ["uuid[]"] = [typeof(Guid[])],
        ["daterange[]"] = [typeof(NpgsqlRange<DateOnly>[])],
        ["point[]"] = [typeof(NpgsqlPoint[])],
        ["json[]"] = [typeof(string[])],
        ["smallint[]"] = [typeof(short[])],
        ["numeric[]"] = [typeof(decimal[])],
        ["boolean[]"] = [typeof(bool[])],
        ["real[]"] = [typeof(float[])],
        ["double precision[]"] = [typeof(double[])],
        ["character varying[]"] = [typeof(string[])],
        ["date[]"] = [typeof(DateOnly[])],
        ["time without time zone[]"] = [typeof(TimeOnly[])],
        ["interval[]"] = [typeof(TimeSpan[])],
        ["timestamp without time zone[]"] = [typeof(DateTime[])],
        ["timestamp with time zone[]"] = [typeof(DateTime[]), typeof(DateTimeOffset[])],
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
        ["timestamp without time zone[]"] = [typeof(DateTime[])],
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
        => column.StoreType is { } storeType
           && (column.Type.IsEnum
                   ? PgKeyTypes.NameOf(storeType) is not ("json" or "jsonb")
                   : PgKeyTypes.NameWithArrayOf(storeType) is { } name && Measured.TryGetValue(name, out var types) && types.Contains(column.Type)
                     && (PgKeyTypes.IsBare(storeType) || !(UnderTheBareNameAlone.GetValueOrDefault(name) ?? []).Contains(column.Type)));

    // PostgreSQL orders an enum by the order its labels were created in. MapEnum has them created in alphabetical order, so
    // x.Priority > Priority.Low over high, low, medium is true of medium alone (#720). The label of each value is in its literal,
    // 'low'::priority, and the order of the labels in the model, which is what the migration creates.
    /// <inheritdoc />
    public override string? WhyNotOrdered(IReadOnlyModel model, string storeType, IReadOnlyList<string> values)
    {
        List<string?> labels = [.. values.Select(value => Label().Match(value) is { Success: true } label ? label.Groups["label"].Value.Replace("''", "'", StringComparison.Ordinal) : null)];
        if (labels.Contains(null) || PgKeyTypes.EnumOf(model, storeType) is not { } declared)
            return PgStrings.EnumOfAnUnknownOrder(storeType);

        List<int> places = [.. labels.Select(label => declared.Labels.ToList().IndexOf(label!))];
        return places.Contains(-1)                                  ? PgStrings.EnumOfAnUnknownOrder(storeType)
             : places.Zip(places.Skip(1)).All(two => two.First < two.Second) ? null
             :                                                        PgStrings.EnumOrderedOtherwise(declared.Schema, declared.Name, declared.Labels, labels!);
    }

    [GeneratedRegex("\\A'(?<label>(?:[^']|'')*)'::", RegexOptions.CultureInvariant)]
    private static partial Regex Label();
}
