using System.Collections;
using System.Data.Common;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.SqlServer.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.SqlServer.Storage.Internal;
using Microsoft.EntityFrameworkCore.Storage;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

/// <summary>
/// <see cref="ValueGrid" /> on SQL Server (#691): every store type of <see cref="TakenGrid" /> under each C# type EF
/// Core maps to it, as the condition of a nonclustered index. A key is a property there and no expression.
/// </summary>
internal sealed class SqlServerValueGrid : ValueGrid.IProvider
{
    public static SqlServerValueGrid Instance { get; } = new();

    /// <summary>The package's word, in <c>ValueGrid.txt</c>.</summary>
    public static string WrittenPath => PathOf("ValueGrid.txt");

    /// <summary>The word of SQL Server 2022.</summary>
    public static string JudgedPath => PathOf("ValueGrid.2022.txt");

    private static string PathOf(string file) => Path.Combine(RepositoryLayout.Root, "test", "CodoMetis.EFCore.SchemaKit.SqlServer.Tests", "Harness", file);

    private static readonly Type[] NarrowerThanAnInt = [typeof(byte), typeof(sbyte), typeof(short)];
    private static readonly Type[] NarrowerThanALong = [.. NarrowerThanAnInt, typeof(ushort), typeof(int)];

    /// <summary>
    /// Pairs EF Core converts and the package refuses by default, since the column does not hold every value of the C# type (#715): 256 is 0 in a
    /// <c>tinyint</c>. They are here to show it, and are the pairs of the grid that are on no list.
    /// </summary>
    private static readonly (string Store, Type Clr)[] Cut =
        [("tinyint", typeof(short)), ("tinyint", typeof(int)), ("smallint", typeof(int)), ("smallint", typeof(uint)), ("int", typeof(long)),
         ("int", typeof(decimal)), ("float", typeof(decimal)), ("real", typeof(decimal)), ("real", typeof(double)), ("bigint", typeof(double)), ("money", typeof(double)), ("money", typeof(float))];

    public static bool IsCut(ValueGrid.Column column) => Cut.Contains((column.Store, column.Clr));

    /// <summary>Columns under another name of their type (#715), each of which the server has to say the very same of as of the column under its own name.</summary>
    private static readonly (string Store, string Own, Type Clr)[] UnderAnotherName =
        [("[varchar](10)", "varchar(10)", typeof(string)), ("sys.nvarchar(50)", "nvarchar(50)", typeof(string)), ("[sys].[money]", "money", typeof(decimal)), ("\"decimal\"(18,2)", "decimal(18,2)", typeof(decimal))];

    /// <summary>
    /// The store types the C# types without one of their own have; three that hold no fraction of a second, to which EF Core cuts the literal; and those
    /// EF Core has a converter for that keeps every value, where a model states the store type alone (#715), an <c>int</c> in a <c>bigint</c>.
    /// </summary>
    private static readonly (string Store, Type Clr)[] OfTheirOwn =
        [("smallint", typeof(sbyte)), ("int", typeof(ushort)), ("bigint", typeof(uint)), ("decimal(20,0)", typeof(ulong)), ("nvarchar(1)", typeof(char)),
         ("datetime2(0)", typeof(DateTime)), ("datetimeoffset(0)", typeof(DateTimeOffset)), ("time(0)", typeof(TimeOnly)), ("time(0)", typeof(TimeSpan)),
         ("smallint", typeof(byte)), .. NarrowerThanAnInt.Select(clr => ("int", clr)), .. NarrowerThanALong.Select(clr => ("bigint", clr)),
         .. NarrowerThanALong.Concat([typeof(uint), typeof(long)]).SelectMany(clr => new[] { ("decimal(18,2)", clr), ("decimal(18,0)", clr) }), ("decimal(18,0)", typeof(decimal)),
         // As many numbers as the column has, some of them others there: each is one, and no order is taken.
         ("tinyint", typeof(sbyte)), ("smallint", typeof(ushort)), ("int", typeof(uint)), ("bigint", typeof(ulong)),
         ("float", typeof(float)),
         ("tinyint", typeof(bool)), ("smallint", typeof(bool)), ("int", typeof(bool)), ("char(1)", typeof(bool)), ("varchar(10)", typeof(bool)),
         ("char(36)", typeof(Guid)), ("varchar(50)", typeof(Guid)), ("nvarchar(50)", typeof(Guid)), .. Cut];

