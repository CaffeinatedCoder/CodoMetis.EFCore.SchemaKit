// NpgsqlCidr, and the parsers of a tsvector and a tsquery, which are the way to a value of either in a test.
#pragma warning disable CS0618

using System.Collections;
using System.Collections.Immutable;
using System.Data.Common;
using System.Linq.Expressions;
using System.Net;
using System.Net.NetworkInformation;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql.EntityFrameworkCore.PostgreSQL.Storage.Internal;
using Npgsql;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>
/// <see cref="ValueGrid" /> on PostgreSQL (#691): every store type of <see cref="TakenGrid" /> under each C# type
/// Npgsql maps to it, a condition under an index, an exclusion constraint and a row guard, and a
/// key that is an expression.
/// </summary>
internal sealed class PgValueGrid : ValueGrid.IProvider
{
    public static PgValueGrid Instance { get; } = new();

    /// <summary>The package's word, in <c>ValueGrid.txt</c>.</summary>
    public static string WrittenPath => PathOf("ValueGrid.txt");

    /// <summary>The server's, for each major <see cref="TakenGrid" /> keeps it of.</summary>
    public static string JudgedPath(int major) => PathOf($"ValueGrid.{major}.txt");

    private static string PathOf(string file) => Path.Combine(RepositoryLayout.Root, "test", "CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests", "Harness", file);

    private static readonly Type[] NarrowerThanAnInt = [typeof(byte), typeof(sbyte), typeof(short)];
    private static readonly Type[] NarrowerThanALong = [.. NarrowerThanAnInt, typeof(ushort), typeof(int), typeof(uint)];

    /// <summary>
    /// The arrays a type has by itself, where a model states no store type (#715): one whose elements can be null, one whose elements Npgsql
    /// converts, one of an enum in a type of its own and in its number, and the lists that stand for every collection, which are the array to Npgsql.
    /// </summary>
    private static readonly (string Store, Type Clr)[] ArraysByThemselves =
        [("smallint[]", typeof(short?[])), ("integer[]", typeof(int?[])), ("bigint[]", typeof(long?[])), ("numeric[]", typeof(decimal?[])), ("boolean[]", typeof(bool?[])), ("real[]", typeof(float?[])), ("double precision[]", typeof(double?[])),
         ("uuid[]", typeof(Guid?[])), ("date[]", typeof(DateOnly?[])), ("time without time zone[]", typeof(TimeOnly?[])), ("interval[]", typeof(TimeSpan?[])),
         ("timestamp without time zone[]", typeof(DateTime?[])), ("timestamp with time zone[]", typeof(DateTime?[])), ("timestamp with time zone[]", typeof(DateTimeOffset?[])),
         ("smallint[]", typeof(List<byte>)), ("smallint[]", typeof(byte?[])), ("smallint[]", typeof(sbyte[])), ("smallint[]", typeof(sbyte?[])), ("integer[]", typeof(ushort[])), ("integer[]", typeof(ushort?[])), ("bigint[]", typeof(uint[])), ("bigint[]", typeof(uint?[])),
         ("numeric(20,0)[]", typeof(ulong[])), ("numeric(20,0)[]", typeof(ulong?[])), ("character(1)[]", typeof(char[])), ("character(1)[]", typeof(char?[])), ("numeric[]", typeof(BigInteger[])), ("numeric[]", typeof(BigInteger?[])),
         ("text[]", typeof(Uri[])), ("inet[]", typeof(IPAddress[])), ("bytea[]", typeof(byte[][])), ("tstzmultirange", typeof(NpgsqlRange<DateTimeOffset>[])),
         ("priority[]", typeof(ValueGrid.Priority[])), ("integer[]", typeof(ValueGrid.Level[])), ("text[]", typeof(List<string>)), ("integer[]", typeof(List<int>))];

    /// <summary>
    /// Pairs Npgsql converts and the package refuses by default, since the column does not hold every value of the C# type (#715): 65536
    /// is 0 in a <c>smallint</c>, and a condition on it is true of the rows that hold 0. They are here to show it, and are the pairs of the grid that are on no list.
    /// </summary>
    private static readonly (string Store, Type Clr)[] Cut =
        [("smallint", typeof(int)), ("smallint", typeof(uint)), ("integer", typeof(long)), ("integer", typeof(decimal)), ("double precision", typeof(decimal)), ("real", typeof(decimal)), ("real", typeof(double)), ("bigint", typeof(double)), ("money", typeof(double)), ("money", typeof(float))];

