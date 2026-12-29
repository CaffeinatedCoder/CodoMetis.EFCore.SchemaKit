using System.Collections.Immutable;
using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.Declarations.Internal;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations;

// The namespace Sql of these tests hides the marker.
using Sql = CodoMetis.EFCore.SchemaKit.Sql;

public interface ITagged
{
    string Tag { get; }
}

/// <summary>Compared with a text by an operator of its own, which passes over case.</summary>
public sealed record Stamp(string Value)
{
    public static bool operator ==(Stamp? a, string? b) => string.Equals(a?.Value, b, StringComparison.OrdinalIgnoreCase);
    public static bool operator !=(Stamp? a, string? b) => !(a == b);
}

/// <summary>Pairs that are in another order in each process.</summary>
public sealed class Tagged
{
    public int Id { get; set; }
    public ImmutableDictionary<string, string> Pairs { get; set; } = ImmutableDictionary<string, string>.Empty;
}

/// <summary>The same table with the pairs as they were filled in.</summary>
public sealed class TaggedInOrder
{
    public int Id { get; set; }
    public Dictionary<string, string> Pairs { get; set; } = [];
}

/// <summary>A property that holds any collection, one in another order in each process too.</summary>
public sealed class Listed
{
    public int Id { get; set; }
    public ICollection<string> Tags { get; set; } = [];
}

/// <summary>A row with a property for each lambda a declaration does not take.</summary>
public sealed class Ware : ITagged
{
    public int Id { get; set; }
    public int A { get; set; }
    public decimal D { get; set; }
    public string S { get; set; } = "";
    public string? T { get; set; }
    public char C { get; set; }
    public Mood Mood { get; set; }
    public Mood Later { get; set; }
    public long? L { get; set; }
    public int? N { get; set; }
    public char? G { get; set; }
    public DateTime At { get; set; }
    public DateOnly On { get; set; }

    /// <summary>Stored as text.</summary>
    public int Size { get; set; }

    /// <summary>Stored as text.</summary>
    public int? Extra { get; set; }

    /// <summary>Stored as text, as <see cref="Size" /> is.</summary>
    public int Spare { get; set; }

    public Stamp Stamp { get; set; } = new("");

    public byte[] Bytes { get; set; } = [];
    public string[] Tags { get; set; } = [];

    /// <summary>In a column with two decimal places.</summary>
    public int Cents { get; set; }

    /// <summary>In a column whose name has an apostrophe.</summary>
    public int Its { get; set; }

    public Papers Papers { get; set; } = new();

    string ITagged.Tag => S;
}

/// <summary>
/// Every way out a message of the kernel's names, followed (#554, #553, #572). A refusal is read
/// by somebody who does next what it says: advice that meets the same refusal again, or another
/// one, leaves them where they were, and nothing else in the suite reads the advice.
/// </summary>
[TestClass]
public sealed class WaysOutTests
{
    private static void Wares(ModelBuilder modelBuilder) => modelBuilder.Entity<Ware>(e =>
    {
        e.ToTable("wares");
        e.Property(x => x.Size).HasConversion<string>();
        e.Property(x => x.Stamp).HasConversion(v => v.Value, v => new Stamp(v));
        e.Property(x => x.Extra).HasConversion<string>();
        e.Property(x => x.Spare).HasConversion<string>();
        e.Property(x => x.Cents).HasColumnType("numeric(10,2)");
        e.Property(x => x.Its).HasColumnName("it's");
        e.ComplexProperty(x => x.Papers, p => { p.ToJson(); p.ComplexCollection(x => x.Pages); });
    });

    private static void Json(ModelBuilder modelBuilder) => modelBuilder.Entity<Ware>().Property(x => x.S).HasColumnType("jsonb");

    private static void JsonTitle(ModelBuilder modelBuilder) => modelBuilder.Entity<Ware>().ComplexProperty(x => x.Papers, p => p.Property(x => x.Title).HasColumnType("json"));

    private static void OfAName(ModelBuilder modelBuilder) => modelBuilder.Entity<Ware>().Property(x => x.S).HasColumnType("\"char\"");

    private static WayOut Unmeasured(string says, Expression<Func<Ware, bool>> followed, string writes)
        => new("SchemaKitStrings.PairNotMeasured", says) { Refused = Both(Where(x => x.S == "a"), OfAName), Before = Both(Wares, OfAName), Followed = Both(Where(followed), OfAName), Writes = writes };

    private static readonly Dictionary<string, string> FilledInOrder = new() { ["b"] = "1", ["a"] = "2" };

    private static readonly List<string> TagsInOrder = ["b", "a"];

    private static void Listed(ModelBuilder modelBuilder) => modelBuilder.Entity<Listed>().ToTable("listed");

    private static Action<ModelBuilder> OverTags(Expression<Func<Listed, bool>> where)
        => m => m.Entity<Listed>().ToTable("listed").DeclarePostgres(pg => [pg.BTree(x => x.Id, where: where, name: "ix")]);

    private static Action<ModelBuilder> OverASet()
    {
        var tags = TagsInOrder.ToImmutableHashSet();
        return OverTags(x => x.Tags == tags);
    }

    private static void InOrder(ModelBuilder modelBuilder) => modelBuilder.HasPostgresExtension("hstore").Entity<TaggedInOrder>().ToTable("tagged");

