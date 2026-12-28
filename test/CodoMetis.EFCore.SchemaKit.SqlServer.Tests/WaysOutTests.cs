using System.Collections.Immutable;
using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.SqlServer.Internal;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

public interface ILabelled
{
    int Tag { get; }
}

public sealed class Cabin : ILabelled
{
    public int Id { get; set; }
    public int A { get; set; }
    public int? B { get; set; }
    public string? T { get; set; }
    public string? Long { get; set; }
    public string? Lowered { get; set; }
    public string? No { get; set; }
    public byte[]? Digest { get; set; }
    public DateTime Day { get; set; }
    public DateTime Old { get; set; }
    public TimeSpan At { get; set; }
    public double Ratio { get; set; }
    public FolderContent Content { get; set; } = new();

    int ILabelled.Tag => A;
}

/// <summary>What a consumer has who implements the member as a public property.</summary>
public sealed class LabelledCabin : ILabelled
{
    public int Id { get; set; }
    public int Tag { get; set; }
}

/// <summary>A set that is in another order in each process.</summary>
public sealed class TaggedCabin
{
    public int Id { get; set; }
    public ImmutableHashSet<string> Tags { get; set; } = [];
}

/// <summary>The same table with the set as it was filled in.</summary>
public sealed class CabinInOrder
{
    public int Id { get; set; }
    public List<string> Tags { get; set; } = [];
}

/// <summary>
/// Every way out a message of the package's names, followed (#554, #553, #572), as the kernel's
/// <c>WaysOutTests</c> follows the kernel's. <c>WaysOutLiveTests</c> runs each on the server.
/// </summary>
[TestClass]
public sealed class WaysOutTests
{
    private static void SqlServer(DbContextOptionsBuilder<ModelOf> options) => options.UseSqlServer(Contexts.Offline, o => o.UseSchemaKit());

    internal static void Cabins(ModelBuilder modelBuilder) => modelBuilder.Entity<Cabin>(e =>
    {
        e.ToTable("cabins");
        e.Property(x => x.T).HasMaxLength(40);
        e.Property(x => x.Day).HasColumnType("date");
        e.Property(x => x.Old).HasColumnType("datetime");
        e.Ignore(x => x.Lowered);
        e.Ignore(x => x.No);
        e.ComplexProperty(x => x.Content, c => c.ToJson());
    });

    private static Action<ModelBuilder> With(Action<ModelBuilder> more) => modelBuilder => { Cabins(modelBuilder); more(modelBuilder); };

    private static Action<ModelBuilder> Declared(params Func<SqlServerSchema<Cabin>, ISqlServerDeclaration<Cabin>>[] declare)
        => With(m => m.Entity<Cabin>().DeclareSqlServer(ss => [.. declare.Select(each => each(ss))]));

    private static Action<ModelBuilder> Both(Action<ModelBuilder> first, Action<ModelBuilder> second) => modelBuilder => { first(modelBuilder); second(modelBuilder); };

    private static Action<ModelBuilder> Where(Expression<Func<Cabin, bool>> where) => Declared(ss => ss.Nonclustered(x => x.A, where: where, name: "ix"));

    private static WayOut Row(string message, string says, Action<ModelBuilder> refused, Action<ModelBuilder> followed, string writes, Action<ModelBuilder>? before = null)
        => new($"SqlServerStrings.{message}", says) { Refused = refused, Before = before ?? Cabins, Followed = followed, Writes = writes };

    private static readonly List<string> TagsInOrder = ["b", "a"];

    private static void InOrder(ModelBuilder modelBuilder) => modelBuilder.Entity<CabinInOrder>().ToTable("tagged").Property(x => x.Tags).HasMaxLength(200);