    public static bool IsCut(ValueGrid.Column column) => Cut.Contains((column.Store, column.Clr));

    /// <summary>
    /// The columns <see cref="TakenGrid" /> has no line for. The store types a C# type has by default that are none of Npgsql's
    /// names, a <c>ulong</c>'s and a <c>char</c>'s; those with a precision; those Npgsql has a converter for that keeps every value,
    /// where a model states the store type alone (#715), an <c>int</c> in a <c>bigint</c>; the arrays; and
    /// two enum types, which a model names.
    /// </summary>
    private static readonly (string Store, Type Clr)[] OfTheirOwn =
        [("smallint", typeof(sbyte)), ("integer", typeof(ushort)), ("numeric(20,0)", typeof(ulong)), ("character(1)", typeof(char)),
         ("timestamp(0) without time zone", typeof(DateTime)), ("time(0) without time zone", typeof(TimeOnly)), ("interval(0)", typeof(TimeSpan)),
         ("timestamp(3) with time zone", typeof(DateTime)), ("timestamp(3) with time zone", typeof(DateTimeOffset)), ("time(3) with time zone", typeof(DateTimeOffset)), ("bit varying(6)", typeof(BitArray)),
         .. NarrowerThanAnInt.Select(clr => ("integer", clr)),
         .. NarrowerThanALong.Select(clr => ("bigint", clr)),
         .. NarrowerThanALong.Append(typeof(long)).SelectMany(clr => new[] { ("numeric", clr), ("numeric(10,2)", clr) }),
         // As many numbers as the column has, the upper half of them below zero there: each is one, and no order is taken.
         ("smallint", typeof(ushort)), ("integer", typeof(uint)), ("bigint", typeof(ulong)),
         ("double precision", typeof(float)),
         ("smallint", typeof(bool)), ("integer", typeof(bool)), ("text", typeof(bool)), ("character varying(50)", typeof(bool)),
         ("text", typeof(Guid)), ("character varying(50)", typeof(Guid)),
         ("smallint[]", typeof(short[])), ("numeric[]", typeof(decimal[])), ("boolean[]", typeof(bool[])), ("real[]", typeof(float[])), ("double precision[]", typeof(double[])), ("character varying[]", typeof(string[])),
         ("date[]", typeof(DateOnly[])), ("time without time zone[]", typeof(TimeOnly[])), ("interval[]", typeof(TimeSpan[])),
         ("timestamp without time zone[]", typeof(DateTime[])), ("timestamp with time zone[]", typeof(DateTime[])), ("timestamp with time zone[]", typeof(DateTimeOffset[])),
         ("priority", typeof(ValueGrid.Priority)), ("grade", typeof(ValueGrid.Grade)), .. ArraysByThemselves, .. Cut];

    /// <summary>
    /// Columns under another name of their type (#715), each of which the servers have to say the very same of as of the column under its own name:
    /// an extension in a schema of its own, <c>pg_catalog</c>, and a name in quotes.
    /// </summary>
    private static readonly (string Store, string Own, Type Clr)[] UnderAnotherName =
        [("ext.ltree", "ltree", typeof(string)), ("ext.ltree", "ltree", typeof(LTree)), ("public.citext", "citext", typeof(string)), ("pg_catalog.jsonb", "jsonb", typeof(string)), ("\"jsonb\"", "jsonb", typeof(string)),
         ("pg_catalog.interval", "interval", typeof(TimeSpan)), ("pg_catalog.money", "money", typeof(decimal)), ("pg_catalog.varchar(50)", "character varying(50)", typeof(string))];

    /// <summary>The types of the grid's own making: a consumer's type of the same name is another.</summary>
    public static bool IsOfItsOwn(ValueGrid.Column column) => column.Store is "mood" or "note" or "pair" || column.Clr.IsEnum || column.Clr.GetElementType() is { IsEnum: true };

