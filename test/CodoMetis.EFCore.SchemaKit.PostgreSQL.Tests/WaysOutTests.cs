using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

public interface ILabelled
{
    string Tag { get; }
}

/// <summary>An enum in a type of PostgreSQL's, which has an order of its own for it (#720).</summary>
public enum CabinRank { Low, Medium, High }

public sealed class Cabin : ILabelled
{
    public int Id { get; set; }
    public int A { get; set; }
    public string T { get; set; } = "";
    public NpgsqlRange<DateOnly> Open { get; set; }
    public string[] Tags { get; set; } = [];
    public decimal Price { get; set; }
    public NpgsqlPoint Spot { get; set; }
    public TimeSpan At { get; set; }
    public DateTime Due { get; set; }

    /// <summary>In a column without a time zone.</summary>
    public DateTime Closed { get; set; }
    public DateTime Day { get; set; }
    public DateTimeOffset Hour { get; set; }
    public NpgsqlCircle Zone { get; set; }
    public NpgsqlCircle[] Zones { get; set; } = [];
    public NpgsqlPath Route { get; set; } = new(new NpgsqlPoint(0, 0));

    /// <summary>In a numeric.</summary>
    public double Ratio { get; set; }
    public double? Share { get; set; }

    /// <summary>A generated column, of the models that say what it is generated from.</summary>
    public string? Shout { get; set; }

    /// <summary>In an enum type of PostgreSQL's.</summary>
    public CabinRank Rank { get; set; }

    public FolderContent Content { get; set; } = new();

    string ILabelled.Tag => T;
}

/// <summary>
/// Every way out a message of the package's names, followed (#554, #553, #572), as the kernel's
/// <c>WaysOutTests</c> follows the kernel's. <c>WaysOutLiveTests</c> asks the server of those that
/// end in SQL written by hand.
/// </summary>
[TestClass]
public sealed class WaysOutTests
{
    private static readonly Action<ModelBuilder> Zoned = Both(Where(x => (Sql.Raw<DateTime?>("{Closed}") ?? x.Day) > x.Due), m => m.Entity<Cabin>(cabins =>
    {
        cabins.Property(x => x.Closed).HasColumnType("timestamp with time zone");
        cabins.Property(x => x.Day).HasColumnType("timestamp with time zone");
    }));

    private static void Npgsql(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => { o.UseSchemaKit(); o.MapEnum<CabinRank>("cabin_rank"); });

    internal static void Cabins(ModelBuilder modelBuilder)
    {
        var cabin = modelBuilder.Entity<Cabin>().ToTable("cabins").Ignore(x => x.Shout).ComplexProperty(x => x.Content, c => { c.ToJson(); c.ComplexProperty(x => x.Counts); });
        cabin.Property(x => x.At).HasColumnType("time");
        cabin.Property(x => x.Day).HasColumnType("date");
        cabin.Property(x => x.Hour).HasColumnType("timetz");
        cabin.Property(x => x.Closed).HasColumnType("timestamp without time zone");
        cabin.Property(x => x.Ratio).HasColumnType("numeric");
        cabin.Property(x => x.Share).HasColumnType("numeric");
    }

    private static Action<ModelBuilder> Declared(Func<PgSchema<Cabin>, IPgDeclaration<Cabin>> declare) => m => { Cabins(m); m.Entity<Cabin>().DeclarePostgres(pg => [declare(pg)]); };

    private static Action<ModelBuilder> Records(params IPostgresObject[] declared) => m => { Cabins(m); m.Entity<Cabin>().DeclarePostgresUnchecked(declared); };

    private static Action<ModelBuilder> Where(Expression<Func<Cabin, bool>> where) => Declared(pg => pg.BTree(x => x.A, where: where, name: "ix"));

    private static WayOut Row(string message, string says, Action<ModelBuilder> refused, Action<ModelBuilder> followed, string writes, Action<ModelBuilder>? before = null)
        => new($"PgStrings.{message}", says) { Refused = refused, Before = before ?? Cabins, Followed = followed, Writes = writes };