    /// <summary>What EF Core maps and the grid leaves out, each with its reason.</summary>
    public static readonly (string Store, Type? Clr, string Reason)[] LeftOut =
    [
        ("json", null, "SQL Server 2022 does not have it."),
        ("vector", null, "The same."),
        ("rowversion", null, "The server writes the column, so no row holds a value of the grid's."),
    ];

    /// <summary>The names EF Core has for a type beside the one the server gives it.</summary>
    public static readonly Dictionary<string, string> Aliases = new()
    {
        ["binary varying"] = "varbinary", ["char varying"] = "varchar", ["char varying(max)"] = "varchar(max)", ["character varying"] = "varchar", ["character varying(max)"] = "varchar(max)",
        ["character"] = "char", ["dec"] = "decimal", ["numeric"] = "decimal", ["double precision"] = "float", ["national char varying"] = "nvarchar", ["national char varying(max)"] = "nvarchar(max)",
        ["national character varying"] = "nvarchar", ["national character varying(max)"] = "nvarchar(max)", ["national character"] = "nchar", ["timestamp"] = "rowversion",
    };

    /// <summary>What EF Core's mapping source has for each store type: the C# types it maps without a converter.</summary>
    public static readonly Lazy<Dictionary<string, Type[]>> Mapped = new(() =>
    {
        using var context = Of(_ => { }, null);
        var source = context.GetService<IRelationalTypeMappingSource>();
        var stores = (IDictionary)typeof(SqlServerTypeMappingSource).GetField("_storeTypeMappings", BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(source)!;
        return stores.Keys.Cast<string>().ToDictionary(store => store, store => ((RelationalTypeMapping[])stores[store]!).Select(mapping => mapping.ClrType).Distinct().ToArray());
    });

    public static readonly Lazy<IReadOnlyList<ValueGrid.Column>> Columns = new(() =>
    {
        var own = OfTheirOwnName();
        return [.. own, .. UnderAnotherName.Select(other => own.Single(column => column.Store == other.Own && column.Clr == other.Clr).Named(other.Store))];
    });

    private static List<ValueGrid.Column> OfTheirOwnName() =>
        [.. TakenGrid.Types.SelectMany(type => (Mapped.Value.GetValueOrDefault(Unfaceted(type.Type)) ?? []).Prepend(type.Clr).Distinct()
                .Where(_ => !LeftOut.Any(left => left.Store == type.Type)).Select(clr => (type.Type, clr)))
            .Concat(OfTheirOwn)
            .Select(pair => ValueGrid.Column.Of(pair.Item1, pair.Item2, [.. ValuesOf(pair.Item1, pair.Item2)]))];

    /// <summary>A column's store type by its other names (#715): in brackets, in quotes, and with the schema the server's own types are in.</summary>
    public static IEnumerable<string> OtherNames(ValueGrid.Column column)
    {
        var behind = Regex.Match(column.Store, @"\(.*\)").Value;
        var name = column.Store[..^behind.Length];

        // In capitals it is the type to the server, and to a mapping that asks by the text of the name maybe not.
        yield return name.ToUpperInvariant() + behind;
        yield return $"[{name}]{behind}";
        yield return $"\"{name}\"{behind}";
        yield return $"sys.{name}{behind}";
    }

    /// <summary>decimal for decimal(18,2), and varchar(max) for itself.</summary>
    public static string Unfaceted(string store) => Regex.Replace(store, @"\([0-9,]+\)", "");

    public static IEnumerable<object> ValuesOf(string store, Type clr)
    {
        if (clr == typeof(object)) return [5, "abc", 5.5m, true, new DateTime(2026, 1, 2)];
        if (clr == typeof(string))
            return store switch
            {
                "xml"                                                              => ["<a/>", "<a b=\"it's\"/>", "text", "", "<a"],
                "nvarchar(50)"                                                     => [.. ValueGrid.Texts, new string('x', 50), new string('x', 51)],
                "char(10)" or "nchar(10)" or "varchar(10)"                         => [.. ValueGrid.Texts, new string('x', 10), new string('x', 11)],
                _                                                                  => ValueGrid.Texts,
            };
        if (clr == typeof(decimal))
            return [.. ValueGrid.ValuesOf(clr), .. store switch
            {
                "money"      => new object[] { 922337203685477.5807m, -922337203685477.5808m, 922337203685477.5808m },
                "smallmoney" => [214748.3647m, -214748.3648m, 214748.3648m],
                _            => [9999999999999999.99m, -9999999999999999.99m, 10000000000000000m],
            }];

        // datetime counts three hundredths of a second, and smalldatetime minutes: a time each holds, and its neighbours.
        if (clr == typeof(DateTime))
            return [.. ValueGrid.ValuesOf(clr), new DateTime(2026, 1, 2, 3, 4, 5, 3), new DateTime(2026, 1, 2, 3, 4, 5, 4), new DateTime(2026, 1, 2, 3, 4, 0), new DateTime(1900, 1, 1), new DateTime(2079, 6, 6)];
        // The first number a narrower column has another for, 0.
        if (store is "tinyint" && clr == typeof(short)) return [.. ValueGrid.ValuesOf(clr), (short)256];
        if (store is "tinyint" && clr == typeof(int)) return [.. ValueGrid.ValuesOf(clr), 256];
        if (store is "smallint" && clr == typeof(int)) return [.. ValueGrid.ValuesOf(clr), 65536];
        if (store is "smallint" && clr == typeof(uint)) return [.. ValueGrid.ValuesOf(clr), 65536u];
        if (store is "int" && clr == typeof(long)) return [.. ValueGrid.ValuesOf(clr), 4294967296L];
        if (store is "hierarchyid") return [new byte[] { 0x58 }, new byte[] { 0x5A, 0xC0 }, Array.Empty<byte>()];
        if (store is "geography" or "geometry")
            return [Convert.FromHexString((store is "geography" ? "E6100000" : "00000000") + "010C" + "0000000000000000" + "0000000000000000"), Convert.FromHexString((store is "geography" ? "E6100000" : "00000000") + "010C" + "000000000000F03F" + "0000000000000040")];
        if (store is "binary(10)") return [.. ValueGrid.ValuesOf(clr), Convert.FromHexString("01020304050607080910"), Convert.FromHexString("0102030405060708091011")];
        return ValueGrid.ValuesOf(clr);
    }

    // ── The declarations ──

    public IReadOnlyList<string> Conditions => ["index"];
    public IReadOnlyList<string> KeysOf => [];
    public IReadOnlyList<Type> Strings => [typeof(SqlServerStrings), typeof(KeyTarget).Assembly.GetType("CodoMetis.EFCore.SchemaKit.Infrastructure.Internal.SchemaKitStrings", throwOnError: true)!];

    public Action<EntityTypeBuilder> Declare(ValueGrid.Column column, ValueGrid.Cell cell, LambdaExpression lambda, string kind, string name)
    {
        var declared = new SqlServerIndex.Nonclustered([new SqlServerKey("Id")]) { Where = column.Where(lambda, new Factory()), Name = name };
        return row => row.DeclareSqlServerUnchecked([declared]);
    }

    private sealed class Factory : ValueGrid.IFactory
    {
        public Predicate Where<TRow>(Expression<Func<TRow, bool>> condition) where TRow : class => SqlServerSchema.Where(condition).Predicate;
    }

    public EntityTypeBuilder Configure(ValueGrid.Column column, ModelBuilder modelBuilder) => column.Configure(modelBuilder);

    public DbContext Context(Action<ModelBuilder> build) => Of(build, null);

    public string? NameIn(string statement) => Regex.Match(statement, @"INDEX \[(o\d+)\] ") is { Success: true } match ? match.Groups[1].Value : null;

    // The statement is a constant of EXEC's, so each quote in it is written twice.
    public string TextIn(string statement)
    {
        var text = statement[(statement.IndexOf("EXEC(N'", StringComparison.Ordinal) + 7)..statement.LastIndexOf("')", StringComparison.Ordinal)].Replace("''", "'", StringComparison.Ordinal);
        return text[(text.IndexOf(" WHERE ", StringComparison.Ordinal) + 7)..];
    }

    /// <summary>A context wired as a consumer wires one, on the connection where there is one.</summary>
    public static DbContext Of(Action<ModelBuilder> build, DbConnection? connection)
    {
        var options = new DbContextOptionsBuilder<Rows>()
            .ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .ReplaceService<IModelCacheKeyFactory, PerContext>();
        options = connection is null ? options.UseSqlServer("Server=nowhere", o => o.UseSchemaKit()) : options.UseSqlServer(connection, o => o.UseSchemaKit());
        return new Rows(options.Options, build);
    }

    private sealed class Rows(DbContextOptions<Rows> options, Action<ModelBuilder> build) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => build(modelBuilder);
    }

    /// <summary>Each context has a model of its own.</summary>
    private sealed class PerContext : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.ContextId.InstanceId, designTime);
    }
}