    /// <summary>What Npgsql maps and the grid leaves out, each with its reason.</summary>
    public static readonly (string Store, Type? Clr, string Reason)[] LeftOut =
    [
        ("hstore", typeof(ImmutableDictionary<string, string>), "It hands out its pairs in another order in each process, so a value of one is refused inside Sql.Unchecked too (#771, HashOrderTests)."),
        ("cidr", typeof(NpgsqlCidr), "Obsolete in Npgsql, for IPNetwork."),
        ("lo", null, "A name of an extension the server's own image does not bring, for an oid."),
        ("regtype", null, "The number of an entry of the catalog, as an oid is, and another for each database."),
        ("regconfig", null, "The same."),
        ("regdictionary", null, "The same."),
        ("tid", null, "The place of a row in its table, which no column of a model holds."),
    ];

    /// <summary>The names Npgsql has for a type beside the one the server gives it.</summary>
    public static readonly Dictionary<string, string> Aliases = new()
    {
        ["int2"] = "smallint", ["int4"] = "integer", ["int"] = "integer", ["int8"] = "bigint", ["float4"] = "real", ["float8"] = "double precision", ["decimal"] = "numeric", ["bool"] = "boolean",
        ["varchar"] = "character varying", ["varbit"] = "bit varying", ["time"] = "time without time zone", ["timetz"] = "time with time zone",
        ["timestamp"] = "timestamp without time zone", ["timestamptz"] = "timestamp with time zone",
    };