    private static PgIndex.BTree Collated(string? schema, string? name) => new([new BTreeKey(new KeyTarget.Column("T")) { CollationSchema = schema, Collation = name }]) { Name = "ix" };

    private static Action<ModelBuilder> Typed(string storeType) => m =>
    {
        if (storeType == "citext") m.HasPostgresExtension("citext");
        m.Entity<Cabin>().Property(x => x.T).HasColumnType(storeType);
    };

    private static Action<ModelBuilder> Both(Action<ModelBuilder> first, Action<ModelBuilder> second) => m => { first(m); second(m); };

    private static WayOut Of(string storeType, string message, string says, Action<ModelBuilder> refused, Action<ModelBuilder> followed, string writes)
        => new($"PgStrings.{message}", says) { Refused = Both(refused, Typed(storeType)), Before = Both(Cabins, Typed(storeType)), Followed = followed, Writes = writes };

    private static readonly Action<ModelBuilder> OnT = Declared(pg => pg.BTree(x => x.T, name: "ix"));
    private static readonly Action<ModelBuilder> OnShout = Declared(pg => pg.BTree(x => x.Shout, name: "ix"));
    private static readonly Action<ModelBuilder> SameT = Declared(pg => pg.Exclusion(pg.Equal(x => x.T).Overlaps(x => x.Open), name: "ex"));

    private static Action<ModelBuilder> Generated(bool stored) => m => m.Entity<Cabin>().Property(x => x.Shout).HasComputedColumnSql("upper(\"T\")", stored);

    private static void AsADouble(ModelBuilder m) => m.Entity<Cabin>().Property(x => x.Ratio).HasColumnType("double precision");

    private static void Money(ModelBuilder m) => m.Entity<Cabin>().Property(x => x.Price).HasColumnType("money");

    private static void Interval(ModelBuilder m) => m.Entity<Cabin>().Property(x => x.At).HasColumnType("interval");

    // An amount in the condition of an index is the server's to reject (42P17, #689), and a guard's takes one.
    private static Action<ModelBuilder> Guarded(Expression<Func<Cabin, bool>> when) => m =>
    {
        Cabins(m);
        Money(m);
        m.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
        m.Entity<Cabin>().DeclarePostgres(pg => [pg.DeleteGuard("rc", when: when)]);
    };

    private static void OnPostgres18(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => { o.UseSchemaKit(); o.SetPostgresVersion(18, 0); });

    private const string AsText = "read the member's text with SQL written by hand, the document by its property's path";