    private static WayOut Tagged(string says, Action<ModelBuilder> followed)
        => new("SchemaKitStrings.NoOrderThatLasts", says)
        {
            Refused = m =>
            {
                var tags = ImmutableDictionary<string, string>.Empty.Add("b", "1").Add("a", "2");
                m.HasPostgresExtension("hstore").Entity<Tagged>().ToTable("tagged").DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => Sql.Unchecked(x.Pairs == tags), name: "ix")]);
            },
            Before = InOrder, Followed = Both(InOrder, followed), Writes = "WHERE \"Pairs\" = HSTORE '\"b\"=>\"1\",\"a\"=>\"2\"';",
        };

    private static void OfASmallint(ModelBuilder modelBuilder) => modelBuilder.Entity<Ware>().Property(x => x.Mood).HasColumnType("smallint");

    // A value that its column cuts (#766).
    private static WayOut Reaching(string says, Action<ModelBuilder> followed, string writes)
        => new("SchemaKitStrings.ValueDoesNotComeBack", says) { Refused = Both(Where(x => x.Mood == Mood.Wild), OfASmallint), Before = Both(Wares, OfASmallint), Followed = followed, Writes = writes };

    private static void AsItsNumber(ModelBuilder modelBuilder) => modelBuilder.Entity<Ware>().Property(x => x.C).HasConversion<int>();

    private static void WithAPrefix(ModelBuilder modelBuilder) => modelBuilder.Entity<Ware>().Property(x => x.S).HasConversion(v => "p" + v, v => v!.Substring(1));

    // One side alone is cast to object, over a char stored as its number and a string with a converter (#798, #801).
    private static WayOut CastOnOneSide(string says, Expression<Func<Ware, bool>> refused, Expression<Func<Ware, bool>> followed, string writes)
        => new("SchemaKitStrings.OneSideCastToObject", says) { Refused = Stored(Where(refused)), Before = Stored(Wares), Followed = Stored(Where(followed)), Writes = writes };

    private static Action<ModelBuilder> Stored(Action<ModelBuilder> model) => Both(Both(model, AsItsNumber), WithAPrefix);

    private static Action<ModelBuilder> Both(Action<ModelBuilder> first, Action<ModelBuilder> second) => modelBuilder => { first(modelBuilder); second(modelBuilder); };

    private static void InTwoTables(ModelBuilder modelBuilder) => modelBuilder.Entity<Ware>().SplitToTable("ware_details", t => t.Property(x => x.S));

    private static Action<ModelBuilder> With(Action<ModelBuilder> more) => modelBuilder => { Wares(modelBuilder); more(modelBuilder); };

    private static Action<ModelBuilder> Declared(Func<PgSchema<Ware>, IReadOnlyList<IPgDeclaration<Ware>>> declare) => With(m => m.Entity<Ware>().DeclarePostgres(pg => [.. declare(pg)]));

    private static Action<ModelBuilder> Where(Expression<Func<Ware, bool>> where) => Declared(pg => [pg.BTree(x => x.A, where: where, name: "ix")]);

    private static Action<ModelBuilder> Key(Expression<Func<Ware, string>> key) => Declared(pg => [pg.BTree(key, name: "ix")]);

    private static Action<ModelBuilder> Unchecked(Predicate where) => With(m => m.Entity<Ware>().DeclarePostgresUnchecked([new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("A"))]) { Name = "ix", Where = where }]));

    private static WayOut Condition(string message, string says, Expression<Func<Ware, bool>> refused, Expression<Func<Ware, bool>> followed, string writes)
        => new($"SchemaKitStrings.{message}", says) { Refused = Where(refused), Before = Wares, Followed = Where(followed), Writes = $"WHERE {writes};" };

    private static WayOut OfAKey(string message, string says, Expression<Func<Ware, string>> refused, Expression<Func<Ware, string>> followed, string writes)
        => new($"SchemaKitStrings.{message}", says) { Refused = Key(refused), Before = Wares, Followed = Key(followed), Writes = $"({writes});" };

    private static WayOut Declaring(string message, string says, Action<ModelBuilder> refused, Action<ModelBuilder> followed, string writes)
        => new($"SchemaKitStrings.{message}", says) { Refused = refused, Before = Wares, Followed = followed, Writes = writes };

    private const string AsSql = "Write that part of the declaration as SQL, with Sql.Raw<T>(";

    private static readonly Guid Some = new("00000000-0000-0000-0000-000000000001");

    private static readonly WayOut[] Rows =
    [
        // ── What is declared ──
        Declaring("DeclaredTwice(declaring, first, second)", "Give them different names",
            Declared(pg => [pg.BTree(x => x.A, name: "ix"), pg.BTree(x => x.S, name: "ix")]),
            Declared(pg => [pg.BTree(x => x.A, name: "ix"), pg.BTree(x => x.S, name: "iy")]), "CREATE INDEX iy ON wares (\"S\");"),
        Declaring("DeclaredTwice(declaring, first, second)", "or remove one",
            Declared(pg => [pg.BTree(x => x.A, name: "ix"), pg.BTree(x => x.S, name: "ix")]),
            Declared(pg => [pg.BTree(x => x.A, name: "ix")]), "CREATE INDEX ix ON wares (\"A\");"),
        Declaring("AlreadyDeclared", "Use Redeclare() to change the one that is there",
            With(m => { m.Entity<Ware>().DeclarePostgres(pg => [pg.BTree(x => x.A, name: "ix")]); m.Entity<Ware>().DeclarePostgres(pg => [pg.BTree(x => x.A, fillFactor: 70, name: "ix")]); }),
            With(m => { m.Entity<Ware>().DeclarePostgres(pg => [pg.BTree(x => x.A, name: "ix")]); m.Entity<Ware>().Metadata.Redeclare<PgIndex>(index => (PgIndex.BTree)index with { FillFactor = 70 }); }),
            "CREATE INDEX ix ON wares (\"A\") WITH (fillfactor = 70);"),
        Declaring("DeclaredOnAnEntityType", "Declare it on the model.",
            With(m => m.Entity<Ware>().Metadata.Declare([new TestRoutine([]) { Name = "saw" }])),
            With(m => m.Model.Declare([new TestRoutine([]) { Name = "saw" }])), "CREATE ROUTINE public.saw"),
        Declaring("BoundToOneKey", "Remove one of them",
            Declared(pg => [pg.BTree(x => x.S, where: x => x.A == 5), pg.BTree(x => x.S, where: x => (int?)x.A == 5)]),
            Declared(pg => [pg.BTree(x => x.S, where: x => x.A == 5)]), "WHERE \"A\" = 5;"),
        Declaring("HandWrittenSqlOnASplitEntity", "or map the entity to one table",
            With(m => { InTwoTables(m); m.Entity<Ware>().DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => Sql.Raw<bool>("\"Id\" > 1"), name: "ix")]); }),
            Declared(pg => [pg.BTree(x => x.Id, where: x => Sql.Raw<bool>("\"Id\" > 1"), name: "ix")]), "ON wares (\"Id\") WHERE \"Id\" > 1;") with { Before = With(InTwoTables) },
        Declaring("NeedsWhatNothingBrings", "map one into it",
            With(m => m.Model.Declare([new TestReport(["schema:yard"]) { Name = "report" }])),
            With(m => { m.HasSequence("numbers", "yard"); m.Model.Declare([new TestReport(["schema:yard"]) { Name = "report" }]); }), "CREATE REPORT report"),

        // ── Whose lambda it is ──
        Declaring("ReadThroughAnotherMember", "Declare it on Ware itself, with a lambda over that type.",
            Unchecked(PgSchema.Where<ITagged>(x => x.Tag == "a").Predicate), Where(x => x.S == "a"), "WHERE \"S\" = 'a';"),
        Declaring("LambdaForAnotherType", "Write the lambda over Ware",
            Unchecked(PgSchema.Where<Wide>(x => x.A == 1).Predicate), Unchecked(PgSchema.Where<Ware>(x => x.A == 1).Predicate), "WHERE \"A\" = 1;"),

        // ── A property with a converter ──
        Condition("OrderOfConverted", "Write the order of what is stored as SQL with the property's path",
            x => x.Size > 5, x => Sql.Raw<bool>("CAST({Size} AS integer) > 5"), "CAST(\"Size\" AS integer) > 5"),
        Condition("EqualityOfDifferentlyStored", "Write the comparison of what is stored as SQL with the properties' paths",
            x => x.Size == x.A, x => Sql.Raw<bool>("CAST({Size} AS integer) = {A}"), "CAST(\"Size\" AS integer) = \"A\""),
        Condition("ValueBesideConverted", "Compare the property with the value directly", x => (x.Extra ?? 5) == 7, x => x.Extra == 7, "\"Extra\" = '7'"),
        Condition("ValueBesideConverted", "or write the expression over what is stored as SQL with the property's path",
            x => (x.Extra ?? 5) == 7, x => Sql.Raw<bool>("coalesce({Extra}, '5') = '7'"), "coalesce(\"Extra\", '5') = '7'"),

        Condition("NoValueOfTheConverted", "Compare the property with a value of its own type", x => (object)x.Size == (object)5000000000L, x => x.Size == 5, "\"Size\" = '5'"),
        Condition("NoValueOfTheConverted", "or write the comparison of what is stored as SQL with the property's path",
            x => (object)x.Size == (object)5000000000L, x => Sql.Raw<bool>("{Size} = '5000000000'"), "\"Size\" = '5000000000'"),

        CastOnOneSide("Take the cast off and compare the property with a value of its own type", x => (object)x.C != "A", x => x.C != 'A', "WHERE \"C\" <> 65;"),
        CastOnOneSide("(x.Code == \"A\"", x => (object?)x.S == "A", x => x.S == "A", "WHERE \"S\" = 'pA';"),
        CastOnOneSide("cast both sides", x => (object)x.C != "A", x => (object)x.C != (object)"A", "WHERE \"C\" <> 65;"),
        CastOnOneSide("((object)x.Code == (object)\"A\")", x => x.S == (object)"A", x => (object?)x.S == (object)"A", "WHERE \"S\" = 'pA';"),
        CastOnOneSide("or put Sql.Unchecked(…) around the comparison", x => (object)x.C != "A", x => Sql.Unchecked((object)x.C != "A"), "WHERE \"C\" <> 65;"),
        CastOnOneSide("Sql.Unchecked(…)", x => (object?)x.S == "A", x => Sql.Unchecked((object?)x.S == "A"), "WHERE \"S\" = 'pA';"),

        Condition("OwnOperatorBesideAnotherType", "Compare the property with a value of its own type (x.Stamp == new Stamp(…))", x => x.Stamp == "a", x => x.Stamp == new Stamp("a"), "\"Stamp\" = 'a'"),
        Condition("OwnOperatorBesideAnotherType", "or write the comparison of what is stored as SQL with the property's path",
            x => x.Stamp == "a", x => Sql.Raw<bool>("{Stamp} = 'a'"), "\"Stamp\" = 'a'"),

        Condition("ConvertedInsideAnExpression", "Compare the property by itself, with a value", x => (x.Extra ?? x.A) == x.A, x => x.Extra == 7, "\"Extra\" = '7'"),
        Condition("ConvertedInsideAnExpression", "or with a property stored through the same converter", x => (x.Extra ?? x.A) == x.A, x => x.Size == x.Spare, "\"Size\" = \"Spare\""),
        Condition("ConvertedInsideAnExpression", "or write the expression over what is stored as SQL with the property's path",
            x => (x.Extra ?? x.A) == x.A, x => Sql.Raw<bool>("coalesce({Extra}, '5') = '7'"), "coalesce(\"Extra\", '5') = '7'"),
        Declaring("ConvertedInsideAKey", "Name the property by itself",
            Declared(pg => [pg.BTree(x => x.Extra ?? x.A, name: "ix")]), Declared(pg => [pg.BTree(x => x.Extra, name: "ix")]), "ON wares (\"Extra\");"),
        Declaring("ConvertedInsideAKey", "or a ?? of properties stored through one converter",
            Declared(pg => [pg.BTree(x => x.Extra ?? x.A, name: "ix")]), Declared(pg => [pg.BTree(x => x.Extra ?? x.Size, name: "ix")]), "((coalesce(\"Extra\", \"Size\")));"),
        Declaring("ConvertedInsideAKey", "or write the key over what is stored as SQL with the property's path",
            Declared(pg => [pg.BTree(x => x.Extra ?? x.A, name: "ix")]), Declared(pg => [pg.BTree(x => Sql.Raw<string>("coalesce({Extra}, '5')"), name: "ix")]), "((coalesce(\"Extra\", '5')));"),

        // ── A key that has one value for every row ──
        OfAKey("KeyReadsNothing", "Drop the value in front of the property", x => "none" ?? x.T, x => x.T!, "\"T\""),
        OfAKey("KeyReadsNothing", "or write it behind the property", x => "none" ?? x.T, x => x.T ?? "none", "(coalesce(\"T\", 'none'))"),
        Declaring("KeyReadsNothing", "write a value alone",
            Declared(pg => [pg.Unique(x => (int?)1 ?? x.N, where: x => x.A == 5, name: "ix")]), Declared(pg => [pg.Unique(x => 1, where: x => x.A == 5, name: "ix")]),
            "CREATE UNIQUE INDEX ix ON wares ((1)) WHERE \"A\" = 5;"),

        // ── A document ──
        Condition("PathEndsOnDocument", "compare one of its members", x => x.Papers == new Papers(), x => x.Papers.Rank == 5, "(CAST(\"Papers\" ->> 'Rank' AS integer)) = 5"),

        // ── What has no translation ──
        Condition("RawWithALiteralNotRead", "Write the literal with plain quotes", x => Sql.Raw<bool>("{T} = $$a$$"), x => Sql.Raw<bool>("{T} = 'a'"), "\"T\" = 'a'"),
        Condition("RawWithALiteralNotRead", "or write the columns' names into the SQL yourself, without braces",
            x => Sql.Raw<bool>("{T} = $$a$$"), x => Sql.Raw<bool>("\"T\" = $$a$$"), "\"T\" = $$a$$"),
        Condition("RawWithANameNotRead", "Write the name in double quotes",
            x => Sql.Raw<bool>("[it's] > 1 AND {A} > 1 AND [it's] < 9"), x => Sql.Raw<bool>("\"it's\" > 1 AND {A} > 1 AND \"it's\" < 9"), "\"it's\" > 1 AND \"A\" > 1 AND \"it's\" < 9"),
        Condition("RawWithANameNotRead", "or as the property's own placeholder",
            x => Sql.Raw<bool>("[it's] > 1 AND {A} > 1 AND [it's] < 9"), x => Sql.Raw<bool>("{Its} > 1 AND {A} > 1 AND {Its} < 9"), "\"it's\" > 1 AND \"A\" > 1 AND \"it's\" < 9"),
        Condition("RawWithANameNotRead", "or write the columns' names into the SQL yourself, without braces",
            x => Sql.Raw<bool>("[it's] > 1 AND {A} > 1 AND [it's] < 9"), x => Sql.Raw<bool>("\"it's\" > 1 AND \"A\" > 1 AND \"it's\" < 9"), "\"it's\" > 1 AND \"A\" > 1 AND \"it's\" < 9"),
        Condition("RawWithANameNotRead", "take the inner comment out",
            x => Sql.Raw<bool>("/* /* */ it's */ {A} > 1 AND {S} <> 'b' -- it's\n AND {A} < 9"), x => Sql.Raw<bool>("/* it's */ {A} > 1 AND {S} <> 'b' -- it's\n AND {A} < 9"), "/* it's */ \"A\" > 1 AND \"S\" <> 'b' -- it's\n AND \"A\" < 9"),
        OfAKey("ExpressionNotTranslated", AsSql, x => x.S.PadLeft(3), x => Sql.Raw<string>("lpad({S}, 3)"), "(lpad(\"S\", 3))"),
        Condition("PredicateNotTranslated", AsSql, x => x.S.StartsWith("a"), x => Sql.Raw<bool>("{S} LIKE 'a%'"), "\"S\" LIKE 'a%'"),
        Condition("EnumNotTranslated", AsSql, x => x.Mood == x.Later, x => Sql.Raw<bool>("{Mood} = {Later}"), "\"Mood\" = \"Later\""),
        Condition("NotAValueOfTheEnum", "Compare the property with a value of the enum.", x => (long)x.Mood == 4294967296L, x => x.Mood == Mood.Calm, "\"Mood\" = 0"),
        Condition("NotACharacter", "Compare the property with a char ('A')", x => x.C == 70000, x => x.C == 'A', "\"C\" = 'A'"),
        Condition("NotACharacter", AsSql, x => x.C == 70000, x => Sql.Raw<bool>("ascii({C}) = 65"), "ascii(\"C\") = 65"),
        Condition("ConversionNotTranslated", "Compare the property with a value of its own type (x.Amount == 2m", x => (int)x.D == 2, x => x.D == 2m, "\"D\" = 2.0"),
        Condition("WidenedByCoalesce", "Give the ?? a value of the property's own type (x.Total ?? 0L)", x => (x.L ?? 0.5) == 1.0, x => (x.L ?? 0L) == 1L, "coalesce(\"L\", 0) = 1"),
        Condition("WidenedByCoalesce", AsSql, x => (x.L ?? 0.5) == 1.0, x => Sql.Raw<bool>("coalesce({L}::double precision, 0.5) = 1"), "coalesce(\"L\"::double precision, 0.5) = 1"),
        Condition("CharacterBesideANumber", "Give the ?? a char (x.Grade ?? 'A')", x => (x.G ?? 65) == 65, x => (x.G ?? 'A') == 'A', "coalesce(\"G\", 'A') = 'A'"),
        Condition("CharacterBesideANumber", AsSql, x => (x.G ?? 65) == 65, x => Sql.Raw<bool>("coalesce(ascii({G}), 65) = 65"), "coalesce(ascii(\"G\"), 65) = 65"),
        Condition("CharacterComparedWithANumber", "Compare the property with a char (x.Grade == 'A')", x => x.C == x.A, x => x.C == 'A', "\"C\" = 'A'"),
        Condition("CharacterComparedWithANumber", AsSql, x => x.C == x.A, x => Sql.Raw<bool>("ascii({C}) = {A}"), "ascii(\"C\") = \"A\""),
        Condition("CodeOfAChar", "Use the char itself (x.Code + x.Grade)", x => x.S + (int)x.C == "a", x => x.S + x.C == "a", "(\"S\" || \"C\") = 'a'"),
        Condition("CodeOfAChar", AsSql, x => x.S + (int)x.C == "a65", x => x.S + Sql.Raw<string>("ascii({C})::text") == "a65", "(\"S\" || coalesce((ascii(\"C\")::text), '')) = 'a65'"),
        Condition("TwoKindsUnderObject", "Compare the property with, or give the ??, a value of its own type (x.Code == \"5\")", x => x.S == (object)5, x => x.S == "5", "\"S\" = '5'"),
        Condition("TwoKindsUnderObject", AsSql, x => x.S == (object)x.A, x => Sql.Raw<bool>("{S} = {A}::text"), "\"S\" = \"A\"::text"),
        Condition("TextBesideAnotherType", "Compare the property with a value of its own type", x => (object)x.Bytes == (object)"A", x => x.Bytes == new byte[] { 65 }, "\"Bytes\" = BYTEA E'\\\\x41'"),
        // Of a ?? the property is compared too: nothing writes a fallback of the type.
        Condition("TextBesideAnotherType", "Compare the property with a value of its own type;", x => ((object)x.Bytes ?? "A") == (object)"A", x => x.Bytes == new byte[] { 65 }, "\"Bytes\" = BYTEA E'\\\\x41'"),
        Condition("TextBesideAnotherType", AsSql, x => ((object)x.Bytes ?? "A") == (object)"A", x => Sql.Raw<bool>("coalesce({Bytes}, 'A') = 'A'"), "coalesce(\"Bytes\", 'A') = 'A'"),
        Condition("NumberMadeAnother", "Compare the property with a value of its own type (x.Count == 65)", x => (object)x.A == (object)65.5m, x => x.A == 65, "\"A\" = 65"),
        Condition("NumberMadeAnother", AsSql, x => (object)x.A == (object)65.5m, x => Sql.Raw<bool>("{A} = 65.5"), "\"A\" = 65.5"),
        Condition("NotFiniteBesideAnInteger", "Give the ?? a number (x.Count ?? 0.5)", x => (x.N ?? double.NaN) > 1, x => (x.N ?? 0.5) > 1, "coalesce(\"N\", 0.5) > 1"),
        Condition("NotFiniteBesideAnInteger", AsSql, x => (x.N ?? double.NaN) > 1, x => Sql.Raw<bool>("coalesce({N}::double precision, 'NaN') > 1"), "coalesce(\"N\"::double precision, 'NaN') > 1"),
        Condition("ConversionNotTranslated", AsSql, x => (int)x.D == 2, x => Sql.Raw<bool>("trunc({D}) = 2"), "trunc(\"D\") = 2"),
        Condition("MemberOfScalarNotTranslated", AsSql, x => x.At.Year == 2026, 
            x => Sql.Raw<int>("date_part('year', {At} AT TIME ZONE 'UTC')::integer") == 2026, "(date_part('year', \"At\" AT TIME ZONE 'UTC')::integer) = 2026"),
        OfAKey("NullHandedToMethod", "Write the value that is meant: an empty string (\"\") where a text is to be taken out", x => x.S.Replace("a", null), x => x.S.Replace("a", ""), "(replace(\"S\", 'a', ''))"),
        OfAKey("NullableHandedToMethod", "Say what a null stands for, x.Nick ?? \"\"", x => x.S.Replace("a", x.T), x => x.S.Replace("a", x.T ?? ""), "(replace(\"S\", 'a', coalesce(\"T\", '')))"),
        Condition("NullableHandedToMethod", "or leave those rows out with a null test in front",
            x => x.S.Replace("a", x.T) == "b", x => x.T != null && x.S.Replace("a", x.T) == "b", "(\"T\" IS NOT NULL AND replace(\"S\", 'a', \"T\") = 'b')"),
        OfAKey("NullableHandedToMethod", "or write the expression as SQL", x => x.S.Replace("a", x.T), x => Sql.Raw<string>("replace({S}, 'a', {T})"), "(replace(\"S\", 'a', \"T\"))"),
        Condition("TextOfAValue", "Compare the property by itself", x => x.S + x.D == "a2", x => x.D == 2m, "\"D\" = 2.0"),
        Condition("TextOfAValue", "or write its text as SQL with the property's path", x => x.S + x.D == "a2", x => x.S + Sql.Raw<string>("trunc({D})::text") == "a2", "(\"S\" || coalesce((trunc(\"D\")::text), '')) = 'a2'"),
        // PostgreSQL takes the text of neither in an index (#655); its package's WaysOutLiveTests has the server's word for each type.
        Condition("TextOfAValue", "A database may reject the text of a date, a TimeSpan or an enum in an index or a constraint: compare the property by itself there",
            x => x.S + x.On == "a2026-01-02", x => x.S == "a" && x.On == new DateOnly(2026, 1, 2), "(\"S\" = 'a' AND \"On\" = DATE '2026-01-02')"),
        Condition("TextOfAValue", "or an enum in an index or a constraint: compare the property by itself there",
            x => x.S + x.Mood == "aCalm", x => x.S == "a" && x.Mood == Mood.Calm, "(\"S\" = 'a' AND \"Mood\" = 0)"),
        Condition("TextOfAnIntegerStoredOtherwise", "Compare the property by itself", x => x.S + x.Cents == "a5", x => x.Cents == 5, "\"Cents\" = 5.0"),
        Condition("TextOfAnIntegerStoredOtherwise", "or write its text as SQL with the property's path",
            x => x.S + x.Cents == "a5", x => x.S + Sql.Raw<string>("trunc({Cents})::text") == "a5", "(\"S\" || coalesce((trunc(\"Cents\")::text), '')) = 'a5'"),
        // A type by a name its package does not know is one it has not measured (#715).
        Unmeasured("Put Sql.Unchecked(…) around that part of the lambda", x => Sql.Unchecked(x.S == "a"), "WHERE \"S\" = 'a';"),
        Unmeasured("Or write that part as SQL with the property's path", x => Sql.Raw<bool>("{S} = 'a'"), "WHERE \"S\" = 'a';"),
        // Another type for the property is no migration for its column (#771).
        Tagged("Use a Dictionary<String, String> in its place, and for the property where its type holds none, and fill it in an order of your own", m =>
            m.Entity<TaggedInOrder>().DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Pairs == FilledInOrder, name: "ix")])),
        Tagged("Or write the comparison as SQL with the property's path", m =>
            m.Entity<TaggedInOrder>().DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => Sql.Raw<bool>("{Pairs} = HSTORE '\"b\"=>\"1\",\"a\"=>\"2\"'"), name: "ix")])),
        new("SchemaKitStrings.NoOrderThatLasts", "Use a List<String> in its place, and for the property where its type holds none, and fill it in an order of your own")
        {
            Refused = OverASet(), Before = Listed, Followed = OverTags(x => x.Tags == TagsInOrder), Writes = "WHERE \"Tags\" = ARRAY['b','a']::text[];",
        },
        Reaching("Store the property in a type that holds the value, with HasConversion<T>() or HasColumnType(…)", Both(Where(x => x.Mood == Mood.Wild), m => m.Entity<Ware>().Property(x => x.Mood).HasColumnType("integer")), "WHERE \"Mood\" = 65536;"),
        Reaching("with HasConversion<T>()", Both(Where(x => x.Mood == Mood.Wild), m => m.Entity<Ware>().Property(x => x.Mood).HasConversion<long>()), "WHERE \"Mood\" = 65536;"),
        Reaching("Or put Sql.Unchecked(…) around the comparison: the declaration then means what the same lambda means", Both(Where(x => Sql.Unchecked(x.Mood == Mood.Wild)), OfASmallint), "WHERE \"Mood\" = 0;"),
        // PostgreSQL's package says which enum that is, and its tests follow its own way.
        new("SchemaKitStrings.OrderOfAnEnum", "Or put Sql.Unchecked(…) around the comparison")
        {
            Refused = Where(x => x.Mood > Mood.Calm), Before = Wares, Followed = Where(x => Sql.Unchecked(x.Mood > Mood.Calm)), Writes = "WHERE \"Mood\" > 'calm'::mood;",
            Provider = options => options.UseNpgsql("Host=nowhere", o => { o.UseSchemaKit(); o.MapEnum<Mood>("mood"); }),
        },
        // PostgreSQL's package says which types those are, and its tests follow the way to the rows (#688).
        OfAKey("NotJoined", "Or put Sql.Unchecked(…) around the key", x => x.S + x.Tags, x => Sql.Unchecked(x.S + x.Tags), "((\"S\" || \"Tags\"))"),
        OfAKey("NotJoined", "write the key as SQL with the properties' paths", x => x.D + x.S + x.Tags, x => Sql.Raw<string>("{D}::text || {S} || {Tags}"), "(\"D\"::text || \"S\" || \"Tags\")"),
        OfAKey("NotJoinedInAQuery", "Write the key as SQL with the properties' paths", x => x.Tags + "a", x => Sql.Raw<string>("{Tags} || ARRAY['a']"), "(\"Tags\" || ARRAY['a'])"),
        new("SchemaKitStrings.JoinedAsNoText", "Write the text of each as SQL with the property's path")
        {
            Refused = Both(Where(x => x.S + "-" + x.A == "{}-1"), Json), Before = Both(Wares, Json),
            Followed = Both(Where(x => Sql.Raw<string>("{S}::text") + "-" + x.A == "{}-1"), Json), Writes = "WHERE ((coalesce((\"S\"::text), '') || '-') || \"A\") = '{}-1';",
        },
        // Which members are read as JSON is that package's to say as well (#693).
        new("SchemaKitStrings.MembersJoinedAsJson", "Read each out of the document as a text by SQL with the path of the document")
        {
            Refused = Both(Where(x => x.S + x.Papers.Title == "a-b"), JsonTitle), Before = Both(Wares, JsonTitle),
            Followed = Both(Where(x => x.S + Sql.Raw<string>("{Papers} ->> 'Title'") == "a-b"), JsonTitle), Writes = "WHERE (\"S\" || coalesce((\"Papers\" ->> 'Title'), '')) = 'a-b';",
        },
        OfAKey("LiteralNotTranslated", AsSql, x => x.S + Some, x => Sql.Raw<string>("{S} || '-1'"), "(\"S\" || '-1')"),
    ];

    internal static readonly WaysOut Out = new(RefusalTableTests.Npgsql, Rows);

    public static IEnumerable<object[]> Ways => Out.Ways;

    [TestMethod, DynamicData(nameof(Ways))]
    public void The_way_a_message_names_is_a_migration(string way) => Out.Follow(way);

    [TestMethod]
    public void Every_way_out_a_message_names_is_followed()
        => Out.Accounts_for(typeof(SchemaKitStrings), RefusalTableTests.Rows, Elsewhere);

    private const string APackagesAuthor = "to whoever writes a package: a declaration type, a contributor, a dialect, a reader or a rewriter that breaks the contract, and nothing a consumer declares";

    private static readonly (string By, string[] Messages)[] Elsewhere =
    [
        // The wiring.
        ("C03_no_schemakit_fails_at_the_declaration", ["NotWired"]),
        ("The_kernels_call_alone_is_refused_where_a_PostgreSQL_object_is_declared", ["NotWiredForOwner"]),
        ("A_package_of_another_version_is_refused_with_both_versions_and_both_names", ["MixedVersions"]),
        ("C05_replace_service_before_schemakit_becomes_the_inner", ["DisplacedByReplaceService", "NotOutermost"]),
        ("C14_internal_service_provider_with_schemakit_added", ["InternalServiceProviderWithoutServices", "NoInnerRegistration"]),
        ("C29_a_provider_whose_convention_plugin_was_taken_away_is_refused", ["InternalServiceProviderWithoutPlugin"]),
        ("Every_way_of_building_a_context_ends_in_the_object_or_in_a_refusal_that_is_true", ["SingletonBehind", "OnlyKeyedRegistrations"]),
        ("An_assembly_without_the_reference_passes", ["LegacyPackageReferenced"]),
        ("One_model_with_a_check_of_the_provider_works_on_both", ["NoContributorForOwner"]),
        ("Migrations_add_and_Migrate_say_the_same", ["AcknowledgedWithoutSchemaKit"]),
        ("A_null_test_on_a_complex_property_is_refused_with_the_member_EF_Core_tests_named", ["PathEndsOnComplexProperty: test the member EF Core's own query tests", "PathEndsOnComplexProperty: test its discriminator"]),
        ("AddSchemaContributor's own tests: which package has the kind, the kernel does not know", ["NeedsWhatNothingBrings: register that package"]),
        ("the newer version of the package, which reads what this one refuses", ["DeclarationPropertyNotRead", "UnknownEpoch"]),

        // The declarations, read and amended.
        ("Redeclare_refuses_a_function_that_returns_null", ["AmendReturnedNull"]),
        ("On_an_entity_type_two_under_one_name_are_two_kinds_and_the_message_says_so", ["NameIsAmbiguous"]),
        ("What_the_refusal_of_two_under_one_name_says_to_pick_by_picks_one", ["ModelNameIsAmbiguous"]),
        ("What_a_late_convention_declares_with_a_lambda_is_refused_where_the_model_is_built_and_the_way_out_works", ["DeclaredAfterBinding: Declare it at the end of OnModelCreating"]),
        ("An_entity_type_that_only_a_late_convention_adds_goes_into_the_model_first", ["DeclaredAfterBinding: add it in OnModelCreating as well"]),
        ("What_a_late_convention_changes_with_a_lambda_is_refused_and_the_way_out_works", ["RedeclaredAfterBinding"]),
        ("A_lambda_that_is_not_bound_is_found_in_every_property_and_written_once_it_is_bound", ["TemplateNotBound"]),
        ("SQL_without_a_column_path_is_taken_on_the_model_also_with_braces_handed_over_as_a_segment", ["ColumnOnTheModel", "LambdaOnTheModel"]),

        // A snapshot.
        (nameof(The_files_of_a_preview_1_migration_are_deleted_and_the_model_scaffolded_again), ["UnknownFormatVersion"]),
        (nameof(A_snapshot_edited_by_hand_is_read_once_it_is_put_right), ["DeclaredTwice(first, second, name)", "StoredColumnOnTheModel", "ModelOwnerAnnotationOnAnEntityType", "TableOwnerAnnotationOnTheModel"]),

        // An object of 5.x's that nothing replaces (#479).
        ("Something_declared_with_its_name_on_its_table_is_in_its_place", ["LegacyObjectsGoWithNothingInTheirPlace: declare it"]),
        ("The_owner_speaks_for_the_table_of_an_owned_type", ["LegacyObjectsGoWithNothingInTheirPlace: confirm the drop at the end of OnModelCreating"]),
        ("A_table_excluded_from_migrations_stays_when_the_model_leaves_it", ["TablesThatStay"]),

        // One migration made several.
        ("The_way_out_is_two_migrations", ["StaysWhileWhatItNeedsDoesNot"]),
        ("In_three_migrations_the_table_is_changed_and_the_index_is_there", ["CreateOnARebuiltTable"]),
        (nameof(An_operation_nobody_knows_is_a_migration_of_its_own_between_two), ["UnknownOperation"]),
        (nameof(What_another_differ_puts_in_the_way_is_two_migrations), ["MadeBeforeWhatItMayNeed", "DroppedBeforeWhatUsesIt"]),

        // An operation of 5.x's, and the way a migration is applied.
        (nameof(An_operation_of_5x_is_replaced_by_its_statement), ["UnreplayedLegacyOperation", "RewritersAnnotationInside"]),
        ("An_idempotent_script_is_refused_and_no_other_way", ["NotKnownToCarry"]),

        ("no contributor of this repository asks for a member's collation; SchemaResolverTests has the refusal", ["JsonMemberStatesACollation"]),
        ("the verifier, which refuses no migration", ["VerifyWithoutSchemaKit", "DifferentWithoutAFacet"]),
        (APackagesAuthor,
        [
            "DropIfExists", "EmptyDeclarationName", "EmptyDeclarationSchema", "ReadLostTheHeader", "ReadChangedTheDeclaration",
            "ContributorNotDerived", "TableOwnerOnTheModel", "ModelOwnerOnAnEntityType", "ClaimsReturnedNull", "CheckReturnedNull", "CheckReturnedANullFinding", "SaidOfReturnedNull", "LegacyReaderReturnedNull",
            "TwoReadersForOneAnnotation", "RebuildBeforeTables", "RenameBeforeTablesCollides", "PlanReturnedNull", "ImpactReturnedNull", "InPlaceWithoutStatements",
            "StatementsWithoutInPlace", "ContributorWithoutPlacement", "TwoRewritersForOneOperation", "LegacyRewriterChangedTheOperation", "LegacyRewriterTookOffAnother",
            "LegacyRewriterRevalued", "LegacyRewriterAdded", "TwoRewritersForOneAnnotation",
        ]),
    ];

    // ── The ways that are no model's ──

    /// <summary>
    /// A snapshot of <c>11.0.0-preview.1</c> (#572): <c>migrations remove</c> asks of the snapshot
    /// what every diff asks and is refused with it, so the files go by hand. Where the migrations
    /// that hold a declaration were the first, the model without a snapshot is scaffolded; where a
    /// migration stood before them, the snapshot is the one it was written with, or the table would
    /// be created a second time.
    /// </summary>
    [TestMethod]
    public void The_files_of_a_preview_1_migration_are_deleted_and_the_model_scaffolded_again()
    {
        var model = Declared(pg => [pg.BTree(x => x.A, name: "ix")]);
        var held = Leaving.Written(RefusalTableTests.Npgsql, model);
        foreach (var entity in ((IMutableModel)held).GetEntityTypes())
        foreach (var annotation in entity.GetAnnotations().Where(annotation => annotation.Name.StartsWith("CodoMetis:", StringComparison.Ordinal)).ToList())
            entity.SetAnnotation(annotation.Name, ((string)annotation.Value!).Replace("\"v\":3", "\"v\":2", StringComparison.Ordinal));

        using var now = Leaving.Context(RefusalTableTests.Npgsql, model);
        foreach (var answer in Leaving.Ask(now, held))
        {
            Assert.IsNotNull(answer.Refusal, answer.Way);
            StringAssert.Contains(answer.Refusal.Message, "delete the files of those migrations, put the model snapshot back as it was before them, or delete it where they were the first");
        }

        CollectionAssert.AreEqual(
            new[] { nameof(CreateTableOperation), "CREATE INDEX ix ON wares (\"A\");" },
            now.GetService<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(now)).Select(operation => operation is SqlOperation sql ? sql.Sql : operation.GetType().Name).ToList());
    }

    [TestMethod]
    public void Behind_an_earlier_migration_the_snapshot_goes_back_to_the_one_from_before_and_the_table_is_not_created_again()
    {
        using var now = Leaving.Context(RefusalTableTests.Npgsql, Declared(pg => [pg.BTree(x => x.A, name: "ix")]));
        var answers = Leaving.Ask(now, Leaving.Written(RefusalTableTests.Npgsql, Wares));

        foreach (var answer in answers) Assert.IsNull(answer.Refusal, answer.Way);
        CollectionAssert.AreEqual(new[] { "CREATE INDEX ix ON wares (\"A\");" }, answers[0].Shape.ToList());
        CollectionAssert.AreEqual(new[] { "DROP INDEX ix;" }, answers[1].Shape.ToList());
    }

    /// <summary>What only a hand puts into a snapshot is put right by hand, as each message says: one copy deleted, the annotation moved, or taken off.</summary>
    [TestMethod]
    public void A_snapshot_edited_by_hand_is_read_once_it_is_put_right()
    {
        TestRoutine routine = new([]) { Name = "saw" };
        PgIndex.BTree index = new([new BTreeKey(new KeyTarget.Column("A"))]) { Name = "IX_wares_A" };
        var unnamed = index with { Name = null };
        var model = With(m => { m.Entity<Ware>().DeclarePostgresUnchecked([index]); m.Model.Declare([routine]); });
        using var now = Leaving.Context(RefusalTableTests.Npgsql, model);

        IMutableModel Snapshot() => (IMutableModel)Leaving.Written(RefusalTableTests.Npgsql, model);
        static IMutableEntityType Type(IMutableModel of) => of.FindEntityType(typeof(Ware).FullName!)!;
        static void Put(IMutableAnnotatable on, ISchemaObject declaration) => on.SetAnnotation(DeclarationCodec.Key(declaration), (string)DeclarationCodec.Value(declaration));
        static void Take(IMutableAnnotatable from, ISchemaObject declaration) => Assert.IsNotNull(from.RemoveAnnotation(DeclarationCodec.Key(declaration)));

        void Holds(string message, Action<IMutableModel> edit, Action<IMutableModel> putRight)
        {
            var held = Snapshot();
            edit(held);
            foreach (var answer in Leaving.Ask(now, (IModel)held)) Assert.IsTrue(Messages.Says($"SchemaKitStrings.{message}", answer.Refusal?.Message ?? ""), $"{message}, {answer.Way}: {answer.Refusal}");

            held = Snapshot();
            edit(held);
            putRight(held);
            foreach (var answer in Leaving.Ask(now, (IModel)held))
            {
                Assert.IsNull(answer.Refusal, $"{message}, {answer.Way}: {answer.Refusal?.Message}");
                Assert.IsEmpty(answer.Operations, $"{message}, {answer.Way}: {string.Join(", ", answer.Shape)}");
            }
        }

        Holds("DeclaredTwice(first, second, name)", m => Put(Type(m), unnamed), m => Take(Type(m), unnamed));
        Holds("DeclaredTwice(first, second, name)", m => Put(Type(m), unnamed with { }), m => Take(Type(m), unnamed));

        Holds("ModelOwnerAnnotationOnAnEntityType", m => { Take(m, routine); Put(Type(m), routine); }, m => { Take(Type(m), routine); Put(m, routine); });
        Holds("ModelOwnerAnnotationOnAnEntityType", m => Put(Type(m), routine), m => Take(Type(m), routine));

        // A routine whose SQL names a column by a path, which no routine of the samples has: the stored text of another object.
        TestModelObject touch = ModelDeclarationModels.Touch with { Body = SqlTemplate.Raw("SELECT 1") };
        void ByAPath(IMutableModel m)
        {
            Put(m, touch);
            var stored = m.GetAnnotations().Single(annotation => annotation.Name == DeclarationCodec.Key(touch));
            m.SetAnnotation(stored.Name, ((string)stored.Value!).Replace("""{"raw":"SELECT 1"}""", """{"col":"Name"}""", StringComparison.Ordinal));
        }

        Holds("StoredColumnOnTheModel", ByAPath, m => Take(m, touch));

        Holds("TableOwnerAnnotationOnTheModel", m => { Take(Type(m), index); Put(m, index); }, m => { Take(m, index); Put(Type(m), index); });
        Holds("TableOwnerAnnotationOnTheModel", m => Put(m, index), m => Take(m, index));
    }

    private sealed class YardWithoutADomain : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Thing>().ToTable("Thing", "yard");
    }

    private sealed class YardWithADomain : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            YardWithoutADomain.Build(modelBuilder);
            modelBuilder.Model.Declare([new TestDomain("integer") { Name = "dom", Schema = "yard" }]);
        }
    }

    private sealed class Nothing : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) { }
    }

    private static List<string> Diff<TFrom, TTo>(Action<IServiceCollection> differ) where TFrom : IPlanModel where TTo : IPlanModel
    {
        using var from = SchemaOperationPlannerTests.Context<TFrom>(more: differ);
        using var to = SchemaOperationPlannerTests.Context<TTo>(more: differ);
        return SchemaOperationPlannerTests.Describe(to.GetService<IMigrationsModelDiffer>().GetDifferences(SchemaOperationPlannerTests.Model(from), SchemaOperationPlannerTests.Model(to)));
    }

    private static void SchemasLast(IServiceCollection services) => OrderedPlanTests.MoreAndSchemasLast(services);

    private static void SequencesFirst(IServiceCollection services) => OrderedPlanTests.MoreAndSequencesFirst(services);

    /// <summary>Another package's differ puts what an object of the tables' own needs behind the table, or drops it ahead of one: each half by itself is a migration, there and back.</summary>
    [TestMethod]
    public void What_another_differ_puts_in_the_way_is_two_migrations()
    {
        var made = Assert.ThrowsExactly<InvalidOperationException>(() => Diff<Nothing, YardWithADomain>(SchemasLast));
        StringAssert.Contains(made.Message, "Make it two migrations: the change of the tables, and then the declaration.");
        CollectionAssert.AreEqual(new[] { nameof(CreateTableOperation), nameof(EnsureSchemaOperation) }, Diff<Nothing, YardWithoutADomain>(SchemasLast));
        CollectionAssert.AreEqual(new[] { "CREATE DOMAIN yard.dom AS integer;" }, Diff<YardWithoutADomain, YardWithADomain>(SchemasLast));
        CollectionAssert.AreEqual(new[] { "DROP DOMAIN yard.dom;" }, Diff<YardWithADomain, YardWithoutADomain>(SchemasLast));
        CollectionAssert.AreEqual(new[] { nameof(DropTableOperation) }, Diff<YardWithoutADomain, Nothing>(SchemasLast));

        var dropped = Assert.ThrowsExactly<InvalidOperationException>(() => Diff<OrderedModels.Coded, Nothing>(SequencesFirst));
        StringAssert.Contains(dropped.Message, "Make it two migrations: take the declaration out of the model and add one, and then take out what it needs.");
        CollectionAssert.AreEqual(new[] { "DROP CODE code;" }, Diff<OrderedModels.Coded, OrderedModels.NumbersAlone>(SequencesFirst));
        CollectionAssert.AreEqual(new[] { nameof(DropSequenceOperation), nameof(DropTableOperation) }, Diff<OrderedModels.NumbersAlone, Nothing>(SequencesFirst));
        CollectionAssert.AreEqual(new[] { "CREATE CODE code;" }, Diff<OrderedModels.NumbersAlone, OrderedModels.Coded>(SequencesFirst));
    }

    /// <summary>Another package's differ, with an operation nobody knows for a comment that changes.</summary>
    private static void StrangeForAComment(IServiceCollection services) => services.AddScoped<IMigrationsModelDiffer, StrangeForACommentDiffer>();

    private sealed class Guarded : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Thing>().Metadata.Declare([new TestGuard.Trigger("Name") { Name = "tr" }]);
    }

    private sealed class GuardedAndStrange : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) { Guarded.Build(modelBuilder); modelBuilder.Entity<Thing>().HasAnnotation(StrangeForACommentDiffer.Mark, true); }
    }

    private sealed class Unguarded : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Thing>();
    }

    private sealed class Strange : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Thing>().HasAnnotation(StrangeForACommentDiffer.Mark, true);
    }

    /// <summary>
    /// "A migration of its own" was the advice, and the model still declared its objects then: the
    /// operation alone was refused in the same words.
    /// </summary>
    [TestMethod]
    public void An_operation_nobody_knows_is_a_migration_of_its_own_between_two()
    {
        foreach (var refused in new Func<object>[] { Diff<Unguarded, GuardedAndStrange>, Diff<Guarded, GuardedAndStrange> })
            StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(refused).Message, "take the declarations out of the model and add a migration, add the one that holds the operation, and declare the objects again in a third.");

        static List<string> Diff<TFrom, TTo>() where TFrom : IPlanModel where TTo : IPlanModel => WaysOutTests.Diff<TFrom, TTo>(StrangeForAComment);

        CollectionAssert.AreEqual(new[] { "DROP TRIGGER tr ON \"Thing\";" }, Diff<Guarded, Unguarded>());
        CollectionAssert.AreEqual(new[] { nameof(StrangeOperation) }, Diff<Unguarded, Strange>());
        CollectionAssert.AreEqual(new[] { "CREATE TRIGGER tr ON \"Thing\" (\"Name\");" }, Diff<Strange, GuardedAndStrange>());

        CollectionAssert.AreEqual(new[] { "DROP TRIGGER tr ON \"Thing\";" }, Diff<GuardedAndStrange, Strange>());
        CollectionAssert.AreEqual(new[] { nameof(StrangeOperation) }, Diff<Strange, Unguarded>());
    }

    /// <summary>The operation in the migration's code is replaced by the statement 5.x wrote, or, inside another, taken out of it and written behind it.</summary>
    [TestMethod]
    public void An_operation_of_5x_is_replaced_by_its_statement()
    {
        const string statement = "ALTER TABLE wares ADD CONSTRAINT ak UNIQUE (\"A\", \"Period\" WITHOUT OVERLAPS);";
        using var context = Leaving.Context(RefusalTableTests.Npgsql, Wares);
        var generator = context.GetService<IMigrationsSqlGenerator>();
        AddUniqueConstraintOperation Stamped()
        {
            AddUniqueConstraintOperation operation = new() { Name = "ak", Table = "wares", Columns = ["A", "Period"] };
            operation.AddAnnotation("CustomTemporal:WithoutOverlaps", "Period");
            return operation;
        }

        CreateTableOperation Table(params AddUniqueConstraintOperation[] constraints)
        {
            CreateTableOperation table = new() { Name = "wares", Columns = { new AddColumnOperation { Name = "A", Table = "wares", ClrType = typeof(int), ColumnType = "integer" } } };
            table.UniqueConstraints.AddRange(constraints);
            return table;
        }

        foreach (var refused in new MigrationOperation[] { Stamped(), Table(Stamped()) })
            StringAssert.Contains(
                Assert.ThrowsExactly<InvalidOperationException>(() => generator.Generate([refused], model: null)).Message,
                "or replace the operation in the migration with migrationBuilder.Sql(…) of the statement 5.x wrote for it.");

        Assert.AreEqual(statement, generator.Generate([new SqlOperation { Sql = statement }], model: null).Single().CommandText.Trim());
        Assert.AreEqual(statement, generator.Generate([Table(), new SqlOperation { Sql = statement }], model: null)[^1].CommandText.Trim());
    }
}