    /// <summary>What Npgsql's mapping source has for each store type: the C# types it maps without a converter.</summary>
    public static readonly Lazy<Dictionary<string, Type[]>> Mapped = new(() =>
    {
        using var context = Of(_ => { }, null);
        var source = context.GetService<IRelationalTypeMappingSource>();
        var stores = typeof(NpgsqlTypeMappingSource).GetProperty("StoreTypeMappings", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(source)!;
        return ((IReadOnlyDictionary<string, RelationalTypeMapping[]>)stores)
            .ToDictionary(store => store.Key, store => store.Value.Select(mapping => mapping.ClrType).Where(type => type.IsVisible && type.Name != "JsonTypePlaceholder").Distinct().ToArray());
    });

    public static readonly Lazy<IReadOnlyList<ValueGrid.Column>> Columns = new(() =>
    {
        var own = OfTheirOwnName();
        return [.. own, .. UnderAnotherName.Select(other => own.Single(column => column.Store == other.Own && column.Clr == other.Clr).Named(other.Store))];
    });

    private static List<ValueGrid.Column> OfTheirOwnName() =>
        [.. TakenGrid.Types.SelectMany(type => (Mapped.Value.GetValueOrDefault(Unfaceted(type.Type)) ?? []).Prepend(type.Clr).Distinct()
                .Where(clr => !LeftOut.Any(left => left.Store == Unfaceted(type.Type) && left.Clr == clr))
                .Select(clr => (type.Type, clr)))
            .Concat(OfTheirOwn)
            .Select(pair => ValueGrid.Column.Of(pair.Item1, pair.Item2, [.. ValuesOf(pair.Item1, pair.Item2)]))];

    // The names of the catalog, where it has another than PostgreSQL's own word for the type.
    private static readonly Dictionary<string, string> InTheCatalog = new()
    {
        ["smallint"] = "int2", ["integer"] = "int4", ["bigint"] = "int8", ["real"] = "float4", ["double precision"] = "float8", ["boolean"] = "bool", ["character varying"] = "varchar", ["character"] = "bpchar",
        ["bit varying"] = "varbit", ["time without time zone"] = "time", ["time with time zone"] = "timetz", ["timestamp without time zone"] = "timestamp", ["timestamp with time zone"] = "timestamptz",
    };

    /// <summary>
    /// A column's store type by its other names (#715): the catalog's, that one in quotes, and with its schema, <c>pg_catalog</c> or, for a type an
    /// extension brings, one of its own. None for a type of the grid's own making.
    /// </summary>
    public static IEnumerable<string> OtherNames(ValueGrid.Column column)
    {
        if (IsOfItsOwn(column)) yield break;

        var isArray = column.Store.EndsWith("[]", StringComparison.Ordinal);
        var name = Unfaceted(isArray ? column.Store[..^2] : column.Store).Replace("  ", " ", StringComparison.Ordinal);
        var behind = Regex.Match(column.Store, @"\(.*\)").Value + (isArray ? "[]" : "");
        if (InTheCatalog.TryGetValue(name, out var another)) yield return (name = another) + behind;

        // In capitals it is the type to the server, and to a mapping that asks by the text of the name maybe not.
        yield return name.ToUpperInvariant() + behind;

        // Npgsql knows neither, so the one stands for the other.
        if (column.Name.Length % 2 == 0) yield return $"\"{name}\"{behind}";
        else yield return $"{(name is "citext" or "hstore" or "ltree" or "lquery" or "ltxtquery" or "cube" or "seg" ? "ext" : "pg_catalog")}.{name}{behind}";
    }

    /// <summary>numeric for numeric(10,2).</summary>
    public static string Unfaceted(string store) => Regex.Replace(store, @"\(.*\)", "");

    // ── The values ──

    public static IEnumerable<object> ValuesOf(string store, Type clr)
    {
        if (clr == typeof(string)) return TextsOf(store);
        if (clr == typeof(DateTime))
            return ValueGrid.ValuesOf(clr).Cast<DateTime>().Select(moment => (object)DateTime.SpecifyKind(moment, store is "timestamp with time zone" or "timestamp(3) with time zone" ? DateTimeKind.Utc : DateTimeKind.Unspecified));
        if (store is "time with time zone" or "time(3) with time zone")
            return [.. new[] { TimeSpan.Zero, new TimeSpan(2, 3, 4), new TimeSpan(2, 3, 4) + TimeSpan.FromTicks(1234567), new TimeSpan(2, 3, 4) + TimeSpan.FromTicks(1234560), new TimeSpan(2, 3, 4) + TimeSpan.FromTicks(1234570) }
                .SelectMany(time => new[] { TimeSpan.Zero, TimeSpan.FromHours(2) }.Select(offset => (object)new DateTimeOffset(new DateTime(1, 1, 2) + time, offset))), new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), new DateTimeOffset(1, 1, 2, 0, 3, 4, TimeSpan.Zero)];
        if (clr == typeof(decimal))
            return [.. ValueGrid.ValuesOf(clr), .. store switch
            {
                "money"         => new object[] { 92233720368547758.07m, -92233720368547758.08m, 92233720368547758.08m },
                "numeric(10,2)" => [99999999.99m, -99999999.99m, 100000000m],
                // A float has no 16777217, and saves the number beside it.
                "real"          => [decimal.MaxValue, decimal.MinValue, 0.0000000000000000000000000001m, 16777217m],
                _               => [decimal.MaxValue, decimal.MinValue, 0.0000000000000000000000000001m],
            }];
        if (clr == typeof(BigInteger)) return [BigInteger.Zero, new BigInteger(-5), BigInteger.Pow(10, 30)];
        if (clr == typeof(BitArray))
            return [.. new[] { "0101", "1111", "0000" }.Concat(store is "bit(4)" ? ["01011", "101"] : ["", "101"]).Select(bits => (object)new BitArray([.. bits.Select(bit => bit is '1')]))];
        if (clr == typeof(IPAddress)) return [IPAddress.Parse("10.0.0.1"), IPAddress.Parse("::1"), IPAddress.Any];
        if (clr == typeof(NpgsqlInet)) return [new NpgsqlInet("10.0.0.1/8"), new NpgsqlInet("10.0.0.1"), new NpgsqlInet("::1/64")];
        if (clr == typeof(IPNetwork)) return [IPNetwork.Parse("10.0.0.0/8"), IPNetwork.Parse("0.0.0.0/0"), IPNetwork.Parse("fe80::/10")];
        if (clr == typeof(PhysicalAddress)) return [PhysicalAddress.Parse("08002B010203"), PhysicalAddress.Parse("08002B0102030405"), PhysicalAddress.Parse("000000000000")];

        // The last of each shape is as large as the first and in another place.
        if (clr == typeof(NpgsqlPoint)) return [new NpgsqlPoint(0, 0), new NpgsqlPoint(-1.5, 0.1), new NpgsqlPoint(double.PositiveInfinity, 1)];
        if (clr == typeof(NpgsqlLine)) return [new NpgsqlLine(1, 0, 0), new NpgsqlLine(-1.5, 0.1, -2)];
        if (clr == typeof(NpgsqlLSeg)) return [new NpgsqlLSeg(0, 0, 1, 1), new NpgsqlLSeg(-1.5, 0.1, 2, -3), new NpgsqlLSeg(1, 1, 2, 2)];
        if (clr == typeof(NpgsqlBox)) return [new NpgsqlBox(1, 1, 0, 0), new NpgsqlBox(0.1, 2, -3, -1.5), new NpgsqlBox(2, 2, 1, 1)];
        if (clr == typeof(NpgsqlPath)) return [new NpgsqlPath([new(0, 0), new(1, 1)], open: true), new NpgsqlPath([new(0, 0), new(-1.5, 0.1)], open: false)];
        if (clr == typeof(NpgsqlPolygon)) return [new NpgsqlPolygon(new NpgsqlPoint(0, 0), new NpgsqlPoint(1, 1), new NpgsqlPoint(1, 0)), new NpgsqlPolygon(new NpgsqlPoint(-1.5, 0.1), new NpgsqlPoint(2, 2))];
        if (clr == typeof(NpgsqlCircle)) return [new NpgsqlCircle(0, 0, 1), new NpgsqlCircle(-1.5, 0.1, 2.5), new NpgsqlCircle(5, 5, 1)];
        if (clr == typeof(NpgsqlTsVector)) return [NpgsqlTsVector.Parse("'cat' 'dog':2"), NpgsqlTsVector.Parse("'it''s':1A"), NpgsqlTsVector.Parse("")];
        if (clr == typeof(NpgsqlTsQuery)) return [NpgsqlTsQuery.Parse("'cat' & 'dog'"), NpgsqlTsQuery.Parse("'it''s' | !'a'")];
        if (clr == typeof(NpgsqlLogSequenceNumber)) return [new NpgsqlLogSequenceNumber(0), new NpgsqlLogSequenceNumber(5), new NpgsqlLogSequenceNumber(ulong.MaxValue)];
        if (clr == typeof(LTree)) return [new LTree("a.b"), new LTree("a"), new LTree("")];
        if (clr == typeof(NpgsqlCube)) return [new NpgsqlCube(1), new NpgsqlCube([-1.5, 0.1], [2, 3])];
        if (clr == typeof(Dictionary<string, string>))
            return [new Dictionary<string, string>(), new Dictionary<string, string> { ["a"] = "1", ["b"] = "it's" }, new Dictionary<string, string> { ["a"] = null!, ["\"q\""] = "\\" }];
        if (clr == typeof(JsonDocument)) return [.. Json.Select(text => (object)JsonDocument.Parse(text))];
        if (clr == typeof(JsonElement)) return [.. Json.Select(text => (object)JsonDocument.Parse(text).RootElement)];

        if (clr == typeof(NpgsqlRange<int>)) return Ranges(-5, 5, int.MinValue);
        if (clr == typeof(NpgsqlRange<long>)) return Ranges(-5L, 5L, long.MinValue);
        if (clr == typeof(NpgsqlRange<decimal>)) return Ranges(-5.5m, 5.25m, -100m);
        if (clr == typeof(NpgsqlRange<DateOnly>)) return Ranges(new DateOnly(2026, 1, 2), new DateOnly(2026, 2, 1), new DateOnly(1753, 1, 1));
        if (clr == typeof(NpgsqlRange<DateTimeOffset>)) return Ranges(new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 2, 1, 3, 4, 5, TimeSpan.Zero), new DateTimeOffset(1753, 1, 1, 0, 0, 0, TimeSpan.Zero));
        if (clr == typeof(NpgsqlRange<DateTime>))
        {
            var kind = store is "tstzrange" ? DateTimeKind.Utc : DateTimeKind.Unspecified;
            return Ranges(new DateTime(2026, 1, 2, 0, 0, 0, kind), new DateTime(2026, 2, 1, store is "daterange" ? 0 : 3, 4, 5, kind).AddTicks(store is "daterange" ? 0 : 1234567), new DateTime(1753, 1, 1, 0, 0, 0, kind));
        }