    private static readonly WayOut[] Rows =
    [
        // ── Where it is written ──
        Row("ExclusionOfEqualityOnly", "declare that instead",
            m => Records(new PgExclusion.Gist([new ExclusionElement(new KeyTarget.Column("A"), new ExclusionOperator("="))]) { Name = "ux" })(m),
            Declared(pg => pg.Unique(x => x.A, name: "ux")), "CREATE UNIQUE INDEX ux ON cabins (\"A\");"),
        Row("UncheckedEquality", "For an element compared by '=', call Equal.",
            Declared(pg => pg.Exclusion(pg.WithUncheckedOperator(x => x.A, "=").Overlaps(x => x.Open), name: "ex")),
            Declared(pg => pg.Exclusion(pg.Equal(x => x.A).Overlaps(x => x.Open), name: "ex")), "EXCLUDE USING gist (\"A\" WITH =, \"Open\" WITH &&);"),
        Row("IncludeTakesAProperty", "An expression can be a key.",
            Declared(pg => pg.BTree(x => x.A, include: [x => x.T.ToLower()], name: "ix")),
            Declared(pg => pg.BTree([pg.Key(x => x.A), pg.Key(x => x.T.ToLower())], name: "ix")), "(\"A\", (lower(\"T\")));"),
        Row("ReadThroughAnotherMember", "Declare it on Cabin itself, with PgSchema<Cabin> or inside its DeclarePostgres.",
            Declared(_ => PgSchema.For<ILabelled>().BTree(x => x.Tag, name: "ix")),
            Declared(_ => PgSchema.For<Cabin>().BTree(x => x.T, name: "ix")), "CREATE INDEX ix ON cabins (\"T\");"),
        Row("CollationSchemaWithoutACollation", "Name the collation beside its schema",
            m => Records(Collated("ext", null))(m), Records(Collated("ext", "note_c")), "(\"T\" COLLATE ext.note_c);"),
        Row("CollationSchemaWithoutACollation", "or leave both out for the column's own", m => Records(Collated("ext", null))(m), Records(Collated(null, null)), "CREATE INDEX ix ON cabins (\"T\");"),

        // ── A value the column cannot hold ──
        Row("NoTimeOfDay", "Compare it with a value within the day", Where(x => x.At > TimeSpan.FromHours(25)), Where(x => x.At > TimeSpan.FromHours(23)), "WHERE \"At\" > TIME '23:00:00';"),
        Row("NoNumeric", "Compare it with a number the column holds", Where(x => x.Ratio < double.PositiveInfinity), Where(x => x.Ratio < 1e6), "WHERE \"Ratio\" < 1000000.0;"),
        Row("NoNumeric", "store the property as a floating-point number, with HasColumnType(\"double precision\")", Where(x => x.Ratio != double.NaN),
            Both(Where(x => x.Ratio != double.NaN), AsADouble), "WHERE \"Ratio\" <> 'NaN';"),
        Row("CutByNumeric", "Compare it with", Where(x => x.Ratio > double.Epsilon), Where(x => x.Ratio > 0), "WHERE \"Ratio\" > 0.0;"),
        Row("CutByNumeric", "store the property as a floating-point number, with HasColumnType(\"double precision\")", Where(x => x.Ratio > double.Epsilon),
            Both(Where(x => x.Ratio > double.Epsilon), AsADouble), "WHERE \"Ratio\" > 4.9406564584124654E-324;"),
        Row("TwoNumbers", "Make the property a decimal in C#", Where(x => x.Ratio == 0.1), Where(x => x.Price == 0.1m), "WHERE \"Price\" = 0.1;"),
        Row("TwoNumbers", "read the column as a floating-point number in SQL written by hand", Where(x => x.Ratio == 0.1), Where(x => Sql.Raw<bool>("{Ratio}::double precision = 0.1")),
            "WHERE \"Ratio\"::double precision = 0.1;"),
        Row("TwoNumbers", "for a key with a fallback", Declared(pg => pg.Unique(x => x.Share ?? 0.1, name: "ix")), Declared(pg => pg.Unique(x => Sql.Raw<double>("coalesce({Share}::double precision, 0.1)"), name: "ix")),
            "((coalesce(\"Share\"::double precision, 0.1)));"),
        Row("ColumnCuts", "Write 2026-01-02T00:00:00 instead", Where(x => x.Day == new DateTime(2026, 1, 2, 3, 4, 5)), Where(x => x.Day == new DateTime(2026, 1, 2)), "WHERE \"Day\" = DATE '2026-01-02';"),
        Row("ColumnCuts", "with <= in place of <", Where(x => x.Day < new DateTime(2026, 1, 2, 3, 4, 5)), Where(x => x.Day <= new DateTime(2026, 1, 2)), "WHERE \"Day\" <= DATE '2026-01-02';"),
        Row("ColumnCuts", "and with > in place of >=", Where(x => x.Day >= new DateTime(2026, 1, 2, 3, 4, 5)), Where(x => x.Day > new DateTime(2026, 1, 2)), "WHERE \"Day\" > DATE '2026-01-02';"),
        Row("ColumnCuts", "and with < in place of <=",
            Both(Where(x => x.At <= new TimeSpan(-10000001)), Interval), Both(Where(x => x.At < TimeSpan.FromSeconds(-1)), Interval), "WHERE \"At\" < INTERVAL '-00:00:01';", Both(Cabins, Interval)),
        Row("ColumnCuts", "with >= in place of >",
            Both(Where(x => x.At > new TimeSpan(-10000001)), Interval), Both(Where(x => x.At >= TimeSpan.FromSeconds(-1)), Interval), "WHERE \"At\" >= INTERVAL '-00:00:01';", Both(Cabins, Interval)),
        Row("TimeOfAnotherDay", "Write 0001-01-02T03:04:05+00:00 instead",
            Where(x => x.Hour == new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero)), Where(x => x.Hour == new DateTimeOffset(1, 1, 2, 3, 4, 5, TimeSpan.Zero)), "WHERE \"Hour\" = TIMETZ '03:04:05+0';"),
        Row("NoAmountOfMoney", "Compare it with an amount between the two",
            m => { Where(x => x.Price > decimal.MaxValue)(m); Money(m); }, Guarded(x => x.Price > 92233720368547758m), "WHEN (OLD.\"Price\" > 92233720368547758.0::money)", Both(Cabins, Money)),