    // The kernel's message, whose own rows are on PostgreSQL: a set is a JSON text here, in a column of the same type for either property (#771).
    private static WayOut Tagged(string says, Expression<Func<CabinInOrder, bool>> followed)
        => new("SchemaKitStrings.NoOrderThatLasts", says)
        {
            Refused = m =>
            {
                var tags = TagsInOrder.ToImmutableHashSet();
                var tagged = m.Entity<TaggedCabin>().ToTable("tagged");
                tagged.Property(x => x.Tags).HasMaxLength(200);
                tagged.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Id, where: x => x.Tags == tags, name: "ix")]);
            },
            Before = InOrder,
            Followed = Both(InOrder, m => m.Entity<CabinInOrder>().DeclareSqlServer(ss => [ss.Nonclustered(x => x.Id, where: followed, name: "ix")])),
            Writes = "WHERE [Tags] = N''[\"b\",\"a\"]''",
        };

    private static Action<ModelBuilder> ByHand(string where) => With(m => m.Entity<Cabin>().DeclareSqlServerUnchecked(
        [new SqlServerIndex.Nonclustered([new SqlServerKey("A")]) { Name = "ix", Where = new Predicate(SqlTemplate.Raw(where)) }]));

    private static void Labelled(ModelBuilder modelBuilder) => modelBuilder.Entity<LabelledCabin>().ToTable("cabins");

    private static readonly Action<ModelBuilder> Clustered = Declared(ss => ss.Clustered(x => x.A, name: "ix"));
    private static readonly Action<ModelBuilder> Nonclustered = Declared(ss => ss.Nonclustered(x => x.A, name: "ix"));

    private static void KeyIs(ModelBuilder modelBuilder, bool clustered) => modelBuilder.Entity<Cabin>().HasKey(x => x.Id).IsClustered(clustered);

    private static void Unique(ModelBuilder modelBuilder, bool? clustered)
    {
        KeyIs(modelBuilder, false);
        var key = modelBuilder.Entity<Cabin>().HasAlternateKey(x => x.A);
        if (clustered is { } said) key.IsClustered(said);
    }

    private static void Native(ModelBuilder modelBuilder, bool? clustered)
    {
        KeyIs(modelBuilder, false);
        var index = modelBuilder.Entity<Cabin>().HasIndex(x => x.B);
        if (clustered is { } said) index.IsClustered(said);
    }

    private const string ClusteredIndex = "CREATE CLUSTERED INDEX [ix] ON [cabins] ([A])";
    private const string PlainIndex = "CREATE NONCLUSTERED INDEX [ix] ON [cabins] ([A])";

    private static Action<ModelBuilder> LongIs(string? type, int? length = null) => m =>
    {
        var property = m.Entity<Cabin>().Property(x => x.Long);
        if (type is not null) property.HasColumnType(type);
        if (length is { } characters) property.HasMaxLength(characters);
    };

    private static readonly Action<ModelBuilder> OnLong = Declared(ss => ss.Nonclustered(x => x.Long, name: "ix"));
    private static readonly Action<ModelBuilder> CarryingLong = Declared(ss => ss.Nonclustered(x => x.A, include: [x => x.Long], name: "ix"));

    private static readonly Action<ModelBuilder> CarryingDigest = Declared(ss => ss.Nonclustered(x => x.A, include: [x => x.Digest], name: "ix"));
    private static readonly Action<ModelBuilder> ClusteredOnT = Declared(ss => ss.Clustered(x => x.T, name: "ix"));
    private static readonly Action<ModelBuilder> ClusteredOnLong = Declared(ss => ss.Clustered(x => x.Long, name: "ix"));
    private static readonly Action<ModelBuilder> Compressed = Declared(ss => ss.Nonclustered(x => x.A, compression: Compression.Page, name: "ix"));
    private static readonly Action<ModelBuilder> Online = Declared(ss => ss.Clustered(x => x.A, online: true, name: "ix"));

    // Each leaves the table's clustered index to the declared one.
    private static void SparseT(ModelBuilder modelBuilder) { KeyIs(modelBuilder, false); modelBuilder.Entity<Cabin>().Property(x => x.T).IsSparse(); }

    private static void SparseLong(ModelBuilder modelBuilder) { KeyIs(modelBuilder, false); modelBuilder.Entity<Cabin>().Property(x => x.Long).IsSparse(); }

    private static void LargeLong(ModelBuilder modelBuilder) { KeyIs(modelBuilder, false); LongIs("ntext")(modelBuilder); }

    private static Action<ModelBuilder> DigestIs(string type) => m => m.Entity<Cabin>().Property(x => x.Digest).HasColumnType(type);

    private const string Number = "JSON_VALUE([Content], '$.No')";

    private static void LoweredIsComputed(ModelBuilder modelBuilder) => modelBuilder.Entity<Cabin>().Property(x => x.Lowered).HasComputedColumnSql("LOWER([T])", stored: true);

    private static readonly WayOut[] Rows =
    [
        // ── A key ──
        Row("KeyTakesAProperty", "Give the expression a computed column that is persisted, HasComputedColumnSql(…, stored: true), and name that column's property as the key.",
            Declared(ss => ss.Nonclustered(x => x.T!.ToLower(), name: "ix")),
            Both(Declared(ss => ss.Nonclustered(x => x.Lowered, name: "ix")), m => m.Entity<Cabin>().Property(x => x.Lowered).HasComputedColumnSql("LOWER([T])", stored: true)),
            "CREATE NONCLUSTERED INDEX [ix] ON [cabins] ([Lowered])"),
        Row("WayOutOfAMember", "Give the member a computed column that is persisted, and name that column's property as a key",
            Declared(ss => ss.Nonclustered(x => x.Content.No, name: "ix")),
            Both(Declared(ss => ss.Nonclustered(x => x.No, name: "ix")), m => m.Entity<Cabin>().Property(x => x.No).HasComputedColumnSql(Number, stored: true)),
            "CREATE NONCLUSTERED INDEX [ix] ON [cabins] ([No])"),
        Row("WayOutOfAMember", "or as a column the index carries",
            Declared(ss => ss.Nonclustered(x => x.A, include: [x => x.Content.No], name: "ix")),
            Both(Declared(ss => ss.Nonclustered(x => x.A, include: [x => x.No], name: "ix")), m => m.Entity<Cabin>().Property(x => x.No).HasComputedColumnSql(Number, stored: true)),
            "CREATE NONCLUSTERED INDEX [ix] ON [cabins] ([A]) INCLUDE ([No])"),
        Row("KeyAlsoIncluded", "take the property out of the included columns", Declared(ss => ss.Nonclustered(x => x.A, include: [x => x.A], name: "ix")), Nonclustered, PlainIndex),
        Row("ReadThroughAnotherMember", "Make the declaration over 'Cabin' itself", Declared(_ => SqlServerSchema.For<ILabelled>().Nonclustered(x => x.Tag, name: "ix")), Nonclustered, PlainIndex),
        Row("ReadThroughAnotherMember", "or implement the member as a public property", Declared(_ => SqlServerSchema.For<ILabelled>().Nonclustered(x => x.Tag, name: "ix")),
            m => { Labelled(m); m.Entity<LabelledCabin>().DeclareSqlServer(_ => [SqlServerSchema.For<ILabelled>().Nonclustered(x => x.Tag, name: "ix")]); }, "ON [cabins] ([Tag])", Labelled),

        // ── A name or a condition by hand that is not carried as it is on every way ──
        Row("WayOutOfALineBreakInAQuote", "Keep the string or the name on one line", Declared(ss => ss.Nonclustered(x => x.A, name: "i\nx")), Nonclustered, PlainIndex),
        Row("WayOutOfALineBreakInAQuote", "close it", ByHand("[T] = N'a\n AND [A] > 1"), ByHand("[T] = N'a'\n AND [A] > 1"), "WHERE [T] = N''a''"),
        Row("WayOutOfAContinuedLine", "or end the line elsewhere", ByHand("[A] > 1 /* \\\n */"), ByHand("[A] > 1 /*\n \\ */"), "WHERE [A] > 1"),

        // ── A condition ──
        Row("FilterTakesNoOr", "declare each with its own condition and a name of its own.",
            Where(x => x.A == 1 || x.B == 5),
            Declared(ss => ss.Nonclustered(x => x.A, where: x => x.A == 1, name: "ix"), ss => ss.Nonclustered(x => x.A, where: x => x.B == 5, name: "iy")), "[iy] ON [cabins] ([A]) WHERE [B] = 5"),
        Row("FilterHasTheColumnFirst", "Write the comparison the other way round.", Where(x => 1 < x.A), Where(x => x.A > 1), "WHERE [A] > 1"),
        Row("WayOutOfAnOr", "test the property for null first: x.Tag != null && x.Tag != \"a\" has no OR", Where(x => x.T != "a"), Where(x => x.T != null && x.T != "a"), "WHERE ([T] IS NOT NULL AND [T] <> N''a'')"),
        Row("WayOutOfAnOr", "x.Tag != null && x.Tag != \"a\" && x.Tag != \"b\"", Where(x => x.T != "a" && x.T != "b"), Where(x => x.T != null && x.T != "a" && x.T != "b"), "[T] <> N''b''"),
        Row("WayOutOfANot", "Write the condition that holds instead into the SQL", Where(x => !Sql.Raw<bool>("{A} > 1")), Where(x => Sql.Raw<bool>("{A} <= 1")), "WHERE [A] <= 1"),
        Row("WayOutOfACase", "test the property for null first, with HasValue", Where(x => !(x.B > 5)), Where(x => x.B.HasValue && !(x.B > 5)), "WHERE ([B] IS NOT NULL AND [B] <= 5)"),
        Row("FilterByAnotherColumn", "Filter by another column", Both(Where(x => x.Long != null), LongIs("geography")), Both(Where(x => x.B == 5), LongIs("geography")), "WHERE [B] = 5", With(LongIs("geography"))),
        Row("FilterByAnotherColumn", "or declare the index without a condition", Both(Where(x => x.Long != null), LongIs("geography")), Both(Nonclustered, LongIs("geography")), PlainIndex, With(LongIs("geography"))),
        // A computed column is no form of a condition: written by hand it is the same refusal, so its way out is the column's too.
        Row("FilterByAnotherColumn", "Filter by another column, such as a flag your application sets", Both(Where(x => x.Lowered == "a"), LoweredIsComputed), Both(Where(x => x.B == 5), LoweredIsComputed), "WHERE [B] = 5", With(LoweredIsComputed)),
        Row("FilterByAnotherColumn", "declare the index without a condition.", Both(Where(x => x.Lowered == "a"), LoweredIsComputed), Both(Nonclustered, LoweredIsComputed), PlainIndex, With(LoweredIsComputed)),
        Row("WayOutOfACastColumn", "Compare the property with a value of its own type", Where(x => x.A == 5L), Where(x => x.A == 5), "WHERE [A] = 5"),

        // ── A value the column does not hold ──
        Row("ColumnCuts", "Write 2026-01-02T00:00:00 instead", Where(x => x.Day == new DateTime(2026, 1, 2, 3, 4, 5)), Where(x => x.Day == new DateTime(2026, 1, 2)), "WHERE [Day] = ''2026-01-02''"),
        Row("ColumnCuts", "with <= in place of <", Where(x => x.Day < new DateTime(2026, 1, 2, 3, 4, 5)), Where(x => x.Day <= new DateTime(2026, 1, 2)), "WHERE [Day] <= ''2026-01-02''"),
        Row("ColumnCuts", "and with > in place of >=", Where(x => x.Day >= new DateTime(2026, 1, 2, 3, 4, 5)), Where(x => x.Day > new DateTime(2026, 1, 2)), "WHERE [Day] > ''2026-01-02''"),
        Row("ColumnCuts", "and with < in place of <=",
            Where(x => x.Old <= new DateTime(2026, 1, 2, 3, 4, 5, 2)), Where(x => x.Old < new DateTime(2026, 1, 2, 3, 4, 5, 3)), "WHERE [Old] < ''2026-01-02T03:04:05.003''"),
        Row("ColumnCuts", "with >= in place of >",
            Where(x => x.Old > new DateTime(2026, 1, 2, 3, 4, 5, 2)), Where(x => x.Old >= new DateTime(2026, 1, 2, 3, 4, 5, 3)), "WHERE [Old] >= ''2026-01-02T03:04:05.003''"),
        Row("MomentNotReached", "Compare it with a moment between the two", Where(x => x.Old != DateTime.MinValue), Where(x => x.Old != new DateTime(1753, 1, 1)), "WHERE [Old] <> ''1753-01-01T00:00:00.000''"),
        Row("MomentNotReached", "or give the property the type 'datetime2'",
            Where(x => x.Old != DateTime.MinValue), Both(Where(x => x.Old != DateTime.MinValue), m => m.Entity<Cabin>().Property(x => x.Old).HasColumnType("datetime2")), "WHERE [Old] <> ''0001-01-01T00:00:00.0000000''"),
        Row("NoTimeOfDay", "Compare it with a value within the day", Where(x => x.At > TimeSpan.FromHours(25)), Where(x => x.At > TimeSpan.FromHours(23)), "WHERE [At] > ''23:00:00''"),
        Row("ReadAsZero", "Compare it with 0", Where(x => x.Ratio > double.Epsilon), Where(x => x.Ratio > 0), "WHERE [Ratio] > 0.0E0"),
        Row("ReadAsZero", "or with a number from 2.2250738585072014E-308 on", Where(x => x.Ratio > double.Epsilon), Where(x => x.Ratio > 2.2250738585072014E-308), "WHERE [Ratio] > 2.2250738585072014E-308"),

        // ── A character no migration carries ──
        Row("WayOutOfACharacterInTheCondition", "Compare with another value", Where(x => x.T == "a\u2028b"), Where(x => x.T == "a b"), "WHERE [T] = N''a b''"),
        Row("WayOutOfACharacterInTheCondition", "or take the character out of the SQL of your own", Where(x => Sql.Raw<bool>("{T} = N'a' -- b\u2028c")), Where(x => Sql.Raw<bool>("{T} = N'a' -- b c")), "WHERE [T] = N''a'' -- b c"),
        Row("WayOutOfACharacterInAName", "Take the character out of the name of the index", Declared(ss => ss.Nonclustered(x => x.A, name: "i\u2028x")), Nonclustered, PlainIndex),
        Row("WayOutOfACharacterInAName", "of its table", Both(Nonclustered, m => m.Entity<Cabin>().ToTable("cab\u2028ins")), Nonclustered, PlainIndex),
        Row("WayOutOfACharacterInAName", "or of the column that has it", Both(Nonclustered, m => m.Entity<Cabin>().Property(x => x.A).HasColumnName("A\u2028")), Nonclustered, PlainIndex),

        // ── A second clustered index ──
        Row("WayOutOfAKeyThatSaysNothing", "say HasKey(…).IsClustered(false) on the entity type", Clustered, Both(Clustered, m => KeyIs(m, false)), ClusteredIndex, With(m => KeyIs(m, false))),
        Row("WayOutOfAKeyThatSaysNothing", "or declare the index with ss.Nonclustered(…)", Clustered, Nonclustered, PlainIndex),
        Row("WayOutOfAClusteredKey", "say HasKey(…).IsClustered(false) instead", Both(Clustered, m => KeyIs(m, true)), Both(Clustered, m => KeyIs(m, false)), ClusteredIndex, With(m => KeyIs(m, true))),
        Row("WayOutOfAClusteredKey", "or declare the index with ss.Nonclustered(…)", Both(Clustered, m => KeyIs(m, true)), Both(Nonclustered, m => KeyIs(m, true)), PlainIndex, With(m => KeyIs(m, true))),
        Row("WayOutOfAClusteredConstraint", "Take IsClustered() off the alternate key", Both(Clustered, m => Unique(m, true)), Both(Clustered, m => Unique(m, null)), ClusteredIndex, With(m => Unique(m, true))),
        Row("WayOutOfAClusteredConstraint", "or declare the index with ss.Nonclustered(…)", Both(Clustered, m => Unique(m, true)), Both(Nonclustered, m => Unique(m, true)), PlainIndex, With(m => Unique(m, true))),
        Row("WayOutOfAClusteredIndex", "Take IsClustered() off EF Core's index", Both(Clustered, m => Native(m, true)), Both(Clustered, m => Native(m, null)), ClusteredIndex),
        Row("WayOutOfAClusteredIndex", "remove the index in one migration and add it again without IsClustered() in the next",
            Both(Clustered, m => Native(m, true)), Both(Clustered, m => Native(m, null)), ClusteredIndex, With(m => KeyIs(m, false))),
        Row("WayOutOfAClusteredIndex", "or declare the declared one with ss.Nonclustered(…)", Both(Clustered, m => Native(m, true)), Both(Nonclustered, m => Native(m, true)), PlainIndex, With(m => Native(m, true))),
        Row("WayOutOfTwoDeclared", "Declare all but one of them with ss.Nonclustered(…).",
            Both(Declared(ss => ss.Clustered(x => x.A, name: "ix"), ss => ss.Clustered(x => x.B, name: "iy")), m => KeyIs(m, false)),
            Both(Declared(ss => ss.Clustered(x => x.A, name: "ix"), ss => ss.Nonclustered(x => x.B, name: "iy")), m => KeyIs(m, false)), "CREATE NONCLUSTERED INDEX [iy]", With(m => KeyIs(m, false))),

        // ── A key of a type SQL Server takes for none ──
        Row("WayOutOfAKeyWithoutALength", "Give the property one with HasMaxLength(…), up to 4000 characters", OnLong, Both(OnLong, LongIs(null, 4000)), "([Long])"),
        Row("WayOutOfAKeyWithoutALength", "state one that has a length, HasColumnType(\"nvarchar(450)\")",
            Both(OnLong, LongIs("nvarchar(max)")), Both(OnLong, LongIs("nvarchar(450)")), "([Long])", With(LongIs("nvarchar(max)"))),
        Row("WayOutOfAKeyWithoutALength", "Or take the property out of the keys and carry its column in the include: of ss.Nonclustered(…).", OnLong, CarryingLong, "INCLUDE ([Long])"),
        Row("WayOutOfAKeyNoIndexCarries", "map the property to a type with a length, HasColumnType(\"nvarchar(450)\")", Both(OnLong, LongIs("ntext")), Both(OnLong, LongIs("nvarchar(450)")), "([Long])", With(LongIs("ntext"))),
        Row("WayOutOfAKeyNoIndexCarries", "or HasColumnType(\"varbinary(900)\")",
            Both(Declared(ss => ss.Nonclustered(x => x.Digest, name: "ix")), m => m.Entity<Cabin>().Property(x => x.Digest).HasColumnType("image")),
            Both(Declared(ss => ss.Nonclustered(x => x.Digest, name: "ix")), m => m.Entity<Cabin>().Property(x => x.Digest).HasColumnType("varbinary(900)")),
            "([Digest])", With(m => m.Entity<Cabin>().Property(x => x.Digest).HasColumnType("image"))),
        Row("WayOutOfAnXmlKey", "take the property out of the keys, and carry its column in the include: of ss.Nonclustered(…)",
            Both(OnLong, LongIs("xml")), Both(CarryingLong, LongIs("xml")), "INCLUDE ([Long])", With(LongIs("xml"))),
        Row("WayOutOfASpatialKey", "take the property out of the keys, and carry its column in the include: of ss.Nonclustered(…)",
            Both(OnLong, LongIs("geography")), Both(CarryingLong, LongIs("geography")), "INCLUDE ([Long])", With(LongIs("geography"))),
        Row("WayOutOfASparseKey", "take IsSparse() off the property", Both(ClusteredOnT, SparseT), Both(ClusteredOnT, m => KeyIs(m, false)), "CREATE CLUSTERED INDEX [ix] ON [cabins] ([T])", With(SparseT)),
        Row("WayOutOfASparseKey", "or declare the index with ss.Nonclustered(…), which takes it", Both(ClusteredOnT, SparseT), Both(Declared(ss => ss.Nonclustered(x => x.T, name: "ix")), SparseT), "([T])", With(SparseT)),
        Row("AndTheKeyIsSparse", "take IsSparse() off the property as well", Both(ClusteredOnLong, SparseLong), Both(ClusteredOnLong, Both(LongIs(null, 100), m => KeyIs(m, false))), "CREATE CLUSTERED INDEX [ix] ON [cabins] ([Long])", With(SparseLong)),
        Row("AndTheKeyIsSparse", "or declare the index with ss.Nonclustered(…)", Both(ClusteredOnLong, SparseLong), Both(OnLong, Both(LongIs(null, 100), SparseLong)), "CREATE NONCLUSTERED INDEX [ix] ON [cabins] ([Long])", With(SparseLong)),

        // ── A carried column, and an option beside a column ──
        Row("WayOutOfACarriedLargeObject", "Map the property to the type that holds the same and that an index carries, HasColumnType(\"nvarchar(max)\")", Both(CarryingLong, LongIs("ntext")), Both(CarryingLong, LongIs("nvarchar(max)")), "INCLUDE ([Long])", With(LongIs("ntext"))),
        Row("WayOutOfACarriedLargeObject", "HasColumnType(\"varchar(max)\")", Both(CarryingLong, LongIs("text")), Both(CarryingLong, LongIs("varchar(max)")), "INCLUDE ([Long])", With(LongIs("text"))),
        Row("WayOutOfACarriedLargeObject", "or HasColumnType(\"varbinary(max)\")", Both(CarryingDigest, DigestIs("image")), Both(CarryingDigest, DigestIs("varbinary(max)")), "INCLUDE ([Digest])", With(DigestIs("image"))),
        Row("WayOutOfACarriedLargeObject", "or take it out of include:", Both(CarryingLong, LongIs("ntext")), Both(Nonclustered, LongIs("ntext")), PlainIndex, With(LongIs("ntext"))),
        Row("WayOutOfACompressionBesideASparseColumn", "take compression: out of the declaration", Both(Compressed, SparseT), Both(Nonclustered, SparseT), PlainIndex, With(SparseT)),
        Row("WayOutOfACompressionBesideASparseColumn", "or IsSparse() off the property", Both(Compressed, SparseT), Both(Compressed, m => KeyIs(m, false)), "DATA_COMPRESSION = PAGE", With(SparseT)),
        Row("WayOutOfAnOnlineBuildBesideALargeObject", "Take online: out of the declaration", Both(Online, LargeLong), Both(Clustered, LargeLong), ClusteredIndex, With(LargeLong)),
        Tagged("Use a List<String> in its place, and for the property where its type holds none, and fill it in an order of your own", x => x.Tags == TagsInOrder),
        Tagged("Or write the comparison as SQL with the property's path", x => Sql.Raw<bool>("{Tags} = N'[\"b\",\"a\"]'")),
        // Scaffolded again from the snapshot before it, the statement is the one without ONLINE = ON.
        Row("WayOutOfAnOnlineBuildBesideALargeObject", "scaffold it again, or take ONLINE = ON out of it", Both(Online, LargeLong), Both(Clustered, LargeLong), ClusteredIndex + " WITH (DATA_COMPRESSION = NONE);", With(LargeLong)),
    ];

    internal static readonly WaysOut Out = new(SqlServer, Rows);

    public static IEnumerable<object[]> Ways => Out.Ways;

    [TestMethod, DynamicData(nameof(Ways))]
    public void The_way_a_message_names_is_a_migration(string way) => Out.Follow(way);

    [TestMethod]
    public void Every_way_out_a_message_names_is_followed() => Out.Accounts_for(typeof(SqlServerStrings), RefusalTableTests.Rows, Elsewhere);

    private static readonly (string By, string[] Messages)[] Elsewhere =
    [
        ("A_declaration_of_another_package_made_over_an_interface_is_refused", ["MadeOverAnInterfaceByAnotherPackage"]),
        ("The_advice_leads_to_a_migration", ["LegacyIndexCannotSay", "RemoveOn5x", "MoveTo56First", "ComputedColumnInstead"]),
    ];
}