        // A list of each: none, one and two.
        if (clr.IsGenericType && clr.GetGenericTypeDefinition() == typeof(List<>))
            return ValuesOf(store, clr.GetGenericArguments()[0].MakeArrayType()).Select(array => Activator.CreateInstance(clr, array)!);
        if (clr == typeof(Uri)) return [new Uri("https://a.example/"), new Uri("https://a.example/it's?b=\\"), new Uri("relative", UriKind.Relative)];
        if (clr.IsArray && (clr != typeof(byte[]) || store is "smallint[]"))
        {
            // One whose elements can be null has a null between the two.
            if (Nullable.GetUnderlyingType(clr.GetElementType()!) is { } underlying)
                return ValuesOf(store, underlying.MakeArrayType()).Cast<Array>().Select(array =>
                {
                    var some = array.Cast<object?>().ToList();
                    if (some.Count == 2) some.Insert(1, null);
                    var held = Array.CreateInstance(clr.GetElementType()!, some.Count);
                    for (var i = 0; i < some.Count; i++) held.SetValue(some[i], i);
                    return (object)held;
                });

            var element = clr.GetElementType()!;
            var many = ValuesOf(store.EndsWith("[]", StringComparison.Ordinal) ? store[..^2] : store.Replace("multirange", "range", StringComparison.Ordinal), element).ToList();
            return new[] { many[..0], many[..1], [many[0], many[^1]] }.Select(some =>
            {
                var array = Array.CreateInstance(element, some.Count);
                for (var i = 0; i < some.Count; i++) array.SetValue(some[i], i);
                return (object)array;
            });
        }