        // ── A value PostgreSQL's = takes another one for ──
        Row("EqualByTheirArea", "Write the operator that compares them by hand, with the property's path in the braces: Sql.Raw<bool>(\"{Property} ~= CIRCLE '<(0,0),1>'\")",
            Where(x => x.Zone == new NpgsqlCircle(0, 0, 1)), Where(x => Sql.Raw<bool>("{Zone} ~= CIRCLE '<(0,0),1>'")), "WHERE \"Zone\" ~= CIRCLE '<(0,0),1>';"),
        Row("EqualByTheirArea", "Write the condition by hand, with Sql.Raw<bool>(…)",
            Where(x => x.Zones == new[] { new NpgsqlCircle(0, 0, 1) }), Where(x => Sql.Raw<bool>("{Zones}[1] ~= CIRCLE '<(0,0),1>'")), "WHERE \"Zones\"[1] ~= CIRCLE '<(0,0),1>';"),
        Row("EqualByTheNumberOfPoints", "Write by hand what the condition asks of the path, with Sql.Raw<bool>(…)",
            Where(x => x.Route == new NpgsqlPath(new NpgsqlPoint(0, 0), new NpgsqlPoint(1, 1))), Where(x => Sql.Raw<bool>("npoints({Route}) = 2")), "WHERE npoints(\"Route\") = 2;"),