        // The first number a narrower column has another for, 0.
        if (store is "smallint" && clr == typeof(int)) return [.. ValueGrid.ValuesOf(clr), 65536];
        if (store is "smallint" && clr == typeof(uint)) return [.. ValueGrid.ValuesOf(clr), 65536u];
        if (store is "integer" && clr == typeof(long)) return [.. ValueGrid.ValuesOf(clr), 4294967296L];
        return ValueGrid.ValuesOf(clr);
    }

    private static readonly string[] Json = ["{\"a\": 1}", "1", "\"it's\"", "[1, null]"];

    // One range closed, one open at the end, one of all there is, an empty one and one that begins at an end of its type.
    private static IEnumerable<object> Ranges<T>(T from, T to, T least)
        => [new NpgsqlRange<T>(from, to), new NpgsqlRange<T>(from, true, to, false), new NpgsqlRange<T>(from, true, false, default, false, true), new NpgsqlRange<T>(default, false, true, default, false, true), NpgsqlRange<T>.Empty, new NpgsqlRange<T>(least, true, from, false)];

    // What each type of text reads, and an empty and a quoted text, which most of them do not.
    private static IEnumerable<object> TextsOf(string store) => store switch
    {
        "json" or "jsonb"       => [.. Json, "{\"a\":1}", "", "it's"],
        "xml"                   => ["<a/>", "<a b=\"it's\"/>", "text", "", "<a"],
        "jsonpath"              => ["$.\"a\"", "$.\"it's\"", "$.a", "", "it's"],
        "ltree"                 => ["a.b", "a", "", "it's"],
        "lquery"                => ["a.b", "a.*", "", "it's"],
        "ltxtquery"             => ["a & b", "a", "", "it's"],
        "seg"                   => ["1 .. 2", "3", "3.0", "", "it's"],
        "mood"                  => ["a", "b", "", "it's"],
        "pair"                  => ["(1,2)", "(,)", "", "it's"],
        "character varying(50)" => [.. ValueGrid.Texts, new string('x', 50), new string('x', 51)],
        "character(5)"          => [.. ValueGrid.Texts, "abcde", "abcdef"],
        "name"                  => [.. ValueGrid.Texts, new string('x', 63), new string('x', 64)],
        _                       => ValueGrid.Texts,
    };

    // ── The declarations ──

    public IReadOnlyList<string> Conditions => ["index", "exclusion", "guard"];
    public IReadOnlyList<string> KeysOf => ["index"];
    public IReadOnlyList<Type> Strings => [typeof(PgStrings), typeof(KeyTarget).Assembly.GetType("CodoMetis.EFCore.SchemaKit.Infrastructure.Internal.SchemaKitStrings", throwOnError: true)!];

    public Action<EntityTypeBuilder> Declare(ValueGrid.Column column, ValueGrid.Cell cell, LambdaExpression lambda, string kind, string name)
    {
        IPostgresObject declared;
        if (cell.IsKey)
        {
            declared = new PgIndex.BTree([new BTreeKey(KeyTarget.Of(lambda, PgSchema.Spelling))]) { Name = name };
        }
        else
        {
            var where = column.Where(lambda, new Factory());
            declared = kind switch
            {
                "index"     => new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Id"))]) { Where = where, Name = name },
                "exclusion" => new PgExclusion.Gist([new ExclusionElement(new KeyTarget.Column("During"), ExclusionOperator.Overlaps)]) { Where = where, Name = name },
                "guard"     => new PgRowConstraint.DeleteGuard(name) { When = where },
                _           => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
            };
        }

        return row => row.DeclarePostgresUnchecked([declared]);
    }

    private sealed class Factory : ValueGrid.IFactory
    {
        public Predicate Where<TRow>(Expression<Func<TRow, bool>> condition) where TRow : class => PgSchema.Where(condition).Predicate;
    }

    public EntityTypeBuilder Configure(ValueGrid.Column column, ModelBuilder modelBuilder)
    {
        modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
        var row = column.Configure(modelBuilder);
        row.Property<NpgsqlRange<DateOnly>>("During");
        return row;
    }

    /// <summary>The same with the types of the NodaTime plugin, for what is on no list (#715).</summary>
    public static PgValueGrid WithNodaTime { get; } = new() { _withNodaTime = true };

    private bool _withNodaTime;

    public DbContext Context(Action<ModelBuilder> build) => Of(build, null, _withNodaTime);

    public string? NameIn(string statement) => Regex.Match(statement, @"(?:INDEX|CONSTRAINT|TRIGGER) (o\d+) ") is { Success: true } match ? match.Groups[1].Value : null;

    public string TextIn(string statement)
    {
        var text = statement.Trim().TrimEnd(';');
        if (text.Contains(" WHEN (", StringComparison.Ordinal))
        {
            var from = text.IndexOf(" WHEN (", StringComparison.Ordinal) + 7;
            return text[from..text.LastIndexOf(") EXECUTE FUNCTION", StringComparison.Ordinal)].Replace("OLD.\"", "\"", StringComparison.Ordinal);
        }

        if (text.IndexOf(" WHERE ", StringComparison.Ordinal) is >= 0 and var where)
        {
            var condition = text[(where + 7)..];
            return text.Contains("EXCLUDE", StringComparison.Ordinal) ? condition[1..^1] : condition;
        }

        var key = text[(text.IndexOf('(', StringComparison.Ordinal) + 1)..^1];
        return key.StartsWith("((", StringComparison.Ordinal) && key.EndsWith("))", StringComparison.Ordinal) ? key[1..^1] : key;
    }

    /// <summary>A context wired as a consumer wires one, on the connection where there is one.</summary>
    public static DbContext Of(Action<ModelBuilder> build, DbConnection? connection, bool withNodaTime = false)
    {
        var options = new DbContextOptionsBuilder<Rows>()
            .ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .ReplaceService<IModelCacheKeyFactory, PerContext>();
        options = connection is null ? options.UseNpgsql("Host=nowhere", Wired) : options.UseNpgsql(connection, Wired);
        return new Rows(options.Options, build);

        void Wired(Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder o)
        {
            if (withNodaTime) o.UseNodaTime();
            o.MapEnum<ValueGrid.Priority>("priority").MapEnum<ValueGrid.Grade>("grade").UseSchemaKit();
        }
    }

    private sealed class Rows(DbContextOptions<Rows> options, Action<ModelBuilder> build) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => build(modelBuilder);
    }

    /// <summary>The driver has to know an enum type as well, to read and to write its values.</summary>
    public static NpgsqlDataSource WithEnums(string connectionString, bool withNodaTime = false)
    {
        var source = new NpgsqlDataSourceBuilder(connectionString);
        if (withNodaTime) source.UseNodaTime();
        source.MapEnum<ValueGrid.Priority>("priority");
        source.MapEnum<ValueGrid.Grade>("grade");
        return source.Build();
    }

    /// <summary>Each context has a model of its own.</summary>
    private sealed class PerContext : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.ContextId.InstanceId, designTime);
    }
}