        // ── Two columns that are not compared as C# compares them ──
        Row("WayOutOfTheSessionsTimeZone", "State one column type for both properties", Where(x => x.Due > x.Closed),
            Both(Where(x => x.Due > x.Closed), m => m.Entity<Cabin>().Property(x => x.Closed).HasColumnType("timestamp with time zone")), "WHERE \"Due\" > \"Closed\";"),
        Row("WayOutOfTheSessionsTimeZone", "or say the zone in SQL with the properties' paths",
            Where(x => x.Due > x.Closed), Where(x => Sql.Raw<bool>("{Due} > {Closed} AT TIME ZONE 'UTC'")), "WHERE \"Due\" > \"Closed\" AT TIME ZONE 'UTC';"),
        // The same pair under an interface (#758).
        Row("WayOutOfTheSessionsTimeZone", "State one column type for both properties, HasColumnType(\"timestamp with time zone\")", Where(x => (IComparable)x.Due == (IComparable)x.Closed),
            Both(Where(x => (IComparable)x.Due == (IComparable)x.Closed), m => m.Entity<Cabin>().Property(x => x.Closed).HasColumnType("timestamp with time zone")), "WHERE \"Due\" = \"Closed\";"),
        // A date, whose zone is said behind a cast.
        Row("WayOutOfTheSessionsTimeZone", "one column type for both properties", Where(x => x.Due > x.Day),
            Both(Where(x => x.Due > x.Day), m => m.Entity<Cabin>().Property(x => x.Day).HasColumnType("timestamp with time zone")), "WHERE \"Due\" > \"Day\";"),
        Row("WayOutOfTheSessionsTimeZone", "{Day}::timestamp AT TIME ZONE 'UTC'",
            Where(x => x.Due > x.Day), Where(x => Sql.Raw<bool>("{Due} > {Day}::timestamp AT TIME ZONE 'UTC'")), "WHERE \"Due\" > \"Day\"::timestamp AT TIME ZONE 'UTC';"),
        // Three columns, of which two have no zone, on both sides, and one of the two in SQL nobody judges (#758). ComparedMomentsTests asks the server for the rows of each.
        Row("WayOutOfTheSessionsTimeZone", "State one column type for every property there", Where(x => (Sql.Raw<DateTime?>("{Closed}") ?? x.Day) > x.Due), Zoned, "WHERE coalesce((\"Closed\"), \"Day\") > \"Due\";"),
        Row("WayOutOfTheSessionsTimeZone", "state that column type for its property too", Where(x => (Sql.Raw<DateTime?>("{Closed}") ?? x.Day) > x.Due), Zoned, "WHERE coalesce((\"Closed\"), \"Day\") > \"Due\";"),
        Row("WayOutOfTheSessionsTimeZone", "or write ({Closed})::timestamp AT TIME ZONE 'UTC' in the SQL", Where(x => (Sql.Raw<DateTime?>("{Closed}") ?? x.Day) > x.Due),
            Where(x => Sql.Raw<bool>("coalesce(({Closed})::timestamp AT TIME ZONE 'UTC', {Day}::timestamp AT TIME ZONE 'UTC') > {Due}")),
            "WHERE coalesce((\"Closed\")::timestamp AT TIME ZONE 'UTC', \"Day\"::timestamp AT TIME ZONE 'UTC') > \"Due\";"),

        // ── A member of a document ──
        Row("WayOutOfAMemberThatIsCast", AsText,
            Declared(pg => pg.BTree(x => x.Content.On, name: "ix")),
            Declared(pg => pg.BTree(x => Sql.Raw<string>("{Content} ->> 'On'"), name: "ix")), "((\"Content\" ->> 'On'));"),
        Row("WayOutOfAMemberThatIsCast", "Keep the value in a column of its own",
            Declared(pg => pg.BTree(x => x.Content.On, name: "ix")), Declared(pg => pg.Gist(x => x.Open, name: "ix")), "USING gist (\"Open\");"),
        Row("WayOutOfAMemberThatIsCast", "store the enum in the document as its name, with HasConversion<string>() on the member",
            Declared(pg => pg.BTree(x => x.Content.Mood, name: "ix")),
            m =>
            {
                Declared(pg => pg.BTree(x => x.Content.Mood, name: "ix"))(m);
                m.Entity<Cabin>().ComplexProperty(x => x.Content, c => c.Property(x => x.Mood).HasConversion<string>());
            },
            "((\"Content\" ->> 'Mood'));") with { Provider = options => options.UseNpgsql(Contexts.Offline, o => { o.UseSchemaKit(); o.MapEnum<FolderMood>("mood"); }) },
        Row("WayOutOfANameReadAsNull", "Give the member another name with HasJsonPropertyName",
            Declared(pg => pg.BTree(x => x.Content.Counts.Null, name: "ix")),
            m =>
            {
                Declared(pg => pg.BTree(x => x.Content.Counts.Null, name: "ix"))(m);
                m.Entity<Cabin>().ComplexProperty(x => x.Content, c => c.ComplexProperty(x => x.Counts, n => n.Property(x => x.Null).HasJsonPropertyName("none")));
            },
            "#>> '{Counts,none}'"),
        Row("WayOutOfANameReadAsNull", "or write the expression as SQL by hand",
            Declared(pg => pg.BTree(x => x.Content.Counts.Null, name: "ix")),
            Declared(pg => pg.BTree(x => Sql.Raw<string>("{Content} -> 'Counts' ->> 'Null'"), name: "ix")), "((\"Content\" -> 'Counts' ->> 'Null'));"),
        Row("WayOutOfAnIncludedMember", "Include the document",
            Declared(pg => pg.BTree(x => x.A, include: [x => x.Content.No], name: "ix")),
            Declared(pg => pg.BTree(x => x.A, include: [x => x.Content], name: "ix")), "INCLUDE (\"Content\");"),
        Row("WayOutOfAnIncludedMember", "or make the member a key",
            Declared(pg => pg.BTree(x => x.A, include: [x => x.Content.No], name: "ix")),
            Declared(pg => pg.BTree([pg.Key(x => x.A), pg.Key(x => x.Content.No)], name: "ix")), "(CAST(\"Content\" ->> 'No' AS integer))"),

        // ── An operator class ──
        Row("WayOutOfAnOperatorClass", "Leave the class out",
            Declared(pg => pg.BTree([pg.Key(x => x.A).Ops(new BTreeOpClass("text_pattern_ops"))], name: "ix")),
            Declared(pg => pg.BTree(x => x.A, name: "ix")), "CREATE INDEX ix ON cabins (\"A\");"),
        Row("WayOutOfAnOperatorClass", "or name one that takes the type",
            Declared(pg => pg.BTree([pg.Key(x => x.A).Ops(new BTreeOpClass("text_pattern_ops"))], name: "ix")),
            Declared(pg => pg.BTree([pg.Key(x => x.A).Ops(new BTreeOpClass("int4_ops"))], name: "ix")), "(\"A\" int4_ops);"),

        // ── A column PostgreSQL does not take there ──
        Of("json", "WayOutOfAKeyWithoutAClass", "map the property to a type that has one", OnT, Both(OnT, Typed("jsonb")), "CREATE INDEX ix ON cabins (\"T\");"),
        Row("WayOutOfAKeyWithoutAClass", "or declare the index with another access method",
            Declared(pg => pg.BTree(x => x.Spot, name: "ix")), Declared(pg => pg.Gist(x => x.Spot, name: "ix")), "USING gist (\"Spot\");"),
        Of("json", "WayOutOfAKeyWithoutAClass", "or over an expression", OnT, Both(Declared(pg => pg.BTree(x => Sql.Raw<string>("{T} ->> 'a'"), name: "ix")), Typed("json")), "((\"T\" ->> 'a'));"),
        // The class is one the live test's databases have.
        new("PgStrings.WayOutOfAKeyWithoutAClass", "name it with Ops(…)")
        {
            Refused = Both(Declared(pg => pg.Hash(x => x.Price, name: "ix")), Money), Before = Both(Cabins, Money),
            Followed = Both(Declared(pg => pg.Hash(pg.Key(x => x.Price).Ops(new HashOpClass("cash_ops")), name: "ix")), Money), Writes = "USING hash (\"Price\" cash_ops);",
        },
        Of("citext", "WayOutOfAnElement", "compare an expression over the column of a type it does compare", SameT,
            Both(Declared(pg => pg.Exclusion(pg.Equal(x => x.T.ToLower()).Overlaps(x => x.Open), name: "ex")), Typed("citext")), "EXCLUDE USING gist ((lower(\"T\")) WITH =, \"Open\" WITH &&);"),
        Of("citext", "WayOutOfAnElement", "or map the property to such a type", SameT, SameT, "EXCLUDE USING gist (\"T\" WITH =, \"Open\" WITH &&);"),
        Of("jsonb", "WayOutOfACollation", "take Collate(…) off the key", Records(Collated(null, "C")), Both(Records(Collated(null, null)), Typed("jsonb")), "CREATE INDEX ix ON cabins (\"T\");"),
        new("PgStrings.WayOutOfAVirtualColumn", "Store the column, HasComputedColumnSql(…, stored: true)")
        {
            Refused = Both(OnShout, Generated(stored: false)), Before = Cabins, Followed = Both(OnShout, Generated(stored: true)), Writes = "CREATE INDEX ix ON cabins (\"Shout\");", Provider = OnPostgres18,
        },
        new("PgStrings.WayOutOfAVirtualColumn", "or declare the expression it is generated from in its place")
        {
            Refused = Both(OnShout, Generated(stored: false)), Before = Cabins, Followed = Declared(pg => pg.BTree(x => x.T.ToUpper(), name: "ix")), Writes = "((upper(\"T\")));", Provider = OnPostgres18,
        },

        // ── A key that joins an array (#756) ──
        Row("JoinsAnArray", "Make each property a key of its own, pg.BTree([pg.Key(x => x.Title), pg.Key(x => x.Tags)])",
            Declared(pg => pg.BTree(x => x.T + x.Tags, name: "ix")), Declared(pg => pg.BTree([pg.Key(x => x.T), pg.Key(x => x.Tags)], name: "ix")), "(\"T\", \"Tags\");"),

        // ── The order of an enum type (#720) ──
        Row("OrderOfTheLabels", "Compare the property with each value you mean by ==", Where(x => x.Rank > CabinRank.Low), Where(x => x.Rank == CabinRank.Medium || x.Rank == CabinRank.High),
            "WHERE (\"Rank\" = 'medium'::cabin_rank OR \"Rank\" = 'high'::cabin_rank);"),

        // ── A line break inside a quote ──
        Row("LineBreakInAQuote", "Write that SQL on one line, with the text as an escape string",
            Where(x => Sql.Raw<bool>("{T} = N'a\nb'")), Where(x => Sql.Raw<bool>("{T} = E'a\\nb'")), "WHERE \"T\" = E'a\\nb';"),
        Row("CharacterInAQuote", "Write that text as an escape string",
            Where(x => Sql.Raw<bool>("{T} = N'a\u2028b'")), Where(x => Sql.Raw<bool>("{T} = E'a\\u2028b'")), "WHERE \"T\" = E'a\\u2028b';"),
    ];

    internal static readonly WaysOut Out = new(Npgsql, Rows);

    public static IEnumerable<object[]> Ways => Out.Ways;

    [TestMethod, DynamicData(nameof(Ways))]
    public void The_way_a_message_names_is_a_migration(string way) => Out.Follow(way);

    [TestMethod]
    public void Every_way_out_a_message_names_is_followed() => Out.Accounts_for(typeof(PgStrings), RefusalTableTests.Rows, Elsewhere);

    private static readonly (string By, string[] Messages)[] Elsewhere =
    [
        ("A_declaration_of_another_package_made_over_an_interface_is_refused", ["MadeOverAnInterfaceByAnotherPackage"]),
        ("The_advice_leads_to_a_migration",
        [
            "LegacyIndexCannotSay", "MoveTo56First", "LegacyExclusionOfEqualityOnly", "LegacyExclusionMethod", "LegacyExclusionOperator", "LegacyExclusionFilterMemberAsText",
            "LegacyExclusionOnTpcRootBeforeCopies", "LegacyTemporalOnTpcRootBeforeCopies",
        ]),
        ("The_way_off_a_refused_class_scaffolds", ["LegacyClassWayOff", "LegacyClassByItsName", "LegacyClassIsAnOrder", "LegacyClassShortened"]),
        ("a report, of a stored form 5.x never wrote", ["LegacyExclusionUnreadable", "LegacyTemporalUnreadable"]),
        ("An_idempotent_script_with_an_index_built_concurrently_is_refused", ["NotInAnIdempotentScript"]),
        ("SQL_that_names_its_table_with_the_schema_is_unverifiable_and_the_next_object_is_compared", ["ShadowRefused"]),
        ("a dialect other than the package's: PgDeleteGuardTests has every form the package's own writes", ["GuardCannotReadTheMember"]),
    ];
}
